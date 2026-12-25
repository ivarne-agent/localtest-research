// Package localtestv2 holds what the localtest-v2 runtime shares with the rest of studioctl: while the runtime is up,
// studioctl-server registers the apps it discovers with the localtest container's front door, and apps sign platform
// access tokens with the runtime's certificate. Whether it is up comes from its containers (Current). The state file the
// runtime writes records only the configuration it was started with.
package localtestv2

import (
	"context"
	"encoding/json"
	"errors"
	"fmt"
	"os"
	"path/filepath"
	"strconv"
	"time"

	"altinn.studio/devenv/pkg/resource"
	containerbackend "altinn.studio/devenv/pkg/resource/executor/container"
	"altinn.studio/studioctl/internal/config"
	"altinn.studio/studioctl/internal/containerclient"
	"altinn.studio/studioctl/internal/envtopology"
	"altinn.studio/studioctl/internal/localtestv2/manifest"
	"altinn.studio/studioctl/internal/osutil"
)

const (
	stateDirName  = "generated/localtest-v2"
	stateFileName = "state.json"

	// CertificateFileName is the shared test certificate every app and component signs platform
	// access tokens with, and the components validate them against.
	CertificateFileName = "localtest-accesstoken.pfx"
)

// State is the configuration a localtest-v2 environment was started with. It says nothing about whether the
// environment still runs: a reboot or a docker rm leaves it behind (Current).
type State struct {
	// CertificateDir holds CertificateFileName on the host.
	CertificateDir string `json:"certificateDir"`
	// PublicHost is the public origin's host (env up --host). Empty is the manifest's default.
	PublicHost string `json:"publicHost,omitempty"`
	// ServiceOwner is the service owner the environment serves (env up --service-owner), as a runtime cluster serves
	// one: its platform proxy signs as it and identifies only its apps. Empty is the manifest's default.
	ServiceOwner string `json:"serviceOwner,omitempty"`
	// CABundle is the digest of the host's CA bundle (STUDIO_CA_BUNDLE, its usable certificates) the containers with
	// caBundle were started with, hex. Empty for none.
	CABundle string `json:"caBundle,omitempty"`
	// Passwords is the digest of the database passwords the containers were started with (PasswordsDigest), hex.
	Passwords string `json:"passwords,omitempty"`
	// Groups are the optional component groups the environment was started with.
	Groups []string `json:"groups,omitempty"`
	// Dev are the containers built from source (env up --dev-<container>), sorted.
	Dev []string `json:"dev,omitempty"`
	// PublicPort is the public origin's port, the front door's published port (env up --port, and --port 0 records the
	// port it picked). Zero is the manifest's default.
	PublicPort int `json:"publicPort,omitempty"`
	// LatestImages is set when the environment runs the research images at latest (env up --latest).
	LatestImages bool `json:"latestImages,omitempty"`
	// Minimal is set when the environment runs in minimal mode (env up --minimal): the minimal group, the front door
	// emulating the rest of the default group, nothing persisted.
	Minimal bool `json:"minimal,omitempty"`
	// OTLPHostPort is the free loopback port env up chose for the running OTLP receiver's gRPC port (its manifest
	// published), which AppOTLPEndpoint gives the apps on the host. Zero while the stack runs no published receiver.
	OTLPHostPort int `json:"otlpHostPort,omitempty"`
}

// OTLPLoopbackIP is where the runtime publishes the running OTLP receiver's gRPC port (its manifest published) on the
// host, at State.OTLPHostPort: loopback only, for the apps that run on the host. It is no public origin; nothing in a
// browser reaches it.
const OTLPLoopbackIP = "127.0.0.1"

