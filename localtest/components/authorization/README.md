# authorization

Production Altinn Authorization, the PDP (`vendor/`, see `UPSTREAM.md`), answering `authorization/api/v1/decision`,
`parties` and `roles` for apps. Azure Blob policies (a file store shared with Access Management) and Key Vault are
replaced by fakes, the OED PIP by a directive that answers empty, and the audit log is off (the production queue client
is never called); Register, Profile (`internal/user`, answered by the profile
component, production Profile), Storage, Access Management (roles, access packages, delegations, authorized parties) and the Resource
Registry (resources, resource policies such as `altinn_keyrole_access`, access lists) stay production HTTP calls to the
other localtest components.

| Path | What |
| --- | --- |
| `vendor/` | Unmodified upstream copy (PDP host, `src/libs/Altinn.Authorization.Api.Contracts`, `src/pkgs` ABAC and PEP) except five directive blocks: three in `Program.cs`, one each in `OedRoleAssignmentWrapper.cs` and `PolicyRetrievalPoint.cs` (below) |
| `localtest.build.props` / `.targets` | MSBuild overrides selected by `DirectoryBuildPropsPath` / `DirectoryBuildTargetsPath`: define `LOCALTEST` for the vendored projects, relax the documentation rules, compile `fakes/` into the host |
| `fakes/` | Compiled into the host assembly (its interfaces live there): policy store, token handling, a localtest decision helper, DI composition, OpenTelemetry (`LocaltestAuthorizationTelemetry.cs`) |
| `smoke-test.sh` | Checks decisions, policy pushes and authorized parties against the running stack (see below) |
| `Dockerfile` | Mirrors the upstream `vendor/src/apps/Altinn.Authorization/Dockerfile` (pinned Alpine images, tzdata and krb5-libs, non-root `dotnet`); each difference is marked `localtest:`. Listens on 5070 |

## Directive sites

Service discovery (task 25): a pure `#if LOCALTEST` addition (the package comes transitively from `Altinn.Authorization.ServiceDefaults`) right after `WebApplication.CreateBuilder` calls
`LocaltestServiceDiscovery.AddLocaltestServiceDiscovery` (`fakes/ServiceDiscovery/`, a copy of `../shared/fakes/`), so
factory clients resolve `http://<service>/` from `services__<service>__http__0`; since task 40 without pass-through: a
name without an entry fails at once, a real host (a dot, an IP, `localhost`) is used as it is ([`planned-components/service-discovery.md`](../../../planned-components/service-discovery.md)).

