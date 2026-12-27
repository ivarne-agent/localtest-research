package app

import (
	"context"
	"encoding/json"
	"errors"
	"fmt"
	"os"
	"path/filepath"
	"slices"
	"strconv"
	"strings"

	"altinn.studio/devenv/pkg/container/types"
	"altinn.studio/studioctl/internal/appcontainers"
	"altinn.studio/studioctl/internal/appimage"
	"altinn.studio/studioctl/internal/appnaming"
	"altinn.studio/studioctl/internal/appsecrets"
	"altinn.studio/studioctl/internal/cmd/env/localtest/components"
	"altinn.studio/studioctl/internal/cmd/env/stack"
	repocontext "altinn.studio/studioctl/internal/context"
	"altinn.studio/studioctl/internal/envtopology"
	"altinn.studio/studioctl/internal/localtestv2"
	"altinn.studio/studioctl/internal/localtestv2/manifest"
	"altinn.studio/studioctl/internal/osutil"
)

// ContainerKeysDir is where a containerized run persists its data-protection keys - the path the platform
// mounts a volume at for a deployed app.
const ContainerKeysDir = "/mnt/keys"

var (
	// ErrContainerModeCustomOrigin is returned for a container run while localtest-v2 runs at another origin than the
	// default one (env up --host, --port): container mode supports the standard domains only.
	ErrContainerModeCustomOrigin = errors.New("run --mode container supports the default origin only")
	errAppProjectNotFound        = errors.New("app project not found")
	errInvalidAppMetadataID      = errors.New("application metadata id must be on the form org/app")
	errMultipleAppProjects       = errors.New("multiple app projects found")
)

// TODO: this should come from the "current env".
const (
	localtestLoopbackHost = "127.0.0.1"
	// allInterfacesHost is where an app listens while the localtest-v2 runtime is up: its front door, in a container,
	// reaches the app through the runtime's host gateway (host.docker.internal), which loopback does not answer.
	allInterfacesHost = "0.0.0.0"
	// hostGateway is the container runtime's name for the host in --add-host, where the public port is published.
	hostGateway                     = "host-gateway"
	localtestAppContainerNamePrefix = "localtest-app-"
	appMetadataFile                 = "App/config/applicationmetadata.json"
)

// DotnetRunSpec contains build and subprocess execution details for native app run.
type DotnetRunSpec struct {
	Dir            string
	ProjectPath    string
	BaseURL        string
	SecretsDir     string
	AppArgs        []string
	BuildArgs      []string
	TargetPathArgs []string
	Env            []string
	Port           int
}

// DotnetRunOptions contains native run-specific app options.
type DotnetRunOptions struct {
	// OTLPEndpoint is the environment's collector while it runs, and empty otherwise.
	OTLPEndpoint            string
	AppFrontendAssetBaseUrl string
	// Setup is the setup the app gets.
	Setup          LocalSetup
	RandomHostPort bool
}

// DockerRunSpec contains container execution details for `studioctl app run --mode container`.
type DockerRunSpec struct {
	SecretsDir string
	KeysDir    string
	Config     types.ContainerConfig
}

// DockerRunOptions contains docker run-specific app options.
type DockerRunOptions struct {
	// OTLPEndpoint is the environment's collector while it runs, and empty otherwise.
	OTLPEndpoint            string
	ImageTag                string
	AppFrontendAssetBaseUrl string
	// Env is the caller's explicit environment for the container (studioctl run --env), which wins over every
	// default; a container gets nothing else from the shell.
	Env []string
	// Setup is the setup the app gets.
	Setup          LocalSetup
	RandomHostPort bool
}

// RunTarget describes the app resolved for the app run command.
type RunTarget struct {
	AppID     string
	Detection repocontext.Detection
}

type appMetadata struct {
	ID string `json:"id"`
}

