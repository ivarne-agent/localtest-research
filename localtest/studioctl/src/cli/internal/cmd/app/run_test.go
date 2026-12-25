package app_test

import (
	"context"
	"errors"
	"fmt"
	"os"
	"path/filepath"
	"runtime"
	"slices"
	"strings"
	"testing"

	"altinn.studio/devenv/pkg/container"
	containermock "altinn.studio/devenv/pkg/container/mock"
	"altinn.studio/devenv/pkg/container/types"
	containerbackend "altinn.studio/devenv/pkg/resource/executor/container"
	"altinn.studio/studioctl/internal/appcontainers"
	"altinn.studio/studioctl/internal/appsecrets"
	appsvc "altinn.studio/studioctl/internal/cmd/app"
	"altinn.studio/studioctl/internal/config"
	repocontext "altinn.studio/studioctl/internal/context"
	"altinn.studio/studioctl/internal/envtopology"
	"altinn.studio/studioctl/internal/localtestv2"
)

func defaultTopology() envtopology.Local {
	return envtopology.NewLocal("8000")
}

func testService() *appsvc.Service {
	return appsvc.NewService(&config.Config{Version: config.NewVersion("test-version")})
}

// testRunService is a service that can place an app's secrets directory. Building a run or env spec creates
// that directory, so every spec test needs a home to place it under.
func testRunService(t *testing.T) *appsvc.Service {
	t.Helper()

	return appsvc.NewService(&config.Config{Home: t.TempDir(), Version: config.NewVersion("test-version")})
}

// assertIsDir checks that a directory the app is about to be pointed at is there already.
func assertIsDir(t *testing.T, dir string) {
	t.Helper()

	info, err := os.Stat(dir)
	if err != nil || !info.IsDir() {
		t.Fatalf("%s is not a directory: %v", dir, err)
	}
}

func TestBuildDockerRunSpec_UsesImageTagOverride(t *testing.T) {
	t.Parallel()

	want := "ghcr.io/altinn/altinn-studio/app:frontend-test"

	appPath := t.TempDir()
	writeAppMetadata(t, appPath, `{"id":"ttd/test-app"}`)

	spec, err := testRunService(t).BuildDockerRunSpec(t.Context(), repocontext.Detection{
		AppRoot:   appPath,
		InAppRepo: true,
	}, nil, defaultTopology(), appsvc.DockerRunOptions{ImageTag: want})
	if err != nil {
		t.Fatalf("BuildDockerRunSpec() error = %v", err)
	}

	if spec.Config.Image != want {
		t.Fatalf("Config.Image = %q, want %q", spec.Config.Image, want)
	}
}

func TestBuildDotnetRunSpec_BindsNativeAppPort(t *testing.T) {
	t.Parallel()

	appPath := t.TempDir()
	writeAppMetadata(t, appPath, `{"id":"ttd/test-app"}`)
	projectPath := writeAppProject(t, appPath)
	spec, err := testRunService(t).BuildDotnetRunSpec(
		t.Context(),
		appPath,
		nil,
		nil,
		defaultTopology(),
		appsvc.DotnetRunOptions{},
	)
	if err != nil {
		t.Fatalf("BuildDotnetRunSpec() error = %v", err)
	}

	if spec.ProjectPath != projectPath {
		t.Fatalf("ProjectPath = %q, want %q", spec.ProjectPath, projectPath)
	}
	if spec.Dir != filepath.Dir(projectPath) {
		t.Fatalf("Dir = %q, want %q", spec.Dir, filepath.Dir(projectPath))
	}
	assertEqualStrings(t, "BuildArgs", spec.BuildArgs, []string{"build", projectPath})
	assertEqualStrings(t, "TargetPathArgs", spec.TargetPathArgs, []string{
		"msbuild",
		projectPath,
		"-getProperty:TargetPath",
	})
	if spec.BaseURL != "http://127.0.0.1:5005" {
		t.Fatalf("BaseURL = %q, want %q", spec.BaseURL, "http://127.0.0.1:5005")
	}
	if spec.Port != 5005 {
		t.Fatalf("Port = %d, want 5005", spec.Port)
	}
}

func TestBuildDotnetRunSpec_RandomHostPortAsksKestrelToSelectPort(t *testing.T) {
	t.Parallel()

	appPath := t.TempDir()
	writeAppMetadata(t, appPath, `{"id":"ttd/test-app"}`)
	writeAppProject(t, appPath)
	spec, err := testRunService(t).BuildDotnetRunSpec(
		t.Context(),
		appPath,
		[]string{"--seed", "1"},
		nil,
		defaultTopology(),
		appsvc.DotnetRunOptions{RandomHostPort: true},
	)
	if err != nil {
		t.Fatalf("BuildDotnetRunSpec() error = %v", err)
	}

	assertEnvContainsAll(t, spec.Env, []string{
		"Kestrel__EndPoints__Http__Url=http://127.0.0.1:0",
	})
	assertEqualStrings(t, "AppArgs", spec.AppArgs, []string{"--seed", "1"})
	if spec.BaseURL != "http://127.0.0.1:0" {
		t.Fatalf("BaseURL = %q, want %q", spec.BaseURL, "http://127.0.0.1:0")
	}
	if spec.Port != 0 {
		t.Fatalf("Port = %d, want 0", spec.Port)
	}
}

