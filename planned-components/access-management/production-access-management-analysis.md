# Production Access Management: analysis

Source: `/home/agent/code/.reference/altinn-auth` at `392f957` (the same commit the authorization component vendors).
Paths are relative to `src/apps/Altinn.AccessManagement/src/` (written `AM/`) or to `src/` (written `src/…`) unless
they start with `localtest/` (= `/home/agent/code/research/localtest/`). Read-only research; nothing was built or run.
"Not confirmed" marks claims taken from names, DLL strings or inference rather than from code that was read or run.

How production Access Management starts, syncs and serves the APIs the stack uses, as background for the component as
built in [`../../localtest/components/access-management/`](../../localtest/components/access-management/README.md).

## 1. Host composition

`Program.cs` (`AM/Altinn.AccessManagement/Program.cs`):

| Line | What |
| --- | --- |
| 14 | `AccessManagementHost.Create(args)` |
| 17 | `InitializeAppLifecycleFeaturesAsync` (reads flag `AccessManagement.Subunit.AdosInheritance` once; `AM/Altinn.AccessMgmt.Core/Extensions/ServiceProviderExtensions.cs:23-30`) |
| 19-27 | `RunInitOnly` → `Init()` and exit; `RunIntegrationTests` → `Init()` then continue |
| 29-52 | `AddDefaultAltinnMiddleware`, Swagger in Development, authn/authz, `UseEfAudit`, `MapControllers`, `MapDefaultAltinnEndpoints` |
| 56-79 | `Init()`: blocking lease `access_management_init`, `AppDbContext.Database.MigrateAsync`, `StaticDataIngest.IngestAll`, `RegisterHostedService.EnsureDbIsIngestWithRegisterData` |

**How the settings bind.** `AccessManagementAppsettings` binds the configuration **root**
(`AccessManagementAppsettings.cs:22-25`, `AccessManagementHost.cs:323`). So the keys are top level:
- `RunInitOnly`, `RunIntegrationTests`, `Environment`;
- `Platform:*`, which feeds libs Integration.Platform;
- `Lease:*`, `Database:*`, `Core:*`.

`AccessManagementHost.Create` (`AccessManagementHost.cs:66-166`) registers the following:

| Dependency | Registration |
| --- | --- |
| ServiceDefaults host builder | `AltinnHost.CreateWebApplicationBuilder("access-management", …)` with Application Insights disabled (L69) |
| App Insights / Azure Monitor OTel | only when not Development **and** `ApplicationInsights:InstrumentationKey` is set (L84-104) |
| Lease (`Altinn.Authorization.Host.Lease`) | `AddAltinnLease`: `Lease:StorageAccount:BlobEndpoint` missing → `InMemory` = `NoopLeaseService` (L203-217; `src/libs/Altinn.Authorization.Host/src/Altinn.Authorization.Host.Lease/AltinnLease.cs:58-62`) |
| Postgres data sources | `AddAltinnDatabase` with App + Migration `NpgsqlDataSource`s (L110-117; `Host.Database/AltinnHostDatabase.cs:22-77`) |
| EF `AppDbContext` | `AddAccessManagementDatabase`; Source = Migration when `RunInitOnly`, else App (L119-148); outbox handlers registered |
| Yuniql (legacy schemas) | `ConfigurePostgreSqlConfiguration` writes `ConnectionStrings:access-management_db`, `_db_migrate`, `Altinn:Npgsql:access-management:Migrate:Enabled` from `PostgreSQLSettings:EnableDBConnection` (L453-482); `AddAltinnPostgresDataSource().AddYuniqlMigrations(...)` (`AM/Altinn.AccessManagement.Persistence/Extensions/PersistenceDependencyInjectionExtensions.cs:128-174`) |
| Azure Blob (policies) | `AddDelegationPolicyRepository`: three shared-key `BlobServiceClient`s named Delegations / Metadata / ResourceRegister, plus `TryAddSingleton<IPolicyFactory, PolicyFactory>` (`…Persistence/Extensions/PersistenceDependencyInjectionExtensions.cs:63-126`). `AzureStorageConfiguration` is a **required section** (L67-69) |
| Platform integrations (libs) | `AddAltinnPlatformIntegrationDefaults` from `Platform` (L186-201): Register, Resource Registry, SBL bridge and Notifications clients plus `ITokenGenerator` (`TestTool` unless `kvSetting:SecretUri` is set; `src/libs/…/Integration.Platform/Extensions/ServiceCollectionExtensions.cs:90-137`) |
| Access tokens (Altinn.Common.AccessToken / AccessTokenClient) | `IPublicSigningKeyProvider → PublicSigningKeyProvider` (L224); `IAccessTokenGenerator`, `ISigningCredentialsResolver` (`AM/Altinn.AccessManagement.Core/Extensions/CoreDependencyInjectionExtensions.cs:47-48`) |
| PDP client (PEP) | `IPDP → PDPAppSI`, `AuthorizationApiClient` (L224-227) |
| JwtCookie authentication | only if `OidcProviders:altinn` exists; `MetadataAddress = Issuer`; cookie `PlatformSettings:JwtCookieName` (L338-365) |
| Integration (old) | `KeyVaultService` (unused), `PlatformAuthorizationTokenProvider` (unused), typed clients for Parties, Profile, AccessLists, Authentication, IdPorten (Maskinporten), AltinnRoles, DelegationRequests; `ResourceRegistryClient` singleton (`AM/Altinn.AccessManagement.Integration/Extensions/IntegrationDependencyInjectionExtensions.cs:26-55`) |
| Hosted services | `RegisterHostedService`, `OutboxHandlerJob`, `OutboxReaperJob` (`AM/Altinn.AccessMgmt.Core/Extensions/ServiceCollectionExtensions.cs:56-58`) |
| Feature management | `AddFeatureManagement` (L76); flags in `appsettings*.json` |
| MassTransit / Service Bus, Valkey/Redis, Event Grid, Storage Queues | none: `Host.MassTransit` is not referenced by AM, and grep finds nothing for the rest |

