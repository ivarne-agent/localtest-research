//go:build localtest

package main

import (
	"context"
	"encoding/json"
	"fmt"
	"log/slog"
	"net"
	"net/http"
	"net/http/httputil"
	"net/url"
	"os"
	"os/exec"
	"slices"
	"sort"
	"strconv"
	"strings"
	"sync"
	"sync/atomic"
	"syscall"
	"time"

	"altinn.studio/common/domain/serviceowner"
	"altinn.studio/platform-proxy/internal/identity"
)

const (
	syncInterval = time.Second
	// readyTimeout is how long a request for an org waits for its proxy to start: a proxy listens about 80 ms after
	// it starts.
	readyTimeout = 5 * time.Second
	// syncOnMissInterval limits the syncs a request for an org without a proxy triggers.
	syncOnMissInterval = 200 * time.Millisecond
	requestTimeout     = 5 * time.Second
	// restartInterval keeps a proxy that exits at start from being restarted more than once per interval.
	restartInterval = 5 * time.Second

	serviceOwnerEnv       = "PLATFORM_PROXY_SERVICEOWNER"
	proxyListenAddressEnv = "PLATFORM_PROXY_LOCAL_LISTEN_ADDRESS"
	proxyHealthAddressEnv = "PLATFORM_PROXY_LOCAL_HEALTH_ADDRESS"
	livePath              = "/health/live"
)

// process is one running proxy.
type process interface {
	// ListenAddress and HealthAddress are where it serves apps and its probes, host:port.
	ListenAddress() string
	HealthAddress() string
	// Exited reports whether the process has ended.
	Exited() bool
	// Stop ends the process and waits for it.
	Stop()
}

// starter starts the proxy of org on slot's addresses.
type starter func(org serviceowner.Code, listen, health string) (process, error)

// ports gives a slot its listen and health addresses.
type ports func(slot int) (listen, health string)

type proxyOf struct {
	org     serviceowner.Code
	slot    int
	proc    process
	ready   chan struct{}
	forward *httputil.ReverseProxy
	started time.Time
}

type supervisor struct {
	logger  *slog.Logger
	appsURL string
	client  *http.Client
	start   starter
	ports   ports
	live    func(ctx context.Context, address string) bool

	mu        sync.Mutex
	proxies   map[string]*proxyOf
	slots     []bool
	lastError string

	syncMu   sync.Mutex
	lastSync time.Time
}

func newSupervisor(logger *slog.Logger, appsURL string, start starter, ports ports) *supervisor {
	client := &http.Client{Timeout: requestTimeout}
	return &supervisor{
		logger:  logger,
		appsURL: appsURL,
		client:  client,
		start:   start,
		ports:   ports,
		live:    func(ctx context.Context, address string) bool { return answersLive(ctx, client, address) },
		proxies: map[string]*proxyOf{},
	}
}

func (s *supervisor) run(ctx context.Context) {
	ticker := time.NewTicker(syncInterval)
	defer ticker.Stop()
	for {
		select {
		case <-ctx.Done():
			return
		case <-ticker.C:
			s.sync(ctx)
		}
	}
}

// sync starts a proxy for each org with a registered app that has none (or whose proxy exited), and stops the proxies
// of orgs without one. A failed list keeps the proxies as they are.
func (s *supervisor) sync(ctx context.Context) {
	s.syncMu.Lock()
	defer s.syncMu.Unlock()
	s.lastSync = time.Now()
	orgs, err := s.registeredOrgs(ctx)
	s.mu.Lock()
	defer s.mu.Unlock()
	if err != nil {
		if err.Error() != s.lastError {
			s.lastError = err.Error()
			s.logger.WarnContext(ctx, "Failed to list the front door's apps, keeping the proxies", "error", err)
		}
		return
	}
	s.lastError = ""
	for _, org := range orgs {
		p, ok := s.proxies[org.String()]
		if ok && !p.proc.Exited() {
			continue
		}
		if ok {
			if time.Since(p.started) < restartInterval {
				continue
			}
			s.logger.WarnContext(ctx, "A service owner's platform proxy exited, starting it again", "serviceOwner", org.String())
			s.remove(p)
			s.slots[p.slot] = false
		}
		s.add(ctx, org)
	}
	for name, p := range s.proxies {
		if !slices.ContainsFunc(orgs, func(o serviceowner.Code) bool { return o.String() == name }) {
			s.logger.InfoContext(ctx, "No app of the service owner is registered any more, stopping its platform proxy", "serviceOwner", name)
			s.remove(p)
			// Its ports stay taken until it has ended (upstream drains for 5 s).
			go func() {
				p.proc.Stop()
				s.mu.Lock()
				s.slots[p.slot] = false
				s.mu.Unlock()
			}()
		}
	}
}