func TestDotnetAppRunCommand(t *testing.T) {
	t.Parallel()

	command, args := appsvc.DotnetAppRunCommand("/apps/bin/App.dll", []string{"--seed", "1"})
	if command != "dotnet" {
		t.Fatalf("command = %q, want dotnet", command)
	}
	assertEqualStrings(t, "dll args", args, []string{"/apps/bin/App.dll", "--seed", "1"})

	command, args = appsvc.DotnetAppRunCommand("/apps/bin/App", []string{"--seed", "1"})
	if command != "/apps/bin/App" {
		t.Fatalf("command = %q, want /apps/bin/App", command)
	}
	assertEqualStrings(t, "executable args", args, []string{"--seed", "1"})
}

func TestResolveRunTarget_ReadsAppID(t *testing.T) {
	t.Parallel()

	appPath := t.TempDir()
	writeAppMetadata(t, appPath, `{"id":"ttd/test-app"}`)

	target, err := testService().ResolveRunTarget(t.Context(), appPath)
	if err != nil {
		t.Fatalf("ResolveRunTarget() error = %v", err)
	}
	if target.AppID != "ttd/test-app" {
		t.Fatalf("AppID = %q, want %q", target.AppID, "ttd/test-app")
	}
	if target.Detection.AppRoot != appPath {
		t.Fatalf("AppRoot = %q, want %q", target.Detection.AppRoot, appPath)
	}
}

func TestResolveRunTarget_RejectsInvalidAppID(t *testing.T) {
	t.Parallel()

	appPath := t.TempDir()
	writeAppMetadata(t, appPath, `{"id":"invalid"}`)

	_, err := testService().ResolveRunTarget(t.Context(), appPath)
	if err == nil {
		t.Fatal("ResolveRunTarget() error = nil, want error")
	}
}

func assertEnvContainsAll(t *testing.T, env, want []string) {
	t.Helper()

	seen := make(map[string]struct{}, len(env))
	for _, value := range env {
		seen[value] = struct{}{}
	}
	for _, expected := range want {
		if _, ok := seen[expected]; !ok {
			t.Fatalf("env does not contain %q\n%v", expected, env)
		}
	}
}

func assertEqualStrings(t *testing.T, name string, got, want []string) {
	t.Helper()

	if len(got) != len(want) {
		t.Fatalf("%s = %v, want %v", name, got, want)
	}
	for i := range got {
		if got[i] != want[i] {
			t.Fatalf("%s = %v, want %v", name, got, want)
		}
	}
}

func writeAppMetadata(t *testing.T, appPath, content string) {
	t.Helper()

	configDir := filepath.Join(appPath, "App", "config")
	if err := os.MkdirAll(configDir, 0o755); err != nil {
		t.Fatalf("MkdirAll() error = %v", err)
	}
	metadataPath := filepath.Join(configDir, "applicationmetadata.json")
	if err := os.WriteFile(metadataPath, []byte(content), 0o644); err != nil {
		t.Fatalf("WriteFile() error = %v", err)
	}
}

func writeAppProject(t *testing.T, appPath string) string {
	t.Helper()

	projectDir := filepath.Join(appPath, "App")
	if err := os.MkdirAll(projectDir, 0o755); err != nil {
		t.Fatalf("MkdirAll() error = %v", err)
	}
	projectPath := filepath.Join(projectDir, "App.csproj")
	if err := os.WriteFile(projectPath, []byte(`<Project Sdk="Microsoft.NET.Sdk.Web" />`), 0o644); err != nil {
		t.Fatalf("WriteFile() error = %v", err)
	}
	return projectPath
}

func TestBuildDotnetRunSpec_NamesTheProvisionedSecrets(t *testing.T) {
	t.Parallel()

	appPath := t.TempDir()
	writeAppMetadata(t, appPath, `{"id":"ttd/test-app"}`)
	writeAppProject(t, appPath)
	home := t.TempDir()
	service := appsvc.NewService(&config.Config{Home: home, Version: config.NewVersion("test-version")})

	spec, err := service.BuildDotnetRunSpec(
		t.Context(),
		appPath,
		nil,
		nil,
		defaultTopology(),
		appsvc.DotnetRunOptions{},
	)
	if err != nil {
		t.Fatalf("BuildDotnetRunSpec() error = %v", err)
	}

	want := filepath.Join(home, "apps", "ttd", "test-app", "runtime", "provisioned-secrets")
	if spec.SecretsDir != want {
		t.Fatalf("SecretsDir = %q, want %q", spec.SecretsDir, want)
	}
	// The directory the app is pointed at is there before the app is, whether or not anything has been
	// stored in it. `studioctl app env` builds this same spec, so an app started from an IDE finds it too.
	assertIsDir(t, want)
}

