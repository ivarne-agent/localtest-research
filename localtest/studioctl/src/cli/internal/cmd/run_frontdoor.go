package cmd

import (
	"context"
	"errors"
	"fmt"
	"net/url"
	"strconv"
	"strings"
	"time"

	envlocaltest "altinn.studio/studioctl/internal/cmd/env/localtest"
	envlocaltestv2 "altinn.studio/studioctl/internal/cmd/env/localtestv2"
	"altinn.studio/studioctl/internal/config"
	"altinn.studio/studioctl/internal/envtopology"
	"altinn.studio/studioctl/internal/localtestv2"
	"altinn.studio/studioctl/internal/localtestv2/frontdoor"
	"altinn.studio/studioctl/internal/osutil"
	"altinn.studio/studioctl/internal/ui"
)

// Against localtest-v2, the front door (the localtest container) routes /{org}/{app}/ to an app once studioctl-server
// has registered it, and provisions the app from its API on registration. A run waits for that. With --dev-frontend,
// the run also routes app-frontend.<public host>, where the app's assets then point, to the frontend dev server on
// the host's port 8080, where the localtest runtime's host bridge sent that host too (`yarn docker` in the app frontend
// builds and serves dist there with CORS, `yarn start --port 8080` runs Vite there), and removes the route when the run
// stops. Without localtest-v2 both do nothing.
const frontendDevServerPort = 8080

var (
	errFrontDoorRegistration = errors.New("the localtest-v2 front door has not registered the app")
	errFrontDoorUnreachable  = errors.New("the localtest-v2 front door does not answer")
)

// findLocaltestV2 is the localtest-v2 environment an app run and its environment go by (localtestv2.Current). None
// without a config.
func findLocaltestV2(
	ctx context.Context,
	cfg *config.Config,
	containers localtestv2.ContainerClientFunc,
) (localtestv2.Environment, error) {
	if cfg == nil {
		var none localtestv2.Environment
		return none, nil
	}
	v2, err := localtestv2.Current(ctx, cfg, containers)
	if err != nil {
		return v2, fmt.Errorf("find localtest-v2: %w", err)
	}
	return v2, nil
}

// appTopology is the public URLs an app is configured with: the running localtest-v2 environment's origin (env up
// --host, --port), else the port the localtest runtime was last started with (env up --port), else the default.
func appTopology(
	ctx context.Context,
	cfg *config.Config,
	containers localtestv2.ContainerClientFunc,
) (envtopology.Local, error) {
	if cfg == nil {
		return envtopology.NewLocal(envtopology.DefaultIngressPortString()), nil
	}
	v2, err := findLocaltestV2(ctx, cfg, containers)
	if err != nil {
		return v2.Topology(), err
	}
	if v2.Running {
		return v2.Topology(), nil
	}
	topology, err := envlocaltest.RecordedTopology(cfg)
	if err != nil {
		return topology, fmt.Errorf("read localtest port: %w", err)
	}
	return topology, nil
}

// runTopology is the public URLs an app run uses: the running localtest-v2 environment's origin (env up --host,
// --port), else the default. A recorded environment whose containers are gone (a reboot, a docker rm) is down, so the
// run goes on without it. A running one whose front door does not answer stops the run here, before the app is built,
// rather than when the registration wait times out.
func (c *RunCommand) runTopology(ctx context.Context) (envtopology.Local, error) {
	v2, err := findLocaltestV2(ctx, c.cfg, c.containerClient)
	if err != nil {
		return v2.Topology(), err
	}
	if !v2.Running {
		return appTopology(ctx, c.cfg, c.containerClient)
	}
	topology := v2.Topology()
	if _, err := frontdoor.NewClient(topology.LocaltestURL()).Apps(ctx); errors.Is(err, frontdoor.ErrUnreachable) {
		bin := osutil.CurrentBin()
		return topology, fmt.Errorf(
			"%w at %s; start it with '%s env up -r %s', or stop localtest-v2 with '%s env down -r %s'",
			errFrontDoorUnreachable, topology.LocaltestURL(), bin, envlocaltestv2.Name, bin, envlocaltestv2.Name,
		)
	}
	return topology, nil
}

