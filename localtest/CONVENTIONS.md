# Conventions of the localtest stack

The rules every part of the stack follows: the manifest, the runtimes (studioctl's `localtest-v2` and the Aspire
package), the localtest app as the front door and the component images. Each section states the rule, the reason and
where the code is. Other documents link here instead of restating them. The rules the studioctl code depends on are
stated with that code, in the [manifest README](studioctl/src/cli/internal/localtestv2/manifest/README.md), which travels with it into the monorepo; the sections
below name the matching section there and add what only this repository needs (the Aspire package, the images'
sources, the history). Where the two disagree, the manifest README is right; where this page and the code disagree, the
code is right.

## The goals

The owner's goals for the stack (2026-12-25). The rules below serve them; where a rule and a goal disagree, the goal
is right and the rule is to be changed.

1. Build a good environment for local testing that uses the real services, in a way that eventually can lead to
   running the exact same containers as production with different config.
2. studioctl and Aspire are equivalent options for apps to run their infrastructure locally.
3. The runtime is the same for v8 and v9 apps. Compatibility code that exists only for v8 apps to work is clearly
   marked as such, so it can be found and removed later.
4. The stack can run with every service in Production as well as in Development. Nothing that must be configured for
   localtest depends on the environment name. Getting there takes a lot of upstream work; every local modification
   keeps it in mind, so a local setting is its own explicit setting and never a side effect of `Development`.
5. Free ports are used where possible. A fixed port on the developer's machine is often a problem, because it
   clashes with what already runs there; a host port is fixed only when something outside the stack has to know it in
   advance, and then it can be changed.

Where the stack falls short of them today is in
[`reviews/2026-12-25-goal-alignment.md`](reviews/2026-12-25-goal-alignment.md).

## The manifest