func TestBuildDotnetRunSpec_ProvisionsTheDevelopmentAppCodes(t *testing.T) {
	t.Parallel()

	// The app reads its callback verification codes from the secrets directory at startup, so building the
	// run - which is also what `studioctl app env` does for an app started with `dotnet run` - puts them there.
	appPath := t.TempDir()
	writeAppMetadata(t, appPath, `{"id":"ttd/test-app"}`)
	writeAppProject(t, appPath)
	home := t.TempDir()
	service := appsvc.NewService(&config.Config{Home: home, Version: config.NewVersion("test-version")})

	spec, err := service.BuildDotnetRunSpec(
		t.Context(),
		appPath,
		nil,
		nil,
		defaultTopology(),
		appsvc.DotnetRunOptions{},
	)
	if err != nil {
		t.Fatalf("BuildDotnetRunSpec() error = %v", err)
	}

	assertAppCodesProvisioned(t, spec.SecretsDir)
}

// The app does not start without its callback verification codes, so failing to write them is a failure to
// build the run - not something to carry on past and let the app discover.
func TestBuildDotnetRunSpec_FailsWhenTheAppCodesCannotBeWritten(t *testing.T) {
	t.Parallel()
	if runtime.GOOS == "windows" {
		// The atomic writer's Windows replace moves whatever is in the way aside, directory included, so the
		// write succeeds there; only the Unix rename refuses a directory at the target.
		t.Skip("a directory in the way of the app codes file is replaced on Windows")
	}

	appPath := t.TempDir()
	writeAppMetadata(t, appPath, `{"id":"ttd/test-app"}`)
	writeAppProject(t, appPath)
	home := t.TempDir()
	// A directory where the app codes file belongs: nothing can replace it with a file.
	blocked := filepath.Join(home, "apps", "ttd", "test-app", "runtime", "provisioned-secrets", "app-codes.json")
	if err := os.MkdirAll(blocked, 0o700); err != nil {
		t.Fatalf("MkdirAll() error = %v", err)
	}
	service := appsvc.NewService(&config.Config{Home: home, Version: config.NewVersion("test-version")})

	_, err := service.BuildDotnetRunSpec(
		t.Context(),
		appPath,
		nil,
		nil,
		defaultTopology(),
		appsvc.DotnetRunOptions{},
	)
	if err == nil {
		t.Fatal("BuildDotnetRunSpec() error = nil, want an error provisioning the app secrets")
	}
}

// A run without a secrets directory is not a run studioctl can start: the app would be left without the
// files studioctl provisions for it and without the variables the app libraries require. Both specs
// therefore fail rather than quietly leave the directory unnamed - whether there is nowhere to put it, or
// nothing to name it after.
func TestBuildRunSpecs_FailWithoutSomewhereToPlaceTheSecretsDirectory(t *testing.T) {
	t.Parallel()

	appPath := t.TempDir()
	writeAppMetadata(t, appPath, `{"id":"ttd/test-app"}`)
	writeAppProject(t, appPath)

	// No studioctl home: nowhere to place the directory.
	_, err := testService().BuildDotnetRunSpec(
		t.Context(),
		appPath,
		nil,
		nil,
		defaultTopology(),
		appsvc.DotnetRunOptions{},
	)
	if err == nil {
		t.Fatal("BuildDotnetRunSpec() error = nil, want an error naming the secrets directory")
	}
	_, err = testService().BuildDockerRunSpec(t.Context(), repocontext.Detection{
		AppRoot:   appPath,
		InAppRepo: true,
	}, nil, defaultTopology(), appsvc.DockerRunOptions{})
	if err == nil {
		t.Fatal("BuildDockerRunSpec() error = nil, want an error naming the secrets directory")
	}
}

func TestBuildRunSpecs_FailWithoutAnAppIDToNameTheSecretsDirectoryAfter(t *testing.T) {
	t.Parallel()

	appPath := t.TempDir()
	writeAppProject(t, appPath)

	// No application metadata: nothing to key the directory on.
	_, err := testRunService(t).BuildDotnetRunSpec(
		t.Context(),
		appPath,
		nil,
		nil,
		defaultTopology(),
		appsvc.DotnetRunOptions{},
	)
	if err == nil {
		t.Fatal("BuildDotnetRunSpec() error = nil, want an error reading the app id")
	}
	_, err = testRunService(t).BuildDockerRunSpec(t.Context(), repocontext.Detection{
		AppRoot:   appPath,
		InAppRepo: true,
	}, nil, defaultTopology(), appsvc.DockerRunOptions{})
	if err == nil {
		t.Fatal("BuildDockerRunSpec() error = nil, want an error reading the app id")
	}
}

