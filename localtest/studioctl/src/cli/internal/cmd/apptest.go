package cmd

import (
	"context"
	"errors"
	"flag"
	"fmt"
	"io"
	"os"
	"path/filepath"
	"slices"
	"strings"
	"time"

	containerruntime "altinn.studio/devenv/pkg/container"
	containertypes "altinn.studio/devenv/pkg/container/types"
	"altinn.studio/studioctl/internal/apptest"
	appsvc "altinn.studio/studioctl/internal/cmd/app"
	"altinn.studio/studioctl/internal/cmd/env/localtest/components"
	"altinn.studio/studioctl/internal/cmd/env/stack"
	repocontext "altinn.studio/studioctl/internal/context"
	"altinn.studio/studioctl/internal/localtestv2"
	"altinn.studio/studioctl/internal/localtestv2/manifest"
	"altinn.studio/studioctl/internal/osutil"
	"altinn.studio/studioctl/internal/studioctlserver"
	"altinn.studio/studioctl/internal/ui"
)

const (
	appTestSubcommand = "test"
	// runnerStartTimeout is how long the runner container may take until its fakes listen.
	runnerStartTimeout = 2 * time.Minute
	handOverPoll       = 200 * time.Millisecond
	runnerCleanupTime  = 15 * time.Second
)

var (
	errBrowserTestsFailed = errors.New("browser tests failed")
	errNoRunnerImage      = errors.New("no browser-test runner image")
	errStackNotRunning    = errors.New("studioctl app test needs a running localtest-v2 stack")
	errForeignTests       = errors.New("tests of another app")
	errAppAlreadyRunning  = errors.New("the app is already running")
	errRunnerExited       = errors.New("the browser-test runner exited")
	errRunnerNotReady     = errors.New("the browser-test runner's fakes did not start listening")
	errFlagAfterPath      = errors.New("options go before the test paths")
	errAppTestRunning     = errors.New("another studioctl app test of this app is running")
)

type appTestFlags struct {
	appPath     string
	mode        string
	imageTag    string
	resultsDir  string
	runnerImage string
	devRunner   string
	paths       []string
	env         appEnvFlag
	// startupTimeout is the app's, as for run.
	startupTimeout time.Duration
	runtimeVersion runtimeVersionFlag
	// timeout is the runner's wait per step in seconds, or zero for its default.
	timeout           int
	skipBuild         bool
	ignoreHTTPSErrors bool
}

func (c *AppCommand) appTestUsage() string {
	return joinLines(
		fmt.Sprintf("Usage: %s app test [options] [TEST.json|FOLDER]...", osutil.CurrentBin()),
		"",
		"Runs the app's browser tests (the localtest-v2 test files, default the app's "+apptest.DefaultTestsDir+"/ folder)",
		"against the running localtest-v2 stack. studioctl starts the app for the tests, grouped by the fakes they",
		"declare, and runs the browser-test runner in a container on the stack's network, which serves each fake",
		"at a port of its own and drives Chromium at the stack's public origin. Exit status 1 when a test fails.",
		"",
		"Options (before the test paths):",
		"  -p, --path PATH       Specify app directory (overrides auto-detect)",
		"  -m, --mode MODE       How the app runs: process or container (default: process)",
		"  --image-tag IMAGE     Use a specific app container image tag (container mode)",
		"  --skip-build          Skip building the app before the first start",
		"  --env KEY=VALUE       Set an environment variable in the app; a fake's variable wins (repeatable)",
		runtimeVersionUsage,
		"  --startup-timeout DURATION",
		fmt.Sprintf("                       Wait duration for app startup (default %s)", defaultAppStartupTimeout),
		"  --results DIR         Reports, traces and screenshots (default: <app>/"+apptest.DefaultResultsDir+"); emptied first",
		"  --runner-image IMAGE  The browser-test runner image to use (default: the one this studioctl pins)",
		"  --dev-runner PATH     Build the runner image from PATH (localtest/browser-tests) as "+apptest.DevImage,
		"  --timeout SECONDS     The runner's wait per step (default: the runner's, 30)",
		"  --ignore-https-errors Accept any certificate in the runner's browser (behind a TLS-intercepting proxy)",
		"  -h, --help            Show this help",
	)
}

