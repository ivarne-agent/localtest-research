//go:build localtest

package main

import (
	"context"
	"encoding/json"
	"net/http"
	"net/http/httptest"
	"os"
	"path/filepath"
	"sync"
	"sync/atomic"
	"testing"
	"time"

	metav1 "k8s.io/apimachinery/pkg/apis/meta/v1"
	"k8s.io/client-go/kubernetes/fake"

	"altinn.studio/common/domain/app"
	"altinn.studio/common/domain/serviceowner"
	"altinn.studio/platform-proxy/internal/identity"
	"altinn.studio/platform-proxy/internal/log"
	"altinn.studio/platform-proxy/internal/signingsecret"
	"altinn.studio/platform-proxy/internal/subscriptionkey"
)

// frontDoor serves a GET localtest/api/apps whose list the test changes, and counts the reads. With hold set, a read
// takes the list as it is when the read comes, reports itself on arrived and answers once hold is closed.
type frontDoor struct {
	mu      sync.Mutex
	apps    []frontDoorApp
	reads   atomic.Int32
	hold    chan struct{}
	arrived chan struct{}
}

func (f *frontDoor) set(apps ...frontDoorApp) {
	f.mu.Lock()
	defer f.mu.Unlock()
	f.apps = apps
}

func (f *frontDoor) ServeHTTP(w http.ResponseWriter, _ *http.Request) {
	f.reads.Add(1)
	f.mu.Lock()
	apps, hold, arrived := f.apps, f.hold, f.arrived
	f.mu.Unlock()
	if hold != nil {
		arrived <- struct{}{}
		<-hold
	}
	w.Header().Set("Content-Type", "application/json")
	_ = json.NewEncoder(w).Encode(apps)
}

func clientID(account string) string {
	return account + "." + identity.AppsNamespace + ".serviceaccount.identity.linkerd.cluster.local"
}

// The apps the front door registers become upstream's identified callers with a subscription key, also those
// registered after the informers started, and lose both when the front door no longer lists them.
func TestTheFrontDoorsAppsAreIdentified(t *testing.T) {
	door := &frontDoor{}
	door.set(frontDoorApp{Org: "ttd", App: "frontend-test"}, frontDoorApp{Org: "ttd", App: "x"})
	server := httptest.NewServer(door)
	defer server.Close()
	certificate := filepath.Join(t.TempDir(), "accesstokencredentials.pfx")
	if err := os.WriteFile(certificate, []byte("pfx bytes"), 0o600); err != nil {
		t.Fatal(err)
	}
	t.Setenv(localAppsURLEnv, server.URL)
	t.Setenv(namespaceEnv, "platform-proxy")
	t.Setenv(localAccessTokenFileEnv, certificate)

	client, err := kubernetesClient()
	if err != nil {
		t.Fatal(err)
	}
	ctx, cancel := context.WithCancel(context.Background())
	defer cancel()
	apps, err := identity.NewApps(client, serviceowner.MustParse("ttd"))
	if err != nil {
		t.Fatal(err)
	}
	keys, err := subscriptionkey.New(client, "platform-proxy")
	if err != nil {
		t.Fatal(err)
	}
	go apps.Run(ctx)
	go keys.Run(ctx)
	if !apps.WaitForSync(ctx, 5*time.Second) || !keys.WaitForSync(ctx, 5*time.Second) {
		t.Fatal("the informers did not sync")
	}

	secret, err := client.CoreV1().Secrets(signingsecret.Namespace).Get(ctx, signingsecret.Name, metav1.GetOptions{})
	if err != nil || string(secret.Data[signingsecret.Key]) != "pfx bytes" {
		t.Fatalf("the accesstoken Secret: %v, %v", secret, err)
	}

	want := identity.Caller{
		Outcome:        identity.Identified,
		ServiceAccount: "ttd-frontend-test-deployment",
		App:            app.MustParseRelease("ttd-frontend-test"),
	}
	if got := apps.Identify(clientID("ttd-frontend-test-deployment")); got != want {
		t.Fatalf("Identify = %+v, want %+v", got, want)
	}
	if key, err := keys.Key(want.App); err != nil || key != defaultLocalSubscriptionKey {
		t.Fatalf("Key = %q, %v", key, err)
	}
	// "x" is not an app name by the platform's rule, so it has no account.
	if got := apps.Identify(clientID("ttd-x-deployment")); got.Outcome != identity.UnknownServiceAccount {
		t.Fatalf("an invalid app name: %+v", got)
	}

	// An app of another service owner gets an account, which this proxy, ttd's, does not take for one of its apps.
	door.set(frontDoorApp{Org: "ttd", App: "frontend-test"}, frontDoorApp{Org: "skd", App: "late-app"})
	waitFor(t, func() bool {
		return apps.Identify(clientID("skd-late-app-deployment")).Outcome == identity.NotAnApp
	})

	door.set()
	waitFor(t, func() bool {
		return apps.Identify(clientID("ttd-frontend-test-deployment")).Outcome == identity.UnknownServiceAccount
	})
	if _, err := keys.Key(want.App); err == nil {
		t.Fatal("the removed app still has a subscription key")
	}
}

