# Arbeidsflate: research behind `localtest/components/arbeidsflate/`

Implemented as task 11 (2026-10-21) and later tasks; the component README,
[`../../localtest/components/arbeidsflate/README.md`](../../localtest/components/arbeidsflate/README.md), describes
what runs, and [`../../localtest/upstreaming/arbeidsflate.md`](../../localtest/upstreaming/arbeidsflate.md) what we
propose upstream. What remains here is the research on upstream's code at `0011d95` (2026-10-20) behind the patches and
those proposals: the SPA's runtime environment (1.3), what breaks over plain http (2) with the first two patches as
first written (2.1, 2.2), the login flow and what Dialogporten needs from its token (3), what the BFF and the SPA call
(4) and why the inbox has a host of its own (5.2). Since then, row 2 below became patch 0003 (`secure: 'auto'`, task
21b) instead of a forged `X-Forwarded-Proto`, and the Access Management links of row 5 patch 0004 (task 68).

## Pins

| Repo | Commit | What |
| --- | --- | --- |
| [`Altinn/dialogporten-frontend`](https://github.com/Altinn/dialogporten-frontend/tree/0011d957ddbd9d77e31fcce842fc41887297942c) | `0011d95` (main, 2026-10-16, release 1.182.1); `origin/main` `73feeb9` (2026-10-20) checked for drift (none of the files cited here changed) | Arbeidsflate: React SPA (`packages/frontend`), Fastify BFF (`packages/bff`) |
| [`Altinn/altinn-auth`](https://github.com/Altinn/altinn-auth/tree/3d51810374b255aeaa179993e53864d122586a65) | `3d51810`, the commit vendored in `localtest/components/authentication/vendor/` | Authentication as OIDC provider |
| [`Altinn/altinn-register`](https://github.com/Altinn/altinn-register/tree/f6b5c6034609da6b69a1ffdf8ef3b5265768f0f0) | `f6b5c60`, as vendored in `localtest/components/register/vendor/` | `dialogporten/parties/query`, Profile stand-in |
| [`Altinn/dialogporten`](https://github.com/Altinn/dialogporten/tree/0946da81c676b928db98780afa01fe50943af609) | `0946da8` | End-user type detection, GraphQL CORS |
| `@fastify/session` 11.1.1 (lockfile) | npm tarball, `lib/fastifySession.js` | Secure-cookie behaviour over plain http |
| `@altinn/altinn-components` 0.76.4 (lockfile) | npm tarball, `dist/global.css` | No external font or image URLs in the CSS |

## 1. Repository layout and how the images are built

### 1.3 The SPA's nginx and runtime environment

[`nginx.conf`](https://github.com/Altinn/dialogporten-frontend/blob/0011d957ddbd9d77e31fcce842fc41887297942c/packages/frontend/nginx.conf):
`listen 80`, gzip, `try_files $uri $uri/ /index.html`, immutable caching for assets, no-cache for html, HSTS
([L19](https://github.com/Altinn/dialogporten-frontend/blob/0011d957ddbd9d77e31fcce842fc41887297942c/packages/frontend/nginx.conf#L19)),
and the CSP ([L20](https://github.com/Altinn/dialogporten-frontend/blob/0011d957ddbd9d77e31fcce842fc41887297942c/packages/frontend/nginx.conf#L20)):
`default-src 'self'; script-src 'self' 'unsafe-inline' 'unsafe-eval' https://js.monitor.azure.com; connect-src 'self'
https:; img-src 'self' data: https:; style-src 'self' 'unsafe-inline' https://altinncdn.no; font-src 'self' data:
https://altinncdn.no; …`. **`connect-src` and `img-src` allow only `'self'` and `https:`**, so every browser call to
`http://local.altinn.cloud:8000` (the subscription stream, dialog content, attachments) is blocked unless our nginx
config says otherwise. No `/api` location: upstream's traefik routes `Host(app.localhost) && PathPrefix(/api)` to the
BFF ([`compose.yml:146`](https://github.com/Altinn/dialogporten-frontend/blob/0011d957ddbd9d77e31fcce842fc41887297942c/compose.yml#L146)).

Runtime values reach the SPA through [`start.sh`](https://github.com/Altinn/dialogporten-frontend/blob/0011d957ddbd9d77e31fcce842fc41887297942c/packages/frontend/start.sh):
`envsubst '$APPLICATION_INSIGHTS_INSTRUMENTATION_KEY $APPLICATION_INSIGHTS_DISABLE_DEPENDENCY_TRACKING
$DIALOGPORTEN_STREAM_URL'` over `index.html`, whose inline script sets `window.dialogportenStreamUrl` etc.
([`index.html:10-14`](https://github.com/Altinn/dialogporten-frontend/blob/0011d957ddbd9d77e31fcce842fc41887297942c/packages/frontend/index.html#L10-L14),
read in [`config.ts:13-15`](https://github.com/Altinn/dialogporten-frontend/blob/0011d957ddbd9d77e31fcce842fc41887297942c/packages/frontend/src/config.ts#L13-L15)).
Those three are the only runtime variables the SPA has; the environment-dependent links and the cookie domain are
derived from `location.host` at runtime ([`url.ts:52-69`](https://github.com/Altinn/dialogporten-frontend/blob/0011d957ddbd9d77e31fcce842fc41887297942c/packages/frontend/src/auth/url.ts#L52-L69):
`localhost` → `local`, `at.altinn.cloud`/`at23` → `at23`, `yt` → `yt`, `tt.`/`tt02` → `tt02`, anything else,
including `af.local.altinn.cloud`, → `prod`). `index.html` loads the Inter font from `https://altinncdn.no`
([L6](https://github.com/Altinn/dialogporten-frontend/blob/0011d957ddbd9d77e31fcce842fc41887297942c/packages/frontend/index.html#L6)).

## 2. Local modifications: what must change for plain http on `local.altinn.cloud:8000`

Classification: **config** = environment variable, **patch** = `patches/*.patch`, **own** = a file of ours
(nginx config, Dockerfile, compose, localtest app), **proxy** = behaviour the localtest app already has.

| # | Site | What breaks locally | Class | Resolution |
| --- | --- | --- | --- | --- |
| 1 | BFF discovery URL `https://${oidc_url}/.well-known/openid-configuration` in [`oidc.ts:165`](https://github.com/Altinn/dialogporten-frontend/blob/0011d957ddbd9d77e31fcce842fc41887297942c/packages/bff/src/auth/oidc.ts#L165), [`verifyToken.ts:106`](https://github.com/Altinn/dialogporten-frontend/blob/0011d957ddbd9d77e31fcce842fc41887297942c/packages/bff/src/auth/verifyToken.ts#L106), [`HealthChecks.ts:77`](https://github.com/Altinn/dialogporten-frontend/blob/0011d957ddbd9d77e31fcce842fc41887297942c/packages/bff/src/azure/HealthChecks.ts#L77) | Authentication is http; the BFF refuses to start (`fetchOpenIDConfig` throws in the plugin) | **patch 0001** | `config.oidcDiscoveryUrl` keeps a scheme when `OIDC_PLATFORM_URL` has one. Unchanged on `origin/main` |
| 2 | Session cookie `secure: true` ([`server.ts:66`](https://github.com/Altinn/dialogporten-frontend/blob/0011d957ddbd9d77e31fcce842fc41887297942c/packages/bff/src/server.ts#L66)) with `trustProxy: true` ([L39](https://github.com/Altinn/dialogporten-frontend/blob/0011d957ddbd9d77e31fcce842fc41887297942c/packages/bff/src/server.ts#L39)) | `@fastify/session` 11.1.1 `onSend`: `isInsecureConnection = cookieOpts.secure === true && request.protocol !== 'https'` → the session is not saved and no cookie is set. `/api/login` stores `state`/`nonce`/`codeVerifier` in the session, so `/api/cb` finds no state and redirects to `/api/login` again: a loop | **own** (nginx) | Our nginx sets `proxy_set_header X-Forwarded-Proto https` on `/api/`; Fastify's `request.protocol` honours it with `trustProxy`. The cookie is then emitted with `Secure`, which the localtest app strips ([`Forwarder.cs:112-125`](../../localtest/localtest/Proxy/Forwarder.cs)). [`fastifyHeaders.ts:100-102`](https://github.com/Altinn/dialogporten-frontend/blob/0011d957ddbd9d77e31fcce842fc41887297942c/packages/bff/src/graphql/fastifyHeaders.ts#L100-L102) sets `secure = true` on the same condition, which is already the value |
| 3 | `HOSTNAME` → `redirect_uri` `${hostname}/api/cb` ([`oidc.ts:264`](https://github.com/Altinn/dialogporten-frontend/blob/0011d957ddbd9d77e31fcce842fc41887297942c/packages/bff/src/auth/oidc.ts#L264), [L344](https://github.com/Altinn/dialogporten-frontend/blob/0011d957ddbd9d77e31fcce842fc41887297942c/packages/bff/src/auth/oidc.ts#L344)) | – | **config** | `HOSTNAME=http://af.local.altinn.cloud:8000`; must equal the seeded client's redirect URI byte for byte (exact string match in Authentication) |
| 4 | `PLATFORM_BASEURL`, `DIALOGPORTEN_URL`, `MASKINPORTEN_ISSUER`, `REDIS_CONNECTION_STRING`, `DB_CONNECTION_STRING` | defaults point at at23 / Maskinporten test | **config** | – |
| 5 | SPA host detection → `prod` for `af.local.altinn.cloud` ([`url.ts:52-69`](https://github.com/Altinn/dialogporten-frontend/blob/0011d957ddbd9d77e31fcce842fc41887297942c/packages/frontend/src/auth/url.ts#L52-L69)): links to `info.altinn.no` / `am.ui.altinn.no`, cookie domain `.altinn.no` ([L202-L211](https://github.com/Altinn/dialogporten-frontend/blob/0011d957ddbd9d77e31fcce842fc41887297942c/packages/frontend/src/auth/url.ts#L202-L211)) | Links out of the inbox go to production info pages (acceptable); the SPA's `document.cookie = AltinnPartyId=…; Domain=.altinn.no` ([`cookie.ts:26-30`](https://github.com/Altinn/dialogporten-frontend/blob/0011d957ddbd9d77e31fcce842fc41887297942c/packages/frontend/src/cookie.ts#L26-L30)) is silently rejected by the browser, so a party change in the inbox is not seen by the apps | **patch 0002** | `getCookieDomain()` returns `local.altinn.cloud` for `*.local.altinn.cloud`, the domain Authentication sets the same cookies with (`GeneralSettings:HostName`). Links stay prod's; a full `localtest` host env would be 5 hunks for no test value |
| 6 | SPA CSP `connect-src 'self' https:`, `img-src 'self' data: https:` ([`nginx.conf:20`](https://github.com/Altinn/dialogporten-frontend/blob/0011d957ddbd9d77e31fcce842fc41887297942c/packages/frontend/nginx.conf#L20)) | The subscription stream to Dialogporten and the dialog-content and attachment fetches to `http://local.altinn.cloud:8000` are blocked | **own** (nginx) | `connect-src 'self' http://local.altinn.cloud:8000 https:`, `img-src 'self' data: http://local.altinn.cloud:8000 https:` |
| 7 | SPA stream URL `window.dialogportenStreamUrl` | – | **config** | `DIALOGPORTEN_STREAM_URL` |
| 8 | HSTS from nginx ([L19](https://github.com/Altinn/dialogporten-frontend/blob/0011d957ddbd9d77e31fcce842fc41887297942c/packages/frontend/nginx.conf#L19)) and helmet (`fastifyHeaders.ts`) | none: browsers ignore `Strict-Transport-Security` received over http (RFC 6797 §8.1) | **own** | Drop the header in our nginx anyway so a tester who once opened `https://af.local.altinn.cloud` does not get pinned |
| 9 | BFF helmet CSP with `upgrade-insecure-requests`, COEP `require-corp`, CORP `same-origin` ([`fastifyHeaders.ts:26-59`](https://github.com/Altinn/dialogporten-frontend/blob/0011d957ddbd9d77e31fcce842fc41887297942c/packages/bff/src/graphql/fastifyHeaders.ts#L26-L59)) | none: these apply to documents; the BFF serves JSON and redirects, and the SPA calls it same-origin | – | – |
| 10 | BFF CORS origins `https://app.localhost`, `http://localhost:3000` ([`server.ts:45`](https://github.com/Altinn/dialogporten-frontend/blob/0011d957ddbd9d77e31fcce842fc41887297942c/packages/bff/src/server.ts#L45)) | none: same origin | – | – |
| 11 | `fetch('https://altinncdn.no/orgs/altinn-orgs.json')` ([`organizations/service.ts:60`](https://github.com/Altinn/dialogporten-frontend/blob/0011d957ddbd9d77e31fcce842fc41887297942c/packages/bff/src/graphql/organizations/service.ts#L60)) | Needs internet; on failure returns `[]` (names and logos of service owners missing, no error) | **config-less** | Leave on the internet (the stack's `authentication` exchange has the same dependency today). |
| 12 | Service-resource environment filter picks `at23TestIds` for any non-prod/tt02 platform URL ([`serviceResources/config.ts:20-33`](https://github.com/Altinn/dialogporten-frontend/blob/0011d957ddbd9d77e31fcce842fc41887297942c/packages/bff/src/graphql/serviceResources/config.ts#L20-L33)) | 7 at23 ids excluded, none `app_ttd_*` | – | – |
| 13 | `ENVIRONMENT` enum `dev|test|staging|yt01|prod` ([`config.ts:46`](https://github.com/Altinn/dialogporten-frontend/blob/0011d957ddbd9d77e31fcce842fc41887297942c/packages/bff/src/config.ts#L46)) | only `prod` changes behaviour (org exclusions) | **config** | leave the default `test` |

Nothing on `origin/main` `73feeb9` touched any of these sites. Upstream has not made the scheme or the host map
configurable.

### 2.1 Patch 0001, verified with `git apply --check` against `git archive 0011d95`

```diff
localtest: let OIDC_PLATFORM_URL carry a scheme. Upstream hard-codes https:// in front of it in three places;
the localtest stack serves Authentication over plain http on local.altinn.cloud:8000.
Against Altinn/dialogporten-frontend 0011d957ddbd9d77e31fcce842fc41887297942c.

--- a/packages/bff/src/config.ts
+++ b/packages/bff/src/config.ts
@@ -66,6 +66,8 @@ const config = {
   host: env.HOST,
   hostname: env.HOSTNAME,
   oidc_url: env.OIDC_PLATFORM_URL,
+  // localtest: a scheme in OIDC_PLATFORM_URL is kept (plain http); upstream always prefixes https://
+  oidcDiscoveryUrl: `${/^https?:\/\//.test(env.OIDC_PLATFORM_URL) ? env.OIDC_PLATFORM_URL : `https://${env.OIDC_PLATFORM_URL}`}/.well-known/openid-configuration`,
   client_id: env.OIDC_CLIENT_ID,
   client_secret: env.OIDC_CLIENT_SECRET,
   platformBaseURL: env.PLATFORM_BASEURL,
--- a/packages/bff/src/auth/oidc.ts
+++ b/packages/bff/src/auth/oidc.ts
@@ -161,8 +161,8 @@ export const handleLogout = async (request: FastifyRequest, reply: FastifyReply, providerConfig: ProviderConfig) => {
 };
 
 const plugin: FastifyPluginAsync = async (fastify) => {
-  const { client_id, oidc_url, hostname, client_secret } = config;
-  const issuerURL = `https://${oidc_url}/.well-known/openid-configuration`;
+  const { client_id, hostname, client_secret } = config;
+  const issuerURL = config.oidcDiscoveryUrl;
   const providerConfig = await fetchOpenIDConfig(issuerURL);
 
   const handleFrontChannelLogout = async (request: FastifyRequest, reply: FastifyReply) => {
--- a/packages/bff/src/auth/verifyToken.ts
+++ b/packages/bff/src/auth/verifyToken.ts
@@ -102,8 +102,7 @@ const getIsTokenValid = async (
 };
 
 const plugin: FastifyPluginAsync = async (fastify, _) => {
-  const { oidc_url } = config;
-  const issuerURL = `https://${oidc_url}/.well-known/openid-configuration`;
+  const issuerURL = config.oidcDiscoveryUrl;
   const providerConfig = await fetchOpenIDConfig(issuerURL);
 
   fastify.decorate('verifyToken', (allowTokenRefresh: boolean) => {
--- a/packages/bff/src/azure/HealthChecks.ts
+++ b/packages/bff/src/azure/HealthChecks.ts
@@ -74,7 +74,7 @@ const healthCheckList: HealthCheck[] = [
     checkFn: async () => {
       try {
         // todo: change to a URL we can use to check secret id and secret key
-        await axios.get(`https://${config.oidc_url}/.well-known/openid-configuration`, {
+        await axios.get(config.oidcDiscoveryUrl, {
           timeout: 30000,
         });
         return { status: 'ok' };
```

The production value `platform.at23.altinn.cloud/authentication/api/v1/openid` keeps working (no scheme → `https://`),
so this is also the shape of an upstream pull request that would remove the patch.

### 2.2 Patch 0002, verified the same way

```diff
localtest: party cookies written by the SPA get the domain production Authentication uses in the stack
(local.altinn.cloud), so the inbox and the apps share AltinnPartyId/AltinnPartyUuid. Upstream maps every
unknown host to prod (.altinn.no), which the browser rejects on af.local.altinn.cloud.
Against Altinn/dialogporten-frontend 0011d957ddbd9d77e31fcce842fc41887297942c.

--- a/packages/frontend/src/auth/url.ts
+++ b/packages/frontend/src/auth/url.ts
@@ -200,6 +200,9 @@ export const getProfileHelpLink = (language?: string) => {
 };
 
 export const getCookieDomain = () => {
+  if (location.hostname.endsWith('.local.altinn.cloud')) {
+    return 'local.altinn.cloud';
+  }
   const hostMap: Record<hostEnv, string> = {
     local: 'app.localhost',
     at23: '.at23.altinn.cloud',
```


## 3. Login: the BFF's OIDC flow end to end

### 3.1 What the BFF does ([`oidc.ts`](https://github.com/Altinn/dialogporten-frontend/blob/0011d957ddbd9d77e31fcce842fc41887297942c/packages/bff/src/auth/oidc.ts), [`verifyToken.ts`](https://github.com/Altinn/dialogporten-frontend/blob/0011d957ddbd9d77e31fcce842fc41887297942c/packages/bff/src/auth/verifyToken.ts))

| Step | BFF | Calls on Authentication (`http://local.altinn.cloud:8000/authentication/api/v1/…`) |
| --- | --- | --- |
| Start-up | `fetchOpenIDConfig(oidcDiscoveryUrl)` twice (oidc and verifyToken plugins); reads `issuer`, `authorization_endpoint`, `token_endpoint`, `end_session_endpoint`; nothing else from the document, no JWKS, no `userinfo` | `GET openid/.well-known/openid-configuration` (verified live: `issuer http://local.altinn.cloud:8000/authentication/api/v1/openid/`, `authorization_endpoint …/authorize/`, `token_endpoint …/token/`, `end_session_endpoint …/openid/logout/`, `jwks_uri`, `response_types_supported: ["token"]` which the BFF ignores) |
| `GET /api/login` ([L361](https://github.com/Altinn/dialogporten-frontend/blob/0011d957ddbd9d77e31fcce842fc41887297942c/packages/bff/src/auth/oidc.ts#L361)) | stores `codeVerifier`, `state`, `nonce` in the session; 302 to `authorization_endpoint` with `response_type=code`, `client_id`, `redirect_uri={HOSTNAME}/api/cb`, `scope=digdir:dialogporten.noconsent openid altinn:portal/enduser altinn:correspondence.forward.check`, `acr_values=idporten-loa-substantial` (`idporten-loa-high` with `?idporten_loa_high=true`), `state`, `nonce`, `code_challenge` S256 ([L343-L353](https://github.com/Altinn/dialogporten-frontend/blob/0011d957ddbd9d77e31fcce842fc41887297942c/packages/bff/src/auth/oidc.ts#L343-L353)) | `GET authorize/?…` → [`OidcServerService.Authorize`](https://github.com/Altinn/altinn-auth/blob/3d51810374b255aeaa179993e53864d122586a65/src/apps/Altinn.Authentication/src/Altinn.Platform.Authentication/Services/OidcServerService.cs#L100): client lookup, [basics](https://github.com/Altinn/altinn-auth/blob/3d51810374b255aeaa179993e53864d122586a65/src/apps/Altinn.Authentication/src/Altinn.Platform.Authentication.Core/Services/Validation/AuthorizeRequestValidator.cs#L39-L47) (code, `openid`, PKCE S256, state, nonce, acr in the catalogue: `idporten-loa-substantial` is in both the built-in ID-porten table and the localtest level table), [client binding](https://github.com/Altinn/altinn-auth/blob/3d51810374b255aeaa179993e53864d122586a65/src/apps/Altinn.Authentication/src/Altinn.Platform.Authentication.Core/Services/Validation/AuthorizeClientPolicyValidator.cs#L9) (exact `redirect_uri`, scopes ⊆ `AllowedScopes`), login transaction, then session reuse if the browser already has an `AltinnStudioRuntime` cookie with a session of acr ≥ substantial, else redirect to the fake ID-porten's picker with `acr_values` (the picker preselects level 3) |
| picker → `GET upstream/callback` | – | [`HandleUpstreamCallback`](https://github.com/Altinn/altinn-auth/blob/3d51810374b255aeaa179993e53864d122586a65/src/apps/Altinn.Authentication/src/Altinn.Platform.Authentication/Services/OidcServerService.cs#L251): identity from the fake's tokens, Profile lookup, session, cookies (`AltinnStudioRuntime`, `AltinnSession`, `AltinnPartyId`, `AltinnPartyUuid`, all `Domain=local.altinn.cloud`), then for a registered client [`CreateDownstreamAuthorizationCode`](https://github.com/Altinn/altinn-auth/blob/3d51810374b255aeaa179993e53864d122586a65/src/apps/Altinn.Authentication/src/Altinn.Platform.Authentication/Services/OidcServerService.cs#L1272) (120 s) and 302 to `http://af.local.altinn.cloud:8000/api/cb?code&state` |
| `GET /api/cb` ([L366](https://github.com/Altinn/dialogporten-frontend/blob/0011d957ddbd9d77e31fcce842fc41887297942c/packages/bff/src/auth/oidc.ts#L366)) | state check (mismatch → `/api/login`); `POST token_endpoint` with `Authorization: Basic client_id:client_secret`, form `grant_type=authorization_code, client_id, code_verifier, code, storedNonceTruth (ignored upstream), redirect_uri` ([L258-L272](https://github.com/Altinn/dialogporten-frontend/blob/0011d957ddbd9d77e31fcce842fc41887297942c/packages/bff/src/auth/oidc.ts#L258-L272)); decodes `id_token` without verifying it: `nonce` (must equal the stored one), `sid`, `pid` (falls back to `sub`), `locale` (absent → `nb`); session gets `access_token`, `refresh_token`, `expires_in`, `refresh_token_expires_in`, `scope`; Redis `idp-sid:{sid}` → session id for 8 h ([L311](https://github.com/Altinn/dialogporten-frontend/blob/0011d957ddbd9d77e31fcce842fc41887297942c/packages/bff/src/auth/oidc.ts#L311)); 302 `/` | `POST token/` → [`OidcTokenController.Token`](https://github.com/Altinn/altinn-auth/blob/3d51810374b255aeaa179993e53864d122586a65/src/apps/Altinn.Authentication/src/Altinn.Platform.Authentication/Controllers/OidcTokenController.cs#L27) → [`TokenService.ExchangeAuthorizationCodeAsync`](https://github.com/Altinn/altinn-auth/blob/3d51810374b255aeaa179993e53864d122586a65/src/apps/Altinn.Authentication/src/Altinn.Platform.Authentication/Services/TokenService.cs#L41): client secret (`client_secret_basic` parsed first, [L124-L151](https://github.com/Altinn/altinn-auth/blob/3d51810374b255aeaa179993e53864d122586a65/src/apps/Altinn.Authentication/src/Altinn.Platform.Authentication/Controllers/OidcTokenController.cs#L124-L151)), code row, PKCE, atomic consume, id token (claims `sub`, `sid`, `iss`, party/user ids, `pid` when the session's external id is a person, `acr`, `nonce`, `aud`, `auth_time`, `scope`, [`ClaimsPrincipalBuilder.cs:51-157`](https://github.com/Altinn/altinn-auth/blob/3d51810374b255aeaa179993e53864d122586a65/src/apps/Altinn.Authentication/src/Altinn.Platform.Authentication/Helpers/ClaimsPrincipalBuilder.cs#L51-L157)), access token (same claims, no `nonce`/`aud`), refresh token ([`TryIssueInitialRefreshAsync`](https://github.com/Altinn/altinn-auth/blob/3d51810374b255aeaa179993e53864d122586a65/src/apps/Altinn.Authentication/src/Altinn.Platform.Authentication/Services/TokenService.cs#L444)); response `access_token, id_token, token_type, expires_in` (`OidcTokenValidityMinutes` 10 → 600), `scope`, `refresh_token`, `refresh_token_expires_in` (`OidcRefreshTokenValidityMinutes` 30 → 1800) ([L101-L110](https://github.com/Altinn/altinn-auth/blob/3d51810374b255aeaa179993e53864d122586a65/src/apps/Altinn.Authentication/src/Altinn.Platform.Authentication/Controllers/OidcTokenController.cs#L101-L110)) |
| every request with `verifyToken(true)` (`/api/isAuthenticated`, polled every 30 s by the SPA, [`AuthContext.tsx:14-18`](https://github.com/Altinn/dialogporten-frontend/blob/0011d957ddbd9d77e31fcce842fc41887297942c/packages/frontend/src/components/Login/AuthContext.tsx#L14-L18)) | when the access token expires within 60 s and the refresh token is valid: `POST token_endpoint` `grant_type=refresh_token` with Basic auth ([`verifyToken.ts:8-50`](https://github.com/Altinn/dialogporten-frontend/blob/0011d957ddbd9d77e31fcce842fc41887297942c/packages/bff/src/auth/verifyToken.ts#L8-L50)); keeps the old `id_token`; `/api/graphql` never refreshes (only GraphiQL does) | [`RefreshAsync`](https://github.com/Altinn/altinn-auth/blob/3d51810374b255aeaa179993e53864d122586a65/src/apps/Altinn.Authentication/src/Altinn.Platform.Authentication/Services/TokenService.cs#L92): rotation, reuse detection, session must still exist |
| `GET /api/logout` ([L389](https://github.com/Altinn/dialogporten-frontend/blob/0011d957ddbd9d77e31fcce842fc41887297942c/packages/bff/src/auth/oidc.ts#L389)); also what `verifyToken` does on a missing or expired session ([`verifyToken.ts:113-115`](https://github.com/Altinn/dialogporten-frontend/blob/0011d957ddbd9d77e31fcce842fc41887297942c/packages/bff/src/auth/verifyToken.ts#L113-L115)) | without an `id_token` → 401; else destroys the session and 302 `end_session_endpoint?id_token_hint=` ([L150-L161](https://github.com/Altinn/dialogporten-frontend/blob/0011d957ddbd9d77e31fcce842fc41887297942c/packages/bff/src/auth/oidc.ts#L150-L161)); no `post_logout_redirect_uri` | `GET openid/logout/` → [`EndSessionAsync`](https://github.com/Altinn/altinn-auth/blob/3d51810374b255aeaa179993e53864d122586a65/src/apps/Altinn.Authentication/src/Altinn.Platform.Authentication/Services/OidcServerService.cs#L469): the hint's issuer is Authentication's own, so [`ChooseProviderByIssuer`](https://github.com/Altinn/altinn-auth/blob/3d51810374b255aeaa179993e53864d122586a65/src/apps/Altinn.Authentication/src/Altinn.Platform.Authentication/Services/OidcServerService.cs#L1461) throws and is caught (warning); the `sid` comes from the `AltinnStudioRuntime` cookie, which the browser sends because this request is on `local.altinn.cloud`; session deleted, refresh families revoked, [`NotifyDownstreamClientsOfLogout`](https://github.com/Altinn/altinn-auth/blob/3d51810374b255aeaa179993e53864d122586a65/src/apps/Altinn.Authentication/src/Altinn.Platform.Authentication/Services/OidcServerService.cs#L1504) → a **server-side** `GET {FrontchannelLogoutUri}?sid&iss` ([`OidcDownstreamLogoutClient.cs:53`](https://github.com/Altinn/altinn-auth/blob/3d51810374b255aeaa179993e53864d122586a65/src/apps/Altinn.Authentication/src/Altinn.Platform.Authentication/Clients/OidcDownstreamLogoutClient.cs#L53), not an iframe); then 302 to the upstream provider's `LogoutEndpoint` with `post_logout_redirect_uri=…/logout/handleloggedout` ([L573-L580](https://github.com/Altinn/altinn-auth/blob/3d51810374b255aeaa179993e53864d122586a65/src/apps/Altinn.Authentication/src/Altinn.Platform.Authentication/Services/OidcServerService.cs#L573-L580)) |
| `GET /api/frontchannel-logout?iss&sid` ([L168-L199](https://github.com/Altinn/dialogporten-frontend/blob/0011d957ddbd9d77e31fcce842fc41887297942c/packages/bff/src/auth/oidc.ts#L168-L199)) | `iss` must equal `providerConfig.issuer` (it does: `…/openid/`); destroys the session found under `idp-sid:{sid}` | – |

Claims the BFF needs: `id_token.nonce`, `id_token.sid`, `id_token.pid` (or `sub`), and an `access_token` Dialogporten
accepts. The BFF never validates signatures or reads JWKS.

### 3.2 What Dialogporten needs from that access token

Dialogporten's GraphQL classifies the caller with [`GetUserType`](https://github.com/Altinn/dialogporten/blob/0946da81c676b928db98780afa01fe50943af609/src/Digdir.Domain.Dialogporten.Application/Common/Extensions/ClaimsPrincipalExtensions.cs#L296-L304):
a person **is a token with a `pid` claim**; system user, service owner and self-registered e-mail user otherwise;
anything else is `Unknown` and the request interceptor rejects it with `AUTH_USER_TYPE_UNKNOWN`
([`DialogportenHttpRequestInterceptor.cs:29-55`](https://github.com/Altinn/dialogporten/blob/0946da81c676b928db98780afa01fe50943af609/src/Digdir.Domain.Dialogporten.GraphQL/Common/DialogportenHttpRequestInterceptor.cs#L29-L55)).
Scope `digdir:dialogporten.noconsent` is in every locally issued token (`DefaultPortalScopes`,
[`GeneralSettings.cs:168`](https://github.com/Altinn/altinn-auth/blob/3d51810374b255aeaa179993e53864d122586a65/src/apps/Altinn.Authentication/src/Altinn.Platform.Authentication/Configuration/GeneralSettings.cs#L168),
added by [`AddLocalScopes`](https://github.com/Altinn/altinn-auth/blob/3d51810374b255aeaa179993e53864d122586a65/src/apps/Altinn.Authentication/src/Altinn.Platform.Authentication/Services/OidcServerService.cs#L754)
to the session, from which codes and tokens copy their scopes; the BFF's requested `altinn:correspondence.forward.check`
is validated against the client's allowed scopes but does not end up in the token).

## 4. Everything else the BFF and the SPA call

Token legend: **user** = the session's Altinn access token from 3.1; **mp** = Maskinporten → `exchange/maskinporten`
Altinn token ([`maskinporten.ts:110-142`](https://github.com/Altinn/dialogporten-frontend/blob/0011d957ddbd9d77e31fcce842fc41887297942c/packages/bff/src/auth/maskinporten.ts#L110-L142),
cached in Redis); **dialog** = the dialog token the GraphQL `dialogById.dialogToken` field carries (Ed25519 JWS from
Dialogporten); **none** = anonymous.

| Caller | Call | Token | Needed for |
| --- | --- | --- | --- |
| BFF | `POST {DIALOGPORTEN_URL}/graphql` for every stitched query ([`api.ts:22-31`](https://github.com/Altinn/dialogporten-frontend/blob/0011d957ddbd9d77e31fcce842fc41887297942c/packages/bff/src/graphql/api.ts#L22-L31)); the schema itself comes from the npm package `@digdir/dialogporten-schema` 1.120.0, not from the service | user | everything: parties, dialogs, dialog details, search |
| BFF | `GET {DIALOGPORTEN_URL}/health` | none | `/api/health` only |
| SPA | `POST {DIALOGPORTEN_STREAM_URL}` with `Accept: text/event-stream`, `Authorization: Bearer <dialog>` ([`useDialogByIdSubscription.ts:116-129`](https://github.com/Altinn/dialogporten-frontend/blob/0011d957ddbd9d77e31fcce842fc41887297942c/packages/frontend/src/api/hooks/useDialogByIdSubscription.ts#L116-L129)) | dialog | live updates of an open dialog; reconnects with back-off, never blocks the page |
| SPA | `fetch(content.url, Authorization: Bearer <dialog>)` for `mainContentReference`, receipts, correspondence content ([`MainContentReference.tsx:76-81`](https://github.com/Altinn/dialogporten-frontend/blob/0011d957ddbd9d77e31fcce842fc41887297942c/packages/frontend/src/components/MainContentReference/MainContentReference.tsx#L76-L81)); attachment links are plain navigations | dialog | dialog body for app dialogs |
| BFF | Profile `GET users/current` ([`profile/service.ts:154`](https://github.com/Altinn/dialogporten-frontend/blob/0011d957ddbd9d77e31fcce842fc41887297942c/packages/bff/src/graphql/profile/service.ts#L154)) | user | name, e-mail, phone, party on the profile page and in the header |
| BFF | Profile `GET users/current/party-groups/favorites` ([L193](https://github.com/Altinn/dialogporten-frontend/blob/0011d957ddbd9d77e31fcce842fc41887297942c/packages/bff/src/graphql/profile/service.ts#L193)), `PUT`/`DELETE …/favorites/{partyUuid}` ([L59](https://github.com/Altinn/dialogporten-frontend/blob/0011d957ddbd9d77e31fcce842fc41887297942c/packages/bff/src/graphql/profile/service.ts#L59), [L133](https://github.com/Altinn/dialogporten-frontend/blob/0011d957ddbd9d77e31fcce842fc41887297942c/packages/bff/src/graphql/profile/service.ts#L133)) | user | favourite parties |
| BFF | Profile `PATCH users/current/profilesettings` ([L214](https://github.com/Altinn/dialogporten-frontend/blob/0011d957ddbd9d77e31fcce842fc41887297942c/packages/bff/src/graphql/profile/service.ts#L214)) | user | preselected party, language, show client units, show deleted entities |
| BFF | Profile `GET users/current/notificationsettings/parties`, `POST users/current/verification/send`, `GET …/verified-addresses`, `PUT …/notificationsettings/…` ([`notifications/service.ts:23-300`](https://github.com/Altinn/dialogporten-frontend/blob/0011d957ddbd9d77e31fcce842fc41887297942c/packages/bff/src/graphql/notifications/service.ts#L23)) | user | profile → notifications page |
| BFF | Register `POST register/api/v1/dialogporten/parties/query?fields=user.name` ([`username/service.ts:7`](https://github.com/Altinn/dialogporten-frontend/blob/0011d957ddbd9d77e31fcce842fc41887297942c/packages/bff/src/graphql/username/service.ts#L7)), `POST …/set-username` | mp | the profile page's username field (`partyUsername` query, enabled whenever a party uuid is known, [`useUsername.tsx:27`](https://github.com/Altinn/dialogporten-frontend/blob/0011d957ddbd9d77e31fcce842fc41887297942c/packages/frontend/src/pages/Profile/useUsername.tsx#L27)); editing is behind `profile.enableSetUserName` (default off) |
| BFF | Notifications `GET notifications/api/v1/future/log?dialogId=` ([`notifications/service.ts:267`](https://github.com/Altinn/dialogporten-frontend/blob/0011d957ddbd9d77e31fcce842fc41887297942c/packages/bff/src/graphql/notifications/service.ts#L267)) | mp | notification log on a dialog, behind `dialogDetails.enableNotificationLogs` (default **off**, [`featureApi.ts:8-22`](https://github.com/Altinn/dialogporten-frontend/blob/0011d957ddbd9d77e31fcce842fc41887297942c/packages/bff/src/features/featureApi.ts#L8-L22)) |
| BFF | Correspondence `GET correspondence/api/v1/correspondence/{id}/forward/check`, `POST …/forward` ([`correspondence/service.ts:37`](https://github.com/Altinn/dialogporten-frontend/blob/0011d957ddbd9d77e31fcce842fc41887297942c/packages/bff/src/graphql/correspondence/service.ts#L37)) | user | forward-by-e-mail, behind `dialogDetails.enableForwardByEmail` (default off) |
| BFF | Resource Registry `GET resourceregistry/api/v1/resource/resourcelist?includeAltinn2=false&includeApps=true&includeMigratedApps=true` ([`serviceResources/service.ts:77`](https://github.com/Altinn/dialogporten-frontend/blob/0011d957ddbd9d77e31fcce842fc41887297942c/packages/bff/src/graphql/serviceResources/service.ts#L77)), at first use and every 6 h ([`refresh.ts:34-38`](https://github.com/Altinn/dialogporten-frontend/blob/0011d957ddbd9d77e31fcce842fc41887297942c/packages/bff/src/graphql/serviceResources/refresh.ts#L34-L38)) | none | service and organisation filter lists, resource titles in filters |
| BFF | `https://altinncdn.no/orgs/altinn-orgs.json` ([`organizations/service.ts:60`](https://github.com/Altinn/dialogporten-frontend/blob/0011d957ddbd9d77e31fcce842fc41887297942c/packages/bff/src/graphql/organizations/service.ts#L60)), cached 24 h in Redis | none | service-owner names and logos |
| BFF | Azure App Configuration (`APP_CONFIG_CONNECTION_STRING`) for feature flags and the alert banner | – | – |
| BFF | Redis (`ioredis`, connects at import, [`redisClient.ts:5`](https://github.com/Altinn/dialogporten-frontend/blob/0011d957ddbd9d77e31fcce842fc41887297942c/packages/bff/src/redisClient.ts#L5)) | – | sessions (`RevocableRedisStore`, [`server.ts:72`](https://github.com/Altinn/dialogporten-frontend/blob/0011d957ddbd9d77e31fcce842fc41887297942c/packages/bff/src/server.ts#L72)), `idp-sid:*`, token caches, organisations, service resources |
| BFF | Postgres via TypeORM: entities `profile`, `group`, `party`, `saved_search` ([`entities.ts`](https://github.com/Altinn/dialogporten-frontend/blob/0011d957ddbd9d77e31fcce842fc41887297942c/packages/bff/src/entities.ts)); 4 migrations, 90 lines ([`migrations/`](https://github.com/Altinn/dialogporten-frontend/tree/0011d957ddbd9d77e31fcce842fc41887297942c/packages/bff/src/migrations)), run from the TS sources ([`data-source.ts:16`](https://github.com/Altinn/dialogporten-frontend/blob/0011d957ddbd9d77e31fcce842fc41887297942c/packages/bff/src/data-source.ts#L16)) by the same image with `MIGRATION_RUN=true` | – | saved searches, favourite groups, per-`pid` profile row |
| BFF | OpenTelemetry OTLP exporter | – | – |
| SPA | `https://altinncdn.no/fonts/inter/v4.1/inter.css` ([`index.html:6`](https://github.com/Altinn/dialogporten-frontend/blob/0011d957ddbd9d77e31fcce842fc41887297942c/packages/frontend/index.html#L6)); `@altinn/altinn-components` CSS has no external `url()` (checked in the 0.76.4 tarball) | – | the Inter font |
| SPA | `https://js.monitor.azure.com` (Application Insights), Skyra survey | – | – |
| SPA | `/api/features`, `/api/alert-banner`, `/api/isAuthenticated`, `/api/graphql`, `/api/login`, `/api/logout`, `/api/frontchannel-logout` | session cookie | – |
| SPA | reads cookie `AltinnPartyUuid` at start ([`main.tsx:53`](https://github.com/Altinn/dialogporten-frontend/blob/0011d957ddbd9d77e31fcce842fc41887297942c/packages/frontend/src/main.tsx#L53)) | – | preselected party |

What the inbox needs to *work* (list dialogs, open one): Dialogporten GraphQL on the user token with `pid`, Redis,
Postgres, the login flow. Everything else degrades softly except the profile page's settings and favourites.

## 5. Hosting shape

### 5.2 Why not `local.altinn.cloud:8000/arbeidsflate/`

A path prefix needs code changes on both sides:

- SPA: `BrowserRouter` without `basename` ([`main.tsx:60`](https://github.com/Altinn/dialogporten-frontend/blob/0011d957ddbd9d77e31fcce842fc41887297942c/packages/frontend/src/main.tsx#L60)),
  absolute `PageRoutes` (`/`, `/inbox/:id`, `/profile`, …, [`routes.ts`](https://github.com/Altinn/dialogporten-frontend/blob/0011d957ddbd9d77e31fcce842fc41887297942c/packages/frontend/src/pages/routes.ts)),
  nine hard-coded `/api/...` fetches and `window.location.assign('/api/login')`, `location.pathname === '/logout'`,
  `<Navigate to="/" />`, `/favicon.ico`; Vite `base` unset.
- BFF: every route is `/api/*`; after login it redirects to `/` ([`oidc.ts:314`](https://github.com/Altinn/dialogporten-frontend/blob/0011d957ddbd9d77e31fcce842fc41887297942c/packages/bff/src/auth/oidc.ts#L314)),
  and `redirect_uri` is `${HOSTNAME}/api/cb`, so the proxy would have to strip `/arbeidsflate` and the BFF would
  still send the browser to the root.

About ten hunks across both packages, every one in files that change often. Not worth it; the stack already asks for
host entries.