func (c *AppCommand) parseAppTestFlags(args []string) (appTestFlags, bool, error) {
	fs := flag.NewFlagSet("app test", flag.ContinueOnError)
	fs.SetOutput(io.Discard)
	var flags appTestFlags
	fs.StringVar(&flags.appPath, "p", "", "App directory path")
	fs.StringVar(&flags.appPath, "path", "", "App directory path")
	fs.StringVar(&flags.mode, "m", runModeProcess, "Run mode")
	fs.StringVar(&flags.mode, "mode", runModeProcess, "Run mode")
	fs.StringVar(&flags.imageTag, "image-tag", "", "App container image tag")
	fs.BoolVar(&flags.skipBuild, "skip-build", false, "Skip building the app")
	fs.Var(&flags.env, "env", "Environment variable for the app (KEY=VALUE)")
	fs.Var(&flags.runtimeVersion, "runtime-version", "Runtime version of the app's libraries")
	fs.DurationVar(&flags.startupTimeout, "startup-timeout", defaultAppStartupTimeout, "Wait duration for app startup")
	fs.StringVar(&flags.resultsDir, "results", "", "Results folder")
	fs.StringVar(&flags.runnerImage, "runner-image", "", "Browser-test runner image")
	fs.StringVar(&flags.devRunner, "dev-runner", "", "Build the runner image from this folder")
	fs.IntVar(&flags.timeout, "timeout", 0, "The runner's wait per step in seconds")
	fs.BoolVar(&flags.ignoreHTTPSErrors, "ignore-https-errors", false, "Accept any certificate in the browser")
	if err := fs.Parse(args); err != nil {
		if errors.Is(err, flag.ErrHelp) {
			return flags, true, nil
		}
		return flags, false, fmt.Errorf("parsing flags: %w", err)
	}
	flags.paths = fs.Args()
	if i := slices.IndexFunc(flags.paths, func(p string) bool { return strings.HasPrefix(p, "-") }); i >= 0 {
		return flags, false, fmt.Errorf("%w: %s", errFlagAfterPath, flags.paths[i])
	}
	if err := validateAppTestFlags(flags); err != nil {
		return flags, false, err
	}
	return flags, false, nil
}

func validateAppTestFlags(flags appTestFlags) error {
	switch {
	case flags.mode != runModeProcess && flags.mode != runModeContainer:
		return fmt.Errorf("%w: %s", ErrUnsupportedRuntime, flags.mode)
	case flags.imageTag != "" && flags.mode != runModeContainer:
		return fmt.Errorf("%w: --image-tag needs --mode container", ErrInvalidFlagValue)
	case flags.runnerImage != "" && flags.devRunner != "":
		return fmt.Errorf("%w: --runner-image and --dev-runner exclude each other", ErrInvalidFlagValue)
	case flags.startupTimeout < time.Second:
		return fmt.Errorf("%w: --startup-timeout must be at least 1s", ErrInvalidFlagValue)
	case flags.timeout < 0:
		return fmt.Errorf("%w: --timeout must be a positive number of seconds", ErrInvalidFlagValue)
	}
	return nil
}

// appTestRun is what every group of one app test run shares.
type appTestRun struct {
	client     containerruntime.ContainerClient
	resultsDir string
	target     appsvc.RunTarget
	spec       apptest.RunnerSpec
	flags      appTestFlags
	// built is set once the app was built (the first start), so later starts skip the build.
	built bool
}

// groupOutcome is a group's results, or why it did not run to the end.
type groupOutcome struct {
	err     error
	results []apptest.Result
}

