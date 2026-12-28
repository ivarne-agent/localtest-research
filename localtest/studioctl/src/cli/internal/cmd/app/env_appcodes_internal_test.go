package app

import (
	"strings"
	"testing"

	"altinn.studio/studioctl/internal/envtopology"
)

// v8 compatibility: an app-lib 8 app gets the app codes file's PaymentsCallback code as ASPNETCORE_-prefixed variables,
// with or without localtest-v2, since it reads no provisioned file in Development; a variable in the shell wins. A v9
// app reads the codes from the provisioned file only and gets no such variable.
func TestTheV8PaymentsCallbackCodeIsADefaultTheShellOverrides(t *testing.T) {
	t.Parallel()
	const codeKey = "ASPNETCORE_AppCodes__PaymentsCallback__0__Code"
	topology := envtopology.NewLocalAt("", "8000")
	v8 := func(current []string, stack *stackRun) map[string]string {
		return goldenEnvironment(t, "v8", newAppRunEnv(
			current, "http://0.0.0.0:5005", topology, "", goldenSecretsDir, "", "", stack, goldenAppID,
		))
	}

	for name, stack := range map[string]*stackRun{"localtest-v2": {}, "localtest runtime": nil} {
		env := v8(nil, stack)
		if got := env[codeKey]; got != devPaymentsCallbackCodeForTest {
			t.Errorf("%s: %s = %q", name, codeKey, got)
		}
		if got := env["ASPNETCORE_AppCodes__PaymentsCallback__0__Id"]; got != "local-dev" {
			t.Errorf("%s: Id = %q", name, got)
		}
	}

	shell := v8([]string{codeKey + "=the-shells-code"}, &stackRun{})
	if got := shell[codeKey]; got != "the-shells-code" {
		t.Errorf("the shell's code lost: %q", got)
	}

	versionSetup, err := RuntimeVersionSetup(9).Find()
	if err != nil {
		t.Fatal(err)
	}
	entries, err := newRuntimeVersionRunEnv(nil, versionSetup, goldenAppID, localChoices{
		runtimeDir: goldenRuntimeDir, keysDir: goldenKeysDir, kestrelURL: "http://0.0.0.0:5005",
	})
	if err != nil {
		t.Fatal(err)
	}
	for key := range goldenEnvironment(t, "v9", entries) {
		if strings.Contains(key, "AppCodes") {
			t.Errorf("a v9 app got %s", key)
		}
	}
}

// devPaymentsCallbackCodeForTest is the code the app codes file holds (appsecrets' golden file).
const devPaymentsCallbackCodeForTest = "LOCAL-DEV-ONLY-payments-callback-secret"
