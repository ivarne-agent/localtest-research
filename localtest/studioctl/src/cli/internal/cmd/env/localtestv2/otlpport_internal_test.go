package localtestv2

import (
	"context"
	"errors"
	"fmt"
	"io"
	"net"
	"strings"
	"testing"

	"altinn.studio/devenv/pkg/container/mock"
	"altinn.studio/devenv/pkg/container/types"
	"altinn.studio/studioctl/internal/localtestv2"
	"altinn.studio/studioctl/internal/ui"
)

// holdPort listens on a free loopback port for the test's duration, so freePort cannot hand it out, and returns it.
func holdPort(t *testing.T) int {
	t.Helper()
	var lc net.ListenConfig
	held, err := lc.Listen(t.Context(), "tcp", "127.0.0.1:0")
	if err != nil {
		t.Fatal(err)
	}
	t.Cleanup(func() {
		if err := held.Close(); err != nil {
			t.Log(err)
		}
	})
	addr, ok := held.Addr().(*net.TCPAddr)
	if !ok {
		t.Fatalf("listener address %v", held.Addr())
	}
	return addr.Port
}

// running is a container runtime where only the named manifest containers run.
func running(names ...string) *mock.Client {
	client := mock.New()
	client.ContainerInspectFunc = func(_ context.Context, name string) (types.ContainerInfo, error) {
		for _, n := range names {
			if name == containerOf(n) {
				var info types.ContainerInfo
				info.State.Running = true
				return info, nil
			}
		}
		return types.ContainerInfo{}, types.ErrContainerNotFound
	}
	return client
}

// Goal 5: the OTLP receiver's loopback port is a free one env up chooses, never 4317 or another fixed number; a stack
// without a receiver publishes none.
func TestTheOTLPReceiverIsPublishedOnAFreePort(t *testing.T) {
	t.Parallel()
	for _, tc := range []struct {
		name     string
		up       UpOptions
		receiver bool
	}{
		{name: "default stack", up: UpOptions{}, receiver: false},
		{name: "minimal", up: UpOptions{Minimal: true}, receiver: true},
		{name: "monitoring", up: UpOptions{With: []string{monitoringGroup}}, receiver: true},
	} {
		t.Run(tc.name, func(t *testing.T) {
			t.Parallel()
			opts, err := newTestEnv(testConfig(t), nil, mock.New()).options(t.Context(), tc.up)
			if err != nil {
				t.Fatal(err)
			}
			if !tc.receiver {
				if opts.OTLPHostPort != 0 {
					t.Errorf("port %d without a receiver", opts.OTLPHostPort)
				}
				return
			}
			if opts.OTLPHostPort <= 0 || opts.OTLPHostPort == opts.Origin.Port {
				t.Errorf("port %d, public port %d", opts.OTLPHostPort, opts.Origin.Port)
			}
		})
	}
}

// A receiver that runs keeps its port (env up on a running stack, an app started earlier keeps sending there); one that
// does not, as after env down or a reboot, gets a free port again, since the recorded one may be taken by now.
func TestARunningReceiverKeepsItsPort(t *testing.T) {
	t.Parallel()
	recorded := holdPort(t)
	cfg := testConfig(t)
	if err := localtestv2.WriteState(cfg, localtestv2.State{Minimal: true, OTLPHostPort: recorded}); err != nil {
		t.Fatal(err)
	}
	minimal := UpOptions{Minimal: true}
	kept, err := newTestEnv(cfg, nil, running("otel-files")).options(t.Context(), minimal)
	if err != nil || kept.OTLPHostPort != recorded {
		t.Errorf("receiver running: port %d (%v), want the recorded %d", kept.OTLPHostPort, err, recorded)
	}
	gone, err := newTestEnv(cfg, nil, mock.New()).options(t.Context(), minimal)
	if err != nil || gone.OTLPHostPort == recorded || gone.OTLPHostPort <= 0 {
		t.Errorf("receiver not running: port %d (%v), want a new one", gone.OTLPHostPort, err)
	}
	// Another receiver (minimal mode's otel-files to the monitoring group's collector) is another container.
	other, err := newTestEnv(cfg, nil, running("otel-files", "otel-collector")).options(
		t.Context(), UpOptions{With: []string{monitoringGroup}},
	)
	if err != nil || other.OTLPHostPort == recorded || other.OTLPHostPort <= 0 {
		t.Errorf("another receiver: port %d (%v), want a new one", other.OTLPHostPort, err)
	}
}

