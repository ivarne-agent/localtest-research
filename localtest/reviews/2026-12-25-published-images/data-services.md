# Published images of the data services, run with configuration only (2026-12-25)

The question, answered by running: what happens when the localtest-v2 stack runs upstream's **published production
images**, unmodified, with configuration only (environment, mounted files, SQL from outside, neighbour containers)?
Hypotheses: findings M2, M5, M6, M8, M10, M12, M13 and M15 of [`../2026-12-25-goal-alignment.md`](../2026-12-25-goal-alignment.md).

Images, in the order of the brief: Profile (done), Correspondence (run stopped part-way to free the stack lock),
Dialogporten (not run; see the end). Evidence (logs, suite outputs) is in `/home/agent/code/.handover/published-data/`,
outside the repository. The scripts, stand-ins and configuration used are in [`data-services/`](data-services/).

## How it was run

**Architecture.** Every image checked is published for `linux/amd64` only: `altinn-profile` (every tag sampled),
`altinn-correspondence`, `dialogporten-{webapi,graphql,service,migration-bundle,janitor}`, and also the neighbour
`nagyesta/lowkey-vault` in its default variant (its `-ubi10-minimal` variant is multi-arch). This machine is
linux/arm64 and has no `qemu-user-static`/binfmt (`podman run --platform linux/amd64 busybox` fails with
`Exec format error`). The owner has since decided this is not a blocker: adding an arm64 target to the production
builds is acceptable. For upstream it is a small change: Profile's `build-image.yml` and Correspondence's
`publish-image/action.yml` run a plain `docker build`, Dialogporten's `workflow-publish-docker-images.yml` uses
`docker/build-push-action` without `platforms:`; all three publish framework-dependent .NET (no RID), so only the base
image differs per architecture.

**The arm64 stand-in.** Each run below is the published image's `/app`, **byte for byte**, on the arm64 variant of the
**same base image**: the files copied out of the pulled amd64 image (`podman cp`) and mounted read-only at `/app`, with
upstream's entrypoint (`dotnet <host>.dll`), working directory and non-root user. Nothing was rebuilt or patched.

- Verified: the sha256 of every file under the extracted `/app` equals that of a fresh `podman export` of the image
  (Profile: 209 files, tree hash `8113df2c…`; Correspondence: 153 files, `a3dde067…`).
- Base: Profile's Dockerfile pins `aspnet:11.0.1-alpine3.24@sha256:2ed709f1…`; the stand-in runs that same index
  digest, arm64 entry (.NET 11.0.1). Correspondence floats `aspnet:10.0`; its image is Ubuntu 24.04 with .NET 10.0.16,
  and the stand-in runs `aspnet:10.0.16-noble` arm64 (same version and distribution; the per-arch layers cannot be
  digest-matched across architectures).
- What it does not reproduce: the image's own `RUN` results outside `/app` (Profile's `/tmp/logtelemetry` folder,
  Correspondence's `/mnt/storage`, here a tmpfs) and the `EXPOSE`/`ENV` lines, which were re-stated (`ASPNETCORE_URLS`).
- Scripts: [`data-services/run-profile.sh`](data-services/run-profile.sh), [`data-services/run-corr.sh`](data-services/run-corr.sh).