func TestBuildDockerRunSpec_MountsTheSecretsDirectoryWhereADeployedAppFindsIt(t *testing.T) {
	t.Parallel()

	appPath := t.TempDir()
	writeAppMetadata(t, appPath, `{"id":"ttd/test-app"}`)
	home := t.TempDir()
	service := appsvc.NewService(&config.Config{Home: home, Version: config.NewVersion("test-version")})

	spec, err := service.BuildDockerRunSpec(t.Context(), repocontext.Detection{
		AppRoot:   appPath,
		InAppRepo: true,
	}, nil, defaultTopology(), appsvc.DockerRunOptions{})
	if err != nil {
		t.Fatalf("BuildDockerRunSpec() error = %v", err)
	}

	want := filepath.Join(home, "apps", "ttd", "test-app", "runtime", "provisioned-secrets")
	if spec.SecretsDir != want {
		t.Fatalf("SecretsDir = %q, want %q", spec.SecretsDir, want)
	}
	// The host side of the mount exists before the container does, so the runtime never creates it - on
	// Linux as root, where everything else under the studioctl home is the developer's - and the container
	// reads its callback verification codes from the mounted directory, so they are in it already, exactly
	// as for a native run.
	assertIsDir(t, want)
	assertAppCodesProvisioned(t, spec.SecretsDir)
	wantKeys := filepath.Join(home, "apps", "ttd", "test-app", "keys")
	if spec.KeysDir != wantKeys {
		t.Fatalf("KeysDir = %q, want %q", spec.KeysDir, wantKeys)
	}
	if len(spec.Config.Volumes) != 3 {
		t.Fatalf("Volumes = %+v, want the runtime directory, secrets and keys mounts", spec.Config.Volumes)
	}
	runtimeDir, secrets, keys := spec.Config.Volumes[0], spec.Config.Volumes[1], spec.Config.Volumes[2]
	if runtimeDir.HostPath != filepath.Dir(want) || runtimeDir.ContainerPath != "/mnt/altinn-runtime" ||
		!runtimeDir.ReadOnly {
		t.Fatalf(
			"runtime directory mount = %+v, want %s read-only at /mnt/altinn-runtime",
			runtimeDir,
			filepath.Dir(want),
		)
	}
	if secrets.HostPath != want || secrets.ContainerPath != "/mnt/app-secrets" || !secrets.ReadOnly {
		t.Fatalf("secrets mount = %+v, want %s read-only at /mnt/app-secrets", secrets, want)
	}
	if keys.HostPath != wantKeys || keys.ContainerPath != "/mnt/keys" || keys.ReadOnly {
		t.Fatalf("keys mount = %+v, want %s writable at /mnt/keys", keys, wantKeys)
	}
}

func TestPrepareDockerRun_RunsAsTheDeveloperAndAdaptsToTheRuntime(t *testing.T) {
	t.Parallel()

	// Each runtime gets a fresh spec, as each run does, so one case's relabelling can't satisfy another's.
	newSpec := func(t *testing.T) (*appsvc.Service, appsvc.DockerRunSpec) {
		t.Helper()
		appPath := t.TempDir()
		writeAppMetadata(t, appPath, `{"id":"ttd/test-app"}`)
		service := appsvc.NewService(&config.Config{Home: t.TempDir(), Version: config.NewVersion("test-version")})
		spec, err := service.BuildDockerRunSpec(t.Context(), repocontext.Detection{
			AppRoot:   appPath,
			InAppRepo: true,
		}, nil, defaultTopology(), appsvc.DockerRunOptions{})
		if err != nil {
			t.Fatalf("BuildDockerRunSpec() error = %v", err)
		}
		return service, spec
	}

	// Rootless podman with SELinux: keep the developer's uid inside, relabel the bind mounts.
	service, spec := newSpec(t)
	podman := containermock.New()
	podman.ToolchainFunc = func() types.ContainerToolchain {
		return types.ContainerToolchain{Platform: types.PlatformPodman}
	}
	podman.DetailsFunc = func(context.Context) types.RuntimeDetails { return types.RuntimeDetails{SELinux: true} }
	if err := service.PrepareDockerRun(t.Context(), &spec, podman); err != nil {
		t.Fatalf("PrepareDockerRun() error = %v", err)
	}
	for _, dir := range []string{spec.SecretsDir, spec.KeysDir} {
		if info, statErr := os.Stat(dir); statErr != nil || !info.IsDir() {
			t.Fatalf("%s was not created before the mount: %v", dir, statErr)
		}
	}
	assertRunsAsTheDeveloper(t, spec, "keep-id")
	assertMountsRelabelled(t, spec, types.SELinuxRelabelShared)

	// Docker: same user, no userns mode, no relabelling, and no need to ask the runtime about SELinux.
	service, spec = newSpec(t)
	docker := containermock.New()
	docker.ToolchainFunc = func() types.ContainerToolchain {
		return types.ContainerToolchain{Platform: types.PlatformDocker}
	}
	docker.DetailsFunc = func(context.Context) types.RuntimeDetails {
		t.Error("Details() called for Docker")
		return types.RuntimeDetails{}
	}
	if err := service.PrepareDockerRun(t.Context(), &spec, docker); err != nil {
		t.Fatalf("PrepareDockerRun() error = %v", err)
	}
	assertRunsAsTheDeveloper(t, spec, "")
	assertMountsRelabelled(t, spec, types.SELinuxRelabelNone)
}

