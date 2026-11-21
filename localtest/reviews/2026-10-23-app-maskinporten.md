# The apps' Maskinporten clients on localtest-v2 (task 43, 2026-10-23)

The question: do the monorepo app backend's (`src/App/backend`, `altinn-studio` `819ad7362e`) and app-lib 8's
(`app-lib-dotnet` `c3eaf6b3`; the sample app runs the released 8.12.15, and the files below are unchanged between
`v8.12.15` and that commit) `MaskinportenClient` and `AuthenticationTokenResolver` need any adaptation for
localtest-v2, at the default origin and at a custom one? The stack: studioctl's dev build from main (`/home/agent/sh`),
pin `sha-6fd85ef`, default group.

> **Status (2026-11-21):** acted on. The owner chose the switch to the proper fakes (TODO.md task 67, 2026-10-29): the
> runners write a local client and the exchange makes the app's org (67a, done), and the resolver changes are pull
> requests from the forks (67b monorepo, 67c app-lib-dotnet). The recommendation, the answers about the then-current
> state and the proof on the stack are removed from this record; the library behaviour and the switch below are what
> 67b and 67c change.

## How the libraries decide

`RuntimeEnvironment.IsLocaltestPlatform()` (both libraries, identical): true when `GeneralSettings:HostName`, port
stripped, is `local.altinn.cloud` or `altinn3local.no`. The runners set `HostName` to the public host
(`studioctl app env`: `local.altinn.cloud` at the default origin, `local.altinn.test` with `--host local.altinn.test`;
Aspire the same from `PublicHost`). `GetPlatformBaseUrl()` is the scheme, host and port of
`PlatformSettings:ApiStorageEndpoint`, so the short-cut's URL follows any origin; the *decision* does not.

`AuthenticationTokenResolver.GetAccessToken` (both): `AltinnToken` (service owner, `AuthenticationMethod.ServiceOwner()`
and every `StorageAuthenticationMethod.ServiceOwner()`) goes to `GET {platform}/Home/GetTestOrgToken?org=…&orgNumber=991825827&authenticationLevel=3&scopes=…`
when `IsLocaltestPlatform()`, else to `IMaskinportenClient.GetAltinnExchangedToken`. `MaskinportenToken` always goes to
`IMaskinportenClient.GetAccessToken`. The monorepo additionally rewrites `UserToken` to `ServiceOwner` inside a
workflow-engine callback, so the callbacks are service-owner requests.

Code that calls `IMaskinportenClient` directly, never through the resolver, always takes the real client:
`MaskinportenDelegatingHandler` (`UseMaskinportenAuthorisation`, `UseMaskinportenAltinnAuthorisation` on an app's own
`HttpClient`), `FiksIOMaskinportenClient`, and in app-lib 8 also `CorrespondenceAuthorisationFactory` (Correspondence
when the payload has no `AuthenticationMethod`), `LegacyMaskinportenTokenProvider` and eFormidling's status check.

The real client: `Authority` and `ClientId` from `MaskinportenSettings` (required), `jwk` or `jwkBase64`; audience =
the `issuer` of `{Authority}.well-known/oauth-authorization-server` (resolved with `new Uri(new Uri(Authority), …)`, so
an authority without a trailing slash resolves one level up, the fetch fails and the client falls back to
`Authority + "/"`, which the fake does not check); grant posted to `Authority.Trim('/') + "/token"`; exchange
`GET {PlatformSettings:ApiAuthenticationEndpoint}exchange/maskinporten` with the Maskinporten token, **without**
`test=true`.

Where the client's settings come from (at the review; since 67a the runners also write a local client and set
`AppSettings__RuntimeSecretsDirectory`):