// ResolveRunTarget detects the target app directory.
func (s *Service) ResolveRunTarget(ctx context.Context, appPath string) (RunTarget, error) {
	result, err := repocontext.DetectFromCwd(ctx, appPath)
	if err != nil {
		return RunTarget{}, fmt.Errorf("detect app: %w", err)
	}
	if !result.InAppRepo {
		return RunTarget{}, repocontext.ErrAppNotFound
	}

	appID, err := ReadAppID(result.AppRoot)
	if err != nil {
		return RunTarget{}, fmt.Errorf("read app id: %w", err)
	}

	return RunTarget{
		AppID:     appID,
		Detection: result,
	}, nil
}

// BuildDotnetRunSpec builds arguments/environment for native app run.
func (s *Service) BuildDotnetRunSpec(
	ctx context.Context,
	appPath string,
	args, env []string,
	topology envtopology.Local,
	opts DotnetRunOptions,
) (DotnetRunSpec, error) {
	projectPath, err := appProjectPath(appPath)
	if err != nil {
		return DotnetRunSpec{}, err
	}
	port := appcontainers.DefaultContainerPort
	if opts.RandomHostPort {
		port = "0"
	}
	baseURL := nativeAppBaseURL(port)
	// Created and filled here rather than at the point the app starts, because `studioctl app env` only
	// prints an environment - and that environment is how an app started from an IDE is configured, so the
	// directory and the codes the app reads from it have to be in place by the time the spec is printed,
	// not by the time `app run` would have launched something.
	secretsDir, err := s.ensureAppSecretsDir(appPath)
	if err != nil {
		return DotnetRunSpec{}, err
	}
	if err := s.provisionAppSecrets(secretsDir); err != nil {
		return DotnetRunSpec{}, err
	}
	onStack, stackErr := s.nativeStackRun(ctx, appPath)
	if stackErr != nil {
		return DotnetRunSpec{}, stackErr
	}
	kestrelURL := baseURL
	if onStack != nil {
		// localtest-v2 is up: its front door needs the app on every interface.
		kestrelURL = "http://" + allInterfacesHost + ":" + port
		if provisionErr := provisionLocalMaskinporten(appPath, secretsDir, topology); provisionErr != nil {
			return DotnetRunSpec{}, provisionErr
		}
	}

	runEnv, envErr := s.runEnv(appPath, env, kestrelURL, topology, opts.AppFrontendAssetBaseUrl, opts.Setup, runPaths{
		runtimeDir:       filepath.Dir(secretsDir),
		appRuntimeDir:    filepath.Dir(secretsDir),
		appSecretsDir:    secretsDir,
		v8KeysDir:        "",
		keysDir:          s.appKeysDirOrEmpty(appPath),
		otlpEndpoint:     opts.OTLPEndpoint,
		containerKeysDir: false,
	}, onStack)
	if envErr != nil {
		return DotnetRunSpec{}, envErr
	}

	return DotnetRunSpec{
		Dir:            filepath.Dir(projectPath),
		ProjectPath:    projectPath,
		BaseURL:        baseURL,
		SecretsDir:     secretsDir,
		Port:           nativeAppPort(port),
		AppArgs:        args,
		BuildArgs:      []string{"build", projectPath},
		TargetPathArgs: []string{"msbuild", projectPath, "-getProperty:TargetPath"},
		Env:            runEnv,
	}, nil
}

// runPaths are where a run's directories are, on the host and as the app sees them.
type runPaths struct {
	// runtimeDir is the runtime directory on the host, which studioctl writes.
	runtimeDir string
	// appRuntimeDir and appSecretsDir are the runtime directory and its provisioned secrets as the app sees them.
	appRuntimeDir string
	appSecretsDir string
	// v8KeysDir is where a v8 app is told to keep its data-protection keys, or "" to leave it to the libraries.
	v8KeysDir string
	// keysDir is where an app on a runtime version keeps its data-protection keys, as the app sees it.
	keysDir      string
	otlpEndpoint string
	// containerKeysDir is whether keysDir is a mount point that studioctl creates on the host apart from it.
	containerKeysDir bool
}

