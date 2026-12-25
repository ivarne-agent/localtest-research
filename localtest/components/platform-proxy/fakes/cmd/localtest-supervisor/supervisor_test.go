//go:build localtest

package main

import (
	"context"
	"encoding/json"
	"io"
	"log/slog"
	"net"
	"net/http"
	"net/http/httptest"
	"slices"
	"sync"
	"sync/atomic"
	"testing"
	"time"

	"altinn.studio/common/domain/serviceowner"
)

// fakeProxy is a proxy process in the test: an HTTP server on loopback that answers every path with its org, its
// liveness probe included.
type fakeProxy struct {
	org     string
	server  *httptest.Server
	exited  atomic.Bool
	stopped atomic.Bool
}

func (p *fakeProxy) ListenAddress() string { return p.server.Listener.Addr().String() }
func (p *fakeProxy) HealthAddress() string { return p.server.Listener.Addr().String() }
func (p *fakeProxy) Exited() bool          { return p.exited.Load() }
func (p *fakeProxy) Stop() {
	p.stopped.Store(true)
	p.exited.Store(true)
	p.server.Close()
}

type fakeCluster struct {
	mu      sync.Mutex
	apps    []map[string]string
	started []*fakeProxy
}

func (c *fakeCluster) setApps(apps ...map[string]string) {
	c.mu.Lock()
	defer c.mu.Unlock()
	c.apps = apps
}

func (c *fakeCluster) start(org serviceowner.Code, _, _ string) (process, error) {
	p := &fakeProxy{org: org.String()}
	p.server = httptest.NewServer(http.HandlerFunc(func(w http.ResponseWriter, _ *http.Request) {
		_, _ = io.WriteString(w, p.org)
	}))
	c.mu.Lock()
	c.started = append(c.started, p)
	c.mu.Unlock()
	return p, nil
}

func (c *fakeCluster) startedOrgs() []string {
	c.mu.Lock()
	defer c.mu.Unlock()
	var orgs []string
	for _, p := range c.started {
		orgs = append(orgs, p.org)
	}
	return orgs
}

func newTestSupervisor(t *testing.T) (*supervisor, *fakeCluster) {
	t.Helper()
	cluster := &fakeCluster{}
	frontDoor := httptest.NewServer(http.HandlerFunc(func(w http.ResponseWriter, _ *http.Request) {
		cluster.mu.Lock()
		defer cluster.mu.Unlock()
		_ = json.NewEncoder(w).Encode(cluster.apps)
	}))
	t.Cleanup(frontDoor.Close)
	s := newSupervisor(slog.New(slog.DiscardHandler), frontDoor.URL, cluster.start, loopbackPorts(1))
	t.Cleanup(s.stopAll)
	return s, cluster
}

func app(org, name string) map[string]string { return map[string]string{"org": org, "app": name} }

func clientID(account string) string {
	return account + ".default.serviceaccount.identity.linkerd.cluster.local"
}

func get(t *testing.T, s *supervisor, account string) (int, string) {
	t.Helper()
	request := httptest.NewRequest(http.MethodGet, "/register/api/v1/parties/partylist", nil)
	if account != "" {
		request.Header.Set("l5d-client-id", clientID(account))
	}
	recorder := httptest.NewRecorder()
	s.ServeHTTP(recorder, request)
	return recorder.Code, recorder.Body.String()
}

func TestTheOrgIsTheServiceAccountsPrefix(t *testing.T) {
	cases := map[string]struct {
		value string
		org   string
		ok    bool
	}{
		"an app":              {clientID("ttd-frontend-test-deployment"), "ttd", true},
		"another org":         {clientID("digdir-app-deployment"), "digdir", true},
		"another namespace":   {"ttd-app-deployment.platform.serviceaccount.identity.linkerd.cluster.local", "", false},
		"no hyphen":           {clientID("default"), "", false},
		"not a service owner": {clientID("TTD-app-deployment"), "", false},
		"not an identity":     {"ttd-app-deployment", "", false},
	}
	for name, c := range cases {
		header := http.Header{}
		header.Set("l5d-client-id", c.value)
		org, ok := orgOf(header)
		if ok != c.ok || org.String() != c.org {
			t.Errorf("%s: orgOf(%q) = %q, %v; want %q, %v", name, c.value, org.String(), ok, c.org, c.ok)
		}
	}
	twice := http.Header{}
	twice.Add("l5d-client-id", clientID("ttd-a-deployment"))
	twice.Add("l5d-client-id", clientID("ttd-b-deployment"))
	if _, ok := orgOf(twice); ok {
		t.Error("two identities are none")
	}
}

