package app

import (
	"errors"
	"strings"
	"testing"
)

// An app of another org than the stack's service owner is refused before it runs, with both orgs and the command that
// starts the stack for the app's org; against the localtest runtime every app runs.
func TestAnAppOfAnotherOrgIsRefusedWithTheCommandForItsOrg(t *testing.T) {
	t.Parallel()
	stack := &stackRun{serviceOwner: "ttd"}
	if err := checkServiceOwner("ttd/frontend-test", stack); err != nil {
		t.Fatalf("an app of the stack's owner: %v", err)
	}
	if err := checkServiceOwner("skd/some-app", nil); err != nil {
		t.Fatalf("against the localtest runtime: %v", err)
	}
	err := checkServiceOwner("skd/some-app", stack)
	if !errors.Is(err, errOtherServiceOwner) {
		t.Fatalf("got %v", err)
	}
	for _, want := range []string{"skd/some-app", "app of skd", "service owner ttd", "studioctl env up -r localtest-v2 --service-owner skd"} {
		if !strings.Contains(err.Error(), want) {
			t.Errorf("%q does not say %q", err, want)
		}
	}
	minimal := &stackRun{serviceOwner: "digdir", minimal: true}
	if err := checkServiceOwner(
		"ttd/x",
		minimal,
	); err == nil ||
		!strings.Contains(err.Error(), "env up -r localtest-v2 --minimal --service-owner ttd") {
		t.Fatalf("minimal mode: %v", err)
	}
}
