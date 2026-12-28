package manifest

import (
	"encoding/json"
	"errors"
	"slices"
	"strings"
	"testing"

	"altinn.studio/devenv/pkg/cabundle"
)

func TestTheEmbeddedManifestParses(t *testing.T) {
	t.Parallel()
	m, err := Default()
	if err != nil {
		t.Fatal(err)
	}
	if len(m.Names()) != 30 {
		t.Fatalf("%d containers, want 30", len(m.Names()))
	}
	want := []string{
		DefaultGroup, MinimalGroup, "dialogporten", "receipt", "correspondence", "arbeidsflate", "access-management",
		"monitoring",
	}
	if got := m.GroupNames(); !slices.Equal(got, want) {
		t.Fatalf("groups %v, want %v", got, want)
	}
	if got := m.AppFrontend.AssetBaseURL(); !strings.HasPrefix(got, "https://altinn.studio/designer/app-dist/9.") {
		t.Fatalf("app frontend %q, want a v9 version on app-dist", got)
	}
	// The runner's image is a research image like the stack's and carries the same pin (bump-tag.sh moves both).
	runner := m.Tools.BrowserTests
	if want := m.Containers["storage"].Tag; runner.Tag != want ||
		runner.Image() != "ghcr.io/ivarne-agent/localtest-research/localtest-browser-tests:"+want {
		t.Fatalf("browser-test runner %q, want localtest-browser-tests at the stack's pin %s", runner.Image(), want)
	}
}

// No group starts the browser-test runner: env up never pulls it (studioctl app test does, on first use).
func TestNoContainerIsTheBrowserTestRunner(t *testing.T) {
	t.Parallel()
	m := MustDefault()
	for _, name := range m.Names() {
		if m.Containers[name].Registry == m.Tools.BrowserTests.Registry {
			t.Fatalf("container %s runs the browser-test runner's image", name)
		}
	}
}

// mutated parses the embedded manifest after mutate has changed its JSON form.
func mutated(t *testing.T, mutate func(m map[string]any)) error {
	t.Helper()
	var m map[string]any
	if err := json.Unmarshal(manifestJSON, &m); err != nil {
		t.Fatal(err)
	}
	mutate(m)
	data, err := json.Marshal(m)
	if err != nil {
		t.Fatal(err)
	}
	_, err = Parse(data, bundle)
	return err
}

func containerNamed(m map[string]any, name string) map[string]any {
	c, ok := m["containers"].(map[string]any)[name].(map[string]any)
	if !ok {
		panic("no container " + name)
	}
	return c
}

func appFrontendOf(m map[string]any) map[string]any {
	a, ok := m["appFrontend"].(map[string]any)
	if !ok {
		panic("no appFrontend")
	}
	return a
}

func toolsOf(m map[string]any) map[string]any {
	t, ok := m["tools"].(map[string]any)
	if !ok {
		panic("no tools")
	}
	return t
}

func browserTestsOf(m map[string]any) map[string]any {
	b, ok := toolsOf(m)["browserTests"].(map[string]any)
	if !ok {
		panic("no tools.browserTests")
	}
	return b
}

func groupNamed(m map[string]any, name string) map[string]any {
	groups, ok := m["groups"].([]any)
	if !ok {
		panic("no groups")
	}
	for _, g := range groups {
		if obj, ok := g.(map[string]any); ok && obj["name"] == name {
			return obj
		}
	}
	panic("no group " + name)
}