**ServiceDefaults pieces used:**
- `AltinnHost.CreateWebApplicationBuilder`, `AddDefaultAltinnMiddleware`, `MapDefaultAltinnEndpoints` (health);
- `GetAltinnServiceDescriptor` (L469);
- `AddAltinnPostgresDataSource` and `AddYuniqlMigrations` (package `Altinn.Authorization.ServiceDefaults.Npgsql.Yuniql`
  5.5.0).

**API projects mounted:** all six. Each is a `ProjectReference` of the host (`Altinn.AccessManagement.csproj:36-42`)
and is discovered as an application part by `AddControllers()` / `MapControllers()`. There is no
`ConfigureApplicationPartManager` anywhere. `AddAccessManagementEnduser` only registers `IInputValidation` and
`AddAccessManagementInternal` only logs (`AM/Altinn.AccessManagement.Api.Enduser/AccessManagementEnduserHost.cs:25-30`,
`AM/Altinn.AccessManagement.Api.Internal/AccessManagementInternalHost.cs:21-25`). The host project has its own
controllers too: `AppsInstanceDelegationController` and `InternalAuthorizedPartiesController`.

## 2. Database

### Mechanisms

1. **EF Core (main schema).**
   - 51 migrations in `AM/Altinn.AccessMgmt.PersistenceEF/Migrations/`.
   - Run by `Init()` only (`Program.cs:72`), never on a plain start.
   - `CustomMigrationsSqlGenerator` adds audit triggers into `dbo_history`, activity-log partitions and table GRANTs to
     both roles (`TableGrantConstants.cs:12`). This applies in both App and Migration mode
     (`AM/Altinn.AccessMgmt.PersistenceEF/Extensions/ServiceCollectionExtensions.cs:205-217`).
   - Schemas created:
     - `dbo` and `dbo_history` (`Migrations/20250922113124_Init.cs:13-17`);
     - `ingest`, owned by `platform_authorization_admin` (`20250922113202_Ingest.cs:14-17`);
     - `consent` (`ConsentSchema.sql`, which also runs `CREATE EXTENSION IF NOT EXISTS hstore`).
   - `translation` and `translation_history` from `conf.json` are not used. Translations live in
     `dbo.translationentry`.
   - `Utils/PreMigrationScripts` and `ManualMigrationScripts` are not embedded: they are historical conversion
     scripts.
