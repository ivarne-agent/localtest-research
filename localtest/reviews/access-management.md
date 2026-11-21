# Access Management review (2026-10-20)

> **Superseded (2026-10-28/29, tasks 60, 62 and 63):** `Database/LocaltestDatabase.cs` is gone: the roles and
> `authorizationdb` come from the stack Postgres image's init script `45-access-management.sh`, with generated passwords
> (task 62), and `Program.cs` no longer calls it. `Infrastructure/LocaltestTokenGenerator.cs` is gone: the vendored
> Integration.Platform lib's `TestTool` generator signs with the production `IAccessTokenGenerator` through two directives
> (task 63). Their rows are removed from the fakes table below.

> **Superseded (2026-10-21):** compose was replaced by studioctl's `localtest-v2` runtime on 2026-10-20; finding 14's
> start order is now studioctl's: Postgres, the Register, the Resource Registry and, since task 14, the profile
> component, whose production Profile answers Access Management's `internal/user` calls. The one-time
> `drop database authorizationdb` in the README concerns only Postgres volumes from before task 5b.

> **Status (2026-11-21):** findings 1 to 9, 11 and 12 were fixed on 2026-10-20 and are removed from this record, as
> are the review's summary, vendored-code, drift, Dockerfile and verification sections (all about the pin `392f9578` and
> the old Dockerfile). Kept: 10 and 13 (documented in the README's known gaps), 14, and the fakes and differences
> tables, which `../upstreaming/access-management.md` cites. Since task 5b (2026-10-20) the Resource Registry stand-ins
> are gone: the production clients call the Resource Registry component.

## Fakes and what they replace

| File (`fakes/`) | Replaces | Could it be production code instead? |
| --- | --- | --- |
| `LocaltestAccessManagementExtensions.cs` | Deployment configuration (connection strings, platform endpoints, OIDC issuer, feature flags) and the DI replacement hook | Configuration only. It could live in compose env vars instead, but code defaults are fine. |
| `LocaltestAccessManagementOptions.cs` | – (localtest settings) | – |
| `Policies/LocaltestPolicyFactory.cs`, `Policies/LocaltestFilePolicyRepository.cs` | `IPolicyFactory`/`PolicyRepository` over three Azure Blob accounts (`delegationpolicies`, `metadata`, `resourceregistry`), with blob versioning and leases | Only with Azurite, which the project rules out. Path resolution copies production `PolicyFactory`. Missing blobs return an empty stream as production does. The lease is non-exclusive; a process-wide write lock serialises writes. |
| `Infrastructure/LocaltestPublicSigningKeyProvider.cs` | `IPublicSigningKeyProvider` (Key Vault) | Same pattern as the other components. Production `AccessTokenHandler` validates for real. |
| `Infrastructure/LocaltestOidcMetadata.cs` | – (pre-registers an http-allowing metadata manager in production `ConfigurationMangerUtil` for http `OidcProviders`) | Needed because the localtest issuer is plain http. A transport-only change. |
| `Infrastructure/LocaltestStartupLogger.cs` | – (logs effective feature flags and their providers) | Diagnostics only |
| `Sync/LocaltestRefreshService.cs` | Periodic Register sync, plus data production gets from Altinn 2/ER (own-party roles, Altinn 2 codes, access packages from `testData.json`) | Partly production: reruns `RegisterHostedService` and `ResourceSyncService` unchanged, then writes through `IAssignmentService`. The seed-specific part has no production analogue. |
| `Controllers/LocaltestRefreshController.cs` | – (anonymous `POST accessmanagement/api/localtest/refresh`, the app runner's hook) | – |

Not faked, handled by configuration: lease (no blob endpoint → production `NoopLeaseService`), outbox (handler and reaper flags off), periodic Register and Resource Registry sync (off), Application Insights (off in Development and through `DisableApplicationInsights`). There is no MassTransit or Service Bus in this host. SBL bridge clients (`AltinnRolesClient`, `PartiesClient`, `DelegationRequestProxy`) are neither faked nor routed: `http://local.altinn.cloud:8000/sblbridge/…` returns 404.

## Differences from production

| Area | Production | Localtest | What an app developer sees |
| --- | --- | --- | --- |
| Init/migrations | Separate `RunInitOnly` job with the admin connection; the app does not re-init | Every start: ensure db/roles, EF migrate, static ingest, Register import, refresh | Slower start. Data is kept across restarts on the `postgres-data` volume and is not reset. |
| DB privileges | Split admin/app roles | Both roles are superusers | Privilege or grant bugs are hidden |
| Parties and roles | Continuous Register sync plus Altinn 2/ER | Register import at start and on refresh; roles, Altinn 2 codes and packages from `testData.json` | Changes appear only after `refresh`. Unknown codes (for example `ECKEYROLE`) are skipped with a log line. |
| Resources | Resource Registry (all resource types, subject index, rights, consent templates) | The Resource Registry component through the production clients: app resources with a pushed policy plus its seeded non-app resources, read from the `updated` feed from the epoch on every refresh (the localtest lease keeps no `since`) | Resources and role/package links appear after the refresh that follows an app push. Apps without a policy have no subject pairs and so no `dbo.resource` row. Provider rows are the real service-owner list; `ttd` has no organisation number there. |
| Delegation policies | Azure Blob with versions and leases | Files in the `policy-store` volume, shared with the PDP | Same version semantics. No exclusive lease. |
| Platform tokens | Key Vault certificates | Shared test certificate | None |
| User tokens | HTTPS OIDC metadata | Plain-http metadata from the localtest authentication | None |
| Altinn 2/SBL bridge | Real | 404 | Any feature that consults Altinn 2 roles or key roles through SBL bridge fails or returns empty (not verified which endpoints) |
| Outbox notifications | On | Off | No notifications on delegation changes |
| Environment | `ASPNETCORE_ENVIRONMENT=Production`, `ALTINN_ENVIRONMENT` set | `Development`; ServiceDefaults environment `UNKNOWN` | Swagger UI, developer exception page, `ShowPII`, verbose EF SQL logging. `appsettings.Development.json` feature flags (`UseNewQueryRepo`, `UsingConnectionQueryOnly`, `RightsDelegationApi`), which may differ from the App Configuration flags production uses (not verified). |

## Findings

10. **Superuser roles hide privilege bugs.**
    - Where: `fakes/Database/LocaltestDatabase.cs:32-39` at the review; since task 62 the init script
      `postgres-init/45-access-management.sh`.
    - What: both production roles get `SUPERUSER`.
    - Why it matters: it is needed because the app connection runs EF migrations, but a missing grant in an upstream migration would pass locally.
    - Fix: run migrations with the admin role only, or accept the risk and say so in the README.
    - Severity: low.
13. **SBL bridge calls are silent 404s.**
    - Where: `LocaltestAccessManagementExtensions.cs:68,72`.
    - What: the plan's decision was "stub to empty", but no stub exists and the README does not mention it.
    - Fix: document it, or add empty stubs for `IAltinnRolesClient`/`IPartiesClient` if any app-relevant endpoint hits them.
    - Severity: low (not verified which endpoints are affected).
14. **No dependency on Storage at start.**
    - Where: `docker-compose.yml:116-120`.
    - What: the startup refresh builds app resources from Storage, but compose depends only on postgres and register. If Storage is not up, resources are empty until the next refresh. The code handles this with a warning.
    - Severity: low.
