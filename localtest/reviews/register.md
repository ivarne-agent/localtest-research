# Register review (2026-10-19, updated 2026-10-20)

Component: [`../components/register/`](../components/register/). Fixes landed in `0c6f093`, `d5c6b2d` and `7d7597d`.

> **Since this review:** the Register no longer answers Profile (task 14: production Profile is its own component,
> [`../components/profile/`](../components/profile/README.md)); the Profile rows and findings are removed here. Added
> since: the KRR stand-in `register/api/localtest/krr/rest/v2/personer` (task 7) and the schema v3 seed fields (task
> 18), see the component README.

## Summary

The localtest Register is production Altinn Register with its Postgres persistence replaced by a read-only in-memory
snapshot built from `testdata/testData.json` plus the test data apps register. The swap goes through one 3-line
`LOCALTEST` hook; everything else is DI and configuration. The Dockerfile mirrors upstream's.

## Vendored code

- Pin: `Altinn/altinn-register` `f6b5c603` (main). Upstream `main` has not moved since (checked 2026-10-20). The
  `src/apps/Altinn.Register` folder in `Altinn/altinn-auth` is a skeleton without controllers; the move into
  altinn-auth (altinn-auth#4056) is still open, so `altinn-register` stays the source.
- Fidelity: `git archive f6b5c603` of the copied paths, `diff -rq`: only `UPSTREAM.md` and `RegisterHost.cs`
  differ. The upstream `Dockerfile` and `.dockerignore` were added unmodified in `0c6f093`.
- Directive site: `RegisterHost.cs`, after the production persistence block: `#if LOCALTEST AddLocaltestRegister(builder)`.

## Dockerfile

Mirrors upstream's since `d5c6b2d`: pinned `sdk`/`aspnet` `10.0-alpine` digests, `build` and `publish`, `tzdata`
(production's `CcrService` resolves `Europe/Oslo`), the non-root `dotnet` user (uid 1000), `/tmp/logtelemetry`.
Deviations marked `localtest:`: the build context is the component folder with `vendor/` as upstream's context, and
the environment.

## Fakes and what they replace

| Production | Localtest (`fakes/Altinn.Register.Localtest/`) |
| --- | --- |
| Postgres persistence (`IPartyPersistence`, `IPartyExternalRolePersistence`) | Read-only in-memory snapshot (`RegisterStore`, swapped atomically by `RegisterStoreProvider`) |
| External role definitions in Postgres | `StaticExternalRoleDefinitionPersistence` from an embedded JSON |
| Rate limiter on Postgres | `InMemoryRateLimitProvider` |
| Key Vault keys for platform tokens | The shared test certificate for every issuer |
| MassTransit, import jobs, leases, CCR federation | Off (`Altinn:IsTest=true`); their DI dependencies throw if anything asks for them |
| A2 bridge for the v1 endpoints | Off (`Altinn:register:ApiSource:Default=DB`) |
| — | Localtest-only API `register/api/localtest/` (test users, organisations, app test-data registration) |

## Differences from production

| Area | Production | Localtest |
| --- | --- | --- |
| Writes | Upserts, role updates, ID-porten e-mail and edu users | `NotSupported`; edit `testData.json` and refresh |
| Change streams | Append-only, version ids only grow | Version ids restart at 1 on every rebuild; role events are only "Added". Access Management's localtest refresh re-reads everything and prunes, which covers it |
| ServiceDefaults environment | From the deployment | `UNKNOWN` (deliberately not `LOCAL`, which would fetch platform tokens remotely) |
| `ASPNETCORE_ENVIRONMENT` | Production | `Development`: developer exception page |

## Findings

Findings 2 to 8 were fixed and are removed from this record.

1. The `Altinn:LocalDev` default never reached ServiceDefaults (added after `AltinnHost` read its settings; the log
   says `Environment: UNKNOWN`). `UNKNOWN` is the right mode, so the default was removed and the comment and README
   say why. Fixed. Raising a configuration switch for the token provider with the auth team is worth it only when a
   component needs `LOCAL` behaviour.