2. **Yuniql (legacy).**
   - Embedded `AM/Altinn.AccessManagement.Persistence/Migration/**` (v0.00…v0.18).
   - Schemas `delegation` and `accessmanagement`, plus enums such as `delegation.delegationchangetype`. The Npgsql
     data source maps these enums (`PersistenceDependencyInjectionExtensions.cs:133-169`).
   - GRANTs to `platform_authorization`, `OWNER TO platform_authorization_admin`.
   - Runs at host start when `EnableDBConnection=true`, using the admin connection (inferred: NuGet package, not
     confirmed).
   - The order is therefore EF (Init) first, then Yuniql, the same order as production (pre-deploy job, then pod).
3. **`AddAltinnDatabase`** only registers data sources; it runs no SQL.

Production runs the init as a separate Job with env `RunInitOnly=true`
(`manifests/pre-deploy/base/02-db-migration.yaml`, env at the container spec). Note the image name there,
`accessmanagement`, differs from the deployment's `access-management`.

### Connection strings and config keys

- Keys: `PostgreSQLSettings:ConnectionString`, `AdminConnectionString` (format strings with `{0}`),
  `AuthorizationDbPwd`, `AuthorizationDbAdminPwd`, `EnableDBConnection` (`AccessManagementHost.cs:168-184,453-482`).
  `string.Format` runs unguarded, so all of them are required.
- Defaults: `Database=authorizationdb`, users `platform_authorization` / `platform_authorization_admin`
  (`appsettings.json`). Production at22 uses the same (`manifests/pre-deploy/at22/config/environment.env`).
- If `ConnectionStrings:access-management_db` is already set, the derivation is skipped (L470-475).

### Postgres version and extensions

- `MERGE` (`AM/Altinn.AccessMgmt.Core/Utils/IngestService.cs:114`) needs 15 or later.
- A custom `dbo.uuid_generate_v7()` sits on `gen_random_uuid()`, so there is no dependency on PG18.
- Declarative partitions with a DEFAULT partition.
- Production uses PG 16 (`infra/main.tf:227`); tests use `postgres:16.1-alpine`.
- Only `hstore` is needed, and it ships in the official image.

### Static data

- `StaticDataIngest.IngestAll` upserts C# constants by fixed GUIDs (`AM/Altinn.AccessMgmt.PersistenceEF/Data/StaticDataIngest.cs:71-288`).
- Contents: providers, entity types (6) and variants (58), area groups and areas, packages (223), roles (149,
  including the Altinn 2 codes such as `regna` and `a0239`, and `privatperson`/`priv`), system entities, activity
  types, `IngestRoleMap`, `IngestRolePackage`, `IngestEntityVariantRole`, and EN/NN translations.
- An advisory lock makes it safe to run twice (EF seeding hook plus the explicit call).
- **No resources are seeded.** They come from the Resource Registry sync.
- `daglig-leder` is `RoleConstants.ManagingDirector` (`RoleConstants.cs:521-536`: `Urn
  urn:altinn:external-role:ccr:daglig-leder`, `LegacyUrn urn:altinn:rolecode:dagl`).

## 3. Register sync

### `RegisterHostedService`

File: `AM/Altinn.AccessMgmt.Core/HostedServices/RegisterHostedService.cs`.

- Runs on a timer: immediately at start, then every 2 minutes (L44), with no overlapping runs (L94).
- Flag `AccessMgmt.Core.HostedServices.ResourceRegistrySync`: lease `access_management_resource_registry_sync`, then
  `SyncResourceOwners` and `SyncResources` (L102-111).
- Flag `AccessMgmt.Core.HostedServices.RegisterSync`: lease `access_management_register_sync`, then
  `SyncParty(isInit:false)` and `SyncRoles(isInit:false)` (L113-124).
- `EnsureDbIsIngestWithRegisterData` (L49-86) runs only in `Init()` and only with flag `…RegisterSync.Import`. It
  calls `SyncParty(isInit:true)` and `SyncRoles(isInit:true)`, then sets `RegisterLease.IsDbIngested=true` in the
  lease blob.
- The periodic sync is a no-op while `IsDbIngested` is false (`PartySyncService.cs:48-51`,
  `RoleSyncService.cs:58-61`).
- Checkpoints are the absolute `next` URLs stored as JSON in the lease blob (`HostedServices/Leases/RegisterLease.cs`).
  There is no database table for them.