// add starts org's proxy; the caller holds mu.
func (s *supervisor) add(ctx context.Context, org serviceowner.Code) {
	slot := slices.Index(s.slots, false)
	if slot < 0 {
		slot = len(s.slots)
		s.slots = append(s.slots, false)
	}
	listen, health := s.ports(slot)
	proc, err := s.start(org, listen, health)
	if err != nil {
		s.logger.ErrorContext(ctx, "Failed to start a service owner's platform proxy", "serviceOwner", org.String(), "error", err)
		return
	}
	s.slots[slot] = true
	target := &url.URL{Scheme: "http", Host: proc.ListenAddress()}
	forward := httputil.NewSingleHostReverseProxy(target)
	// Responses stream through, as the front door streams them.
	forward.FlushInterval = -1
	p := &proxyOf{org: org, slot: slot, proc: proc, ready: make(chan struct{}), forward: forward, started: time.Now()}
	s.proxies[org.String()] = p
	go s.awaitReady(p)
	s.logger.InfoContext(ctx, "Started a platform proxy for a service owner with registered apps",
		"serviceOwner", org.String(), "address", proc.ListenAddress())
}

// remove forgets p; the caller holds mu and frees p's slot once p has ended.
func (s *supervisor) remove(p *proxyOf) {
	if s.proxies[p.org.String()] == p {
		delete(s.proxies, p.org.String())
	}
}

// awaitReady closes p.ready once its liveness probe answers.
func (s *supervisor) awaitReady(p *proxyOf) {
	deadline := time.Now().Add(2 * readyTimeout)
	for time.Now().Before(deadline) && !p.proc.Exited() {
		ctx, cancel := context.WithTimeout(context.Background(), time.Second)
		ok := s.live(ctx, p.proc.HealthAddress())
		cancel()
		if ok {
			close(p.ready)
			return
		}
		time.Sleep(20 * time.Millisecond)
	}
}

// registeredOrgs are the service owners of the apps the front door lists, sorted, each once. An entry whose org is not
// a service owner code is left out: no proxy would identify its app.
func (s *supervisor) registeredOrgs(ctx context.Context) ([]serviceowner.Code, error) {
	request, err := http.NewRequestWithContext(ctx, http.MethodGet, s.appsURL, http.NoBody)
	if err != nil {
		return nil, fmt.Errorf("list the front door's apps: %w", err)
	}
	response, err := s.client.Do(request)
	if err != nil {
		return nil, fmt.Errorf("list the front door's apps: %w", err)
	}
	defer response.Body.Close()
	if response.StatusCode != http.StatusOK {
		return nil, fmt.Errorf("list the front door's apps: %s answered %d", s.appsURL, response.StatusCode)
	}
	var listed []struct {
		Org string `json:"org"`
	}
	if err := json.NewDecoder(response.Body).Decode(&listed); err != nil {
		return nil, fmt.Errorf("list the front door's apps: %w", err)
	}
	seen := map[string]bool{}
	var orgs []serviceowner.Code
	for _, entry := range listed {
		org, err := serviceowner.Parse(strings.ToLower(entry.Org))
		if err != nil || seen[org.String()] {
			continue
		}
		seen[org.String()] = true
		orgs = append(orgs, org)
	}
	sort.Slice(orgs, func(i, j int) bool { return orgs[i].String() < orgs[j].String() })
	return orgs, nil
}

// orgOf is the service owner of the app whose Linkerd identity is the request's one l5d-client-id: its service account
// is <org>-<app>-deployment in the apps' namespace, and an org code has no hyphen.
func orgOf(header http.Header) (serviceowner.Code, bool) {
	values := header.Values(identity.ClientIDHeader)
	if len(values) != 1 {
		return serviceowner.Code{}, false
	}
	account, namespace, err := identity.ParseClientID(values[0])
	if err != nil || namespace != identity.AppsNamespace {
		return serviceowner.Code{}, false
	}
	prefix, _, found := strings.Cut(account, "-")
	if !found {
		return serviceowner.Code{}, false
	}
	org, err := serviceowner.Parse(prefix)
	return org, err == nil
}

// proxyFor is org's proxy once it answers, starting it when the front door has registered an app of org since the last
// sync; nil and the status to answer otherwise.
func (s *supervisor) proxyFor(ctx context.Context, org serviceowner.Code) (*proxyOf, int) {
	s.mu.Lock()
	p := s.proxies[org.String()]
	s.mu.Unlock()
	if p == nil {
		s.syncMu.Lock()
		recent := time.Since(s.lastSync) < syncOnMissInterval
		s.syncMu.Unlock()
		if !recent {
			s.sync(ctx)
		}
		s.mu.Lock()
		p = s.proxies[org.String()]
		s.mu.Unlock()
		if p == nil {
			// No app of the org is registered: the org's proxy would not identify the caller either.
			return nil, http.StatusForbidden
		}
	}
	select {
	case <-p.ready:
		return p, 0
	case <-time.After(readyTimeout):
		return nil, http.StatusServiceUnavailable
	case <-ctx.Done():
		return nil, http.StatusServiceUnavailable
	}
}

func (s *supervisor) ServeHTTP(w http.ResponseWriter, r *http.Request) {
	org, ok := orgOf(r.Header)
	if !ok {
		writeProblem(w, http.StatusForbidden, "The platform proxy forwards only requests from apps it can identify")
		return
	}
	p, status := s.proxyFor(r.Context(), org)
	if p == nil {
		if status == http.StatusForbidden {
			writeProblem(w, status, "The platform proxy forwards only requests from apps it can identify")
		} else {
			writeProblem(w, status, "The platform proxy of service owner "+org.String()+" is not running")
		}
		return
	}
	p.forward.ServeHTTP(w, r)
}