// runEnv builds the environment of the setup the app gets, and for a runtime version writes its runtime directory.
// onStack is set while localtest-v2 runs.
func (s *Service) runEnv(
	appPath string,
	current []string,
	kestrelURL string,
	topology envtopology.Local,
	appFrontendAssetBaseUrl string,
	setup LocalSetup,
	paths runPaths,
	onStack *stackRun,
) ([]string, error) {
	if onStack != nil {
		// localtest-v2 decides the app's receiver while it runs: its own, or none. The localtest runtime's collector,
		// which paths.otlpEndpoint names otherwise, cannot run beside it.
		paths.otlpEndpoint = onStack.otlpEndpoint
	}
	appID, err := ReadAppID(appPath)
	if err != nil {
		return nil, fmt.Errorf("read app id: %w", err)
	}
	if err = checkServiceOwner(appID, onStack); err != nil {
		return nil, err
	}
	if setup.IsV8() {
		return newAppRunEnv(
			current,
			kestrelURL,
			topology,
			appFrontendAssetBaseUrl,
			paths.appSecretsDir,
			paths.v8KeysDir,
			paths.otlpEndpoint,
			onStack,
			appID,
		), nil
	}

	versionSetup, err := setup.Find()
	if err != nil {
		return nil, err
	}
	keysDir := paths.keysDir
	if !paths.containerKeysDir {
		if keysDir, err = ensureKeysDir(keysDir); err != nil {
			return nil, err
		}
	}
	frontend := appFrontendOf(current, appFrontendAssetBaseUrl, setup, onStack)
	values := localPlatformValues(current, topology, frontend, onStack, appID)
	if err = writeRuntimeDirectory(paths.runtimeDir, versionSetup, values); err != nil {
		return nil, fmt.Errorf("write the runtime directory: %w", err)
	}
	env, err := newRuntimeVersionRunEnv(current, versionSetup, appID, localChoices{
		runtimeDir:   paths.appRuntimeDir,
		keysDir:      keysDir,
		otlpEndpoint: paths.otlpEndpoint,
		kestrelURL:   kestrelURL,
		fakes:        stackFakes(topology, onStack),
	})
	if err != nil {
		return nil, fmt.Errorf("build the environment of %s: %w", setup, err)
	}
	return env, nil
}

// nativeStackRun is what a process run against the running localtest-v2 environment adds, or nil when that runtime
// does not run. The signing certificate's KeysFolder is a traversal from the app root (the parent of the App/
// working directory) to the certificate directory, which is what app-lib 8's client resolves. Both ends are
// resolved through symbolic links, as the app's working directory is: a path through a symlinked studioctl home or
// app checkout would otherwise climb out of the wrong directory.
func (s *Service) nativeStackRun(ctx context.Context, appPath string) (*stackRun, error) {
	v2, err := localtestv2.Current(ctx, s.cfg, s.containers)
	if err != nil {
		return nil, fmt.Errorf("find localtest-v2: %w", err)
	}
	if !v2.Running {
		return nil, nil //nolint:nilnil // nil is "no localtest-v2", not a failure.
	}
	state := v2.State
	// v8 compatibility: the traversal only app-lib 8's AccessTokenClient reads (accessTokenSigning).
	appRoot, err := physicalPath(appPath)
	if err != nil {
		return nil, fmt.Errorf("resolve app path: %w", err)
	}
	certificateDir, err := physicalPath(state.CertificateDir)
	if err != nil {
		return nil, fmt.Errorf("resolve the certificate directory: %w", err)
	}
	rel, err := filepath.Rel(appRoot, certificateDir)
	if err != nil {
		return nil, fmt.Errorf("relate certificate directory to app: %w", err)
	}
	return newStackRun(state, accessTokenSigning{
		FullPath:   filepath.Join(certificateDir, localtestv2.CertificateFileName),
		KeysFolder: "/" + filepath.ToSlash(rel) + "/",
		FileName:   localtestv2.CertificateFileName,
	}, state.AppOTLPEndpoint(false)), nil
}