func TestParseRefusesAnInvalidManifest(t *testing.T) {
	t.Parallel()
	cases := map[string]struct {
		mutate func(m map[string]any)
		want   error
	}{
		"unknown top-level key": {func(m map[string]any) { m["version"] = 2 }, errUnknownKey},
		"no appFrontend":        {func(m map[string]any) { delete(m, "appFrontend") }, errValue},
		"appFrontend distribution with a trailing slash": {
			func(m map[string]any) {
				appFrontendOf(m)["distribution"] = "https://altinn.studio/designer/app-dist/"
			},
			errValue,
		},
		"relative appFrontend distribution": {
			func(m map[string]any) { appFrontendOf(m)["distribution"] = "/app-frontend" },
			errValue,
		},
		"appFrontend version with a path": {
			func(m map[string]any) { appFrontendOf(m)["version"] = "9.0.0/../x" },
			errValue,
		},
		"unknown appFrontend key": {
			func(m map[string]any) { appFrontendOf(m)["latest"] = true },
			errUnknownKey,
		},
		"no tools":               {func(m map[string]any) { delete(m, "tools") }, errValue},
		"no browser-test runner": {func(m map[string]any) { m["tools"] = map[string]any{} }, errValue},
		"browser-test runner without a tag": {
			func(m map[string]any) { browserTestsOf(m)["tag"] = "" },
			errValue,
		},
		"browser-test runner registry with a space": {
			func(m map[string]any) { browserTestsOf(m)["registry"] = "ghcr.io/a b" },
			errValue,
		},
		"unknown tools key": {
			func(m map[string]any) { toolsOf(m)["k6"] = map[string]any{} },
			errUnknownKey,
		},
		"unknown browser-test runner key": {
			func(m map[string]any) { browserTestsOf(m)["port"] = 8001 },
			errUnknownKey,
		},
		"unknown container key": {
			func(m map[string]any) { containerNamed(m, "storage")["command"] = []any{"sh"} },
			errUnknownKey,
		},
		"unknown group key": {func(m map[string]any) { groupNamed(m, "receipt")["implies"] = []any{} }, errUnknownKey},
		"unknown dependency": {
			func(m map[string]any) { containerNamed(m, "storage")["dependsOn"] = []any{"blob-store"} },
			errReference,
		},
		"dependency on itself": {
			func(m map[string]any) { containerNamed(m, "storage")["dependsOn"] = []any{"storage"} },
			errReference,
		},
		"duplicate dependency": {
			func(m map[string]any) { containerNamed(m, "storage")["dependsOn"] = []any{"postgres", "postgres"} },
			errDuplicate,
		},
		"dependency cycle": {
			func(m map[string]any) { containerNamed(m, "postgres")["dependsOn"] = []any{"storage"} },
			errCycle,
		},
		"group naming an unknown container": {
			func(m map[string]any) { groupNamed(m, "receipt")["containers"] = []any{"kvittering"} },
			errReference,
		},
		"container no group reaches": {
			func(m map[string]any) {
				groupNamed(m, "receipt")["containers"] = []any{"storage"}
			},
			errUnreached,
		},
		"no default group": {
			func(m map[string]any) { groupNamed(m, DefaultGroup)["name"] = "standard" },
			errNoDefault,
		},
		"duplicate group": {
			func(m map[string]any) { groupNamed(m, "receipt")["name"] = "dialogporten" },
			errDuplicate,
		},
		"empty group":       {func(m map[string]any) { groupNamed(m, "receipt")["containers"] = []any{} }, errValue},
		"empty registry":    {func(m map[string]any) { containerNamed(m, "storage")["registry"] = "" }, errValue},
		"empty tag":         {func(m map[string]any) { containerNamed(m, "storage")["tag"] = " " }, errValue},
		"port out of range": {func(m map[string]any) { containerNamed(m, "storage")["port"] = 70000 }, errValue},
		"negative port":     {func(m map[string]any) { containerNamed(m, "storage")["port"] = -1 }, errValue},
		"health port out of range": {
			func(m map[string]any) { containerNamed(m, "platform-proxy")["healthPort"] = 70000 },
			errValue,
		},
		"health port of a tcp health": {
			func(m map[string]any) { containerNamed(m, "redis")["healthPort"] = 6380 },
			errValue,
		},
		"health neither a path nor tcp": {
			func(m map[string]any) { containerNamed(m, "storage")["health"] = "health" },
			errValue,
		},
		"otlpReceiver without a gRPC port": {
			func(m map[string]any) { containerNamed(m, "otel-files")["otlpReceiver"] = map[string]any{} },
			errValue,
		},
		"otlpReceiver gRPC port on the HTTP port": {
			func(m map[string]any) {
				containerNamed(m, "otel-files")["otlpReceiver"] = map[string]any{"grpcPort": 4318}
			},
			errValue,
		},
		"otlpReceiver with a fixed host port": {
			func(m map[string]any) {
				containerNamed(m, "otel-files")["otlpReceiver"] = map[string]any{"grpcPort": 4317, "hostPort": 4317}
			},
			errUnknownKey,
		},
		"unknown otlpReceiver key": {
			func(m map[string]any) {
				containerNamed(m, "otel-files")["otlpReceiver"] = map[string]any{"grpcPort": 4317, "http": 4318}
			},
			errUnknownKey,
		},
		"relative otlpReceiver output": {
			func(m map[string]any) {
				containerNamed(m, "otel-files")["otlpReceiver"] = map[string]any{
					"grpcPort": 4317,
					"output":   "telemetry",
				}
			},
			errValue,
		},
		"otlpReceiver output on a file's path": {
			func(m map[string]any) {
				containerNamed(m, "otel-files")["otlpReceiver"] = map[string]any{
					"grpcPort": 4317, "output": "/etc/otelcol-contrib/config.yaml",
				}
			},
			errDuplicate,
		},
		"two receivers in minimal mode": {
			func(m map[string]any) {
				groupNamed(m, MinimalGroup)["containers"] = []any{"localtest", "otel-files", "otel-collector"}
			},
			errReceivers,
		},
		"two receivers among the optional groups": {
			func(m map[string]any) {
				groupNamed(m, "receipt")["containers"] = []any{"receipt", "otel-files"}
			},
			errReceivers,
		},
		"caBundle with the variable in its envs": {
			func(m map[string]any) {
				containerNamed(m, "pdf3")["envs"] = map[string]any{cabundle.EnvStudioCABundle: "/ca.pem"}
			},
			errDuplicate,
		},
		"caBundle on a volume's path": {
			func(m map[string]any) {
				containerNamed(m, "storage")["caBundle"] = true
				containerNamed(m, "storage")["volumes"] = map[string]any{"storage-blobs": cabundle.ContainerPath}
			},
			errDuplicate,
		},
		"relative volume target": {
			func(m map[string]any) {
				containerNamed(m, "storage")["volumes"] = map[string]any{"storage-blobs": "data"}
			},
			errValue,
		},
	}
	for name, c := range cases {
		t.Run(name, func(t *testing.T) {
			t.Parallel()
			err := mutated(t, c.mutate)
			if !errors.Is(err, c.want) {
				t.Fatalf("got %v, want %v", err, c.want)
			}
			if !errors.Is(err, errInvalid) {
				t.Fatalf("%v does not wrap %v", err, errInvalid)
			}
		})
	}
}