func assertMountsRelabelled(t *testing.T, spec appsvc.DockerRunSpec, want types.SELinuxRelabel) {
	t.Helper()
	if len(spec.Config.Volumes) == 0 {
		t.Fatal("spec has no mounts")
	}
	for _, mount := range spec.Config.Volumes {
		if mount.SELinuxRelabel != want {
			t.Fatalf("mount %s relabel = %q, want %q", mount.ContainerPath, mount.SELinuxRelabel, want)
		}
	}
}

// assertRunsAsTheDeveloper checks the container user the way localtest sets it: the host uid:gid, or the
// image's own user on Windows, which has no uids. The userns mode follows the runtime, not the user: rootless
// podman keeps its id on Windows too, where the podman machine is the host.
func assertRunsAsTheDeveloper(t *testing.T, spec appsvc.DockerRunSpec, wantUserns string) {
	t.Helper()
	wantUser := fmt.Sprintf("%d:%d", os.Getuid(), os.Getgid())
	if runtime.GOOS == "windows" {
		wantUser = ""
	}
	if spec.Config.User != wantUser {
		t.Fatalf("User = %q, want %q", spec.Config.User, wantUser)
	}
	if spec.Config.UsernsMode != wantUserns {
		t.Fatalf("UsernsMode = %q, want %q", spec.Config.UsernsMode, wantUserns)
	}
}

// assertAppCodesProvisioned checks that the app's callback verification codes are in its secrets directory,
// in the file the app libraries read them from.
func assertAppCodesProvisioned(t *testing.T, secretsDir string) {
	t.Helper()
	if secretsDir == "" {
		t.Fatal("no secrets directory, want one to provision the app codes into")
	}
	data, err := os.ReadFile(appsecrets.AppCodesPath(secretsDir))
	if err != nil {
		t.Fatalf("ReadFile(app codes) error = %v", err)
	}
	if !strings.Contains(string(data), `"WorkflowEngineCallback"`) {
		t.Fatalf("app codes = %s, want a WorkflowEngineCallback code", data)
	}
}

// With localtest-v2 up, the app listens on every interface, since the front door in the localtest container reaches it
// through the runtime's host gateway. studioctl still reaches it on loopback.
func TestBuildDotnetRunSpec_ListensOnEveryInterfaceForTheLocaltestV2FrontDoor(t *testing.T) {
	t.Parallel()

	cfg := &config.Config{Home: t.TempDir(), DataDir: t.TempDir(), Version: config.NewVersion("test-version")}
	if err := localtestv2.WriteState(
		cfg,
		localtestv2.State{CertificateDir: localtestv2.CertificateDir(cfg)},
	); err != nil {
		t.Fatal(err)
	}
	appPath := t.TempDir()
	writeAppMetadata(t, appPath, `{"id":"ttd/test-app"}`)
	writeAppProject(t, appPath)
	spec, err := appsvc.NewService(cfg, appsvc.WithContainerClient(localtestV2Containers(true))).BuildDotnetRunSpec(
		t.Context(), appPath, nil, nil, defaultTopology(), appsvc.DotnetRunOptions{},
	)
	if err != nil {
		t.Fatalf("BuildDotnetRunSpec() error = %v", err)
	}
	assertEnvContainsAll(t, spec.Env, []string{"Kestrel__EndPoints__Http__Url=http://0.0.0.0:5005"})
	if spec.BaseURL != "http://127.0.0.1:5005" {
		t.Fatalf("BaseURL = %q, want the loopback URL", spec.BaseURL)
	}
}

// A state file whose containers are gone (a reboot, a docker rm) is no localtest-v2: the app keeps to loopback and
// gets no certificate.
func TestBuildDotnetRunSpec_IgnoresAStateFileWithoutContainers(t *testing.T) {
	t.Parallel()

	service, appPath, _ := localtestV2Service(t, localtestv2.State{}, false)
	writeAppProject(t, appPath)
	spec, err := service.BuildDotnetRunSpec(
		t.Context(), appPath, nil, nil, defaultTopology(), appsvc.DotnetRunOptions{},
	)
	if err != nil {
		t.Fatalf("BuildDotnetRunSpec() error = %v", err)
	}
	assertEnvContainsAll(t, spec.Env, []string{"Kestrel__EndPoints__Http__Url=http://127.0.0.1:5005"})
	for _, entry := range spec.Env {
		if strings.HasPrefix(entry, "AccessTokenSettings__") {
			t.Fatalf("Env has %s, want no localtest-v2 certificate", entry)
		}
	}
}

