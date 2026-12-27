package apptest

import (
	"os"
	"path/filepath"
	"slices"
	"strings"
	"testing"

	"altinn.studio/devenv/pkg/container/types"
)

func write(t *testing.T, path, content string) {
	t.Helper()
	if err := os.MkdirAll(filepath.Dir(path), 0o755); err != nil {
		t.Fatal(err)
	}
	if err := os.WriteFile(path, []byte(content), 0o644); err != nil {
		t.Fatal(err)
	}
}

const (
	registry  = `"registry": { "env": "Registry__BaseUrl", "routes": { "GET /x": { "status": 200 } } }`
	receiver  = `"receiver": { "env": "Receiver__BaseUrl" }`
	otherVar  = `"registry": { "env": "Other__BaseUrl" }`
	testAppID = "ttd/app"
)

func testFile(fakes string) string {
	return `{ "name": "n", "app": "ttd/app", "fakes": {` + fakes + `}, "steps": [] }`
}

func TestFindSkipsWhatHoldsNoTests(t *testing.T) {
	dir := t.TempDir()
	write(t, filepath.Join(dir, "b.json"), testFile(""))
	write(t, filepath.Join(dir, "a.json"), testFile(""))
	write(t, filepath.Join(dir, "sub", "c.json"), testFile(""))
	write(t, filepath.Join(dir, SchemaFile), "{}")
	for _, skipped := range []string{"files", "expected", "node_modules", "test-results", ".hidden"} {
		write(t, filepath.Join(dir, skipped, "x.json"), "{}")
	}
	write(t, filepath.Join(dir, "notes.txt"), "")
	files, err := Find([]string{dir})
	if err != nil {
		t.Fatal(err)
	}
	want := []string{filepath.Join(dir, "a.json"), filepath.Join(dir, "b.json"), filepath.Join(dir, "sub", "c.json")}
	if !slices.Equal(files, want) {
		t.Fatalf("Find = %v, want %v", files, want)
	}
	if _, err := Find([]string{filepath.Join(dir, "notes.txt")}); err != nil {
		t.Fatalf("a file named is a test file: %v", err)
	}
	empty := filepath.Join(dir, "empty")
	if err := os.MkdirAll(filepath.Join(empty, "files"), 0o755); err != nil {
		t.Fatal(err)
	}
	if _, err := Find([]string{empty}); err == nil {
		t.Fatal("a folder without tests is an error")
	}
}

func TestGroupTestsBySetOfFakes(t *testing.T) {
	dir := t.TempDir()
	files := map[string]string{
		"1-none.json":     testFile(""),
		"2-both.json":     testFile(registry + "," + receiver),
		"3-reg.json":      testFile(registry),
		"4-both.json":     testFile(receiver + "," + registry),
		"5-other.json":    testFile(otherVar),
		"6-none.json":     testFile(""),
		"7-not-json.json": "{",
	}
	paths := make([]string, 0, len(files))
	for _, name := range slicesSortedKeys(files) {
		write(t, filepath.Join(dir, name), files[name])
		paths = append(paths, filepath.Join(dir, name))
	}
	groups := GroupTests(Read(paths))
	got := make([]string, 0, len(groups))
	for _, g := range groups {
		names := make([]string, 0, len(g.Tests))
		for _, tc := range g.Tests {
			names = append(names, filepath.Base(tc.Path))
		}
		got = append(got, g.Describe()+": "+strings.Join(names, " "))
	}
	want := []string{
		"no fakes: 1-none.json 6-none.json 7-not-json.json",
		"Receiver__BaseUrl, Registry__BaseUrl: 2-both.json 4-both.json",
		"Registry__BaseUrl: 3-reg.json",
		"Other__BaseUrl: 5-other.json",
	}
	if !slices.Equal(got, want) {
		t.Fatalf("groups:\n%s\nwant:\n%s", strings.Join(got, "\n"), strings.Join(want, "\n"))
	}
	if ports := []int{groups[1].Fakes[0].Port, groups[1].Fakes[1].Port}; !slices.Equal(ports, []int{8001, 8002}) {
		t.Fatalf("ports in name order from 8001: %v", ports)
	}
}

func slicesSortedKeys(m map[string]string) []string {
	keys := make([]string, 0, len(m))
	for k := range m {
		keys = append(keys, k)
	}
	slices.Sort(keys)
	return keys
}