// physicalPath is the absolute path with every symbolic link resolved, as the operating system gives a process its
// working directory. A path that does not exist yet stays as it is.
func physicalPath(path string) (string, error) {
	abs, err := filepath.Abs(path)
	if err != nil {
		return "", fmt.Errorf("absolute path of %s: %w", path, err)
	}
	resolved, err := filepath.EvalSymlinks(abs)
	if errors.Is(err, os.ErrNotExist) {
		return abs, nil
	}
	if err != nil {
		return "", fmt.Errorf("resolve %s: %w", abs, err)
	}
	return resolved, nil
}

// newStackRun is what the running environment adds to an app's configuration: its optional groups, its OTLP
// receiver's endpoint as the app reaches it (otlpEndpoint, "" without a receiver), and for app-lib 8 the certificate to
// sign platform access tokens with.
func newStackRun(state localtestv2.State, signing accessTokenSigning, otlpEndpoint string) *stackRun {
	return &stackRun{
		signing:          signing,
		otlpEndpoint:     otlpEndpoint,
		arbeidsflate:     arbeidsflateUp(state),
		accessManagement: accessManagementUp(state),
		serviceOwner:     state.Origin().ServiceOwner,
		minimal:          state.Minimal,
		appFrontend:      manifest.MustDefault().AppFrontend.AssetBaseURL(),
	}
}

// provisionLocalMaskinporten writes the local Maskinporten client for a run against localtest-v2: the stack's
// Maskinporten fake on the public origin, as <org>-localtest, with a key generated once per app. A client the developer
// stored stays and is used: the stack's exchange trusts test and production Maskinporten too. A container run reaches
// the same public origin (its host names resolve to the host gateway), so the file is the same for both modes.
func provisionLocalMaskinporten(appPath, secretsDir string, topology envtopology.Local) error {
	appID, err := ReadAppID(appPath)
	if err != nil {
		return fmt.Errorf("read app id: %w", err)
	}
	org, _, _ := strings.Cut(appID, "/")
	_, err = appsecrets.ProvisionLocalMaskinportenClient(
		secretsDir,
		topology.PublicBaseURL(envtopology.ComponentPlatform),
		org,
	)
	if err != nil {
		return fmt.Errorf("provision the local Maskinporten client: %w", err)
	}
	return nil
}

// arbeidsflateUp reports whether the environment runs the arbeidsflate group. The group's name is the component's: the
// manifest's arbeidsflate group runs the arbeidsflate container.
func arbeidsflateUp(state localtestv2.State) bool {
	return slices.Contains(state.Groups, string(envtopology.ComponentArbeidsflate))
}

// accessManagementGroup is the manifest's group of the Access Management GUI (its API is in the default group).
const accessManagementGroup = "access-management"

// accessManagementUp reports whether the environment runs the access-management group, the Access Management GUI.
func accessManagementUp(state localtestv2.State) bool {
	return slices.Contains(state.Groups, accessManagementGroup)
}

// ReadAppID returns the app id declared in an app directory's application metadata. Exported because
// the app's secrets directory is named after it, and doctor reports on that directory too.
func ReadAppID(appPath string) (string, error) {
	metadataPath := filepath.Join(appPath, appMetadataFile)
	content, err := os.ReadFile(metadataPath) //nolint:gosec // App path is the detected local app root.
	if err != nil {
		return "", fmt.Errorf("read application metadata: %w", err)
	}

	var metadata appMetadata
	if err := json.Unmarshal(content, &metadata); err != nil {
		return "", fmt.Errorf("parse application metadata: %w", err)
	}

	appID := strings.TrimSpace(metadata.ID)
	if !validAppID(appID) {
		return "", errInvalidAppMetadataID
	}
	return appID, nil
}