// A running stack whose state records no port for its receiver (started by a studioctl that published it at 4317) is
// converged by env up, so the receiver moves to a free port and the apps learn it.
func TestAReceiverWithoutARecordedPortChangesTheEnvironment(t *testing.T) {
	t.Parallel()
	cfg := testConfig(t)
	if err := localtestv2.WriteState(cfg, localtestv2.State{
		Passwords: goldenPasswordsDigest(), CertificateDir: localtestv2.CertificateDir(cfg), Minimal: true,
	}); err != nil {
		t.Fatal(err)
	}
	if changed, err := newTestEnv(cfg, nil, nil).Changed(UpOptions{Minimal: true}); err != nil || !changed {
		t.Errorf("no recorded port: %v, %v", changed, err)
	}
	writeTestState(t, cfg, true)
	if changed, err := newTestEnv(cfg, nil, nil).Changed(UpOptions{Minimal: true}); err != nil || changed {
		t.Errorf("recorded port: %v, %v", changed, err)
	}
}

// env status shows the receiver's endpoint for the apps on the host, for another program to point at.
func TestTheStatusShowsTheOTLPEndpoint(t *testing.T) {
	t.Parallel()
	cfg := testConfig(t)
	writeTestState(t, cfg, true)
	status, err := newTestEnv(cfg, nil, mock.New()).Status(t.Context())
	if err != nil {
		t.Fatal(err)
	}
	// The mock runs nothing, so nothing is shown.
	if status.OTLPEndpoint != "" {
		t.Errorf("stopped: %q", status.OTLPEndpoint)
	}
	client := mock.New()
	client.ContainerInspectFunc = func(_ context.Context, name string) (types.ContainerInfo, error) {
		var info types.ContainerInfo
		info.State.Running = true
		info.Name = name
		return info, nil
	}
	client.ListContainersFunc = func(_ context.Context, _ types.ContainerListFilter) ([]types.ContainerInfo, error) {
		names := containerNames(&Options{Minimal: true})
		out := make([]types.ContainerInfo, 0, len(names))
		for _, name := range names {
			out = append(out, types.ContainerInfo{Name: name, State: types.ContainerState{Running: true}})
		}
		return out, nil
	}
	status, err = newTestEnv(cfg, nil, client).Status(t.Context())
	if err != nil {
		t.Fatal(err)
	}
	if want := fmt.Sprintf("http://127.0.0.1:%d", testOTLPHostPort); !status.AnyRunning || status.OTLPEndpoint != want {
		t.Errorf("minimal: %q (running %v), want %q", status.OTLPEndpoint, status.AnyRunning, want)
	}
}

// The free port was taken between choosing and publishing it: the error names that port and says that env up again
// picks another, not that the public port is taken.
func TestATakenOTLPPortSaysSo(t *testing.T) {
	t.Parallel()
	cfg := testConfig(t)
	writeTestState(t, cfg, true)
	opts := defaultOptions(localtestv2.CertificateDir(cfg), localtestv2.FilesDir(cfg))
	opts.Minimal, opts.OTLPHostPort = true, testOTLPHostPort
	taken := fmt.Errorf("%w: rootlessport listen tcp 127.0.0.1:%d: bind: address already in use", errApply,
		testOTLPHostPort)
	err := newTestEnv(
		cfg,
		ui.NewOutput(io.Discard, io.Discard, false),
		mock.New(),
	).failedStart(t.Context(), opts, taken)
	if !errors.Is(err, errOTLPPortTaken) || errors.Is(err, errPortTaken) ||
		!strings.Contains(err.Error(), fmt.Sprintf("port %d was taken", testOTLPHostPort)) ||
		!strings.Contains(err.Error(), "env up -r "+Name+"' again picks another") {
		t.Errorf("error %v", err)
	}
}