func TestAppEnvPerAppMode(t *testing.T) {
	g := Group{
		Fakes: []FakeAddress{
			{Name: "receiver", Env: "Receiver__BaseUrl", Port: 8001},
			{Name: "registry", Env: "Registry__BaseUrl", Port: 8002},
		},
		Tests: nil,
	}
	inNetwork, err := g.AppEnv(true, "browser-tests-ttd-app", nil)
	if err != nil {
		t.Fatal(err)
	}
	if want := []string{
		"Receiver__BaseUrl=http://browser-tests-ttd-app:8001/",
		"Registry__BaseUrl=http://browser-tests-ttd-app:8002/",
	}; !slices.Equal(
		inNetwork,
		want,
	) {
		t.Fatalf("an app container: %v, want %v", inNetwork, want)
	}
	onHost, err := g.AppEnv(false, "browser-tests-ttd-app", map[int]int{8001: 41001, 8002: 41002})
	if err != nil {
		t.Fatal(err)
	}
	if want := []string{
		"Receiver__BaseUrl=http://127.0.0.1:41001/",
		"Registry__BaseUrl=http://127.0.0.1:41002/",
	}; !slices.Equal(
		onHost,
		want,
	) {
		t.Fatalf("an app on the host: %v, want %v", onHost, want)
	}
	if _, err := g.AppEnv(false, "a", map[int]int{8001: 1}); err == nil {
		t.Fatal("a fake without a published port is an error")
	}
}

func TestForeignTestsAndTestDirs(t *testing.T) {
	tests := []Test{
		{Path: "/a/x.json", App: testAppID, Fakes: nil},
		{Path: "/a/y.json", App: "TTD/App", Fakes: nil},
		{Path: "/b/z.json", App: "ttd/other", Fakes: nil},
		{Path: "/c/broken.json", App: "", Fakes: nil},
	}
	if got := ForeignTests(tests, testAppID); !slices.Equal(got, []string{"/b/z.json tests ttd/other"}) {
		t.Fatalf("ForeignTests = %v", got)
	}
	if got := TestDirs(tests, testAppID); !slices.Equal(got, []string{"/a"}) {
		t.Fatalf("TestDirs = %v", got)
	}
}

func runnerSpec(appRoot, results string, inNetwork bool, tests ...string) RunnerSpec {
	g := Group{Fakes: []FakeAddress{{Name: "registry", Env: "Registry__BaseUrl", Port: 8001}}, Tests: nil}
	for _, p := range tests {
		g.Tests = append(g.Tests, Test{Path: p, App: testAppID, Fakes: nil})
	}
	return RunnerSpec{
		Labels:            map[string]string{"l": "v"},
		Image:             DevImage,
		AppID:             testAppID,
		AppRoot:           appRoot,
		ResultsDir:        results,
		Origin:            "http://local.altinn.cloud:8000",
		Network:           "localtest-v2_network",
		User:              "1000:1000",
		UsernsMode:        "keep-id",
		Hosts:             []string{"local.altinn.cloud", "pdf.local.altinn.cloud"},
		Group:             g,
		Index:             2,
		TimeoutSeconds:    45,
		InNetwork:         inNetwork,
		IgnoreHTTPSErrors: true,
	}
}

func TestRunnerContainerForAnAppContainer(t *testing.T) {
	cfg, err := ContainerConfig(runnerSpec("/apps/app", "/apps/app/test-results", true,
		"/apps/app/browser-tests/a.json", "/elsewhere/t/b.json", "/elsewhere/t/c.json", "/other/d.json"))
	if err != nil {
		t.Fatal(err)
	}
	if cfg.Name != "localtest-v2-browser-tests-ttd-app" ||
		!slices.Equal(cfg.NetworkAliases, []string{"browser-tests-ttd-app"}) {
		t.Fatalf("name %s, aliases %v", cfg.Name, cfg.NetworkAliases)
	}
	if !slices.Equal(cfg.Networks, []string{"localtest-v2_network"}) || len(cfg.Ports) != 0 {
		t.Fatalf(
			"an app container reaches the runner on the network, nothing published: %v %v",
			cfg.Networks,
			cfg.Ports,
		)
	}
	if want := []string{
		"local.altinn.cloud:host-gateway",
		"pdf.local.altinn.cloud:host-gateway",
	}; !slices.Equal(
		cfg.ExtraHosts,
		want,
	) {
		t.Fatalf("hosts %v", cfg.ExtraHosts)
	}
	mounts := make([]string, 0, len(cfg.Volumes))
	for _, v := range cfg.Volumes {
		mounts = append(mounts, v.HostPath+":"+v.ContainerPath+map[bool]string{true: ":ro", false: ":rw"}[v.ReadOnly])
	}
	wantMounts := []string{
		"/apps/app:/work:ro", "/apps/app/test-results:/results:rw", "/elsewhere/t:/tests/1:ro", "/other:/tests/2:ro",
	}
	if !slices.Equal(mounts, wantMounts) {
		t.Fatalf("mounts %v, want %v", mounts, wantMounts)
	}
	want := []string{
		"run",
		"/work/browser-tests/a.json",
		"/tests/1/b.json",
		"/tests/1/c.json",
		"/tests/2/d.json",
		"--app-running",
		"--app-dir",
		"/work",
		"--base-url",
		"http://local.altinn.cloud:8000",
		"--fakes-listen",
		"0.0.0.0",
		"--fake-port",
		"registry=8001",
		"--control-dir",
		"/results/.control-2",
		"--artifacts",
		"/results",
		"--report",
		"/results/report-2.json",
		"--schema-out",
		"/results/.app-tests.schema.json",
		"--timeout",
		"45",
		"--ignore-https-errors",
	}
	if !slices.Equal(cfg.Command, want) {
		t.Fatalf("command:\n%v\nwant:\n%v", cfg.Command, want)
	}
	if cfg.User != "1000:1000" || cfg.UsernsMode != "keep-id" || !slices.Equal(cfg.Env, []string{"HOME=/tmp"}) ||
		!cfg.Detach {
		t.Fatalf("user %s %s env %v", cfg.User, cfg.UsernsMode, cfg.Env)
	}
}

