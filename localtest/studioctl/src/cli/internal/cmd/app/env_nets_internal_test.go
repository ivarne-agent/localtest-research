package app

import (
	"strings"
	"testing"

	"altinn.studio/studioctl/internal/envtopology"
)

// Every app that runs against localtest-v2 gets the front door's Nets fake as its Nets Easy base URL and a placeholder
// key, v8 and v9 alike, at the stack's origin; none against the localtest runtime; the shell still wins.
func TestNetsPaymentsGoToTheStacksFake(t *testing.T) {
	t.Parallel()
	stack := &stackRun{}
	versionSetup, err := RuntimeVersionSetup(9).Find()
	if err != nil {
		t.Fatal(err)
	}
	v9 := func(t *testing.T, current []string, topology envtopology.Local, stack *stackRun) map[string]string {
		t.Helper()
		entries, envErr := newRuntimeVersionRunEnv(current, versionSetup, goldenAppID, localChoices{
			runtimeDir: goldenRuntimeDir, keysDir: goldenKeysDir, kestrelURL: "http://0.0.0.0:5005",
			fakes: stackFakes(topology, stack),
		})
		if envErr != nil {
			t.Fatal(envErr)
		}
		return goldenEnvironment(t, "v9", entries)
	}
	v8 := func(t *testing.T, current []string, topology envtopology.Local, stack *stackRun) map[string]string {
		t.Helper()
		return goldenEnvironment(t, "v8", newAppRunEnv(
			current, "http://0.0.0.0:5005", topology, "", goldenSecretsDir, "", "", stack, goldenAppID,
		))
	}

	for name, build := range map[string]func(*testing.T, []string, envtopology.Local, *stackRun) map[string]string{
		"v8": v8, "v9": v9,
	} {
		t.Run(name, func(t *testing.T) {
			t.Parallel()
			env := build(t, nil, envtopology.NewLocalAt("", "8000"), stack)
			if got := env[envNetsBaseURL]; got != "http://local.altinn.cloud:8000/localtest/api/nets/" {
				t.Errorf("base URL %q", got)
			}
			if got := env[envNetsSecretAPIKey]; got != netsPlaceholderKey {
				t.Errorf("key %q", got)
			}

			custom := build(t, nil, envtopology.NewLocalAt("origin.test", "18000"), stack)
			if got := custom[envNetsBaseURL]; got != "http://origin.test:18000/localtest/api/nets/" {
				t.Errorf("custom origin: base URL %q", got)
			}

			without := build(t, nil, envtopology.NewLocalAt("", "8000"), nil)
			for key := range without {
				if strings.HasPrefix(key, "NetsPaymentSettings__") {
					t.Errorf("against the localtest runtime: %s is set", key)
				}
			}

			shell := build(
				t,
				[]string{envNetsBaseURL + "=http://nets.example/"},
				envtopology.NewLocalAt("", "8000"),
				stack,
			)
			if got := shell[envNetsBaseURL]; got != "http://nets.example/" {
				t.Errorf("the shell's base URL lost: %q", got)
			}
			if got := shell[envNetsSecretAPIKey]; got != netsPlaceholderKey {
				t.Errorf("with the shell's base URL, key %q", got)
			}
		})
	}
}