func nativeAppBaseURL(port string) string {
	return "http://" + localtestLoopbackHost + ":" + port
}

func nativeAppPort(port string) int {
	value, err := strconv.Atoi(port)
	if err != nil {
		return 0
	}
	return value
}

// DotnetAppRunCommand returns the executable and args for a built .NET app target.
func DotnetAppRunCommand(targetPath string, args []string) (string, []string) {
	if strings.EqualFold(filepath.Ext(targetPath), ".dll") {
		dotnetArgs := make([]string, 0, 1+len(args))
		dotnetArgs = append(dotnetArgs, targetPath)
		dotnetArgs = append(dotnetArgs, args...)
		return "dotnet", dotnetArgs
	}

	runArgs := make([]string, 0, len(args))
	runArgs = append(runArgs, args...)
	return targetPath, runArgs
}

func appProjectPath(appPath string) (string, error) {
	projectPaths, err := filepath.Glob(filepath.Join(appPath, "App", "*.csproj"))
	if err != nil {
		return "", fmt.Errorf("find app project: %w", err)
	}
	if len(projectPaths) == 0 {
		return "", fmt.Errorf("%w: %s", errAppProjectNotFound, filepath.Join(appPath, "App"))
	}
	if len(projectPaths) > 1 {
		return "", fmt.Errorf("%w: %s", errMultipleAppProjects, filepath.Join(appPath, "App"))
	}
	return projectPaths[0], nil
}

func validAppID(appID string) bool {
	org, app, ok := strings.Cut(appID, "/")
	return ok && org != "" && app != "" && !strings.Contains(app, "/")
}

// BuildDockerRunSpec builds image/container configuration for an app container: on the localtest runtime's network,
// or, while localtest-v2 runs, on its network (onStackNetwork).
func (s *Service) BuildDockerRunSpec(
	ctx context.Context,
	result repocontext.Detection,
	args []string,
	topology envtopology.Local,
	opts DockerRunOptions,
) (DockerRunSpec, error) {
	v2, err := localtestv2.Current(ctx, s.cfg, s.containers)
	if err != nil {
		return DockerRunSpec{}, fmt.Errorf("find localtest-v2: %w", err)
	}
	if v2.Running {
		if originErr := checkContainerOrigin(v2.State); originErr != nil {
			return DockerRunSpec{}, originErr
		}
	}
	appPath := result.AppRoot
	hostPort := appcontainers.DefaultContainerPort
	if opts.RandomHostPort {
		hostPort = ""
	}

	imageTag := opts.ImageTag
	if imageTag == "" {
		imageTag = appimage.DefaultLocalTag(appPath)
	}
	secretsDir, err := s.ensureAppSecretsDir(appPath)
	if err != nil {
		return DockerRunSpec{}, err
	}
	if err := s.provisionAppSecrets(secretsDir); err != nil {
		return DockerRunSpec{}, err
	}
	keysDir := s.appKeysDirOrEmpty(appPath)
	keysDirEnv := ""
	if keysDir != "" {
		keysDirEnv = ContainerKeysDir
	}
	runtimeDir := filepath.Dir(secretsDir)
	spec := DockerRunSpec{
		SecretsDir: secretsDir,
		KeysDir:    keysDir,
		Config:     appContainerConfig(appPath, imageTag, hostPort, runtimeDir, secretsDir, keysDir, args),
	}
	// The container is told the mount points, as a deployed app is told its own.
	kestrelURL := "http://*:" + appcontainers.DefaultContainerPort
	var onStack *stackRun
	if v2.Running {
		appID, idErr := ReadAppID(appPath)
		if idErr != nil {
			return DockerRunSpec{}, fmt.Errorf("read app id: %w", idErr)
		}
		onStack = onStackNetwork(&spec.Config, v2.State, appID)
		if provisionErr := provisionLocalMaskinporten(appPath, secretsDir, topology); provisionErr != nil {
			return DockerRunSpec{}, provisionErr
		}
		kestrelURL = "http://" + allInterfacesHost + ":" + appcontainers.DefaultContainerPort
	}
	runEnv, envErr := s.runEnv(
		appPath,
		opts.Env,
		kestrelURL,
		topology,
		opts.AppFrontendAssetBaseUrl,
		opts.Setup,
		runPaths{
			runtimeDir: runtimeDir, appRuntimeDir: ContainerRuntimeDir, appSecretsDir: appsecrets.ContainerDir,
			v8KeysDir: keysDirEnv, keysDir: keysDirEnv, otlpEndpoint: opts.OTLPEndpoint, containerKeysDir: true,
		},
		onStack,
	)
	if envErr != nil {
		return DockerRunSpec{}, envErr
	}
	spec.Config.Env = runEnv
	return spec, nil
}

