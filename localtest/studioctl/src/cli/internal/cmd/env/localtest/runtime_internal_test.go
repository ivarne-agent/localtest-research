package localtest

import (
	"flag"
	"io"
	"testing"

	"altinn.studio/studioctl/internal/config"
	"altinn.studio/studioctl/internal/ui"
)

func TestTheRuntimesEnvStartsWithTheBoundFlags(t *testing.T) {
	t.Parallel()
	runtime := NewRuntime(&config.Config{DataDir: t.TempDir()})
	fs := flag.NewFlagSet("env up", flag.ContinueOnError)
	runtime.BindUpFlags(fs)
	if err := fs.Parse([]string{"--dev-workflow-engine", "--pgadmin"}); err != nil {
		t.Fatalf("Parse() error = %v", err)
	}

	env, ok := runtime.Env(nil, ui.NewOutput(io.Discard, io.Discard, false)).(*Env)
	if !ok {
		t.Fatal("Env() is not a *localtest.Env")
	}
	if !env.flags.DevWorkflowEngine || !env.flags.PgAdmin || env.flags.Monitoring {
		t.Fatalf("flags = %+v, want --dev-workflow-engine and --pgadmin", env.flags)
	}
}

func TestPortFlagSetsThePort(t *testing.T) {
	t.Parallel()
	runtime := NewRuntime(&config.Config{DataDir: t.TempDir()})
	fs := flag.NewFlagSet("env up", flag.ContinueOnError)
	fs.SetOutput(io.Discard)
	runtime.BindUpFlags(fs)
	if err := fs.Parse([]string{"--port", "8100"}); err != nil {
		t.Fatalf("Parse() error = %v", err)
	}
	if runtime.flags.Port != 8100 {
		t.Fatalf("Port = %d, want 8100", runtime.flags.Port)
	}
}

func TestPortFlagRejectsAPortOutOfRange(t *testing.T) {
	t.Parallel()
	for _, port := range []string{"0", "80", "1023", "65536", "x"} {
		runtime := NewRuntime(&config.Config{DataDir: t.TempDir()})
		fs := flag.NewFlagSet("env up", flag.ContinueOnError)
		fs.SetOutput(io.Discard)
		runtime.BindUpFlags(fs)
		if err := fs.Parse([]string{"--port", port}); err == nil {
			t.Fatalf("Parse(--port %s) succeeded, want an error", port)
		}
	}
}

func TestPortChanged(t *testing.T) {
	t.Parallel()

	tests := []struct {
		name     string
		recorded int
		port     int
		want     bool
	}{
		{name: "no --port", recorded: 8100, port: 0, want: false},
		{name: "the default port, never changed", recorded: 0, port: 8000, want: false},
		{name: "another port than the default", recorded: 0, port: 8100, want: true},
		{name: "the recorded port", recorded: 8100, port: 8100, want: false},
		{name: "back to the default", recorded: 8100, port: 8000, want: true},
	}
	for _, tt := range tests {
		t.Run(tt.name, func(t *testing.T) {
			t.Parallel()

			cfg := &config.Config{DataDir: t.TempDir()}
			if tt.recorded != 0 {
				if err := WriteState(cfg, State{PublicPort: tt.recorded}); err != nil {
					t.Fatalf("WriteState() error = %v", err)
				}
			}
			got, err := portChanged(cfg, tt.port)
			if err != nil {
				t.Fatalf("portChanged() error = %v", err)
			}
			if got != tt.want {
				t.Fatalf("portChanged() = %t, want %t", got, tt.want)
			}
		})
	}
}