**Route chosen:** by hand, not through the manifest, because it measured fastest: `studioctl` built from this worktree
into an isolated home (`verify-after-sync.md` 3.2), the default stack (plus `--with correspondence`) on the pinned
images, the research container stopped, and the published one started on `localtest-v2_network` under the same
network alias (`profile`, `correspondence`) with `--add-host local.altinn.cloud:<gateway>` as studioctl gives its
containers. Each published image got **its own empty database** (`pubdata_profiledb`, `pubdata_correspondence`, created
and dropped by me in the stack's Postgres with the existing roles) so the newer migrations never touched the shared
volume and the start measured the empty-database path. Main manifest pins are unchanged.

Obstacle classes as in the brief: (a) configuration, (b) small upstream change, (c) neighbour/emulator, (d) the
stack depends on localtest-only API or behaviour in the service, (e) plain http / topology / `ASPNETCORE_ENVIRONMENT`.

## 1. Profile

- Image: `ghcr.io/altinn/altinn-profile:main-b261f94` (upstream `b261f94`, the newest code commit on `main`;
  2026-12-17), index digest `sha256:09df8a9d25e1b65bc441bf0d72af0765a1c30b2bb9135ed225a294188ff32816`, amd64 manifest
  `sha256:f530cf358cfec3c92ded0f3b8786f3e462f512a889d5b82c14af5e0f0844f145`. It contains altinn-profile#1073 (OTLP) and
  #1076 (`MigrateOnStartup`); the vendored copy is `d0cd92d`.
- **How far: serves. 45 of 52** Profile checks on a fresh database (baseline 52), every remaining failure class (d);
  root suite **29 ok, 1 skip** (baseline 29/1). **The app sign-in path works**: `GET profile/api/v1/users/1337` with a
  user token and a platform access token minted by `localtest/certs/mint-platform-access-token.sh ttd testapp` answers
  200 with the person and party.

### Progression

| Run | Configuration | Result |
| --- | --- | --- |
| 0 | nothing | starts in `Production` on **:8080** (`ASPNETCORE_HTTP_PORTS` of the base; `EXPOSE 5030` is not what it listens on); `/health` 200; **every `[Authorize]` endpoint 500** |
| 1 | + DB, `MigrateOnStartup`, Lowkey Vault | 8 migrations applied at start; healthy in 2.0 s; app path **500** (https metadata) |
| 2 | + `ASPNETCORE_ENVIRONMENT=Development` | app path **200**; suite **34/52** |
| 3 | + KRR stand-in, KRR sync on | suite **39/52** (on a database where an earlier run's PATCH left a language) |
| 4 | + brreg stand-in, org sync on, fresh database | suite **45/52** |

### Obstacles

| # | Symptom | Cause | Class | Fix used / needed | Repo counterpart |
| --- | --- | --- | --- | --- | --- |
| P1 | image is amd64 only | `build-image.yml:225` plain `docker build` | (b) | arm64 target in the build (owner: acceptable) | — |
| P2 | listens on 8080, the stack routes to 5030 | base image's `ASPNETCORE_HTTP_PORTS=8080`; upstream's compose sets the URL | (a) | `ASPNETCORE_URLS=http://+:5030` (or route to 8080) | Dockerfile `localtest:` deviation |
| P3 | `System.UriFormatException: Invalid URI: The URI is empty` at `PublicSigningKeyProvider..ctor`, **500 on every authorized endpoint**, also user-token-only ones (the handler is a singleton `IAuthorizationHandler`, resolved for every policy) | `Altinn.Common.AccessToken` 5.1.21 builds a Key Vault `SecretClient` from `kvSetting:SecretUri` in its constructor; no file source exists (altinn-accesstoken#136; #280 open) | (c) | **Lowkey Vault** neighbour (`nagyesta/lowkey-vault:7.4.38-ubi10-minimal`) as upstream Events' Aspire host does (altinn-events#1218): `kvSetting__SecretUri`, `IDENTITY_ENDPOINT`/`IDENTITY_HEADER` (its managed-identity token endpoint), `--LOWKEY_AUTH_RESOURCE=vault.localtest` with the vault reached as `profile.vault.localtest` (the SDK requires the host to end in the challenge resource), a certificate from a local CA trusted through `SSL_CERT_FILE`, and the secrets `{issuer}-access-token-public-cert` (base64 DER of `localtest-accesstoken.cer`) PUT from outside. Worked first time | `fakes/Auth/LocaltestPublicSigningKeyProvider.cs` (and its copies in Storage, Events, Notifications) |
| P3a | an issuer without a secret gets **403** (`skd` token) | production validates per issuer | (d) | the runner/front door must PUT `{org}-access-token-public-cert` for every org that registers an app; the fake accepts every issuer with one certificate (M19) | same fake |
| P4 | Key Vault also becomes a configuration source | `Program.cs` `SetConfigurationProviders` calls `AddAzureKeyVault` when `kvSetting:SecretUri` is set | (a) | harmless: the vault's secrets become keys; nothing else needed | the fake forced `kvSetting:SecretUri` empty |
| P5 | migrations | #1076 | (a) | `PostgreSqlSettings__MigrateOnStartup=true` | `fakes/Startup/LocaltestDatabaseStartup.cs` (migration half) |
| P6 | `IDX20108: The address specified 'http://local.altinn.cloud:8000/authentication/api/v1/openid/.well-known/openid-configuration' is not valid as per HTTPS scheme` on the app path in `Production` | `Program.cs` sets `RequireHttpsMetadata = false` only when `IsDevelopment()`; not bound from configuration | (e) | `ASPNETCORE_ENVIRONMENT=Development` (side effects: Swagger, `ShowPII`, AlwaysOn sampler). Removed by https at the front door (M5) | Dockerfile's `ASPNETCORE_ENVIRONMENT` |
| P7 | service endpoints | upstream's appsettings point at `localhost:<port>` | (a) | full URLs: `http://register:5020/register/api/`, `http://authorization:5070/…`, `http://notifications:5090/…`; **no service discovery needed** (M13 confirmed) | `fakes/ServiceDiscovery/`, `Program.cs` site 3 |
| P8 | `phoneNumber`/`email` null, contact-point lookups empty, `isReserved` false | KRR sync off upstream; KRR is external | (c)+(a) | a **KRR change-log stand-in** ([`krr-standin.py`](data-services/krr-standin.py), ~70 lines, reads the Register's test data) and the production KRR client configured: `ContactAndReservationSettings__ChangesLogEndpoint`, `…__MaskinportenSettings__TokenEndpoint`/`AssertionAudience` = the stack's fake Maskinporten, any RSA JWK. `Altinn.ApiClients.Maskinporten` 10.2.2 is in the image, so the token comes from localtest's Maskinporten with **no code change** (the upstreaming note "I could not confirm it" is now confirmed). +5 checks | `fakes/Krr/` |
| P9 | `POST …/notificationaddresses/mandatory` 500, `HttpIOException: The response ended prematurely` | **with upstream defaults a local Profile posts to brreg's real `https://kof-reception.ppe.brreg.no`** (it went out through this machine's proxy) | (c)+(a) | a **brreg stand-in** ([`brreg-standin.py`](data-services/brreg-standin.py)): `OrganizationNotificationAddressSettings__ChangesLogEndpoint`/`UpdateEndpoint`. The client is a plain `HttpClient` without authentication, so nothing else is needed. Seeded addresses arrive through the production `OrgSyncJob`; a written address shows in the lookup after the next job run (checked: absent at 0 s, present at 70 s). +6 checks | `fakes/Brreg/` |
| P10 | 4 checks call `profile/api/localtest/{sync,status,organizations,users}` | inspection API inside the service | (d) | caller: `components/profile/smoke-test.sh` only (nothing in the stack's runtime) | `fakes/Inspection/` |
| P11 | `language` nn and `doNotPromptForParty` not set for 1337/1001 | settings seed lives in the service | (d) | a provisioning step through Profile's public `PATCH users/current/profilesettings` with each test user's token | `fakes/Seed/`, `fakes/Register/` |
| P12 | "after the organisation sync … in the lookup" fails in the suite | the suite triggers the sync through `POST profile/api/localtest/sync` | (d) | passes when the test waits for the 1-minute job (P9) | `fakes/Startup/LocaltestSync.cs` |

Remaining 7 failures on the fresh database: P10 ×4, P11 ×2, P12 ×1. None is (a), (b) or (e).

Not run: the OTLP span check (no `monitoring` group). Inferred from the code: `UseOtlpExporter()` is in the image, but
`AddService(serviceName: Telemetry.AppName)` names the service `platform-profile`, so the suite's span check, which
expects `profile`, would fail unless the check accepts production's name.

### Configuration that worked

[`data-services/profile.env`](data-services/profile.env) (passwords and the JWK replaced by placeholders; the database
name was the scratch one). As a manifest fragment, beside what the research image's entry already has:

```json
"profile": {
  "registry": "ghcr.io/altinn/altinn-profile", "tag": "main-b261f94", "port": 5030,
  "envs": {
    "ASPNETCORE_URLS": "http://+:5030",
    "ASPNETCORE_ENVIRONMENT": "Development",
    "PostgreSqlSettings__MigrateOnStartup": "true",
    "PostgreSqlSettings__AdminConnectionString": "Host=postgres;Port=5432;Username=platform_profile_admin;Password={0};Database=profiledb",
    "PostgreSqlSettings__ConnectionString": "Host=postgres;Port=5432;Username=platform_profile;Password={0};Database=profiledb",
    "PostgreSqlSettings__ProfileDbAdminPwd": "{{password:platform_profile_admin}}",
    "PostgreSqlSettings__ProfileDbPwd": "{{password:platform_profile}}",
    "kvSetting__SecretUri": "https://profile.vault.localtest:8443/",
    "IDENTITY_ENDPOINT": "http://profile.vault.localtest:8080/metadata/identity/oauth2/token",
    "IDENTITY_HEADER": "lowkey-vault",
    "SSL_CERT_FILE": "<bundle with the local CA>",
    "AccessTokenSettings__AccessTokenSigningCertificateFullPath": "/certs/localtest-accesstoken.pfx",
    "GeneralSettings__OpenIdWellKnownEndpoint": "{{origin}}/authentication/api/v1/openid/",
    "PlatformSettings__ApiAuthorizationEndpoint": "http://authorization:5070/authorization/api/v1/",
    "RegisterSettings__ApiRegisterEndpoint": "http://register:5020/register/api/",
    "NotificationsSettings__ApiNotificationsEndpoint": "http://notifications:5090/notifications/api/",
    "CoreSettings__ProfileCacheLifetimeSeconds": "10",
    "JobSettings__KrrSyncEnabled": "true", "JobSettings__KrrSyncWaitTimeInMinutes": "1",
    "JobSettings__OrgSyncEnabled": "true", "JobSettings__OrgSyncWaitTimeInMinutes": "1",
    "ContactAndReservationSettings__ChangesLogEndpoint": "http://<krr-standin>/rest/v2/krr/hentEndringer",
    "ContactAndReservationSettings__MaskinportenSettings__TokenEndpoint": "{{origin}}/localtest/api/maskinporten/token",
    "ContactAndReservationSettings__MaskinportenSettings__AssertionAudience": "{{origin}}/localtest/api/maskinporten/",
    "ContactAndReservationSettings__MaskinportenSettings__ClientId": "<any>",
    "ContactAndReservationSettings__MaskinportenSettings__EncodedJwk": "<base64 RSA JWK>",
    "OrganizationNotificationAddressSettings__ChangesLogEndpoint": "http://<brreg-standin>/kof-sync",
    "OrganizationNotificationAddressSettings__UpdateEndpoint": "http://<brreg-standin>/kof-reception"
  },
  "dependsOn": ["postgres", "register", "profile-vault"]
}
```

plus the Postgres init script as today (`postgres-init/80-profile.sh`, unchanged), a `profile-vault` container (Lowkey
Vault with the arguments in P3, its certificate, and a one-shot that PUTs the issuers' certificates), and the two
stand-ins (here host processes on the bridge; as containers they belong beside the Register's test data).

### Memory and start-up

| | Start to healthy | Resident (`podman stats`) |
| --- | --- | --- |
| research image (.NET 10.0.13, migrated DB) | 2.3–2.9 s | 88 MB idle after start, 199 MB after the suite |
| published `/app` (.NET 11.0.1) | 1.5–2.0 s **including 8 migrations on an empty DB** | 101 MB after a restart, 162 MB after the suite |
| Lowkey Vault, defaults | ready 2.5 s | 286–292 MB |
| Lowkey Vault, `JAVA_TOOL_OPTIONS="-Xmx64m -Xss512k -XX:+UseSerialGC -XX:MaxMetaspaceSize=96m -XX:TieredStopAtLevel=1"` | ready 2.5 s, app path still 200 | **194 MB** |
| KRR and brreg stand-ins (Python, host processes) | <1 s | ~25 MB each RSS |

The vault costs more memory than Profile itself. One vault can serve every service that validates platform access
tokens (Storage, Events, Notifications, Profile today each carry the fake), so the cost is once per stack, not per
service.

### Verdict for Profile

Shortest path to the unmodified image in the stack: **no upstream change is needed beyond the arm64 build.** Add a
Lowkey Vault container (seeded per issuer by the runner), the KRR and brreg stand-ins as localtest-owned neighbours,
move the C# defaults into the manifest, and move the seed and inspection out (settings through the public API, the
suite waits for the job or reads Postgres). `ASPNETCORE_ENVIRONMENT=Development` stays until the front door speaks
https. That deletes all 987 lines of `fakes/` and the four `Program.cs` sites.

## 2. Correspondence (stopped part-way)

- Image: `ghcr.io/altinn/altinn-correspondence:1.3.0-9c6a97b` (upstream `main` head `9c6a97b`; built 2026-12-14),
  index digest `sha256:ee0511d989054b7cd4b9d368b382a2f4847a89bcf3761fe18afe6bd94f2b3a97`, amd64 manifest
  `sha256:ca9da6a55b3baf6e807f8081970be493e6bfaea43a03f9334a0cd70d444608a4`. Pulls anonymously.
- **How far: serves, with a TLS neighbour.** The suite was stopped at the coordinator's request after the dialog-token
  section: **26 ok, 20 FAIL** at that point (baseline 79 ok, 1 skip, for the whole suite). Not reached: the browser
  download, the scheduled publish and purge, the inspection section, the OTLP check.
- Proven to work through production code: the service-owner API with Altinn tokens, the Resource Registry lookup, the
  PDP refusals, **attachment upload to Azurite and the simulated malware scan to Published**, app-lib's credential's
  calls, and **the dialog created in Dialogporten** (`Successfully created Dialogporten dialog`) through
  `Altinn.ApiClients.Maskinporten` 10.1.0 → the stack's fake Maskinporten → Authentication's exchange.

### Progression

| Run | Configuration | Result |
| --- | --- | --- |
| 1 | Development, DB, Redis, nothing else | healthy 3.0 s (69 migrations on an empty DB), but **every integration on upstream's dev stubs**: an empty `MaskinportenSettings:ClientId` selects `DialogportenDevService`, `AltinnDevNotificationService`, … (`Integrations/DependencyInjection.cs:45`) |
| 2 | + the stack's endpoints, `ClientId` set, Azurite | **every request 500, `/health` included**: `The MetadataAddress or Authority must use HTTPS unless disabled for development` |
| 3 | + `OpenIdWellKnown` over https (TLS neighbour) | still 500 everywhere: the OIDC scheme's Authority derives from `PlatformGatewayUrl` |
| 4 | + `PlatformGatewayUrl` over https (the TLS neighbour forwards everything to the front door) | healthy; attachment upload 502 (`The specified container does not exist`) |
| 5 | + container `attachments` created in Azurite from outside | the partial suite result above |

### Obstacles

| # | Symptom | Cause | Class | Fix used / needed | Repo counterpart |
| --- | --- | --- | --- | --- | --- |
| C1 | amd64 only | `.github/actions/publish-image/action.yml:42` plain `docker build` | (b) | arm64 target | — |
| C2 | migrations, malware scan, storage-account deployment | all three only under `IsDevelopment()` (`Program.cs:71`, `AttachmentHelper.cs:89,270`, `AzureResourceManagerService.cs:88`) | (e)/(b) | `ASPNETCORE_ENVIRONMENT=Development`. Without it: no migrations (needs a migration job or a `MigrateOnStartup`-style switch), no scan result (needs a scan emulator), and an ARM deployment per service owner | Dockerfile `ASPNETCORE_ENVIRONMENT` |
| C3 | **500 on every request including `/health`** while `OpenIdWellKnown` or `PlatformGatewayUrl` is http | the default JwtBearer scheme and the OIDC scheme keep `RequireHttpsMetadata` on in every environment (`Auth/DependencyInjection.cs:35-110`); the OIDC handler is an `IAuthenticationRequestHandler`, so its options are validated on every request | (e) | **https**: an nginx neighbour ([`tls-front.nginx.conf`](data-services/tls-front.nginx.conf), 4 MB) with a local-CA certificate for `platform.localtest`, forwarding to the front door and rewriting only the metadata's `jwks_uri` to https (the issuer must stay the tokens' `iss`). This is M5's https front door in miniature; with it the fake's `RequireHttpsMetadata` `ConfigureAll` is not needed | `fakes/Auth/LocaltestAuthentication.cs` |
| C4 | 500 on `details`, `purge`, content, download, markasread with a dialog token (7 checks) | the Dialogporten scheme's `MetadataAddress = {DialogportenSettings:Issuer}/.well-known/jwks.json` is http and must stay equal to Dialogporten's tokens' `iss` | (e) | only an https issuer in Dialogporten (the whole stack on https, M5) or (b) `RequireHttpsMetadata` from configuration | `fakes/Auth/LocaltestAuthentication.cs`, `LocaltestDialogTokenKeys.cs` |
| C5 | with a client id, tokens would be requested from `test.maskinporten.no` and exchanged at `platform.tt02.altinn.no` | `Altinn.ApiClients.Maskinporten` **10.1.0** in the image hard-codes the hosts; 10.2.0 adds `TokenEndpoint`/`AssertionAudience` | (b) | bump the package (Profile already did; Renovate-sized). Measured anyway by pointing those two names at the TLS neighbour with `--add-host` and a locally trusted certificate (a measurement device, not a proposal): Maskinporten token, exchange and the dialog creation **worked**, and the raw-Maskinporten scheme's hard-coded `test.maskinporten.no` metadata was answered the same way | `fakes/Maskinporten/` |
| C6 | — | the nine platform clients use `AltinnOptions:PlatformGatewayUrl` as APIM | (a) | the front door (behind the TLS neighbour) as the gateway: **no service discovery, no prefix routing** (M13 confirmed) | `fakes/ServiceDiscovery/` incl. `LocaltestPrefixRouting.cs` |
| C7 | upload 502 `The specified container does not exist` | `StorageRepository` creates no `attachments` container (production creates it with the storage account); a connection string containing `AccountName=` would send it to `https://<account>.blob.core.windows.net` with `DefaultAzureCredential` | (c)+(a) | **Azurite** (`mcr.microsoft.com/azure-storage/azurite:3.35.0`, multi-arch, `azurite-blob --loose --skipApiVersionCheck`): `AttachmentStorageOptions__ConnectionString=UseDevelopmentStorage=true;DevelopmentStorageProxyUri=http://azurite`, plus the container created once from outside ([`azurite-mkcontainer.py`](data-services/azurite-mkcontainer.py), Shared Key with the development key). Upload, checksum refusal and Published worked. **52.5 MB** resident | `fakes/Storage/FileStorageRepository.cs` |
| C8 | notification orders refused: `400 … "Recipient.RecipientPerson.EmailSettings.SendingTimePolicy": ["Email only supports send time anytime"]` (3 checks) | **version skew**: the December Correspondence sends a field the stack's October-pinned Notifications rejects | new class: published neighbour vs vendored pin | sync Notifications (116 commits behind) or pin Correspondence to a release of the same period. Every published image will meet this against stale pins (M3) | — |
| C9 | the dialog read by the suite answers 403; its event check and "no dialogToken" follow (4 checks) | **not diagnosed** (the dialog was created; the suite's read of it is refused) | ? | next turn | — |
| C10 | 6 checks use `correspondence/api/localtest/` (inspection, status, blobs, jobs) | inspection API inside the service | (d) | caller: the suite only; could read Postgres and Azurite | `fakes/Inspection/` |
| C11 | KRR lookups | `GeneralSettings:ContactReservationRegistryBaseUrl` | (a), using a (d) API | pointed at the Register's KRR stand-in `register/api/localtest/krr/` (works; the stand-in is localtest's, outside the service) | — |

The 20 failures: C4 ×7, C10 ×6, C8 ×3, C9 ×4.

Configuration: [`data-services/correspondence.env`](data-services/correspondence.env), with the TLS neighbour, Azurite
and the `--add-host` lines of `run-corr.sh`.

### Memory and start-up

| | Start to healthy | Resident |
| --- | --- | --- |
| research image (migrated DB) | 1.1–1.6 s | 83 MB idle, 305 MB after the full suite |
| published `/app` (empty DB, 69 migrations) | 3.0 s | 276 MB after the partial suite |
| Azurite (blob only) | <2 s | **52.5 MB** |
| nginx TLS neighbour | <1 s | 4 MB |

Azurite's cost is small: "no extra container" (`upstreaming/storage.md:116-119`) is not a memory argument at 52 MB.

### Verdict for Correspondence (provisional)

Not configuration only today. Upstream changes needed: the arm64 build and the Maskinporten package bump (C5); and
either https for the whole stack (C3, C4; M5) or `RequireHttpsMetadata` and the Development-only switches (C2) made
configurable. With https in the front door plus Azurite, the rest measured so far is configuration, apart from the
version skew with stale pins (C8) and the undiagnosed dialog read (C9).

## 3. Dialogporten: not run

Pulled and inspected only: `dialogporten-webapi:1.129.4` (index `sha256:caf05541…`) and
`dialogporten-migration-bundle:1.129.4` (index `sha256:4e082542…`), both amd64 only, Ubuntu 24.04, .NET 10.0.16. One
finding without running: the migration bundle is a **native x86-64 executable** (`efbundle`, ELF), so unlike the .NET
hosts it cannot be stood in for on arm64 by mounting it on another base; on this machine Dialogporten's migrations
need the arm64 build (or the research image's own migration step). Upstream's local mode (`docker-compose.yml`) itself
runs the hosts with `ASPNETCORE_ENVIRONMENT=Development`, behind nginx. Remaining: the web API on the stand-in, with the
migrations from the research image's database, in one bounded turn on the stack.

## What the run says about the review's findings

| Finding | Verdict |
| --- | --- |
| M2 (published images exist, unmeasured) | **Confirmed and measured.** Profile's runs with configuration and neighbours to 45/52 with only (d) left; Correspondence serves with one TLS neighbour and Azurite. New: all published images are amd64 only (the owner accepts adding arm64), and published images meet **version skew** against the stack's stale pins (C8) |
| M5 (plain http forces production code off its path) | **Confirmed, and stronger than stated.** In Correspondence http is not a degraded path but a total one: every request, `/health` included, is 500 (C3); a 4 MB TLS neighbour removed it. In Profile, `Development` is needed only for http metadata (P6) |
| M6 (`platform.` host) | Not needed by either service at this depth: one https name (`platform.localtest`) in front of the existing front door sufficed for Correspondence; the self-link and apps-domain sites were not reached |
| M8 (fakes where emulators would do) | **Confirmed.** Lowkey Vault replaced the signing-key fake with no code change (194–292 MB, the largest cost found); Azurite replaced Correspondence's file store (52 MB) with one container-creation step; KRR and brreg are plain HTTP stand-ins. The review's "Azurite path never tried" is now tried: it works, with the container created from outside |
| M10 (local-only API inside services) | **Confirmed as the residue.** Every remaining Profile failure and 6 of Correspondence's are suite calls to `api/localtest/`; no runtime caller in the default stack depends on Profile's |
| M12 (configuration written in C#) | **Confirmed.** Every key Profile's `AddLocaltestConfiguration` sets was accepted from the environment unchanged (`profile.env`) |
| M13 (service discovery is self-imposed) | **Confirmed.** Full URLs for Profile; the front door as APIM for Correspondence's nine clients; no discovery or prefix routing needed |
| M15 (Dialogporten rebuilt though published) | Not run; the native migration bundle is a new obstacle on arm64 |

## Cleanup

Removed: the containers `pubdata-{profile,vault,postgres,correspondence,azurite,tls}`, the network `pubdata-net`, the
volume `pubdata-pg`, the scratch databases `pubdata_profiledb` and `pubdata_correspondence`, the isolated studioctl
home, the extracted `/app` copies, the stand-in processes, and the images pulled for this:
`ghcr.io/altinn/altinn-profile:main-b261f94`, `ghcr.io/altinn/altinn-correspondence:1.3.0-9c6a97b`,
`ghcr.io/altinn/dialogporten-webapi:1.129.4`, `ghcr.io/altinn/dialogporten-migration-bundle:1.129.4`,
`docker.io/nagyesta/lowkey-vault:7.4.38-ubi10-minimal`, `mcr.microsoft.com/azure-storage/azurite:3.35.0`,
`docker.io/library/nginx:1.29-alpine`, `mcr.microsoft.com/dotnet/aspnet:11.0.1-alpine3.24@sha256:2ed709f1…`,
`mcr.microsoft.com/dotnet/aspnet:10.0.16-noble` (also tagged `10.0.16`). The stack was stopped with `env down`;
its shared volumes were not reset. No system-wide installs.