func (c *AppCommand) runTest(ctx context.Context, args []string) error {
	flags, help, err := c.parseAppTestFlags(args)
	if err != nil {
		return err
	}
	if help {
		c.out.Print(c.appTestUsage())
		return nil
	}
	run, tests, err := c.prepareAppTest(ctx, flags)
	if err != nil {
		return err
	}
	// One run per app; then the app must not run already (its environment cannot be set). In this order, so a second
	// run of the app hears of the first, not of the app the first started.
	lock, err := c.lockAppTest(ctx, run.target.AppID)
	if err != nil {
		return err
	}
	defer func() {
		if closeErr := lock.Close(); closeErr != nil {
			c.out.Verbosef("release the app test lock: %v", closeErr)
		}
	}()
	if refuseErr := c.refuseRunningApp(ctx, run.target.AppID, run.target.Detection.AppRoot); refuseErr != nil {
		return refuseErr
	}
	groups := apptest.GroupTests(tests)
	if prepareErr := apptest.PrepareResults(run.resultsDir); prepareErr != nil {
		return prepareErr //nolint:wrapcheck // PrepareResults says which folder and why.
	}
	image, err := c.runnerImage(ctx, run.client, flags)
	if err != nil {
		return err
	}
	run.spec.Image = image

	outcomes := make([]groupOutcome, 0, len(groups))
	for i, g := range groups {
		c.out.Println("")
		printRunStatusf(c.out, "%s %d of %d: %d test(s), %s",
			runStatusLabel("Group", ui.ColorBlue), i+1, len(groups), len(g.Tests), g.Describe())
		outcome := c.runTestGroup(ctx, &run, g, i+1)
		outcomes = append(outcomes, outcome)
		if ctx.Err() != nil {
			break
		}
	}
	c.writeAppTestSchema(run.resultsDir, tests, run.target.AppID)
	return c.printAppTestSummary(groups, outcomes, run.resultsDir)
}

// prepareAppTest resolves the app, the stack and the tests, and refuses what cannot run: no stack, tests of another
// app.
func (c *AppCommand) prepareAppTest(ctx context.Context, flags appTestFlags) (appTestRun, []apptest.Test, error) {
	target, err := c.service.ResolveRunTarget(ctx, flags.appPath)
	if err != nil {
		if errors.Is(err, repocontext.ErrAppNotFound) {
			return appTestRun{}, nil, fmt.Errorf(
				"%w: run from an app directory or use -p to specify path", ErrNoAppFound,
			)
		}
		return appTestRun{}, nil, fmt.Errorf("resolve app: %w", err)
	}
	appRoot := target.Detection.AppRoot
	v2, err := localtestv2.Current(ctx, c.cfg, c.containerClient)
	if err != nil {
		return appTestRun{}, nil, fmt.Errorf("find localtest-v2: %w", err)
	}
	if !v2.Running {
		return appTestRun{}, nil, fmt.Errorf(
			"%w: start it with '%s env up -r localtest-v2'", errStackNotRunning, osutil.CurrentBin(),
		)
	}
	paths := flags.paths
	if len(paths) == 0 {
		paths = []string{filepath.Join(appRoot, apptest.DefaultTestsDir)}
	}
	files, err := apptest.Find(paths)
	if err != nil {
		return appTestRun{}, nil, err //nolint:wrapcheck // Find names the path.
	}
	tests := apptest.Read(files)
	if foreign := apptest.ForeignTests(tests, target.AppID); len(foreign) > 0 {
		return appTestRun{}, nil, fmt.Errorf(
			"%w than %s: %s",
			errForeignTests,
			target.AppID,
			strings.Join(foreign, "; "),
		)
	}
	client, err := c.containerClient(ctx)
	if err != nil {
		return appTestRun{}, nil, fmt.Errorf("connect to container runtime: %w", err)
	}
	resultsDir := flags.resultsDir
	if resultsDir == "" {
		resultsDir = filepath.Join(appRoot, apptest.DefaultResultsDir)
	}
	if resultsDir, err = filepath.Abs(resultsDir); err != nil {
		return appTestRun{}, nil, fmt.Errorf("resolve the results folder: %w", err)
	}
	user, usernsMode, _ := stack.RuntimeUser(ctx, client)
	origin := v2.State.Origin()
	spec := apptest.RunnerSpec{
		Labels:            map[string]string{localtestv2.Label: localtestv2.LabelAppContainer},
		Image:             "",
		AppID:             target.AppID,
		AppRoot:           appRoot,
		ResultsDir:        resultsDir,
		Origin:            origin.URL(),
		Network:           localtestv2.Network,
		User:              user,
		UsernsMode:        usernsMode,
		Hosts:             origin.Hosts(),
		Group:             apptest.Group{Fakes: nil, Tests: nil},
		Index:             0,
		TimeoutSeconds:    flags.timeout,
		InNetwork:         flags.mode == runModeContainer,
		IgnoreHTTPSErrors: flags.ignoreHTTPSErrors,
	}
	return appTestRun{
		client:     client,
		target:     target,
		spec:       spec,
		flags:      flags,
		resultsDir: resultsDir,
		built:      false,
	}, tests, nil
}