func TestOneProxyPerOrgWithRegisteredApps(t *testing.T) {
	s, cluster := newTestSupervisor(t)
	cluster.setApps(app("ttd", "a"), app("ttd", "b"), app("DIGDIR", "c"), app("not-an-org", "d"))
	s.sync(context.Background())
	if got := cluster.startedOrgs(); !slices.Equal(got, []string{"digdir", "ttd"}) {
		t.Fatalf("started %v, want digdir and ttd once each", got)
	}
	s.sync(context.Background())
	if got := cluster.startedOrgs(); len(got) != 2 {
		t.Fatalf("a second sync started %v", got)
	}

	cluster.setApps(app("ttd", "a"))
	s.sync(context.Background())
	digdir := cluster.started[0]
	deadline := time.Now().Add(time.Second)
	for !digdir.stopped.Load() && time.Now().Before(deadline) {
		time.Sleep(10 * time.Millisecond)
	}
	if !digdir.stopped.Load() || cluster.started[1].stopped.Load() {
		t.Fatal("the proxy of the org without apps is not the one stopped")
	}
}

func TestAFailedListKeepsTheProxies(t *testing.T) {
	cluster := &fakeCluster{}
	cluster.setApps(app("ttd", "a"))
	up := atomic.Bool{}
	up.Store(true)
	frontDoor := httptest.NewServer(http.HandlerFunc(func(w http.ResponseWriter, _ *http.Request) {
		if !up.Load() {
			w.WriteHeader(http.StatusBadGateway)
			return
		}
		_ = json.NewEncoder(w).Encode(cluster.apps)
	}))
	defer frontDoor.Close()
	s := newSupervisor(slog.New(slog.DiscardHandler), frontDoor.URL, cluster.start, loopbackPorts(1))
	defer s.stopAll()
	s.sync(context.Background())
	up.Store(false)
	s.sync(context.Background())
	if cluster.started[0].stopped.Load() {
		t.Fatal("a failed list stopped the proxy")
	}
}

func TestRequestsGoToTheProxyOfTheirOrg(t *testing.T) {
	s, cluster := newTestSupervisor(t)
	cluster.setApps(app("ttd", "a"), app("digdir", "b"))
	s.sync(context.Background())

	for account, org := range map[string]string{"ttd-a-deployment": "ttd", "digdir-b-deployment": "digdir"} {
		if code, body := get(t, s, account); code != http.StatusOK || body != org {
			t.Errorf("%s: %d %q, want 200 from the proxy of %s", account, code, body, org)
		}
	}
	if code, _ := get(t, s, ""); code != http.StatusForbidden {
		t.Errorf("no identity: %d, want 403", code)
	}
	if code, _ := get(t, s, "skd-c-deployment"); code != http.StatusForbidden {
		t.Errorf("an org without a registered app: %d, want 403", code)
	}
}

func TestARequestForANewlyRegisteredOrgStartsItsProxy(t *testing.T) {
	s, cluster := newTestSupervisor(t)
	cluster.setApps(app("ttd", "a"))
	s.sync(context.Background())
	cluster.setApps(app("ttd", "a"), app("digdir", "b"))
	s.lastSync = time.Time{}
	if code, body := get(t, s, "digdir-b-deployment"); code != http.StatusOK || body != "digdir" {
		t.Fatalf("%d %q, want 200 from the new proxy", code, body)
	}
}

func TestHealthFollowsTheProxies(t *testing.T) {
	s, cluster := newTestSupervisor(t)
	health := httptest.NewServer(s.healthHandler())
	defer health.Close()
	live := func() int {
		response, err := http.Get(health.URL + livePath)
		if err != nil {
			t.Fatal(err)
		}
		_ = response.Body.Close()
		return response.StatusCode
	}
	if code := live(); code != http.StatusOK {
		t.Fatalf("no proxies: %d, want 200", code)
	}
	cluster.setApps(app("ttd", "a"))
	s.sync(context.Background())
	if code := live(); code != http.StatusOK {
		t.Fatalf("one live proxy: %d, want 200", code)
	}
	cluster.started[0].Stop()
	if code := live(); code != http.StatusServiceUnavailable {
		t.Fatalf("an exited proxy: %d, want 503", code)
	}

	// Restarted on a sync, once restartInterval has passed.
	s.mu.Lock()
	s.proxies["ttd"].started = time.Now().Add(-restartInterval)
	s.mu.Unlock()
	s.sync(context.Background())
	if got := cluster.startedOrgs(); !slices.Equal(got, []string{"ttd", "ttd"}) {
		t.Fatalf("started %v, want ttd again", got)
	}
	if code := live(); code != http.StatusOK {
		t.Fatalf("after the restart: %d, want 200", code)
	}
}

func TestSlotsGetPortsOfTheirOwn(t *testing.T) {
	p := loopbackPorts(15040)
	l0, h0 := p(0)
	l1, h1 := p(1)
	if l0 != "127.0.0.1:15040" || h0 != "127.0.0.1:15041" || l1 != "127.0.0.1:15042" || h1 != "127.0.0.1:15043" {
		t.Fatalf("ports %s %s %s %s", l0, h0, l1, h1)
	}
	if _, _, err := net.SplitHostPort(l0); err != nil {
		t.Fatal(err)
	}
}