// AppOTLPEndpoint is the OTLP/gRPC endpoint an app is given while the stack runs an OTLP receiver (the monitoring
// group's collector, minimal mode's otel-files), and "" while it runs none, so an app exports exactly when there is
// somewhere to export to (altinn-studio#21524's rule). gRPC, because a v9 app's protocol is fixed to it by its runtime
// contract, and app-lib 8 sends gRPC by default too, so both get the same endpoint. An app on the host gets the
// receiver's published loopback port, the free one env up chose (OTLPHostPort), which does not depend on the public
// origin (--host, --port); an app container on the stack's network (inNetwork) gets the receiver's own address, as the
// components do.
func (s State) AppOTLPEndpoint(inNetwork bool) string {
	m := manifest.MustDefault()
	for _, name := range m.Receivers(s.containers()) {
		r := m.Containers[name].OTLPReceiver
		switch {
		case inNetwork:
			return "http://" + name + ":" + strconv.Itoa(r.GRPCPort)
		case r.Published && s.OTLPHostPort != 0:
			return "http://" + OTLPLoopbackIP + ":" + strconv.Itoa(s.OTLPHostPort)
		}
	}
	return ""
}

// OTLPReceiver is the OTLP receiver the environment's stack runs and publishes on the host's loopback (the monitoring
// group's otel-collector, minimal mode's otel-files), and "" when it runs none.
func (s State) OTLPReceiver() string {
	m := manifest.MustDefault()
	for _, name := range m.Receivers(s.containers()) {
		if m.Containers[name].OTLPReceiver.Published {
			return name
		}
	}
	return ""
}

// CertificatePath is the host path of the shared test certificate.
func (s State) CertificatePath() string {
	return filepath.Join(s.CertificateDir, CertificateFileName)
}

// Origin is the environment's public origin: the recorded host and port, the manifest's defaults for what is not
// recorded.
func (s State) Origin() manifest.Origin {
	return manifest.MustDefault().Origin(s.PublicHost, s.PublicPort).WithServiceOwner(s.ServiceOwner)
}

// Topology is the environment's public URLs at its origin.
func (s State) Topology() envtopology.Local {
	origin := s.Origin()
	return envtopology.NewLocalAt(origin.Host, strconv.Itoa(origin.Port))
}

// containers are the containers the environment's stack starts: its mode's group (default or minimal) and the
// optional groups it was started with, with what they depend on.
func (s State) containers() []string {
	groups := []string{manifest.MinimalGroup}
	if !s.Minimal {
		groups = append([]string{manifest.DefaultGroup}, s.Groups...)
	}
	return manifest.MustDefault().Select(groups)
}

// ContainerClientFunc returns the command's client for the container runtime, as containerclient.Shared's Client
// does. The client belongs to the provider, which closes it: Current uses it and never closes it.
type ContainerClientFunc = containerclient.Connect

// Environment is localtest-v2 as studioctl finds it: the configuration it was started with, and whether it runs.
type Environment struct {
	// State is the recorded configuration. The zero state when there is none.
	State State
	// Recorded is set when there is a state file.
	Recorded bool
	// Running is set when there is a state file and a container of the runtime runs.
	Running bool
}

// Topology is the public URLs of the running environment, at the origin it was started with. The default topology
// when it does not run. Everything that reaches the front door (a run's registration wait, the app's environment, the
// frontend dev server's route) takes its URLs from here.
func (e Environment) Topology() envtopology.Local {
	if !e.Running {
		return envtopology.NewLocal(envtopology.DefaultIngressPortString())
	}
	return e.State.Topology()
}

// currentTimeout bounds Current's question to the container runtime, connecting included.
const currentTimeout = 2 * time.Second