// lockAppTest takes the app's app test lock, or refuses a second run of the app: both would run their runner under the
// same container name and network alias, browser-tests-<org>-<app>, and the second would replace the first's.
func (c *AppCommand) lockAppTest(ctx context.Context, appID string) (*osutil.FileLock, error) {
	path := apptest.LockFile(c.cfg.Home, appID)
	lock, err := osutil.TryAcquireFileLock(ctx, path)
	if errors.Is(err, osutil.ErrFileLocked) {
		return nil, fmt.Errorf(
			"%w (%s): wait for it to end, or stop it with Ctrl-C in its terminal; other apps can be tested meanwhile",
			errAppTestRunning,
			appID,
		)
	}
	if err != nil {
		return nil, fmt.Errorf("lock %s: %w", path, err)
	}
	return lock, nil
}

// refuseRunningApp refuses an app that runs already: its environment cannot be set for the tests' fakes.
func (c *AppCommand) refuseRunningApp(ctx context.Context, appID, appRoot string) error {
	if err := c.server.ensure(ctx); err != nil {
		return startStudioctlServerError(err)
	}
	status, err := c.server.client.Status(ctx)
	if err != nil {
		if errors.Is(err, studioctlserver.ErrNotRunning) {
			return nil
		}
		return fmt.Errorf("get studioctl-server status: %w", err)
	}
	if len(filterApps(status.Apps, appID, false)) > 0 {
		return fmt.Errorf(
			"%w (%s), and studioctl app test starts it with the environment its tests need: stop it with '%s stop -p %s'",
			errAppAlreadyRunning,
			appID,
			osutil.CurrentBin(),
			appRoot,
		)
	}
	return nil
}