func TestKubernetesClientNeedsTheAppList(t *testing.T) {
	t.Setenv(localAppsURLEnv, "")
	t.Setenv(namespaceEnv, "platform-proxy")
	if _, err := kubernetesClient(); err == nil {
		t.Fatal("kubernetesClient started without the front door's app list")
	}
}

func TestPlainHTTPUpstreamOnlyWhenAllowed(t *testing.T) {
	t.Setenv(allowHTTPUpstreamEnv, "")
	if _, err := parseUpstream("http://local.altinn.cloud:8000"); err == nil {
		t.Fatal("http accepted without " + allowHTTPUpstreamEnv)
	}
	t.Setenv(allowHTTPUpstreamEnv, "true")
	upstream, err := parseUpstream("http://local.altinn.cloud:8000/")
	if err != nil || upstream.String() != "http://local.altinn.cloud:8000" {
		t.Fatalf("parseUpstream = %v, %v", upstream, err)
	}
	if _, err := parseUpstream("http://local.altinn.cloud:8000/storage"); err == nil {
		t.Fatal("a path accepted")
	}
}

func TestLocalServiceAccountNameIsCutAt63(t *testing.T) {
	release := "ttd-" + "a23456789012345678901234567890"
	if got := LocalServiceAccountName(release); got != release+"-deployment" {
		t.Fatalf("got %q", got)
	}
	long := "abcdefghij-" + "a2345678901234567890123456789b" + "x234567890123"
	if got := LocalServiceAccountName(long); len(got) != 63 {
		t.Fatalf("got %q (%d)", got, len(got))
	}
}

func waitFor(t *testing.T, condition func() bool) {
	t.Helper()
	deadline := time.Now().Add(5 * time.Second)
	for !condition() {
		if time.Now().After(deadline) {
			t.Fatal("timed out")
		}
		time.Sleep(50 * time.Millisecond)
	}
}

// identifierTest is a cluster without the periodic sync, so every read of the front door's list after the first is one
// an unknown caller forced, with identity and subscriptionkey watching its fake clientset as the proxy's do.
type identifierTest struct {
	door       *frontDoor
	cluster    *localCluster
	identifier *localIdentifier
}

