# Production Authentication: analysis

How production Authentication signs users in and what it depends on, as background for the component as built in
[`../../localtest/components/authentication/`](../../localtest/components/authentication/README.md) and its
[upstreaming list](../../localtest/upstreaming/authentication.md). The in-place override of the upstream-provider step
that this analysis recommended was replaced by the fake ID-porten in the localtest app.

Status: research, 2026-10-17. Source: `Altinn/altinn-auth` at `392f9578` (shallow clone in
`/home/agent/code/.reference/altinn-auth`). Paths below are relative to
`src/apps/Altinn.Authentication/src/` unless they start with another root. Line numbers refer to that commit.
Builds on [`../mvp-vendoring-model.md`](../mvp-vendoring-model.md).

## 1. Architecture (question 1)

From [`docs/architecture.md`](https://github.com/Altinn/altinn-auth/blob/392f9578d925b947331a1e90fb609c031654d3d2/src/apps/Altinn.Authentication/docs/architecture.md) and the code. All routes are under `authentication/api/v1`.

| Flow | Entry | Code |
|---|---|---|
| Browser sign-in, unregistered client (Altinn Apps) | `GET authentication?goto=&acr_values=&iss=` | `Controllers/AuthenticationController.cs:140-251` → `OidcServerService.AuthorizeUnregisteredClient` `:210` |
| Upstream callback | `GET upstream/callback?code&state` | `Controllers/OidcFrontChannelController.cs:87-139` → `HandleUpstreamCallback` `:251` |
| OIDC server for registered clients (Arbeidsflate) | `GET authorize`, `POST token` | `OidcFrontChannelController.cs:33`, `OidcTokenController.cs:27` |
| Refresh | `GET refresh` (`[Authorize]`, cookie or bearer) | `AuthenticationController.cs:258-321`. It re-signs the principal, and `HandleSessionRefresh` (`OidcServerService.cs:436`) slides the session when `sid` is present and the scope contains `altinn:portal/enduser`. It **throws** when that session is missing (`:460`). |
| Exchange | `GET exchange/{id-porten\|maskinporten\|altinnstudio}` | `AuthenticationController.cs:326-372`, `:430` (Maskinporten), `:548` (ID-porten), `:374` (Studio) |
| Logout | `GET logout`, `openid/logout`, front-channel | `LogoutController.cs:55`, `OidcFrontChannelController.cs:141,177` |
| System users, system register, requests, client delegation | `systemuser/*`, `systemregister/*` | separate controllers, Postgres `business_application` schema plus AccessManagement |
| Discovery and JWKS | `openid/.well-known/openid-configuration[/jwks]` | `OpenIdController.cs`. Issuer and `jwks_uri` are built from `GeneralSettings.PlatformEndpoint` (`GeneralSettings.cs:118-124`). |

**Upstream providers** come from the `OidcProviders:{key}` dictionary
(`Extensions/ServiceCollectionExtension.cs:17-34`, `Model/OidcProvider.cs`).

- Fields: `Issuer`, `AuthorizationEndpoint`, `TokenEndpoint`, `WellKnownConfigEndpoint` (JWKS source), `LogoutEndpoint`,
  `ClientId`/`ClientSecret` (or a private_key_jwt), `Scope` (default `openid`), `ProviderClaims` (claims copied into the
  session and the Altinn token), `ExternalIdentityClaim`, `ClaimMappings` (defaults `pid`/`acr`/`amr`/`email`,
  `Model/OidcClaimMappings.cs`), `AuthLevels`, `AuthMethodMappings`, `RequireSyntheticPid`, and PAR/DPoP/strict
  options.
- Any OIDC provider can be configured. The base `appsettings.json:49` ships it empty.
- **Provider choice** (`OidcServerService.cs:1413-1449`): the `iss` query parameter (matched to key or issuer), then
  the provider that owns the requested `acr_values` (`OidcAcrValueCatalog`), then the **hard-coded** key `idporten`
  (`:89`). `GeneralSettings.DefaultOidcProvider` is read nowhere.
- **Claims the upstream id_token must carry** (`Helpers/AuthenticationHelper.cs:62-300`):
  - `nonce`, which must equal the transaction nonce.
  - `iss`, which must equal the configured `Issuer` up to a trailing slash.
  - A signature from a JWKS key.
  - `exp`.
  - `pid` (or `urn:altinn:userid`, an `ExternalIdentityClaim`, or `email` with `acr=selfregistered-email`).
  - `acr`, mapped through the ID-porten defaults (`Model/OidcAuthLevelDefaults.cs:24-32`): `level0`/`selfregistered-email`
    → 0, `level1` → 1, `level2` → 2, `idporten-loa-substantial`/`level3` → 3, `idporten-loa-high`/`level4` → 4.
  - Optionally `amr`, `sid`, `auth_time` and `jti`.
- The access token is validated the same way unless `TreatAccessTokenAsOpaque` is set; its `scope` claim becomes the
  session scope. `DefaultPortalScopes` is always added (`OidcServerService.cs:754`, `GeneralSettings.cs:168`).

## 2. The seam

```
GET authentication?goto=          AuthenticationController.cs:141
  goto guard (https only)         :158  -> IsSafeSameOrSubdomainHttps :1050
  reuse JWT cookie / session      :170-221   (production; no upstream round trip)
  AuthorizeUnregisteredClient     :242 -> OidcServerService.cs:210
      ChooseProvider              :212 (-> "idporten")
      insert unregistered request :224 (Postgres)
      insert upstream tx (state, nonce, PKCE)  :226 -> :1203 (Postgres)
      ResolveUpstreamAuthorizeUrl :228 -> :1532; :1536 UriBuilder(provider.AuthorizationEndpoint)
  Redirect(UpstreamAuthorizeUrl)  AuthenticationController.cs:246
--- browser at upstream IdP ---
GET upstream/callback             OidcFrontChannelController.cs:87 -> HandleUpstreamCallback :115
  validate state, load upstream tx            OidcServerService.cs:258 (Postgres)
  SetCallbackSuccessAsync                     :274
  ExtractUserIdentityFromUpstream             :291 -> :793
      IOidcProvider.GetTokens(code,…)         :795   (interface, DI: AuthenticationHost.cs:197)
      IUpstreamTokenValidator.ValidateTokenAsync :804 (interface, DI: :217)
      AuthenticationHelper.GetUserFromToken   :816   -> UserAuthenticationModel   <== seam type
  IdentifyOrCreateAltinnUser                  :298 -> :1679 (IProfile.GetUserProfile = Profile POST internal/user)
  AddLocalScopes                              :319
  CreateOrUpdateOidcSession                   :322 -> :1311 (Postgres oidc_session)
  ITokenService.CreateCookieToken             :324 -> ClaimsPrincipalBuilder + TokenIssuerService (pfx)
  cookies AltinnPartyId/Uuid, AltinnStudioRuntime, altinnsession  :336-380
  MarkUpstreamTokenExchanged                  :424
  -> RedirectToGoTo
```

**Internal type between the two halves:** `Model/UserAuthenticationModel.cs`. It carries SSN, UserID, PartyID,
PartyUuid, Acr, AuthenticationLevel, Amr, Sid, Scope, ProviderClaims, and TokenIssuer/TokenSubject.
`IdentifyOrCreateAltinnUser` fills in the Altinn ids from Profile:

- By SSN, or by UserID for self-identified users.
- Its early return when UserID, PartyID and PartyUuid are all set (`:1683`) is unreachable from tokens, because
  `GetUserFromToken` never reads a party uuid claim.

## 3. Infrastructure dependencies (question 2)

| Dependency | Where | Need | Localtest |
|---|---|---|---|
| Postgres | `Persistance/Extensions/PersistanceDependencyInjection.cs:20-41`. Yuniql migrations run at startup when `PostgreSQLSettings:EnableDBConnection=true` (`AuthenticationHost.cs:308-333`). Tables: `oidcserver.{unregistered_client_request, login_transaction_upstream, oidc_session, login_transaction, authorization_code, refresh_token(_family), client, selfidentified_user_credential}`; `business_application.{system_register, system_user_profile, request, change_request, …}`. | Browser flow: unregistered request, upstream tx, session (refresh and logout use the session). Exchange: none. | **Container (verified):** shared `postgres` with init SQL `CREATE ROLE auth_authentication_admin LOGIN CREATEROLE; CREATE ROLE auth_authentication LOGIN; CREATE DATABASE authentication OWNER auth_authentication_admin;`. **Or mock:** all repositories are interfaces registered with `TryAddTransient`; in-memory versions of `IUnregisteredClientRepository` (4 methods), `IUpstreamLoginTransactionRepository` (7) and `IOidcSessionRepository` (8) are enough for the browser flow, about 400–500 lines. Without a DB the host starts (verified); `/health` returns 503 from the Npgsql health check (remove it in the hook). |
| Key Vault, JWT signing | `Services/JwtSigningCertificateProvider.cs:62-65` | Falls back to `CertificateSettings:CertificatePath` (`jwtselfsignedcert.pfx`, `qwer1234`) when `kvSetting:ClientId`/`ClientSecret` are empty | **Off.** The same cert as localtest (earlier report). Rollover delay falls back to any valid cert (`TokenIssuerService.cs:71-92`). |
| Key Vault, config source | `AltinnHost` (ServiceDefaults 6.0.0) adds Key Vault when `kvSetting:SecretUri` is set. With it set, startup crashed in a scratch run. | — | **Off:** leave `kvSetting:SecretUri` empty |
| `PublicSigningKeyProvider` (designer and platform access-token keys) | `AuthenticationHost.cs:193`; its constructor throws `UriFormatException` on an empty `kvSetting:SecretUri` (verified). Injected into `AuthenticationController`, so **every** endpoint of that controller returns 500. | Studio exchange, access-token validation | **Mock (required):** `Replace` with keys from the localtest cert, or an empty list |
| Upstream and Maskinporten metadata | `Helpers/ConfigurationMangerHelper.cs:25-28` uses `new HttpDocumentRetriever()`; `RequireHttps` defaults to `true` (decompiled `Microsoft.IdentityModel.Protocols.HttpDocumentRetriever`, IDX20108). Lazy; nothing is fetched at startup. | Upstream callback (unless faked), exchange | **Mock:** `Replace` `ISigningKeysRetriever` with a retriever that sets `RequireHttps=false` (verified). With the in-host picker the upstream fetch disappears entirely. |
| Data protection | `Extensions/DataProtectionConfiguration.cs`: file system in Development, Azure Blob otherwise | — | **Off:** run with `ASPNETCORE_ENVIRONMENT=Development`. Required anyway, because any other environment needs blob keys and sets `RequireHttpsMetadata=true` (`AuthenticationHost.cs:128-131`). Development also loads `appsettings.Development.json` (at22 endpoints, `AuditLog: true`, an `altinn` provider), so override with env vars. |
| Audit queue (Azure Storage) | `EventsQueueClient`/`EventLogService`, gated by `FeatureManagement:AuditLog` | — | **Off:** `FeatureManagement__AuditLog=false`, optionally a no-op `IEventsQueueClient` |
| App Insights, OTel | ServiceDefaults | — | Off (no connection string) |
| Redis/Valkey, App Configuration, Service Bus | none in this service (grep) | — | — |
| SBL bridge | Removed (ADR-0004). Only legacy-cookie *deletion* remains. | Not needed to log in | — |
| `altinn-orgs.json` | `Services/OrganisationsService.cs:36,60`, plain `HttpClient` (http allowed) | Maskinporten exchange with `altinn:serviceowner` scope | **Config:** `GeneralSettings:OrganisationRepositoryLocation` → a local file (CDN list merged with testdata orgs) |
| Platform access token (outbound) | `AccessTokenGenerator` (AccessTokenClient 3.2.12) returns `null` on missing cert (decompiled, catch → null) | Register and Notifications calls | **Config:** point `AccessTokenSettings` at a localtest cert, so Register's presence check passes |

## 4. Platform dependencies (question 3)

| Service | Calls | Used by |
|---|---|---|
| **Profile** | `POST {ApiProfileEndpoint}internal/user` with `{ssn}` or `{userId}`, no auth header (`Services/ProfileService.cs:40-62`). Uses `userId`, `userUuid`, `partyId`, `party.partyUuid`, `party.ssn`, `party.person.dateOfDeath`, `profileSettingPreference.preSelectedPartyId/preselectedPartyUuid` (`OidcServerService.cs:1690-1810`). A 404 means sign-in fails with 500. Nothing is created here for persons; ids are only looked up. | **Every browser sign-in** |
| Register v2 internal | `POST internal/parties/query?fields=uuid,id,user,person.date-of-death` (`Integration/Clients/PartiesClient.cs` ~`:184-219`) with `PlatformAccessToken` | `exchange/id-porten` |
| Register v2 internal | `POST internal/parties/self-identified` (`Integration/Clients/RegisterUserProvisioningClient.cs:23`) | Sign-in of SI/educational/email users without pid |
| Register v1 | `parties/{id}`, `parties/byuuid/{uuid}`, `parties/lookup`, `organizations/{orgNo}` (`PartiesClient.cs:72-164`) | `refresh?enrichPid=true` (`AuthenticationController.cs:270-283`), system users |
| Authorization PDP, AccessManagement, ResourceRegistry, Notifications | `PDPAppSI`, `AccessManagementClient`, `ResourceRegistryClient`, `AltinnNotificationClient` | System users, client delegation, SI link e-mail |
| Events | none | — |

Conclusion: browser login needs Profile `internal/user` only. Exchange needs nothing beyond the orgs file
(Maskinporten) or Register v2 `query` (ID-porten).

## 5. Mockporten

- **Mockporten** (`src/apps/Altinn.Mockporten`) is a real OIDC authorization-code IdP for test environments.
  - Endpoints: `GET/POST /Authorize` (password + pid form), `POST /token`, `POST /par`, discovery and JWKS.
  - It requires a shared password and a Tenor-only pid (month 81–92). Localtest users such as `01017512345` are
    rejected.
  - Signing is Key Vault only (`Services/Implementation/JwtSigningCertificateProvider.cs:35-36`, no file fallback).
  - It uses `UseHttpsRedirection`, and its id_token doubles as access token.
  - It has no picker. Unfit without several directives.

## 6. Cookie, token and http compatibility (question 5)

- **Cookies** (`OidcServerService.cs:336-371`, `GeneralSettings`):

  | Cookie | HttpOnly | Notes |
  |---|---|---|
  | `AltinnStudioRuntime` | yes | |
  | `altinnsession` | yes | |
  | `AltinnPartyId` | no | |
  | `AltinnPartyUuid` | no | |

  All four are `Secure; SameSite=Lax; Domain=GeneralSettings.HostName; Path=/`.
  - `Secure` is hard-coded at all sites. On `http://local.altinn.cloud:8000`, browsers refuse Secure cookies from
    non-localhost http origins.
  - Set `HostName=local.altinn.cloud`.
- **Token** (verified in a scratch run): RS256, `kid` = cert thumbprint, `iss = {PlatformEndpoint}authentication/api/v1/openid/`,
  no `aud`, `exp` = `JwtValidityMinutes` (set 960 to match localtest).
  - Claims: `sub=urn:altinn:party:uuid:…`, `sid`, `jti`, `urn:altinn:party:uuid`, `urn:altinn:partyid`,
    `urn:altinn:userid`, `originaliss`, `acr`, `urn:altinn:authlevel`, `amr`, `urn:altinn:authenticatemethod`,
    `auth_time`, `scope`, plus `ProviderClaims`.
  - Exchange tokens additionally keep the upstream claims.
- **App validation** (`ServiceCollectionExtensions.cs:558-577` in App backend): JwtCookie with
  `ValidateIssuer=false`, `ValidateAudience=false`, and metadata from `AppSettings:OpenIdWellKnownEndpoint`.
  `RequireHttpsMetadata=false` only in Development. Compatible.
  - The app classifies tokens as "old localtest" when `HostName` is `local.altinn.cloud` and `actual_iss` is not
    `localtest` (`Altinn.App.Core/Features/Auth/AuthenticationContext.cs:81-115`). Production tokens lack it. Add it
    with `OidcProviders:idporten:ProviderClaims:0=actual_iss` and the fake id_token claim (verified in the cookie
    token).
- **Self-reachability:**
  - Authentication validates its own cookie on `refresh` through `GeneralSettings:OpenIdWellKnownEndpoint`, then
    follows `jwks_uri` built from `PlatformEndpoint` (`http://local.altinn.cloud:8000/…`).
  - Verified: refresh returned 500 (IDX20803) until port 8000 was reachable.
- **http elsewhere:**
  - `goto` must be https. Verified: an http goto gets a 302 to `BaseUrl`.
  - Upstream and Maskinporten metadata need https.
  - No `UseHttpsRedirection` or HSTS in the host (`Program.cs`).
  - The `refresh` "test cookie" branch (`AuthenticationController.cs:299`) only triggers on host `localhost`.