**With Noop leases:** `Get<T>` returns `new T()` and `Update` does nothing (`Host.Lease/Noop/NoopLease.cs`). Three
consequences:
1. The periodic sync never runs.
2. The Init import always starts from the beginning of each stream: a full re-poll.
3. Our Register resetting version ids on snapshot swaps (`localtest/components/register/fakes/…/Persistence/RegisterStore.cs`,
   `VersionId = ++version` from 0 and `RoleEvents` numbered from 1) does no harm, because no cursor survives.

### Endpoints, auth and paging

Client: `src/libs/Altinn.Authorization.Integration/src/Altinn.Authorization.Integration.Platform/Register/`.

| Stream | Request |
| --- | --- |
| Parties | `GET {Platform:Register:Endpoint}/register/api/v2/internal/parties/stream?fields=identifiers,type,display-name,deleted,deleted-at,user,person.date-of-birth,person.date-of-death,sysuser.type,org.type,si.type,si.email` (`PartiesStreamEndpoint.cs:13-35`) |
| Roles | `GET …/register/api/v2/internal/parties/external-roles/assignments/events/stream` with no fields (`RoleStreamEndpoint.cs:18`) |

- **Paging:** follows `links.next` until it is empty. Payload `{stats, links{next}, data[]}` (`PaginatorStream.cs:62-131`).
- **Auth:** header `PlatformAccessToken` from `ITokenGenerator.CreatePlatformAccessToken`, issuer `platform`, app
  `access-management` (`Extensions/ServiceCollectionExtensions.cs:144-145`). No scopes, no Maskinporten.
- **Party DTO:** `Altinn.Register.Contracts.Party` (NuGet 1.8.0).

### What is written

**`PartySyncService`** (`AM/Altinn.AccessMgmt.Core/HostedServices/Services/PartySyncService.cs`) maps each party to a
`dbo.entity` row. `Id` = party uuid; the row also gets `PartyId`, `UserId` (from `user`), `Username`, `IsDeleted` and
`DeletedAt`.

| Party type | Entity | Self-assignment | Requirement / failure |
| --- | --- | --- | --- |
| Person | Person/Person, RefId = SSN, date of birth/death | `privatperson` (L239-253) | — |
| Organization | variant looked up **by `UnitType` name** (AS, ENK, BEDR, AAFY, ADOS, …) | — | `EntityVariantConstants.TryGetByName(organization.UnitType.Value, …)`; **throws on an unknown or missing unit type** (L271-287) |
| SelfIdentifiedUser | SI / SI_EDU / SI_EMAIL, RefId = `User.Value.Username.Value` | `SelfRegisteredUser` | needs the username |
| SystemUser | StandardSystem or AgentSystem | — | — |
| EnterpriseUser | EnterpriseUser | — | — |

- Writes are a bulk temp-table `MERGE` with no delete (`Utils/IngestService.cs:114-122`).
- An exception ends the run (`PartySyncService.cs:136-143`).

**`RoleSyncService`** maps events as follows:
- `roleIdentifier` → `RoleConstants.TryGetByCode`. Unknown identifiers throw (`RoleSyncService.cs:308-321`).
- `Added` → `MERGE` into `dbo.assignment` (from, role, to).
- `Removed` → delete. `forretningsforer` also removes the client delegations linked to it.
- `hovedenhet` (BEDR), `ikke-naeringsdrivende-hovedenhet` (AAFY), and `administrativ-enhet-offentlig-sektor` (ADOS,
  only when flag `AccessManagement.Subunit.AdosInheritance` is on) set `Entity.ParentId = ToParty` on `FromParty`
  (L272-292).

### Other sync sources

| Source | Status | Needed for (a) instance delegations / (b) authorized parties / (c) PIP |
| --- | --- | --- |
| Resource Registry sync | `resource/orgs` (providers), `resource/updated?since=` then `resource/{id}`; writes `dbo.resource`, `roleresource`, `packageresource`; no token (`ResourceSyncService.cs`, `Integration.Platform/ResourceRegistry/*`) | (a) **yes**: `InsertInstanceDelegation` needs `dbo.resource` with `RefId == app_{org}_{app}` (`AM/Altinn.AccessManagement.Persistence/DelegationMetadataEF.cs:526`, `SingleAsync`) and a provider for the org. (b), (c) only for `anyOfResourceIds` / role-resource filters |
| SBL bridge / Altinn 2 | `AltinnSblBridgeClient.StreamRoles` exists, but nothing in AM uses it | none |
| Profile | request-time only (`internal/user`) | (b) when include filters are `Auto`; (c) `getdelegationchanges` for a user subject |

