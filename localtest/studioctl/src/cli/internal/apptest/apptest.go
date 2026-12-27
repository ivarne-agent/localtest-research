// Package apptest is what studioctl app test decides before anything runs: which test files there are, which app and
// fakes each declares, how the tests are grouped by the environment the app needs, and the browser-test runner's
// container for a group. The runner is localtest/browser-tests of the research repository (its image); the test format
// and the rules are its spec (spec/semantics.md, "The app" and "Fakes").
package apptest

import (
	"encoding/json"
	"errors"
	"fmt"
	"maps"
	"os"
	"path/filepath"
	"slices"
	"strconv"
	"strings"
)

// DefaultTestsDir is where an app's browser tests are when no path is given, relative to the app's root.
const DefaultTestsDir = "browser-tests"

// DefaultResultsDir is where reports, traces and screenshots go when no folder is given, relative to the app's root.
// The runner never reads tests below a folder of this name.
const DefaultResultsDir = "test-results"

// skippedDir reports a folder beside tests that holds no tests: uploads, expected documents, results, and a folder
// whose name starts with a dot (the runner's findTestFiles skips the same).
func skippedDir(name string) bool {
	switch name {
	case "files", "expected", "node_modules", DefaultResultsDir:
		return true
	}
	return strings.HasPrefix(name, ".")
}

var errNoTests = errors.New("no test files")

// Fake is a fake a test declares: the app's variable it is given as.
type Fake struct {
	Env string `json:"env"`
}

// Test is a test file as studioctl reads it: the app it tests and its fakes. A file that is not a JSON object with an
// app goes to the runner as it is, which reports it.
type Test struct {
	Fakes map[string]Fake `json:"fakes"`
	Path  string          `json:"-"`
	App   string          `json:"app"`
}

// Find lists the test files of the given files and folders: a file as it is, a folder's *.json files that are not
// *.schema.json, recursively, in name order.
func Find(paths []string) ([]string, error) {
	var files []string
	for _, p := range paths {
		found, err := find(p)
		if err != nil {
			return nil, err
		}
		files = append(files, found...)
	}
	if len(files) == 0 {
		return nil, fmt.Errorf("%w in %s", errNoTests, strings.Join(paths, ", "))
	}
	return files, nil
}

func find(p string) ([]string, error) {
	abs, err := filepath.Abs(p)
	if err != nil {
		return nil, fmt.Errorf("resolve %s: %w", p, err)
	}
	info, err := os.Stat(abs)
	if err != nil {
		return nil, fmt.Errorf("test path: %w", err)
	}
	if !info.IsDir() {
		return []string{abs}, nil
	}
	entries, err := os.ReadDir(abs)
	if err != nil {
		return nil, fmt.Errorf("read %s: %w", abs, err)
	}
	var files []string
	for _, e := range entries {
		full := filepath.Join(abs, e.Name())
		switch {
		case e.IsDir():
			if skippedDir(e.Name()) {
				continue
			}
			sub, err := find(full)
			if err != nil {
				return nil, err
			}
			files = append(files, sub...)
		case strings.HasSuffix(e.Name(), ".json") && !strings.HasSuffix(e.Name(), ".schema.json"):
			files = append(files, full)
		}
	}
	return files, nil
}

// Read reads the app and the fakes of each file.
func Read(files []string) []Test {
	tests := make([]Test, 0, len(files))
	for _, f := range files {
		t := Test{Fakes: nil, Path: f, App: ""}
		//nolint:gosec // G304: the test files the developer names.
		if data, err := os.ReadFile(f); err == nil {
			if json.Unmarshal(data, &t) != nil {
				t = Test{Fakes: nil, Path: f, App: ""}
			}
		}
		t.Path = f
		tests = append(tests, t)
	}
	return tests
}

// FakeAddress is one fake of a group: its name, the app's variable and the runner container's port it listens on.
type FakeAddress struct {
	Name string
	Env  string
	Port int
}

// Group is tests that need the same environment for the app: the same fakes (name and variable). Each group gets an
// app start of its own.
type Group struct {
	Fakes []FakeAddress
	Tests []Test
}

// FirstFakePort is the runner container's port of a group's first fake (in name order); the next fake has the next
// port. They are ports inside the container: on the host only a process app needs them, published on free ports.
const FirstFakePort = 8001

// GroupTests groups tests by their fakes, in the order of each group's first test.
func GroupTests(tests []Test) []Group {
	var groups []Group
	index := map[string]int{}
	for _, t := range tests {
		key := groupKey(t.Fakes)
		i, ok := index[key]
		if !ok {
			i = len(groups)
			index[key] = i
			groups = append(groups, Group{Fakes: addresses(t.Fakes), Tests: nil})
		}
		groups[i].Tests = append(groups[i].Tests, t)
	}
	return groups
}

func groupKey(fakes map[string]Fake) string {
	parts := make([]string, 0, len(fakes))
	for _, name := range slices.Sorted(maps.Keys(fakes)) {
		parts = append(parts, name+"="+fakes[name].Env)
	}
	return strings.Join(parts, "\n")
}

func addresses(fakes map[string]Fake) []FakeAddress {
	out := make([]FakeAddress, 0, len(fakes))
	for i, name := range slices.Sorted(maps.Keys(fakes)) {
		out = append(out, FakeAddress{Name: name, Env: fakes[name].Env, Port: FirstFakePort + i})
	}
	return out
}

// Describe names a group's variables for the output: "no fakes", or each variable.
func (g Group) Describe() string {
	if len(g.Fakes) == 0 {
		return "no fakes"
	}
	vars := make([]string, 0, len(g.Fakes))
	for _, f := range g.Fakes {
		vars = append(vars, f.Env)
	}
	return strings.Join(vars, ", ")
}

// AppEnv is the variables the app is started with for the group: each fake's variable at its address. An app container
// on the stack's network reaches the runner at its alias and the fake's port; an app on the host reaches only what the
// runner container publishes, on loopback (published: the container port's host port).
func (g Group) AppEnv(inNetwork bool, alias string, published map[int]int) ([]string, error) {
	env := make([]string, 0, len(g.Fakes))
	for _, f := range g.Fakes {
		host, port := alias, f.Port
		if !inNetwork {
			p, ok := published[f.Port]
			if !ok {
				return nil, fmt.Errorf("%w: port %d of fake %s", errNotPublished, f.Port, f.Name)
			}
			host, port = loopback, p
		}
		env = append(env, f.Env+"=http://"+host+":"+strconv.Itoa(port)+"/")
	}
	return env, nil
}

var errNotPublished = errors.New("the browser-test runner did not publish a port")

// loopback is where the runner container publishes a fake's port for an app on the host: never another interface.
const loopback = "127.0.0.1"

// ForeignTests lists the tests whose app is not appID (files that name no app are the runner's to report).
func ForeignTests(tests []Test, appID string) []string {
	var out []string
	for _, t := range tests {
		if t.App != "" && !strings.EqualFold(t.App, appID) {
			out = append(out, t.Path+" tests "+t.App)
		}
	}
	return out
}

// TestDirs are the folders holding tests of appID, where the per-app schema goes.
func TestDirs(tests []Test, appID string) []string {
	var dirs []string
	for _, t := range tests {
		if strings.EqualFold(t.App, appID) && !slices.Contains(dirs, filepath.Dir(t.Path)) {
			dirs = append(dirs, filepath.Dir(t.Path))
		}
	}
	return dirs
}