func TestTheVolumeIDsCarryNoRuntimePrefixAndAreSharedByID(t *testing.T) {
	t.Parallel()
	m := MustDefault()
	want := []string{"correspondence-blobs", "localtest-data", "policy-store", "postgres-data", "storage-blobs"}
	if got := m.VolumeIDs(); !slices.Equal(got, want) {
		t.Fatalf("volume ids %v, want %v", got, want)
	}
	// One id is one volume: the PDP, Access Management and the Resource Registry share the policy store.
	for _, name := range []string{"authorization", "access-management", "resource-registry"} {
		if target, ok := m.Containers[name].Volumes["policy-store"]; !ok || target != "/policy-store" {
			t.Errorf("%s: policy-store at %q", name, target)
		}
	}
}

func TestParseRefusesAnInvalidVolumeID(t *testing.T) {
	t.Parallel()
	for _, id := range []string{
		"", "Storage-blobs", "storage_blobs", "storage blobs", "-storage", "storage-", "storage--blobs", "data/blobs",
		"storage.blobs",
	} {
		t.Run(id, func(t *testing.T) {
			t.Parallel()
			err := mutated(t, func(m map[string]any) {
				containerNamed(m, "storage")["volumes"] = map[string]any{id: "/data/blobs"}
			})
			if !errors.Is(err, errValue) || !errors.Is(err, errInvalid) {
				t.Fatalf("volume id %q: got %v, want %v", id, err, errValue)
			}
		})
	}
	for _, id := range []string{"blobs", "storage-blobs", "storage2-blobs-v2", "0"} {
		err := mutated(t, func(m map[string]any) {
			containerNamed(m, "storage")["volumes"] = map[string]any{id: "/data/blobs"}
		})
		if err != nil {
			t.Fatalf("volume id %q: %v", id, err)
		}
	}
}