// appContainerConfig is an app container on the localtest runtime's network, without its environment.
func appContainerConfig(
	appPath, imageTag, hostPort, runtimeDir, secretsDir, keysDir string,
	args []string,
) types.ContainerConfig {
	return types.ContainerConfig{
		Labels:      appcontainers.Labels(appPath),
		HealthCheck: nil,
		Name:        localtestAppContainerNamePrefix + appnaming.AppNameFromPath(appPath),
		Image:       imageTag,
		// User, UsernsMode and the mounts' SELinux labels depend on the runtime and are set by
		// PrepareDockerRun once it is known.
		User:           "",
		UsernsMode:     "",
		RestartPolicy:  "",
		ExtraHosts:     nil,
		NetworkAliases: nil,
		Volumes:        appMounts(runtimeDir, secretsDir, keysDir),
		Networks: []string{
			components.NetworkName,
		},
		// On loopback, for studioctl itself: studioctl-server discovers the app on this port and reads its
		// metadata there. Under localtest-v2 the front door reaches the app by its alias instead.
		Ports: []types.PortMapping{
			{
				HostIP:        localtestLoopbackHost,
				HostPort:      hostPort,
				ContainerPort: appcontainers.DefaultContainerPort,
				Protocol:      "tcp",
			},
		},
		Env:     nil,
		Command: args,
		CapAdd:  nil,
		Detach:  true,
	}
}

// containerCertificateDir is where an app container finds the localtest-v2 certificate, as the components do.
const containerCertificateDir = "/certs"

// checkContainerOrigin refuses a container run while localtest-v2 runs at another origin than the default one: container
// mode supports the standard domains only (local.altinn.cloud and its subdomains on port 8000).
func checkContainerOrigin(state localtestv2.State) error {
	origin, standard := state.Origin(), manifest.MustDefault().DefaultOrigin()
	if origin.Host == standard.Host && origin.Port == standard.Port {
		return nil
	}
	return fmt.Errorf(
		"%w (%s), and localtest-v2 runs at %s; run the app as a process (the default), or move the environment with "+
			"'%s env up -r localtest-v2 --host %s --port %d'",
		ErrContainerModeCustomOrigin, standard.URL(), origin.URL(), osutil.CurrentBin(), standard.Host, standard.Port,
	)
}