## 4. The APIs we need

| API | Route / auth | Chain and data | Request-time outbound |
| --- | --- | --- | --- |
| App instance delegation | `AM/Altinn.AccessManagement/Controllers/ResourceOwnerAPI/AppsInstanceDelegationController.cs`: `POST`/`GET accessmanagement/api/v1/app/delegations/resource/{resourceId}/instance/{instanceId}` (L96, L154), `POST …/app/delegationrevoke/…` (L205), `DELETE` revoke-all (L258), `GET app/delegationcheck/…` (L50). Policy `PlatformAccess` = `AccessTokenRequirement()` with no issuer restriction; the caller is `app_{iss}_{urn:altinn:app}` from the `PlatformAccessToken` header (L300-314). No user token | `AppsInstanceDelegationService` → (1) Resource Registry `resourcelist`, (2) app policy `{org}/{app}/policy.xml` from the Metadata blob; delegable rights are rules whose subject is `urn:altinn:resource:delegation` = `app_{org}_{app}`, (3) parties from `dbo.entity`, (4) `PolicyAdministrationPoint` writes `resourceregistry/{resourceId}/instances/from_{uuid}/to_{uuid}/{instanceId}/delegationpolicy.xml` to Delegations (lease, then write, version id), (5) `DelegationMetadataEF.InsertInstanceDelegation` upserts `dbo.assignment` (role `AppControlledRightholder`) and `dbo.assignmentinstance` (PolicyPath, PolicyVersion) | Resource Registry (`v1/resource/resourcelist`, uncached), blob |
| `GET accessmanagement/api/v1/enduser/authorizedparties` | `AM/Altinn.AccessManagement.Api.Enduser/Controllers/AuthorizedPartiesController.cs:18,37-102`; scope `altinn:portal/enduser` **or** `altinn:accessmanagement/authorizedparties` (Host L390). `include*` flags default **false** | `AuthorizedPartiesServiceEf` (the only registration) → `dbo.entity` by `UserId` → `ConnectionQuery` over `assignment`, `role`, `rolemap`, `delegation`, `entity.ParentId`, `rolepackage`, `assignmentpackage`, `assignmentresource`, `assignmentinstance` | Profile `internal/user` when a filter is `Auto` (memory-cached). **No SBL bridge**: flags `AccessManagement.AuthorizedParties.IncludeAltinn2` / `UsingConnectionQueryOnly` exist only in appsettings, and no `.cs` file reads them |
| `POST accessmanagement/api/v1/policyinformation/getdelegationchanges` | `AM/Altinn.AccessManagement.Api.Internal/Controllers/PolicyInformation/PolicyInformationPointController.cs:17,32-49`; **no `[Authorize]`** and no fallback policy | `PolicyInformationPoint.GetAllDelegations(includeInstanceDelegations:true)` → `assignmentresource`, `assignment` + key roles, `entity` parents, `assignmentinstance`; returns `BlobStoragePolicyPath`/`BlobStorageVersionId` | Profile for user subjects |
| `GET …/policyinformation/roles-and-accesspackages?from&to&…` | same controller, L60-89, anonymous | `ConnectionQuery` (packages on); returns role `Urn` **and** `LegacyUrn` (`urn:altinn:external-role:ccr:daglig-leder`, `urn:altinn:rolecode:dagl`) and `urn:altinn:accesspackage:*` | none |
| `GET accessmanagement/api/v1/authorizedparties`, `authorizedparty/{partyId}` (what the PDP calls) | `AM/Altinn.AccessManagement/Controllers/InternalAuthorizedPartiesController.cs:48-202`; plain `[Authorize]` (user JwtCookie or bearer), `[FeatureGate(RightsDelegationApi)]`, which is **false** in `appsettings.json` and true in Development and production env | same service as enduser | Profile |
| Called by Authentication (for completeness) | `internal/party` (platform issuer), `internal/connections/selfidentifiedusers`, `internal/systemuserclientdelegation/*`, `authorizedparty/{id}` | — | — |

Calls from Storage to AM: not confirmed; Storage is not in this repository.

## 5. Blob storage