func TestParseRefusesADuplicateContainerAndTrailingData(t *testing.T) {
	t.Parallel()
	dup := `{"groups":[{"name":"default","containers":["a"]}],"containers":{` +
		`"a":{"registry":"r","tag":"t"},"a":{"registry":"r","tag":"t"}}}`
	if _, err := Parse([]byte(dup), nil); !errors.Is(err, errDuplicate) {
		t.Fatalf("duplicate container: %v", err)
	}
	trailing := `{"groups":[{"name":"default","containers":["a"]}],"containers":{"a":{"registry":"r","tag":"t"}}} {}`
	if _, err := Parse([]byte(trailing), nil); !errors.Is(err, errValue) {
		t.Fatalf("trailing data: %v", err)
	}
}

func TestTheDefaultsApply(t *testing.T) {
	t.Parallel()
	m := MustDefault()
	localtest := m.Containers["localtest"]
	if localtest.HTTPPort() != DefaultPort || localtest.HealthCheck() != DefaultHealth || !localtest.IsHTTP() {
		t.Fatalf("localtest: port %d, health %q", localtest.HTTPPort(), localtest.HealthCheck())
	}
	postgres := m.Containers["postgres"]
	if postgres.HTTPPort() != 5432 || postgres.IsHTTP() {
		t.Fatalf("postgres: port %d, health %q", postgres.HTTPPort(), postgres.HealthCheck())
	}
	// Redis is the stack's own image, whose Dockerfile bakes the command in
	// (https://github.com/ivarne-agent/localtest-research/blob/main/localtest/redis/Dockerfile).
	const redisImage = "ghcr.io/ivarne-agent/localtest-research/localtest-redis:sha-"
	if got := m.Containers["redis"].Image(); !strings.HasPrefix(got, redisImage) {
		t.Fatalf("redis image %s", got)
	}
}

func TestSelectStartsTheRootsAndTheirDependenciesInOrder(t *testing.T) {
	t.Parallel()
	m := MustDefault()
	def := m.Select([]string{DefaultGroup})
	if len(def) != 14 {
		t.Fatalf("default: %d containers %v, want 14", len(def), def)
	}
	assertStartOrder(t, m, def)

	correspondence := m.Select([]string{DefaultGroup, "correspondence"})
	for _, want := range []string{"correspondence", "redis", "dialogporten-webapi", "dialogporten-service"} {
		if !slices.Contains(correspondence, want) {
			t.Errorf("--with correspondence leaves out %s: %v", want, correspondence)
		}
	}
	for _, unwanted := range []string{"dialogporten-graphql", "dialogporten-adapter"} {
		if slices.Contains(correspondence, unwanted) {
			t.Errorf("--with correspondence starts %s: %v", unwanted, correspondence)
		}
	}
	assertStartOrder(t, m, correspondence)

	all := m.Select(m.GroupNames())
	if len(all) != len(m.Names()) {
		t.Fatalf("every group: %d containers, want %d", len(all), len(m.Names()))
	}
	assertStartOrder(t, m, all)
	if len(m.Select(nil)) != 0 {
		t.Fatalf("no group selects %v", m.Select(nil))
	}
}

func TestTheMinimalGroupStartsTheFrontDoorStorageTheWorkflowEngineAndTheFilesCollector(t *testing.T) {
	t.Parallel()
	m := MustDefault()
	want := []string{"postgres", "storage", "localtest", "workflow-engine", "otel-files"}
	if got := m.Select([]string{MinimalGroup}); !slices.Equal(got, want) {
		t.Fatalf("minimal: %v, want %v", got, want)
	}
}

