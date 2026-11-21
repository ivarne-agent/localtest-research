# Production Register: analysis

How the production `Altinn/altinn-register` serves its API and where its persistence seam is, as background for the
in-memory persistence fed by the test-data model in [`../../localtest/components/register/`](../../localtest/components/register/README.md).

- Upstream: `Altinn/altinn-register` at `f6b5c6034609da6b69a1ffdf8ef3b5265768f0f0` (= upstream `main` on 2026-10-16,
  911 commits), reference clone `.reference/altinn-register`.
- Monorepo: `Altinn/altinn-studio` at `447e53eb9797d4fffe63d0c61d05a1f692b4ec48`.
- Paths below are relative to the upstream repo root unless prefixed with `altinn-studio/`. [`Host/`](https://github.com/Altinn/altinn-register/tree/f6b5c6034609da6b69a1ffdf8ef3b5265768f0f0/src/apps/Altinn.Register/src/Altinn.Register/) means
  [`src/apps/Altinn.Register/src/Altinn.Register/`](https://github.com/Altinn/altinn-register/tree/f6b5c6034609da6b69a1ffdf8ef3b5265768f0f0/src/apps/Altinn.Register/src/Altinn.Register/), [`Core/`](https://github.com/Altinn/altinn-register/tree/f6b5c6034609da6b69a1ffdf8ef3b5265768f0f0/src/apps/Altinn.Register/src/Altinn.Register.Core/) means [`src/apps/Altinn.Register/src/Altinn.Register.Core/`](https://github.com/Altinn/altinn-register/tree/f6b5c6034609da6b69a1ffdf8ef3b5265768f0f0/src/apps/Altinn.Register/src/Altinn.Register.Core/).

## 1. Controllers

All routes are prefixed `register/api/v{version}/`.

| Controller (file:line of route) | Route | Version | Auth | Depends on |
| --- | --- | --- | --- | --- |
| [`PartiesController.cs:29`](https://github.com/Altinn/altinn-register/blob/f6b5c6034609da6b69a1ffdf8ef3b5265768f0f0/src/apps/Altinn.Register/src/Altinn.Register/Controllers/PartiesController.cs#L29) | `parties`: `GET {partyId:int}` (:56, extra `[Authorize]`), `GET byuuid/{uuid}` (:108, `[Authorize]`), `POST lookup` (:150), `POST nameslookup` (:190), `POST partylist?fetchSubUnits` (:242), `POST partylistbyuuid` (:288), `GET identifiers` (:316) | 1 | `InternalOrPlatformAccess` | mediator `IRequestSender<…>` → DB handlers → `IPartyPersistence.GetPartyById`, `LookupParties`; `IAuthorizationClient.ValidateSelectedParty` when caller is not an org (:409-435) |
| [`OrganizationsController.cs:18`](https://github.com/Altinn/altinn-register/blob/f6b5c6034609da6b69a1ffdf8ef3b5265768f0f0/src/apps/Altinn.Register/src/Altinn.Register/Controllers/OrganizationsController.cs#L18) | `organizations/{orgNr}` (:29) | 1 | `InternalOrPlatformAccess` | mediator → `GetOrganizationByIdentifier` |
| [`PersonsController.cs:25`](https://github.com/Altinn/altinn-register/blob/f6b5c6034609da6b69a1ffdf8ef3b5265768f0f0/src/apps/Altinn.Register/src/Altinn.Register/Controllers/PersonsController.cs#L25) | `persons` GET (headers `X-Ai-NationalIdentityNumber`, `X-Ai-LastName`) (:39) | 1 | `PlatformAccess` **and** `AuthorizationLevel2` | mediator → `GetPersonByIdentifier`, `IRateLimiter` |
| [`AltinnAppsController.cs:17`](https://github.com/Altinn/altinn-register/blob/f6b5c6034609da6b69a1ffdf8ef3b5265768f0f0/src/apps/Altinn.Register/src/Altinn.Register/Controllers/AltinnAppsController.cs#L17) | `apps/parties/query` (:37) | 1 | `InternalOrPlatformAccess` | `V2.PartyController.Query` |
| [`AccessManagementController.cs:17`](https://github.com/Altinn/altinn-register/blob/f6b5c6034609da6b69a1ffdf8ef3b5265768f0f0/src/apps/Altinn.Register/src/Altinn.Register/Controllers/AccessManagementController.cs#L17) | `access-management/parties/{uuid}` (:28), `…/query` (:53) | 1 | `InternalOrPlatformAccess` | V2 `GetPartyByUuid`, `Query` |
| [`NotificationsController.cs:17`](https://github.com/Altinn/altinn-register/blob/f6b5c6034609da6b69a1ffdf8ef3b5265768f0f0/src/apps/Altinn.Register/src/Altinn.Register/Controllers/NotificationsController.cs#L17) | `notifications/parties/query` (:37) | 1 | `InternalOrPlatformAccess` | V2 `Query` |
| [`CorrespondenceController.cs:21`](https://github.com/Altinn/altinn-register/blob/f6b5c6034609da6b69a1ffdf8ef3b5265768f0f0/src/apps/Altinn.Register/src/Altinn.Register/Controllers/CorrespondenceController.cs#L21) | `correspondence/parties/{uuid}/roles/correspondence-roles` (:45), `main-units` (:106), `{uuid}` (:121), `query` (:146) | 1 | `InternalOrPlatformAccess` | `IPartyExternalRolePersistence.GetExternalRoleAssignmentsFromParty`, V2 |
| [`DialogPortenController.cs:17`](https://github.com/Altinn/altinn-register/blob/f6b5c6034609da6b69a1ffdf8ef3b5265768f0f0/src/apps/Altinn.Register/src/Altinn.Register/Controllers/DialogPortenController.cs#L17) | `dialogporten/parties/query` (:37), `set-username` (:52) | 1 | `InternalOrPlatformAccess` | V2 `Query`, `SetUsername` |
| [`V2/PartyController.cs:32`](https://github.com/Altinn/altinn-register/blob/f6b5c6034609da6b69a1ffdf8ef3b5265768f0f0/src/apps/Altinn.Register/src/Altinn.Register/Controllers/V2/PartyController.cs#L32) | `internal/parties`: `stream` (:93), `external-roles/assignments/events/stream` (:146), `{uuid}/external-roles` (:187), `{uuid}/customers/ccr/{revisor,regnskapsforer,forretningsforer}` (:215/:234/:253, versions 1 and 2), `{uuid}/holders/ccr/daglig-leder` (:318, v1+v2), `{uuid}` (:374), `query` (:413), `set-username` (:579), `main-units` (:696) | 2 | `InternalOrPlatformAccess` | `IUnitOfWorkManager` → `IPartyPersistence` (`GetPartyById`, `LookupParties`, `GetPartyStream`, `GetMaxPartyVersionId`, `GetExternalRoleAssignmentStream`, `GetMaxExternalRoleAssignmentVersionId`, `UpsertParty`), `IPartyExternalRolePersistence` (`From`/`To`); `TimeProvider`; `IConfiguration` (`Altinn:register:Party:CreatePartyId`, set-username returns `FeatureDisabled` when false) |
| [`V2/MetadataController.cs:17`](https://github.com/Altinn/altinn-register/blob/f6b5c6034609da6b69a1ffdf8ef3b5265768f0f0/src/apps/Altinn.Register/src/Altinn.Register/Controllers/V2/MetadataController.cs#L17) | `internal/metadata/external-roles` (:37) | 2 | `InternalOrPlatformAccess` | `IExternalRoleDefinitionPersistence.GetAllRoleDefinitions` |
| [`V2/SelfIdentifiedUsersController.cs:29`](https://github.com/Altinn/altinn-register/blob/f6b5c6034609da6b69a1ffdf8ef3b5265768f0f0/src/apps/Altinn.Register/src/Altinn.Register/Controllers/V2/SelfIdentifiedUsersController.cs#L29) | `internal/parties/self-identified` POST | 2 | `PlatformAccess` | SBL bridge, `ICommandSender`, `TempWorkarounds.AccessManagementClient` |
| [`SupportDashboardController.cs:16`](https://github.com/Altinn/altinn-register/blob/f6b5c6034609da6b69a1ffdf8ef3b5265768f0f0/src/apps/Altinn.Register/src/Altinn.Register/Controllers/SupportDashboardController.cs#L16) | `support-dashboard/parties/{uuid}` | 1 | `InternalOrPlatformAccess` | V2 |
| [`CcrController.cs:28`](https://github.com/Altinn/altinn-register/blob/f6b5c6034609da6b69a1ffdf8ef3b5265768f0f0/src/apps/Altinn.Register/src/Altinn.Register/Controllers/CcrController.cs#L28) | `enhets-registeret/api/v1/update.svc` | 1 | Basic auth vs CCR client settings | CCR |
| [`DebugController.cs:34`](https://github.com/Altinn/altinn-register/blob/f6b5c6034609da6b69a1ffdf8ef3b5265768f0f0/src/apps/Altinn.Register/src/Altinn.Register/Controllers/DebugController.cs#L34) | `debug/*` | 0 | `Debug` + `[DevTestCondition]` | NPR/SIRE clients |
| [`ErrorController.cs:14`](https://github.com/Altinn/altinn-register/blob/f6b5c6034609da6b69a1ffdf8ef3b5265768f0f0/src/apps/Altinn.Register/src/Altinn.Register/Controllers/ErrorController.cs#L14) | `error` | 1 | anonymous | — |
| [`OrgContactPointController.cs:13`](https://github.com/Altinn/altinn-register/blob/f6b5c6034609da6b69a1ffdf8ef3b5265768f0f0/src/apps/Altinn.Register/src/Altinn.Register/Controllers/OrgContactPointController.cs#L13) | `organizations/contactpoint/lookup` | 1 | none | returns 410 |

Facade controllers call the inner `V2.PartyController` directly (`inner.Query(...)`), which is why production uses
`AddControllersAsServices()`. Registering `V2.PartyController` as a transient service is sufficient (verified by the
DI probe).

`V2.PartyController` subunit/main-unit endpoints rely on `PartyListTransforms.ReplaceWithMainUnits` (`main-units`,
:705-708) and V1 `partylist?fetchSubUnits=true` relies on `IncludeSubUnits`.

## 2. Persistence seam

All interfaces are in Core, all `public`. Reached via `IUnitOfWork.GetPartyPersistence()` /
`GetPartyExternalRolePersistence()` ([`Core/UnitOfWork/UnitOfWorkExtensions.cs:17-26`](https://github.com/Altinn/altinn-register/blob/f6b5c6034609da6b69a1ffdf8ef3b5265768f0f0/src/apps/Altinn.Register/src/Altinn.Register.Core/UnitOfWork/UnitOfWorkExtensions.cs#L17-L26)). The Postgres implementation lives in
[`src/apps/Altinn.Register/src/Altinn.Register.Persistence/`](https://github.com/Altinn/altinn-register/tree/f6b5c6034609da6b69a1ffdf8ef3b5265768f0f0/src/apps/Altinn.Register/src/Altinn.Register.Persistence/) ([`PostgreSqlPartyPersistence*.cs`](https://github.com/Altinn/altinn-register/tree/f6b5c6034609da6b69a1ffdf8ef3b5265768f0f0/src/apps/Altinn.Register/src/Altinn.Register.Persistence/), 3,851 lines across the four
partial files; registrations in [`Microsoft.Extensions.Hosting/RegisterPersistenceExtensions.cs:86-108`](https://github.com/Altinn/altinn-register/blob/f6b5c6034609da6b69a1ffdf8ef3b5265768f0f0/src/apps/Altinn.Register/src/Altinn.Register.Persistence/Microsoft.Extensions.Hosting/RegisterPersistenceExtensions.cs#L86-L108)).

**Unit of work:** reuse Core unchanged.
- Production registers `AddUnitOfWorkParticipant<NpgsqlUnitOfWorkParticipant.Factory>()` and
  `AddUnitOfWorkService<IPartyPersistence>(s => ...)` ([`RegisterPersistenceExtensions.cs:89-92`](https://github.com/Altinn/altinn-register/blob/f6b5c6034609da6b69a1ffdf8ef3b5265768f0f0/src/apps/Altinn.Register/src/Altinn.Register.Persistence/Microsoft.Extensions.Hosting/RegisterPersistenceExtensions.cs#L89-L92)).
- `UnitOfWorkManager.Impl` ([`Core/UnitOfWork/UnitOfWorkManager.cs:53-101`](https://github.com/Altinn/altinn-register/blob/f6b5c6034609da6b69a1ffdf8ef3b5265768f0f0/src/apps/Altinn.Register/src/Altinn.Register.Core/UnitOfWork/UnitOfWorkManager.cs#L53-L101)) accepts zero participants, so localtest
  only registers the service factories. No `IUnitOfWork`, `IUnitOfWorkHandle` or participant implementation is
  needed. `CommitAsync` with no participants is a no-op.

### `IPartyPersistence` ([`Core/Parties/IPartyPersistence.cs`](https://github.com/Altinn/altinn-register/blob/f6b5c6034609da6b69a1ffdf8ef3b5265768f0f0/src/apps/Altinn.Register/src/Altinn.Register.Core/Parties/IPartyPersistence.cs), 14 abstract members + 1 default)

| Method (line) | Used by kept code | Localtest |
| --- | --- | --- |
| `GetPartyById(Guid, PartyFieldIncludes)` (:24) | V2 `{uuid}`, V1 byuuid | implement |
| `GetPartyById(uint, PartyFieldIncludes)` (:41) | V1 `{partyId}` | implement |
| `GetOrganizationByIdentifier` (:111) | V1 organizations | implement |
| `GetPersonByIdentifier` (:125) | V1 persons | implement |
| `LookupParties(uuids, ids, externalUrns, orgIds, personIds, userIds, usernames, selfIdentifiedEmails, include, transforms)` (:163) | V1 lookup/nameslookup/partylist*/identifiers, V2 query/main-units/customers/holders | implement (the bulk): OR of identifier lists, dedupe, ordering by `version_id` then sub-units after parent ([`PostgreSqlPartyPersistence.PartyQuery.cs:836-837`](https://github.com/Altinn/altinn-register/blob/f6b5c6034609da6b69a1ffdf8ef3b5265768f0f0/src/apps/Altinn.Register/src/Altinn.Register.Persistence/PostgreSqlPartyPersistence.PartyQuery.cs#L836-L837)), `ReplaceWithMainUnits` and `IncludeSubUnits` via external role assignments whose role is in the main-unit set `hovedenhet`, `ikke-naeringsdrivende-hovedenhet`, `administrativ-enhet-offentlig-sektor` ([`Migration/v0.65-main-units/00-table.sql`](https://github.com/Altinn/altinn-register/blob/f6b5c6034609da6b69a1ffdf8ef3b5265768f0f0/src/apps/Altinn.Register/src/Altinn.Register.Persistence/Migration/v0.65-main-units/00-table.sql), query at [`PartyQuery.cs:1278-1328`](https://github.com/Altinn/altinn-register/blob/f6b5c6034609da6b69a1ffdf8ef3b5265768f0f0/src/apps/Altinn.Register/src/Altinn.Register.Persistence/PostgreSqlPartyPersistence.PartyQuery.cs#L1278-L1328)). `V1PartyMapper.ToV1PartyList` asserts that ordering ([`Core/Operations/Mapping/V1PartyMapper.cs`](https://github.com/Altinn/altinn-register/blob/f6b5c6034609da6b69a1ffdf8ef3b5265768f0f0/src/apps/Altinn.Register/src/Altinn.Register.Core/Operations/Mapping/V1PartyMapper.cs), `ToV1PartyList`) |
| `GetPartyStream(fromExclusive, limit, include, filterByPartyType)` (:187) | V2 stream | implement (order by version id) |
| `GetExternalRoleAssignmentStream(fromExclusive, limit)` (:203) | V2 role stream | implement (synthesized "added" events) |
| `GetMaxPartyVersionId` (:213), `GetMaxExternalRoleAssignmentVersionId` (:220) | V2 streams | implement |
| `UpsertParty` (:52) | V2/DialogPorten `set-username` (only when `CreatePartyId` flag true) | NotSupported (or in-memory overlay) |
| `UpsertParties(IAsyncEnumerable)` (:62) (+ default overload :72) | imports | NotSupported |
| `GetOrCreateSelfIdentifiedEmailUser` (:83), `…EduUser` (:94) | excluded SI controller | NotSupported |
| `GetPartyByUserId` (:139) | no caller outside persistence | NotSupported or trivial |

`PartyFieldIncludes` ([`Core/Parties/PartyFieldIncludes.cs`](https://github.com/Altinn/altinn-register/blob/f6b5c6034609da6b69a1ffdf8ef3b5265768f0f0/src/apps/Altinn.Register/src/Altinn.Register.Core/Parties/PartyFieldIncludes.cs), `ulong` flags):
- Party: `PartyUuid`, `PartyId`, `PartyType`, `PartyExternalUrn`, `PartyDisplayName`, `PartyPersonIdentifier`,
  `PartyOrganizationIdentifier`, `PartyCreatedAt`, `PartyModifiedAt`, `PartyIsDeleted`, `PartyDeletedAt`,
  `PartyVersionId`, `PartyOwnerUuid`.
- Person: `Source`, `FirstName`, `MiddleName`, `LastName`, `ShortName`, `Address`, `MailingAddress`, `DateOfBirth`,
  `DateOfDeath`.
- Organization: `Source`, `UnitStatus`, `UnitType`, `TelephoneNumber`, `MobileNumber`, `FaxNumber`, `EmailAddress`,
  `InternetAddress`, `MailingAddress`, `BusinessAddress`.
- Other: `SelfIdentifiedUser*`, `SystemUserType`, `UserId`, `Username`.
- Composites: `Identifiers`, `Party`, `Person`, `Organization`, `User`.

Records use `FieldValue<T>` (Altinn.Authorization.ModelUtils: Unset / Null / value). The in-memory implementation
must mask non-included fields to `FieldValue.Unset`. No masking helper exists in Core (not confirmed for test utils).
`PartyListTransforms` ([`Core/Parties/PartyListTransforms.cs`](https://github.com/Altinn/altinn-register/blob/f6b5c6034609da6b69a1ffdf8ef3b5265768f0f0/src/apps/Altinn.Register/src/Altinn.Register.Core/Parties/PartyListTransforms.cs)): `None`, `ReplaceWithMainUnits`, `IncludeSubUnits`. There
is no `PartyQueryFilters` in Core; [`PartyQueryFilters.cs`](https://github.com/Altinn/altinn-register/blob/f6b5c6034609da6b69a1ffdf8ef3b5265768f0f0/src/apps/Altinn.Register/src/Altinn.Register.Persistence/PartyQueryFilters.cs) is Postgres-internal.

Paging and stream cursors are `ulong` version ids. The controller wraps them in `Opaque<ulong>` tokens
([`Host/Models/Opaque.cs`](https://github.com/Altinn/altinn-register/blob/f6b5c6034609da6b69a1ffdf8ef3b5265768f0f0/src/apps/Altinn.Register/src/Altinn.Register/Models/Opaque.cs)). The page size comes from `V2.PartyController.Settings` (1,000).

### `IPartyExternalRolePersistence` ([`Core/Parties/IPartyExternalRolePersistence.cs`](https://github.com/Altinn/altinn-register/blob/f6b5c6034609da6b69a1ffdf8ef3b5265768f0f0/src/apps/Altinn.Register/src/Altinn.Register.Core/Parties/IPartyExternalRolePersistence.cs), 6 members)

- `GetExternalRoleAssignmentsFromParty(uuid)`, `(uuid, ExternalRoleReference)` and `(uuid, IReadOnlyList<ExternalRoleReference>)`
  (:23/:39/:56).
- `GetExternalRoleAssignmentsToParty(uuid)` and `(uuid, role)` (:72/:88).
- Implement those 5 over the synthesized assignments, honouring `PartyExternalRoleAssignmentFieldIncludes`
  (`RoleSource`, `RoleIdentifier`, `RoleFromParty`, `RoleToParty`, `RoleDefinitionName`, `RoleDefinitionDescription`).
- `UpsertExternalRolesFromPartyBySource` (:103) is NotSupported.

### `IExternalRoleDefinitionPersistence` ([`Core/ExternalRoles/IExternalRoleDefinitionPersistence.cs`](https://github.com/Altinn/altinn-register/blob/f6b5c6034609da6b69a1ffdf8ef3b5265768f0f0/src/apps/Altinn.Register/src/Altinn.Register.Core/ExternalRoles/IExternalRoleDefinitionPersistence.cs), 4 members)

The members are `TryGetRoleDefinition(source, identifier)`, `TryGetRoleDefinitionByRoleCode(code)`,
`GetAllRoleDefinitions()` and `GetRoleDefinitionLookup()`.

This is a static table. The production data is spread over SQL migrations:
- [`Migration/v0.04-external-roles/05-data-external-roles.sql`](https://github.com/Altinn/altinn-register/blob/f6b5c6034609da6b69a1ffdf8ef3b5265768f0f0/src/apps/Altinn.Register/src/Altinn.Register.Persistence/Migration/v0.04-external-roles/05-data-external-roles.sql)
- [`v0.10-role-code/02-data-external-roles.sql`](https://github.com/Altinn/altinn-register/blob/f6b5c6034609da6b69a1ffdf8ef3b5265768f0f0/src/apps/Altinn.Register/src/Altinn.Register.Persistence/Migration/v0.10-role-code/02-data-external-roles.sql): 59 CCR roles with codes such as `DAGL`
- [`v0.15-ffor-role-definition`](https://github.com/Altinn/altinn-register/tree/f6b5c6034609da6b69a1ffdf8ef3b5265768f0f0/src/apps/Altinn.Register/src/Altinn.Register.Persistence/Migration/v0.15-ffor-role-definition)
- [`v0.18-role-identifiers/01-role-identifiers.sql`](https://github.com/Altinn/altinn-register/blob/f6b5c6034609da6b69a1ffdf8ef3b5265768f0f0/src/apps/Altinn.Register/src/Altinn.Register.Persistence/Migration/v0.18-role-identifiers/01-role-identifiers.sql): renames to kebab identifiers such as `daglig-leder`
- [`v0.42`](https://github.com/Altinn/altinn-register/tree/f6b5c6034609da6b69a1ffdf8ef3b5265768f0f0/src/apps/Altinn.Register/src/Altinn.Register.Persistence/Migration/v0.42-guardianship-roles)/[`v0.48`](https://github.com/Altinn/altinn-register/tree/f6b5c6034609da6b69a1ffdf8ef3b5265768f0f0/src/apps/Altinn.Register/src/Altinn.Register.Persistence/Migration/v0.48-guardianship-updates) guardianship: about 42 `cra` roles, generated from [`data/guardianships.yaml`](https://github.com/Altinn/altinn-register/blob/f6b5c6034609da6b69a1ffdf8ef3b5265768f0f0/data/guardianships.yaml)
- [`v0.65-main-units`](https://github.com/Altinn/altinn-register/tree/f6b5c6034609da6b69a1ffdf8ef3b5265768f0f0/src/apps/Altinn.Register/src/Altinn.Register.Persistence/Migration/v0.65-main-units): `MainUnit` flag

### Other services the kept code reaches

| Interface | Methods | Localtest |
| --- | --- | --- |
| `IRateLimitProvider` ([`Core/RateLimiting/IRateLimitProvider.cs`](https://github.com/Altinn/altinn-register/blob/f6b5c6034609da6b69a1ffdf8ef3b5265768f0f0/src/apps/Altinn.Register/src/Altinn.Register.Core/RateLimiting/IRateLimitProvider.cs)) | `GetStatus`, `Record` | in-memory (about 60 lines) or always not-blocked; production policy config needed (`RateLimiter` reads `IOptionsMonitor<RateLimitPolicySettings>`) |
| `IUnitOfWorkManager` | — | Core's own |

## 3. Data model mapping

### Party (all types) — [`Core/Parties/Records/PartyRecord.cs`](https://github.com/Altinn/altinn-register/blob/f6b5c6034609da6b69a1ffdf8ef3b5265768f0f0/src/apps/Altinn.Register/src/Altinn.Register.Core/Parties/Records/PartyRecord.cs), contract [`src/pkgs/.../Party.cs`](https://github.com/Altinn/altinn-register/blob/f6b5c6034609da6b69a1ffdf8ef3b5265768f0f0/src/pkgs/Altinn.Register.Contracts/src/Altinn.Register.Contracts/Party.cs)

| Production field | Source in localtest | Synthesis |
| --- | --- | --- |
| `PartyUuid` | `partyUuid` (optional) | when absent: deterministic. The built-in data uses `00000000-0000-0000-0000-000000{partyId:D6}` ([`testdata/Register/Party/500001.json`](https://github.com/Altinn/altinn-studio/blob/447e53eb9797d4fffe63d0c61d05a1f692b4ec48/src/Runtime/localtest/testdata/Register/Party/500001.json)); every localtest service must use the **same** function |
| `PartyId` (`uint`) | `partyId` (`int`) | reject negative values |
| `PartyType` | person with ssn → Person; `ssn == ""` → SelfIdentifiedUser; org → Organization; system user → SystemUser (optional) | — |
| `ExternalUrn` | — | `urn:altinn:person:identifier-no:{ssn}` / `urn:altinn:organization:identifier-no:{orgNo}` (`PartyExternalRefUrn.PersonId/OrganizationId.Create`); SI: none (not confirmed what prod uses) |
| `DisplayName` | names / `name` | person: `"First Middle Last"` (production A2 import [`Host/PartyImport/A2/A2PartyImportService.cs`](https://github.com/Altinn/altinn-register/blob/f6b5c6034609da6b69a1ffdf8ef3b5265768f0f0/src/apps/Altinn.Register/src/Altinn.Register/PartyImport/A2/A2PartyImportService.cs), `MapPersonName`); org: `name` |
| `PersonIdentifier`, `OrganizationIdentifier` | `ssn`, `orgNumber` | **mod-11 validated** |
| `CreatedAt`, `ModifiedAt` | — | fixed timestamp (for example the Unix epoch or the test-data load time); keep stable across reloads |
| `IsDeleted`, `DeletedAt` | — (old V1 `isDeleted` only in built-in Party JSON) | `false`, `Null` |
| `VersionId` | — | deterministic, for example by ordinal over (party type, partyId); streams depend on monotonicity |
| `OwnerUuid` | — | `Null`; system user → owning org's uuid |
| `UserIds`, `Usernames` (`PartyHistoricalAggregate`) | person `userId`, `userName` | `CreateCurrent(userId)`; orgs: empty |

### Person — [`PersonRecord.cs`](https://github.com/Altinn/altinn-register/blob/f6b5c6034609da6b69a1ffdf8ef3b5265768f0f0/src/apps/Altinn.Register/src/Altinn.Register.Core/Parties/Records/PersonRecord.cs)

| Production | Localtest | Note |
| --- | --- | --- |
| `Source` | — | `PersonSource.NationalPopulationRegister` |
| `FirstName`, `MiddleName`, `LastName` | same | — |
| `ShortName` | — | A2 convention is the A2 `party.Name` ([`A2PartyImportService.cs`](https://github.com/Altinn/altinn-register/blob/f6b5c6034609da6b69a1ffdf8ef3b5265768f0f0/src/apps/Altinn.Register/src/Altinn.Register/PartyImport/A2/A2PartyImportService.cs), `ShortName = shortName ?? displayName`). **V1 `Name` uses `ShortName` if set** (`V1PartyMapper.ToV1Person`). Localtest uses `ShortName = DisplayName` |
| `Address` (`StreetAddressRecord`: municipalNumber, municipalName, streetName, houseNumber, houseLetter, postalCode, city) | `address*` fields | 1:1 |
| `MailingAddress` (address, postalCode, city) | `mailingAddress`, `mailingPostalCode`, `mailingPostalCity` | 1:1 |
| `DateOfBirth` | — | derive from ssn exactly like production `CalculateDateOfBirth` ([`A2PartyImportService.cs:471-515`](https://github.com/Altinn/altinn-register/blob/f6b5c6034609da6b69a1ffdf8ef3b5265768f0f0/src/apps/Altinn.Register/src/Altinn.Register/PartyImport/A2/A2PartyImportService.cs#L471-L515): handles +80 test month, +40 D-number) |
| `DateOfDeath` | — | `Null` |

### Organization — [`OrganizationRecord.cs`](https://github.com/Altinn/altinn-register/blob/f6b5c6034609da6b69a1ffdf8ef3b5265768f0f0/src/apps/Altinn.Register/src/Altinn.Register.Core/Parties/Records/OrganizationRecord.cs)

| Production | Localtest | Note |
| --- | --- | --- |
| `Source` | — | `OrganizationSource.CentralCoordinatingRegister` |
| `UnitStatus` | `unitStatus` | default `"N"` when absent (not confirmed what prod defaults) |
| `UnitType` | `unitType` | the built-in data has inconsistent values ([`AppTestDataModel.cs:131`](https://github.com/Altinn/altinn-studio/blob/447e53eb9797d4fffe63d0c61d05a1f692b4ec48/src/Runtime/localtest/src/Services/TestData/AppTestDataModel.cs#L131) comment) |
| `TelephoneNumber`, `MobileNumber`, `FaxNumber`, `EmailAddress`, `InternetAddress` | `telephoneNumber`, `mobileNumber`, `faxNumber`, `eMailAddress`, `internetAddress` | 1:1 |
| `MailingAddress`, `BusinessAddress` | `mailing*`, `business*` | 1:1 |
| `ParentOrganizationUuid` | `parentPartyId` | resolve parent's uuid; **also** synthesize role assignment below |

### External role assignments — [`PartyExternalRoleAssignmentRecord.cs`](https://github.com/Altinn/altinn-register/blob/f6b5c6034609da6b69a1ffdf8ef3b5265768f0f0/src/apps/Altinn.Register/src/Altinn.Register.Core/Parties/Records/PartyExternalRoleAssignmentRecord.cs) / contract [`ExternalRoleAssignment.cs`](https://github.com/Altinn/altinn-register/blob/f6b5c6034609da6b69a1ffdf8ef3b5265768f0f0/src/pkgs/Altinn.Register.Contracts/src/Altinn.Register.Contracts/ExternalRoleAssignment.cs)

| Production | Localtest source | Synthesis |
| --- | --- | --- |
| sub-unit → main-unit link | `orgs[].parentPartyId` | `{source: ccr, identifier: "hovedenhet", from: child, to: parent}`. Use `ikke-naeringsdrivende-hovedenhet` for `AAFY` children (from the CCR role semantics in [`v0.18`](https://github.com/Altinn/altinn-register/tree/f6b5c6034609da6b69a1ffdf8ef3b5265768f0f0/src/apps/Altinn.Register/src/Altinn.Register.Persistence/Migration/v0.18-role-identifiers); not confirmed). This is what drives `IncludeSubUnits`/`ReplaceWithMainUnits` |
| CCR role holder (for example daglig leder) | `persons[].partyRoles[orgPartyId][].value` when the code is a CCR role code (`DAGL`, `LEDE`, `MEDL`, `REGN`, `REVI`, `KOMP`…, matched against the role definitions' `Code`) | `{source: ccr, identifier: lookup(code) e.g. "daglig-leder", from: org uuid, to: person uuid}`. The direction is from the organization to the holder, as in [`V2/PartyController.cs:318-356`](https://github.com/Altinn/altinn-register/blob/f6b5c6034609da6b69a1ffdf8ef3b5265768f0f0/src/apps/Altinn.Register/src/Altinn.Register/Controllers/V2/PartyController.cs#L318-L356) (`holders/ccr/daglig-leder`) |
| Name / Description | role definition table | — |
| Event stream `ExternalRoleAssignmentEvent` (`VersionId`, `Type`, `RoleSource`, `RoleIdentifier`, `ToParty`, `FromParty`) | — | one "added" event per synthesized assignment |

Role `type` in test data is `"altinn"`/`"Altinn"` for both Altinn 2 roles (`A0237`, `UTINN`, `PRIV`…) and CCR
codes (`DAGL`, `REGNA`, `LEDE`). Only codes that match a CCR definition become external role assignments. The rest stay
localtest authorization data.

### Localtest fields with no production Register home

| Field | Where it belongs |
| --- | --- |
| `persons[].customClaims` | localtest authentication |
| `persons[].partyRoles` (non-CCR codes) | localtest authorization (Altinn 2 roles) |
| `persons[].email`, `telephoneNumber`, `mobileNumber`, `language` | Profile (production Register persons have no contact data) |
| `systems[].name`, `systemUsers[].actions` | Authentication and authorization. A system user can optionally become a `SystemUserRecord` party (uuid = `id`, owner = org, `SystemUserType`) |

### Production fields with no localtest source

`createdAt`, `modifiedAt`, `versionId`, `isDeleted`, `deletedAt`, `dateOfBirth` (derivable), `dateOfDeath`, `shortName`,
person and organization `source`, `ownerUuid`, self-identified `email`/`extRef`/`selfIdentifiedUserType`, external-role
source/identifier (derivable from codes), and guardianship (`cra`) roles.

## 4. Auth

Production policies ([`RegisterHost.cs:165-176`](https://github.com/Altinn/altinn-register/blob/f6b5c6034609da6b69a1ffdf8ef3b5265768f0f0/src/apps/Altinn.Register/src/Altinn.Register/RegisterHost.cs#L165-L176)):
- `InternalOrPlatformAccess`: `InternalScopeOrAccessTokenRequirement("altinn:register/partylookup.admin")`
  ([`Host/Authorization/InternalScopeOrAccessTokenRequirement.cs:12-28`](https://github.com/Altinn/altinn-register/blob/f6b5c6034609da6b69a1ffdf8ef3b5265768f0f0/src/apps/Altinn.Register/src/Altinn.Register/Authorization/InternalScopeOrAccessTokenRequirement.cs#L12-L28)). It implements **both**
  `IAccessTokenRequirement` (handled by `AccessTokenHandler`: a valid `PlatformAccessToken` header signed by a platform
  or app certificate from Key Vault) and `IScopeAccessRequirement` (handled by PEP's `ScopeAccessHandler`: the scope
  claim). Either handler succeeding satisfies it.
- `PlatformAccess`: `AccessTokenRequirement`.
- `AuthorizationLevel2`: `urn:altinn:authlevel` ∈ {2,3,4}.
- V1 `parties/{id}` and `byuuid` additionally require an authenticated user. For non-org callers they check
  `urn:altinn:userid` and call Authorization `parties/{id}/validate` ([`PartiesController.cs:409-435`](https://github.com/Altinn/altinn-register/blob/f6b5c6034609da6b69a1ffdf8ef3b5265768f0f0/src/apps/Altinn.Register/src/Altinn.Register/Controllers/PartiesController.cs#L409-L435)).