Stated for studioctl in the [manifest README](studioctl/src/cli/internal/localtestv2/manifest/README.md#the-localtest-v2-manifest-v2).

**Rule.** One file,
[`studioctl/src/cli/internal/localtestv2/manifest/manifest.json`](studioctl/src/cli/internal/localtestv2/manifest/manifest.json),
lists the stack in three sections:

```json
{
  "groups": [{ "name": "default", "containers": ["postgres", "register", "…"] }, …],
  "public": { "host": "local.altinn.cloud", "port": 8000, "subdomains": ["pdf", "workflow-engine", "app-frontend", "af", "am.ui"] },
  "containers": {
    "<name>": { "registry", "tag", "envs", "dependsOn", "volumes", "files"?, "port"?, "health"? }
  }
}
```

- `groups` names each group's **root** containers. `default` is always on; `dialogporten`, `receipt`, `correspondence`,
  `arbeidsflate`, `access-management` (the GUI; the API is in `default`) and `monitoring` are optional (`monitoring` in studioctl only: the Aspire package ignores it). A group starts its roots and everything they depend on (`dependsOn`, transitively),
  so one group implying another is a dependency, not a group rule: `--with correspondence` starts Dialogporten's WebApi,
  Service host and Redis because Correspondence depends on them (its dialogs, and their events, which the Service host
  publishes), but not the Dialogporten GraphQL host or adapter.
  `everything` is not in the file; it is a constant of each runner meaning every optional group. A container no group
  reaches is an error.
- `public` is the public origin's default host and port and the dedicated subdomains of the host
  ([The public origin and host names](#the-public-origin-and-host-names)); they live there and nowhere else.
- `containers` holds real services only: no app, no routes, no host ports, no build information, no descriptions.
  `envs` are literal strings but for the public origin's five placeholders (`{{origin}}`, `{{host}}`, `{{port}}`,
  `{{origin:<sub>}}`, `{{host:<sub>}}`); nothing else is substituted, and `services__*` are never in it. `port` defaults to 8080 and `health` to `/health`
  (`"tcp"` for Postgres and Redis). `volumes` maps a volume id (`postgres-data`), not a runtime's volume name, to the
  path in the container ([Volumes](#volumes)). `files` maps a path in the container to a file or folder kept in a
  folder beside the manifest, which ships with it and both runtimes mount read-only
  ([manifest README, Files](studioctl/src/cli/internal/localtestv2/manifest/README.md#files)). An unknown key is an
  error.
- There is no JSON Schema: the Go reader's test validates the file and `Parse` refuses an invalid one; the Aspire
  package runs the same checks on the same file, which it embeds by relative path.
- The database passwords are generated per installation (tasks 60 and 62): each runner keeps a random password
  per role in a JSON file of its own, owner-only, and the manifest only says where each goes, by the placeholder
  `{{password:<role>}}`: the Postgres container's `<ROLE>_PASSWORD`, which the Postgres image's init scripts read to
  create the roles and databases (and fail without), and each service's setting in the form it reads. The superuser
  `postgres` has the fixed password `Password`, the runners' recovery path: once Postgres is healthy and before its
  dependants start, the runner sets every role's password to the file's, so no volume needs a reset for passwords. No
  image, fake or manifest carries a role password
  ([manifest README, Database users and passwords](studioctl/src/cli/internal/localtestv2/manifest/README.md#database-users-and-passwords)).
  Known gap under Aspire, left as is (task 62): DCP runs `podman create … -e KEY=VALUE`, so the passwords are
  in that command line while it runs; studioctl passes them in an owner-only `--env-file`.
- Database initialization (the user's principles, task 62): **localtest owns the initialization of the database
  and the creation of the users** (each component's `postgres-init/NN-*.sh`, not an upstream script), and **platform
  services that run Yuniql or other migration software at startup do so in localtest too** (localtest does not run
  their migrations for them).

**Why.** The stack is a list of services; everything both runtimes do alike is runner code, written once in each
runner and held to one golden snapshot, rather than a vocabulary in a file that two readers interpret.

**Code.** The format: [manifest README](studioctl/src/cli/internal/localtestv2/manifest/README.md); the Go reader
`manifest.go` beside it; the selection on the command line `internal/cmd/env/localtestv2/groups.go`
(`--with`/`--without`), in Aspire `WithGroup` and the typed `WithDialogporten()`, `WithReceipt()`,
`WithCorrespondence()`, `WithArbeidsflate()`, `WithAccessManagement()`, `WithEverything()`
([`aspire/Altinn.App.Aspire/src/AltinnLocaltestExtensions.cs`](aspire/Altinn.App.Aspire/src/AltinnLocaltestExtensions.cs)).

## Tags

Stated for studioctl in the [manifest README](studioctl/src/cli/internal/localtestv2/manifest/README.md#tags).

**Rule.** Every research image carries the same `sha-<commit>` pin (the current one is the `tag` of each research image in
[`manifest.json`](studioctl/src/cli/internal/localtestv2/manifest/manifest.json)); pdf3 and the workflow engine
run the monorepo's `tt02` tag, re-pulled on every start. A pin moves only by
[`tools/bump-tag.sh`](tools/bump-tag.sh)` sha-<commit>`, run by whoever proved that build against the stack, followed by
regenerating the golden snapshot (`STUDIOCTL_UPDATE_GOLDEN=1 go test ./internal/cmd/env/localtestv2/` under
`studioctl/src/cli`) and reviewing its diff. No workflow writes the manifest:
[`images.yml`](../.github/workflows/images.yml) only pushes `sha-<commit>` and, from main or a version tag, `latest`,
and it runs only when started by hand (`gh workflow run images.yml --ref main`) or by a pushed version tag (`v*`),
never on an ordinary push.
`env up --latest` (Aspire: `AltinnLocaltestOptions.Tag = "latest"`) runs `latest` instead of the pins. Aspire treats any
tag that does not start with `sha-` (and has no digest) as floating and pulls it on every start (`StackSpec.ImageOf`),
so a locally built image given to `Tag` needs a `sha-…` tag, or the pull fails and no container starts (task 60).

**Why.** A pin is a statement that the stack was run with that build; a workflow cannot make it.

## The runtimes

**Rule.** Both runtimes are thin loaders of the manifest and do the same per container:

| | studioctl `env up -r localtest-v2` | Aspire `AddAltinnLocaltest()` |
| --- | --- | --- |
| Containers | `localtest-v2-<name>` on the network `localtest-v2_network` | resources named as the manifest, children of `altinn-localtest`, persistent containers `<name>-<hash>` |
| App containers | `studioctl run --mode container`: on `localtest-v2_network`, alias `<org>-<app>`, label `altinn.studio/localtest-v2=app` | none: an AppHost runs apps as projects |
| Network alias | the manifest name | the manifest name |
| Environment | `envs`, plus the `services__*` variables below | the same |
| Volumes | `localtest-v2-<id>` for each manifest volume id | `altinn-localtest-<id>`: its own, not studioctl's |
| Certificate | the certificate mounts below | the same |
| Start order and health | `dependsOn`; each container's check runs in a short-lived probe container (the Postgres image's bash over `/dev/tcp`) before what depends on it starts | `WaitFor`; the same bash probe through `exec` in the Postgres container |
| Published ports | `localtest`'s 8080, as the public port (8000, `--port`) on every interface; the running OTLP receiver's gRPC port on a free loopback port ([Host ports](#host-ports)) | the front door alike (`PublicPort`, 0 allocated by Aspire); no receiver (the dashboard's ports are Aspire's); Postgres on a loopback port only with `PostgresHostPort` |
| Public origin | `--host`, `--port` (0 picks a free port), recorded in the state file | `PublicHost`, `PublicPort` on both option classes |
| A build from source | `--dev-<container>[=<path>]` | none (`Tag` naming a locally built image, which needs a `sha-…` tag: any other is pulled) |
| Minimal mode | `--minimal` ([Minimal mode](#minimal-mode)) | `AddAltinnLocaltestMinimal()`, its own resource type |

**App containers.** A container-mode app (`studioctl run --mode container`) joins the stack's network,
`localtest-v2_network`, under the alias `<org>-<app>`, where the front door reaches it. It calls the platform through
the public origin, exactly as a process app and the components do, its host names mapped to the host gateway; it is
given no `services__*` variable. Every teardown (`env down`, `env reset`, a mode or origin switch, a failed start)
first removes the app containers labelled `altinn.studio/localtest-v2=app` (running or not, with their anonymous
volumes), which the network's removal would otherwise fail on. Container mode supports the default origin only. A
separate network for the apps was tried and does not work today (task 34, phase 2): see "Apps in containers" in
[studioctl's localtest-v2 docs](studioctl/src/cli/docs/localtest-v2.md#apps-in-containers). The app's DNS and
egress control therefore key on the container, not on a network of its own
([egress control](../planned-components/egress-control/README.md), section 3b).

Run one at a time at the default origin: both need port 8000. At different ports (`--port`, `PublicPort`) neither
holds the other's port; running both side by side is untested.

**Why.** Everything a runtime adds is the same for every container, so it lives in runner code, not in the manifest.

**Code.** studioctl: [`internal/cmd/env/localtestv2/`](studioctl/src/cli/internal/cmd/env/localtestv2/) (`containers.go`,
`health.go`, `dev.go`, `apps.go` for the app containers' teardown; the app container itself: `internal/cmd/app/run.go`
`onStackNetwork`); Aspire: [`src/Manifest/StackSpec.cs`](aspire/Altinn.App.Aspire/src/Manifest/StackSpec.cs),
`LocaltestStack.cs`, `InNetworkHealthCheck.cs`. Parity: both compare with
`internal/cmd/env/localtestv2/testdata/environment.golden.json`
([`manifest-parity.yml`](../.github/workflows/manifest-parity.yml)).

## Minimal mode

**Rule.** The `minimal` group (`localtest`, `storage`, `workflow-engine`, `otel-files`, and `postgres` through
`dependsOn`: five containers under studioctl; the Aspire package never starts `otel-files`, so four there) is the
one group that **replaces** `default` instead of adding to it; like `default` and `everything` it is a constant of
each runner, not an optional group, and `--with`/`--without` are refused with it. The emulated set is derived, not
listed: every HTTP container of `default` that `minimal` does not start (register, profile, authentication,
authorization, access-management, events, resource-registry, notifications, pdf3). The runner gives each of those
`services__<name>__http__0=http://localtest:8080`, the front door's own address, in every started container, and the
front door emulates a service whose address is its own ([`localtest/Emulation/`](localtest/Emulation/README.md)).
Every manifest volume of a started container is a **tmpfs** instead of the named volume (Storage's blobs bounded at
1 GB), and the front door keeps its app routes in memory (`Proxy__AppRoutesFile=`): nothing persists, a stop is a clean
slate, and the `localtest-v2-*` volumes of the default stack are never mounted, so `env reset` has nothing to remove in
the mode and switching back finds the default stack's data intact. A switch between the modes is `env down`, then
`env up`. The state file records the mode; `env status` prints it and the emulated list. `--dev-<container>` works for
the mode's containers only. **Aspire**: `builder.AddAltinnLocaltestMinimal()` returns a builder of its own resource type
(`AltinnLocaltestMinimalResource`) that no group method takes; the four containers have session lifetime, so an
AppHost's stop is the clean slate, and there is no `reset` command
([package README, "Minimal mode"](aspire/Altinn.App.Aspire/README.md#minimal-mode)).

**What is lost**: authorization (the PDP permits everything, no 403s, authentication levels not enforced), the
Register's real data paths, Profile's settings, Authentication's OIDC provider for seeded clients, Events delivery,
Notifications' pipeline, PDF content, the optional groups. The table and the reasons:
[`../planned-components/minimal-emulation/README.md`](../planned-components/minimal-emulation/README.md), section 5.

**Why.** Quick work and an app's own tests need Storage and the workflow engine (too central to fake) and a platform
that answers; the real components stay the default for fidelity.

**Code.** studioctl: `internal/cmd/env/localtestv2/minimal.go`; the front door: [`localtest/Emulation/`](localtest/Emulation/);
devenv's `tmpfs` mount type (Podman `--tmpfs`, Docker `HostConfig.Tmpfs`); Aspire: `AltinnLocaltestMinimalExtensions.cs`,
`StackSpec.ResolveMinimal`, `LocaltestStack` (`--tmpfs` through `WithContainerRuntimeArgs`, session lifetime). The golden
snapshot has a `minimal` case, which both runtimes' tests compare with.

## The public origin and host names

**Rule.** Everything a browser, an app or a test reaches goes through one origin per environment, by default
`http://local.altinn.cloud:8000`, and five host names on the same port, the dedicated subdomains of the public host:

| Host | Goes to |
| --- | --- |
| `<host>` (`local.altinn.cloud`) | the platform by path prefix, the apps at `/{org}/{app}/`, the localtest app's own pages and APIs |
| `pdf.<host>` | pdf3 |
| `workflow-engine.<host>` | the workflow engine |
| `af.<host>` | Arbeidsflate (its SPA, which proxies `/api/` to the BFF) |
| `am.ui.<host>` | the Access Management GUI (its BFF serves the SPA and its API under `/accessmanagement/`, the Access Management API's prefix on the main host); two labels, as production's `am.ui.<env>` |
| `app-frontend.<host>` | the frontend dev server while one is registered; otherwise served like the main host |

The scheme is `http` (HTTPS is tasks 23/24). The host, the port and the list of subdomains have their defaults in the
manifest's `public` section and nowhere else. An environment may run at another host and port: studioctl
`env up -r localtest-v2 --host <name> --port <n>` (`--port 0` picks a free port once and records it in the state file,
so `env status`, `env down`, `studioctl run`, `app env`, studioctl-server's registration and the dev-server route use
the same origin until the next `env up`; a plain `env up` keeps it, other values are down, then up), Aspire
`PublicHost` and `PublicPort` (`0`: a port Aspire allocates when the AppHost runs). The runtimes read the subdomain
list for the host-gateway mappings and for what must resolve; the front door gets the origin in
`Localtest__PlatformEndpoint` and the list in `Localtest__PublicSubdomains`, maps each subdomain to its route in code,
refuses to start on one it does not know, and leaves a route off whose subdomain is not listed.

**The placeholders.** A manifest value names the origin only through `{{origin}}` (`http://<host>:<port>`), `{{host}}`,
`{{port}}`, `{{origin:<sub>}}` (`http://<sub>.<host>:<port>`) and `{{host:<sub>}}` (`<sub>.<host>`) for a listed
subdomain. Both readers refuse anything else in `{{…}}` (an unknown name, an unlisted subdomain, an unclosed `{{`) as
a manifest error naming the container and the key, and substitute nothing else. studioctl resolves them into strings;
the Aspire package into parts, so that with an allocated port each value with the port is a `ReferenceExpression` over
the front door's endpoint (its port in the localhost network context), resolved by Aspire after it has allocated the
port and before any container or app starts.

**The hosts file.** The browser needs the names in the hosts file. `studioctl env hosts add` writes the default names
only; for a custom host the user adds the line (`127.0.0.1 <host> pdf.<host> workflow-engine.<host> app-frontend.<host>
af.<host> am.ui.<host>`), and `env up` refuses with exactly that line while a name does not resolve to a loopback address. Inside the
stack every container resolves the configured names and `host.docker.internal` to the container runtime's host gateway
(`--add-host <host>:host-gateway`), so a container reaches the public origin the way a browser does. The apps' registration address (`host.docker.internal:<app port>`, or `<org>-<app>:5005` for a container-mode app on the stack's network) does not depend on the origin.

**The released app frontend** derives the platform's host from the page's (`getHostname` in app-frontend): it accepts
a host whose first label is `local` (or `altinn3local`), or one of four or five labels as in the deployed environments,
and throws "Unknown domain" on the pages that build platform URLs from it (party selection, the re-login link). At
`altinn.test` a single-party user's form works and party selection fails (task 39, phase 2); for v4 apps until the
app-frontend-react fix, a custom host of three labels that starts with `local.` (`local.altinn.test`) avoids it. The
monorepo app frontend takes every platform link from `PlatformFrontendSettings` and inspects no host, so it works on any
origin.

**What stays on the public origin** even where a service name would work: token issuers, OIDC discovery documents and
their `jwks_uri`, redirect URIs, links handed to a browser (self links, dialog links, receipt links), cookie domains.
These are values a browser or a token sees, so they must be the address a browser can open. The component fakes derive
theirs from their own platform-endpoint setting, which the manifest sets from `{{origin}}`: Authentication's seeded
`arbeidsflate-localtest` client, Correspondence's Arbeidsflate origin and Dialogporten GraphQL's CORS origin put `af.`
in front of that host; the Arbeidsflate SPA image takes its CSP origin from `DIALOGPORTEN_STREAM_URL` and its party
cookies' domain from the page's `af.<host>`. The Access Management GUI (task 68) gets its own origin from the manifest
(`GeneralSettings__FrontendBaseUrl` `{{origin:am.ui}}`, the sign-in's `goto`) and its SPA builds its links from the
page's `am.ui.<host>` (patch 0003: the platform and Home on `<host>`, the inbox on `af.<host>`); the Arbeidsflate SPA's
links to the GUI follow the page's `af.<host>` (its patch 0004); Access Management's consent and request links name
`am.ui.` plus `GeneralSettings:Hostname`, which its fake sets to the public host and port (two directive sites). These
reach a stack only with a new pin or a `--dev-<container>` build.

**Code.** The placeholders: `manifest/origin.go` (Go) and `Manifest/PublicOrigin.cs` (Aspire); host routes:
[`localtest/Proxy/PlatformRoutes.cs`](localtest/Proxy/PlatformRoutes.cs) with `LocaltestSettings`; extra hosts:
`extraHosts` in `containers.go`; the flags, the state and the resolution check:
`internal/cmd/env/localtestv2/origin.go`; the smoke suites take `LOCALTEST_ORIGIN`. The golden snapshot has a
`customOrigin` case (`--host origin.test --port 18000`), which both runtimes' tests compare with.

## The front door

**Rule.** The localtest container is the front door in both runtimes. It listens on 8080 in the container; the runtime
publishes it as the public port (8000 by default).

- **Routes are code**: dedicated hosts first (above), then path prefixes on the main host (`/storage`, `/register`,
  `/profile`, `/authentication`, `/authorization`, `/accessmanagement`, `/events`, `/resourceregistry`,
  `/notifications`, `/receipt`, `/correspondence`, `/dialogporten`, `/dialogporten/graphql` rewritten to `/graphql`,
  `/storage/dialogporten` to the adapter). `GET localtest/api/routes` lists them with each service's address.
- **The platform proxy's route** (task 71): `/platform-proxy/{org}/{app}/{api}/…` goes to `platform-proxy` as
  `/{api}/…` for an app the front door has registered (a 404 problem otherwise), with every `l5d-` header the client
  sent removed and `l5d-client-id` set to the app's service account, `<org>-<app>-deployment`, as Linkerd sets it in a
  runtime cluster: each app's own base is what names it to the proxy
  ([`components/platform-proxy/README.md`](components/platform-proxy/README.md)). `platform-proxy` is reserved as an
  org. The container is in the default stack; in minimal mode the front door emulates it (`services__platform-proxy__http__0`
  is its own address, as for every emulated service) and answers the route itself, as `/{api}/…` for a registered app.
- **Upstreams by service name** through `Microsoft.Extensions.ServiceDiscovery` with the core and the configuration
  provider only, **no pass-through**: a destination is `http://<service>`, resolved from `services__<service>__http__0`.
  A service without that variable (its group is off) answers `503` "Component not running", naming the group and the
  `--with` / `.With…()` that starts it; one with an address that does not answer gets `503` "Component not answering"
  with the error. Both are RFC 9457 problem details, or an HTML page for a browser.
- **Apps**: `PUT localtest/api/apps/{org}/{app}` with `{"url": "http://host.docker.internal:<port>"}` (a
  container-mode app: `http://<org>-<app>:5005` on the stack's network) routes
  `/{org}/{app}/` to the app and provisions it from the app's own API (see [What the app runner
  pushes](README.md#what-the-app-runner-pushes)); `DELETE` deprovisions it and removes the route; both idempotent. A
  provisioning the app's own artefacts make impossible (test data with errors, task 79) is `rejected` (`422` with every
  error): the runners print the errors and stop the app, and the route answers them; one the platform failed is
  `failed` (`502`) and retried.
- **The frontend dev server**: `PUT`/`DELETE localtest/api/routes/frontend-dev-server` routes
  `app-frontend.local.altinn.cloud` to it.
- **Its own endpoints** besides `localtest/api/…`: the old localtest's `/` and `/Home/…`, and under the fixed prefix
  `/mockporten/` a mock of the online test tool's token generator, `GET /mockporten/api/GetPlatformAccessToken`
  (task 66), which signs platform access tokens with the shared certificate, for now also at the root
  `/api/GetPlatformAccessToken` for Access Management; under `localtest/api/nets/` a fake Nets Easy (task 74: the
  Payment API app-lib calls, a hosted payment page, an inspection API; payments in a process-wide in-memory store, lost
  on restart), for now also at the root `/v1/payments` for app-lib's absolute paths; the org names `localtest`,
  `mockporten` and `v1` cannot be registered as apps.
- **`Secure` is stripped** from `Set-Cookie` on app routes only, because app-lib's `keepAlive` sets the runtime cookie
  `Secure` in every environment; this stays until app-lib honours an explicit localtest environment
  ([`../TODO.md`](../TODO.md) task 22).

**Why.** One front door in one image means one route table, one 503 page and one provisioning path for both runtimes;
studioctl-server and the Aspire package carry no proxy of their own.

**Code.** [`localtest/Program.cs`](localtest/Program.cs), [`localtest/Proxy/`](localtest/Proxy/),
[`localtest/Provisioning/`](localtest/Provisioning/); its [README](localtest/README.md#proxy).

## Service discovery

Stated for studioctl in the [manifest README](studioctl/src/cli/internal/localtestv2/manifest/README.md#service-names).

**Rule.**

1. **Every container's name is its network alias** in both runtimes (`storage`, `postgres`, `dialogporten-webapi`).
2. **The runtime injects `services__<name>__http__0=http://<name>:<port>`** into every container for every running
   HTTP container (one with an HTTP health), itself included; Postgres and Redis get none. Not only for `dependsOn`:
   the call graph has cycles (Storage and Authorization, Authorization and Access Management, Register and
   Authorization), and `dependsOn` is start order only. A group that is off has no variables.
3. **.NET components resolve names through the registered discovery, without pass-through**: Register,
   Authentication, Access Management and the Resource Registry register `AddServiceDiscovery()` natively
   (`AltinnServiceDefaults`, which has no setting for the pass-through provider), and their fakes remove that provider
   (`LocaltestServiceDiscovery.AddLocaltestServiceEndpointProviders`); the others call
   `LocaltestServiceDiscovery.AddLocaltestServiceDiscovery` in a `#if LOCALTEST` block right after
   `WebApplication.CreateBuilder` (Storage, Profile, Authorization, Events, Notifications, Receipt, Correspondence, the
   Dialogporten adapter and Dialogporten's three hosts). The registration is one shared fake,
   [`components/shared/fakes/ServiceDiscovery/`](components/shared/README.md), copied into each component; the localtest
   app registers the same itself. Each component README names its site.
4. **A call to another service names the service** (task 40): `http://<service>/<prefix>/…` without a port, resolved
   from `services__<service>__http__0`; the fakes' defaults carry these (`http://register/register/api/v1/`), the
   manifest only where an image reads the value from the environment. A name without an entry (its group is off, or a
   typo) fails at once with the resolver's `InvalidOperationException` ("The endpoint collection contains no
   endpoints"), never a DNS lookup; a client that treats "not running" as normal (Storage's outbox to the adapter)
   checks for it (`LocaltestServiceDiscovery.NoAddress`). The configuration provider alone refuses every host it has no
   entry for, so the shared fake adds one explicit fallback: a **real host** (one with a dot, an IP address, `localhost`)
   is used as it is. That covers the public origin, `host.docker.internal` (apps, webhook subscribers), altinncdn.no and
   a component's own loopback, and never a service name. Where one production base URL serves several services and is
   also an issuer or handed out in links (Dialogporten's `Infrastructure:Altinn:BaseUri`, Correspondence's
   `AltinnOptions:PlatformGatewayUrl`), the base stays public and `LocaltestPrefixRouting` (the same shared folder),
   outermost on those clients, moves each request to the service that owns its path prefix, by the front door's table.
   A client outside `IHttpClientFactory` never sees the resolver: Access Management's `ResourceRegistryClient` gets a
   factory client under `LOCALTEST`; the metadata fetches outside the factory (JwtCookie, JwtBearer,
   `HttpDocumentRetriever`) fetch public documents anyway ([What stays on the public
   origin](#the-public-origin-and-host-names)). In minimal mode the emulated names resolve to the front door
   (`http://localtest:8080`), which serves every host but its dedicated subdomains as the main host, so Storage's calls
   to the PDP, the Register and Authentication land in the emulation.
5. **Non-.NET clients use the alias and port directly**: the connection strings (`Host=postgres;Port=5432`,
   `redis://redis:6379/2`), Arbeidsflate's nginx (`arbeidsflate-bff`), pdf3 and the workflow engine. The Arbeidsflate
   BFF reaches the platform through the front door by name, `http://localtest:8080` (`PLATFORM_BASEURL` is one base for
   six services, routed by path prefix there).

**Why.** It is how Aspire does it, so the same images run under both runtimes and an Aspire-hosted app gets the same
variables as a container; a configuration-only resolver also makes "not running" a fast, explicit answer.

**Code.** `serviceVariables` in `containers.go`; Aspire's `StackSpec`; the shared registration in
[`components/shared/fakes/ServiceDiscovery/`](components/shared/fakes/ServiceDiscovery/) (tested in
`localtest/tests/ComponentServiceDiscoveryTests.cs`); the inventory, the call sites and the migration plan in
[`../planned-components/service-discovery.md`](../planned-components/service-discovery.md).

## Port and health

Stated for studioctl in the [manifest README](studioctl/src/cli/internal/localtestv2/manifest/README.md#port-and-health).

**Rule (target).** An image built here listens on 8080 and answers `GET /health` with 200; the manifest then names
neither. Health is either an HTTP path or `tcp`. Aspire ignores an image's `HEALTHCHECK` for `WaitFor` and Podman's
OCI images drop it, so the runtimes do the check themselves (see [The runtimes](#the-runtimes)).

**Today (transitional)**, read from the manifest:

| Container | Port | Health |
| --- | --- | --- |
| `localtest`, `access-management-ui`, `dialogporten-webapi`, `dialogporten-graphql`, `dialogporten-service` | 8080 (default) | `/health` for localtest and the Access Management GUI; `/health/readiness` for Dialogporten |
| `storage` 5010, `dialogporten-adapter` 5011, `register` 5020, `profile` 5030, `authorization` 5070, `access-management` 5080, `events` 5080, `notifications` 5090, `resource-registry` 5100, `authentication` 5101, `receipt` 5060, `correspondence` 2525 | own port | `/health` (default) |
| `arbeidsflate-bff` | 80 | `/api/readiness` |
| `platform-proxy` (upstream's Go binary) | 5040 (the apps' port, which the `services__` variable names) | `/health/live` on 5041, the manifest's `healthPort`: upstream's probes have a port of their own, which forwards nothing |
| `arbeidsflate` (nginx) | 80 | `/` |
| `pdf3` (monorepo image) | 5031 | `/health/ready` |
| `workflow-engine` (monorepo image) | 9090 | `/api/v1/health/ready` |
| `postgres` | 5432 | `tcp` |
| `redis` | 6379 | `tcp` |
| `victoria-metrics` 8428, `victoria-traces` 10428, `victoria-logs` 9428 (upstream images) | own port | `/health` (default) |
| `otel-collector`, `otel-files` (upstream image; OTLP receivers, `otlpReceiver`) | 4318 (OTLP/HTTP; gRPC on 4317, published on a free loopback port for the apps, `published`) | `tcp` |
| `grafana` (upstream image) | 3000 | `/api/health` |

Each component image moves to 8080 in its own small change and the manifest drops its `port` then (section 7 of
[`service-discovery.md`](../planned-components/service-discovery.md#7-port-and-health-convention) lists the change per
image). pdf3 and the workflow engine are not built here and keep their values.

## Host ports

**Rule** (goal 5, the owner on 2026-12-25: "Add a project goal to use free ports when possible. Fixed ports are often
problematic"). A port the stack binds on the developer's machine is a free one, chosen when the stack starts, unless
something outside the stack has to know the number in advance, and then it has a default and an option to change it
in both runners. A new host port:

- is published on loopback (`127.0.0.1`) unless a container has to reach it through the host gateway (the public port);
- is free when only the runner and what it starts need the number: studioctl picks it with `freePort` when the stack
  starts and records it in the state file (as `--port 0` and the OTLP receiver's port), so that `app env`, `env status`
  and a later `env up` read it there and a running container keeps it; the Aspire package leaves it to Aspire
  (an endpoint without a port), which gives it to the resources that reference it;
- is shown to whoever needs it (`env status`, the dashboard) rather than documented as a number;
- when it is fixed, fails with a message that names the port and the option that moves it (studioctl's `errPortTaken`,
  the package's `PortGuard`), never an obscure container-runtime error;
- is listed in the table below, and the manifest names no host port number (a container's `published` says only that
  the runner publishes it).

**Inventory** (2026-12-25), every port either runner binds on the developer's machine:

| Port | studioctl `env up -r localtest-v2` / `run` | Aspire package | Who needs the number | When it is taken |
| --- | --- | --- | --- | --- |
| Public port (front door) | 8000 on every interface, `--port`, `--port 0` picks a free one (recorded) | 8000 on every interface, `PublicPort`, 0 allocated by Aspire | the browser, bookmarks and the hosts-based public URLs: fixed by design, changeable | studioctl: `errPortTaken` names the port and `--port 0`; Aspire: `PortGuard` names the port and its holder. Alike |
| OTLP receiver, gRPC (task 54) | the running receiver's 4317 on a **free** loopback port, picked by `env up`, recorded (`otlpHostPort`), shown by `env status` | none: the dashboard is the receiver | the apps, told by the runner (`AppOTLPEndpoint`; Aspire sets it) | free: cannot clash; a race between picking and binding names the port and says `env up` again picks another (was fixed 4317 until 2026-12-25, and a taken 4317 was reported as the public port) |
| Aspire dashboard (UI, OTLP gRPC/HTTP, resource service) | none | the Aspire CLI's defaults for a single-file AppHost under `dotnet run apphost.cs` (Aspire 17: UI 17193 and 15069, OTLP/gRPC 21293, resource service 22086, on loopback), changeable in `aspire.config.json`'s profile; allocated when nothing sets them; with the container tunnel off (Podman) the OTLP endpoints listen on every interface | the browser (the AppHost prints the link), the containers and apps (Aspire tells them) | Aspire's own error |
| The app (`studioctl run` native, `AddAltinnApp`) | free by default (`--random-host-port`, Kestrel port 0); 127.0.0.1, every interface while localtest-v2 runs (the front door reaches it through the host gateway); `--random-host-port=false` fixes 5005 | free (an unproxied endpoint Aspire allocates), every interface | the front door: studioctl-server and the package register it | free: cannot clash; fixed 5005: the app exits and the run says only that it exited before it was reachable |
| The app, container mode (`--mode container`) | free on 127.0.0.1 by default, 5005 with `--random-host-port=false` | none | studioctl-server reads it back; the front door uses the alias on the network | the container runtime's error |
| The browser-test runner's fakes (`studioctl app test`, task 80) | for an app as a process: each fake's container port on a **free** loopback port, published by the runtime and read back; for an app in a container: none (the app reaches the runner's alias on the network) | none (not built) | the app, told by studioctl (`--env`) | free: cannot clash |
| Postgres | none | only with `PostgresHostPort`, a fixed loopback port | the developer's `psql` | not checked (DCP's error) |
| Frontend dev server (`--dev-frontend`, `WithFrontendDevServer`) | 8080, fixed in code, bound by the developer's own dev server | 8080, a parameter | the front door's route; the developer starts the server on it | nothing checks it: the route points at whatever answers |
| studioctl-server | a unix socket, no port | none | the CLI | |
| `/otlp` (OTLP over HTTP) | no host port: a route on the public origin, to the running receiver | no host port: answers 503 (no receiver announced) | a browser or a script | |
| studioctl's login callback (`studioctl auth`) | a free loopback port | none | the browser redirect | |

**Open** (not small in both runners): the frontend dev server's 8080 cannot be changed under studioctl (a
`--dev-frontend` port option; Aspire has its parameter); `PostgresHostPort` has no free-port form (under Aspire it could simply
take Aspire's allocation: [package README, "Aspire conventions"](aspire/Altinn.App.Aspire/README.md#aspire-conventions))
and studioctl no Postgres port at all; a fixed app port (`--random-host-port=false`) fails without naming the port.

## The certificate

Stated for studioctl in the [manifest README](studioctl/src/cli/internal/localtestv2/manifest/README.md#the-certificate).

**Rule.** One test certificate signs and validates every platform access token:
[`certs/localtest-accesstoken.pfx`](certs/README.md). studioctl embeds a byte-identical copy, writes it under its data
directory (`~/.altinn-studio/localtest-v2/certs/`; Aspire: `<DataDirectory>/certs`, default `~/.altinn-app-aspire`)
and mounts the directory read-only at **`/certs`** in every container, so the components read
`/certs/localtest-accesstoken.pfx` (`AccessTokenSettings__AccessTokenSigningCertificateFullPath` and the localtest
app's `Localtest__AccessTokenCertificatePath` in the manifest). The same file is also mounted at
**`/accesstoken/accesstokencredentials.pfx`** in every container, because Events, Notifications and Receipt never bind
`AccessTokenSettings` and read the production resolver's default path; that mount goes once those three images link
the path to `/certs`. The app runners point the app at the host copy.

**Why.** The production token handlers run unchanged; the key is public test material.

**Code.** `certs.go` and `containerVolumes` in `containers.go`; Aspire's `LocaltestCertificate.cs`.

## Volumes

Stated for studioctl in the [manifest README](studioctl/src/cli/internal/localtestv2/manifest/README.md#containers).

**Rule.** Data lives in five named volumes. The manifest names each by an **id**; each runtime names the volume by
its own prefix and the id: studioctl `localtest-v2-<id>`, Aspire `altinn-localtest-<id>` (the default parent
resource's name and a hyphen, whatever the parent is called). The same id on several containers is one volume.

| Id | Container | Path | studioctl | Aspire |
| --- | --- | --- | --- | --- |
| `postgres-data` | postgres | `/var/lib/postgresql` | `localtest-v2-postgres-data` | `altinn-localtest-postgres-data` |
| `policy-store` | authorization, access-management, resource-registry | `/policy-store` | `localtest-v2-policy-store` | `altinn-localtest-policy-store` |
| `storage-blobs` | storage | `/data/blobs` | `localtest-v2-storage-blobs` | `altinn-localtest-storage-blobs` |
| `localtest-data` | localtest (app routes, the dev-server route) | `/data` | `localtest-v2-localtest-data` | `altinn-localtest-localtest-data` |
| `correspondence-blobs` | correspondence | `/mnt/storage` | `localtest-v2-correspondence-blobs` | `altinn-localtest-correspondence-blobs` |

An id is lower-case letters and digits in hyphen-separated words; both readers refuse any other. `env reset -r
localtest-v2` deletes the `localtest-v2-*` volumes only, Aspire's `reset` command on `altinn-localtest` the
`altinn-localtest-*` volumes only. Postgres runs its init scripts only on an empty volume, so each runtime's databases
are created separately, on its first start or after its reset; a component that adds a script needs a reset (in each
runtime) or the script by hand.
studioctl removes each container with its anonymous volumes; no image in the stack needs one, since the runners mount
every data path (none of our images declares a `VOLUME`; Postgres and Redis inherit one from their base images, which
is removed with the container).

**Why.** A stopped Aspire container still holding a shared volume blocks studioctl's `env reset`. With a prefix each,
the runtimes' data does not mix: a reset in one leaves the other alone.

**Code.** The ids and their check: `manifest.go` (`VolumeIDs`, `volumeID`); studioctl's prefix `volumePrefix` in
`internal/cmd/env/localtestv2/containers.go`, used by `containerVolumes` and `Env.Reset`; Aspire's
`StackSpec.VolumePrefix`, used by `StackSpec.Resolve` and `LocaltestReset`. The golden snapshot states studioctl's
prefix (`volumePrefix`), and Aspire's comparison matches mounts by id.

## What the app runner pushes

**Rule.** The app is not in the manifest. `studioctl run` and Aspire's `AddAltinnApp` give it the same configuration
([`internal/cmd/app/env.go`](studioctl/src/cli/internal/cmd/app/env.go) and `runtimedir.go`, Aspire's
`Manifest/AppEnvironment.cs` and `Manifest/AppRuntimeDirectory.cs`, both held to
`internal/cmd/app/testdata/app-environment.golden.json`; `studioctl app env` prints the environment). Which setup an
app gets is altinn-studio main's decision (since the re-baseline of 2026-12-25 onto `c4e645bea2`): studioctl-server's
local run rules (`studioctl-server/Studioctl/LocalRunRules.cs`, on the app model Designer decides a release with,
`Altinn.Studio.Common`'s `AppDescription.DecideRuntimeVersion`), which Aspire compiles into the package and runs on the
same files (`AppRuntimeVersion`): runtime version 9, no runtime version (v8), or refused with a reason, which fails
`studioctl run` and `AddAltinnApp` alike. The developer's runtime version for an app whose files don't show its library
version is `studioctl run --runtime-version N` or `AltinnAppOptions.RuntimeVersion = N`, checked alike. Both are held to
`studioctl-server-tests/Studioctl/testdata/local-run.golden.json` (studioctl-server's `LocalRunGoldenTests`, the
package's `LocalRunParityTests`). The one difference: studioctl reads the app as git has it (ignored files left out),
the package every file.

- **An app without a runtime version (v8)** gets an environment (golden `cases`). Each value is a default the app's
  own environment overrides.
- **An app on runtime version 9 (v9)** gets the contract's startup environment (`ALTINN_RUNTIME_DIRECTORY`,
  `ALTINN_KEYS_DIRECTORY`, `ALTINN_ENVIRONMENT=local`, `OTEL_SERVICE_NAME` and friends, from
  `src/common/app-contract/runtime-versions/9.json`) and a runtime directory: the same platform values as a v8 app's
  environment, written to `runtime-config/10-common.json` and `20-environment.json` by whether the contract deploys
  the key in common or per environment, before every run (golden `runtimeVersionCases`). A value from the shell still
  wins, as for a v8 app. The directory is `<home>/apps/<org>/<app>/runtime` (studioctl) or
  `<data>/apps/<org>/<app>/runtime` (Aspire), mounted read-only at `/mnt/altinn-runtime` for a container run; its
  `provisioned-secrets/` is every app's secrets directory.

The platform values both setups get:

- `ASPNETCORE_ENVIRONMENT=Development`, `STUDIOCTL_APP_RUN=1`, `Kestrel__EndPoints__Http__Url` (on `0.0.0.0` while
  localtest-v2 runs, so the front door reaches the app through the host gateway);
- every `PlatformSettings__Api*Endpoint` on the public origin (at the default origin
  `http://local.altinn.cloud:8000/<prefix>/api/v1/`; every URL below follows `--host`/`--port`, `PublicHost`/`PublicPort`),
  `ApiPdf2Endpoint` on `http://pdf.local.altinn.cloud:8000/pdf`, `ApiWorkflowEngineEndpoint` on
  `http://workflow-engine.local.altinn.cloud:8000/api/v1/`; `AppSettings__OpenIdWellKnownEndpoint`,
  `GeneralSettings__ExternalAppBaseUrl`, `GeneralSettings__HostName`, `PlatformFrontendSettings__LoginUrl`, and the
  values that are the same in every environment (`PlatformSettings__Altinn3LibraryApiEndpoint`, the cookie names, the
  CDN's logo, help illustration and postal codes);
- OpenTelemetry only while a receiver runs (altinn-studio#21524), over OTLP/gRPC, the protocol a v9 app's contract fixes
  and app-lib 8's default (task 54): against localtest-v2 its OTLP receiver, the monitoring group's `otel-collector` or
  minimal mode's `otel-files` (`localtestv2.State.AppOTLPEndpoint`): `http://127.0.0.1:<port>` for an app on the host (the
  receiver's gRPC port, published on a free loopback port that `env up` picks and records, its manifest `published`,
  the same at any origin) and
  `http://<receiver>:4317` for an app container on the stack's network; against the localtest runtime its collector;
  in the Aspire package Aspire's dashboard, which Aspire sets on every project. With it a v8 app gets
  `AppSettings__UseOpenTelemetry(Collector)=true` and `OTEL_METRIC_EXPORT_INTERVAL=15000` (a v9 app the contract's
  values); without a receiver none of it. An endpoint from the shell wins;
- the secrets contract `RUNTIME_APP_SECRETS_DIR`, `RUNTIME_APP_SECRETS_MASKINPORTEN_FILENAME`,
  `RUNTIME_APP_SECRETS_APPCODES_FILENAME` for a v8 app (a v9 app reads the runtime directory's
  `provisioned-secrets/`), and the local Maskinporten client written into that directory against localtest-v2;
- **the development app codes** in that directory's `app-codes.json`, before every run, v8 and v9, process and
  container (golden `internal/appsecrets/testdata/app-codes.golden.json`, which the Aspire package's file equals byte
  for byte): a `WorkflowEngineCallback` code, and since task 81 a `PaymentsCallback` code, the shared secret app-lib
  hands Nets Easy with each payment's webhook and checks when the webhook arrives (the stack's Nets fake sends it
  back; without it the listener answers `500` "AppCodes:PaymentsCallback is not configured"), as the operator
  provisions both in a cluster. A v9 app reads the codes from this file only, so an app's own appsettings cannot set
  them. `v8 compatibility:` app-lib 8 adds the file to its configuration only outside Development, so a v8 app also
  gets the `PaymentsCallback` code as `ASPNETCORE_AppCodes__PaymentsCallback__0__{Id,Code,IssuedAt,ExpiresAt}`:
  ASP.NET Core reads `ASPNETCORE_`-prefixed variables into the host configuration, the lowest-ranking source of the
  app's configuration, so a code the app sets in an appsettings file, or the shell sets, wins in every environment
  name (studioctl's `appsecrets.V8PaymentsCallbackDefaults`, Aspire's `AppSecrets.V8PaymentsCallbackDefaults`; golden
  `cases`). Outside Development a v8 app reads the file too, which ranks above its appsettings files, as in a cluster;
- **a container run** (`studioctl run --mode container`, against localtest-v2 at the default origin only; golden cases
  `container`, `container-arbeidsflate`, `container-localtest-v2*`): Kestrel on `http://0.0.0.0:5005`, the secrets
  directory read-only at `/mnt/app-secrets`, the runtime directory at `/mnt/altinn-runtime`, the keys directory at
  `/mnt/keys`, the certificate directory read-only at `/certs` (for a v8 app's `AccessTokenSettings__*`), and the same
  URLs on the public origin, which resolves inside the container because the public host and its subdomains are mapped
  to the host gateway (`--add-host <host>:host-gateway`, where the front door publishes the public port, as for the
  components). The container is on the stack's network ([The runtimes](#the-runtimes)) under the alias `<org>-<app>`
  and keeps its port on loopback for studioctl-server's discovery; its label `altinn.studio/front-door-url` is the
  address it is registered at;
- `AppSettings__AppFrontendAssetBaseUrl` with `--dev-frontend` / `WithFrontendDevServer`, and otherwise, against
  localtest-v2, for a v9 app that builds the library from source (its files reference no Altinn.App package, so it
  serves no app frontend: studioctl-server's `libraryPackage`) the manifest's published one on app-dist
  (`appFrontend`, `https://altinn.studio/designer/app-dist/<version>`, in the runtime configuration; task 78). app-dist
  is on the internet, so the browser and pdf3 reach the same address at any origin; the variable in studioctl's shell
  wins over it, and an app's own appsettings value does not (the runtime configuration ranks above it). App-lib honours
  it only in Development ([`upstreaming/app-lib.md`](upstreaming/app-lib.md)). A v8 app loads its frontend from
  `altinncdn.no` and gets nothing;
- the caller's own variables last: `studioctl run --env KEY=VALUE` (repeatable, process and container mode; a container
  gets nothing else from the shell) wins over the shell and over every value above, as Aspire's `WithEnvironment` on
  the app resource does. The browser-test runner on the host and `studioctl app test` start the app with it to point an
  external service's base URL at the test's fake ([`browser-tests/README.md`](browser-tests/README.md#fakes-of-external-services),
  tasks 77 and 80);
- against localtest-v2 only, **the stack's fakes of third-party services** (task 74): `NetsPaymentSettings__BaseUrl`
  on the front door's Nets Easy fake (`http://local.altinn.cloud:8000/localtest/api/nets/`) and
  `NetsPaymentSettings__SecretApiKey`, a placeholder the fake accepts (`localtest-nets-fake-key`), to every app, v8
  and v9 alike, as **environment variables** (also for a v9 app: they are the app's own third-party settings, not the
  platform's runtime configuration; studioctl's `stackFakes`, Aspire's `AppEnvironment.StackFakes`). An environment
  variable wins over every appsettings file (app-lib 9's `configurationOrder` too), so an app whose own
  `appsettings.json` names Nets' test or production API, and some real apps' do, cannot reach Nets from the stack, and
  the key in its settings is never sent; the shell's value, or a v9 app's runtime-directory `app-secrets/secrets.json`
  (which ranks above environment variables), still wins. Every app gets them, not only one with a payment task, so
  the safety does not depend on finding the app's Nets settings; for an app without payments the section only
  registers app-lib's Nets processor, which nothing selects. No terms URL is given: the app's own stays;
- against localtest-v2 only, the links. With the `arbeidsflate` group up:
  `PlatformFrontendSettings__ArbeidsflateInboxUrl` (`http://af.local.altinn.cloud:8000/`), `…DialogUrl`
  (`…/inbox/{dialogId}`), `…ProfileUrl` (`…/profile`) and `…PartiesUrl` (`…/profile/parties`). Without it (minimal mode
  included): `PlatformFrontendSettings__ArbeidsflateInboxUrl` only, on the front door's Home
  (`http://local.altinn.cloud:8000/`). With or without it: `PlatformFrontendSettings__LogoutUrl` on the platform's
  logout (`http://local.altinn.cloud:8000/authentication/api/v1/logout`, production Authentication or minimal mode's
  emulation), which signs the user out and lands on Home. With the `access-management` group up (task 68):
  `PlatformFrontendSettings__AccessManagementChangeAndRedirectUrl`
  (`http://am.ui.local.altinn.cloud:8000/accessmanagement/api/v1/reportee/changeandredirect?partyId={partyId}&goTo={goTo}`,
  the GUI's party switch, which the frontend puts in front of the inbox link when it has a party) and
  `…AccessManagementUrl` (`…/accessmanagement/ui`); without it both stay unset.

**Apps and the platform proxy** (task 71). A v9 app (altinn-studio#22656 and later) sends no platform access token,
so against this stack's production Register and Profile its nine `PlatformSettings__Api*Endpoint`s (the ones a runtime
cluster points at its platform proxy) go to its route on the front door, and so do a v8 app's (in its environment; it
still signs its own token, which the proxy replaces; `ApiPdf2Endpoint` stays on pdf3's host),
`{{origin}}/platform-proxy/<org>/<app>/<api>/api/v1/`, whenever it runs against localtest-v2, in full and minimal mode
(the owner, 2026-12-25: "Make it default once the image is pinned, and remove the fallback code"). One function decides
it, `platformAPIBase` in studioctl's `env.go` (`AppEnvironment.PlatformApiBase` in Aspire). The proxy is in the default group, and minimal mode's front
door answers the route itself, so neither runner asks whether the proxy runs. **A stack serves one service owner**, as a
runtime cluster does (the owner, 2026-12-26: "Go with one configurable org per stack, default ttd"): `env up
--service-owner <org>` or `ServiceOwner` (default the manifest's `public.serviceOwner`, `ttd`) fills `{{serviceOwner}}`
for the proxy and the front door; `studioctl run`/`app env` and `AddAltinnApp` refuse an app of another org with the
command or option for its org, and the front door's proxy route answers such an app with the same message (in both
modes). The token carries the app's real org, which Events, Access Management and Notifications read
([`components/platform-proxy/README.md`](components/platform-proxy/README.md)).

**v8 compatibility.** The runtime is the same for v8 and v9 apps (goal 3). Code that exists only so that app-lib 8 apps
work carries the comment `v8 compatibility: <what and why>` (`// v8 compatibility:` in Go and C#), so that
`git grep -n "v8 compatibility:"` finds every site when v8 support goes. Today that is: `AccessTokenSettings__*` (the
shared certificate app-lib 8 signs its own platform access token with; its AccessTokenClient 1.1.5 appends `KeysFolder`
to the parent of its working directory, so the runner computes a traversal from the physical app root);
`AppSettings__RuntimeSecretsDirectory` (where app-lib 8 reads its Maskinporten client);
`AppSettings__UseOpenTelemetry` and `AppSettings__UseOpenTelemetryCollector` for a v8 app beside a receiver (studioctl's
`addOTLPDefaults`, Aspire's `AppEnvironment.Build`).

The Arbeidsflate links are read only by the monorepo backend (`src/App/backend`, app-lib's `PlatformFrontendSettings`)
and the monorepo frontend, which shows a platform link only when its URL is configured and never derives one from the
page's host; the Home default keeps "back to inbox" with a target without Arbeidsflate (the frontend's dialog link falls
back to the inbox URL), and the profile and parties links stay hidden. The released app-frontend v4 bundle hard-codes
the start page for a local host, and changing that needs an upstream PR (task 28 in [`../TODO.md`](../TODO.md)).
Without the `access-management` group `AccessManagementChangeAndRedirectUrl` and `AccessManagementUrl` stay unset
(the stack's Access Management API does not serve `reportee/changeandredirect`; the GUI's BFF does), and the all-forms
and help links are always unset.

**The local Maskinporten client** (TODO.md task 67). Against localtest-v2 both runners write into the secrets directory,
before the app starts, the file a developer's client goes in (`maskinporten-settings.json`, the operator's format: the
client wrapped in `MaskinportenSettings`): authority `<public origin>/localtest/api/maskinporten/` (the trailing slash
matters for the discovery document), client id `<org>-localtest`, and an RSA key with every JWK field the app
libraries' converter requires, generated once per app and kept (a later run reuses it and rewrites the file only when
the origin moved); owner-only and atomic. Nothing in it expires and nothing rotates it: rotation is the operator's in a
cluster (its own e2e test covers it) and out of scope locally (the owner, 2026-10-29). A developer's client
(`studioctl app maskinporten set`, or a file of the developer's in the Aspire package's directory) is never
overwritten, and an unreadable file is left alone. The local client is recognised by its id and its authority's path:
`show`, `remove` and `doctor` treat it as no client, `set` replaces it. studioctl writes it on `run` (process and
container) and `app env`; the Aspire package when the app resource starts, once the public port is known. Both
compare the bytes with the shared golden file `internal/appsecrets/testdata/local-maskinporten.golden.json`. The real
`MaskinportenClient` then gets a token from the front door's Maskinporten fake and production Authentication's
`exchange/maskinporten` turns it into an Altinn token for the app's org: the fake gives `<org>-localtest` that service
owner's number from the CDN's list, and Digdir's for `ttd`, which the `<org>-localtest` rule in Authentication (below)
turns into `ttd`. `/Home/GetTestOrgToken` gives the same org ([`localtest/README.md`](localtest/README.md#service-owners)).
The monorepo resolver still takes the `/Home/GetTestOrgToken` short-cut at the default origin until TODO 67b (and app-lib
8 until 67c, which needs a release); at another origin it takes the real client, which now works.

**Which Maskinporten tokens the stack trusts.** Authentication's `exchange/maskinporten` accepts the fake's, test
Maskinporten's and production Maskinporten's tokens: the manifest's
`Localtest__Authentication__MaskinportenWellKnownEndpoints__0..2` on the `authentication` container (the fake at
`{{origin}}/localtest/api/maskinporten/.well-known/oauth-authorization-server`, `https://test.maskinporten.no/…` and
`https://maskinporten.no/…`). The token's `iss` picks the one endpoint whose URL contains it (production's own rule),
and only that endpoint's keys validate it, so a test or production Maskinporten that cannot be reached (offline) fails
only its own tokens. That adds two egress hosts to Authentication's (task 44): `test.maskinporten.no` and
`maskinporten.no`, fetched only when such a token arrives. A real token becomes the organisation the org list
(`altinncdn.no`) names for its `consumer` organisation number, without `test=true` as the apps call it (Digdir's
clients therefore `digdir`); a fake token from a `<org>-localtest` client becomes that org (its number from the fake, Digdir's and so `ttd` as with `test=true` for `ttd`). The other
components that validate Maskinporten tokens themselves (Dialogporten's and Correspondence's Maskinporten schemes) trust
the fake only: see TODO.md section 67.

Then the runner registers the app with the front door (`PUT localtest/api/apps/{org}/{app}` with
`http://host.docker.internal:<port>`, or `http://<org>-<app>:5005` for a container run, from the container's
`altinn.studio/front-door-url` label in discovery): studioctl-server's discovery does it for every app it finds, a
`studioctl run` and an app started from an IDE alike, again when the app restarts or the front door no longer lists it,
and `studioctl run` waits until `GET localtest/api/apps` lists the app as provisioned at that address, in either mode
(a `rejected` provisioning ends the run at once with its errors, the app stopped);
`AddAltinnApp` does it from the app's provisioning health check once the app answers, so the app is healthy only once it is provisioned (a rejection stops the app, shown as failed to start). The provisioning steps are in
[`README.md`](README.md#what-the-app-runner-pushes). Per app are the port, the registration (route and test users), the
secrets directory `apps/<org>/<app>/secrets` and the `provision`/`deprovision` commands; the rest of the environment is
the same for every app, and several apps run against one stack ([Several
apps](aspire/Altinn.App.Aspire/README.md#several-apps)).
