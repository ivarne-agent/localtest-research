# Dialogporten adapter: research behind `localtest/components/dialogporten-adapter/` and the Storage change that feeds it

Implemented as task 10 (2026-10-21) in
[`../../localtest/components/dialogporten-adapter/`](../../localtest/components/dialogporten-adapter/README.md), with
Storage's side in [`../../localtest/components/storage/`](../../localtest/components/storage/README.md) ("Dialogporten
outbox"); [`../../localtest/upstreaming/dialogporten-adapter.md`](../../localtest/upstreaming/dialogporten-adapter.md)
lists what we propose upstream. What remains here is the research on upstream's code at `0a32985` (2026-10-20): the
transport alternatives weighed (2.2, the basis of the in-process transport item), how Storage authorizes the adapter's
calls (2.4) and the Register call (4).

## Pins

| Repo | Commit | What was read |
| --- | --- | --- |
| [`Altinn/altinn-dialogporten-adapter`](https://github.com/Altinn/altinn-dialogporten-adapter/tree/0a329856ba79101acdf54c29fd84a5063189a42d) | `0a32985` (main, 2026-10-08); origin/main `86364b8` (3 commits ahead: image and package bumps, two telemetry lines) | Whole `src/`, `Dockerfile`, `Directory.Build.props`, `global.json`, `README.md` |
| [`Altinn/altinn-storage`](https://github.com/Altinn/altinn-storage/tree/9e72a9f128debd7b9815b615d842a2d1a6d343c5) | `9e72a9f` = the commit vendored in [`localtest/components/storage/vendor`](../../localtest/components/storage/vendor/UPSTREAM.md) | `Program.cs`, outbox (`OutboxService`, `PgOutboxRepository`, `OutboxInsertRowFactory`, `OutboxEventSyncPolicy`, `WolverineSettings`), `StorageAccessHandler`, `ProcessAuthorizer`, `AuthorizationService`, the controllers the adapter calls; diffed against the vendored copy (identical except the two `LOCALTEST` sites) |
| [`Altinn/altinn-register`](https://github.com/Altinn/altinn-register/tree/f6b5c6034609da6b69a1ffdf8ef3b5265768f0f0) | `f6b5c60` = vendored pin | `RegisterHost.cs` policies, `DialogPortenController`, `V2/PartyController.Query`, `PartyUrn` |
| [`Altinn/altinn-auth`](https://github.com/Altinn/altinn-auth/tree/3d51810374b255aeaa179993e53864d122586a65) | `3d51810` = vendored Authentication pin | `AuthenticationController.ExchangeExternalSystemToken` (what the exchanged token carries), `OrganisationsService` |
| [`Altinn/dialogporten`](https://github.com/Altinn/dialogporten/tree/0946da81c676b928db98780afa01fe50943af609) | `0946da8` | `src/WebApiClient/*` (the `Altinn.ApiClients.Dialogporten` package the adapter uses at 1.118.0; HEAD is newer), `ClaimsPrincipalExtensions` |
| [`Altinn/altinn-apiclient-maskinporten`](https://github.com/Altinn/altinn-apiclient-maskinporten/tree/15d3c63a1f320816acccefd1f221d936ccb286db) | `15d3c63` | `IMaskinportenService`, `MaskinportenService`, `MaskinportenTokenHandler`, DI registration |

## 2. The message path from Storage to the adapter

### 2.2 Alternatives weighed

| | (a) Storage fake handler → production `POST syncDialog` | (b) Storage fake handler → localtest `POST api/localtest/enqueue` → adapter local queue (recommended) | (c) Azure Service Bus emulator |
| --- | --- | --- | --- |
| Storage change | fakes only: configuration + 1 handler (~120 lines) | the same handler, different URL | configuration only (`EnableSending`, connection string) but **not** in Development: the ASB branch needs a non-Development environment, and the storage container needs `Development` for http metadata and the local queues; a directive in `ConfigureWolverine` |
| Adapter change | `#if !LOCALTEST` around the ASB bootstrap and listeners (required in every option: `ConfigureAdapterDefaults` throws on an empty connection string, [`WolverineOptionsExtentions.cs:42`](https://github.com/Altinn/altinn-dialogporten-adapter/blob/0a329856ba79101acdf54c29fd84a5063189a42d/src/Altinn.DialogportenAdapter.Contracts/WolverineOptionsExtentions.cs#L42)); `#else` can be empty | the same `#else` with a named sequential local queue and a publish rule (3 lines), plus a ~12-line endpoint in `fakes/` | none in code; `WolverineSettings__ServiceBusConnectionString` with `UseDevelopmentEmulator=true` and the management string |
| Production retry/error policies (409, 410, 412, 422, `PartyNotFound`, 5xx indefinitely rescheduled, [`ServiceCollectionExtensions.cs:75-160`](https://github.com/Altinn/altinn-dialogporten-adapter/blob/0a329856ba79101acdf54c29fd84a5063189a42d/src/Altinn.DialogportenAdapter.WebApi/Common/Extensions/ServiceCollectionExtensions.cs#L75-L160)) | not applied: `syncDialog` calls the sync service directly ([`WebApplicationExtensions.cs:31-39`](https://github.com/Altinn/altinn-dialogporten-adapter/blob/0a329856ba79101acdf54c29fd84a5063189a42d/src/Altinn.DialogportenAdapter.WebApi/Common/Extensions/WebApplicationExtensions.cs#L31-L39)); a failure is a 500 to Storage's handler, which has to retry | applied (verified: a failing sync in the scratch run went through Wolverine's failure handling) | applied |
| Latency seen by Storage's sequential queue | the whole sync (several HTTP calls; up to the 15-minute Dialogporten client timeout) | milliseconds (202 Accepted) | milliseconds |
| Extra containers | 0 | 0 | 2 (`servicebus-emulator`, `mssql`, both `linux/amd64` only, see upstream [`docker-compose-service-bus.yml`](https://github.com/Altinn/altinn-dialogporten-adapter/blob/0a329856ba79101acdf54c29fd84a5063189a42d/docker-compose-service-bus.yml)); ~2 GB RAM; against the model's "no Azure dependencies" |
| Fidelity | production sync code, production HTTP endpoint | production sync code, production handler and policies, a localtest ingress into the queue | closest to production transport, at the highest cost |

Recommendation: **(b)**. The Storage handler is the same in (a) and (b), the adapter `#else` exists in both, and (b)
keeps the production handler, its policies and its asynchrony. The production `syncDialog` and
`syncDialog/simple/{partyId}/{instanceGuid}` endpoints stay as the manual re-sync tools (the smoke test and a future
inspection GUI use them). (c) is rejected unless the team wants to test the ASB mapper itself.

Nothing polls across components: Storage polls its own outbox table (production behaviour), the handler pushes, the
adapter's queue is in-process.

### 2.4 Storage endpoints the adapter uses, and their auth in the vendored Storage

The adapter presents the exchanged Altinn token with the scopes in
[`appsettings.json:12`](https://github.com/Altinn/altinn-dialogporten-adapter/blob/0a329856ba79101acdf54c29fd84a5063189a42d/src/Altinn.DialogportenAdapter.WebApi/appsettings.json#L12)
(`digdir:dialogporten.serviceprovider[.admin|.legacyhtml]`, `altinn:serviceowner/instances.read|write`,
`altinn:storage/instances.syncadapter`, `altinn:register/partylookup.admin`) plus `Ocp-Apim-Subscription-Key` (ignored
locally). Storage reads scopes from `urn:altinn:scope` or `scope`
([`AuthorizationService.cs:512-526`](https://github.com/Altinn/altinn-storage/blob/9e72a9f128debd7b9815b615d842a2d1a6d343c5/src/Storage/Authorization/AuthorizationService.cs#L512-L526));
the exchanged token carries `scope`.

| Adapter call ([`IStorageApi`](https://github.com/Altinn/altinn-dialogporten-adapter/blob/0a329856ba79101acdf54c29fd84a5063189a42d/src/Altinn.DialogportenAdapter.WebApi/Infrastructure/Storage/IStorageApi.cs#L9-L21), [`IApplicationsApi`](https://github.com/Altinn/altinn-dialogporten-adapter/blob/0a329856ba79101acdf54c29fd84a5063189a42d/src/Altinn.DialogportenAdapter.WebApi/Infrastructure/Storage/IApplicationsApi.cs#L8-L12)) | Storage authorization | With the sync-adapter scope |
| --- | --- | --- |
| `GET storage/api/v1/instances/{p}/{g}` | `[Authorize]`, then an explicit scope check **before** the PDP ([`InstancesController.cs:271`](https://github.com/Altinn/altinn-storage/blob/9e72a9f128debd7b9815b615d842a2d1a6d343c5/src/Storage/Controllers/InstancesController.cs#L271)) | served, no PDP, deleted data elements included |
| `GET .../events?eventTypes=…` | policy `POLICY_INSTANCE_READ` → `StorageAccessHandler`, which succeeds at once for `read`/`write`/`delete` when the scope is present ([`StorageAccessHandler.cs:84-88`](https://github.com/Altinn/altinn-storage/blob/9e72a9f128debd7b9815b615d842a2d1a6d343c5/src/Storage/Authorization/StorageAccessHandler.cs#L84-L88), [`:202-216`](https://github.com/Altinn/altinn-storage/blob/9e72a9f128debd7b9815b615d842a2d1a6d343c5/src/Storage/Authorization/StorageAccessHandler.cs#L202-L216)); route [`InstanceEventsController.cs:136-137`](https://github.com/Altinn/altinn-storage/blob/9e72a9f128debd7b9815b615d842a2d1a6d343c5/src/Storage/Controllers/InstanceEventsController.cs#L136-L137) | served |
| `PUT .../datavalues` (writes `dialog.id`) | `[Authorize]` + `ProcessAuthorizer.AuthorizeDataValuesUpdate`, which bypasses for the scope ([`ProcessAuthorizer.cs:53-55`](https://github.com/Altinn/altinn-storage/blob/9e72a9f128debd7b9815b615d842a2d1a6d343c5/src/Storage/Authorization/ProcessAuthorizer.cs#L53-L55), [`:77-84`](https://github.com/Altinn/altinn-storage/blob/9e72a9f128debd7b9815b615d842a2d1a6d343c5/src/Storage/Authorization/ProcessAuthorizer.cs#L77-L84)); route [`InstancesController.cs:1074`](https://github.com/Altinn/altinn-storage/blob/9e72a9f128debd7b9815b615d842a2d1a6d343c5/src/Storage/Controllers/InstancesController.cs#L1074) | served |
| `DELETE storage/api/v1/sbl/instances/{p}/{g}?hard=false` (the inbox's delete action) | `POLICY_INSTANCE_DELETE` → the same bypass; route [`MessageboxInstancesController.cs:371-372`](https://github.com/Altinn/altinn-storage/blob/9e72a9f128debd7b9815b615d842a2d1a6d343c5/src/Storage/Controllers/MessageboxInstancesController.cs#L371-L372) | served; the soft delete is a mutation with a `Deleted` event, so it feeds the outbox (urgent) and the dialog follows |
| `GET storage/api/v1/applications/{org}/{app}` | `[AllowAnonymous]` ([`ApplicationsController.cs:86-87`](https://github.com/Altinn/altinn-storage/blob/9e72a9f128debd7b9815b615d842a2d1a6d343c5/src/Storage/Controllers/ApplicationsController.cs#L86-L87)) | served once the app runner has pushed the metadata; 404 before (the adapter then throws `UnreachableException`) |
| `GET .../texts/{nb,nn,en}` (the adapter asks for all three, tolerates 404, [`IApplicationRepository.cs:45-59`](https://github.com/Altinn/altinn-dialogporten-adapter/blob/0a329856ba79101acdf54c29fd84a5063189a42d/src/Altinn.DialogportenAdapter.WebApi/Infrastructure/Storage/IApplicationRepository.cs#L45-L59)) | `[Authorize]` only ([`TextsController.cs:69-74`](https://github.com/Altinn/altinn-storage/blob/9e72a9f128debd7b9815b615d842a2d1a6d343c5/src/Storage/Controllers/TextsController.cs#L69-L74)) | served |

The scope string is `GeneralSettings:InstanceSyncAdapterScope`, `altinn:storage/instances.syncadapter` in the vendored
[`appsettings.json:30`](https://github.com/Altinn/altinn-storage/blob/9e72a9f128debd7b9815b615d842a2d1a6d343c5/src/Storage/appsettings.json#L30).
The vendored Storage therefore serves everything the adapter needs with the token the adapter will present; no PDP
policy, role or delegation is involved. The response `selfLinks.platform` values are built from
`GeneralSettings:Hostname` as `https://platform.{host}/storage/api/v1/…`
([`InstancesController.cs:79`](https://github.com/Altinn/altinn-storage/blob/9e72a9f128debd7b9815b615d842a2d1a6d343c5/src/Storage/Controllers/InstancesController.cs#L79);
the `https://platform.` prefix is inside `Altinn.Platform.Storage.Interface`'s `SetPlatformSelfLinks`, decompiled from
4.7.2), which the adapter's directive sites in `StorageDialogportenDataMerger.cs` handle.

## 4. Register

The vendored Register (pin `f6b5c60`) serves the adapter's only Register call,
`POST register/api/v1/dialogporten/parties/query`
([`IRegisterApi.cs:7-8`](https://github.com/Altinn/altinn-dialogporten-adapter/blob/0a329856ba79101acdf54c29fd84a5063189a42d/src/Altinn.DialogportenAdapter.WebApi/Infrastructure/Register/IRegisterApi.cs#L7-L8)),
as production code: [`DialogPortenController`](https://github.com/Altinn/altinn-register/blob/f6b5c6034609da6b69a1ffdf8ef3b5265768f0f0/src/apps/Altinn.Register/src/Altinn.Register/Controllers/DialogPortenController.cs#L16-L17)
(`[Authorize(Policy = "InternalOrPlatformAccess")]`, route `register/api/v{version}/dialogporten/parties`,
[`query`](https://github.com/Altinn/altinn-register/blob/f6b5c6034609da6b69a1ffdf8ef3b5265768f0f0/src/apps/Altinn.Register/src/Altinn.Register/Controllers/DialogPortenController.cs#L37-L45)
delegates to `V2.PartyController.Query`). The policy is scope `altinn:register/partylookup.admin` **or** a platform
access token ([`RegisterHost.cs:170-171`](https://github.com/Altinn/altinn-register/blob/f6b5c6034609da6b69a1ffdf8ef3b5265768f0f0/src/apps/Altinn.Register/src/Altinn.Register/RegisterHost.cs#L170-L171));
the adapter's scope list includes it. The adapter asks for `urn:altinn:party:id:{partyId}` (instance owner) and
`urn:altinn:user:id:{userId}` (actors of instance events) and maps the answer to `urn:altinn:person:identifier-no:`,
`urn:altinn:organization:identifier-no:` or the display-name URNs
([`IRegisterRepository.cs:77-86`](https://github.com/Altinn/altinn-dialogporten-adapter/blob/0a329856ba79101acdf54c29fd84a5063189a42d/src/Altinn.DialogportenAdapter.WebApi/Infrastructure/Register/IRegisterRepository.cs#L77-L86));
both URN kinds are in [`PartyUrn`](https://github.com/Altinn/altinn-register/blob/f6b5c6034609da6b69a1ffdf8ef3b5265768f0f0/src/pkgs/Altinn.Register.Contracts/src/Altinn.Register.Contracts/PartyUrn.cs#L17)
and the localtest in-memory persistence resolves party ids and user ids
([`InMemoryPartyPersistence.cs`](../../localtest/components/register/fakes/Altinn.Register.Localtest/Persistence/InMemoryPartyPersistence.cs)).
A party the Register does not know makes the adapter throw
`PartyNotFoundException`, rescheduled by its policy; with the seed's valid synthetic identifiers that only happens
for an instance owner outside `testData.json`.