**AM interfaces.**
- `IPolicyFactory.Create(PolicyAccountType, path)` / `Create(path)` (`AM/Altinn.AccessManagement.Core/Repositories/Interfaces/IPolicyFactory.cs`).
- `IPolicyRepository` is bound to one path: `GetPolicyAsync`, `GetPolicyVersionAsync(version)`, `WritePolicyAsync`,
  `WritePolicyConditionallyAsync(stream, leaseId)`, `DeletePolicyVersionAsync`, `TryAcquireBlobLease`,
  `ReleaseBlobLease`, `PolicyExistsAsync` (`IPolicyRepository.cs:9-71`).
- Routing (`Persistence/Policy/PolicyFactory.cs:30-40`): `*delegationpolicy.xml` goes to Delegations,
  `*resourcepolicy.xml` to ResourceRegister, everything else to Metadata.

**Semantics the fake must keep:**
- Writes return `Response<BlobContentInfo>` with status **201** and a `VersionId`, which callers check
  (`Core/Services/PolicyAdministrationPoint.cs:53,87-88,161-162`).
- A missing blob or version reads as an **empty stream**.
- PAP creates an empty blob before leasing.
- A wrong lease is a 412.
- `BlobsModelFactory.BlobContentInfo(...)` builds the result. Upstream's test fake shows how:
  `test/Altinn.AccessManagement.TestUtils/Mocks/PolicyRepositoryMock.cs:144-179`, `PolicyFactoryMock.cs`.

**Paths:**
- App policy: `{org}/{app}/policy.xml` (Metadata).
- Resource policy: `{id}/resourcepolicy.xml` (ResourceRegister).
- Resource and app delegations: `PolicyHelper.cs:216,231`.
- Instance delegation: `DelegationHelper.cs:527`.
- Path and version are stored in `dbo.assignmentresource` and `dbo.assignmentinstance` (`PolicyPath`,
  `PolicyVersion`).

**PDP side.**
- `DecisionController.cs:691-774` calls AM `getdelegationchanges` with no token, then
  `_prp.GetPolicyVersionAsync(BlobStoragePolicyPath, BlobStorageVersionId)`.
- That reaches its own `IPolicyRepository` (path-parameterised; `Repositories/PolicyRepository.cs:160-168` routes
  `*delegationpolicy.xml` to delegations).
- The PDP gets resource policies from Resource Registry over HTTP, not from blob storage.
- AM has **no** HTTP endpoint that serves delegation policy XML.

## 6. Outbound calls

| Target | Client / config key | Used by the APIs we need |
| --- | --- | --- |
| Register v2 streams | `AltinnRegisterClient`, `Platform:Register:Endpoint` (host part only, e.g. `http://local.altinn.cloud:8000`) | sync |
| Register v1 (`parties`, `partylist`, `partylistbyuuid`, `lookup`) | `PartiesClient`, `PlatformSettings:ApiRegisterEndpoint`, token `platform`/`access-management` (`Integration/Clients/PartiesClient.cs:52-68`) | not in the paths above (not confirmed for every branch) |
| Profile `internal/user` | `ProfileClient`, `PlatformSettings:ApiProfileEndpoint` | authorized parties (`Auto`), `getdelegationchanges` |
| Resource Registry (request time) | `ResourceRegistryClient` (singleton), `PlatformSettings:ApiResourceRegistryEndpoint` | instance delegation (`resourcelist`) |
| Resource Registry (sync) | `AltinnResourceRegistryClient`, `Platform:ResourceRegistry:Endpoint` | creates `dbo.resource` and providers |
| PDP `decision` | `PDPAppSI`, `PlatformSettings:ApiAuthorizationEndpoint` | no |
| Authorization `parties`, `accesslist/...` | `PartiesClient`, `AccessListAuthorizationClient` | no |
| Authentication `systemuser`, `systemregister` | `AuthenticationClient`, `ApiAuthenticationEndpoint` | no |
| SBL bridge | `AltinnRolesClient`, `DelegationRequestProxy`, `PartiesClient` (key roles), `SblBridgeSettings:BaseApiUrl` / `Platform:SblBridge:Endpoint` | no |
| Notifications | `AltinnNotificationClient`, `Platform:Notifications:Endpoint` | no (outbox flags off) |
| ID-porten / Maskinporten | `IdPortenAuthorizationClient` | no |
