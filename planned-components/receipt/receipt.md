# Receipt: how the production receipt app works

What `Altinn/altinn-receipt` is, what it calls and how its frontend picks its links. The component itself is described in
[`localtest/components/receipt/README.md`](../../localtest/components/receipt/README.md), the changes to upstream in
[`localtest/upstreaming/receipt.md`](../../localtest/upstreaming/receipt.md).

Research date: 2026-10-20 (task 16 of [`../../TODO.md`](../../TODO.md)), pin `Altinn/altinn-receipt`
[`babc0ed`](https://github.com/Altinn/altinn-receipt/commit/babc0ed23483e8c3fb62dad4da903c6a88024914). Claims read from
code and not observed are marked "not verified".

## What the receipt app is

### Shape

| Part | What |
| --- | --- |
| `src/backend/Altinn.Receipt/` | `Altinn.Platform.Receipt.csproj`, `Microsoft.NET.Sdk.Web`, `net10.0`, top-level `Program.cs`, MVC with one Razor view (`Views/Receipt/receipt.cshtml`), `GenerateDocumentationFile` on. Plain `PackageReference` versions: no central package management, no `global.json`, no analyzers beyond the SDK's. The root `Directory.Build.props` only adds `CSharpier.MsBuild` |
| `src/frontend/` | React 18 with Material UI 4 and axios, TypeScript 4.9, webpack 5, Yarn 3.8.7 (committed `.yarn/releases`, `nodeLinker: node-modules`). `yarn build` emits `dist/receipt.js` (3.1 MB) and `dist/receipt.css` |
| `test/` | xUnit tests for the backend (not run here) |
| `Dockerfile` | three stages: `node:24.21-alpine3.24` builds the bundle, `dotnet/sdk:10.0-resolute` publishes the host, `dotnet/aspnet:10.0-resolute-chiseled` runs it as `$APP_UID` on port 5060, with the bundle copied to `wwwroot/receipt/js/react/receipt.js` and `wwwroot/receipt/css/receipt.css` |
| `.deploy/app.yaml` | a Flux `HelmRelease` of the `altinn-receipt` chart from altinn-studio-ops. The chart's values, including how the signing certificate is mounted, are not public (not verified) |

### Routes (all on the platform host, `platform.{env}.altinn.no` in production)

| Route | Auth | What |
| --- | --- | --- |
| `GET receipt/{instanceOwnerId}/{instanceId}?returnUrl=` | cookie | the Razor page that loads the bundle. The ids are bound but not used server-side; the bundle reads them from `location.pathname` |
| `GET receipt/api/v1/users/current` | cookie | Profile `users/{userId}` for the `urn:altinn:userid` claim |
| `GET receipt/api/v1/users/current/language` | cookie | the language from the Altinn 2 cookie `altinnPersistentContext` (`UL=1033/1044/2068`), else 204 |
| `GET receipt/api/v1/instances/{instanceOwnerId}/{instanceGuid}?includeParty=true` | cookie | Storage `instances/{owner}/{guid}`, plus Register `parties/{partyId}` for the owner |
| `GET receipt/api/v1/application/attachmentgroupstohide` | cookie | the configured `GeneralSettings:AttachmentGroupsToHide` (the adapter copies the same list into `ReceiptAttachmentVisibilityDecider`) |
| `receipt/api/v1/error` | anonymous | ProblemDetails for unhandled exceptions outside Development |
| `GET receipt/js/react/receipt.js`, `receipt/css/receipt.css` | anonymous | static files from `wwwroot` |
| `GET /health` | anonymous | `Healthy`, at the root and not under `/receipt` |

The controller is `[Authorize]` with the `JwtCookie` scheme only
([`ReceiptController.cs`](https://github.com/Altinn/altinn-receipt/blob/babc0ed23483e8c3fb62dad4da903c6a88024914/src/backend/Altinn.Receipt/Controllers/ReceiptController.cs#L69-L184)).
There is no PDP call of its own; access is whatever Storage and Register decide for the user's token.

### Authentication

- `AddJwtCookie` reads cookie `GeneralSettings:RuntimeCookieName` (`AltinnStudioRuntime`) and validates its signature
  against `GeneralSettings:OpenIdWellKnownEndpoint` (Authentication's OpenID metadata). Issuer and audience are not
  checked, lifetime is, and clock skew is zero. HTTP metadata is allowed only in `Development`
  ([`Program.cs:193-213`](https://github.com/Altinn/altinn-receipt/blob/babc0ed23483e8c3fb62dad4da903c6a88024914/src/backend/Altinn.Receipt/Program.cs#L193-L213)).
- A 401 becomes `302 {PlatformSettings:ApiAuthenticationEndpoint}authentication?goto={https://platform.{GeneralSettings:Hostname}{path}{query}}`
  in `UseStatusCodePages`
  ([`Program.cs:252-266`](https://github.com/Altinn/altinn-receipt/blob/babc0ed23483e8c3fb62dad4da903c6a88024914/src/backend/Altinn.Receipt/Program.cs#L252-L266)).
  The endpoint is read from the `PlatformSettings__ApiAuthenticationEndpoint` environment variable first. The browser
  follows this redirect, so the endpoint must be the public origin.
- The receipt calls no Authentication API (no refresh and no exchange). Authentication is only the sign-in target and
  the JWKS source.

### What it calls, and with which credential

| Caller | Call | Credential | Code |
| --- | --- | --- | --- |
| backend | Storage `GET instances/{owner}/{guid}` | `Authorization: Bearer {AltinnStudioRuntime}` | `StorageWrapper` |
| backend | Register `GET parties/{partyId}` | bearer user token and `PlatformAccessToken` from `GenerateAccessToken("platform", "receipt")` | `RegisterWrapper` |
| backend | Profile `GET users/{userId}` | bearer user token and the same platform access token | `ProfileWrapper` |
| browser | `GET {origin}/storage/api/v1/applications/{org}/{app}` | none (anonymous in Storage) | `receiptUrlHelper.ts` |
| browser | `GET {origin}/storage/api/v1/applications/{org}/{app}/texts/{lang}`, trying the user's language, then the others | the `AltinnStudioRuntime` cookie (Storage `[Authorize]`) | `hooks.ts` |
| browser | `GET https://altinncdn.no/orgs/altinn-orgs.json` | none | `receiptUrlHelper.ts` |
| browser | fonts and icons from Google Fonts, `use.fontawesome.com`, `use.fortawesome.com`; logo from altinncdn.no | none | `receipt.cshtml`, `AltinnLogo.tsx` |
| browser (links) | attachments and the PDF: `selfLinks.platform` of each data element | the cookie | `attachmentsUtils.ts` |

Every backend client also sends `Ocp-Apim-Subscription-Key` with the configured `SubscriptionKey` ("Will be inserted
during deploy"). Nothing local checks it.

The platform access token is signed by `Altinn.Common.AccessTokenClient` 3.2.12's `SigningCredentialsResolver`. The
receipt never binds `AccessTokenSettings`, so the resolver reads its default path, `{parent of the working
directory}/accesstoken/accesstokencredentials.pfx`. In the image the working directory is `/app`, so the path is
`/accesstoken/accesstokencredentials.pfx` (read in the decompiled package). This is exactly the Events and
Notifications case: studioctl bind-mounts the shared certificate there. The certificate is password-less, which
the resolver's `new X509Certificate2(fileName)` needs. If the file is missing, `GenerateAccessToken` logs a warning
and returns null, and Register and Profile then answer 401 or 403.

### The frontend's own environment logic

- `getAltinnCloudUrl()` points at `https://platform.at22.altinn.cloud/` when the hostname is `localhost`,
  `127.0.0.1` or `altinn3.no`, and at `window.location.origin` otherwise
  ([`receiptUrlHelper.ts:12-24`](https://github.com/Altinn/altinn-receipt/blob/babc0ed23483e8c3fb62dad4da903c6a88024914/src/frontend/src/utils/receiptUrlHelper.ts#L12-L24)).
  **The receipt must be opened on `local.altinn.cloud`, never on `localhost:<port>`.** On `localhost` it would read
  at22.
- `urlHelper.ts` already knows `local.altinn.cloud(:port)`: "Tilbake til innboks" (back to the inbox) and "log out"
  both go to `http://{host}/`, the localtest start page
  ([`urlHelper.ts:46-50`, `:92-95`](https://github.com/Altinn/altinn-receipt/blob/babc0ed23483e8c3fb62dad4da903c6a88024914/src/frontend/src/utils/urlHelper.ts#L46-L50)).
  A `returnUrl` query parameter overrides the inbox link.
- `makeUrlRelativeIfSameDomain` makes an attachment link relative only when its hostname equals the page's
  ([`urlHelper.ts:108`](https://github.com/Altinn/altinn-receipt/blob/babc0ed23483e8c3fb62dad4da903c6a88024914/src/frontend/src/utils/urlHelper.ts#L108)).
  `platform.local.altinn.cloud` is not `local.altinn.cloud`, so without the `SelfLinksStorage` decorator the links stay
  `https://platform.local.altinn.cloud/…`. That name does not resolve on this machine (`getent hosts` is empty), and
  nothing serves https.

## Still to raise upstream

- **"Tilbake til innboks" once Arbeidsflate exists.** Upstream's frontend sends local hosts to `http://{host}/`.
  Pointing it at `af.local.altinn.cloud` would be a TypeScript change. The vendoring model has no directive mechanism
  for the frontend, so this would mean an upstream PR or living with it. Recommended: live with it, and raise it
  upstream when task 11 lands.