// hostAppURL is the address the front door reaches an app on the host at: baseURL's port through the host gateway.
func hostAppURL(baseURL string) (string, error) {
	parsed, err := url.Parse(baseURL)
	if err != nil {
		return "", fmt.Errorf("parse app URL %q: %w", baseURL, err)
	}
	port, err := strconv.Atoi(parsed.Port())
	if err != nil {
		return "", fmt.Errorf("app URL %q has no port: %w", baseURL, err)
	}
	return frontdoor.AppURL(port), nil
}

// waitForFrontDoorRegistration waits, while the localtest-v2 runtime runs, until the front door lists the app at want
// (hostAppURL for an app on the host, the alias on the localtest-v2 network for an app container) with a provisioning that
// succeeded at or after since.
func waitForFrontDoorRegistration(
	ctx context.Context,
	cfg *config.Config,
	containers localtestv2.ContainerClientFunc,
	topology envtopology.Local,
	appID string,
	want string,
	since time.Time,
	timeout time.Duration,
) error {
	if v2, err := findLocaltestV2(ctx, cfg, containers); err != nil || !v2.Running {
		return err
	}
	org, app, _ := strings.Cut(appID, "/")

	waitCtx, cancel := context.WithTimeout(ctx, timeout)
	defer cancel()
	err := frontdoor.NewClient(topology.LocaltestURL()).WaitForApp(waitCtx, org, app, want, since)
	switch {
	case err == nil:
		return nil
	case ctx.Err() != nil:
		return fmt.Errorf("wait for the front door: %w", ctx.Err())
	case errors.Is(err, frontdoor.ErrUnreachable):
		return fmt.Errorf(
			"%w %s within %s: the front door at %s does not answer; check '%s env status -r %s'",
			errFrontDoorRegistration, appID, timeout, topology.LocaltestURL(), osutil.CurrentBin(), envlocaltestv2.Name,
		)
	default:
		return fmt.Errorf("%w %s at %s within %s: %w", errFrontDoorRegistration, appID, want, timeout, err)
	}
}

// registerDevFrontend routes the frontend dev server host to the dev server for a `--dev-frontend` run against
// localtest-v2, and returns what removes the route again. Without the flag or the running runtime it does nothing.
func (c *RunCommand) registerDevFrontend(
	ctx context.Context,
	topology envtopology.Local,
	flags runFlags,
) (func(), error) {
	noop := func() {}
	if !flags.devFrontend || c.cfg == nil {
		return noop, nil
	}
	if v2, err := findLocaltestV2(ctx, c.cfg, c.containerClient); err != nil || !v2.Running {
		return noop, err
	}
	client := frontdoor.NewClient(topology.LocaltestURL())
	if err := client.PutFrontendDevServer(ctx, frontdoor.AppURL(frontendDevServerPort)); err != nil {
		return noop, fmt.Errorf("route the frontend dev server: %w", err)
	}
	c.out.Verbosef(
		"Routed %s to the frontend dev server on port %d",
		topology.FrontendDevServerHostName(),
		frontendDevServerPort,
	)
	return func() {
		cleanupCtx, cancel := context.WithTimeout(context.WithoutCancel(ctx), studioctlServerCleanupTimeout)
		defer cancel()
		if err := client.DeleteFrontendDevServer(cleanupCtx); err != nil {
			c.out.Verbosef("failed to remove the frontend dev server route: %v", err)
		}
	}, nil
}

// removeFrontendDevServerRouteBestEffort removes the front door's route for the frontend dev server while localtest-v2
// runs, as a foreground `run --dev-frontend` does when it stops. Nothing to remove is not a failure.
func removeFrontendDevServerRouteBestEffort(
	ctx context.Context,
	cfg *config.Config,
	containers localtestv2.ContainerClientFunc,
	out *ui.Output,
) {
	if cfg == nil {
		return
	}
	v2, err := findLocaltestV2(ctx, cfg, containers)
	if err != nil || !v2.Running {
		return
	}
	cleanupCtx, cancel := context.WithTimeout(context.WithoutCancel(ctx), studioctlServerCleanupTimeout)
	defer cancel()
	if err := frontdoor.NewClient(v2.Topology().LocaltestURL()).DeleteFrontendDevServer(cleanupCtx); err != nil {
		out.Verbosef("failed to remove the frontend dev server route: %v", err)
	}
}