**Service names (task 40):** the Register, Storage, the Resource Registry, Access Management and Profile are called as
`http://<service>/<prefix>/…` (fakes' defaults), and the fake's `localtest/decision` calls the production endpoint as
`http://authorization/authorization/api/v1/decision`; `Localtest__Authorization__PlatformEndpoint` stays the public
origin (JwtCookie metadata, SBL links).

The other, a pure addition in `vendor/src/apps/Altinn.Authorization/src/Altinn.Authorization/Program.cs`, right after
`ConfigureServices(builder.Services, builder.Configuration)`:

```csharp
#if LOCALTEST
Altinn.Platform.Authorization.Localtest.LocaltestAuthorizationExtensions.AddLocaltestAuthorization(builder);
#endif
```

Placed after the production registrations so `RemoveAll` + add replaces them (they use plain `AddSingleton`, so
registering earlier would lose). The configuration it adds is still seen, because the production services bind
`GeneralSettings`, `PlatformSettings` and feature flags lazily through `IOptions`. The three eager reads inside
`ConfigureServices` are covered: the JWT cookie metadata address is re-applied with a `Configure<JwtCookieOptions>`
(runs before the scheme's post-configure builds the metadata manager), the OED Maskinporten client is never called
(a directive answers OED empty, below), and the access token generator chosen by environment is replaced. Key Vault and the Application
Insights logging provider are skipped by production code because `kvSetting` is empty.

The third (task 53), a `#if !LOCALTEST` / `#else` in `ConfigureServices` around production's Application Insights block
(`AddApplicationInsightsTelemetry` with its two telemetry processors and initializer, and the metrics-only Azure Monitor
pipeline), which never ran here since the connection string comes only from Key Vault:

```csharp
#if !LOCALTEST
    if (!string.IsNullOrEmpty(applicationInsightsConnectionString)) { ... }
#else
    Altinn.Platform.Authorization.Localtest.LocaltestAuthorizationTelemetry.AddLocaltestTelemetry(services, config);
#endif
```

Two small additions in place of fakes (task 63, the user's rule of 2026-10-29: a fake that a 3-4 line directive can
replace becomes the directive):

- `Services/Implementation/OedRoleAssignmentWrapper.cs`, first thing in `GetOedRoleAssignments`: `return [];`. No
  digitalt dødsbo role assignments locally; production asks the OED API through Maskinporten. Replaced
  `NoOedRoleAssignments`.
- `Services/Implementation/PolicyRetrievalPoint.cs`, `GetPolicyAsync(org, app)`: `_memoryCache.Remove(policyPath)`
  before the read, so the file store is read for every decision and a policy the app runner pushes applies to the next
  one (production: after the cache timeout, at least a minute). Replaced `LocaltestPolicyRetrievalPoint`.

The audit queue needs neither: `FeatureManagement:AuditLog` is forced off, so the production `EventsQueueClient` is
registered but never called (the no-op `NoopEventsQueueClient` was deleted in task 63).

## Telemetry (task 53)

The stack's rule: traces, metrics and logs over OTLP exactly when `OTEL_EXPORTER_OTLP_ENDPOINT` is set, with
`OTEL_EXPORTER_OTLP_PROTOCOL` and `OTEL_SERVICE_NAME`; nothing otherwise. The PDP host has no OpenTelemetry pipeline of
its own (production sends traces and logs through the classic Application Insights SDK), so
`fakes/LocaltestAuthorizationTelemetry.cs` builds one when the variable is set, from the 1.15.x packages
`Altinn.Authorization.ServiceDefaults` 5.5.0 brings in transitively (no package reference added):

- traces: ASP.NET Core (no spans for `/health`, as production's `HealthTelemetryFilter`) and HttpClient;
- metrics: ASP.NET Core, HttpClient and production's `DecisionTelemetry` meter (`Program.cs` registers it on whatever
  meter provider exists);
- logs: the OpenTelemetry logger provider, after production's `ClearProviders()` and console setup, so the console
  stays and the `Microsoft`/`System` filters apply to both;
- `service.name` `platform-authorization` (the role name production's `CustomTelemetryInitializer` sets), which
  `OTEL_SERVICE_NAME` overrides; then `UseOtlpExporter()` with the environment detector after that resource and the `System.Net.Http.HttpClient.Otlp` log category at Warning (inlined in task 63; a copy of `../shared/fakes/Otlp/` before).

Not carried over: `IdentityTelemetryFilter`'s user, party and organisation properties on request telemetry.

Verified 2026-10-26 without the stack (the host run as a process with `ASPNETCORE_ENVIRONMENT=Development`, a fake
OTLP/HTTP collector on a loopback port): with the variable and `http/protobuf`, `/v1/traces` (the API request, no
`/health` span), `/v1/metrics` and `/v1/logs` arrive with `service.name` `platform-authorization`, or `authorization`
with `OTEL_SERVICE_NAME=authorization`; without the variable nothing reaches the collector or the SDK defaults
(4317, 4318) and the log has no export errors. Verified on the stack (2026-10-26, task 53's stack proof, images `sha-609c646`, `studioctl env up -r localtest-v2 --with everything`): `smoke-test.sh` passed with its OTLP check, and the stack's run left 267 spans, 868 metric series and 84 log records under `service.name` `authorization`. Without the monitoring group the container has no `OTEL_*` variable and its log no exporter line.

## Fakes

| Production | Localtest (`fakes/`) |
| --- | --- |
| `IPolicyRepository` (Azure Blob `metadata`, `delegationpolicies`) | `LocaltestPolicyRepository`: the file store shared with Access Management (`Localtest:Authorization:PolicyStorePath`, the `policy-store` volume), laid out as the containers: `metadata/{org}/{app}/policy.xml` written by the production `POST authorization/api/v1/policies` (the runner pushes it, placeholders already replaced as Designer does) and `delegationpolicies/{path}` with versions under `{path}.versions/{versionId}`, written by Access Management and read here by the version it recorded. Nothing is fetched from apps and no placeholders are replaced |
| `IPolicyRetrievalPoint` | Production `PolicyRetrievalPoint`; a directive drops its minutes-long cache entry for the app policy before each read, and the store reads the file every time, so a pushed policy applies to the next decision |
| `IOedRoleAssignmentWrapper` | Production `OedRoleAssignmentWrapper`; a directive answers empty |
| `IEventsQueueClient` (audit queue) | Production `EventsQueueClient`, never called: `FeatureManagement:AuditLog` forced off |
| `IPublicSigningKeyProvider` (Key Vault certificates) | `LocaltestPublicSigningKeyProvider`: the shared test certificate (`AccessTokenSettings:AccessTokenSigningCertificateFullPath`, see `../../certs/README.md`) for every issuer. The production `AccessTokenGenerator` and `AccessTokenHandler` run unchanged: outgoing platform access tokens (to Register) are signed with it, incoming ones validated against it |
| (none) | `GET authorization/api/localtest/decision?userId&partyId&org&app&action[&instanceId&task&authenticationLevel]`, anonymous: builds the request an app's PEP sends and posts it to the production `decision` endpoint |
| (none) | `POST authorization/api/localtest/refresh`, anonymous: drops every production PDP cache entry (profiles, parties, roles and packages, delegation changes) |

Kept production: `ContextHandler`, `DelegationContextHandler`, `DecisionController`, `PartiesController`, the ABAC
engine, `RegisterService` (Register v1 `parties/partylist`, `partylistbyuuid`, `lookup`, served by the register
component), `ProfileWrapper` (Profile `internal/user`, served by the profile component), `InstanceMetadataRepository` (Storage `instances/{id}/process/authinfo`), `AccessManagementWrapper`
(Access Management `policyinformation/roles-and-accesspackages`, `policyinformation/getdelegationchanges`,
`authorizedparties`, `authorizedparty/{partyId}`, served by the access-management component) and `RolesWrapper` (the
Altinn 2 `roles` endpoint over the SBL bridge, which does not exist locally: it answers an empty list, and nothing
locally calls it).

## Authorized parties and role codes

Served by the access-management component, not here: app-lib's `GetPartyList` calls
`accessmanagement/api/v1/enduser/authorizedparties` (the proxy routes all of `/accessmanagement/` there), and this
PDP's `parties` endpoint calls Access Management's internal `authorizedparties` through the production wrapper. See
`../access-management/README.md`.

Access Management sends `urn:altinn:rolecode` values in lower case (`dagl`, `regna`). Every role-code match in the
test apps' policies and the Studio template uses `string-equal-ignore-case`, so upper-case policies (`DAGL`) match.

## What the other components must provide

- Proxy on the platform endpoint: `/authorization/` to this service, `/accessmanagement/` to Access Management (PIP
  and authorized parties), `/register/` (v1 parties and the localtest endpoints), `/profile/` (`internal/user`), `/authentication/api/v1/openid/`
  (JWT validation for `parties`, `roles`), `/storage/api/v1/` (instance authinfo).
- Register: v1 parties for the subject and resource party lookups.
- Profile (the profile component): `internal/user` for the user profile.
- Caching: production PDP caches (user profile, party lookups) last 1 minute, including a "user not found" profile, so
  users and parties added by `PUT register/api/localtest/apps/{org}/{app}` are seen after a minute;
  `POST authorization/api/localtest/refresh` clears them all at once.
- Storage: `GET storage/api/v1/instances/{partyId}/{guid}/process/authinfo` without a user token.
- Access Management: the production PIP and authorized-parties endpoints; its delegation-change lookups are cached here
  for five minutes per subject, party and app (not instance), so drop the caches with `POST
  authorization/api/localtest/refresh` after new instance delegations when a test needs them at once.

## Verified (2026-10-18)

`./smoke-test.sh` against the running stack (30 checks, all ok), user tokens from `GET /Home/GetTestUserToken`,
requests built from the token claims as the PEP does, roles and packages from Access Management:

- Policies pushed with the Studio token (200); a service-owner token is refused (403).
- `ttd/testapp`: Sophie Salt (1337, DAGL on DDG Fitness and its sub-units) Permit for `read`/`instantiate` on 500000, a
  sub-unit and herself (REGNA); NotApplicable on 500005 and 500900. Kari Nordvik (2002, Altinn 2 codes only on 500000)
  NotApplicable.
- An unknown instance and an app without a pushed policy are Indeterminate; a re-pushed policy applies at once.
- `ttd/frontend-test` with the app's own policy: task-scoped `write`/`confirm` Permit, org-only rules NotApplicable for
  users, Ola Nordmann (12345) Permit for himself.
- Authorized parties from Access Management: Sophie's five top-level parties with sub-units, `dagl` on DDG Fitness and
  its sub-units with `includeRoles=true`; 401 without a token; the PDP's `parties?userid=1337` returns the same ids.

Again on 2026-10-21 (task 14, `internal/user` from the profile component): 30 of 30, as recorded in
`../profile/README.md` and `../../README.md`.

Task 69 (2026-11-04, `--dev-register --dev-access-management`, the rest on `sha-2dd18e5`): 36 of 36. The new checks push
`ttd/pkg-lonn` and `ttd/pkg-skattegrunnlag` (the testapp policy with its DAGL/REGNA rules on
`urn:altinn:accesspackage`) and ask with the subject `urn:altinn:systemuser:uuid` of the seed's system user
`d111dbab-…` (holds `regnskapsforer-med-signeringsrettighet` and `lonn` for 500700): Permit for `read` and
`instantiate` on 500700 with `lonn`, NotApplicable for `skattegrunnlag` (not held) and on 500000 (another
organisation); and Sophie Salt Permit on 500000 with `lonn`, which she has from DAGL through Access Management's role
packages, not from the seed.

Task 70 (2026-11-04, `--dev-register --dev-access-management`, the rest on `sha-8bd9479`): 38 of 38. Built-in persons
are no longer DAGL of their own party (the role gave them organisation packages there). Kari (2002) and Ola (12345) are
still permitted on themselves through `regna`; Ola's own party lists `regna` and `priv` and not `dagl` in
`authorizedparties`, carries only citizen packages (`innbygger-*`, from `priv`) and no `lonn`, and the PDP answers
NotApplicable for him on `ttd/pkg-lonn` on 512345 (both new checks).

The "store:" listing (`podman exec`) and the closing check on the log (`podman logs` since the start of the run) find the
container through [`../../smoke/lib/containers.sh`](../../smoke/lib/containers.sh) (studioctl's `localtest-v2-authorization`
or the Aspire package's `authorization-<hash>`; `CONTAINER=` overrides it). The log check is the 31st check: it
expects no `fail:`/`crit:` entry other than the three the run provokes itself (the unknown instance's 404, logged
twice, and the app without a policy) and prints the first ones when there are. Without podman or the container both
say "skipped" and do not fail the run (changed 2026-10-21, task 12; the compose-era name made them show nothing and 0
before). 31 of 31 on 2026-10-21 (pin `sha-735e5d2`, `--with everything`). The full log: `studioctl env logs -r localtest-v2 --component authorization`.

## Run a changed component

The stack runs through studioctl's `localtest-v2` runtime (see `../../README.md`), which pulls this component's image
from ghcr. To run a change made here instead, build it from this checkout:

```sh
cd localtest/components/authorization && studioctl env up -r localtest-v2 --dev-authorization
```

`--dev-<container>[=<path>]` builds the image from the Dockerfile at the path or in the directory (default: the current
one). The front door cannot route the component's prefix to an instance running in an IDE; `--dev` rebuilds the image.

In the stack the PDP gets the platform endpoint, the shared certificate at `/certs` and the `policy-store` volume
(`localtest-v2-policy-store` under studioctl) shared with Access Management and the Resource Registry; the front door (the localtest container) routes
`/authorization/` to it ([`../../CONVENTIONS.md`](../../CONVENTIONS.md)).
