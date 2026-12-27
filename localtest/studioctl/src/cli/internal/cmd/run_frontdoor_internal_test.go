package cmd

import (
	"context"
	"errors"
	"fmt"
	"io"
	"net"
	"net/http"
	"net/http/httptest"
	"os"
	"path/filepath"
	"strconv"
	"strings"
	"sync/atomic"
	"testing"
	"time"

	appsvc "altinn.studio/studioctl/internal/cmd/app"

	"altinn.studio/devenv/pkg/container"
	containermock "altinn.studio/devenv/pkg/container/mock"
	containertypes "altinn.studio/devenv/pkg/container/types"
	containerbackend "altinn.studio/devenv/pkg/resource/executor/container"
	"altinn.studio/studioctl/internal/config"
	"altinn.studio/studioctl/internal/envtopology"
	"altinn.studio/studioctl/internal/localtestv2"
	"altinn.studio/studioctl/internal/localtestv2/frontdoor"
	"altinn.studio/studioctl/internal/ui"
)

func TestAnAppOnTheHostIsReachedThroughTheHostGateway(t *testing.T) {
	t.Parallel()
	got, err := hostAppURL("http://127.0.0.1:5005")
	if err != nil || got != "http://host.docker.internal:5005" {
		t.Fatalf("hostAppURL = %q, %v", got, err)
	}
	if _, err := hostAppURL("http://127.0.0.1"); err == nil {
		t.Fatal("hostAppURL accepted a URL without a port")
	}
}

// A container-mode app is registered at its alias on the localtest-v2 network. The run waits for exactly that address.
func TestTheRunWaitsForTheRegistrationAtTheAddressItWasGiven(t *testing.T) {
	t.Parallel()
	cfg := &config.Config{Home: t.TempDir(), DataDir: t.TempDir(), Version: config.NewVersion("test-version")}
	if err := localtestv2.WriteState(cfg, localtestv2.State{CertificateDir: t.TempDir()}); err != nil {
		t.Fatal(err)
	}
	since := time.Now()
	frontDoor := httptest.NewServer(http.HandlerFunc(func(w http.ResponseWriter, _ *http.Request) {
		w.Header().Set("Content-Type", "application/json")
		if _, err := fmt.Fprintf(w,
			`[{"org":"ttd","app":"test-app","url":"http://ttd-test-app:5005",`+
				`"provisioning":{"state":"succeeded","at":%q}}]`,
			since.Add(time.Second).UTC().Format(time.RFC3339Nano),
		); err != nil {
			t.Error(err)
		}
	}))
	t.Cleanup(frontDoor.Close)
	host, port, err := net.SplitHostPort(frontDoor.Listener.Addr().String())
	if err != nil {
		t.Fatal(err)
	}
	topology := envtopology.NewLocalAt(host, port)

	if err := waitForFrontDoorRegistration(
		t.Context(), cfg, localtestV2Containers(true), topology, "ttd/test-app", "http://ttd-test-app:5005", since,
		2*time.Second,
	); err != nil {
		t.Fatalf("at the alias: %v", err)
	}
	if err := waitForFrontDoorRegistration(
		t.Context(), cfg, localtestV2Containers(true), topology, "ttd/test-app", "http://host.docker.internal:5005",
		since, time.Second,
	); err == nil {
		t.Fatal("a registration at the alias counted for the host's port")
	}
}

// localtestV2Containers is a container runtime where a localtest-v2 container runs or none does.
func localtestV2Containers(running bool) localtestv2.ContainerClientFunc {
	return func(context.Context) (container.ContainerClient, error) {
		client := containermock.New()
		client.ListContainersFunc = func(
			_ context.Context,
			filter containertypes.ContainerListFilter,
		) ([]containertypes.ContainerInfo, error) {
			if !running || filter.Labels[containerbackend.GraphIDLabel] != localtestv2.GraphID {
				return nil, nil
			}
			return []containertypes.ContainerInfo{
				{Name: "localtest-v2-localtest", State: containertypes.ContainerState{Running: true}},
			}, nil
		}
		return client, nil
	}
}

// frontDoorServer is a front door that counts its requests and answers each with an empty app list.
func frontDoorServer(t *testing.T) (*httptest.Server, *atomic.Int32) {
	t.Helper()
	var requests atomic.Int32
	server := httptest.NewServer(http.HandlerFunc(func(w http.ResponseWriter, _ *http.Request) {
		requests.Add(1)
		w.Header().Set("Content-Type", "application/json")
		if _, err := io.WriteString(w, "[]"); err != nil {
			t.Error(err)
		}
	}))
	t.Cleanup(server.Close)
	return server, &requests
}

