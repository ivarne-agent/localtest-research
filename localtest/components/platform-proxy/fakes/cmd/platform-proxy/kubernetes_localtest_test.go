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
	"testing"
	"time"

	metav1 "k8s.io/apimachinery/pkg/apis/meta/v1"

	"altinn.studio/common/domain/app"
	"altinn.studio/common/domain/serviceowner"
	"altinn.studio/platform-proxy/internal/identity"
	"altinn.studio/platform-proxy/internal/signingsecret"
	"altinn.studio/platform-proxy/internal/subscriptionkey"
)

// frontDoor serves a GET localtest/api/apps whose list the test changes.
type frontDoor struct {
	mu   sync.Mutex
	apps []frontDoorApp
}

func (f *frontDoor) set(apps ...frontDoorApp) {
	f.mu.Lock()
	defer f.mu.Unlock()
	f.apps = apps
}

func (f *frontDoor) ServeHTTP(w http.ResponseWriter, _ *http.Request) {
	f.mu.Lock()
	defer f.mu.Unlock()
	w.Header().Set("Content-Type", "application/json")
	_ = json.NewEncoder(w).Encode(f.apps)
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
