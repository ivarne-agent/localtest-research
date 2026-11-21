# Authentication review (2026-10-19, updated 2026-10-20)

Component: [`../components/authentication/`](../components/authentication/). The review led to the move of the identity
fakes into the localtest app; fixes and the move landed in `28d8fe1`, `1485935` and `180fd3c`.

> **Since this review:** Profile is production Profile, the profile component (task 14), not the register component's
> `internal/user`. The pin is `3d518103` since 2026-10-20. Finding 8's local copy of the org list was decided against
> (TODO.md task 3, won't do, 2026-10-20: the stack may read altinncdn.no). The fixed findings are removed here.

## Summary

The localtest Authentication was production Authentication plus about 1,600 lines of fakes, most of them standing in
for systems outside Authentication: ID-porten (with unsigned tokens and a validator that skipped the signature),
Maskinporten, Profile and the old localtest's `/Home` helpers. Those moved out: ID-porten, Maskinporten and `/Home` to
the localtest app, Profile to its own component. Its own OIDC client, token validation, Profile client and token
exchanges run.

## Update 2026-10-20: OIDC provider for registered clients (TODO.md task 2)

- Four more in-memory repositories (`IOidcServerClientRepository`, `ILoginTransactionRepository`,
  `IAuthorizationCodeRepository`, `IRefreshTokenRepository`) mirror production's SQL, so `authorize` for a registered
  client, the code exchange, refresh and logout run production code. Two clients are seeded from configuration
  (`localtest-smoke`, `arbeidsflate-localtest`; `fakes/LocaltestOidcClients.cs`). No new directive site.
- The code-flow tokens carry `pid`; the cookie JWT does not, by production design. The "pid is lost" finding in
  `planned-components/dialogporten/arbeidsflate.md` section 3.4 was made on the cookie JWT.
- Open, production behaviour mirrored: logout takes the session from the cookie only (Authentication cannot use its
  own `id_token_hint`); `post_logout_redirect_uri` is never honoured; a refresh family revoked by reuse detection
  cannot be recreated for the same session (500 at the token endpoint). See the component README, "Differences from
  production and known gaps".

## Vendored code

- Pin at the review: `Altinn/altinn-auth` `392f9578` (now `3d518103`).
- Fidelity: `git archive 392f9578` of the copied paths (the app, `src/pkgs/JWTCookieAuthentication`, `.editorconfig`,
  `global.json` and the `Directory.*` files at `src/`, `src/apps/`, `src/pkgs/`), `diff -rq`: only `UPSTREAM.md` and
  the two directive files differ. Upstream has a file named `TokenClientAuthType .cs` (with a space), which breaks
  unquoted path lists; `UPSTREAM.md` warns about it.
- Directive sites at the review (the component README has the current list):
  1. `AuthenticationHost.cs`: `#if LOCALTEST AddLocaltestAuthentication(builder)` before the persistence layer.
  2. `Controllers/AuthenticationController.cs`, `IsSafeSameOrSubdomainHttps`: production first, `#else` also accepts
     plain http for `goTo`.

## Dockerfile

Mirrors upstream's `src/apps/Altinn.Authentication/Dockerfile` since `28d8fe1`: pinned Alpine digests, publish from
the host folder, the non-root `dotnet` user (uid 1000), only `vendor/src` in the build as upstream copies `src/`.
Deviations marked `localtest:`; the service listens on 5101, the port the stack uses (upstream exposes 5040).
altinn-auth's `docker-bake.hcl` builds from shared `containers/` files, but its default target list is empty, so the
classic Dockerfile is the reference. Whether production images come from it is decided in Azure DevOps: not verified.

## What the fakes replace now

| Production | Localtest |
| --- | --- |
| Postgres (sessions, upstream login transactions, unregistered client requests) | `fakes/Persistence/`, in memory |
| Postgres health check | Removed from the health checks |
| Key Vault keys for incoming platform tokens | The shared test certificate for every issuer |
| `SigningKeysRetriever` (https only, 12 h cache) | `LocaltestSigningKeysRetriever`: plain http, no cache |
| ID-porten | Configuration → the localtest app's fake ID-porten (signed tokens, PKCE) |
| Maskinporten metadata | Configuration → the localtest app's fake Maskinporten |
| Profile | Configuration → the profile component's `internal/user` (production Profile) |

## Differences from production

| Area | Production | Localtest |
| --- | --- | --- |
| Identity provider | ID-porten (or another configured provider) | The fake ID-porten's picker; `amr` is `TestID`; `sub` is a stable pairwise hash |
| Sessions | Postgres | Memory: a restart signs everyone out |
| Org lookup in `exchange/maskinporten` | `altinncdn.no` | The same; needs internet |
| Platform token keys | Per issuer | One certificate for every issuer |
| ServiceDefaults environment | From the deployment | `UNKNOWN`, deliberately |
| `ASPNETCORE_ENVIRONMENT` | Production | `Development`: developer exception page, http metadata allowed |

## Findings

Findings 1 to 6 were fixed and are removed from this record.

7. The level-to-acr table is duplicated: Authentication's `Login/LocaltestAuthLevels.cs` (configuration) and the
   localtest app's `IdPorten/AuthLevels.cs` (picker). Open, deliberate; each file points at the other.
8. `exchange/maskinporten` needs `altinncdn.no` for the org code. Open; a local copy of the org list served by the
   localtest app would remove the internet dependency for Authentication, Storage and Events.