// runnerImage is the browser-test runner image: built from --dev-runner, --runner-image, or else the image the
// manifest pins (tools.browserTests); either of the last two is pulled when missing, the pin on first use (env up never
// pulls it).
func (c *AppCommand) runnerImage(
	ctx context.Context,
	client containerruntime.ContainerClient,
	flags appTestFlags,
) (string, error) {
	switch {
	case flags.devRunner != "":
		dir, err := filepath.Abs(flags.devRunner)
		if err != nil {
			return "", fmt.Errorf("--dev-runner: %w", err)
		}
		started := time.Now()
		printRunStatusf(c.out, "Building the browser-test runner %s from %s", apptest.DevImage, dir)
		if err := client.Build(ctx, dir, filepath.Join(dir, "Dockerfile"), apptest.DevImage); err != nil {
			return "", fmt.Errorf("build the browser-test runner: %w", err)
		}
		c.out.Verbosef("Built %s in %s", apptest.DevImage, time.Since(started).Round(time.Second))
		return apptest.DevImage, nil
	case flags.runnerImage != "":
		if err := c.ensureRunnerImage(ctx, client, flags.runnerImage); err != nil {
			return "", err
		}
		return flags.runnerImage, nil
	default:
		m, err := manifest.Default()
		if err != nil {
			return "", fmt.Errorf("read the localtest-v2 manifest: %w", err)
		}
		image := m.Tools.BrowserTests.Image()
		if err := c.ensureRunnerImage(ctx, client, image); err != nil {
			return "", fmt.Errorf(
				"%w: %w\nThis studioctl pins the runner %s; a pin made before the images workflow built the runner "+
					"has none in the registry. Build one with --dev-runner <localtest/browser-tests of the research "+
					"repository>, or name one with --runner-image",
				errNoRunnerImage,
				err,
				image,
			)
		}
		return image, nil
	}
}

// ensureRunnerImage pulls the runner image unless the container runtime has it.
func (c *AppCommand) ensureRunnerImage(
	ctx context.Context,
	client containerruntime.ContainerClient,
	image string,
) error {
	_, err := client.ImageInspect(ctx, image)
	if err == nil {
		return nil
	}
	if !errors.Is(err, containertypes.ErrImageNotFound) {
		return fmt.Errorf("inspect the browser-test runner image %s: %w", image, err)
	}
	printRunStatusf(c.out, "Pulling the browser-test runner %s", image)
	if err := client.ImagePull(ctx, image); err != nil {
		return fmt.Errorf("pull the browser-test runner image %s: %w", image, err)
	}
	return nil
}

// runTestGroup runs one group: the runner container with the group's fakes, the app with their variables, the tests,
// then stops both.
func (c *AppCommand) runTestGroup(ctx context.Context, run *appTestRun, g apptest.Group, index int) groupOutcome {
	spec := run.spec
	spec.Group, spec.Index = g, index
	cfg, err := apptest.ContainerConfig(spec)
	if err != nil {
		return groupOutcome{err: err, results: nil}
	}
	cfg.Volumes = components.RelabelBindMounts(cfg.Volumes, relabelBinds(ctx, run.client))
	cleanup := context.WithoutCancel(ctx)
	if rmErr := run.client.ContainerRemove(ctx, cfg.Name, true); rmErr != nil &&
		!errors.Is(rmErr, containerruntime.ErrContainerNotFound) {
		return groupOutcome{err: fmt.Errorf("remove the earlier runner container: %w", rmErr), results: nil}
	}
	id, err := run.client.CreateContainer(ctx, cfg)
	if err != nil {
		return groupOutcome{err: fmt.Errorf("start the browser-test runner: %w", err), results: nil}
	}
	defer c.removeRunner(cleanup, run.client, id)
	logsDone := c.followRunner(ctx, run.client, id)

	published, err := c.waitForFakes(ctx, run.client, id, apptest.ControlDir(run.resultsDir, index))
	if err != nil {
		<-logsDone
		// A runner that refused every test (invalid files) ends before the hand-over, with its report.
		if results, reportErr := apptest.ReadReport(apptest.ReportFile(run.resultsDir, index)); reportErr == nil {
			return groupOutcome{err: nil, results: results}
		}
		return groupOutcome{err: err, results: nil}
	}
	appEnv, err := g.AppEnv(spec.InNetwork, apptest.Alias(spec.AppID), published)
	if err != nil {
		return groupOutcome{err: err, results: nil}
	}
	if startErr := c.startAppForTests(ctx, run, appEnv); startErr != nil {
		return groupOutcome{err: startErr, results: nil}
	}
	defer c.stopAppAfterTests(cleanup, run.target.AppID)

	controlDir := apptest.ControlDir(run.resultsDir, index)
	started := filepath.Join(controlDir, apptest.AppStarted)
	if writeErr := os.WriteFile(started, nil, osutil.FilePermDefault); writeErr != nil {
		return groupOutcome{err: fmt.Errorf("hand the app over to the runner: %w", writeErr), results: nil}
	}
	exitCode, err := run.client.ContainerWait(ctx, id)
	<-logsDone
	if err != nil {
		if ctx.Err() != nil {
			return groupOutcome{err: errAppRunStopped, results: nil}
		}
		return groupOutcome{err: fmt.Errorf("wait for the browser-test runner: %w", err), results: nil}
	}
	if rmErr := os.RemoveAll(controlDir); rmErr != nil {
		c.out.Verbosef("remove %s: %v", controlDir, rmErr)
	}
	results, err := apptest.ReadReport(apptest.ReportFile(run.resultsDir, index))
	if err != nil {
		return groupOutcome{err: fmt.Errorf("%w with status %d: %w", errRunnerExited, exitCode, err), results: nil}
	}
	return groupOutcome{err: nil, results: results}
}