// The stack's OTLP receivers: the monitoring group's collector, and minimal mode's files collector, which alone writes
// to a folder on the host. Each selection a runner can start runs one at most (Parse refuses more).
func TestEachModeHasOneOTLPReceiver(t *testing.T) {
	t.Parallel()
	m := MustDefault()
	if got := m.Receivers(m.Select([]string{MinimalGroup})); !slices.Equal(got, []string{"otel-files"}) {
		t.Fatalf("minimal: receivers %v, want [otel-files]", got)
	}
	if got := m.Receivers(m.Select([]string{DefaultGroup})); len(got) != 0 {
		t.Fatalf("default: receivers %v, want none", got)
	}
	if got := m.Receivers(
		m.Select([]string{DefaultGroup, "monitoring"}),
	); !slices.Equal(
		got,
		[]string{"otel-collector"},
	) {
		t.Fatalf("monitoring: receivers %v, want [otel-collector]", got)
	}
	files, collector := m.Containers["otel-files"].OTLPReceiver, m.Containers["otel-collector"].OTLPReceiver
	if *files != (OTLPReceiver{Output: "/telemetry", GRPCPort: 4317, Published: true}) ||
		*collector != (OTLPReceiver{Output: "", GRPCPort: 4317, Published: true}) {
		t.Fatalf("receivers %+v and %+v", *files, *collector)
	}
}

func assertStartOrder(t *testing.T, m *Manifest, order []string) {
	t.Helper()
	for i, name := range order {
		for _, dep := range m.Containers[name].DependsOn {
			j := slices.Index(order, dep)
			if j < 0 || j > i {
				t.Fatalf("%s starts before its dependency %s: %v", name, dep, order)
			}
		}
	}
}

// The manifest's values are the container's own: the services__ variables are the runner's, and nothing but the public
// origin's placeholders is resolved.
func TestTheEnvironmentIsTheContainersOwn(t *testing.T) {
	t.Parallel()
	m := MustDefault()
	for _, name := range m.Names() {
		passwords := Passwords{}
		for _, role := range m.RoleNames() {
			passwords[role] = "secret"
		}
		for key, value := range m.Envs(name, m.Origin("origin.test", 18000), passwords) {
			if strings.Contains(value, "{{") || strings.HasPrefix(key, "services__") {
				t.Errorf("%s: %s=%s is not a resolved value of the container's own", name, key, value)
			}
			if strings.Contains(value, "local.altinn.cloud") || strings.Contains(value, ":8000") {
				t.Errorf("%s: %s=%s names the default origin instead of a placeholder", name, key, value)
			}
		}
	}
}

// The research images change only together, by bump-tag.sh, which rewrites every sha- tag
// (https://github.com/ivarne-agent/localtest-research/blob/main/localtest/tools/bump-tag.sh).
func TestTheResearchImagesShareOnePin(t *testing.T) {
	t.Parallel()
	m := MustDefault()
	tags := map[string]bool{}
	for _, name := range m.Names() {
		c := m.Containers[name]
		if strings.HasPrefix(c.Registry, "ghcr.io/ivarne-agent/localtest-research/") {
			if !strings.HasPrefix(c.Tag, "sha-") {
				t.Errorf("%s: tag %s is not a sha- pin", name, c.Tag)
			}
			tags[c.Tag] = true
		}
	}
	if len(tags) != 1 {
		t.Fatalf("research image tags %v, want one", tags)
	}
}

// The platform proxy answers its probes on a port of its own: the health check goes there, the services__ variable to
// the apps' port.
func TestTheHealthCheckUsesTheHealthPort(t *testing.T) {
	t.Parallel()
	m, err := Default()
	if err != nil {
		t.Fatal(err)
	}
	proxy := m.Containers["platform-proxy"]
	if proxy.HTTPPort() != 5040 || proxy.HealthCheckPort() != 5041 || proxy.HealthCheck() != "/health/live" {
		t.Fatalf(
			"platform-proxy: port %d, health %d %s",
			proxy.HTTPPort(),
			proxy.HealthCheckPort(),
			proxy.HealthCheck(),
		)
	}
	if storage := m.Containers["storage"]; storage.HealthCheckPort() != storage.HTTPPort() {
		t.Fatalf("storage's health port %d, want its port %d", storage.HealthCheckPort(), storage.HTTPPort())
	}
}
