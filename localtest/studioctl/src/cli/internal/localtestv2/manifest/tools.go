package manifest

import (
	"fmt"
	"strings"
)

// Tools are the images a runner uses on request, beside the stack: no group selects them, env up never pulls or starts
// them. The command that needs one pulls it on first use.
type Tools struct {
	// BrowserTests is the browser-test runner's image (localtest/browser-tests in the research repository), which
	// studioctl app test runs.
	BrowserTests ToolImage `json:"browserTests"`
}

// ToolImage is a tool's image: its repository and tag, pinned like the containers' (bump-tag.sh moves a sha- tag).
type ToolImage struct {
	// Registry is the image repository, with the registry host.
	Registry string `json:"registry"`
	// Tag is the image tag (a digest may follow it).
	Tag string `json:"tag"`
}

// Image is the tool's image reference.
func (t ToolImage) Image() string {
	return t.Registry + ":" + t.Tag
}

func (m *Manifest) checkTools() error {
	t := m.Tools.BrowserTests
	if strings.TrimSpace(t.Registry) == "" || strings.Contains(t.Registry, " ") {
		return fmt.Errorf("%w: tools.browserTests.registry %q", errValue, t.Registry)
	}
	if strings.TrimSpace(t.Tag) == "" || strings.Contains(t.Tag, " ") {
		return fmt.Errorf("%w: tools.browserTests.tag %q", errValue, t.Tag)
	}
	return nil
}