func relabelBinds(ctx context.Context, client containerruntime.ContainerClient) bool {
	_, _, relabel := stack.RuntimeUser(ctx, client)
	return relabel
}

// followRunner copies the runner's output to the terminal until it exits; the channel closes then.
func (c *AppCommand) followRunner(
	ctx context.Context,
	client containerruntime.ContainerClient,
	id string,
) <-chan struct{} {
	done := make(chan struct{})
	logs, err := client.ContainerLogs(ctx, id, true, "all")
	if err != nil {
		c.out.Warningf("cannot show the browser-test runner's output: %v", err)
		close(done)
		return done
	}
	go func() {
		defer close(done)
		if _, err := io.Copy(os.Stdout, logs); err != nil {
			c.out.Verbosef("copy the browser-test runner's output: %v", err)
		}
		if err := logs.Close(); err != nil {
			c.out.Verbosef("close the browser-test runner's output: %v", err)
		}
	}()
	return done
}

// waitForFakes waits until the runner's fakes listen, and returns the host port of each published container port.
func (c *AppCommand) waitForFakes(
	ctx context.Context,
	client containerruntime.ContainerClient,
	id, controlDir string,
) (map[int]int, error) {
	deadline := time.Now().Add(runnerStartTimeout)
	for {
		if _, err := os.Stat(filepath.Join(controlDir, apptest.FakesListening)); err == nil {
			break
		}
		state, err := client.ContainerState(ctx, id)
		if err != nil {
			return nil, fmt.Errorf("inspect the browser-test runner: %w", err)
		}
		if !state.Running {
			return nil, fmt.Errorf(
				"%w with status %d before the app started (its output is above)",
				errRunnerExited,
				state.ExitCode,
			)
		}
		if time.Now().After(deadline) {
			return nil, fmt.Errorf("%w within %s", errRunnerNotReady, runnerStartTimeout)
		}
		select {
		case <-ctx.Done():
			return nil, errAppRunStopped
		case <-time.After(handOverPoll):
		}
	}
	info, err := client.ContainerInspect(ctx, id)
	if err != nil {
		return nil, fmt.Errorf("inspect the browser-test runner: %w", err)
	}
	return apptest.PublishedPorts(info.Ports), nil
}

// startAppForTests starts the app detached, as studioctl run -d does, with --env and the fakes' variables (last, so
// they win).
func (c *AppCommand) startAppForTests(ctx context.Context, run *appTestRun, fakeEnv []string) error {
	flags := runFlags{
		appPath:        run.target.Detection.AppRoot,
		mode:           run.flags.mode,
		imageTag:       run.flags.imageTag,
		env:            append(slices.Clone(run.flags.env), fakeEnv...),
		startupTimeout: run.flags.startupTimeout,
		runtimeVersion: run.flags.runtimeVersion,
		detach:         true,
		pullImage:      false,
		randomHostPort: true,
		devFrontend:    false,
		skipBuild:      run.flags.skipBuild || run.built,
		jsonOutput:     false,
	}
	err := c.run.runTarget(ctx, run.target, nil, flags)
	run.built = run.built || err == nil
	if err != nil {
		return fmt.Errorf("start the app: %w", err)
	}
	return nil
}

