# studioctl with the `localtest-v2` runtime

A vendored copy of the studioctl source from `Altinn/altinn-studio`, so the `localtest-v2` runtime can be developed
next to the components it starts and upstreamed later. Pin, copied paths, baseline commit, how to produce the upstream
patch and how to sync: [`UPSTREAM.md`](UPSTREAM.md). The stack's conventions (manifest, front door, service
discovery, ports, certificate, volumes, the app environment): [`../CONVENTIONS.md`](../CONVENTIONS.md). Original design
(a dated record): [`../../planned-components/studioctl-integration.md`](../../planned-components/studioctl-integration.md).

## Layout

The monorepo layout is kept, so relative paths resolve as upstream.

| Path | What |
| --- | --- |
| `src/cli` | studioctl (Go), `studioctl-server` (C#), `studioctl-server-tests`, `common/dotnet`; the Makefile and `.gitignore` live here (`build/`, `bin/`, `obj/` are ignored) |
| `src/Runtime/devenv` | Go module `altinn.studio/devenv`, replaced into `src/cli/go.mod` |
| `src/Runtime/common/dotnet/Altinn.Studio.Runtime.Common` | `HostBridge` and `EnvTopology` sources compiled into `studioctl-server` |
| `src/common/go`, `src/common/app-contract` | Go modules `altinn.studio/common` and `altinn.studio/app-contract`, replaced into `src/cli/go.mod`; the app contract's `runtime-versions/9.json` is what a v9 app's local run gets (and what the Aspire package embeds) |
| `src/common/dotnet/` (`Altinn.Studio.Common`, `…AppTesting`, `…Sources.props`) | Referenced by `studioctl-server` and its tests |
| `src/App/` (two Dockerfiles each with its `.dockerignore`, `template/v9/src`, the App library's public API snapshot) | Studio's default Dockerfiles that `studioctl-server` embeds, and what tests read |
| `src/Runtime/localtest/infra` | Files staged by `make dev-install` |

## Dev loop

```sh
cd localtest/studioctl/src/cli
make dev-install                            # builds build/dev-home/bin/{studioctl,studioctl-server}
export STUDIOCTL_HOME=$PWD/build/dev-home
build/dev-home/bin/studioctl env up -r localtest-v2 [--with <group>] [--without <group>] [--dev-<container>[=<path>]] [--latest] [--minimal] [--host <name>] [--port <n>]
build/dev-home/bin/studioctl env logs [-c <container>]
build/dev-home/bin/studioctl env down        # env reset also deletes the manifest's volumes
```

- `--with <group>` starts an optional group (`dialogporten`, `receipt`, `correspondence`, `arbeidsflate`,
  `monitoring`, or `everything`): its root containers and what they depend on (`--with correspondence` also starts
  Dialogporten's WebApi, Service host and Redis: Correspondence creates its dialogs through the WebApi, and the Service
  host publishes their events). `--without <group>` leaves out a group's own roots; a
  container another enabled group depends on still starts. The groups are in the manifest; `everything` is a constant.
- `--dev-<container>[=<path>]` builds the container's image from a Dockerfile, or a
  directory holding `Dockerfile`, default the current directory, tags it `localtest-v2-dev-<container>` and runs it
  instead of the pinned image. A Dockerfile inside the current directory builds with the current directory as context
  (`cd localtest && … --dev-postgres=postgres/Dockerfile`), one elsewhere with its own directory. Example:
  `cd localtest/components/storage && studioctl env up -r localtest-v2 --dev-storage`.
- `--latest` runs the research images at `latest` instead of their `sha-` pin.
- `--host <name>` and `--port <n>` move the public origin (default `http://local.altinn.cloud:8000`, the manifest's
  `public` section): the front door's published port, every `{{origin}}` value, the containers' host-gateway names
  (`<name>` and its `pdf.`, `workflow-engine.`, `app-frontend.`, `af.` subdomains). `--port 0` picks a free port. The
  state file records both; `env status` prints the origin ("Access the platform at", `url` in `--json`), and `env down`, `run`, `app env` and studioctl-server use the
  recorded origin. A plain `env up` keeps it; `env up` with other values stops the environment and starts it at the new
  origin. A custom host must resolve to loopback (the user's own `/etc/hosts` line; `env hosts add` writes the default
  names only): `env up` refuses with the line to add otherwise.
- `env logs -c <container>` shows the container's log also when it has stopped (the shared
  `internal/cmd/env/stack/log_streamer.go`). `make dev-install` runs `studioctl self install`, which stops every
  environment and app first.

Gotcha: `STUDIOCTL_HOME` must be short. studioctl-server listens on a Unix socket under it, and a socket path over
107 characters fails `env up` with "invalid argument"; a worktree under `/home/agent/code/.worktrees/<task>/localtest/studioctl/src/cli/build/dev-home`
is too long, so point a short symlink (for example `/home/agent/<task>-home`) at `build/dev-home` and use that.

Gotcha: only one runtime runs at a time. `env up` refuses to start one while the other has a running container
(`envtypes.EnsureNoOtherActive`), whatever its port, and an omitted `-r` means the runtime that is running.

## The manifest

[`src/cli/internal/localtestv2/manifest/manifest.json`](src/cli/internal/localtestv2/manifest/manifest.json) (format:
its [README](src/cli/internal/localtestv2/manifest/README.md)) lists the public origin's defaults (`public`), the containers (registry, tag, `envs` with the origin's placeholders,
`dependsOn`, named `volumes`, optional `port` and `health`) and the groups (root containers). Everything else is the
loader's: network, container names, aliases, host mappings, the certificate mounts, the `services__<name>__http__0`
variables, the one published port, health, dev builds. studioctl embeds the file. Its test validates it; the golden
snapshot `internal/cmd/env/localtestv2/testdata/environment.golden.json` pins what the loader builds from it
(`STUDIOCTL_UPDATE_GOLDEN=1 go test ./internal/cmd/env/localtestv2/` regenerates it). The pin moves only with
`localtest/tools/bump-tag.sh sha-<commit>`. CI: [`.github/workflows/manifest-parity.yml`](../../.github/workflows/manifest-parity.yml).