func newIdentifierTest(t *testing.T, spacing time.Duration, apps ...frontDoorApp) *identifierTest {
	t.Helper()
	door := &frontDoor{}
	door.set(apps...)
	server := httptest.NewServer(door)
	t.Cleanup(server.Close)
	certificate := filepath.Join(t.TempDir(), "accesstokencredentials.pfx")
	if err := os.WriteFile(certificate, []byte("pfx bytes"), 0o600); err != nil {
		t.Fatal(err)
	}
	client := fake.NewClientset()
	cluster := &localCluster{
		logger:          log.NewComponent("localtest"),
		client:          client,
		http:            &http.Client{Timeout: localRequestTimeout},
		appsURL:         server.URL,
		namespace:       "platform-proxy",
		certificateFile: certificate,
		subscriptionKey: defaultLocalSubscriptionKey,
		forcedSpacing:   spacing,
	}
	cluster.sync(context.Background())
	ctx, cancel := context.WithCancel(context.Background())
	t.Cleanup(cancel)
	identities, err := identity.NewApps(client, serviceowner.MustParse("ttd"))
	if err != nil {
		t.Fatal(err)
	}
	keys, err := subscriptionkey.New(client, "platform-proxy")
	if err != nil {
		t.Fatal(err)
	}
	go identities.Run(ctx)
	go keys.Run(ctx)
	if !identities.WaitForSync(ctx, 5*time.Second) || !keys.WaitForSync(ctx, 5*time.Second) {
		t.Fatal("the informers did not sync")
	}
	door.reads.Store(0)
	return &identifierTest{
		door:       door,
		cluster:    cluster,
		identifier: &localIdentifier{apps: identities, keys: keys, cluster: cluster},
	}
}

// An app the front door registered after the last read is identified on its first request, with its key, from one
// read of the list; the next request reads nothing.
func TestAnAppRegisteredSinceTheLastReadIsIdentifiedAtOnce(t *testing.T) {
	test := newIdentifierTest(t, 0)
	test.door.set(frontDoorApp{Org: "ttd", App: "new-app"})

	got := test.identifier.Identify(clientID("ttd-new-app-deployment"))
	if got.Outcome != identity.Identified || got.App != app.MustParseRelease("ttd-new-app") {
		t.Fatalf("Identify = %+v", got)
	}
	if key, err := test.identifier.keys.Key(got.App); err != nil || key != defaultLocalSubscriptionKey {
		t.Fatalf("Key = %q, %v", key, err)
	}
	if got := test.identifier.Identify(clientID("ttd-new-app-deployment")); got.Outcome != identity.Identified {
		t.Fatalf("second Identify = %+v", got)
	}
	if reads := test.door.reads.Load(); reads != 1 {
		t.Fatalf("the front door was read %d times, want 1", reads)
	}
}

// A caller the front door does not list is refused after one read, as upstream refuses it; outcomes other than an
// unknown service account read nothing.
func TestAnUnlistedCallerIsRefusedAfterOneRead(t *testing.T) {
	test := newIdentifierTest(t, 0, frontDoorApp{Org: "ttd", App: "frontend-test"}, frontDoorApp{Org: "skd", App: "other"})

	if got := test.identifier.Identify(clientID("ttd-nobody-deployment")); got.Outcome != identity.UnknownServiceAccount {
		t.Fatalf("Identify = %+v", got)
	}
	if reads := test.door.reads.Load(); reads != 1 {
		t.Fatalf("the front door was read %d times, want 1", reads)
	}
	for _, id := range []string{
		clientID("ttd-frontend-test-deployment"),                      // identified
		clientID("skd-other-deployment"),                              // another service owner's app
		"not-an-identity",                                             // no identity
		"a.kube-system.serviceaccount.identity.linkerd.cluster.local", // another namespace
	} {
		test.identifier.Identify(id)
	}
	if reads := test.door.reads.Load(); reads != 1 {
		t.Fatalf("the front door was read %d times, want still 1", reads)
	}
}