| | Monorepo backend | app-lib 8 |
| --- | --- | --- |
| File | `$RUNTIME_APP_SECRETS_DIR/$RUNTIME_APP_SECRETS_MASKINPORTEN_FILENAME` (the runners set both; studioctl's directory `~/.altinn-studio/apps/<org>/<app>/secrets`) | `{AppSettings:RuntimeSecretsDirectory}/maskinporten-settings.json`, default `/mnt/app-secrets`; **the runners' variables are not read** |
| Who writes it | the developer, `studioctl app maskinporten set` (refuses a non-https authority) | nobody locally |
| Missing at start | `MaskinportenSettingsStartupCheck`: on localtest an Information line; elsewhere the options validation **stops the host** | nothing at start; the first use throws `OptionsValidationException` |
| Well-known refresh | `MaskinportenWellKnownRefreshService` skipped on localtest | on first use, cached one hour |

## Decision tables

What runs for each token kind, at the review (before 67a). "Short-cut" is `/Home/GetTestOrgToken`; "real client" is `MaskinportenClient`.

**Monorepo backend** (`src/App/backend`)

| Token | Default origin (`local.altinn.cloud`) | Custom host (`local.altinn.test`) |
| --- | --- | --- |
| Service owner through the resolver (`AltinnToken`: Storage, Register, Profile, … as the org; workflow-engine callbacks) | short-cut → `ttd`, Storage 200 | real client. No client stored: **app does not start**. A client against the fake: token `digdir`, Storage as `ttd` 403, instantiation 500 |
| `GetAltinnExchangedToken` direct (delegating handler) | real client: without a client `MaskinportenConfigurationException`; with a client against the fake `digdir` | same |
| `GetAccessToken` (Maskinporten token, through the resolver or direct) | real client, the stored client's authority (test Maskinporten for a real client) | same |

**app-lib 8** (8.12.15)

| Token | Default origin | Custom host |
| --- | --- | --- |
| Service owner through the resolver | short-cut → `ttd`, Storage 200 | real client, reads `/mnt/app-secrets`: `OptionsValidationException`; with `AppSettings:RuntimeSecretsDirectory` and a client against the fake: `digdir`, Storage as `ttd` 403 |
| `GetAltinnExchangedToken` direct (delegating handler, Correspondence's default authorisation, eFormidling) | real client; no client is ever read from studioctl's directory, so it fails | same |
| `GetAccessToken` | real client, same | same |

## Answers

**Task 15 (`Altinn.ApiClients.Maskinporten`).** The monorepo backend does not reference the package (no reference in
`src/App/backend`). **app-lib 8 does**: `Altinn.App.Core.csproj` references it (version 8.0.1) for the legacy
`IMaskinportenTokenProvider` / `MaskinportenJwkTokenProvider` (`AddMaskinportenJwkTokenProvider`) and the first
eFormidling status-check handler (`EformidlingStatusCheckEventHandler`, which takes `IMaskinportenService`). So the
brief's premise holds for the monorepo and not fully for app-lib 8. Task 15's change (configurable token and exchange
endpoints in the package) would let those legacy app-lib 8 paths point at the fake by settings; it does not touch
`MaskinportenClient` or the resolver, which do not use the package, and nothing in this document depends on it.

## The switch to the proper fakes

What it takes to drop the short-cut and run the real client against the fakes when the new localtest is the default.

| # | Change | Where | Size | Needed |
| --- | --- | --- | --- | --- |
| 1 | The runners write a local client into the secrets directory on every run against localtest-v2, unless the developer stored one: `{"MaskinportenSettings": {"authority": "<origin>/localtest/api/maskinporten/", "clientId": "<org>-localtest", "jwk": <a generated RSA key, all twelve fields>}}`. The trailing slash matters (well-known resolution). It is not the developer's file: it must not go through `maskinporten set`'s https check, and `maskinporten show` must say it is the local one | studioctl `internal/appsecrets` and `internal/cmd/app` (or `run`), Aspire `AppSecrets.cs`, the shared golden | ~60 lines Go, ~40 C#, golden | yes |
| 2 | The exchange must make the app's org. The fake Maskinporten accepts everything the client sends already (grant, scopes, any signature); what is missing is `ttd`. Smallest: Authentication's localtest fakes register an `IOrganisationsService` decorator that answers `ttd` for 991825827, the `test=true` rule applied always (every token the stack mints for 991825827 is already exchanged with `test=true` by `/Home/GetTestOrgToken`). An app of another org needs the client id to be that org's nine-digit number (the fake's rule 2), which the runner would look up | `components/authentication/fakes/` (new image pin) | ~30 lines | yes, for `ttd` apps |
| 3 | The resolver's localtest branch goes: `AltinnToken` always takes the real client, so the resolver needs no localtest detection at all. For the transition (old localtest still in use, it has no exchange for a client), keep the branch only when no client is configured: `AltinnToken when _isDev && !clientConfigured`. With (1) the client is always configured on localtest-v2, at any origin | monorepo `AuthenticationTokenResolver` (+ tests) | ~10 lines, later ~40 removed | yes |
| 4 | app-lib 8 reads the client from `AppSettings:RuntimeSecretsDirectory`: the runners also set `AppSettings__RuntimeSecretsDirectory` to the secrets directory for a process run. The resolver change (3) is the same file in app-lib 8 and trivial, but needs a release; without it app-lib 8 apps keep the short-cut at the default origin, which still works | runners (one line + golden); app-lib 8 optional | 1 line; app-lib 8 ~10 | runner yes, app-lib 8 nice to have |

With (1) the remaining `IsLocaltestPlatform()` uses do not matter for Maskinporten: the start-up check finds a client
everywhere, the well-known refresh skip is harmless. They still matter elsewhere (`LocaltestValidation`'s version
probe, the old-localtest token handling in `AuthenticationContext`), which is task 22's question, not this one.

The open point about a developer's stored client was settled by the owner (TODO.md section 67): the stack's exchange
trusts test and production Maskinporten too.