// Current returns the configuration localtest-v2 was started with and whether it runs. It runs when a container with
// the runtime's ownership label runs, which is also how env commands find the running runtime (its Env.Active). The
// state file alone is never that evidence. Without a state file the container runtime is not asked.
func Current(ctx context.Context, cfg *config.Config, containers ContainerClientFunc) (Environment, error) {
	state, recorded, err := ReadState(cfg)
	env := Environment{State: state, Recorded: recorded, Running: false}
	if err != nil || !recorded {
		return env, err
	}
	// app env runs on every app start in Development, within the app libraries' three seconds: a state file left
	// behind with no container runtime to ask (stopped after a reboot) is an environment that does not run.
	ctx, cancel := context.WithTimeout(ctx, currentTimeout)
	defer cancel()
	client, err := containers(ctx)
	if err != nil {
		return env, nil // No container runtime: nothing of localtest-v2 runs.
	}
	running, err := containerbackend.GraphRunning(ctx, client, resource.GraphID(GraphID))
	if err != nil {
		return env, fmt.Errorf("check localtest-v2 containers: %w", err)
	}
	env.Running = running
	return env, nil
}

// StatePath returns where the runtime records the configuration it was started with.
func StatePath(cfg *config.Config) string {
	return filepath.Join(cfg.DataDir, stateDirName, stateFileName)
}

// CertificateDir returns where the runtime keeps the shared test certificate.
func CertificateDir(cfg *config.Config) string {
	return filepath.Join(cfg.DataDir, "infra", "localtest-v2", "certs")
}

// FilesDir returns where the runtime writes the files that ship with the manifest, which containers mount read-only.
func FilesDir(cfg *config.Config) string {
	return filepath.Join(cfg.DataDir, "infra", "localtest-v2", "files")
}

// CABundleDir returns where the runtime keeps its copy of the host's CA bundle (STUDIO_CA_BUNDLE), which the
// containers with caBundle mount read-only.
func CABundleDir(cfg *config.Config) string {
	return filepath.Join(cfg.DataDir, "infra", "localtest-v2", "ca-bundle")
}

// TelemetryDir returns the folder minimal mode's OTLP receiver (otel-files) writes its JSON Lines files to: one
// folder per service.name, with traces.jsonl, metrics.jsonl and logs.jsonl. env up in minimal mode empties it, and
// env down of a minimal-mode stack deletes it.
func TelemetryDir(cfg *config.Config) string {
	return filepath.Join(cfg.DataDir, "infra", "localtest-v2", "telemetry")
}

// ReadState returns the recorded configuration, and whether there is one. Whether the environment runs is Current's.
func ReadState(cfg *config.Config) (State, bool, error) {
	data, err := os.ReadFile(StatePath(cfg))
	if err != nil {
		if errors.Is(err, os.ErrNotExist) {
			return noState(), false, nil
		}
		return noState(), false, fmt.Errorf("read localtest-v2 state: %w", err)
	}
	state := noState()
	if err := json.Unmarshal(data, &state); err != nil {
		return noState(), false, fmt.Errorf("parse localtest-v2 state %s: %w", StatePath(cfg), err)
	}
	return state, true, nil
}

func noState() State {
	return State{
		CertificateDir: "",
		PublicHost:     "",
		ServiceOwner:   "",
		Groups:         nil,
		Dev:            nil,
		PublicPort:     0,
		LatestImages:   false,
		CABundle:       "",
		Passwords:      "",
		Minimal:        false,
		OTLPHostPort:   0,
	}
}

// WriteState records the configuration the runtime starts with.
func WriteState(cfg *config.Config, state State) error {
	path := StatePath(cfg)
	if err := os.MkdirAll(filepath.Dir(path), osutil.DirPermDefault); err != nil {
		return fmt.Errorf("create localtest-v2 state directory: %w", err)
	}
	data, err := json.MarshalIndent(state, "", "  ")
	if err != nil {
		return fmt.Errorf("marshal localtest-v2 state: %w", err)
	}
	if err := os.WriteFile(path, append(data, '\n'), osutil.FilePermDefault); err != nil {
		return fmt.Errorf("write localtest-v2 state: %w", err)
	}
	return nil
}

// RemoveState forgets the recorded configuration.
func RemoveState(cfg *config.Config) error {
	if err := os.Remove(StatePath(cfg)); err != nil && !errors.Is(err, os.ErrNotExist) {
		return fmt.Errorf("remove localtest-v2 state: %w", err)
	}
	return nil
}
