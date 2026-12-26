# storage

Production Altinn Storage (`vendor/`, see `UPSTREAM.md`) on a real Postgres, with Azure Blob replaced by files on a
volume, the file-scan queue replaced by an immediate "clean" verdict, Key Vault switched off. Application metadata
and texts arrive through the production endpoints, pushed by the app runner. The outbox to the Dialogporten adapter runs
as in production and ends in a localtest handler that posts each command to the adapter (see
[Dialogporten outbox](#dialogporten-outbox)).

| Path | What |
| --- | --- |
| `vendor/` | Unmodified upstream copy except four `LOCALTEST` sites, three in `Program.cs` and one in `InstancesController.cs` (`git diff` against the baseline commit shows them); syncing is described in `vendor/UPSTREAM.md` |
| `localtest.build.props` / `.targets` | MSBuild overrides selected by `DirectoryBuildPropsPath` / `DirectoryBuildTargetsPath`: import the vendored `Directory.Build.props` when it is there (not in the image), define `LOCALTEST`, bypass CSharpier, compile `fakes/` into the host |
| `fakes/` | Compiled into the host assembly (its interfaces live there): file blob repository, file-scan client, signing-key provider, DI and configuration composition |
| `postgres-init/10-storage.sh` | Postgres init script: does what upstream's `infra/postgres_init.sql` does (watched in `vendor/UPSTREAM.md`, not copied) with any superuser name: the roles `platform_storage_admin` and `platform_storage`, `storagedb` and its `storage` schema owned by the admin role, the grants, `max_connections` 200; the passwords from the Postgres container's environment |
| `Dockerfile` | Mirrors the upstream `vendor/Dockerfile` (same pinned images, DbTools step, chiseled non-root runtime); each difference is marked `localtest:` (see [Image](#image)) |

## Directive sites in `vendor/`

Three in `src/Storage/Program.cs`, one in
`src/Storage/Controllers/InstancesController.cs`:

1. `SetConfigurationProviders`: `#if !LOCALTEST` around `await ConnectToKeyVaultAndSetApplicationInsights(config)`,
   `#else LocaltestStorageExtensions.AddLocaltestConfiguration(config)`. Runs before any setting is read, so the
   localtest defaults reach the eager reads in `ConfigureServices` (JWT metadata address, connection strings).
2. After `ConfigureWolverine(...)`: `#if LOCALTEST LocaltestStorageExtensions.AddLocaltestStorage(builder) #endif`,
   which replaces registrations after the production ones.
3. `InstancesController.BuildRequestLink`: `#if !LOCALTEST` keeps `https://platform.{Hostname}` as the host of the
   `next` link in paged instance queries; `#else` uses the request's own scheme and host. Apps follow `next` when a
   party has more than one page of instances, and there is no `platform.*` host locally. The `selfLinks.platform`
   values still say `https://platform.local.altinn.cloud/...`: that prefix is hard-coded in the
   `Altinn.Platform.Storage.Interface` package and nothing follows those links.
4. Service discovery (task 25): a pure `#if LOCALTEST` addition right after `WebApplication.CreateBuilder` calls
   `LocaltestServiceDiscovery.AddLocaltestServiceDiscovery` (`fakes/ServiceDiscovery/`, a copy of `../shared/fakes/`), so
   factory clients resolve `http://<service>/` from `services__<service>__http__0`, without pass-through: a
   name without an entry fails at once, a real host (a dot, an IP, `localhost`) is used as it is ([`planned-components/service-discovery.md`](../../../planned-components/service-discovery.md)).

**Service names (task 40):** the PDP, the Register and the Dialogporten adapter are called as
`http://authorization/authorization/api/v1/`, `http://register/register/api/v1/` and
`http://dialogporten-adapter/storage/dialogporten/` (fakes' defaults); `GeneralSettings__PlatformEndpoint` stays the
public origin (the self links' host, the JwtCookie metadata). In minimal mode the first two resolve to the front door's
emulation (`http://localtest:8080`), and the adapter has no address, which the outbox client treats as "not running".

Nothing else in the host is hard-wired to Azure: Postgres and Yuniql run as in production, Wolverine uses local
queues in `Development`, Application Insights is never wired (it needs a connection string from Key Vault); OTLP replaces it, see "Telemetry (OTLP)".

## Fakes (`fakes/`, namespace `Altinn.Platform.Storage.Localtest`)

| Replaces | With |
| --- | --- |
| `IBlobRepository` (Azure Blob) | `FileBlobRepository`: `{BlobRootPath}/{org}/{blobStoragePath}` (`{org}-NN` when a storage account number is given), the Azure container layout. Retained blob versions (altinn-storage#1125) are already distinct paths (`…/data-elements/{blobVersionId}` vs legacy `…/data/{dataGuid}`), so no suffix scheme is needed. Correspondence's `FileStorageRepository` follows the same file-backed pattern (`../correspondence/README.md`) |
| `IFileScanQueueClient` (Azure Queue) | `LocaltestFileScanQueueClient`: runs the production `IDataRepository.UpdateFileScanStatus(…, Clean)` at once. Upload responses still say `Pending` (as in production); every later read says `Clean`. The update does not bump the instance version |
| Azure Service Bus queue `altinn.dialogportenadapter.webapi` (the outbox's destination outside `Development`) | `Dialogporten/LocaltestDialogportenSyncHandler`, a Wolverine handler on the `Development` local queue, and `LocaltestDialogportenAdapterClient`, which posts the command to the adapter's anonymous `api/localtest/enqueue` (see [Dialogporten outbox](#dialogporten-outbox)) |
| `IBlobRepository.GetReadUrl` (a SAS URL for the file scanner, altinn-storage#1208) | A `file://` URI of the blob file. Nothing asks for it here: the file scan is marked clean at once, so the scanner's `filescantarget` endpoint never sees a pending blob |
| `IPublicSigningKeyProvider` (Key Vault, throws without a URI) | `LocaltestPublicSigningKeyProvider`: returns the shared test certificate (`AccessTokenSettings:AccessTokenSigningCertificateFullPath`, see `../../certs/README.md`) for every issuer, so the production `AccessTokenHandler` validates incoming platform access tokens for real. The production `AccessTokenGenerator` signs outgoing ones (to Register) with the same certificate |

### Application metadata and texts

Production repositories on Postgres, nothing else. The app runner (`../../run-app.sh`) pushes
`App/config/applicationmetadata.json` with `POST storage/api/v1/applications?appId={org}/{app}` (`PUT
applications/{org}/{app}` when it exists) and each `App/config/texts/resource.{lang}.json` with
`POST applications/{org}/{app}/texts` (`PUT …/texts/{lang}`), exactly what Designer does on deploy. A service-owner
token is not enough: the production `ClaimAccessHandler` requires `urn:altinn:app=studio.designer`, which the Studio
token (`/Home/GetTestStudioToken` on the localtest app, Designer's own credential exchanged by production Authentication) carries. Storage never
asks the app for anything, and an app that was not pushed is unknown to it (`404` on `GET applications/{org}/{app}`).

No seeding of `storage.applications` is needed for instances: no instance or data SQL joins that table (checked
`Repository/Pg*.cs` and `Migration/FunctionsAndProcedures`; only `texts` and `a2xsls` reference it).

## Configuration

`GeneralSettings:PlatformEndpoint` (default `http://local.altinn.cloud:8000/`) is the base for the defaults below.
They are inserted just below the environment variables, so they override the vendored `appsettings.json`
(localhost ports, at22) while `GeneralSettings__…`, `PlatformSettings__…` etc. still win:

| Key | Default |
| --- | --- |
| `GeneralSettings:OpenIdWellKnownEndpoint` | `{platform}authentication/api/v1/openid/` |
| `PlatformSettings:ApiAuthorizationEndpoint` | `http://authorization/authorization/api/v1/` |
| `RegisterServiceSettings:ApiRegisterEndpoint` | `http://register/register/api/v1/` |
| `GeneralSettings:Hostname` | host of the platform URL (self links become `https://platform.{host}/…`, unchanged production format) |
| `GeneralSettings:OndemandEndpoint`, `PdfGeneratorEndpoint` | `http://storage/storage/api/v1/`, `{platform}pdf/` (A2 only) |
| `GeneralSettings:AppMetadata/TextResource/AppTitleCacheLifeTimeInSeconds` | 30 (production 300/3600/3600) |
| `Localtest:Storage:BlobRootPath` | `/data/blobs` |
| `WolverineSettings:EnableSending` | `true` (upstream's `appsettings.json` has `false`; production turns it on): the outbox runs in every stack |
| `WolverineSettings:LowPriorityDelaySecs` / `HighPriorityDelaySecs` | 2 / 0 (production 60 / 5); `UrgentPriorityDelaySecs` stays 0 |
| `WolverineSettings:EnableA2Migration` | `false` (A2 endpoints are disabled) |
| `Localtest:Storage:DialogportenAdapterEndpoint` | `http://dialogporten-adapter/storage/dialogporten/`, the adapter by service name under its public prefix |
| `Logging:LogLevel:Altinn.Platform.Storage.Localtest.Dialogporten` | `Information` (the host logs at `Warning`), for the one line per command |

Forced (cannot differ without Azure): `kvSetting:SecretUri` empty,
`GeneralSettings:DisableA2Endpoints=true` (SBL bridge clients are no-ops). Platform access tokens are verified against the
shared test certificate (`AccessTokenSettings:AccessTokenSigningCertificateFullPath`, mounted from `../../certs`).
`ASPNETCORE_ENVIRONMENT=Development` (set by the Dockerfile) is required: Wolverine uses local queues only in
Development, and JWT metadata over plain http is allowed only there. Postgres connection strings come from the
environment (`PostgreSqlSettings__AdminConnectionString` / `__ConnectionString`, `{0}` is replaced by
`PostgreSqlSettings__StorageDbAdminPwd` / `__StorageDbPwd`, which the manifest sets from the runner's password file;
upstream's appsettings have `Password` for both, used only when nothing overrides them).

## Dialogporten outbox

Production Storage writes an outbox row in the same transaction as every instance mutation that has instance events
(`PgInstanceMutationRepository`), and `OutboxService` publishes the due rows as `SyncInstanceToDialogportenCommand`
(message identity `Altinn.DialogportenAdapter.SyncInstanceCommand`) and deletes them. Outside `Development` Wolverine
sends the command to the adapter's Azure Service Bus queue; in `Development`, which the container runs as, it routes it
to an in-process sequential local queue named after the message namespace. All of that is vendored code, unchanged; there
is no directive site for it.

The localtest part is in `fakes/Dialogporten/`: `LocaltestDialogportenSyncHandler` (a public `*Handler` class with a
static `Handle`, which Wolverine discovers in the host assembly) takes the command off the local queue and
`LocaltestDialogportenAdapterClient` posts `{ appId, partyId, instanceId, instanceCreatedAt, isMigration }` to
`{DialogportenAdapterEndpoint}api/localtest/enqueue`, anonymous, by the adapter's service name. The adapter puts it on its own
queue, where its production handler and retry policies take over (`../dialogporten-adapter/README.md`).

Storage always sends, whether or not the adapter runs; nothing in its configuration depends on the `dialogporten` group.
When the group is off, `dialogporten-adapter` has no `services__` address and the resolver fails before any
connection (`LocaltestServiceDiscovery.NoAddress`); a refused connection, 404, 502, 503 and 504 count the same: one line at
Information, `Dialogporten sync of instance {partyId}/{guid} dropped: the Dialogporten adapter is not running ...`, and
the command is dropped. Nothing is retried and the handler never throws, so Wolverine never retries either. Any other
non-success answer is a warning, also dropped. An instance changed while the adapter was down is synced by its next
change or by hand with the adapter's `syncDialog/simple` endpoint. The adapter's own write-back (`PUT .../datavalues` with
`dialog.id`) produces no instance event and so no outbox row.

## Postgres

One shared Postgres, the stack's `localtest-postgres` image (`../../postgres/Dockerfile`, `postgres:18.3`).
`postgres-init/10-storage.sh` (copied into `/docker-entrypoint-initdb.d` by that image) creates the `storagedb` database,
the `storage` schema and the roles `platform_storage_admin` / `platform_storage`, independent of `POSTGRES_USER`, as
upstream's `infra/postgres_init.sql` does (localtest sets up its own users and databases, so that file is watched, not
run). The roles' passwords come from the Postgres container's environment (`PLATFORM_STORAGE_ADMIN_PASSWORD`,
`PLATFORM_STORAGE_PASSWORD`), and Storage gets the same values as `PostgreSqlSettings__StorageDbAdminPwd` /
`__StorageDbPwd`, both from the runner's password file, named in the manifest (`{{password:<role>}}`); the script fails
when one is missing. Postgres runs init scripts on an empty
volume only. Storage
runs the production Yuniql migrations (`Migration/v0.00` … `v0.40`; `v0.40` came with the sync to `9c257e5`, altinn-storage#1251's lookup function) itself at startup with the admin connection; a
fresh database is migrated in about a second.

## In the stack

The runtime (studioctl's `localtest-v2`, or the Aspire package) runs Storage on port 5010 (no host port) with the Postgres connection strings (the `localtest-postgres` image
creates `storagedb` and its roles with `postgres-init/10-storage.sh`) and their passwords,
`GeneralSettings__PlatformEndpoint`, the shared certificate at `/certs`
(`AccessTokenSettings__AccessTokenSigningCertificateFullPath`) and a blob volume at `/data/blobs`. Storage reaches the
PDP and the Register by service name, and the OpenID metadata through `local.altinn.cloud:8000`, the front door (the
localtest container), which routes `/storage/` to Storage by `services__storage__http__0` without stripping the prefix (Storage's
routes start with `/storage/api/v1/`); see [`../../CONVENTIONS.md`](../../CONVENTIONS.md). To run a change made here:
`cd localtest/components/storage && studioctl env up -r localtest-v2 --dev-storage`.

## Image

The `Dockerfile` follows the upstream one line for line, so the image is what production runs apart from the lines
marked `localtest:`:

- Same pinned `sdk:11.0.101-resolute` and `aspnet:11.0.1-resolute-chiseled-extra` images (digests in both files), the same DbTools build (it
  regenerates the latest migration's `01-functions-and-procedures.sql` during publish) and the `Migration/` copy from
  the build stage, `USER $APP_UID` (1654).
- `localtest:` the sources keep the component layout under `/src` (the overrides need `vendor/` next to them),
  `fakes/` and the overrides are copied in, and the two `DirectoryBuildPropsPath` / `DirectoryBuildTargetsPath`
  variables are set. Like upstream, the vendored root `Directory.Build.props` (CSharpier, CI warnings-as-errors) is
  not in the build context.
- `localtest:` `/data/blobs` owned by uid 1654 as a volume, and the environment production gets from its deployment
  (`ASPNETCORE_ENVIRONMENT=Development`, `ASPNETCORE_URLS=http://+:5010`, the blob root).
- No `HEALTHCHECK`: `podman build` produces OCI images, which have no healthcheck field, so podman drops the
  instruction with a warning. The `HEALTHCHECK` lines in the other components' Dockerfiles have no effect for the same
  reason. A check here would also have to be exec form (`CMD ["program", …]`), because the chiseled image has no shell,
  `wget` or `curl`. The runtimes check `/health` over HTTP from inside the stack's network instead (a probe container under
  studioctl, an `exec` in the Postgres container under Aspire).
- Npgsql logs `libgssapi_krb5.so.2: cannot open shared object file` at startup: the chiseled image has no Kerberos
  library, as in production, and nothing uses it.

## Telemetry (OTLP)

The stack's rule (task 53): traces, metrics and logs go over OTLP exactly when `OTEL_EXPORTER_OTLP_ENDPOINT` is set. Upstream Storage does this itself since altinn-storage#1175 (`services.AddOpenTelemetry().UseOtlpExporter()` when the variable is set, `Program.cs`), so there is no directive site for it any more: a second `UseOtlpExporter()` from the old `#else` would throw at start, and the OTLP package comes with the vendored csproj. What the old site added and upstream does not: the environment detector after the host's own resource (so `OTEL_SERVICE_NAME` wins) and the `System.Net.Http.HttpClient.Otlp` log category at Warning. Not checked against the monitoring group after the 2026-12-02 sync.

`dotnet build -c Release` of the host with the overrides: 0 errors, no new warnings (2026-10-26). The host needs Postgres to start, so it was not run. Verified on the stack (2026-10-26, task 53's stack proof, images `sha-609c646`, `studioctl env up -r localtest-v2 --with everything`): the root `../../smoke-test.sh` passed with its OTLP check, and the stack's run left 1285 spans, 893 metric series and 24 log records under `service.name` `storage`. Without the monitoring group the container has no `OTEL_*` variable and its log no exporter line. A 150 s capture of SYNs and UDP in its network namespace during the smoke tests showed no lookup of `otel-collector` and nothing to 4317 or 4318.

## Verified

Storage is checked by the root `../../smoke-test.sh` through the front door, and for the outbox by
`../dialogporten-adapter/smoke-test.sh` (with `--off` for the default stack).

The image (`podman build -t localtest-storage:dev .`) starts against a Postgres container on a podman network,
migrates and answers `/health` 200 in about 3 s.

The image built from upstream `9e72a9f1` (2026-10-19) passes the root `../../smoke-test.sh` (real PDP
decisions, instance create, process start and end by the app, upload, read-back, file scan `Clean`, denial, service-owner
listing) with a fresh Postgres and blob volume; blobs are written as uid 1654. The full app-lib lifecycle runs in the
Cypress suite, see `../../README.md`.

The image built from upstream `d8a1b591` (2026-12-02) passes the root smoke test (29, OTLP skipped), the authorization
(38), resource registry (43) and events (27) smoke tests, and the Dialogporten adapter's `--off` check (7).

The image built from upstream `9c257e5` (2026-12-10, `--dev-storage`, 2026-12-26) migrates to `v0.40` and passes the
root smoke test (29, OTLP skipped), events (37), platform proxy (22), the adapter's `--off` check (7) and authorization
(38 and one FAIL: #1254's new `process/authinfo` 404 text, since taken into the suite's provoked errors). It answers
app-lib 9's replay lookup (an empty mutation under `Idempotency-Key`) with 204, the replay or 412 instead of 400, and a
v9 app's PDF service task completes once pdf3 is back after failed attempts (TODO.md task 73).

`scope-check-test.sh` is a manual test of Storage's authorization answers (altinn-storage#1226: ProblemDetails with a
`traceId`, `instance_event_instance_mismatch`, 503 `authorization_unavailable`) and the API scope check
(altinn-storage#1235): tokens with built-in, app-defined (an app `ttd/scopeapp` pushed with `apiScopes`), sync adapter
and missing scopes on read and write endpoints, and the Storage log lines of the check. It prints one line per request
and asserts nothing; run it against two builds and compare. Results of 2026-12-02, each build with `--dev-storage`:

- Before #1226 (`ed22e4f`) against `d8a1b591`: the same status codes, except an instance event naming another instance
  (201 before, 400 after); the refusals became ProblemDetails. With the PDP stopped, before: 403 for reads, creation
  and service owners, 500 (a `NullReferenceException`) for a user's list; after: 503 `authorization_unavailable` for all.
- #1235 at `6e7e5f15` in Observe (the upstream default) against `d8a1b591`: the same status codes everywhere; a
  missing instance on `GET instances/{id}` answers a `instance_not_found` problem instead of a JSON string. Each
  missing scope is logged once (`API scope check missing_builtin|missing_app|missing_syncadapter in mode Observe ...`).
- #1235 in Enforce: 403 `insufficient_scope` for a write with only the read scope, for a service owner without an
  instance scope, and for every user call to `sbl/instances` (search, get, delete, undelete); the Dialogporten
  adapter's scope list passes everything it calls. A service owner with only an app's own `apiScopes` can read
  and write the app's instances but not list them: `GET instances?appId=` still requires
  `altinn:serviceowner/instances.read`, in every mode.
- `9c257e5` (#1254) against `2db1d2d` (2026-12-26): the same status codes everywhere; a missing instance on
  `GET instances/{id}` (user and sync adapter) answers an `instance_not_found` problem instead of an empty 404.
- Production Authentication's Maskinporten exchange sets `urn:altinn:org` only when a scope contains
  `altinn:serviceowner`, so a token with only an app's own service-owner scopes is neither a service owner nor a
  user to Storage (`caller: unknown`).

Run locally without Docker (Postgres prepared with the init script on 5433; the script takes the roles' passwords from
`PLATFORM_STORAGE_ADMIN_PASSWORD` and `PLATFORM_STORAGE_PASSWORD`, so give Storage the same two values):

```sh
export DirectoryBuildPropsPath=$PWD/localtest.build.props DirectoryBuildTargetsPath=$PWD/localtest.build.targets
dotnet build -c Release vendor/src/Storage
cd vendor/src/Storage   # Yuniql reads ./Migration relative to the working directory
ASPNETCORE_ENVIRONMENT=Development ASPNETCORE_URLS=http://127.0.0.1:5010 \
  PostgreSqlSettings__AdminConnectionString='Host=127.0.0.1;Port=5433;Username=platform_storage_admin;Password={0};Database=storagedb' \
  PostgreSqlSettings__ConnectionString='Host=127.0.0.1;Port=5433;Username=platform_storage;Password={0};Database=storagedb' \
  PostgreSqlSettings__StorageDbAdminPwd="$PLATFORM_STORAGE_ADMIN_PASSWORD" PostgreSqlSettings__StorageDbPwd="$PLATFORM_STORAGE_PASSWORD" \
  Localtest__Storage__BlobRootPath=/tmp/storage-blobs \
  dotnet bin/Release/net11.0/Altinn.Platform.Storage.dll
```