// onStackNetwork puts an app container on the localtest-v2 stack's network, and returns the certificate it signs its
// platform access tokens with. The front door reaches the app at its alias, <org>-<app>, which the container carries in
// a label for studioctl-server's registration. The app calls the platform through the public origin, whose host names
// resolve to the host gateway, where the front door publishes the public port, exactly as the components do. The
// certificate directory is mounted read-only where the components have it, and the localtest-v2 label lets every
// teardown remove a container left running when the environment stops. A network of the apps' own does not work
// today (studioctl README, "Why not a separate apps network").
func onStackNetwork(cfg *types.ContainerConfig, state localtestv2.State, appID string) *stackRun {
	alias := strings.ReplaceAll(appID, "/", "-")
	cfg.Networks = []string{localtestv2.Network}
	cfg.NetworkAliases = []string{alias}
	cfg.Labels[appcontainers.LabelFrontDoorURL] = "http://" + alias + ":" + appcontainers.DefaultContainerPort
	cfg.Labels[localtestv2.Label] = localtestv2.LabelAppContainer
	hosts := state.Origin().Hosts()
	cfg.ExtraHosts = make([]string, 0, len(hosts))
	for _, host := range hosts {
		cfg.ExtraHosts = append(cfg.ExtraHosts, host+":"+hostGateway)
	}
	// v8 compatibility: the certificate directory, which only a v8 app's AccessTokenSettings__* point at.
	cfg.Volumes = append(cfg.Volumes, types.VolumeMount{
		HostPath:       state.CertificateDir,
		ContainerPath:  containerCertificateDir,
		Type:           types.VolumeMountTypeBind,
		SELinuxRelabel: types.SELinuxRelabelNone,
		Options:        "",
		ReadOnly:       true,
	})
	return newStackRun(state, accessTokenSigning{
		FullPath:   containerCertificateDir + "/" + localtestv2.CertificateFileName,
		KeysFolder: containerCertificateDir + "/",
		FileName:   localtestv2.CertificateFileName,
	}, state.AppOTLPEndpoint(true))
}

// PrepareDockerRun readies a spec for the runtime it is about to run on. The keys directory it mounts is
// created first (a missing one is otherwise created by the runtime, on Linux as root, where everything else
// under the studioctl home is the developer's; the secrets directory is there already, created and
// provisioned when the spec was built), and the container runs as the developer with the userns and SELinux
// handling the localtest containers use: the mounted secrets are owner-only on the host, and a deployed app
// likewise runs as the one user that can read its secret. The image's own user (uid 1000) could not read
// them on a Linux host with another uid.
func (s *Service) PrepareDockerRun(
	ctx context.Context,
	spec *DockerRunSpec,
	client stack.RuntimeClient,
) error {
	if spec.KeysDir != "" {
		if err := os.MkdirAll(spec.KeysDir, osutil.DirPermOwnerOnly); err != nil {
			return fmt.Errorf("create app directory %s: %w", filepath.Base(spec.KeysDir), err)
		}
	}
	user, usernsMode, relabel := stack.RuntimeUser(ctx, client)
	spec.Config.User = user
	spec.Config.UsernsMode = usernsMode
	spec.Config.Volumes = components.RelabelBindMounts(spec.Config.Volumes, relabel)
	return nil
}

// appMounts gives the container what the platform gives a deployed app: its secrets directory read-only at
// /mnt/app-secrets and a writable directory for data-protection keys at /mnt/keys. The secrets mount is
// always there - every run has a secrets directory - while the keys mount depends on studioctl having
// somewhere to persist them. The secrets directory is mounted rather than the file, so that a client stored
// while the container runs - an atomic replace on the host - is seen inside it.
func appMounts(runtimeDir, secretsDir, keysDir string) []types.VolumeMount {
	mounts := []types.VolumeMount{
		{
			HostPath:       runtimeDir,
			ContainerPath:  ContainerRuntimeDir,
			Type:           types.VolumeMountTypeBind,
			SELinuxRelabel: types.SELinuxRelabelNone,
			Options:        "",
			ReadOnly:       true,
		},
		{
			HostPath:       secretsDir,
			ContainerPath:  appsecrets.ContainerDir,
			Type:           types.VolumeMountTypeBind,
			SELinuxRelabel: types.SELinuxRelabelNone,
			Options:        "",
			ReadOnly:       true,
		},
	}
	if keysDir != "" {
		mounts = append(mounts, types.VolumeMount{
			HostPath:       keysDir,
			ContainerPath:  ContainerKeysDir,
			Type:           types.VolumeMountTypeBind,
			SELinuxRelabel: types.SELinuxRelabelNone,
			Options:        "",
			ReadOnly:       false,
		})
	}
	return mounts
}