// localtestV2At writes a state file for an environment whose origin is server's address, and returns a run command
// whose container runtime has localtest-v2's containers running or not.
func localtestV2At(t *testing.T, address string, running bool) *RunCommand {
	t.Helper()
	cfg := &config.Config{Home: t.TempDir(), DataDir: t.TempDir(), Version: config.NewVersion("test-version")}
	host, port, err := net.SplitHostPort(address)
	if err != nil {
		t.Fatal(err)
	}
	publicPort, err := strconv.Atoi(port)
	if err != nil {
		t.Fatal(err)
	}
	if err := localtestv2.WriteState(cfg, localtestv2.State{
		CertificateDir: t.TempDir(), PublicHost: host, PublicPort: publicPort,
	}); err != nil {
		t.Fatal(err)
	}
	containers := localtestV2Containers(running)
	return newRunCommand(
		cfg,
		ui.NewOutput(io.Discard, io.Discard, false),
		appsvc.NewService(cfg, appsvc.WithContainerClient(containers)),
		containers,
	)
}

// A state file whose containers are gone (a reboot, a docker rm) is no localtest-v2: the run goes on at the default
// origin without asking the front door.
func TestARunWhenTheRecordedEnvironmentHasNoContainersIsWithoutLocaltestV2(t *testing.T) {
	t.Parallel()
	server, requests := frontDoorServer(t)
	cmd := localtestV2At(t, server.Listener.Addr().String(), false)

	topology, err := cmd.runTopology(t.Context())
	if err != nil {
		t.Fatalf("runTopology() error = %v", err)
	}
	if want := envtopology.NewLocal(envtopology.DefaultIngressPortString()); topology != want {
		t.Errorf("runTopology() = %+v, want the default %+v", topology, want)
	}
	if requests.Load() != 0 {
		t.Errorf("the front door got %d requests, want none", requests.Load())
	}
}

// A running environment whose front door does not answer stops the run at once too.
func TestARunStopsAtOnceWhenTheFrontDoorDoesNotAnswer(t *testing.T) {
	t.Parallel()
	server, _ := frontDoorServer(t)
	address := server.Listener.Addr().String()
	server.Close()
	cmd := localtestV2At(t, address, true)

	_, err := cmd.runTopology(t.Context())
	if !errors.Is(err, errFrontDoorUnreachable) {
		t.Fatalf("runTopology() error = %v, want errFrontDoorUnreachable", err)
	}
}

func TestARunAgainstTheRunningEnvironmentUsesItsOrigin(t *testing.T) {
	t.Parallel()
	server, _ := frontDoorServer(t)
	cmd := localtestV2At(t, server.Listener.Addr().String(), true)

	topology, err := cmd.runTopology(t.Context())
	if err != nil {
		t.Fatal(err)
	}
	if topology.LocaltestURL() != server.URL {
		t.Fatalf("topology at %s, want %s", topology.LocaltestURL(), server.URL)
	}
}

// Without running containers, the registration wait and the --dev-frontend route leave the front door alone: the run
// does not wait for a front door that is not there.
func TestAStateFileWithoutContainersSkipsTheFrontDoor(t *testing.T) {
	t.Parallel()
	server, requests := frontDoorServer(t)
	cmd := localtestV2At(t, server.Listener.Addr().String(), false)
	host, port, err := net.SplitHostPort(server.Listener.Addr().String())
	if err != nil {
		t.Fatal(err)
	}
	topology := envtopology.NewLocalAt(host, port)

	if waitErr := waitForFrontDoorRegistration(
		t.Context(), cmd.cfg, cmd.containerClient, topology, "ttd/test-app", "http://ttd-test-app:5005", time.Now(),
		time.Minute,
	); waitErr != nil {
		t.Fatalf("waitForFrontDoorRegistration() error = %v", waitErr)
	}
	remove, err := cmd.registerDevFrontend(t.Context(), topology, runFlags{devFrontend: true})
	if err != nil {
		t.Fatalf("registerDevFrontend() error = %v", err)
	}
	remove()
	if requests.Load() != 0 {
		t.Errorf("the front door got %d requests, want none", requests.Load())
	}
}

// `stop` removes the route a detached `run --dev-frontend` left behind, while localtest-v2 runs (task 32), and asks
// nothing of a front door that is not running.
func TestStoppingTheLastAppRemovesTheFrontendDevServerRoute(t *testing.T) {
	t.Parallel()
	for _, running := range []bool{true, false} {
		var deletes atomic.Int32
		server := httptest.NewServer(http.HandlerFunc(func(w http.ResponseWriter, r *http.Request) {
			if r.Method == http.MethodDelete && strings.Contains(r.URL.Path, "frontend-dev-server") {
				deletes.Add(1)
			}
			w.WriteHeader(http.StatusNoContent)
		}))
		t.Cleanup(server.Close)
		cmd := localtestV2At(t, server.Listener.Addr().String(), running)

		removeFrontendDevServerRouteBestEffort(t.Context(), cmd.cfg, cmd.containerClient, cmd.out)

		want := int32(0)
		if running {
			want = 1
		}
		if got := deletes.Load(); got != want {
			t.Errorf("running %v: %d route deletions, want %d", running, got, want)
		}
	}
}