func (c *AppCommand) stopAppAfterTests(ctx context.Context, appID string) {
	stopCtx, cancel := context.WithTimeout(ctx, runnerCleanupTime)
	defer cancel()
	if err := c.stop.stopApps(stopCtx, appID, appStopFlags{appPath: "", all: false, jsonOutput: false}); err != nil {
		c.out.Warningf("stop %s: %v", appID, err)
	}
}

func (c *AppCommand) removeRunner(ctx context.Context, client containerruntime.ContainerClient, id string) {
	removeCtx, cancel := context.WithTimeout(ctx, runnerCleanupTime)
	defer cancel()
	if err := client.ContainerRemove(removeCtx, id, true); err != nil &&
		!errors.Is(err, containerruntime.ErrContainerNotFound) {
		c.out.Warningf("remove the browser-test runner: %v", err)
	}
}

// writeAppTestSchema copies the per-app schema the runner generated beside the app's tests, where it changed.
func (c *AppCommand) writeAppTestSchema(resultsDir string, tests []apptest.Test, appID string) {
	written, err := apptest.CopySchema(resultsDir, apptest.TestDirs(tests, appID))
	for _, f := range written {
		printRunStatusf(c.out, "Schema: wrote %s", f)
	}
	if err != nil {
		c.out.Warningf("%v", err)
	}
	if err := os.Remove(apptest.SchemaOutFile(resultsDir)); err != nil && !errors.Is(err, os.ErrNotExist) {
		c.out.Verbosef("remove the generated schema: %v", err)
	}
}

// printAppTestSummary prints the outcome of every group and returns an error when a test failed or a group did not run.
func (c *AppCommand) printAppTestSummary(groups []apptest.Group, outcomes []groupOutcome, resultsDir string) error {
	passed, failed := 0, 0
	var lines []string
	for i, g := range groups {
		if i >= len(outcomes) {
			lines = append(lines, fmt.Sprintf("group %d (%s): not run, the run was stopped", i+1, g.Describe()))
			failed += len(g.Tests)
			continue
		}
		o := outcomes[i]
		if errors.Is(o.err, errAppRunStopped) {
			lines = append(lines, fmt.Sprintf("group %d (%s): stopped before its tests ended", i+1, g.Describe()))
			failed += len(g.Tests)
			continue
		}
		if o.err != nil {
			lines = append(
				lines,
				fmt.Sprintf("group %d (%s): %d test(s) not run: %v", i+1, g.Describe(), len(g.Tests), o.err),
			)
			failed += len(g.Tests)
			continue
		}
		for _, r := range o.results {
			if r.OK {
				passed++
				continue
			}
			failed++
			lines = append(lines, fmt.Sprintf("FAIL %s (%s)", r.Name, filepath.Base(r.File)))
		}
	}
	c.out.Println("")
	label := runStatusLabel("Browser tests:", ui.ColorGreen)
	if failed > 0 {
		label = runStatusLabel("Browser tests:", ui.ColorRed)
	}
	printRunStatusf(c.out, "%s %d passed, %d failed (%d group(s))", label, passed, failed, len(groups))
	for _, l := range lines {
		printRunStatusf(c.out, "  - %s", l)
	}
	printRunStatusf(c.out, "%s %s", runStatusLabel("Results:", ui.ColorBlue), resultsDir)
	if failed > 0 {
		return fmt.Errorf("%w: %d of %d", errBrowserTestsFailed, failed, passed+failed)
	}
	return nil
}
