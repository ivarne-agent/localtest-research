# Altinn.App.Aspire

A .NET Aspire hosting package that runs the localtest platform (the localtest-v2 container stack) as container
resources of an AppHost. It is a thin loader: it embeds studioctl's
[manifest v2](../../studioctl/src/cli/internal/localtestv2/manifest/README.md)
(`localtest/studioctl/src/cli/internal/localtestv2/manifest/manifest.json`, by relative path, one copy) and starts what
studioctl's `env up -r localtest-v2` starts: the same containers with the same images, environment, `services__*`
variables, mounts and certificate (on volumes of its own, `altinn-localtest-<id>`), and the localtest container as the front door on `http://local.altinn.cloud:8000`,
the only published port. `AddAltinnApp` runs an Altinn app project beside it with the environment `studioctl run`
gives an app and registers it with the front door, which routes it and provisions it. Tasks 21 and 27b of
[`TODO.md`](../../../TODO.md). The conventions both runtimes follow (the manifest, the front door, service discovery,
ports and health, the certificate, the volumes, the app environment) are in
[`localtest/CONVENTIONS.md`](../../CONVENTIONS.md); this README describes how the package implements them.

Status (2026-10-23): task 27b done in code and tests and **run under Podman** with the sample (`WithDialogporten()`,
the pin `sha-6d928ad`): only the localtest container publishes a port (8000), the app is registered and provisioned
through it, the smoke suites pass, and restarts reuse the containers; see [Run under Podman](#run-under-podman). Task
30: two apps in one AppHost work, see [Several apps](#several-apps). The package's volumes are its own (`altinn-localtest-<id>`), not
studioctl's (`localtest-v2-<id>`). Task 37: [minimal mode](#minimal-mode),
`AddAltinnLocaltestMinimal()`, in code, tests and the parity golden, and run under Podman on the pin `sha-48648ec`.
Aspire 17.0.2 since 2026-12-26 (from 13.6.2; [Aspire 17](#aspire-17) lists what changed and what each workaround
of 13 became). The documentation stays in this repository until the package is adopted.

| Path | What |
| --- | --- |
| `src/` | The package (`Altinn.App.Aspire`, net10.0, two dependencies: `Aspire.Hosting` and `Aspire.Hosting.Dotnet`, for `AddDotnetProject`) |
| `src/Manifest/` | The manifest reader and its validation, the run specification of each container (`StackSpec`), the app environment (`AppEnvironment`, a port of studioctl's `internal/cmd/app/env.go`) |
| `tests/` | xunit v3: the reader, the golden comparisons with studioctl's snapshots, the application model, the registration against a fake front door |
| [`../samples/app/`](../samples/app) | The sample: `App/`, the `ttd/testapp` fixture completed into an app on app-lib 8.12.15; `App2/`, a copy of it as `ttd/testapp2` that exists only to show two apps in one AppHost; `AppHost/apphost.cs`, a single-file AppHost that adds the default stack, the `dialogporten` group and both apps; and `AppHostMinimal/apphost.cs`, the same apps against [minimal mode](#minimal-mode) (a folder of its own: Aspire 17's CLI takes a single-file AppHost only by the name `apphost.cs`) |

The build is standalone (its own `Directory.Build.props`, `.editorconfig`, csharpier configuration and `global.json`,
SDK 10.0.401): `dotnet build src`, `dotnet test tests`, `dotnet csharpier check .`. The samples build with
`dotnet build ../samples/app/AppHost/apphost.cs` and `../samples/app/AppHostMinimal/apphost.cs`, which needs the
Aspire CLI ([Use](#use)); they add the apps by path, so `dotnet build ../samples/app/App/App.csproj` (and `App2`)
builds the apps. On `Microsoft.NET.Sdk` with the `Aspire.Hosting.AppHost` package a `#:project` reference is a library
reference, so the package's needs no marking (the `Directory.Build.targets` with `IsAspireProjectResource=false` that
`Aspire.AppHost.Sdk` needed is gone).

## Use

An app repository gets an `apphost.cs` beside its `App/` folder:

```csharp
#:package Aspire.Hosting.AppHost@17.0.2
#:package Altinn.App.Aspire@0.1.0-alpha.<run>
using Altinn.App.Aspire;

var builder = DistributedApplication.CreateBuilder(args);

var localtest = builder.AddAltinnLocaltest().WithDialogporten();
builder.AddAltinnApp(localtest, "../App/App.csproj");

await builder.Build().RunAsync();
```

```sh
ASPIRE_CONTAINER_RUNTIME=podman ASPIRE_ENABLE_CONTAINER_TUNNEL=false dotnet run apphost.cs   # or aspire run
```

- **The Aspire CLI.** Since Aspire 17 a C# AppHost needs the Aspire CLI's bundle (DCP and the dashboard), and
  `dotnet run apphost.cs` hands the AppHost to the CLI (`aspire run`). Install it from https://get.aspire.dev or
  `dotnet tool install -g Aspire.Cli`; without one, the build fetches the version that matches the AppHost package
  through `dnx` (beside `dotnet` in an SDK install; on a machine where only a `dotnet` symlink is on `PATH`, put the SDK
  folder on `PATH` too, or the build fails with `ASPIRE009`). The CLI takes a single-file AppHost only by the name
  `apphost.cs`. On its first run it writes `aspire.config.json` beside it and trusts the ASP.NET Core development
  certificate for OpenSSL (`~/.aspnet/dev-certs/trust`; on Linux it reports `PartiallyFailedToTrustTheCertificate`,
  which leaves the browser's trust out and is enough for the dashboard).
- **No environment is needed.** The AppHost keeps the values it generates for the persistent containers (the
  dashboard's OTLP API key, in every container's environment, and a front door port it allocates) in
  `~/.aspire/secrets/<apphost id>/<environment>.json`, which it reads back in every environment
  ([microsoft/aspire#20135](https://github.com/microsoft/aspire/pull/20135)), so the containers are reused from run to
  run in Production as in Development. Each environment has its own file, so the first run in another environment
  recreates the containers once. The CLI runs a single-file AppHost in Development unless `DOTNET_ENVIRONMENT`,
  `ASPIRE_ENVIRONMENT` or `--environment` names another; nothing in the package depends on it.
- **The dashboard** is wherever the Aspire CLI puts it, with the trusted development certificate; the AppHost prints
  the link. The package sets none of the dashboard's ports and the samples' `aspire.config.json` names none: they are
  the CLI's defaults (for a single-file AppHost on 2026-12-26: the UI on `https://localhost:17193`, OTLP/gRPC on 21293,
  the resource service on 22086), which a profile in `aspire.config.json` can change as for any AppHost.
- **The container tunnel** still does not build on Podman 5.7 with Aspire 17.0.2 (DCP 0.27.5): `podman build` refuses
  its generated Dockerfile (`parsing main Dockerfile: … bufio.Scanner: token too long`) and every container fails to
  start, so `ASPIRE_ENABLE_CONTAINER_TUNNEL=false` stays ([Reaching the dashboard from a
  container](#telemetry-in-the-dashboard)). The front door reaches the app through `host.docker.internal` either way.

Stop `studioctl env down -r localtest-v2` first: both need port 8000 at the default origin, and the package refuses to
start while it is taken, naming the holder (or give the AppHost another port, [The public origin](#the-public-origin)). `local.altinn.cloud` must resolve to this machine (`studioctl env hosts add` writes the
entries), because the AppHost registers the app through the front door.

The package is on this repository owner's GitHub Packages feed (see [Publishing](#publishing)), which needs a
personal access token (classic) with `read:packages` even for a public package; a `NuGet.config` beside the AppHost
maps `Altinn.App.Aspire` to `https://nuget.pkg.github.com/ivarne-agent/index.json` with that token
(`packageSourceCredentials`). Without a token, take the `.nupkg` from a GitHub release (`aspire-v*` tags) or a
workflow run's artifact into a local folder source.

| API | What |
| --- | --- |
| `AddAltinnLocaltest(name = "altinn-localtest", configure = null)` | Adds the `default` group's containers and returns the parent resource, which is `Running` once every container is healthy, so an app can `WaitFor` it |
| `.WithGroup(group)` | Adds a group's root containers and what they depend on; `everything` adds every group. An unknown group, `default` (always on) or `monitoring` ([ignored](#the-ignored-monitoring-group)) throws |
| `.WithDialogporten()`, `.WithReceipt()`, `.WithCorrespondence()`, `.WithArbeidsflate()`, `.WithAccessManagement()`, `.WithEverything()` | Typed aliases of `WithGroup`; `GroupMethodsTests` fails when they and the manifest's optional groups (all but `default`, `minimal` and the ignored `monitoring`) differ |
| `.WithFrontendDevServer(port = 8080)` | `studioctl run --dev-frontend`: once the front door is healthy, `PUT localtest/api/routes/frontend-dev-server` with `http://host.docker.internal:<port>`, and every app loads app-frontend from `http://app-frontend.local.altinn.cloud:8000` |
| `AltinnLocaltestOptions.Tag` | Replaces every `sha-` pin (`latest` is studioctl's `--latest`). Any tag that does not start with `sha-` floats and is pulled on every start (`StackSpec.ImageOf`), so a locally built image needs a `sha-…` tag (for example `sha-mylocal`): under another tag the pull fails and the container never starts. Default: the manifest's pins |
| `AltinnLocaltestOptions.DataDirectory` | Default `~/.altinn-app-aspire`: the shared test certificate in `certs/` and the files that ship with the manifest in `files/` (world-readable, as studioctl writes them), the apps' runtime directories in `apps/<org>/<app>/runtime` (a v9 app's `runtime-config/` and `app-secrets/`, every app's secrets in `provisioned-secrets/`, studioctl's layout) and data-protection keys in `apps/<org>/<app>/keys`, the installation's database passwords in `secrets/postgres-passwords.json` (owner-only; a random password per role, generated when the AppHost first starts and set in Postgres before its dependants start, see the [manifest README](../../studioctl/src/cli/internal/localtestv2/manifest/README.md#database-users-and-passwords); known gap, left as is: DCP passes the containers' environment, passwords included, on its `podman create … -e KEY=VALUE` command line while it runs, task 62). The platform's data (Postgres, blobs, policies, the localtest app's routes) is not here but in the package's named volumes, `altinn-localtest-<id>`; studioctl's are its own |
| `AltinnLocaltestOptions.Groups` | The same as `WithGroup` for each |
| `AltinnLocaltestOptions.PostgresHostPort` | Publishes Postgres on this loopback port, for `psql`; default none, as studioctl |
| `AltinnLocaltestOptions.PublicHost`, `.PublicPort` | The public origin's host and port ([The public origin](#the-public-origin)); null is the manifest's (`local.altinn.cloud`, 8000), `PublicPort = 0` a port Aspire allocates |
| `AddAltinnApp(localtest, projectPath, name = "app", configure = null)` | Adds an app project by its `.csproj`'s path, relative to the AppHost (Aspire 17's `AddDotnetProject`, which builds it when the AppHost starts; returns `IResourceBuilder<DotnetProjectResource>`): [The app](#the-app) |
| `AltinnAppOptions.OpenTelemetry` | Default `true`: `AppSettings__UseOpenTelemetry=true`, so the app's telemetry reaches the dashboard |
| `AltinnAppOptions.ProvisionWhenReady` | Default `true`: register the app once its health path answers, and keep it unhealthy until it is provisioned ([Registration](#registration)); `false`: the package never registers it by itself, the app is healthy when its health path answers, and the `provision` command registers it |
| `AltinnAppOptions.RuntimeVersion` | Default `null`: the app's setup from its files, as `studioctl run` decides it; `9` is `studioctl run --runtime-version 9`, for an app whose files don't show its library version: [The app's setup](#the-apps-setup) |
| `AddAltinnLocaltestMinimal(name = "altinn-localtest-minimal", configure = null)` | [Minimal mode](#minimal-mode): four containers, the rest emulated, nothing persisted. Its builder takes `AddAltinnApp` and `WithFrontendDevServer`, no group method |
| `AltinnLocaltestOptions.ServiceOwner` | The one service owner the stack serves, as a runtime cluster does (studioctl's `env up --service-owner`); null is the manifest's `ttd`. Fills `{{serviceOwner}}` for the platform proxy and the front door; `AddAltinnApp` refuses an app of another org with the option for its org; 1 to 40 lower-case letters and digits |
| `AltinnLocaltestMinimalOptions.Tag`, `.PostgresHostPort`, `.PublicHost`, `.PublicPort`, `.ServiceOwner` | As in `AltinnLocaltestOptions` |

## The public origin

`PublicHost` and `PublicPort` on either option class move the front door off `http://local.altinn.cloud:8000`, as
studioctl's `env up --host --port` does; the defaults are the manifest's `public` section:

```csharp
var localtest = builder.AddAltinnLocaltestMinimal(configure: o => o.PublicPort = 0);   // a free port, per run
var other = builder.AddAltinnLocaltest(configure: o => { o.PublicHost = "altinn.test"; o.PublicPort = 18000; });
```

- Every value derived from the origin follows: the manifest's `{{origin}}`-style values in each container, the front
  door's `Localtest__PlatformEndpoint` and `Localtest__PublicSubdomains`, the `--add-host` names (the host and its
  `pdf.`, `workflow-engine.`, `app-frontend.`, `af.`, `am.ui.` subdomains), the app's environment, its dashboard link and its
  registration, the dev-server route, `PlatformUri`.
- `PublicPort = 0`: the front door's `http` endpoint is declared unproxied without a port
  (`WithHttpEndpoint(port: null, targetPort: 8080, isProxied: false)`), and Aspire allocates a free host port for it
  while it prepares the run. A persistent front door keeps it in the AppHost's secrets
  (`Resources:localtest:http:port` in `~/.aspire/secrets/<apphost id>/<environment>.json`), read back in every
  environment: on 2026-12-26 an AppHost with only `PublicPort = 0` ran twice in Production and kept port 29833 and its
  14 containers.
  Every value with the port is a `ReferenceExpression` over that endpoint's port in the localhost network context
  (`GetEndpoint("http", KnownNetworkIdentifiers.LocalhostNetwork).Property(EndpointProperty.Port)`), which Aspire
  resolves after the allocation and before any container or app starts. `PlatformUri` is known from then on; before,
  it throws. The port guard is skipped (the port is free by construction).
- **The hosts file**: the browser and the AppHost (it registers the apps through the front door) need the names to
  resolve to this machine. `studioctl env hosts add` writes the default names only; for a custom host add
  `127.0.0.1 altinn.test pdf.altinn.test workflow-engine.altinn.test app-frontend.altinn.test af.altinn.test am.ui.altinn.test` to
  `/etc/hosts` yourself. The package does not check it.
- For v4 apps (app-lib 8, the released app frontend), until the app-frontend-react fix, prefer a host that starts
  with `local.` (`local.altinn.test`): the released app frontend throws "Unknown domain" on party selection for other
  three-label hosts. The monorepo app frontend works on any host.
- Proven on 2026-10-23: the minimal sample with `PublicPort = 0` (port 24054 that run; every container's and both apps'
  values carried it; both apps registered and provisioned; root suite 23 + 3 skipped after deregistering the sample
  apps) and the full sample at `altinn.test:18000` (root 26/26 after `DELETE localtest/api/apps/ttd/testapp` and its
  sibling, the documented procedure).
- A host that is not a lower-case name (a port, an IP address) or a port outside 0 to 65535 throws when the stack is
  added.

## How the manifest becomes resources

Per selected container (`default` and the enabled groups' roots, closed over `dependsOn`, in start order), as
studioctl's loader (`internal/cmd/env/localtestv2/containers.go`) builds it:

| Manifest or runner | Aspire | Differs from studioctl |
| --- | --- | --- |
| the key | `AddContainer(key, image, tag)`, persistent (`ContainerLifetime.Persistent`), a child of the parent resource; Aspire's network alias is the resource name | container names `<key>-<hash of the AppHost's path>` (`storage-0de70ea0`), Aspire's network |
| `registry`, `tag` | registry and image split (`WithImageRegistry`), `WithImageSHA256` for a digest (Aspire then drops the tag); a floating tag (`tt02`, `latest`) `WithImagePullPolicy(Always)` | studioctl keeps a stale local copy when the registry is unreachable |
| `envs` | `WithEnvironment`, literal | none |
| the `services__<name>__http__0=http://<name>:<port>` of every selected HTTP container | the same, read when the AppHost starts, so a group added later is announced to every container | none |
| the certificate | `<data>/certs` read-only at `/certs`, and its file at `/accesstoken/accesstokencredentials.pfx` | no SELinux relabel (not an Aspire option) |
| `files` | `WithBindMount(<data>/files/<source>, path, isReadOnly: true)`, after the certificate, sorted by path; the package writes the shipped files there when the AppHost starts (`ManifestFiles.Ensure`, studioctl's `ensureFiles`) | no SELinux relabel |
| `caBundle` (pdf3), while the AppHost's environment names a `STUDIO_CA_BUNDLE` with a usable certificate | a copy of its usable certificates in `<data>/ca-bundle/ca-bundle-<first 16 hex digits of their SHA-256>.pem`, written when the AppHost starts (`HostCaBundle`), `WithBindMount(copy, "/tmp/studio-ca-bundle.pem", isReadOnly: true)` after the files, and `STUDIO_CA_BUNDLE=/tmp/studio-ca-bundle.pem`; read when the model is built, so a changed bundle changes the persistent container and Aspire recreates it. A certificate that is malformed or that .NET cannot load is left out, with one warning in the AppHost's log naming it by line (studioctl uses Go's X.509 parser, which is stricter: a certificate .NET loads and Go rejects, such as one with a negative serial number, is kept here and left out there). Unset: nothing; naming no readable file, or a file without a usable certificate: one warning, and the containers start without it. Behind a TLS-intercepting proxy pdf3's Chromium needs it to load the app frontend from `altinncdn.no` ([the manifest README](../../studioctl/src/cli/internal/localtestv2/manifest/README.md#what-the-runner-adds)) | no SELinux relabel |
| `volumes` | `WithVolume("altinn-localtest-" + id, path)`: the prefix (`StackSpec.VolumePrefix`, the default parent resource's name and a hyphen, whatever the parent is called) and the manifest's volume id | the names: studioctl's are `localtest-v2-<id>`, so the two runtimes' data never mixes |
| the public hosts and `host.docker.internal` | `--add-host <host>:host-gateway` | none |
| `dependsOn` | `WaitFor` (healthy); every HTTP container also `WaitForStart(localtest)` | studioctl waits for its probe |
| `health` | [Health](#health) | |
| the front door | the localtest container's `http` endpoint, host port 8000 onto `port` (8080), unproxied, on every interface (the containers reach it through the host gateway); its check is `/health` through 8000 | none |

Nothing else is published. `--dev-<container>` builds have no counterpart (`Tag` naming a locally built image under a
`sha-…` tag; any other tag is pulled).

### Health

Aspire has no exec health check and can probe only a published endpoint, and only the front door publishes one. Each
other container's check (`InNetworkHealthCheck`) runs studioctl's probe from inside the network:
`<runtime> exec <postgres container> bash -c '<probe>'`, the bash studioctl's probe containers run
(`internal/cmd/env/localtestv2/health.go`): `GET <health>` over `/dev/tcp/<name>/<port>` answering 200, or a TCP
connection for `tcp`. Postgres checks itself at its network address, which its image's init phase does not listen on.
One check tries 10 times half a second apart; Aspire calls it again (after 1, 2, ... 5 s) until it passes. Once it
passed for a container ID it stays healthy without an exec until the container is replaced: a start gate, as
studioctl's, not a liveness probe. The runtime is `ASPIRE_CONTAINER_RUNTIME` (otherwise `docker`); the container IDs
come from the resources' snapshots. Aspire ignores an image's `HEALTHCHECK` for `WaitFor`, which is why the package
runs the check itself. Measured under Podman ([Run under Podman](#run-under-podman)): every container is
healthy 1 to 6 s after what it waits for, the stack in 22 s on existing volumes and 32 s on empty ones, close to
studioctl's 20 s and 21.6 s.

## The ignored `monitoring` group

The manifest's `monitoring` group is studioctl's OpenTelemetry collector, its Victoria stores and Grafana. The package ignores it by name
(`LocaltestManifest.MonitoringGroup`, beside `DefaultGroup` and `MinimalGroup`), because the Aspire dashboard already
receives the containers' and the apps' traces, metrics and logs: it is not in `OptionalGroups`, `everything` and
`WithEverything()` leave it out, `GroupMethodsTests` requires no typed method for it, and `WithGroup("monitoring")` (or
`Groups` naming it) throws an `ArgumentException` that points at the dashboard. Any other new group still fails
`GroupMethodsTests` until it gets a method, so ignoring a group is always a decision in this package's code. studioctl
runs the group with `env up --with monitoring` and includes it in `--with everything`, so the two runtimes'
`everything` differ by that group: `GoldenComparisonTests` leaves its containers out of studioctl's `everything`
snapshot, and with them what studioctl's runner gives the others while its collector runs (the collector's and
Grafana's `services__` variables, the `OTEL_EXPORTER_OTLP_*`/`OTEL_SERVICE_NAME`/`OTEL_METRIC_EXPORT_INTERVAL`
variables and the workflow engine's Grafana links, `EngineSettings__Dashboard__GrafanaUrl` and
`...GrafanaTracesDatasourceUid`).

The same goes for every OTLP receiver in the manifest (a container with `otlpReceiver`): the monitoring group's
collector and minimal mode's `otel-files`, which writes studioctl's telemetry files. `StackSpec` never starts one,
although the `minimal` group names `otel-files`, so minimal mode stays four containers. `GoldenComparisonTests` leaves
the receivers out of studioctl's snapshots, with studioctl's announcement of the running one as
`services__otlp__http__0` (the front door's `/otlp`), and compares the minimal containers' shared telemetry variables
(protocol, service name, interval) with studioctl's minimal snapshot, where `otel-files` runs.

**The workflow engine's trace links.** The engine's dashboard links a workflow's trace. studioctl points it at Grafana
while the group runs; the package points it at the Aspire dashboard's trace page instead, with
`EngineSettings__Dashboard__TraceUrlTemplate=<dashboard>/traces/detail/{traceId}` on the `workflow-engine` container
(`DashboardTraceLinks`; the engine's own `envs` win). `<dashboard>` is the dashboard's browser address: the `https`
endpoint (else `http`) of the `aspire-dashboard` resource, which Aspire adds to the model before the start from
`ASPNETCORE_URLS` (the AppHost's launch profile) or with an allocated port, read on the localhost network, as Aspire's
own dashboard link reads it; `/traces/detail/{traceId}` is the dashboard's trace page. Without a
dashboard (`DisableDashboard`) the variable is not set. Limits: the engine image in `tt02` does not know the setting yet
(an upstream change adds it; the engine ignores an unknown setting, so its dashboard shows no trace link until then);
the link opens the dashboard's login page first when the browser has no dashboard session yet (the token in the
AppHost's console log logs it in); and Codespaces' URL rewriting is not applied. The engine's own spans reach the
dashboard ([Telemetry in the dashboard](#telemetry-in-the-dashboard)), so the page opens the engine's trace.

## Telemetry in the dashboard

Every container sends its traces, structured logs and metrics to the Aspire dashboard, in the full stack and in
minimal mode, as studioctl's runner points them at its collector while the monitoring group runs (task 52). A component exports exactly when `OTEL_EXPORTER_OTLP_ENDPOINT` is set (task 53), so the
package only sets the standard variables:

- **Aspire's `WithOtlpExporter()`** on each container (Aspire 17.0.2 as 13.6.2, `OtlpConfigurationExtensions`):
  `OTEL_EXPORTER_OTLP_ENDPOINT`, the dashboard's OTLP/gRPC endpoint resolved for the container's network
  (`https://host.containers.internal:21293` under Podman with the CLI's defaults of [Use](#use)), `OTEL_EXPORTER_OTLP_PROTOCOL=grpc`
  (the protocol Dialogporten needs, as under studioctl), `OTEL_EXPORTER_OTLP_HEADERS=x-otlp-api-key=<the AppHost's OTLP
  key>`, `OTEL_RESOURCE_ATTRIBUTES=service.instance.id=<the container's DCP name>` and, when the AppHost runs in
  Development, 1 s batch delays, `always_on` sampling and exemplars.
- **Over Aspire's values** (`DashboardTelemetry`): `OTEL_SERVICE_NAME=<manifest name>` and
  `OTEL_METRIC_EXPORT_INTERVAL=5000`, studioctl's two. The container's own manifest `envs` win over both.
- The four `Altinn.Authorization.ServiceDefaults` hosts (Authentication, Access Management, Register, the Resource
  Registry) name themselves and ignore `OTEL_SERVICE_NAME` and `OTEL_RESOURCE_ATTRIBUTES` (task 61): their own
  `service.name` is the manifest name, and their `service.instance.id` is the container's host name instead of the DCP
  name. The dashboard shows them under the same names either way; it links no container's telemetry to its resource.
- Postgres and Redis get the variables and ignore them. The apps export as before (`AddDotnetProject`, as `AddProject` did, calls
  `WithOtlpExporter`); app-lib names them `testapp` and `testapp2`.

**Reaching the dashboard from a container.** Aspire's default route is its container tunnel; on Podman 5.7 its image
does not build, with Aspire 13.6 and still with 17.0.2 (`ASPIRE_ENABLE_CONTAINER_TUNNEL=false`, [Use](#use)). Run on
2026-12-26 with the tunnel on: DCP logged `Failed to build PhysicalContainerImage … "Image": "dcptun_developer_ms:0.27.5"
… Error: parsing main Dockerfile: /var/tmp/libpod_builder…/build/Dockerfile: bufio.Scanner: token too long`, then
`Container network tunnel proxy 'aspire-container-network-tunnelproxy' failed` and every container `FailedToStart`.
Aspire 17's `containerTunnel.baseImage` setting changes the base image, not the generated Dockerfile, so it is no way
out. Tunnel off is therefore the supported mode on Podman, and `DashboardTelemetry.HostWideOtlp` stays. Without it a container reaches the host through
its network's gateway (`host.containers.internal`, `10.89.0.1` on the session network), but DCP proxies the dashboard's
endpoints on loopback only, and for a `0.0.0.0` endpoint it binds the interfaces that exist when it starts, which does
not include the bridge it then creates for the containers. So with the tunnel off the package makes the dashboard's
OTLP endpoints (`otlp-grpc`, `otlp-http`) unproxied on `0.0.0.0` before the start (`DashboardTelemetry.HostWideOtlp`,
after Aspire's dashboard subscriber has set them): the dashboard's own Kestrel listens on the configured port on every
interface. With the tunnel on, nothing is changed. Trade-off: the OTLP port is open on the machine's network, behind the
dashboard's OTLP API key (anyone who can reach the port and has the key can send telemetry; with
`ASPIRE_DASHBOARD_UNSECURED_ALLOW_ANONYMOUS=true` anyone at all).

**Ports (goal 5, free ports where possible).** The package publishes no port for telemetry: the dashboard is the
receiver, and its OTLP ports are Aspire's. Under `dotnet run apphost.cs` (the Aspire CLI) they are the CLI's defaults
([Use](#use)). A
fixed port keeps the persistent containers, whose environment holds the address, from being recreated on every run;
an AppHost that allocates it (no `ASPIRE_DASHBOARD_OTLP_ENDPOINT_URL` at all) recreates them on every run. Aspire gives each app and container the
address itself, so nothing outside the stack has to know it. studioctl's receiver is published on a free loopback port
too, which `env up` picks ([docs/localtest-v2.md](../../studioctl/src/cli/docs/localtest-v2.md#the-apps-telemetry));
the manifest's `otlpReceiver.published` is read and not used here. `ModelTests.OnlyTheLocaltestContainerPublishesAPort`
holds that the package publishes nothing else.

**The front door's `/otlp`** (OTLP over HTTP on the public origin, for a browser or a script) answers 503 "not
running" under the package: no `services__otlp__http__0` is announced, since no receiver container runs. Announcing
the dashboard's OTLP/HTTP endpoint there is still not small with Aspire 17 (read from its code on 2026-12-26, not
implemented): the AppHost adds an OTLP/HTTP endpoint by itself only when neither OTLP URL is configured, and the CLI
configures the gRPC one for a single-file AppHost, so `ASPIRE_DASHBOARD_OTLP_HTTP_ENDPOINT_URL` still has to name a port
(the dashboard process got only `ASPIRE_DASHBOARD_OTLP_ENDPOINT_URL=https://0.0.0.0:21293`). The dashboard still
refuses an export without its `x-otlp-api-key` header (`Dashboard__Otlp__AuthMode=ApiKey`) unless it runs unsecured, so
the front door, which forwards requests unchanged, would have to add the header from a setting of its own: an image
change. What 17 makes cheaper: with an OTLP/HTTP endpoint the AppHost computes the dashboard's CORS origins from the
resources' endpoints, and the endpoint is https with the development certificate, which the containers trust. The
persistent front door's environment would hold the port, so it has to be a fixed one.

**TLS.** Under the Aspire CLI the dashboard's OTLP endpoint is https with the development certificate. Aspire appends
the certificate to each container's OpenSSL trust (`SSL_CERT_DIR`, its default `Append` scope), which .NET and Go
read; run on 2026-12-26 (Podman, tunnel off), the .NET components' and both apps' telemetry arrived over it. Node (the
Arbeidsflate BFF) does not read `SSL_CERT_DIR`; not tried here, since the sample has no Arbeidsflate.

**The OTLP API key and the persistent containers.** The key is in every container's environment, so a new key recreates
all persistent containers (the sample's 19: about 42 s instead of 12 to 17 s). Aspire generates one when none is
configured (`GetOrSetSecret("AppHost:OtlpApiKey")`) and saves it in
`~/.aspire/secrets/<apphost id>/<environment>.json` (a file-based AppHost's id is `apphost-<hash of its path>`) and
reads that back in every environment ([microsoft/aspire#20135](https://github.com/microsoft/aspire/pull/20135)).
Proven on 2026-12-26 with the full sample (19 containers): three runs with `DOTNET_ENVIRONMENT=Production` and no
`apphost.run.json` (the AppHost process had `DOTNET_ENVIRONMENT=Production`), the same containers by name and creation
time each run, `Production.json` written once by the first; then two runs in the CLI's default (Development): the first
wrote `Development.json`, a key of its own (and Aspire's Development OTLP settings, below), and recreated the containers, the second reused them. A key configured
elsewhere (`AppHost:OtlpApiKey` in the environment or appsettings) is the same in every environment. Minimal mode's
containers live for the run and need nothing.

**What the dashboard shows** (2026-10-26, Podman 5.7, the pins `sha-609c646`, both samples):

- Full sample (18 containers, both apps), from the dashboard's Telemetry API (`/api/telemetry/resources`): traces,
  logs and metrics from Access Management, Authentication, Authorization, the Dialogporten adapter, Events, the front
  door (`localtest`), Notifications, Profile, the Register, the Resource Registry, Storage, the workflow engine and both
  apps; Dialogporten's WebApi, GraphQL and Service send all three, but under two instances each (their traces and
  metrics carry an instance id of their own, their Serilog logs Aspire's); pdf3 sends metrics and, at start, traces, no
  logs (it logs to stdout, as under studioctl). Postgres and Redis send nothing.
- One app request (`POST ttd/testapp/instances` as user 20001) is one trace of 161 spans in eight resources: the app,
  the front door, Authentication, the Register, Authorization, Profile, Access Management and Storage. The front door's
  span for the incoming request is in a trace of its own (app-lib starts a new trace, as under studioctl).
- The workflow engine: an enqueue through the front door is one trace (the front door's `POST workflow-engine`, the
  engine's `POST /api/v1/{namespace}/workflows/`, `Engine.EnqueueWorkflow`), and `/traces/detail/<that trace id>` opens
  it; the workflow runs in a trace of its own (`WorkflowHandler.Handle`, 10 engine spans and the front door's span of the
  webhook's call).
- Minimal sample: the front door (with its emulated Register, Authorization, Profile and Authentication spans), Storage,
  the workflow engine and both apps, all three signals; the app request's trace has 112 spans in three resources.
- Restarts: the 18 persistent containers are reused (healthy in 3 s) once the key is kept.
- Aspire 17.0.2 (2026-12-26, the pin `sha-2e147aa`, the full sample in Production, tunnel off), through
  `aspire otel traces` (the CLI reads the dashboard's telemetry API): spans from Access Management, Authentication,
  Authorization, Dialogporten's three hosts, Events, the front door, Notifications, Profile, the Register, the Resource
  Registry, Storage and both apps. `POST ttd/testapp/instances` as user 20001 (party 520001, `201 Created`) was one
  trace of 161 spans in eight resources (the app 63, the front door 32, Storage 20, Access Management 14,
  Authorization 10, Authentication 8, Profile 8, the Register 6), as with 13.6. The dashboard page (`https://localhost:17193`,
  logged in with the token the CLI prints) listed all 22 resources.

## Minimal mode

```csharp
var localtest = builder.AddAltinnLocaltestMinimal();
builder.AddAltinnApp(localtest, "../App/App.csproj");
```

The Aspire form of `studioctl env up -r localtest-v2 --minimal` (phase 2 of
[`planned-components/minimal-emulation/README.md`](../../../planned-components/minimal-emulation/README.md); the rule in
[`localtest/CONVENTIONS.md`, "Minimal mode"](../../CONVENTIONS.md#minimal-mode)). The sample:
[`../samples/app/AppHostMinimal/apphost.cs`](../samples/app/AppHostMinimal/apphost.cs), both apps.

**What runs.** The manifest's `minimal` group: `postgres`, `storage`, `workflow-engine` and `localtest`, the front door
on `http://local.altinn.cloud:8000`, under the parent `altinn-localtest-minimal`. Each container is built as in the full
stack ([How the manifest becomes resources](#how-the-manifest-becomes-resources): image, `envs`, certificate, extra
hosts, `WaitFor`, [Health](#health)), with three differences, the same as studioctl's (`minimal.go`), held to its
golden snapshot's `minimal` case byte for byte:

| | Full stack | Minimal mode |
| --- | --- | --- |
| `services__<name>__http__0` | every selected HTTP container | the four, and `http://localtest:8080` for every emulated one |
| a manifest volume | `WithVolume("altinn-localtest-<id>", path)` | `WithContainerRuntimeArgs("--tmpfs", "<path>:mode=1777")`; Storage's blobs `size=1g,mode=1777` |
| the front door's `Proxy__AppRoutesFile` | unset: the default `/data/app-routes.json`, on the volume | empty: the app routes and the dev-server route stay in memory |
| lifetime | `ContainerLifetime.Persistent`, `<name>-<hash>`, reused by the next run | `ContainerLifetime.Session`: removed when the AppHost stops |

**What is emulated.** The localtest container answers for every HTTP container of the `default` group that minimal mode
does not start (`AltinnLocaltestMinimalResource.Emulated`): Register, Profile, Authentication, Authorization (it
permits everything), Access Management, Events, the Resource Registry, Notifications, PDF (one static page) and the
platform proxy's route (an app's `/platform-proxy/{org}/{app}/{api}/…` answered as `/{api}/…`, so an app's platform
base is the same as against the default stack, which runs the proxy)
([`localtest/localtest/Emulation/`](../../localtest/Emulation/README.md)). `GET localtest/api/routes` shows them as
`emulated`, and the Home page shows a banner.

**What is lost.** Authorization (no 403, authentication levels not enforced), the Register's real data paths, Profile's
settings, Authentication's OIDC provider for seeded clients, Events delivery, Notifications' pipeline, PDF content, and
the optional groups (Dialogporten, Arbeidsflate, Correspondence, Receipt need the real components). The table and the
reasons: the spec's section 5. Use `AddAltinnLocaltest()` for those.

**Nothing persists.** tmpfs is memory and goes with the container; a tmpfs over the Postgres image's declared `VOLUME`
also keeps the runtime from creating an anonymous volume there. With session lifetime, stopping the AppHost removes the
four containers, so every start is a clean slate: empty databases, no instances, no blobs, no registered app until each
app is healthy again and registers itself (its `provision` command does it by hand, as after a front-door restart). A
persistent container would keep its tmpfs across runs while it kept running, so the clean slate would depend on whether
it was replaced. The full stack's `altinn-localtest-*` volumes are never mounted: switching back finds them intact.
`--tmpfs` is the same flag in Podman and Docker.

**The API.** `AddAltinnLocaltestMinimal()` returns `IResourceBuilder<AltinnLocaltestMinimalResource>`. It and
`AltinnLocaltestResource` are sealed leaves of `AltinnLocaltestResourceBase`; neither derives from the other, so
`IResourceBuilder<out T>`'s covariance does not carry the group methods (`WithGroup`, `WithDialogporten`,
`WithReceipt`, `WithCorrespondence`, `WithArbeidsflate`, `WithAccessManagement`, `WithEverything`, all on
`IResourceBuilder<AltinnLocaltestResource>`) to the minimal builder: a call does not compile. What both forms support
takes the base: `AddAltinnApp` (the registration, provisioning and the `provision`/`deprovision` commands, as in the full
stack) and `WithFrontendDevServer<T>` (which returns the builder's own type). `GroupMethodsTests` asserts through
reflection that these are the only public methods that take the minimal builder.

| Option | Full stack | Minimal mode |
| --- | --- | --- |
| `Tag` | replaces the `sha-` pins | the same |
| `PostgresHostPort` | publishes Postgres on a loopback port | the same: `psql` into the run's tmpfs database |
| `DataDirectory` | the certificate, the apps' secrets and the database passwords | not offered: minimal mode keeps no data, and the certificate, secrets and passwords stay in the default `~/.altinn-app-aspire`, shared with the full stack |
| `Groups` | optional groups | not offered: there are none |

**Commands.** No `reset`: there is nothing to reset, the AppHost's stop removes everything. The apps' `provision` and
`deprovision` are as in the full stack.

**The port guard** runs as in the full stack and refuses a held port 8000, naming the holder. The full stack accepts
this AppHost's own persistent `localtest-<hash>`, which it reuses; minimal mode's front door is a session container, so
the same persistent container left running by a full-stack run is refused by name, with the command that removes it.
The name is this AppHost's: the hash is of the AppHost's path, so another AppHost file's full stack (the sample's
`AppHost/apphost.cs` beside `AppHostMinimal/apphost.cs`) holding the port gets the general refusal.

**Under Podman**, the same flags as the full stack ([Use](#use)), in `AppHostMinimal/`:
`ASPIRE_CONTAINER_RUNTIME=podman ASPIRE_ENABLE_CONTAINER_TUNNEL=false dotnet run apphost.cs`. On Aspire 17.0.2
(2026-12-26, the pin `sha-2e147aa`) the four containers ran and both apps were provisioned 21 s after `dotnet run`; the
stop removed the four containers.

**Run under Podman** (task 37 phase 2, 2026-10-23, Podman 5.7 rootful, arm64, the pin `sha-48648ec`, images present,
`apphost-minimal.cs` (now `AppHostMinimal/apphost.cs`) with both apps, launched as in [Run under Podman](#run-under-podman)):

- **Start**: the four containers healthy 8 s after `dotnet run` (localtest 3 to 4 s, Postgres 4, Storage 6 to 7, the
  workflow engine 8), both apps provisioned (`"state":"succeeded"`) at 15 s, in each of three starts; against 34 s
  and 45 s for the full sample (18 containers, existing images, empty volumes).
- **Containers**: session containers `<name>-<random>` (`postgres-jqzyxwwu`) on a session network
  (`aspire-session-network-<random>-apphost-minimal`); `localtest/smoke/lib/containers.sh` finds each. The front door's
  environment holds `Proxy__AppRoutesFile=` (DCP passes the empty value) and `services__register__http__0=http://localtest:8080`;
  its `/data` stays empty, the routes being in memory.
- **tmpfs**: `podman inspect` shows `HostConfig.Tmpfs` `/var/lib/postgresql: mode=1777`, `/data/blobs:
  size=1g,mode=1777`, `/data: mode=1777` and no volume mount; `podman volume ls` was the same before, during and after:
  no named and no anonymous volume.
- **The mode**: `GET localtest/api/routes` lists the nine services as `emulated`; the Home page shows the banner;
  `GET localtest/api/apps` lists `ttd/testapp` and `ttd/testapp2`, both answering 200 through 8000.
- **Root suite** (both apps deprovisioned first): 23 ok and the 3 named skips of minimal mode. The PDP refresh it
  advises answers 501 here (not emulated; the emulated PDP has no cache).
- **Clean slate**: after the suite Storage held 1 instance; SIGINT removed the four containers in 2 to 4 s and DCP and
  the apps by themselves within 14 s; the next start had 0 instances and both apps registered again.
- **Memory** with both apps up: 3.1 GB used of 7.9 GB, 4.9 GB available (`free -m`); the containers 650 MB by `podman
  stats` (Postgres 229 MB with its tmpfs, Storage 299, the workflow engine 104, localtest 18), each app about 158 MB.
- **Beside the full stack**: with the full sample's 18 persistent containers running, the minimal sample refused to
  start (the port guard's general message, the holder not named, since `apphost.cs` has another hash). With them
  stopped (`podman stop`), it started and provisioned in 15 s: the persistent containers are on
  `aspire-persistent-network-<hash>-apphost`, the session ones on their own network, so the aliases do not meet, and the
  smoke helper lists running containers only.
- The full sample afterwards: 26 of 26 in the root suite. It created the four `altinn-localtest-*` volumes and an
  anonymous volume for Redis, whose image declares `VOLUME /data` (not minimal mode's concern).

## The app

`AddAltinnApp(localtest, "../App/App.csproj")` reads the app id from `App/config/applicationmetadata.json` (an `id` of the form
`org/app`, else an `InvalidOperationException` naming the file) and adds the project with:

- **No launch profile and no Kestrel endpoints of its own**: the template's profile and its port 5005 are studioctl's.
- **One HTTP endpoint** without a proxy on an Aspire-assigned port, on every interface (`0.0.0.0`), and
  `Kestrel__EndPoints__Http__Url` to match, since the template's `appsettings.json` names a Kestrel endpoint. The
  dashboard links `http://local.altinn.cloud:8000/{org}/{app}/` and, in the details, the direct URL.
- **`WaitFor(localtest)`**, `/health` (a v9 app: the contract's `/health/ready`), and the registration's health check
  below.
- **The app's setup, as studioctl gives it** ([below](#the-apps-setup)): an app on runtime version 9 (v9) gets the
  runtime version's startup environment (`ALTINN_RUNTIME_DIRECTORY`,
  `ALTINN_KEYS_DIRECTORY`, `ALTINN_ENVIRONMENT=local`, …; the `OTEL_*` values are Aspire's) and its runtime directory
  `<data>/apps/<org>/<app>/runtime`, written before each start with the allocated port: `runtime-config/10-common.json`
  and `20-environment.json` hold the same platform values a v8 app gets in its environment, below
  (`AppRuntimeDirectory`, from the contract studioctl reads, `src/common/app-contract/runtime-versions/9.json`, embedded;
  compared with every `runtimeVersionCases` entry of studioctl's golden file). Its nine platform API endpoints are its
  route `http://local.altinn.cloud:8000/platform-proxy/<org>/<app>/` (the platform proxy, in the default stack; minimal
  mode's front door answers the same route). An app without a
  runtime version (v8) gets the environment:
- **The stack's Nets fake** (task 74), v8 and v9 alike, as environment variables (`AppEnvironment.StackFakes`, studioctl's
  `stackFakes`): `NetsPaymentSettings__BaseUrl` on the front door's fake (`http://local.altinn.cloud:8000/localtest/api/nets/`)
  and a placeholder `NetsPaymentSettings__SecretApiKey`, which win over the app's own appsettings, so an app whose settings
  name Nets' production API pays against the fake ([CONVENTIONS](../../CONVENTIONS.md#what-the-app-runner-pushes),
  [the fake](../../localtest/README.md#nets-easy); `NetsSettingsTests` checks the precedence in a real host configuration).
- **studioctl run's environment** (`AppEnvironment.Build`, compared with every case of studioctl's
  `app-environment.golden.json`): `ASPNETCORE_ENVIRONMENT=Development`, `STUDIOCTL_APP_RUN=1`, the platform endpoints on
  the app's proxy route as a v9 app's (`ApiPdf2Endpoint` on pdf3's host), the OpenID well-known endpoint, `GeneralSettings__*`, the login URL and the values
  the same in every environment, marked `v8 compatibility:` the certificate (`<data>/certs/localtest-accesstoken.pfx`,
  and the keys folder as a traversal from the physical app root for app-lib 8's AccessTokenClient 1.1.5), the secrets
  directory `<data>/apps/<org>/<app>/runtime/provisioned-secrets` (also as `AppSettings__RuntimeSecretsDirectory`, which
  app-lib 8 reads its Maskinporten client from, `v8 compatibility:`) with the development app codes written before the AppHost starts (byte
  for byte studioctl's: the workflow engine's and, task 81, the payment provider's callback code, which the Nets fake's
  webhooks carry; `v8 compatibility:` app-lib 8 reads that file only outside Development, so a v8 app also gets the
  payment code as `ASPNETCORE_AppCodes__PaymentsCallback__0__*`, which rank below its appsettings files, so a code of
  the app's own wins; `PaymentsCallbackCodeTests`) and the local Maskinporten client written when the app resource starts, once the public port is
  known (`LocalMaskinportenClient`, byte for byte studioctl's for the same origin, org and key: authority
  `<origin>/localtest/api/maskinporten/`, client id `<org>-localtest`, a 2048-bit RSA key generated once per app and
  kept, nothing that expires; a file of the developer's in the directory is left alone and used, since the stack's
  exchange trusts test and production Maskinporten too; [CONVENTIONS](../../CONVENTIONS.md), "The local Maskinporten
  client"), the app frontend's inbox links: with `WithArbeidsflate()` the inbox,
  dialog, profile and parties links into the local Arbeidsflate
  (`PlatformFrontendSettings__Arbeidsflate{Inbox,Dialog,Profile,Parties}Url` on `http://af.local.altinn.cloud:8000`),
  without it only the inbox link, to the front door's Home (`http://local.altinn.cloud:8000/`), so "back to inbox" keeps
  a target; with `WithAccessManagement()` (task 68) the party switch on the way to the inbox
  (`PlatformFrontendSettings__AccessManagementChangeAndRedirectUrl`, the GUI's `reportee/changeandredirect` on
  `http://am.ui.local.altinn.cloud:8000`) and `…AccessManagementUrl` (the GUI), unset without it; and the logout link on the platform's logout (`…/authentication/api/v1/logout`) (the monorepo frontend shows
  a platform link only when it is configured; read only by the monorepo backend and frontend, see "What the app runner
  pushes" in `localtest/README.md`), and `AppSettings__AppFrontendAssetBaseUrl` with `WithFrontendDevServer`, else for
  a v9 app that builds the library from source the manifest's published app frontend on app-dist, as studioctl gives
  it (`AppEnvironment.AppFrontendOf`, task 78; the manifest README's "`appFrontend`"). The
  telemetry receiver is the dashboard, where studioctl's runner has the stack's OTLP receiver (task 54): Aspire sets
  `OTEL_EXPORTER_OTLP_ENDPOINT` (the dashboard's OTLP/gRPC endpoint) and `OTEL_EXPORTER_OTLP_PROTOCOL=grpc` on the
  app, which is what a v9 app's contract fixes and app-lib 8's default; the package drops the contract's `OTEL_`
  values for Aspire's. A v8 app also gets studioctl's settings beside a receiver, `AppSettings__UseOpenTelemetry=true`,
  `AppSettings__UseOpenTelemetryCollector=true` and `OTEL_METRIC_EXPORT_INTERVAL=15000`, unless
  `AltinnAppOptions.OpenTelemetry` is off (`AppEnvironment.Build`'s receiver argument; the golden comparison feeds it
  the cases' `otlpEndpoint`). Held by `AppTests.TheAppSendsOtlpOverGrpcToTheDashboard`; no AppHost was run for it.

### The app's setup

Which setup an app gets is decided as `studioctl run` decides it, with the same code: studioctl-server's local run
rules (`studioctl/src/cli/studioctl-server/Studioctl/LocalRunRules.cs`) on the app model Designer decides a release with
(altinn-studio's `src/common/dotnet/Altinn.Studio.Common`) and the app contract's runtime versions, all compiled into the
package from studioctl's tree (`AppRuntimeVersion`). From the app's files (its project and the libraries' versions
through `Directory.Build.props`, `Directory.Packages.props` and MSBuild properties, the index page's app frontend,
`deployment/app.yaml`):

- an exact `Altinn.App.Api`/`Altinn.App.Core` 9.x reference (from `9.0.0-preview.19`, the contract's first): runtime
  version 9;
- an 8.x reference, a floating version that may be 8 (`8.*`, `*-*`), or no Altinn.App package the files show, such as
  project references to the library's source: no runtime version (v8);
- refused, failing `AddAltinnApp` before it adds the app, with studioctl's reason: a 9.x reference that is not one exact
  version (`9.*`, a range), a library newer than the contract knows, a v9 library with the index page of app frontend 4,
  a `deployment/app.yaml` that does not fit the library, and a named runtime version that does not fit, below.

What would refuse a release in Designer, but leaves the setup clear (such as a v8 app without a Dockerfile), is a
warning in the app's log when it starts, as studioctl prints it. The package reads the app's files as studioctl reads an
app outside a git repository: it does not ask git what it ignores.

An app whose files don't show its library version, such as the monorepo's test apps, which build the library from
source, names the runtime version in the AppHost, as `studioctl run --runtime-version 9` does:

```csharp
builder.AddAltinnApp(localtest, "../test/Apps/my-app/App/App.csproj", configure: o => o.RuntimeVersion = 9);
```

It is checked as the flag is: a library version the files show has to run on it, a runtime version the contract does not
have is refused, and so is one with the index page of app frontend 4. The reason names `AltinnAppOptions.RuntimeVersion`
where studioctl names `--runtime-version`, and the package where studioctl names itself. `LocalRunParityTests` holds
the package's decision for every app of studioctl-server's `testdata/local-run-apps.json` to studioctl's
(`local-run.golden.json`, which studioctl-server's `LocalRunGoldenTests` write).

## Registration

Once the app answers its health path the package calls the front door as studioctl-server's
discovery does: `PUT http://local.altinn.cloud:8000/localtest/api/apps/{org}/{app}` with
`{ "url": "http://host.docker.internal:<port>" }`. The localtest container routes `/{org}/{app}/` to the app and
provisions it from the app's own API (test users, metadata, texts, policy, the Resource Registry, Access Management,
Dialogporten when its adapter runs; [`localtest/localtest/README.md`](../../localtest/README.md#registering-an-app-localtestapiapps-anonymous)).
The answer is logged on the AppHost's console and in the app's log, and the property `altinn.provisioning` holds the
last outcome.

**Healthy means provisioned** (2026-12-28, branch `aspire-waitfor`, the owner: "the app should not show as green until
its testData has been deployed"). The app's `app_provisioning` health check does the registration: while the app's
other check (its HTTP health path) has not passed in Aspire's last run, as the resource's published health reports show
it, the check is unhealthy ("not provisioned yet") and calls nothing; once it has, the check makes the `PUT` and waits
for the answer: healthy when it succeeded, so the resource turns `Healthy` (green), `WaitFor(app)` and
`ResourceNotificationService.WaitForResourceHealthyAsync` release and `ResourceReadyEvent` fires only when the app is
provisioned. A refusal (`502` with the failing step) or an unreachable front door keeps the app **unhealthy** with the
front door's answer, and each next check (Aspire runs them 1, 2, … 5 s apart while a resource is not healthy) tries the
`PUT` again. After the `deprovision` command the check is **degraded** at its next run (Aspire checks a healthy
resource every 30 s) and does not register the app again until the `provision` command or a restart; a restart starts
over (not provisioned yet). The cost: one of Aspire's unhealthy intervals between the HTTP check passing and the `PUT`,
because both checks run in the same round and the provisioning check sees the HTTP result of the round before.
Measured with `samples/app/AppHostWaitFor` (the v8 sample, default stack, reused containers, three runs): the HTTP check
passed, the `PUT` started 2.0 s later, and the app was healthy 0.7 to 0.8 s after that, when the provisioning had
succeeded; before the change the app was healthy at once and provisioned 0.8 to 0.9 s later (4.7 s on new containers),
so `WaitFor(app)` now releases about 2 s later (1 to 5 s, after however many failed rounds the app needed to answer).
Aspire 17.0.2's sources behind it: `ResourceHealthCheckService` (`src/Aspire.Hosting/Health/ResourceHealthCheckService.cs`,
the intervals in lines 19 to 20 and 222 to 226, the ready event once per start on the first healthy round in lines 175 to
181) and `ResourceNotificationService.WaitUntilHealthyAsync` (`WaitFor` waits for `Healthy` and then for the ready
event's subscribers). With `ProvisionWhenReady = false` the check only reports the `provision` command's outcome (healthy
until a call fails, then degraded; unhealthy after a rejection), as before.

The front door's own test-user cache (`localtest/IdPorten/TestUsers.cs`, 5 s) once made a sign-in asked just before the
provisioning posted the test data answer `404` ("No test user") for 3.2 to 3.3 s after the app was healthy, and the
app then answered `401`; the front door now drops that cache on every write to the Register's test data, so the app's
users sign in as soon as it is healthy ([TODO](../../../TODO.md), task 84). A **rejection** (`422`: the app's own artefacts,
such as test data with errors, make the provisioning impossible; task 79, the owner's decision of 2026-12-27: "Errors in
testData.json should make the app registration fail and the app should stop with an obvious error") is logged as an
error with every error on its own line, in the app's console log and on the AppHost's console; `altinn.provisioning`
holds the errors (the provisioning check turns unhealthy too, which a stopped resource no longer shows), and the package stops the app with Aspire's own stop command and
then shows it as `FailedToStart` (the error style). The app is never healthy on the way, so a resource that `WaitFor`s
it does not start (with Aspire's default `WaitBehavior.WaitOnResourceUnavailable` it keeps waiting until the app is
started again and provisioned; with `WaitBehavior.StopOnResourceUnavailable` it fails). Fix the file and start the app again from the dashboard. Nothing is deregistered when the app stops: the
front door keeps the route, and the next start registers it again. The front door strips `Secure` from an app's
cookies, as under studioctl, so app-lib's `keepAlive` cookie works over http.

| Resource | Command | What |
| --- | --- | --- |
| the app | `provision` | The `PUT` again (after an edit of `testData.json`, the texts or the policy) |
| the app | `deprovision` | After a confirmation, `DELETE localtest/api/apps/{org}/{app}`: the test users leave the Register, the route the front door |
| `altinn-localtest` (the full stack; minimal mode has none) | `reset` | After a confirmation, `rm --force` of the containers by ID and `volume rm --force` of the package's volumes (`altinn-localtest-<id>`) that exist, through the runtime's CLI; then restart the AppHost. studioctl's `localtest-v2-<id>` volumes stay |

## Several apps

One AppHost runs several apps against one platform: one `AddAltinnApp` per app, each with its own resource name, as the
sample does (`AddAltinnApp(localtest, "../App/App.csproj")` and `AddAltinnApp(localtest, "../App2/App2.csproj", "app2")`). A second
app under a name already taken is refused by Aspire (`DistributedApplicationException`), and a second resource of an
app id already added by the package (`InvalidOperationException`), since the two would share the route and the secrets
directory.

| Per app | Shared |
| --- | --- |
| The project resource and its rebuilder, the `http` endpoint on its own Aspire-assigned port, the Kestrel URL, the `<name>_provisioning` health check, the registration `PUT localtest/api/apps/{org}/{app}` with its own `host.docker.internal:<port>`, the `provision` and `deprovision` commands (they call only that app's path), the runtime and secrets directories `<data>/apps/<org>/<app>/runtime` (keyed on the app id, not the resource name) | The platform and its containers, the front door on 8000, the test certificate `<data>/certs`, the environment otherwise (the same platform endpoints), the Register's store |

**The Register.** Each provisioning posts that app's `testData.json` to `PUT register/api/localtest/apps/{org}/{app}`,
and the Register rebuilds its store from the seed and every registered app's file
([`components/register/README.md`](../../components/register/README.md#app-test-data)): a second app adds to the first
app's users and does not replace them. When every registered app posted test data, the seed is left out (`"source":
"apps"`), with one app as with two. Identical entries in two apps' files are fine; an id reused with a different
definition is skipped (first wins) and listed under `conflicts`. `deprovision` of one app removes only its file, so
users that another registered app also lists stay.

Run (task 30, 2026-10-23, Podman 5.7, arm64, the sample with both apps and `WithDialogporten()`, 18 containers):

- Both apps provisioned 35 s after `dotnet run` (images present, containers created): `GET localtest/api/apps` listed
  `ttd/testapp` on `host.docker.internal:21833` and `ttd/testapp2` on `:21834`, both `succeeded` (1 text, policy, test
  data, Dialogporten `Synced`); through 8000 `/ttd/testapp/api/v1/applicationmetadata` and
  `/ttd/testapp2/api/v1/applicationmetadata` answered 200 with their own ids.
- The Register after both provisionings: both apps with `TestData` (2 persons, 1 organisation each), no conflicts,
  2 users and 3 parties (the two files are identical, so the merged store is one file's users).
- The dashboard's `deprovision` on `app2` (its confirmation names `ttd/testapp2`): `DELETE .../ttd/testapp2` answered
  204; `ttd/testapp` stayed registered and answering 200, `/ttd/testapp2/...` answered 404 ("No app is registered for
  this path"), the Register kept `ttd/testapp` and its 2 users. `provision` on `app2` brought it back (200 through 8000,
  both in the Register again).
- SIGINT to the process group: DCP, the dashboard and both apps gone within 8 s, none to kill; the containers kept
  running, and the front door kept both routes (`/ttd/testapp/...` answered 503 while the apps were down). The restart
  reused the 18 containers (same creation times) and registered both apps again on new ports in 12 s.
- Memory with both apps up: 3.7 GB used of 7.9 GB, 4.3 GB available; the containers about 1.6 GB by `podman stats`, each
  app about 155 MB resident.

## Publishing

`.github/workflows/aspire-package.yml` runs on a push to `main` that changes `localtest/aspire/**`, the manifest, the
certificate or the golden files the tests read, and on `workflow_dispatch`: csharpier, build, test, a build of the
sample, `dotnet pack` as `0.1.0-alpha.<run number>`, the `.nupkg` as an artifact, and `dotnet nuget push` to
`https://nuget.pkg.github.com/<owner>/index.json`. A tag `aspire-v<version>` packs that version and attaches the
`.nupkg` to a GitHub release.

## Tests and parity

`dotnet test tests -c Release`. Parity with studioctl means both runners build the same thing from the one
manifest; the package's tests compare what it builds with studioctl's golden snapshots (under
`localtest/studioctl/src/cli/`), which studioctl's own tests hold its loaders to:

| Golden file | This package's test |
| --- | --- |
| `internal/cmd/env/localtestv2/testdata/environment.golden.json`: `env up`, `--with everything` and `--minimal` | `GoldenComparisonTests`: the selection and start order; per container, from the built application model, the image reference (default stack), the environment with the `services__*` variables, the mounts, the published port, the extra hosts, the alias, the dependencies; the health targets and the front door's; the groups' selections and the volume ids. A named volume compares by its id, each runner's prefix stripped (studioctl's from the snapshot's `volumePrefix`); `ThePackageNamesItsVolumesByItsOwnPrefix` holds the package to `altinn-localtest-`. In the `minimal` case a tmpfs compares by its path and options (`--tmpfs path:options` in the runtime arguments), and `MinimalModeEmulatesWhatStudioctlEmulatesAndMountsNoVolume` holds the emulated set to the snapshot's. The `everything` snapshot is studioctl on a host with a CA bundle, and the package's `everything` model is built with the same bundle (`CaBundleTests.GoldenBundle`, studioctl's `testdata/ca-bundle.pem`), so pdf3's copy has the same path and compares like the rest; the other cases have none on both sides. Each runner's telemetry variables (studioctl's while its collector runs, the package's always) are left out of the environment comparison on both sides unless the manifest sets them; `EveryContainerSendsItsTelemetryAsStudioctlsCollectorGetsIt` compares what both choose (protocol, service name, metric interval) with the `everything` snapshot, container by container, in every selection |
| `internal/cmd/app/testdata/app-environment.golden.json` | `GoldenComparisonTests`: every case (native, inherited variables, ingress port 80, container) from the same inputs |
| `internal/appsecrets/testdata/app-codes.golden.json` | `AppTests`: byte-equal, owner-only, not rewritten when unchanged |
| `studioctl-server-tests/Studioctl/testdata/local-run.golden.json`: studioctl-server's decision for each app of `local-run-apps.json` beside it (`LocalRunGoldenTests`, a C# test of studioctl-server) | `LocalRunParityTests`: the package's decision for each app, from the same files and named runtime version: the setup, the runtime version, the refusal and the release warning, in studioctl's words but for its name and `--runtime-version`; `AddAltinnApp` failing for a refused app before it adds it, and the library from source on runtime version 9 only with it named |
| `internal/appsecrets/testdata/local-maskinporten.golden.json` | `LocalMaskinportenClientTests`: byte-equal for studioctl's placeholder key; the generated key signs, the file is owner-only, kept across runs, rewritten for another origin with the same key, a developer's or unreadable file left alone |

Besides: `CaBundleTests` (the host's CA bundle: unset, missing, unreadable and without a certificate, a malformed certificate skipped with a warning, the copy's name, permissions and replacement, only the `caBundle` containers getting it, nothing without one), `ManifestFilesTests` (the manifest's `files`: the Go loader's validation, the read-only mounts, writing them out
world-readable and in place), `MonitoringGroupTests` (the manifest's `monitoring` group: not optional,
not in `everything`, no method required, `WithGroup` refuses it; no OTLP receiver in either mode), `DashboardTraceLinksTests` (the engine's trace URL template on the dashboard's `https` or `http` address, resolved for the engine's network as the host's address, and none without a dashboard), `DashboardTelemetryTests` (every container's OTLP variables in both modes, the dashboard's endpoint for the container's network, the manifest's own envs winning, the host-wide OTLP endpoints only without the tunnel, the kept OTLP key), `ManifestTests` (the embedded file; defaults and start order; every validation of the Go loader: an unknown
key, an unknown or self reference, a duplicate, a cycle, an unreached container, an empty registry or tag, a bad
health, port, env key, volume id or volume path, no `default` group, trailing data), `ModelTests` (the default, `dialogporten`,
`correspondence` and `everything` selections, the `services__*` of every container and of a group added later, only
8000 published, persistence, parent and health checks, the extra hosts, the mounts, images and the `Tag` option, the
waits, the probe script), `AppTests` (the app's environment, endpoint, waits, commands, the metadata error, the port
guard, the reset's commands), `FrontDoorRegistrationTests` (the `PUT` and `DELETE` against an in-process fake front
door, a `502` and an unreachable front door as a failed provisioning, the dev-server route, and the provisioning health
check: unhealthy and silent until the app answers, provisioning once it does, unhealthy and retried after a `502`,
unhealthy and not retried after a rejection, degraded after `deprovision`, and the ungated check without
`ProvisionWhenReady`), `GroupMethodsTests` (the typed
group methods against the manifest's groups; through reflection, that the only public methods taking minimal mode's
builder are `AddAltinnApp` and `WithFrontendDevServer`) and `MinimalModeTests` (the minimal sample's model: the four
containers, session lifetime, the tmpfs mounts, the emulated set, the in-memory routes, both apps, no reset command,
the options, the port guard).

`.github/workflows/manifest-parity.yml` runs studioctl's Go tests (which fail on a stale snapshot), studioctl-server's
local run tests and these on every pull request and push to `main` that touches the manifest, the Go loaders, the local
run's rules, the app model or the package. Not covered: behaviour at run
time (the smoke suites, run by hand against either runtime: [`localtest/README.md`](../../README.md#tests)), and what
differs by design (the health mechanism, `--dev`, pull policies, container names).

## Run under Podman

Task 27b phase 2 (2026-10-22), Podman 5.7 rootful, arm64, the sample AppHost with `WithDialogporten()` (18 containers)
on the pinned images (`sha-6d928ad`), started with the environment of [Use](#use) through a launcher that gives the
`dotnet run` process group the default SIGINT handling (a shell's background job ignores SIGINT, and the AppHost then
ignores Ctrl-C sent with `kill -INT`).

| Run | Platform healthy | App provisioned (from `dotnet run`) |
| --- | --- | --- |
| Containers created, existing volumes | 22 s | 33 s |
| Restart, all 18 containers reused (same creation times) | 4 s | 11 s |
| First start after the `reset` command (no volumes; Postgres ran its nine `CREATE DATABASE`) | 32 s | 40 s |

The containers' "healthy after" times on empty volumes: localtest and Redis 3 s, the Register 4, Postgres and pdf3 6,
Storage 9, Profile and the workflow engine 10, the Resource Registry 11, Authentication and the PDP 12, Events 15,
Notifications 16, Access Management 23, Dialogporten's WebApi 29 (its migrations), the adapter 30, Service and GraphQL
32. On the reused stack every container was healthy in 4 s.

- `podman port` lists one published port: `localtest-<hash>: 8080/tcp -> 0.0.0.0:8000`.
- The registration: `PUT .../localtest/api/apps/ttd/testapp answered 200` with `"state":"succeeded"`, one text resource,
  policy, test data and Dialogporten `Synced`; `GET localtest/api/apps` lists it; the app answers through 8000
  (`/ttd/testapp/api/v1/applicationmetadata` 200).
- A group that is off: `/correspondence/...` and `/receipt/` answer `503` problem details "Component not running" naming
  `.WithCorrespondence()`; `af.local.altinn.cloud` 503 too.
- The smoke suites through `localtest/smoke/lib/containers.sh`, after `DELETE localtest/api/apps/ttd/testapp` and the PDP
  refresh: root 26 of 26, authentication 34 of 34, Dialogporten 60 of 60, authorization 31 of 31, the localtest app
  80 of 81 with every check (the one failure is `/app-frontend/` without `FRONTEND_DIST`, as under studioctl). The app
  was registered again afterwards.
- `reset` from the dashboard (confirmed in its dialog) removed the 18 containers and the five volumes.
- SIGINT to the process group: the AppHost exits in about a second, DCP and the app within 12 s more by themselves; no
  process was left to kill. The persistent containers stay, as designed.
- Memory with the 18 containers: about 1.9 GB by `podman stats`, 4.3 GB used of 7.9 GB on the machine.

Task 31 run (2026-10-23, Podman 5.7, arm64, the pins `sha-6d928ad`): `studioctl env reset -r localtest-v2 --yes`
removed the four `localtest-v2-*` volumes that existed; `env up -r localtest-v2` (default stack, 24 s) created
`localtest-v2-{postgres-data,policy-store,storage-blobs,localtest-data}` and no other named volume; the root suite 26 of
26; `env down`. Then the sample AppHost (both apps, `WithDialogporten()`, 18 containers, on empty volumes): both apps
provisioned 40 s after `dotnet run`, beside the four `localtest-v2-*` volumes the four `altinn-localtest-*` ones; the
root suite through `smoke/lib/containers.sh` (after deprovisioning both apps and the PDP refresh) 26 of 26; the
dashboard's `reset` (Playwright) removed the 18 containers and the four `altinn-localtest-*` volumes and left the four
`localtest-v2-*` ones. SIGINT to the process group: the AppHost gone in 3 s, DCP and the apps within 45 s by
themselves; nothing to kill.

Aspire 17.0.2 run (2026-12-26, Podman 5.7, arm64, the pin `sha-2e147aa`, the sample with both apps and
`WithDialogporten()`, 19 containers, launched in its own process group and stopped with SIGINT to it, as above):

| Run | Environment, flags | Containers | Both apps provisioned (from `dotnet run`) |
| --- | --- | --- | --- |
| 1 | `DOTNET_ENVIRONMENT=Production`, tunnel off | created (images present, empty volumes) | 82 s |
| 2 | the same | reused (same creation times) | 17 s |
| 3 | Production, tunnel on | the tunnel image fails to build, every container `FailedToStart` ([Telemetry](#telemetry-in-the-dashboard)) | none |
| 4 | Production, tunnel off, none of Aspire 13's dashboard variables | reused | about 15 s |
| 5 | the CLI's default (Development), tunnel off | recreated once (a key of its own) | about 42 s |
| 6 | the same | reused | about 12 s |

`GET localtest/api/apps` listed both apps `succeeded` (1 text, policy, test data, Dialogporten `Synced`); the instance and
the telemetry of [What the dashboard shows](#telemetry-in-the-dashboard). After SIGINT the AppHost, DCP, the dashboard
and both apps were gone within 6 to 19 s; the persistent containers stayed. `aspire resource altinn-localtest reset`
(the `reset` command through the CLI) removed the 19 containers and the four `altinn-localtest-*` volumes. Left behind
and removed by hand: the network `aspire-persistent-network-<hash>-apphost` and Redis's anonymous volume (one per
created Redis container).

**Verified on Aspire 17.0.2** (2026-12-27, the pin `sha-b5652ec`, Podman 5.7, arm64; evidence in
`.handover/verify-aspire17/`, outside the repository):

- **The smoke suites**, against an AppHost with `AddAltinnLocaltest()` alone (the default stack, 14 containers, all healthy
  within 35 s of `dotnet run` on new volumes) in Production, no app registered: root 29 (1 skip), `localtest/smoke-test.sh`
  86 and the known `FRONTEND_DIST` FAIL, authentication 43 (2 skips), authorization 39, Register 15, events 37, the
  platform proxy's 22, `smoke/nets.sh` 22. The same counts as studioctl's pinned check, and the same checks line by
  line, skips included: each suite's OTLP span check skips because it reads the `monitoring` group's stores, which the
  package does not run ([The ignored `monitoring` group](#the-ignored-monitoring-group); the dashboard has the spans),
  and authentication's dialog list because `dialogporten` is off, as under studioctl. No check needed anything
  studioctl-only; the platform proxy's suite starts its capture container beside the package's proxy and finds it.
- **Apps to a PDF and a payment**: the v8 sample with PDF creation on (`ttd/testapp`) instantiated, `process/next`
  200 in 1.0 s, a one-page PDF; a v9 app of the monorepo (`expression-validation-test`, `RuntimeVersion = 9`, with
  `.WithEnvironment("AppSettings__AppFrontendAssetBaseUrl", …/app-dist/9.0.0-preview.20)`) passed the browser tests' four
  tests, the PDF included; the monorepo's `payment-test` (v9, its processor id set to "Nets Easy") paid by API: the
  `pay` action's redirect to the front door's fake (3 750,00 NOK, two lines), the page's pay `302` back to the app,
  the app's `GET payment` `Paid`, `confirm` to the end event with the PDF service task's PDF and the payment receipt.
  The injected `NetsPaymentSettings__BaseUrl` won over the app's own production URL. The app needs its own
  `NetsPaymentSettings:TermsUrl`: without one app-lib sends an empty `termsUrl` and the fake answers 400, as Nets does.
- **Another service owner**: `ServiceOwner = "digdir"` recreated only the front door and the platform proxy
  (`PLATFORM_PROXY_SERVICEOWNER=digdir`, `GET localtest/api/routes` `serviceOwner: digdir`); the proxy's suite 22 (the
  minted token's `iss` `digdir`, an app event accepted by Events, the `ttd` app's route a 403 naming both orgs); a
  `digdir/testapp` copy of the sample provisioned, instantiated and made its PDF. A `ttd` app in the same AppHost
  fails `AddAltinnApp` before anything starts, with studioctl's message in the package's words (naming
  `AddAltinnLocaltest(configure: o => o.ServiceOwner = "ttd")`). As `studioctl env up
  --service-owner digdir` did (task 71). The proxy's 403 names studioctl's `--service-owner ttd` under either runner.
- **The dashboard in Chromium**: all resources, the app's `altinn.provisioning` property (the front door's answer),
  `deprovision` (its confirmation, the route gone: 404) and `provision` (200 again) from the app's menu, `reset` from
  `altinn-localtest`'s menu (its confirmation; the 14 containers and the four volumes gone in 9 s), the app's
  front-door link (to sign-in). The front door container's link is the public origin (it was `http://localhost:8000`).
- **Production and Development** (the sample, both apps, 19 containers): the same containers, images, mounts and
  environment and the same app environment, but for the values of each run (ports, instance ids, DCP's temporary
  folders), the OTLP API key (one per environment, so the first run in the other environment recreates the
  containers) and Aspire's own Development OTLP settings (1 s batch delays, `always_on`, exemplars, unredacted URL
  queries); both apps provisioned and the root suite 29 in each.
- **An app was healthy before it was provisioned** (task 76; changed 2026-12-28, see [Registration](#registration)): the provisioning ran on the app's ready event, so for the
  `PUT`'s length the app resource is `Healthy` and not yet routed or provisioned. Measured: the v8 sample healthy and
  registered at 01:13:54.8, provisioned at 01:13:58.0 (3.2 s, visible as the front door's `PUT` span in the
  dashboard); its test user's instantiation answered 401 until 2.4 s after that; a seed user's answered 403 while the
  v9 app's policy was not yet pushed. Corrected 2026-12-28 (branch `aspire-waitfor`, three runs): `WaitFor(app)` did
  cover it, since Aspire waits for the ready event's subscribers too; the dashboard's green and the 401 (the front door's
  test-user cache, [Registration](#registration)) did not. Both are fixed: green only once provisioned, and the front door
  drops its test-user cache on every write to the Register's test data.
- **Stopping**: the AppHost ignores SIGINT when it was started as a shell's background job (the job ignores SIGINT,
  and the process keeps that); start it with the default handler (for example through `python3 -c 'import os, signal,
  sys; signal.signal(signal.SIGINT, signal.SIG_DFL); os.execvp(...)'` under `setsid`) or send SIGTERM. Then the
  AppHost exits in 2 s and DCP and the dashboard within about 40 s.

## Aspire 17

The move from 13.6.2 to 17.0.2 (2026-12-26). Aspire's versions go from 13.6 straight to 17.0: there were no 14, 15
or 16 releases (`microsoft/aspire` tags `v13.6.5`, then `v17.0.0` on 2026-11-18; 17.0.2 on 2026-12-16 is the newest on
NuGet on 2026-12-26).

**What changed for the package** (release notes and https://aspire.dev/whats-new/aspire-17/, breaking changes):

- `AddProject` is obsolete (`CS0618`, an error here): the package adds an app with `Aspire.Hosting.Dotnet`'s
  `AddDotnetProject` (a new dependency), and `AddAltinnApp` returns `IResourceBuilder<DotnetProjectResource>`.
  `AddDotnetProject` has no generic form, and the package's `AddAltinnApp<TProject>` (for the `Projects.*` metadata of
  the obsolete SDK) is removed ([Aspire conventions](#aspire-conventions)). The model gains Aspire's hidden `__dotnet-project-build` resource, which builds the apps before they start.
- `Aspire.AppHost.Sdk` is obsolete (`ASPIRE012`): the samples reference `Aspire.Hosting.AppHost` on the default SDK and
  add the apps by path, and the `Directory.Build.targets` the SDK needed is gone.
- A C# AppHost needs the Aspire CLI's bundle, and `dotnet run` hands it to the CLI ([Use](#use)), which accepts a
  single-file AppHost only as `apphost.cs` (hence `AppHostMinimal/`), defaults it to Development, sets the dashboard's
  URLs, trusts the development certificate and writes `aspire.config.json`.
- The NuGet audit's `NU1903` for `Aspire.Hosting` 13.6.2 is gone; `YamlDotNet` 18.1.0's (through Aspire's
  `KubernetesClient`) stays.
- Not relevant here: the removed RabbitMQ, MongoDB and Azure AI client packages, Cosmos DB, Docker Swarm, AKS, Helm,
  Let's Encrypt, `ResourceUrlAnnotation.DisplayOrder`, empty required parameters (the package declares none), OTLP's
  64 MiB request limit (the components' own exporters).

**The workarounds of 13, each tested on this machine** (Linux arm64, Podman 5.7 behind `docker`):

| Workaround | With 17.0.2 | Evidence |
| --- | --- | --- |
| The AppHost in Development (`apphost.run.json`) so that the persistent containers keep the OTLP key and an allocated port | **Removed**: the samples' `apphost.run.json` are gone; nothing in the package depended on it | [The OTLP API key](#telemetry-in-the-dashboard): three Production runs on the same 19 containers; [`PublicPort = 0`](#the-public-origin) kept its port and containers in Production |
| `ASPIRE_ENABLE_CONTAINER_TUNNEL=false` on Podman, and `DashboardTelemetry.HostWideOtlp` for it | **Kept**: the tunnel image still does not build; tunnel off stays the supported mode on Podman, and so does the host-wide OTLP endpoint (with the tunnel on, nothing is changed, as before) | Run 3 above: `bufio.Scanner: token too long` |
| `ASPIRE_ALLOW_UNSECURED_TRANSPORT` and fixed dashboard URLs on Linux | **Removed** from the docs: under the CLI the dashboard runs on https with the development certificate the CLI trusts, shows every resource, and the components' telemetry reaches it; the CLI overrides the URL variables anyway | Run 4 above; the dashboard process had `SSL_CERT_DIR=…:/home/agent/.aspnet/dev-certs/trust` |
| `PortGuard` | **Kept**: Aspire 17 has no check of its own for a taken port of a container endpoint (none in `Aspire.Hosting`'s code); not run-tested again | |
| `/otlp` answering 503 under Aspire | **Unchanged** (report only): still needs a named OTLP/HTTP port and the API key header from the front door, an image change | [The front door's `/otlp`](#telemetry-in-the-dashboard) |
| `InNetworkHealthCheck` (Aspire has no exec check) | **Kept**: Aspire 17's HTTP probes (now stable) probe an endpoint, and only the front door publishes one | read from the code |
| `Directory.Build.targets` (`IsAspireProjectResource=false`) | **Removed**: without `Aspire.AppHost.Sdk` a project reference is a library | the samples build without it, no `ASPIRE004` |

### Aspire conventions

The owner on 2026-12-26: "Don't add any compatibility code and follow aspire conventions wherever relevant. Just don't
try to invent new fixed ports when we don't need to".

**Removed** (no stack run: nothing a run on Aspire 17 uses changed):

- `AddAltinnApp<TProject>`, which took the `Projects.*` metadata of an AppHost on the obsolete `Aspire.AppHost.Sdk`. An
  app is added by its project's path, as Aspire 17's `AddDotnetProject` adds one; the tests add the sample apps by path,
  as the samples do.
- The fallback to `DOTNET_ASPIRE_CONTAINER_RUNTIME` (`ContainerRuntime.Cli`): Aspire 13's name for the setting.
  `Aspire.Hosting` 17 reads only `ASPIRE_CONTAINER_RUNTIME` (13.6.2's assembly also names the other; 17.0.2's does not).
- The move of an earlier package's `apps/<org>/<app>/secrets` to `runtime/provisioned-secrets` (`AppSecrets.Directory`):
  if an installation still has the old folder, its stored Maskinporten client and local key are left there, and a
  new local client is generated.

**Already as Aspire does it**: endpoints named `http` (the front door, the apps) and `tcp` (Postgres); the app's port
allocated by Aspire (an unproxied endpoint without a port), and the public port too with `PublicPort = 0`;
`[ResourceName]` on the names; `WaitFor`, `WithHttpHealthCheck`, `WithOtlpExporter`, `WithParentRelationship`;
commands with `WithCommand` (lower-case names, a confirmation where they delete something); the direct URL
`DetailsOnly` beside the front-door link, for the apps and (since 2026-12-27, `WithUrls`) the front door container, whose
link is the public origin; the dashboard's ports left to the Aspire CLI; single-file AppHosts named
`apphost.cs` on `Microsoft.NET.Sdk` with `Aspire.Hosting.AppHost`, each in its own folder with the `aspire.config.json`
the CLI writes.

**Deviations, listed and not changed** (each a public API change or a change of run-time behaviour that would need a
stack run; recommendations for the owner):

| Deviation | Aspire's way | Recommendation |
| --- | --- | --- |
| `AddAltinnLocaltest(name = "altinn-localtest")`, `AddAltinnApp(localtest, projectPath, name = "app")`: default names, and the path before the name | `AddX(name, …)` takes a required name first (`AddPostgres(name)`, `AddDotnetProject(name, projectPath)`) | `AddAltinnApp(name, projectPath, localtest)` and a required name for the stack. Rename after the `one-service-owner` branch lands (it changes these methods) |
| `configure: Action<…Options>` for `Tag`, `PublicHost`/`PublicPort`, `PostgresHostPort`, `DataDirectory`, `Groups` | fluent methods: `WithImageTag`, `WithHostPort(int? port)`, `WithDataVolume`/`WithDataBindMount` | `WithImageTag(tag)`, `WithPublicOrigin(host, port)`, `WithPostgresHostPort(int? port)`, `WithDataDirectory(path)`; drop `Groups`, which only repeats `WithGroup`. The same timing as the names |
| The full stack is always persistent, minimal mode always session | session by default, `WithLifetime(ContainerLifetime.Persistent)` opt-in | keep: reuse across runs is the stack's point, studioctl's containers outlive a run too, and `PortGuard` relies on the persistent front door |
| The full stack's volumes are always mounted | opt-in `WithDataVolume()` | keep (goal 2: studioctl's stack keeps its data) |
| The database passwords in the package's own file (`secrets/postgres-passwords.json`) | `ParameterResource` (`AddParameter(…, secret: true)`, a generated default in `~/.aspire/secrets/<apphost id>/<environment>.json`) | keep: Aspire's secrets are per AppHost and per environment, the volumes are not; one file serves both modes, every AppHost and every environment, as studioctl's does |
| `ContainerRuntime.Cli`: `ASPIRE_CONTAINER_RUNTIME`, otherwise `docker` | Aspire 17 detects the runtime when the setting is unset (`IContainerRuntimeResolver`, public) | resolve it as Aspire does, so that the health probes, `PortGuard` and `reset` use the same CLI as DCP on a machine with Podman and no `docker` command. It changes behaviour at run time, so it needs a run |
| Health check names `<app>_provisioning`, `<container>_in_network_check` | `<name>_check` | cosmetic (the dashboard shows the names); rename with the API changes, if at all |
| `PlatformUri` throws until the port is allocated (`PublicPort = 0`) | deferred values: `EndpointReference`, `ReferenceExpression`, 17's `PrimaryBrowserOrigin` | a public `ReferenceExpression` beside it for AppHost code; the package uses one internally already |

**Host ports** (goal 5, the owner: no new fixed ports when they are not needed). The package fixes none it does not
have to: the public port is 8000 by design (`PublicPort`; `0` lets Aspire allocate it); `WithFrontendDevServer`'s 8080
is the port of the developer's own dev server, which the stack does not start, so the route needs to know it (Aspire
could allocate it only if the AppHost started the dev server, such as with Aspire's JavaScript hosting, which passes
the port on); the app's port and the dashboard's ports are Aspire's. `PostgresHostPort` is the one that could simply
use Aspire's allocation: an unproxied `tcp` endpoint without a port, as the public port has with `PublicPort = 0`. The
dashboard would show the port, and the persistent container would keep it in the AppHost's secrets. Today it takes a
fixed number only. Recommended with `WithPostgresHostPort(int? port = null)` (null: allocated), Aspire's
`WithHostPort` idiom.

Runs of the package before task 27b (21d to 21f, 2026-10-22, Podman 5.7 rootful, arm64), when it still carried its
own proxy; the findings that still apply:

- `--add-host ...:host-gateway` works under Podman; containers reach the public origin through the gateway.
- A browser signed in to the sample app and submitted it to the receipt
  ([`docs/sample-app-form.png`](docs/sample-app-form.png), [`docs/sample-app-receipt.png`](docs/sample-app-receipt.png));
  app-frontend comes from the CDN.

## Not verified

- `WithFrontendDevServer` against a running Vite server. (The `provision` and `deprovision` commands were run from the
  dashboard in task 30, on the second app; see [Several apps](#several-apps).)
- An SELinux host (bind mounts without relabelling), rootless Podman, Docker.
- On Aspire 17: Node's trust of the https OTLP endpoint (Arbeidsflate), a machine with the Aspire CLI installed instead
  of fetched through `dnx`, the container tunnel on Docker, and the smoke suites against minimal mode and the optional
  groups (only the default stack's suites ran on 17, 2026-12-27).