// Many unknown callers at once share the reads: one read in flight at a time, at most one started per spacing, and
// every caller of the newly registered app is identified while every unlisted one is refused.
func TestConcurrentUnknownCallersShareTheReads(t *testing.T) {
	const spacing = 50 * time.Millisecond
	test := newIdentifierTest(t, spacing)
	test.door.set(frontDoorApp{Org: "ttd", App: "new-app"})

	const callers = 100
	outcomes := make([]identity.Outcome, callers)
	var wg sync.WaitGroup
	start := time.Now()
	for i := range callers {
		wg.Add(1)
		go func() {
			defer wg.Done()
			id := clientID("ttd-new-app-deployment")
			if i%2 == 1 {
				id = clientID("ttd-unlisted-deployment")
			}
			outcomes[i] = test.identifier.Identify(id).Outcome
		}()
	}
	wg.Wait()
	elapsed := time.Since(start)
	for i, outcome := range outcomes {
		want := identity.Identified
		if i%2 == 1 {
			want = identity.UnknownServiceAccount
		}
		if outcome != want {
			t.Fatalf("caller %d: %s, want %s", i, outcome, want)
		}
	}
	// Callers that came while the first read ran need one more, which waits for the spacing.
	if reads, most := test.door.reads.Load(), int32(elapsed/spacing)+1; reads > most || reads > 2 {
		t.Fatalf("%d callers read the front door %d times in %s, want at most %d and 2", callers, reads, elapsed, most)
	}

	// Unknown callers that keep coming cost one read per spacing, not one each.
	test.door.reads.Store(0)
	start = time.Now()
	for time.Since(start) < 300*time.Millisecond {
		wg.Add(10)
		for range 10 {
			go func() {
				defer wg.Done()
				test.identifier.Identify(clientID("ttd-unlisted-deployment"))
			}()
		}
		wg.Wait()
	}
	elapsed = time.Since(start)
	if reads, most := test.door.reads.Load(), int32(elapsed/spacing)+1; reads > most {
		t.Fatalf("unknown callers for %s read the front door %d times, want at most %d", elapsed, reads, most)
	}
}

// A read that started before the request does not decide it: the list it gets may predate the registration.
func TestAReadThatStartedBeforeTheRequestDoesNotDecideIt(t *testing.T) {
	test := newIdentifierTest(t, 0)
	hold := make(chan struct{})
	test.door.mu.Lock()
	test.door.hold, test.door.arrived = hold, make(chan struct{}, 4)
	test.door.mu.Unlock()

	first := make(chan identity.Outcome)
	go func() { first <- test.identifier.Identify(clientID("ttd-unlisted-deployment")).Outcome }()
	select { // the first read has the list without the app
	case <-test.door.arrived:
	case <-time.After(5 * time.Second):
		t.Fatal("the unknown caller did not read the front door's list")
	}
	test.door.set(frontDoorApp{Org: "ttd", App: "new-app"})
	second := make(chan identity.Outcome)
	go func() { second <- test.identifier.Identify(clientID("ttd-new-app-deployment")).Outcome }()
	time.Sleep(20 * time.Millisecond) // the second request has come and waits for the first read
	test.door.mu.Lock()
	test.door.hold = nil
	test.door.mu.Unlock()
	close(hold)

	if got := <-first; got != identity.UnknownServiceAccount {
		t.Fatalf("first: %s", got)
	}
	if got := <-second; got != identity.Identified {
		t.Fatalf("second: %s, want identified from a read that started after it came", got)
	}
	if reads := test.door.reads.Load(); reads != 2 {
		t.Fatalf("the front door was read %d times, want 2", reads)
	}
}

// The periodic sync and forced reads take turns on the cluster's state (for go test -race): a forced read waits for
// the periodic one in flight, and the periodic one joins a forced read in flight.
func TestThePeriodicSyncAndForcedReadsTakeTurns(t *testing.T) {
	test := newIdentifierTest(t, 0)
	ctx, cancel := context.WithCancel(context.Background())
	defer cancel()
	go test.cluster.run(ctx, 5*time.Millisecond)
	var wg sync.WaitGroup
	for i := range 20 {
		wg.Add(1)
		go func() {
			defer wg.Done()
			test.door.set(frontDoorApp{Org: "ttd", App: "app-" + string(rune('a'+i))})
			want := app.MustParseRelease("ttd-app-" + string(rune('a'+i)))
			if got := test.identifier.Identify(clientID(want.Release() + "-deployment")); got.Outcome == identity.Identified && got.App != want {
				t.Errorf("Identify = %+v", got)
			}
		}()
	}
	wg.Wait()
}