func TestRunnerContainerForAnAppOnTheHostPublishesOnLoopback(t *testing.T) {
	cfg, err := ContainerConfig(runnerSpec("/apps/app", "/r", false, "/apps/app/browser-tests/a.json"))
	if err != nil {
		t.Fatal(err)
	}
	want := []types.PortMapping{{HostIP: "127.0.0.1", HostPort: "", ContainerPort: "8001", Protocol: "tcp"}}
	if !slices.Equal(cfg.Ports, want) {
		t.Fatalf("ports %v, want %v", cfg.Ports, want)
	}
	published := PublishedPorts([]types.PublishedPort{
		{HostIP: "127.0.0.1", HostPort: "41234", ContainerPort: "8001/tcp", Protocol: "tcp"},
		{HostIP: "127.0.0.1", HostPort: "", ContainerPort: "8002", Protocol: "tcp"},
	})
	if len(published) != 1 || published[8001] != 41234 {
		t.Fatalf("published %v", published)
	}
}

func TestResultsFolder(t *testing.T) {
	dir := filepath.Join(t.TempDir(), "results")
	if err := PrepareResults(dir); err != nil {
		t.Fatal(err)
	}
	write(t, filepath.Join(dir, "old", "failure.png"), "x")
	if err := PrepareResults(dir); err != nil {
		t.Fatal(err)
	}
	if _, err := os.Stat(filepath.Join(dir, "old")); !os.IsNotExist(err) {
		t.Fatal("an earlier run's results are removed")
	}
	foreign := t.TempDir()
	write(t, filepath.Join(foreign, "mine.txt"), "keep")
	if err := PrepareResults(foreign); err == nil {
		t.Fatal("a folder with files studioctl did not write is refused")
	}
	if _, err := os.Stat(filepath.Join(foreign, "mine.txt")); err != nil {
		t.Fatal("and left alone")
	}
}

func TestReportAndSchema(t *testing.T) {
	results := t.TempDir()
	write(
		t,
		ReportFile(results, 1),
		`{"origin":"o","results":[{"file":"/work/a.json","name":"A","ok":true,"steps":[]},{"file":"/work/b.json","name":"B","ok":false}]}`,
	)
	got, err := ReadReport(ReportFile(results, 1))
	if err != nil {
		t.Fatal(err)
	}
	if len(got) != 2 || !got[0].OK || got[1].OK || got[1].Name != "B" {
		t.Fatalf("report %+v", got)
	}
	tests := t.TempDir()
	unchanged := filepath.Join(t.TempDir(), "same")
	write(t, filepath.Join(unchanged, SchemaFile), "{\"s\":1}\n")
	if none, noneErr := CopySchema(results, []string{tests}); noneErr != nil || none != nil {
		t.Fatalf("no generated schema, nothing written: %v %v", none, noneErr)
	}
	write(t, SchemaOutFile(results), "{\"s\":1}\n")
	written, err := CopySchema(results, []string{tests, unchanged})
	if err != nil {
		t.Fatal(err)
	}
	if !slices.Equal(written, []string{filepath.Join(tests, SchemaFile)}) {
		t.Fatalf("written %v", written)
	}
}
