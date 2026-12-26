package cmd

import (
	"slices"
	"strings"
	"testing"
)

// --env is repeatable, keeps its values verbatim (an "=" in the value included) and refuses a value without a key.
func TestParseRunFlagsEnv(t *testing.T) {
	t.Parallel()

	c := &RunCommand{}
	flags, _, _, err := c.parseRunFlags([]string{
		"--env", "Skatt__BaseUrl=http://local.altinn.cloud:41234/skatt/",
		"--env", "Query=a=b",
	}, "run")
	if err != nil {
		t.Fatalf("parseRunFlags() error = %v", err)
	}
	want := appEnvFlag{"Skatt__BaseUrl=http://local.altinn.cloud:41234/skatt/", "Query=a=b"}
	if !slices.Equal(flags.env, want) {
		t.Fatalf("env = %v, want %v", flags.env, want)
	}

	for _, bad := range []string{"NoValue", "=value", " =value"} {
		// The flag package words the error with %v, so the sentinel is found in the text.
		if _, _, _, err := c.parseRunFlags([]string{"--env", bad}, "run"); err == nil ||
			!strings.Contains(err.Error(), errAppEnvNotKeyValue.Error()) {
			t.Errorf("--env %q: error = %v, want %v", bad, err, errAppEnvNotKeyValue)
		}
	}
}

// The --env entries come first, so the app's environment (which keeps a key's first entry) takes them over the shell;
// of two --env entries for one key the last wins.
func TestWithAppEnvWinsOverTheShell(t *testing.T) {
	t.Parallel()

	got := withAppEnv(appEnvFlag{"A=flag1", "B=flag", "A=flag2"}, []string{"A=shell", "C=shell"})
	want := []string{"A=flag2", "B=flag", "A=flag1", "A=shell", "C=shell"}
	if !slices.Equal(got, want) {
		t.Fatalf("withAppEnv() = %v, want %v", got, want)
	}
}