// healthHandler answers /health/live: 200 while every proxy the supervisor runs is alive, 503 naming those that are not.
func (s *supervisor) healthHandler() http.Handler {
	mux := http.NewServeMux()
	mux.HandleFunc("GET "+livePath, func(w http.ResponseWriter, r *http.Request) {
		s.mu.Lock()
		proxies := make([]*proxyOf, 0, len(s.proxies))
		for _, p := range s.proxies {
			proxies = append(proxies, p)
		}
		s.mu.Unlock()
		var orgs, down []string
		for _, p := range proxies {
			orgs = append(orgs, p.org.String())
			if p.proc.Exited() || !s.live(r.Context(), p.proc.HealthAddress()) {
				down = append(down, p.org.String())
			}
		}
		sort.Strings(orgs)
		sort.Strings(down)
		w.Header().Set("Content-Type", "text/plain; charset=utf-8")
		if len(down) > 0 {
			w.WriteHeader(http.StatusServiceUnavailable)
			fmt.Fprintf(w, "Not live: the platform proxy of %s\n", strings.Join(down, ", "))
			return
		}
		fmt.Fprintf(w, "Live: platform proxies for %s\n", orDash(strings.Join(orgs, ", ")))
	})
	return mux
}

func orDash(s string) string {
	if s == "" {
		return "no service owner yet"
	}
	return s
}

// stopAll stops every proxy, in parallel.
func (s *supervisor) stopAll() {
	s.mu.Lock()
	proxies := s.proxies
	s.proxies = map[string]*proxyOf{}
	s.mu.Unlock()
	var wg sync.WaitGroup
	for _, p := range proxies {
		wg.Add(1)
		go func() { defer wg.Done(); p.proc.Stop() }()
	}
	wg.Wait()
}

func writeProblem(w http.ResponseWriter, status int, title string) {
	w.Header().Set("Content-Type", "application/problem+json")
	w.WriteHeader(status)
	_ = json.NewEncoder(w).Encode(map[string]any{"title": title, "status": status})
}

func answersLive(ctx context.Context, client *http.Client, address string) bool {
	request, err := http.NewRequestWithContext(ctx, http.MethodGet, "http://"+address+livePath, http.NoBody)
	if err != nil {
		return false
	}
	response, err := client.Do(request)
	if err != nil {
		return false
	}
	_ = response.Body.Close()
	return response.StatusCode == http.StatusOK
}

// loopbackPorts gives slot n the ports first+2n and first+2n+1 on 127.0.0.1.
func loopbackPorts(first int) ports {
	return func(slot int) (string, string) {
		port := first + 2*slot
		return net.JoinHostPort("127.0.0.1", strconv.Itoa(port)), net.JoinHostPort("127.0.0.1", strconv.Itoa(port+1))
	}
}

// execStarter runs binary, upstream's proxy, with the supervisor's environment, the org as its service owner and the
// slot's addresses. Its output is the container's.
func execStarter(binary string) starter {
	return func(org serviceowner.Code, listen, health string) (process, error) {
		cmd := exec.Command(binary)
		cmd.Env = append(withoutKeys(os.Environ(), serviceOwnerEnv, proxyListenAddressEnv, proxyHealthAddressEnv),
			serviceOwnerEnv+"="+org.String(), proxyListenAddressEnv+"="+listen, proxyHealthAddressEnv+"="+health)
		cmd.Stdout = os.Stdout
		cmd.Stderr = os.Stderr
		if err := cmd.Start(); err != nil {
			return nil, fmt.Errorf("start %s: %w", binary, err)
		}
		p := &execProcess{cmd: cmd, listen: listen, health: health, done: make(chan struct{})}
		go func() {
			_ = cmd.Wait()
			p.exited.Store(true)
			close(p.done)
		}()
		return p, nil
	}
}

type execProcess struct {
	cmd            *exec.Cmd
	listen, health string
	exited         atomic.Bool
	done           chan struct{}
}

func (p *execProcess) ListenAddress() string { return p.listen }
func (p *execProcess) HealthAddress() string { return p.health }
func (p *execProcess) Exited() bool          { return p.exited.Load() }

// Stop sends SIGTERM (upstream drains for 5 s, then shuts down) and kills the process if it has not ended in time.
func (p *execProcess) Stop() {
	if p.Exited() {
		return
	}
	_ = p.cmd.Process.Signal(syscall.SIGTERM)
	select {
	case <-p.done:
	case <-time.After(stopTimeout):
		_ = p.cmd.Process.Kill()
		<-p.done
	}
}

func withoutKeys(env []string, keys ...string) []string {
	out := env[:0:0]
	for _, kv := range env {
		key, _, _ := strings.Cut(kv, "=")
		if !slices.Contains(keys, key) {
			out = append(out, kv)
		}
	}
	return out
}