// frontDoorAnswering serves GET localtest/api/apps with ttd/test-app's provisioning in the given state at since+1s.
func frontDoorAnswering(t *testing.T, since time.Time, state string) envtopology.Local {
	t.Helper()
	frontDoor := httptest.NewServer(http.HandlerFunc(func(w http.ResponseWriter, _ *http.Request) {
		w.Header().Set("Content-Type", "application/json")
		if _, err := fmt.Fprintf(w,
			`[{"org":"ttd","app":"test-app","url":"http://host.docker.internal:5005",`+
				`"provisioning":{"state":%q,"at":%q,"error":"the test data of ttd/test-app has 1 error(s)",`+
				`"errors":["person userId 7001 (partyId 570001, ssn 01039012345): ssn is not valid"]}}]`,
			state, since.Add(time.Second).UTC().Format(time.RFC3339Nano),
		); err != nil {
			t.Error(err)
		}
	}))
	t.Cleanup(frontDoor.Close)
	host, port, err := net.SplitHostPort(frontDoor.Listener.Addr().String())
	if err != nil {
		t.Fatal(err)
	}
	return envtopology.NewLocalAt(host, port)
}

func localtestV2Config(t *testing.T) *config.Config {
	t.Helper()
	cfg := &config.Config{Home: t.TempDir(), DataDir: t.TempDir(), Version: config.NewVersion("test-version")}
	if err := localtestv2.WriteState(cfg, localtestv2.State{CertificateDir: t.TempDir()}); err != nil {
		t.Fatal(err)
	}
	return cfg
}

// A rejected provisioning (test data with errors) ends the wait at once with the errors, not at the timeout.
func TestARejectedProvisioningEndsTheWaitAtOnceWithItsErrors(t *testing.T) {
	t.Parallel()
	cfg := localtestV2Config(t)
	since := time.Now()
	topology := frontDoorAnswering(t, since, "rejected")

	start := time.Now()
	err := waitForFrontDoorRegistration(
		t.Context(), cfg, localtestV2Containers(true), topology, "ttd/test-app", "http://host.docker.internal:5005",
		since, time.Minute,
	)
	if _, ok := errors.AsType[*frontdoor.RejectedError](err); !ok {
		t.Fatalf("err = %v, want a *frontdoor.RejectedError", err)
	}
	if time.Since(start) > 10*time.Second {
		t.Fatalf("the wait took %s", time.Since(start))
	}
	want := "the localtest-v2 front door rejected ttd/test-app: the test data of ttd/test-app has 1 error(s)\n" +
		"  - person userId 7001 (partyId 570001, ssn 01039012345): ssn is not valid"
	if err.Error() != want {
		t.Fatalf("err =\n%s\nwant\n%s", err, want)
	}
}

// While studioctl-server waits, the run's monitor reads the front door: a rejection stops the wait, a failure is what
// a timeout reports instead of the Storage probe.
func TestTheRunsMonitorReportsTheFrontDoorsRejectionAndExplainsATimeoutByItsFailure(t *testing.T) {
	t.Parallel()
	cfg := localtestV2Config(t)
	since := time.Now()
	ok := func(context.Context) error { return nil }

	watch := watchFrontDoor(
		t.Context(),
		cfg,
		localtestV2Containers(true),
		frontDoorAnswering(t, since, "rejected"),
		"ttd/test-app",
		since,
	)
	var rejected *frontdoor.RejectedError
	if err := watch.monitor(ok)(t.Context()); !errors.As(err, &rejected) || len(rejected.Errors) != 1 {
		t.Fatalf("monitor = %v, want the rejection", err)
	}

	watch = watchFrontDoor(
		t.Context(),
		cfg,
		localtestV2Containers(true),
		frontDoorAnswering(t, since, "failed"),
		"ttd/test-app",
		since,
	)
	if err := watch.monitor(ok)(t.Context()); err != nil {
		t.Fatalf("monitor on a failure = %v, want nil (a retry may cure it)", err)
	}
	timeout := fmt.Errorf(
		"%w: endpoint was discovered, but Localtest Storage did not return metadata",
		errAppStartupTimedOut,
	)
	got := watch.explain(timeout)
	if !errors.Is(got, errAppStartupTimedOut) || strings.Contains(got.Error(), "Storage") ||
		!strings.Contains(
			got.Error(),
			"could not provision ttd/test-app: the test data of ttd/test-app has 1 error(s)",
		) {
		t.Fatalf("explain = %v", got)
	}

	if watchFrontDoor(t.Context(), cfg, localtestV2Containers(false), topologyUnused(), "ttd/test-app", since) != nil {
		t.Fatal("a watch without localtest-v2")
	}
}

func topologyUnused() envtopology.Local { return envtopology.NewLocalAt("127.0.0.1", "1") }

func TestARejectionNamesTheTestDataFile(t *testing.T) {
	t.Parallel()
	root := t.TempDir()
	path := filepath.Join(root, "App", "wwwroot", "testData.json")
	if err := os.MkdirAll(filepath.Dir(path), 0o755); err != nil {
		t.Fatal(err)
	}
	if err := os.WriteFile(path, []byte("{}"), 0o600); err != nil {
		t.Fatal(err)
	}
	err := withTestDataFile(
		fmt.Errorf("register: %w", &frontdoor.RejectedError{AppID: "ttd/a", Summary: "s", Errors: []string{"e"}}),
		root,
	)
	if !strings.Contains(err.Error(), "\n  file: "+path+"\n  - e") {
		t.Fatalf("err = %q", err)
	}
}