// localtestV2Service is a service for an app ttd/test-app with a localtest-v2 state file, whose containers run or
// not. It returns the app's path and the certificate directory.
func localtestV2Service(t *testing.T, state localtestv2.State, running bool) (*appsvc.Service, string, string) {
	t.Helper()
	cfg := &config.Config{Home: t.TempDir(), DataDir: t.TempDir(), Version: config.NewVersion("test-version")}
	state.CertificateDir = localtestv2.CertificateDir(cfg)
	if err := localtestv2.WriteState(cfg, state); err != nil {
		t.Fatal(err)
	}
	appPath := t.TempDir()
	writeAppMetadata(t, appPath, `{"id":"ttd/test-app"}`)
	return appsvc.NewService(cfg, appsvc.WithContainerClient(localtestV2Containers(running))), appPath,
		state.CertificateDir
}

// localtestV2Containers is a container runtime where a localtest-v2 container runs or none does.
func localtestV2Containers(running bool) localtestv2.ContainerClientFunc {
	return func(context.Context) (container.ContainerClient, error) {
		client := containermock.New()
		client.ListContainersFunc = func(_ context.Context, filter types.ContainerListFilter) ([]types.ContainerInfo, error) {
			if !running || filter.Labels[containerbackend.GraphIDLabel] != localtestv2.GraphID {
				return nil, nil
			}
			return []types.ContainerInfo{
				{Name: "localtest-v2-localtest", State: types.ContainerState{Running: true}},
			}, nil
		}
		return client, nil
	}
}

// Under localtest-v2 the app container joins the stack's network under its alias, which the front door reaches it at, with
// the public host names on the host gateway, the certificate at /certs and the app listening on every interface. It
// keeps its loopback port for studioctl-server's discovery.
func TestBuildDockerRunSpec_JoinsTheLocaltestV2Network(t *testing.T) {
	t.Parallel()

	service, appPath, certDir := localtestV2Service(t, localtestv2.State{Groups: []string{"arbeidsflate"}}, true)
	spec, err := service.BuildDockerRunSpec(t.Context(), repocontext.Detection{
		AppRoot:   appPath,
		InAppRepo: true,
	}, nil, defaultTopology(), appsvc.DockerRunOptions{})
	if err != nil {
		t.Fatalf("BuildDockerRunSpec() error = %v", err)
	}
	cfg := spec.Config
	assertEqualStrings(t, "Networks", cfg.Networks, []string{localtestv2.Network})
	assertEqualStrings(t, "NetworkAliases", cfg.NetworkAliases, []string{"ttd-test-app"})
	assertEqualStrings(t, "ExtraHosts", cfg.ExtraHosts, []string{
		"local.altinn.cloud:host-gateway",
		"pdf.local.altinn.cloud:host-gateway",
		"workflow-engine.local.altinn.cloud:host-gateway",
		"app-frontend.local.altinn.cloud:host-gateway",
		"af.local.altinn.cloud:host-gateway",
		"am.ui.local.altinn.cloud:host-gateway",
	})
	if got := cfg.Labels[appcontainers.LabelFrontDoorURL]; got != "http://ttd-test-app:5005" {
		t.Fatalf("front door label = %q, want http://ttd-test-app:5005", got)
	}
	if got := cfg.Labels[localtestv2.Label]; got != localtestv2.LabelAppContainer {
		t.Fatalf("localtest-v2 label = %q, want %q", got, localtestv2.LabelAppContainer)
	}
	if len(cfg.Ports) != 1 || cfg.Ports[0].HostIP != "127.0.0.1" || cfg.Ports[0].ContainerPort != "5005" {
		t.Fatalf("Ports = %+v, want the app's port on loopback", cfg.Ports)
	}
	var certs *types.VolumeMount
	for i := range cfg.Volumes {
		if cfg.Volumes[i].ContainerPath == "/certs" {
			certs = &cfg.Volumes[i]
		}
	}
	if certs == nil || !certs.ReadOnly || certs.HostPath != certDir {
		t.Fatalf("Volumes = %+v, want the certificate directory read-only at /certs", cfg.Volumes)
	}
	assertEnvContainsAll(t, cfg.Env, []string{
		"Kestrel__EndPoints__Http__Url=http://0.0.0.0:5005",
		"AccessTokenSettings__AccessTokenSigningCertificateFullPath=/certs/localtest-accesstoken.pfx",
		"AccessTokenSettings__AccessTokenSigningKeysFolder=/certs/",
		"AccessTokenSettings__AccessTokenSigningCertificateFileName=localtest-accesstoken.pfx",
		"PlatformFrontendSettings__ArbeidsflateInboxUrl=http://af.local.altinn.cloud:8000/",
		"PlatformFrontendSettings__LogoutUrl=http://local.altinn.cloud:8000/authentication/api/v1/logout",
		"PlatformSettings__ApiStorageEndpoint=http://local.altinn.cloud:8000/platform-proxy/ttd/test-app/storage/api/v1/",
	})
}

