package cmd

import (
	"bytes"
	"errors"
	"io"
	"regexp"
	"slices"
	"strings"
	"testing"

	"altinn.studio/studioctl/internal/apptest"
	"altinn.studio/studioctl/internal/ui"
)

func TestParseAppTestFlags(t *testing.T) {
	t.Parallel()

	c := &AppCommand{}
	flags, help, err := c.parseAppTestFlags([]string{
		"-m", "container", "--image-tag", "localhost/app:dev", "--env", "A=1", "--results", "out",
		"--dev-runner", "../browser-tests", "--timeout", "45", "--ignore-https-errors", "a.json", "dir",
	})
	if err != nil || help {
		t.Fatalf("parseAppTestFlags() = %v, %v", help, err)
	}
	if flags.mode != runModeContainer || flags.imageTag != "localhost/app:dev" || flags.resultsDir != "out" ||
		flags.devRunner != "../browser-tests" || flags.timeout != 45 || !flags.ignoreHTTPSErrors ||
		!slices.Equal(flags.env, appEnvFlag{"A=1"}) || !slices.Equal(flags.paths, []string{"a.json", "dir"}) {
		t.Fatalf("flags = %+v", flags)
	}

	for _, tc := range []struct {
		want error
		args []string
	}{
		{args: []string{"a.json", "--mode", "container"}, want: errFlagAfterPath},
		{args: []string{"--mode", "kubernetes"}, want: ErrUnsupportedRuntime},
		{args: []string{"--image-tag", "x"}, want: ErrInvalidFlagValue},
		{args: []string{"--runner-image", "x", "--dev-runner", "y"}, want: ErrInvalidFlagValue},
		{args: []string{"--timeout", "-1"}, want: ErrInvalidFlagValue},
	} {
		if _, _, err := c.parseAppTestFlags(tc.args); !errors.Is(err, tc.want) {
			t.Errorf("%v: error = %v, want %v", tc.args, err, tc.want)
		}
	}
	if _, help, err := c.parseAppTestFlags([]string{"--help"}); err != nil || !help {
		t.Errorf("--help = %v, %v", help, err)
	}
}

func TestAppTestSummary(t *testing.T) {
	t.Parallel()

	var out bytes.Buffer
	c := &AppCommand{out: ui.NewOutput(&out, io.Discard, false)}
	groups := []apptest.Group{
		{Fakes: nil, Tests: []apptest.Test{{Path: "/a/1.json"}, {Path: "/a/2.json"}}},
		{
			Fakes: []apptest.FakeAddress{{Name: "reg", Env: "Reg__BaseUrl", Port: 8001}},
			Tests: []apptest.Test{{Path: "/a/3.json"}},
		},
		{
			Fakes: []apptest.FakeAddress{{Name: "reg", Env: "Other__BaseUrl", Port: 8001}},
			Tests: []apptest.Test{{Path: "/a/4.json"}},
		},
	}
	outcomes := []groupOutcome{
		{
			err: nil,
			results: []apptest.Result{
				{File: "/work/1.json", Name: "One", OK: true},
				{File: "/work/2.json", Name: "Two", OK: false},
			},
		},
		{err: errAppStartupTimedOut, results: nil},
	}
	err := c.printAppTestSummary(groups, outcomes, "/a/test-results")
	if !errors.Is(err, errBrowserTestsFailed) || !strings.Contains(err.Error(), "3 of 4") {
		t.Fatalf("error = %v", err)
	}
	text := regexp.MustCompile("\x1b\\[[0-9;]*m").ReplaceAllString(out.String(), "")
	for _, want := range []string{
		"Browser tests: 1 passed, 3 failed (3 group(s))",
		"FAIL Two (2.json)",
		"group 2 (Reg__BaseUrl): 1 test(s) not run: app did not become reachable through localtest",
		"group 3 (Other__BaseUrl): not run, the run was stopped",
		"Results: /a/test-results",
	} {
		if !strings.Contains(text, want) {
			t.Errorf("summary lacks %q:\n%s", want, text)
		}
	}

	out.Reset()
	if err := c.printAppTestSummary(
		groups[:1],
		[]groupOutcome{{err: nil, results: []apptest.Result{{Name: "One", OK: true}}}},
		"/r",
	); err != nil {
		t.Fatalf("all passed: %v", err)
	}
}
