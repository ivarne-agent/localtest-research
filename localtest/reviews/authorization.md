# Authorization (PDP) review (2026-10-20)

> **Status (2026-11-21):** findings 1 to 8 and 10 were fixed on 2026-10-20 and are removed from this record, as are
> the review's summary, vendored-code, drift, Dockerfile and verification sections (all about the pin `392f9578` and the
> old Dockerfile). Since then: the Profile PIP fake and `RegisterLocaltestClient` are gone (production `ProfileWrapper`
> calls the profile component, task 14); the Resource Registry stand-in is gone (task 5b); `LocaltestPolicyRetrievalPoint`,
> `NoOedRoleAssignments` and `NoopEventsQueueClient` became directives or production code (task 63). Their rows are
> removed below; the current list is the component README's "Fakes". Kept: finding 9, and the fakes and differences
> tables, which `../upstreaming/authorization.md` cites.

## Fakes and what they replace

| File | Replaces (production) | Category | Could it be production code? |
| --- | --- | --- | --- |
| `fakes/LocaltestAuthorizationExtensions.cs` | DI composition: `RemoveAll` and re-add of the registrations below, configuration defaults (platform URLs, 1-minute caches, prod feature flags), audit flags forced off, JWT cookie metadata address re-applied, `AccessTokenGenerator` instead of `DevAccessTokenGenerator` | glue | n/a |
| `fakes/LocaltestAuthorizationOptions.cs` | `Localtest:Authorization` settings | glue | n/a |
| `fakes/Policies/LocaltestPolicyRepository.cs` | `IPolicyRepository` (`PolicyRepository` over Azure Blob `metadata` and `delegationpolicies`, versions, leases) | Azure Blob | No, Blob is excluded by the rules. The file store is the right choice. Leases are no-ops, so `WritePolicyConditionallyAsync` never conflicts. |
| `fakes/Policies/LocaltestResponse.cs` | `Azure.Response` for the fake writes | Azure SDK shim | n/a |
| `fakes/Infrastructure/LocaltestPublicSigningKeyProvider.cs` | `IPublicSigningKeyProvider` (Key Vault certificates per issuer) | Key Vault | No. It returns the shared test certificate for every issuer. |
| `fakes/Controllers/LocaltestDecisionController.cs` | (none) `GET authorization/api/localtest/decision` (anonymous; builds a PEP-style request and posts it to the production `decision`) and `POST …/localtest/refresh` (invalidates the seed and runs `MemoryCache.Compact(1.0)`) | localtest-only API | n/a |

Kept production (from reading `Program.cs` and the overrides): `ContextHandler`, `DelegationContextHandler`, `PolicyAdministrationPoint`,
`RegisterService` (Register v1), `InstanceMetadataRepository` (Storage authinfo), `AccessManagementWrapper`,
`AccessListAuthorization`, `RolesWrapper` (SBL bridge, which gets a 404 at the proxy and so returns an empty list), `AccessTokenHandler`,
`AccessTokenGenerator`, `EventLogService`, and the JWT cookie scheme.

## Differences from production

| Area | Production | Localtest |
| --- | --- | --- |
| App policy source | Azure Blob `metadata/{org}/{app}/policy.xml`, written by Designer at deploy | File volume `policy-store`, written by the same production `POST policies` endpoint from `run-app.sh`. Editing `policy.xml` does nothing until it is pushed again. |
| Policy cache | `PolicyCacheTimeout` 10 min (appsettings) | App policy re-read from disk on every decision, so a new push applies at once |
| Role, main-unit and key-role caches | 5 min | 1 min, cleared by `POST authorization/api/localtest/refresh` |
| Resource Registry | Real registry: every resource, access lists | The Resource Registry component through the production wrapper: app resources, the seeded `altinn_keyrole_access`, access lists from the registry (empty unless the Register has lists) |
| OED (dødsbo) roles | External API | Always none |
| Audit log | `FeatureManagement:AuditLog=true`, Azure Queue | Off, dropped |
| Platform access tokens | Per-issuer Key Vault certificates | One shared test certificate accepted for every issuer |
| Errors | `UseExceptionHandler("/authorization/api/v1/error")` (ProblemDetails) | `UseDeveloperExceptionPage` and `IdentityModelEventSource.ShowPII = true` (Development) |
| OpenID metadata | HTTPS required | `RequireHttpsMetadata=false` (Development), through `http://local.altinn.cloud:8000` |
| Logging | Application Insights | Console at Information (the image's default since finding 8; `appsettings.Development.json` alone says Debug) |
| Feature flags | prod `environment.env` | Same values, except `AuditLog`. `AccessManagementAsPipForRoles` and `GeneralSettings:UseStorageApiForInstanceAuthInfo` are left out, but grep finds no code that reads them at the pin, and the same is true of `AccessManagementAuthorizedParties`, which *is* set. No effect. |
| Extra endpoints | none | Anonymous `authorization/api/localtest/decision` and `/refresh` |

## Findings

9. **Policy-store writes from two processes are not serialised.** `LocaltestPolicyRepository` uses a per-process
   `SemaphoreSlim`. Access Management's `LocaltestFilePolicyRepository` writes the same volume. The leases that production
   uses for delegation policies are no-ops (`TryAcquireBlobLease` returns a fresh GUID, and `WritePolicyConditionallyAsync`
   ignores the lease). In practice the PDP writes only `metadata/` and AM writes `delegationpolicies/`, so they do not overlap
   today. Also, two near-identical file repositories exist: the PDP's selects the container with `Contains("delegationpolicy.xml")`,
   as production does, while AM's uses `EndsWith`. Fix: none needed now. Consider sharing one implementation. Severity: low.