// A state file whose containers are gone (a reboot, a docker rm) is no localtest-v2: the app container stays off the
// stack's network, which no longer exists, and is not refused for the recorded origin.
func TestBuildDockerRunSpec_IgnoresAStateFileWithoutContainers(t *testing.T) {
	t.Parallel()

	service, appPath, _ := localtestV2Service(t, localtestv2.State{PublicPort: 18000}, false)
	spec, err := service.BuildDockerRunSpec(t.Context(), repocontext.Detection{
		AppRoot:   appPath,
		InAppRepo: true,
	}, nil, defaultTopology(), appsvc.DockerRunOptions{})
	if err != nil {
		t.Fatalf("BuildDockerRunSpec() error = %v", err)
	}
	if slices.Contains(spec.Config.Networks, localtestv2.Network) {
		t.Fatalf("Networks = %v, want not the localtest-v2 network", spec.Config.Networks)
	}
	if _, labeled := spec.Config.Labels[localtestv2.Label]; labeled {
		t.Fatalf("Labels = %v, want no localtest-v2 label", spec.Config.Labels)
	}
	assertEnvContainsAll(t, spec.Config.Env, []string{"Kestrel__EndPoints__Http__Url=http://*:5005"})
}

// Container mode supports the standard domains only: an environment at another host or port is refused up front.
func TestBuildDockerRunSpec_RefusesALocaltestV2CustomOrigin(t *testing.T) {
	t.Parallel()

	for name, state := range map[string]localtestv2.State{
		"host": {PublicHost: "origin.test"},
		"port": {PublicPort: 18000},
	} {
		service, appPath, _ := localtestV2Service(t, state, true)
		_, err := service.BuildDockerRunSpec(t.Context(), repocontext.Detection{
			AppRoot:   appPath,
			InAppRepo: true,
		}, nil, defaultTopology(), appsvc.DockerRunOptions{})
		if !errors.Is(err, appsvc.ErrContainerModeCustomOrigin) {
			t.Fatalf("%s: BuildDockerRunSpec() error = %v, want ErrContainerModeCustomOrigin", name, err)
		}
	}
}

// Against localtest-v2 a run gets the local Maskinporten client, on the environment's own origin, for both modes; a
// client the developer stored stays.
func TestBuildRunSpecs_WriteTheLocalMaskinportenClientForLocaltestV2(t *testing.T) {
	t.Parallel()

	service, appPath, _ := localtestV2Service(t, localtestv2.State{}, true)
	writeAppProject(t, appPath)
	topology := envtopology.NewLocalAt("local.altinn.test", "18000")
	spec, err := service.BuildDotnetRunSpec(t.Context(), appPath, nil, nil, topology, appsvc.DotnetRunOptions{})
	if err != nil {
		t.Fatalf("BuildDotnetRunSpec() error = %v", err)
	}
	data, err := os.ReadFile(appsecrets.MaskinportenPath(spec.SecretsDir))
	if err != nil {
		t.Fatal(err)
	}
	for _, want := range []string{
		`"authority": "http://local.altinn.test:18000/localtest/api/maskinporten/"`,
		`"clientId": "ttd-localtest"`,
	} {
		if !strings.Contains(string(data), want) {
			t.Fatalf("local client = (masked), want %s", want)
		}
	}
	assertEnvContainsAll(t, spec.Env, []string{"AppSettings__RuntimeSecretsDirectory=" + spec.SecretsDir})

	if _, err = appsecrets.StoreMaskinportenClient(spec.SecretsDir, appsecrets.MaskinportenClient{
		Authority: "https://test.maskinporten.no/",
		ClientID:  "real-client",
		JwkBase64: "",
		Jwk: []byte(`{"kty":"RSA","use":"sig","kid":"k","alg":"RS256","n":"n","e":"AQAB","d":"d","p":"p",` +
			`"q":"q","qi":"qi","dp":"dp","dq":"dq"}`),
	}); err != nil {
		t.Fatal(err)
	}
	docker, err := service.BuildDockerRunSpec(t.Context(), repocontext.Detection{
		AppRoot:   appPath,
		InAppRepo: true,
	}, nil, defaultTopology(), appsvc.DockerRunOptions{})
	if err != nil {
		t.Fatalf("BuildDockerRunSpec() error = %v", err)
	}
	if client, loadErr := appsecrets.LoadMaskinportenClient(
		docker.SecretsDir,
	); loadErr != nil ||
		client.ClientID != "real-client" {
		t.Fatalf("stored client = %s, %v; want real-client left in place", client.ClientID, loadErr)
	}
	assertEnvContainsAll(t, docker.Config.Env, []string{"AppSettings__RuntimeSecretsDirectory=/mnt/app-secrets"})
}