To add a container: add it to `manifest.json` and to a group's roots or another container's `dependsOn`, its image to
`.github/workflows/images.yml`, its database init script to `localtest/postgres/Dockerfile` (a container with a database also gets a
`{{password:<role>}}` per role: a `<ROLE>_PASSWORD` variable on `postgres` and the same placeholder in its own settings,
see the [manifest README](src/cli/internal/localtestv2/manifest/README.md#database-users-and-passwords)); then run `go test ./...`
under `src/cli` and regenerate the snapshot. No Go change is needed.

## Not mergeable yet

The code under `src/` is written for the monorepo: no task numbers and no relative links out of `src/`. What still
names this repository, each by absolute URL or image reference, and must change before
[altinn-studio#21394](https://github.com/Altinn/altinn-studio/pull/21394) can merge:

| Where (under `src/cli/`) | What | Before merging |
| --- | --- | --- |
| `internal/localtestv2/manifest/manifest.json`, its README's example, `internal/cmd/env/localtestv2/testdata/environment.golden.json` | The research images, `ghcr.io/ivarne-agent/localtest-research/localtest-*` | Images built and published from the monorepo |
| `internal/localtestv2/manifest/manifest_internal_test.go` (`redisImage`, `TestTheResearchImagesShareOnePin`), `internal/cmd/env/localtestv2/loader_internal_test.go` (`--latest`) | The same registry prefix in test code | Follows the images |
| `internal/localtestv2/manifest/README.md` ("Tags", "The certificate", "Changing it", the Postgres and Redis images) | Links to `bump-tag.sh`, the certificate's README, the Postgres and Redis Dockerfiles, the Aspire package and `manifest-parity.yml` | Follows the images' sources and tooling |
| `internal/cmd/env/localtestv2/doc.go`, `certs.go` | Where the components are built; the test key pair's origin | Follows the images' sources |
| `internal/appsecrets/appcodes_golden_test.go`, `internal/cmd/app/env_golden_internal_test.go` | The Aspire package that compares against these goldens | The Aspire package's home |
| `docs/localtest-v2.md` ("Images") | The research repository as the components' source, `--latest`, a `--dev-<container>` example | Follows the images' sources |

The conventions the code depends on (manifest, tags, service names, port and health, the certificate, volumes) are
stated in `src/cli/internal/localtestv2/manifest/README.md`; [`../CONVENTIONS.md`](../CONVENTIONS.md) points there for
those.

## What the localtest-v2 change adds

Paths below are under `src/cli/`.

| Where | What |
| --- | --- |
| `internal/localtestv2/manifest/` | The manifest (`manifest.json`, `README.md`) and its reader and validation (`manifest.go`): known keys, references, no cycles, every container reached by a group, values in range; the groups' transitive selection in start order. `origin.go`: the `public` section, the five placeholders (`{{origin}}`, `{{host}}`, `{{port}}`, `{{origin:<sub>}}`, `{{host:<sub>}}`), their validation and resolution for a host and port |
| `internal/cmd/env/localtestv2/` | The runtime. `containers.go`: one container per selected manifest entry, in dependency order, alias its name, the public hosts and `host.docker.internal` on the host gateway, the certificate at `/certs`, its `envs` then `services__*` for every running HTTP container, the public port (8000, `--port`) published from `localtest` only (all interfaces, so the containers reach it through the gateway). `groups.go`: `--with`/`--without`/`everything`. `dev.go`: `--dev-<container>` paths. `apps.go`: every teardown removes the container-mode apps (label `altinn.studio/localtest-v2=app`) before the network. `health.go`: each container's health (HTTP path or TCP) checked from a short-lived probe container on the stack's network (the manifest's Postgres image, bash `/dev/tcp`), created through the container client and gating what depends on it; then the front door's `/health` through the public origin. `origin.go`: `--host`/`--port`, the origin a plain `env up` keeps, `--port 0`'s free port, a custom host's resolution check. `env.go`: up, down, reset (the manifest's volumes), logs, status, all on the shared `internal/cmd/env/stack` (apply, destroy, status snapshot, logs), with nothing imported from the localtest runtime's package. `certs.go`: the embedded test certificate |
| `../Runtime/devenv/pkg/resource` | `ContainerLifecycleOptions.ReadinessProbe`: a check the executor runs once a container is ready and before its dependents start. `executor/container/running.go`: `GraphRunning`, whether a container with a graph's ownership label runs, which `stack.Active` (every runtime's `Env.Active`) and `localtestv2.Current` share |
| `internal/cmd/env/localtestv2/runtime.go` | The runtime's own `env up` flags (`--with`, `--without`, `--latest`, `--minimal`, `--host`, `--port`, `--dev-<container>[=<path>]` for every manifest container) and their help, bound through the `envtypes.Runtime` interface; `UpOptions.DevComponents` maps container to path. `env up` parses `-r` first and then only the chosen runtime's flags, so another runtime's flag is refused by name |
| `internal/cmd/env/active.go`, `registry/` | `-r <runtime>` with one runtime at a time: `ResolveRuntime` defaults to the runtime with a running container (each runtime's `Env.Active`, from its devenv graph label), else localtest |
| `internal/cmd/env/stack/log_streamer.go`, `internal/cmd/env/status.go` | The log streamer shows a stopped container's log; the status payload carries localtest-v2's origin (main's `url`), mode and emulated containers |
| `internal/envtopology/` | The `arbeidsflate` host `af.local.altinn.cloud` (`env hosts add`); `NewLocalAt`, the public URLs at another host |
| `internal/localtestv2/state.go` | The state file: the configuration the stack was started with (certificate directory, public host and port, enabled groups, `--latest`, `--minimal`), never the evidence that it runs. `Current` is the one answer outside the runtime: the recorded configuration, and whether the stack runs, which is a running container with the runtime's graph label (`GraphID`, as `Env.Active` checks); without a state file it does not ask the container runtime, and a file without running containers (a reboot, a `docker rm`) is `Stale` and counts as down. `Environment.Topology` gives `run`, `app env` and the dev-server route the recorded origin while the stack runs. Inside the runtime the file is read as the started configuration: `env up` on a running environment converges it when the groups, the origin or `--latest` differ |
| `internal/cmd/app/{env,config,run}.go` | What localtest-v2 adds to main's two setups (runner code, pinned by `testdata/app-environment.golden.json`: `cases` for v8 apps, `runtimeVersionCases` for v9 apps; `studioctl app env` prints the environment): a `stackRun` while localtest-v2 runs (`localtestv2.Current`, through the command's container client) with the Arbeidsflate and Access Management links and the platform's logout, in the platform values both setups share, so a v9 app's runtime directory has them too; a v9 app's platform API endpoints at its route `{{origin}}/platform-proxy/<org>/<app>/` (`platformAPIBase`), unconditionally against localtest-v2; for v8 apps only, marked `v8 compatibility:`, the certificate variables (a traversal from the physical app root) and `AppSettings__RuntimeSecretsDirectory`. The app then listens on `0.0.0.0`, because the front door reaches it as `host.docker.internal:<port>`. `run --mode container` (`onStackNetwork`): the container on the stack's network `localtest-v2_network` under the alias `<org>-<app>`, the public host names on the host gateway, the certificate at `/certs`, Kestrel on `0.0.0.0:5005`, its loopback port for discovery and the label `altinn.studio/front-door-url`; refused at a custom origin |
| `internal/appsecrets/localclient.go`, `internal/cmd/app/run.go` (`provisionLocalMaskinporten`) | The local Maskinporten client (TODO.md task 67): on `run` and `app env` against localtest-v2, unless the developer stored a client, `maskinporten-settings.json` for the stack's fake (`<origin>/localtest/api/maskinporten/`, `<org>-localtest`, an RSA key generated once per app and kept), owner-only and atomic, in the runtime directory's `provisioned-secrets/`, golden `internal/appsecrets/testdata/local-maskinporten.golden.json`; `show`, `remove` and `doctor` treat it as no client. `internal/cmd/app/env.go` also sets `AppSettings__RuntimeSecretsDirectory` for app-lib 8 |
| `internal/localtestv2/passwords.go`, `internal/localtestv2/manifest/passwords.go`, `internal/cmd/env/localtestv2/passwords.go` | The database passwords (task 62): the manifest's `{{password:<role>}}` and its roles (the `postgres` variables that carry one), the installation's password file `data/generated/localtest-v2/secrets/postgres-passwords.json` (a random password per role, owner-only, written atomically, missing roles filled before anything starts; its digest in the state file, so a changed file converges a running stack), and the reconciliation in Postgres after its readiness check (`psql` over the Unix socket, the passwords from the container's environment) ([manifest README](src/cli/internal/localtestv2/manifest/README.md#database-users-and-passwords)) |
| `../Runtime/devenv/pkg/container/podman/podman.go` | The Podman CLI client passes a container's environment in an owner-only temporary `--env-file`, not as `-e` arguments, so the database passwords are not in a process listing. With the Engine API client (`dockerapi`, main's own since altinn-studio#21724) and Podman alike: tmpfs mounts (minimal mode), and a removed container takes its anonymous volumes with it (`v=1`, `rm --volumes`) |
| `internal/localtestv2/frontdoor/` | The client of the front door's API: `GET localtest/api/apps`, waiting for an app's registration, `PUT`/`DELETE localtest/api/routes/frontend-dev-server` |
| `internal/cmd/run_frontdoor.go`, `run.go` | `studioctl run` goes on without localtest-v2 when the stack's containers are gone, and stops before it builds the app when they run but its front door does not answer, with the fact and `env up -r localtest-v2` / `env down -r localtest-v2` (`runTopology`); otherwise, while the stack runs, it waits until the front door lists the app at `http://host.docker.internal:<port>` (a container: at its alias on the stack's network) with a provisioning that succeeded since the run started (and says so when the front door does not answer); a provisioning the front door `rejected` since then (test data with errors, task 79) ends the wait at once, stops the app and prints the errors with the app's `App/wwwroot/testData.json`, and a timeout after a `failed` provisioning names that failure instead of Storage's metadata (`frontDoorWatch`, `frontdoor.RejectedError`); with `--dev-frontend` it routes `app-frontend.<public host>` to `http://host.docker.internal:8080` for the run's length, in process and container mode; a detached run leaves the route until `stop` stops the last app. The topology of a run is localtest-v2's origin while it runs, else main's recorded localtest port (`env up --port`) |
| `internal/studioctlserver/client.go` | While localtest-v2 runs (`localtestv2.Current`, a container check whenever there is a state file), studioctl-server runs with `Localtest__RegisterApps=true`, the front door at the recorded port and without the host bridge; every start and reconcile decides it afresh, so a stale state file starts the server as without localtest-v2. `env up` restarts it once the containers are healthy, `env down` reconciles it |
| `studioctl-server/Discovery/FrontDoorRegistration.cs`, `AppRegistry.cs`, `ServiceCollectionExtensions.cs`, `Studioctl/Endpoints.cs` | Discovery registers each app it finds (a `studioctl run`'s or one started from an IDE) with `PUT {Localtest:Url}localtest/api/apps/{org}/{app}` and the address `http://host.docker.internal:<port>` (a container that discovery reports with a `frontDoorUrl`, from its `altinn.studio/front-door-url` label: that address; `Container/ContainerDiscovery.cs`), logs the provisioning result, retries a failure on the next refresh but not a rejection (`422`, logged as an error with every error) until the app restarts, registers again an app that restarted (another process or container) or that the front door's `GET localtest/api/apps` no longer lists, and `DELETE`s an app it registered that is gone. These calls run beside discovery, at most one per app, so a slow front door delays only that app, and an app's start completes only after its own registration has an outcome; the status endpoint reports `localtest.registerApps`. The front door, the 503 pages and the provisioning are the localtest image's (`../../localtest/README.md`) |
| `studioctl-server/Studioctl/LocalRunRules.cs`, `LocalRunAcceptance.cs` | The local run's decision split in two: the rules (the model's decision and studioctl's words for it, with the tool and its runtime version option as `LocalRunWording`), which depend on nothing but the model, so the Aspire package compiles the same file; and the reading of the working copy as git has it (LibGit2Sharp), which stays in `LocalRunAcceptance`. `studioctl-server-tests/Studioctl/LocalRunGoldenTests.cs` writes the decision for every app of `testdata/local-run-apps.json` to `testdata/local-run.golden.json`, which the package's tests are held to |
| `internal/cmd/apptest.go`, `internal/apptest/` | `studioctl app test` (TODO.md task 80): the browser tests of `localtest/browser-tests/` in the runner's container on the stack's network. `apptest`: the test files and their fakes, the groups by set of fakes (each fake a port of the container from 8001), the runner container (alias `browser-tests-<org>-<app>`, the public hosts at the host gateway, the app read-only at `/work`, the results at `/results`, the stack's app-container label so `env down` removes a leftover one; for a process app each fake's port published on a free loopback port), the app's variables per mode, the results folder (emptied only when an earlier run made it), the report and the per-app schema copied beside the tests. `apptest.go`: per group the runner, then the app through `runTarget` (detached, the fakes' variables as `--env`, built once), the hand-over file, the runner's output, then `stopApps` and the runner removed; a summary and exit 1 on a failure. The runner image is the manifest's `tools.browserTests` (pulled on first use; `env up` never pulls it), or `--runner-image`, or `--dev-runner <path>` (built as `localtest-v2-dev-browser-tests`). One run per app at a time: a lock file per app below the home (`app-test/<org>-<app>.lock`, `osutil.TryAcquireFileLock`) refuses a second run of the app, whose runner would take the first's container name and alias |
| `studioctl-server-tests/`, `*_test.go` | Tests of the above |
| `README.md` ("localtest-v2"), `docs/`, `CHANGELOG.md`, the bundled skill (`../../agents/_skills/app-development/SKILL.md`) | Docs |