// Without localtest-v2 nothing is written: the old localtest has no Maskinporten fake.
func TestBuildDotnetRunSpec_WritesNoLocalMaskinportenClientWithoutLocaltestV2(t *testing.T) {
	t.Parallel()

	service, appPath, _ := localtestV2Service(t, localtestv2.State{}, false)
	writeAppProject(t, appPath)
	spec, err := service.BuildDotnetRunSpec(
		t.Context(),
		appPath,
		nil,
		nil,
		defaultTopology(),
		appsvc.DotnetRunOptions{},
	)
	if err != nil {
		t.Fatalf("BuildDotnetRunSpec() error = %v", err)
	}
	if _, err := os.Stat(appsecrets.MaskinportenPath(spec.SecretsDir)); !errors.Is(err, os.ErrNotExist) {
		t.Fatalf("Stat(maskinporten-settings.json) error = %v, want none written", err)
	}
}

// While localtest-v2 runs an OTLP receiver, a v8 and a v9 app get its gRPC endpoint: an app on the host the receiver's
// loopback port, the free one env up chose and recorded, which does not move with the public origin, an app container the receiver's address on the stack's
// network. Without a receiver they get none, also when the localtest runtime's collector would be named (it cannot run
// beside localtest-v2). A v9 app gets the contract's grpc; a v8 app no protocol, and app-lib 8 sends gRPC by default.
func TestBuildRunSpecs_GiveTheStacksOTLPReceiver(t *testing.T) {
	t.Parallel()

	const legacyCollector = "http://otel.local.altinn.cloud:4317"
	for _, tc := range []struct {
		name      string
		want      string
		state     localtestv2.State
		container bool
	}{
		{name: "default stack", state: localtestv2.State{}, want: ""},
		{
			name:  "monitoring",
			state: localtestv2.State{Groups: []string{"monitoring"}, OTLPHostPort: 41317},
			want:  "http://127.0.0.1:41317",
		},
		{
			name: "monitoring at another origin",
			state: localtestv2.State{
				Groups: []string{"monitoring"}, PublicHost: "origin.test", PublicPort: 18000, OTLPHostPort: 41317,
			},
			want: "http://127.0.0.1:41317",
		},
		{name: "minimal", state: localtestv2.State{Minimal: true, OTLPHostPort: 41317}, want: "http://127.0.0.1:41317"},
		// A state that records no loopback port (a stack started before the port was chosen when it starts) gives an
		// app on the host no endpoint rather than a guessed one; env up converges such a stack.
		{name: "minimal without a recorded port", state: localtestv2.State{Minimal: true}, want: ""},
		{name: "container, default stack", state: localtestv2.State{}, container: true, want: ""},
		{
			name:  "container, monitoring",
			state: localtestv2.State{Groups: []string{"monitoring"}}, container: true,
			want: "http://otel-collector:4317",
		},
		{
			name: "container, minimal", state: localtestv2.State{Minimal: true}, container: true,
			want: "http://otel-files:4317",
		},
	} {
		for _, setup := range []appsvc.LocalSetup{appsvc.V8Setup(), appsvc.RuntimeVersionSetup(9)} {
			t.Run(tc.name+", "+setup.String(), func(t *testing.T) {
				t.Parallel()

				service, appPath, _ := localtestV2Service(t, tc.state, true)
				var env []string
				if tc.container {
					spec, err := service.BuildDockerRunSpec(t.Context(), repocontext.Detection{
						AppRoot:   appPath,
						InAppRepo: true,
					}, nil, defaultTopology(), appsvc.DockerRunOptions{OTLPEndpoint: legacyCollector, Setup: setup})
					if err != nil {
						t.Fatalf("BuildDockerRunSpec() error = %v", err)
					}
					env = spec.Config.Env
				} else {
					writeAppProject(t, appPath)
					spec, err := service.BuildDotnetRunSpec(t.Context(), appPath, nil, nil, defaultTopology(),
						appsvc.DotnetRunOptions{OTLPEndpoint: legacyCollector, Setup: setup})
					if err != nil {
						t.Fatalf("BuildDotnetRunSpec() error = %v", err)
					}
					env = spec.Env
				}
				values := map[string]string{}
				for _, entry := range env {
					if key, value, _ := strings.Cut(entry, "="); strings.HasPrefix(key, "OTEL_EXPORTER_OTLP_") {
						values[key] = value
					}
				}
				want := map[string]string{}
				if tc.want != "" {
					want["OTEL_EXPORTER_OTLP_ENDPOINT"] = tc.want
				}
				if !setup.IsV8() {
					want["OTEL_EXPORTER_OTLP_PROTOCOL"] = "grpc"
				}
				if fmt.Sprint(values) != fmt.Sprint(want) {
					t.Fatalf("OTLP variables %v, want %v", values, want)
				}
			})
		}
	}
}
