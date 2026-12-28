# localtest

The localtest app: the stack's front door, and the home of the localtest features that are not a platform component.
A small ASP.NET app published with Native AOT: one binary on `runtime-deps`, no .NET runtime. Each feature keeps its own code folder and its own API under `localtest/api/{feature}/`.

**One front door for both runtimes (task 26).** The proxy routes by host and path prefix to the platform services by
their service names, answers a `503` for a service that is not running, strips `Secure` from an app's cookies, and
takes one registration call per app that routes and provisions it. studioctl (task 27a) and the Aspire package (task
27b) run it as their only front door, publishing the public port 8000 onto the container's 8080: studioctl-server's
discovery and the package's `AddAltinnApp` register the apps here. The stack-wide rules this app implements (routes,
service discovery without pass-through, the `503`s, the registration, the public host names) are summarised in
[`../CONVENTIONS.md`](../CONVENTIONS.md#the-front-door).

| Feature | Folder | API |
| --- | --- | --- |
| Proxy: one origin, `local.altinn.cloud:8000` by default (`Localtest:PlatformEndpoint`), split by host name and path prefix onto the platform services by name and onto the registered apps; the 503s; the app registration with provisioning; the frontend dev server's route | `Proxy/`, `Provisioning/` | `localtest/api/apps/`, `localtest/api/routes/` |
| ID-porten: a fake OpenID Connect provider whose login page is the test-user picker; production Authentication signs in against it as against ID-porten | `IdPorten/` | `localtest/api/idporten/` |
| Maskinporten: discovery and JWKS that production Authentication's `exchange/maskinporten` trusts, and the minting `/Home/GetTestOrgToken` uses | `Maskinporten/` | `localtest/api/maskinporten/` |
| Home: the old localtest's start page and test helpers (`/`, `/Home/LogInTestUser`, `/Home/GetTest*Token`, `/Home/Localtest/Version`), which sign in and exchange tokens through production Authentication; the start page links to Grafana while its route is live | `Home/` | `/`, `/Home/…` (the old contract) |
| Storage instances: a query page for Storage's `GET storage/api/v1/instances` with a test user's or a service owner's token, the instance, its data elements, and links to the inbox, the dialog, the app or the receipt while they run | `Home/Instances/` | `/Home/Instances…` ([Storage instances](#storage-instances)) |
| Authentication: production Authentication's authorization-code flow for a seeded OIDC client, run headlessly; tokens with `pid`, refresh | `Authentication/` | `localtest/api/authentication/` |
| Test tool: a mock of the online test tool's platform access token generator, signed with the shared certificate, for the components that fetch their tokens from it ([Test tool](#test-tool-mockporten)) | `TokenGenerator/` | `mockporten/api/GetPlatformAccessToken`, for now also `/api/GetPlatformAccessToken` |
| Nets Easy: a fake of the payment provider apps use (the Payment API app-lib calls, a hosted payment page that sends the browser back to the app, an inspection API for tests), its payments in memory | `Nets/` | `localtest/api/nets/`, for now also `/v1/payments` ([Nets Easy](#nets-easy)) |
| Minimal mode: the platform services whose address is the front door's own, emulated in memory under their public prefixes (task 35); nothing of it is registered or mapped otherwise | `Emulation/` | the services' own paths ([Minimal mode](#minimal-mode)) |

| File | What |
| --- | --- |
| `Program.cs` | Composition: service discovery (core and configuration provider), dedicated hosts first, then the app-frontend files, routing, the features' endpoints, the catch-all forwarder |
| `LocaltestSettings.cs` | Settings the features share: the public `Localtest:PlatformEndpoint` (the public host and port are its own), the dedicated subdomains `Localtest:PublicSubdomains`, and the shared test certificate's path |
| `Tokens/` | `SigningKey.cs`: RS256 keys (generated, or the shared certificate's), JWKS and a hand-written JWT writer, used by the identity features; `TokenErrorResponse.cs`, the token endpoint error both fakes answer |
| `IdPorten/` | The fake ID-porten: `IdPortenApi.cs` (endpoints and picker), `AuthorizationCodes.cs`, `TestUsers.cs` (the register's test users, also used by Home), `AuthLevels.cs` |
| `Maskinporten/` | The fake Maskinporten: `MaskinportenApi.cs` (metadata, JWKS, token endpoint, minting) |
| `Home/` | `HomeApi.cs` (the old contract), `AuthenticationClient.cs` (the headless sign-in and the exchanges over HTTP; its upstream half is shared with `Authentication/`), `StudioToken.cs` (Designer's token, for `/Home/GetTestStudioToken` and the provisioning) |
| `Home/Instances/` | The instances page: `instances.html` (the form, embedded in the binary), `InstancesApi.cs` (the endpoints and the token), `InstanceQuery.cs` (the URL state: Storage's parameters and the token's), `StorageClient.cs`, `InstancesPages.cs` (the HTML), `InstanceLinks.cs` (which links work, the dialog id, the parties' URNs); `Home/TestTokens.cs` holds the tokens `/Home/GetTest…Token` and the page share |
| `Authentication/` | `AuthenticationApi.cs` (endpoints), `CodeFlow.cs` (the code flow over HTTP), `SeededClients.cs` (the seeded clients' ids, secrets and redirect URIs) |
| `Nets/` | The fake Nets Easy: `NetsApi.cs` (the Payment API, the page's endpoints, the inspection API, validation, Nets' JSON), `NetsPayments.cs` (the process-wide store `NetsState.Payments` and each payment's state machine), `HostedPaymentPage.cs` (the HTML), `NetsWebhooks.cs` (the app's webhooks) |
| `TokenGenerator/` | `TokenGeneratorApi.cs`: the test tool's `GetPlatformAccessToken` under `/mockporten/` (and for now at the root), its parameters and basic auth, and the token as `AccessTokenGenerator` writes it |
| `LocaltestJsonContext.cs` | Source-generated JSON for every feature (Native AOT has no reflection serializer) |
| `Proxy/PlatformRoutes.cs` | The route table: dedicated hosts and path prefixes to service names, the rewrite, the optional groups for the hints, the public host names |
| `Proxy/Forwarder.cs` | Resolves a request, forwards it with [YARP](https://github.com/dotnet/yarp)'s `IHttpForwarder` (platform routes through service discovery's handler), the transform (original `Host`; the rewrite; `Secure` removed from an app's cookies), and the error path |
| `Proxy/ComponentUnavailable.cs`, `Proxy/ServiceCalls.cs` | The 503 problem details and page ("not running", "not answering"), and how a call to a name without an address fails |
| `Proxy/AppRoutes.cs`, `Proxy/DevServerRoute.cs`, `Proxy/RoutesApi.cs` | The registered apps (with their last provisioning) and the frontend dev server, saved on `/data`, and the API the runners use |
| `Provisioning/` | The deploy steps, copied from studioctl's provisioning library (`AppId.cs` says what changed): `LocaltestProvisioner.cs`, `RunningAppSource.cs`, and `AppProvisioning.cs`, which runs them for a registration |
| `Emulation/` | The minimal mode: `Emulation.cs` (the two calls `Program.cs` makes), `EmulationMode.cs`, one folder per emulated service, the test-data store with its copies of the Register's format files and seed, the static PDF; [its README](Emulation/README.md) |
| `Telemetry/` | `FrontDoorTelemetry.cs`: OpenTelemetry (ASP.NET Core and HttpClient instrumentation, the emulated services' spans) only when `OTEL_EXPORTER_OTLP_ENDPOINT` is set; `LocaltestOtlp.cs`, the stack's one copy of the OTLP helper (the components inline the rule; `../components/shared/Otlp.Tests` tests it; [Telemetry](#telemetry)) |
| `Dockerfile` | Native AOT publish for the build machine's architecture (`linux-musl-arm64` or `-x64`); listens on 8080 |
| `tests/` | `Localtest.Tests.csproj`, xunit v3: the route table, the 503s, the registration API against a fake app and a fake platform on loopback ports, the telemetry (`TelemetryTests.cs`, against an in-process stand-in collector; inherited `OTEL_*` variables are cleared first); the instances page (`InstancesPageTests.cs`, against a fake Storage, Authentication and Register); `tests/Emulation/`, the minimal mode; `NetsTests.cs`, the Nets fake (`dotnet test tests`) |
| `../smoke/nets.sh` | Against the running stack, either mode: the Nets fake's API as app-lib calls it, a payment paid through the inspection API, one through the hosted page, one cancelled and terminated; 22 checks |
| `smoke-test.sh` | Against the running stack: the routing contract, the 503, the registration API and the dev-server route, the fake ID-porten and Maskinporten, the test tool's token generator (`/mockporten/`), and the Home contract (sign-in at every level, party cookies, token helpers), and the monitoring routes (with the group on: Grafana's health, an OTLP export through `/otlp`, the Home link, the front door's own server and client span for a forwarded request and none for an export through `/otlp`, read back from VictoriaTraces through Grafana; off: the `503` naming the group and no link, and `/otlp`: an export reaching minimal mode's `otel-files`, or without a receiver the `503` naming the group). 87 checks, 89 with the monitoring group, in both modes; in minimal mode 9 more, one per emulated service (the header and one answer); `PROXY_CHECKS=0` skips the 14 registration checks |

## Proxy

### Upstreams by service name

Every platform destination is `http://<service>` with no port (`http://storage`), and every call the app makes to a
component goes the same way (`http://authentication/…`, `http://register/…`, the provisioning's calls).
[`Microsoft.Extensions.ServiceDiscovery`](../../planned-components/service-discovery.md) resolves the name from the
configuration key `services:<service>:http:0`, which the runtime sets as the environment variable
`services__<service>__http__0=http://<alias>:<port>`. Registered are the core and the configuration provider only,
**not the pass-through provider**: a name without an entry fails at once (service discovery throws
`InvalidOperationException: The endpoint collection contains no endpoints`), without a DNS lookup, and the front door
answers "not running" for it. The factory clients get the resolving handler through `ConfigureHttpClientDefaults`; the
forwarder wraps its own `SocketsHttpHandler` with `IServiceDiscoveryHttpMessageHandlerFactory.CreateHandler`, for the
platform routes only: an app's and the dev server's addresses (`http://host.docker.internal:5005`) are not names the
configuration knows, so they go through the plain handler, and the provisioning reads the app through a plain client.
The `services__*` variables are the override: there is no other upstream setting. A `Host` header the caller sets is
kept (the forwarder sets the browser's, the Authentication client the public one), since the resolver only fills one
in.

### Routes

In order:

1. **Dedicated hosts** own every path, the localtest app's own endpoints included. They are subdomains of the public
   host, the host of `Localtest:PlatformEndpoint` (default `local.altinn.cloud`): `pdf.<host>` → `pdf3`,
   `workflow-engine.<host>` → `workflow-engine`, `af.<host>` → `arbeidsflate`, `am.ui.<host>` → `access-management-ui`
   (the Access Management GUI, task 68: everything it serves is under `/accessmanagement/`, the API's prefix on the main
   host, so it needs a host of its own; two labels, as production's `am.ui.<env>`), and `app-frontend.<host>` → the
   frontend dev server while one is registered (below; without one that host is served like the main host). The runner
   lists the subdomains that are on in `Localtest:PublicSubdomains` (comma-separated, from the manifest's `public`
   section; unset is all five): one the app does not know stops its start, a known one left out is served like the main host.
   The issuers, redirect URIs and links below follow the same origin, including the seeded `arbeidsflate-localtest`
   client's `http://af.<host>:<port>/api/cb`.
2. **`/app-frontend/`**: the built app-frontend (`FRONTEND_DIST`, mounted at `/frontend`) as static files, with
   `Access-Control-Allow-Origin: *` and `Cache-Control: no-cache`. The apps' asset base.
3. **The localtest app's own endpoints**: `GET /health`, `localtest/api/…` (below), the start page and `/Home/…`
   (Home), and `GET /mockporten/api/GetPlatformAccessToken` with, for now, `GET /api/GetPlatformAccessToken`
   ([Test tool](#test-tool-mockporten)), and, for now, the fake Nets Easy's API at `/v1/payments` ([Nets
   Easy](#nets-easy)).
4. **The platform proxy's route** (task 71): `/platform-proxy/{org}/{app}/{api}/…` → `platform-proxy` as `/{api}/…`,
   only for a registered app (a 404 problem otherwise; the default stack's 503 when the container is down) of the
   stack's service owner (`Localtest__ServiceOwner`; a 403 problem naming both orgs and the command otherwise), with
   every `l5d-` header of the request removed and `l5d-client-id` set to the app's service account's Linkerd identity
   (`<org>-<app>-deployment.default.serviceaccount.identity.linkerd.cluster.local`), as Linkerd sets it in a runtime
   cluster; `Proxy/PlatformProxyRoute.cs`, [`../components/platform-proxy/README.md`](../components/platform-proxy/README.md).
   In minimal mode the route is emulated: the same 404, and for a registered app the prefix removed and the request
   answered as `/{api}/…` ([`Emulation/`](Emulation/README.md)).
5. **App routes**: `/{org}/{app}/…` → the registered address, path unchanged.
6. **Platform prefixes** on any other host, matched on segment boundaries, first match wins:
   `/dialogporten/graphql` → `dialogporten-graphql` with the prefix rewritten to `/graphql` (APIM does the same in
   front of the GraphQL host); `/dialogporten/` → `dialogporten-webapi`; `/storage/dialogporten/` →
   `dialogporten-adapter`; `/storage/` → `storage`; `/register/`, `/profile/`, `/authentication/`, `/authorization/`,
   `/events/`, `/notifications/`, `/receipt/`, `/correspondence/` → the service of that name; `/accessmanagement/` →
   `access-management`; `/resourceregistry/` → `resource-registry`; `/grafana/` → `grafana` (Grafana serves from that
   sub-path, `GF_SERVER_SERVE_FROM_SUB_PATH`); `/otlp/` → `otlp`, a role rather than a container: the
   runner announces whichever OTLP receiver runs as `services__otlp__http__0` (studioctl: the monitoring group's
   `otel-collector`, or minimal mode's `otel-files`, which writes JSON Lines files), at its OTLP/HTTP port, with the
   prefix removed (`/otlp/v1/traces` arrives as `/v1/traces`): OTLP over HTTP on the public origin, for a program that
   cannot send gRPC, such as a browser or a script (`OTEL_EXPORTER_OTLP_ENDPOINT={origin}/otlp`, `http/protobuf`). It
   needs no host port of its own. The apps get the gRPC receiver instead: its gRPC port, published on a free loopback
   port (task 54; a v9 app sends gRPC only, which needs HTTP/2 that this plain-HTTP/1.1 front door does not speak). `/grafana/` is the `monitoring` group's (studioctl's
   `--with monitoring`); so is `otlp` in the 503's group: minimal mode always runs its receiver, so only the default
   stack without the group has none. Paths are passed on unchanged except for the GraphQL and OTLP rewrites.
7. Anything else: `404` with the text "No app is registered for this path. Start it with studioctl run or an Aspire
   AppHost (or, with this app as the front door, run-app.sh <app-dir> <port>)."

A prefix requested without its trailing slash (`/storage`, `/ttd/app?x=1`) is redirected with `301` to the slashed
path, query kept, as nginx did; not `/dialogporten/graphql`, which is the GraphQL endpoint itself. Matching is ordinal
and case-sensitive, like the nginx locations. `GET localtest/api/routes` lists the table with each service's address (null:
not running) and the dev-server route.

### When a service cannot answer

Both are `503 Service Unavailable` with `Cache-Control: no-store`, as RFC 9457 problem details
(`application/problem+json`, with the extension members `component` and `group`), or the same content as a small HTML
page when the request ranks `text/html` above JSON (a browser). Ported from studioctl-server's front door.

| Case | Title | Detail |
| --- | --- | --- |
| The service has no address (`services__<name>__http__0` is not set) | `Component not running` | Names the service and, for an optional group (`dialogporten`, `receipt`, `correspondence`, `arbeidsflate`, `access-management` for `access-management-ui`), the group with both runtimes' hints: `studioctl env up -r localtest-v2 --with <group>`, and `.With<Group>()` or `.WithGroup("<group>")` on `AddAltinnLocaltest()` in an Aspire AppHost. For `monitoring` (Grafana, the collector) only the studioctl command, and that an Aspire AppHost does not run the group: its dashboard shows the telemetry |
| The address does not answer (refused, timed out, unknown host) | `Component not answering` | The forwarder's error and its message (the old `502` text), and `studioctl env logs -r localtest-v2 -c <name>` and `env status`; for an app, whether it still runs; for the dev server, how to remove its route |

A request the client cancelled answers nothing. An app path without a registered app keeps its `404` hint.

### What it does to a request

- **Streams** both ways, unbuffered: server-sent events (`events/api/localtest/stream`) and downloads arrive as the
  upstream writes them; WebSocket upgrades are passed on.
- **Headers**: YARP's default transform (all headers copied, `X-Forwarded-For`, `-Proto` and `-Host` set), plus the
  original `Host`, because the components and apps build their own links from it.
- **Cookies**: a platform component's `Set-Cookie` passes unchanged; the components set no `Secure` cookie over plain
  http themselves (task 21b, [`reviews/cookies.md`](../reviews/cookies.md)). On an app's route the `Secure` attribute
  is still removed, because app-lib's `keepAlive` sets the runtime cookie `Secure` in every environment and the browser
  refuses it from this plain-http origin (task 22 removes this).
- **Limits**: request bodies up to 200 MB; an upstream may stay silent for 5 minutes (PDF generation, big uploads)
  before the request fails; connect timeout 5 seconds.
- Connections to an upstream are recycled every 30 seconds, so a recreated container's new address is picked up.

### Registering an app (`localtest/api/apps/`, anonymous)

One call routes an app and deploys it to the platform the way Altinn Studio deploys one: the app runner (`studioctl
run`, `AddAltinnApp` on the app's ready event, `run-app.sh`) gives the app's address, and the front door reads the
rest from the running app.

| Call | What |
| --- | --- |
| `PUT apps/{org}/{app}` with `{ "url": "http://host.docker.internal:5005" }` | Validates (org and app are lower-case letters, digits and hyphens; not an org that is a platform prefix, `localtest`, `mockporten`, `app-frontend`, `health`, `platform-proxy` or `v1` (the Nets fake's root path); the URL is an http(s) origin without a path or query; `400` otherwise), stores the route, then provisions from the app's API under `{url}/{org}/{app}/` (`api/v1/applicationmetadata`, `api/v1/meta/authorizationpolicy`, `api/v1/applicationlanguages`, `api/v1/texts/{lang}`, `testData.json`): the test users to the Register, metadata and texts to Storage, the policy to the PDP, the Resource Registry's subject reload, Access Management's refresh, the PDP's cache refresh (`POST authorization/api/localtest/refresh`, task 82: a decision cached before reads the new test data at once), and Dialogporten's sync when `dialogporten-adapter` has an address. `200` with the route and its provisioning (`state`, `at`, `result`: `textCount`, `hasPolicy`, `hasTestData`, `dialogporten` `Skipped`/`Synced`/`Failed`, `warnings`: parties of other data Access Management's refresh reports as not imported, task 76). A **rejected** provisioning (task 79; the owner, 2026-12-27: "Errors in testData.json should make the app registration fail and the app should stop with an obvious error"): the app's own artefacts make it impossible, so registering again changes nothing until the app is fixed: the Register refused its test data (`422` with every error; the Register keeps its previous data), Access Management could not apply the app's own entries (users its import did not take, role codes or packages it does not know; the app's test data is taken out of the Register again), or a service refused an artefact as invalid (`400`/`422`). It answers `422` problem details with `app` and `errors` (one line per error: the entry, what is wrong, what to do), the listing shows `state` `rejected` with `error` and `errors`, and the route keeps the app but answers every request with those errors (`503`, problem details or an HTML page, `Proxy/AppRejected.cs`), so an app started by hand shows why it does not work. The runners print the errors, stop the app and do not retry. A **failed** provisioning (the platform failed: a service down or not answering, `5xx`, or any answer but success to the PDP's cache refresh) keeps the route and answers `502` problem details naming the failing request (or the service without an address); register again to retry. Idempotent: a repeat provisions again and keeps the registration time |
| `DELETE apps/{org}/{app}` | Removes the app's test users from the Register, refreshes Access Management and then the PDP's caches (task 82) and removes the route; `204`, also when there was no route. Storage, the policy store and the Resource Registry keep the app, as they keep one Designer no longer deploys. A failed deprovisioning still removes the route and answers `502` |
| `GET apps` | Every route with its address, registration time and last provisioning |

Platform calls go by service name; the Studio token (Designer's `studio`/`studio.designer` platform access token,
exchanged through production `exchange/altinnstudio`) is minted in-process, as `/Home/GetTestStudioToken` does. One
provisioning runs at a time.

### The frontend dev server (`localtest/api/routes/`, anonymous)

| Call | What |
| --- | --- |
| `PUT routes/frontend-dev-server` with `{ "url": "http://host.docker.internal:8080" }` | Every path on `app-frontend.local.altinn.cloud` goes to the frontend dev server (`studioctl run --dev-frontend` sends it under localtest-v2 and `DELETE`s it when the run stops). Same URL rules as an app |
| `DELETE routes/frontend-dev-server` | Back to the built app-frontend under `/app-frontend/`; `204` |
| `GET routes` | The platform route table with each service's address, and the dev-server route |

App routes are saved to `/data/app-routes.json` (`Proxy__AppRoutesFile`) and the dev-server route next to it
(`frontend-dev-server.json`), on the `localtest-data` volume (`localtest-v2-localtest-data` under studioctl,
`altinn-localtest-localtest-data` under Aspire), and read at start, so a recreated container keeps routing.
Nothing watches the files.

### Port

The image listens on **8080** (`ASPNETCORE_HTTP_PORTS=8080`, `EXPOSE 8080`), the stack's conventional port, and answers
`/health`. The public port (8000 by default; studioctl's `--port`, Aspire's `PublicPort`) is what a runtime publishes
onto it, and the port of `Localtest:PlatformEndpoint`.

## ID-porten

A fake ID-porten for production Authentication (`components/authentication/`), whose `idporten` provider points here
by configuration, so
Authentication's own OIDC client and token validation run.

| Endpoint (`localtest/api/idporten/`) | What |
| --- | --- |
| `GET .well-known/openid-configuration` | Issuer `{Localtest:PlatformEndpoint}localtest/api/idporten` (default `http://local.altinn.cloud:8000/…`, or `IdPorten:Issuer`), endpoints (`end_session_endpoint` included), `S256` |
| `GET jwks` | The RS256 public key, generated at start (tokens live 5 minutes; Authentication's localtest key retriever fetches the JWKS on every validation, so a restart only drops logins in flight) |
| `GET authorize` | The picker: every test user's own party (`UserSelect=userId.partyId`) and the level 0-4 (`AuthenticationLevel`), preselected from the highest known `acr_values`, else 3. Keeps `client_id`, `redirect_uri`, `state`, `nonce`, `scope` and the PKCE challenge in hidden fields |
| `POST authorize` | The form: a one-time code (60 s) for the picked user, then `302 {redirect_uri}?code&state` |
| `POST token` | `authorization_code` with `redirect_uri`, `client_id` and the S256 `code_verifier` checked; answers a signed `id_token` (`aud` = client id, `nonce`, `auth_time`, `sid`) and `access_token` (`client_id`, `scope`: the `authorize` request's, `openid` when it had none; Authentication's sign-in asks for `openid`, a script that wants a user token with other scopes asks for them and takes the token to production `exchange/id-porten`, see `components/authentication/README.md`) |
| `GET endsession` | RP-initiated logout, as ID-porten's: `302` to `post_logout_redirect_uri` (on the platform origin, else `400`) with `state` appended; without one a plain "signed out" page. `id_token_hint` and `client_id` are accepted and not checked. Production Authentication's `openid/logout` sends the browser here (`OidcProviders:idporten:LogoutEndpoint`) with its `logout/handleloggedout` as the redirect. The fake keeps no login session (codes are one-time), so nothing is ended |

Both tokens carry `iss`, a pairwise `sub`, `pid` (or `urn:altinn:userid` for a self-identified test user without a
national identity number), `acr` (level table in `IdPorten/AuthLevels.cs`, kept in step with Authentication's
`OidcProviders:idporten:AuthLevels`), `amr: ["TestID"]`, `actual_iss`, `jti`, `iat`, `nbf`, `exp`. JWTs are written
by hand (`Tokens/SigningKey.cs`): the IdentityModel token libraries are not verified for Native AOT. Test users
come from the register's `register/api/localtest/test-users`, read by service name (`http://register/…`), not through the front door. The list is cached for 5 s (`IdPorten/TestUsers.cs`), and every write of the provisioning to the Register's test data (step 1, a deprovisioning, a rejection's rollback) drops it, so a read that started before the write is never served after it (task 84); minimal mode reads the emulated store uncached.

## Maskinporten

A fake Maskinporten for production Authentication's `exchange/maskinporten`, whose `MaskinportenWellKnownConfigEndpoint`
points here. The exchange accepts a token when that URL contains the token's `iss`, so the issuer is
`{Localtest:PlatformEndpoint}localtest/api/maskinporten/` (or `Maskinporten:Issuer`).

| Endpoint (`localtest/api/maskinporten/`) | What |
| --- | --- |
| `GET .well-known/oauth-authorization-server` | Issuer, `jwks_uri`, `token_endpoint`, `token_endpoint_auth_methods_supported` (`private_key_jwt`), `jwt-bearer` |
| `GET jwks` | The RS256 public key, generated at start |
| `POST token` | Anonymous, `application/x-www-form-urlencoded`: `grant_type=urn:ietf:params:oauth:grant-type:jwt-bearer` (else `400 unsupported_grant_type`) and `assertion`, a compact JWT. Answers `200 {access_token, token_type: "Bearer", expires_in: 1800, scope}` |

The token endpoint reads only the assertion's payload: the header and signature are ignored (an unsigned `alg: none`
assertion is accepted) and `exp` and `aud` are not checked. A missing or undecodable assertion, or one without `iss`,
is `400 invalid_request`. The token's `client_id` is `iss`, its `scope` the assertion's `scope` (echoed, empty when
absent). The organisation number, which becomes `consumer` (`0192:{orgNumber}`), is the first that applies:

1. `consumer_org` in the assertion;
2. `iss` when it is exactly nine digits (the client id is the organisation number);
3. a client id `<org>-localtest` (an app's local client, which the app runners write): that service owner's number in
   the CDN's organisation list, Digdir's for `ttd` (below, [Service owners](#service-owners));
4. 991825827 (Digdir), which production `exchange/maskinporten?test=true` turns into `ttd`.

There is no client table and no client is refused; one Information line names the client id and the rule that applied.
`/Home/GetTestOrgToken` mints in-process with the same `MaskinportenApi.Mint` (`client_id` `localtest`): `iss`, `scope`,
`client_id`, `consumer`, `jti`, `iat`, `nbf`, `exp` (30 minutes).

## Home

The old localtest's login contract, which the app-frontend Cypress suite, app-lib's `LocaltestValidation`, scripts
and developers use. Nothing is minted as an Altinn
token: user tokens come from production Authentication's sign-in against the fake ID-porten, org and Studio tokens from
its production exchanges. Calls to Authentication go by service name (`http://authentication/…`) with the public `Host`.

| Endpoint | Behaviour |
| --- | --- |
| `GET /`, `/Home`, `/Home/Index` | Start page: `<select id="UserSelect">` with `userId.partyId` options (`Name`, and `Name for Org` for each party in the user's register `parties`), `AuthenticationLevel` 0-4 (default 2), optional `AppPathSelection`; `?goto=` becomes `RedirectUrl` |
| `POST /Home/LogInTestUser` | Form or JSON: `UserSelect`, `AuthenticationLevel` (-1 skips the login), `action`, `RedirectUrl`, `AppPathSelection`. Runs the production sign-in headlessly (production `authentication?goTo=`, a code from the fake ID-porten for the chosen user, production `upstream/callback`), appends its cookies with `AltinnPartyId`/`AltinnPartyUuid` replaced by the selected party (Authentication sets them without `Secure` over http; the JWT keeps the user's own party, as in production). `action=reauthenticate` answers 204; otherwise redirects to `RedirectUrl` (same origin only), else `/{AppPathSelection}/`, else `/` |
| `GET /Home/Localtest/Version` | `8` (`application/json`), the version `LocaltestValidation` in app-lib probes |
| `GET /Home/GetTestUserToken[/{userId}]?userId&partyId&authenticationLevel` | Same headless sign-in; returns the JWT and sets the cookies (party cookies on `partyId` when given). Default level 2 |
| `GET /Home/GetTestOrgToken[/{org}]?org&orgNumber&authenticationLevel&scopes` | A fake Maskinporten token for the service owner `org` (query or path) and `scopes` (default the service-owner instance scopes), exchanged through production `exchange/maskinporten`, which answers level 3 and names the org from the organisation number. A service owner in the CDN's list gets its own number whatever `orgNumber` says, since the app libraries send Digdir's for every org; `ttd` gets Digdir's, which `test=true` turns into `ttd`; `digdir` is exchanged without `test=true`, so it stays `digdir`. Without `org`, or for an org the list does not have, `orgNumber` (default 991825827) with `test=true`, so such an org comes out as `ttd`. `authenticationLevel` is accepted and ignored ([Service owners](#service-owners)) |
| `GET /Home/GetTestStudioToken` | Designer's credential: a platform access token with issuer `studio` and app `studio.designer`, signed with the shared test certificate (`Localtest:AccessTokenCertificatePath`, `/certs` mounted from `../certs`), exchanged through production `exchange/altinnstudio`. Carries `urn:altinn:app=studio.designer`, which Storage's and Authorization's `StudioDesignerAccess` policy requires for pushing metadata, texts and policies |

## Service owners

`ServiceOwners/ServiceOwners.cs`, a byte-identical copy of the Register fake's
(`components/register/fakes/Altinn.Register.Localtest/TestData/ServiceOwners.cs`; `TestDataTests` fails when they differ),
downloads the CDN's organisation list (`Localtest:ServiceOwnersUrl`, default `https://altinncdn.no/orgs/altinn-orgs.json`;
empty turns it off, as in the tests) at start and on the first org token, with a client of its own (the factory clients
resolve service names only). It is kept until the container stops; a failed download is retried after a minute, and
until then Digdir is the one service owner. It gives `/Home/GetTestOrgToken` and the fake Maskinporten's local clients
their organisation numbers, so an app's service tasks and PDFs act as the app's own org, and in minimal mode it gives the
emulated exchange its org codes and the test data its service owners. `ttd` has no number in the list and always
gets Digdir's, also offline.

Production `exchange/maskinporten` looks the organisation code up in `https://altinncdn.no/orgs/altinn-orgs.json`, so a
service-owner org token needs internet access from the authentication container.

## Test tool (`mockporten`)

A mock of the online test tool's platform access token generator (`altinn-testtools-token-generator`, source
[Altinn/AltinnTestTools](https://github.com/Altinn/AltinnTestTools) `TokenGenerator/GetPlatformAccessToken.cs`), for the
components whose development setup fetches platform access tokens from it, so the stack never calls the internet for
one. It answers under the fixed prefix `/mockporten/` (the owner's choice, 2026-10-29; the path below it is the real
tool's), on the public origin like the stack's other token issuers (`http://local.altinn.cloud:8000/mockporten/api/…`)
and inside the network as `http://localtest:8080/mockporten/api/…`. The interface is the one
[altinn-auth#4052](https://github.com/Altinn/altinn-auth/issues/4052) plans for Mockporten, so a consumer can later be
pointed there instead; later test-tool-compatible endpoints (`GetEnterpriseToken`, `GetPersonalToken`) belong under the
same prefix. The route is not configurable; only the consumers' URLs are (their environment variables in the manifest).

**For now also at the root**, `GET /api/GetPlatformAccessToken` (the owner's decision, 2026-10-29: "Can't we just use
the root /api in front-door for now?"), the same handler: Access Management's token source calls
`{Endpoint}/api/GetPlatformAccessToken` with an absolute path, so it cannot reach the prefixed route until the upstream
setting for the full URL is synced (TODO.md task 66). Only that one path: the rest of `/api/` is not the front door's
(it falls through to the app routes' 404; no platform prefix, emulated service or app can be at `/api/GetPlatformAccessToken`,
since app names are lower-case). It goes when Access Management is given the full URL.

| `GET mockporten/api/GetPlatformAccessToken` | |
| --- | --- |
| Basic auth | Required, as at the real tool: without an `Authorization: Basic` header (or with another scheme) `401` with `WWW-Authenticate: Basic`; credentials that do not decode as `user:password` `400`. Any user name and password are accepted |
| `app` | Required, the real tool's rule (letters, digits, `_` and `-` in dot-separated parts, 2 to 50 characters); becomes `urn:altinn:app`. Otherwise `400` |
| `ttl` | The lifetime in seconds, an unsigned 32-bit integer; default 1800 and no maximum, as at the real tool. Otherwise `400` |
| `org` | The issuer, as at the real tool: `platform` (the default) or `ttd`. Otherwise `400` |
| `env` | Accepted and ignored (logged at Information with the user name) |
| Answer | `200 text/plain`, the bare token |

The token is what `Altinn.Common.AccessTokenClient`'s `AccessTokenGenerator.GenerateAccessToken(issuer, app)` writes in
production, signed with the shared test certificate (`Localtest:AccessTokenCertificatePath`): header `alg` RS256, `kid`
the certificate's thumbprint, `x5t`, `typ` JWT; claims `urn:altinn:app`, `nbf` (five seconds before now, the client
library's `ValidFromAdjustmentSeconds`), `exp` (now plus `ttl`), `iat`, `iss` and `aud` `platform.altinn.no`. Every
component validates platform access tokens against that certificate (`Altinn.Common.AccessToken`'s handler, which
checks the signature and the lifetime, not the issuer or audience), so they accept it unchanged. Issuer `platform`
because it is the real tool's default (its `PlatformAccessTokenIssuerName`) and what production's own generators use for
these calls. Differences from the real tool: no `actual_iss` claim (production's tokens have none), no `dump`, `env` not
checked, and the `400` body is plain text. `tests/TokenGeneratorTests.cs` checks the claims, the signature against the
certificate's public key with the validator's parameters, the basic auth, `app`, `org` and `ttl`.

## Nets Easy

A fake of Nets Easy (Nexi Checkout), the payment provider app-lib's payment task uses (the owner, 2026-12-26: "Add a
nets fake (payment) in the front door (similar to the other fakes). Use a global variable to hold payment state needed
for the Apis."). The app is unchanged: app-lib's own `NetsPaymentProcessor` and `NetsClient` run, and both runners give
every app on the stack `NetsPaymentSettings__BaseUrl` (`{origin}/localtest/api/nets/`) and a placeholder
`NetsPaymentSettings__SecretApiKey` ([CONVENTIONS](../CONVENTIONS.md#what-the-app-runner-pushes)). The flow crosses the
browser, which plain canned routes cannot do ([survey](../browser-tests/fakes/README.md), section 7): the app creates a
payment, the browser goes to the hosted page, comes back to the `returnUrl` the app sent, and the app asks for the
status.

**The Payment API** (Payment API v1, the part app-lib 8 and 9 call; both lines send the same requests, v9's `returnUrl`
without the `#`):

| Endpoint (`localtest/api/nets/`, and for now the root) | What |
| --- | --- |
| `POST v1/payments` | Validates as Nets does what the app depends on: an `order` with at least one item (each with `reference`, `name`, `quantity`, `unit` and integer `unitPrice`, `grossTotalAmount`, `netTotalAmount`), an integer `amount` above 0 that is the sum of the items' `grossTotalAmount`, a three-letter `currency`, and a `checkout` with `integrationType` `HostedPaymentPage` and absolute `termsUrl` and `returnUrl` (`cancelUrl` optional). `400 {"errors": {"<field>": ["…"]}}` otherwise, Nets' format. `201 {paymentId, hostedPaymentPageUrl}`: a 32-hex id and `{origin}/localtest/api/nets/hostedpaymentpage/?pid={id}` (the app adds `&language=nb-NO`) |
| `GET v1/payments/{id}` | `200 {payment: {…}}` in Nets' field names: `paymentId`, `summary` (`reservedAmount` and `chargedAmount` once paid, `{}` before: app-lib calls a payment paid when `chargedAmount` > 0), `consumer` (the one the app sent in `checkout.consumer`, a company's `contact` as `contactDetails`, email and phone number with the person or the contact; `{}` without one), `paymentDetails` (once paid `CARD`, `Visa`, Nets' test card `492500******0004`, `1230`), `orderDetails`, `checkout` (`url`: the hosted page, which app-lib requires; `cancelUrl`), `created`, `charges` (once paid: one charge of the full amount with the order items), `terminated`, `myReference` |
| `PUT v1/payments/{id}/terminate` | `204`, also again (idempotent); `400` with `errors` for a paid payment (Nets terminates only a checkout that has not completed) |

Every call needs a non-empty `Authorization` header (Nets' secret key, sent without a scheme): `401` otherwise. Any key
is accepted; none is logged or kept. `404 {message, code, source}` for an unknown payment.

**Why also at the root.** app-lib's `NetsClient` posts and gets with an absolute path (`"/v1/payments"`), which drops
the base URL's path, and terminates with a relative one (`"v1/payments/{id}/terminate"`), which keeps it. So the same
handlers answer at `localtest/api/nets/v1/payments…` and at `/v1/payments…`, and `v1` is refused as an app's org. The
root goes when app-lib joins its paths relatively ([`../upstreaming/app-lib-payments.md`](../upstreaming/app-lib-payments.md)),
as `/api/GetPlatformAccessToken` goes for the test tool. A dedicated subdomain (`nets.<host>`, at whose root the paths
would work as at Nets) was not taken: it would add a name to every developer's hosts file and to `env up`'s check.

**The hosted payment page**, `GET localtest/api/nets/hostedpaymentpage/?pid={id}`: the amount, the order reference,
the merchant reference, the payer the app sent, the order lines (quantity, unit price, VAT, total) and the terms link,
and three buttons with stable ids for a browser test:

| Button | Does | Then |
| --- | --- | --- |
| `#nets-pay` | Charges the full amount (`POST …/hostedpaymentpage/{id}/pay`) | `302` to the payment's `returnUrl`, as Nets sends the browser back once the payment is completed; again: the same redirect, no second charge |
| `#nets-cancel` | Shown only when the app sent a `cancelUrl`, as at Nets | `302` to `cancelUrl`; nothing is charged, and app-lib sees the payment as not paid (Nets has no "cancelled" state; the app starts a new payment when the user tries again, terminating this one) |
| `#nets-fail` | A declined card | The page again with a notice (`#nets-notice`): the payer stays, as at Nets, and may pay or cancel |

The state is in `#nets-state` (`data-state`: `created`, `paid`, `cancelled`, `failed`, `terminated`). A paid page has
no buttons, only `#nets-return` back to the app; a terminated one says so. Nets appends no parameter to the URLs the
browser goes back to (its documentation names none), and neither does the fake. The page is the front door's plain
HTML, in English like its other pages; `language` is shown, not applied.

**The state machine.** `created` → `paid` (the page or the inspection API), `cancelled`, `failed` or `terminated`
(the app). `cancelled` and `failed` may still become `paid` (the payer goes back and pays) or `terminated`; `paid` and
`terminated` are final. A repeat of the current state is "unchanged" (the same answer, no new charge); any other move
from a final state is a conflict (`409` on the page and in the inspection API, `400` for terminate). Each payment
takes its own lock, so concurrent presses charge once.

**The state** is one process-wide, in-memory store, `NetsState.Payments` (a static `ConcurrentDictionary` by payment
id), as the owner asked: no database and no file. It is **lost when the front door restarts** (`env down` and `env up`,
a recreated container, an AppHost's restart); an app that then asks for an old payment gets `404`, and app-lib reports
the payment as failed to retrieve. `DELETE localtest/api/nets/payments` clears it, as the emulated Events and
Notifications logs are cleared (the front door has no stack-wide reset; `env reset` removes volumes, which this never
used). The same in both modes, since it is the front door's own.

**The inspection API** (`localtest/api/nets/`, anonymous), for tests:

| Call | What |
| --- | --- |
| `GET payments` | Every payment, oldest first, as below |
| `GET payments/{id}` | `paymentId`, `state`, `created`, `charged`, `terminated`, `amount` (øre), `currency`, `reference` (the order's), `myReference` (the instance guid app-lib sends), `orderLines` (as sent), `returnUrl`, `cancelUrl`, `termsUrl`, `hostedPaymentPageUrl`, `events` (each state change with its time and source: `nets-api`, `page`, `api`), `webhookDeliveries`, and `request`, the create request as sent (webhook secrets shown as `(hidden)`) |
| `POST payments/{id}/outcome` with `{"outcome": "paid"}` (or `cancelled`, `failed`) | The outcome without the page, so an API-level test can pay: `200` with the payment; `409` when the state does not allow it; `400` for another outcome. Paying here delivers the webhooks as the page does |
| `DELETE payments` | Clears every payment; `204` |

**Webhooks.** When the create request has `notifications.webHooks`, the fake posts `{id, merchantId, timestamp, event,
data: {paymentId, order}}` to each hook's `url` with its `authorization` as the `Authorization` header, in the
background: `payment.created` on create, `payment.checkout.completed` and `payment.charge.created.v2` on payment. Each
attempt is recorded (`webhookDeliveries`), the secret never logged. app-lib registers its
`payment.checkout.completed` hook only outside `Development` (an `IsDevelopment()` gate, goal 4), so under the runners'
default environment no app asks for one and the app learns the outcome from its own `GET` when the browser comes back.
A hook on the public origin (an app behind this front door) is sent to the front door's own listener on loopback,
with the public authority as `Host`, so the front door routes it to the app as any request: through the host gateway
the published port leads back to the front door's own container, which Podman does not hairpin (every delivery timed
out after 30 s until 2026-12-27). Any other URL is called as given.

What an app on the stack sees of the webhooks today (verified 2026-12-27, below): under `Development` nothing (no hook
registered; the app learns the outcome when the browser comes back, and a payer who never returns leaves the instance
on the payment task although the fake says `paid`). Its listener itself works once two more things are in place: an
`AppCodes:PaymentsCallback` code, which both runners provide since task 81 (in the provisioned `app-codes.json`, a v9
app's only source, and for app-lib 8 also as `ASPNETCORE_`-prefixed variables an app's own code wins over;
[CONVENTIONS](../CONVENTIONS.md#what-the-app-runner-pushes); without it the listener answered `500`
"AppCodes:PaymentsCallback is not configured"), and outside `Development` the hook registration, which the app cannot
reach on this HTTP stack: in `Production` app-lib requires HTTPS for Authentication's
OpenID document (`RequireHttps = !IsDevelopment()`) and refuses every signed-in request.

**Left out**, because app-lib does not call it: charges (`POST v1/payments/{id}/charges`; app-lib asks for `charge:
true`), refunds, cancelling a reservation, `PUT …/orderitems`, `…/referenceinformation`, subscriptions, the embedded
checkout (`integrationType` `EmbeddedCheckout` is refused), payment methods and their fees (accepted and kept, not
applied), the payer typing consumer data on the page, the page's languages, the checkout's expiry, and the exact
Nets error texts. A real Nets test card stays a manual check.

**A browser test** (the browser-test library, [`../browser-tests/README.md`](../browser-tests/README.md)) can drive the
page as it is; what the library would need, proposed and not built here (another branch owns the library):

- an `action` step `pay` with an outcome (`paid`, `cancelled`, `declined`), which on the app's payment page presses the
  app's pay button, waits for the navigation to `…/localtest/api/nets/hostedpaymentpage/`, presses `#nets-pay`,
  `#nets-cancel` or `#nets-fail`, and waits for the browser to be back on the app (for `declined`: for `#nets-notice`);
- an `expect` on the fake: the payment of the current instance (`GET localtest/api/nets/payments`, matched on
  `myReference`, the instance guid) with its `state`, `amount`, `currency`, `reference` and `orderLines`;
- `DELETE localtest/api/nets/payments` in the suite's setup when a test counts payments.

Until then, the same with Playwright's own calls:

```ts
await page.getByRole('button', { name: /betal/i }).click();            // the app's payment page
await page.waitForURL(/\/localtest\/api\/nets\/hostedpaymentpage\//);
await expect(page.locator('#nets-amount')).toHaveText('1,250.00 NOK');
await page.locator('#nets-pay').click();
await page.waitForURL(/\/ttd\/nets-payment\//);                         // back on the app
const payments = await (await page.request.get('/localtest/api/nets/payments')).json();
const payment = payments.find((p) => p.myReference === instanceGuid);
expect(payment.state).toBe('paid');
expect(payment.orderLines.map((l) => l.name)).toEqual(['Behandlingsgebyr', 'Tilleggstjeneste']);
```

`tests/NetsTests.cs` covers the API as app-lib's client calls it (the absolute and relative paths), the validation,
the 401s and 404s, the page and its redirects, the state machine with its repeats and conflicts, concurrent presses,
the inspection API, the webhooks and the process-wide store; `../smoke/nets.sh` the same against a stack.

## Storage instances

A page for looking at what Storage holds, beside the Home pages: `GET /Home/Instances` is a static form (HTML and plain
JavaScript in `Home/Instances/instances.html`, embedded in the binary; no framework, no build step) whose state is the
page's address, and the proxy behind it gets the token, calls Storage by its service name and renders HTML. The start
page links to it.

| Endpoint | What |
| --- | --- |
| `GET /Home/Instances` | The form. Every field is a parameter of Storage's `GET storage/api/v1/instances` by Storage's own name (`InstanceQueryParameters`): `org`, `appId`, `process.currentTask`, `process.isComplete`, `process.endEvent`, `instanceOwner.partyId`, `instanceOwner.identifier` (Storage reads it from the header `X-Ai-InstanceOwnerIdentifier`, so the proxy sends it there), `confirmed`, `excludeConfirmedBy`, `status.isSoftDeleted`, `status.isHardDeleted`, `status.isArchived`, `searchString`, `mainVersionInclude`, `mainVersionExclude`, `A3Ref`, `dataValues.A2ArchRef`, `order` (Storage's name for `SortBy`: `desc:lastChanged`, `asc:lastChanged`), `size`, `continuationToken`, `includeDataElements`; the date filters `lastChanged`, `created`, `visibleAfter`, `dueBefore`, `process.ended` repeat, each `operator:date` (`gt`, `gte`, `lt`, `lte`, `eq`). The form fills itself from the address and keeps the address in step as it changes, so a search is a link |
| `GET /Home/Instances/Results?…` | The list: Storage's answer as one row per instance (id, app, owner, process step, status, created, last changed, data element count, links), each linking to the instance page with the same token; "Next page" when Storage's answer has a `next` link (its `continuationToken` with the rest of the query); "Edit this search" back to the form. Storage's refusal is shown with its status and body, and the page answers with that status |
| `GET /Home/Instances/{partyId}/{instanceGuid}?…` | One instance (Storage's `instances/{partyId}/{instanceGuid}`): every field by its path, the data elements, each downloadable through the proxy, the links below, "similar instances", and Storage's JSON |
| `GET /Home/Instances/{partyId}/{instanceGuid}/data/{dataGuid}?…` | The data element from Storage with the same token, streamed with Storage's status, content type and disposition: a plain link to Storage would carry no service-owner token |

**The token** is part of the address: `auth=user` with `userId`, `partyId` and `authenticationLevel` (as
`/Home/GetTestUserToken`: production Authentication signs the user in; `partyId` must be a party the user can act for,
and no cookie is set), `auth=org` with `orgNumber` and `scopes` (as `/Home/GetTestOrgToken`: a fake Maskinporten token
exchanged through production `exchange/maskinporten?test=true`, which derives the org from the organisation number, so
there is no `org` field for the token), `auth=token` with a pasted `token` (it stays in the address), or `auth=none`.
The token is fetched on every page and download; nothing is cached. The form's test-user picker reads
`/register/api/localtest/test-users` through the front door. Storage's own rules apply: a user's query must name the
owner (`instanceOwner.partyId` or `instanceOwner.identifier`), a service owner's `org` or `appId`.

**Links, shown only while they work.** The front door knows what runs from its `services__<name>__http__0` entries, as
for its routes, and which apps are registered with it.

| Link | Shown while | Target |
| --- | --- | --- |
| Inbox, for the instance owner | `arbeidsflate` runs and its subdomain is on | `http://af.<host>:<port>/?party=<urn>`: `urn:altinn:person:identifier-no:<ssn>` or `urn:altinn:organization:identifier-no:<orgNumber>`, looked up in the Register's `register/api/localtest/test-users` and `organizations` by service name; without one (a self-identified user) the inbox without `party` |
| Dialog | the inbox and `dialogporten-adapter` run | `http://af.<host>:<port>/inbox/<dialogId>`: the instance's `dataValues["dialog.id"]` (the adapter records it, and an app may supply its own), else derived as the adapter does it, the instance GUID made a UUID v7 on the instance's `created` (a copy of the adapter's `GuidExtensions.ToVersion7`) |
| Open in the app | the instance's process has not ended and the app is registered with the front door | `/{org}/{app}/#/instance/{partyId}/{instanceGuid}` |
| Receipt | the process has ended and `receipt` runs | `/receipt/{partyId}/{instanceGuid}` |
| Receipt in the app | the process has ended, `receipt` does not run, and the app is registered | the app's own address as above, where the app shows its receipt |

**Similar instances** (the instance page) open the form filled in, with the same token: the same owner; the same app;
the same owner and app; the same org; the same app at the same task (`process.currentTask`), or at the same end event
(`process.endEvent`) once the process has ended; the same app with the same `status.isArchived`, `isSoftDeleted` and
`isHardDeleted`. A test user's link always names the owner and a service owner's always names the org, since Storage
refuses either query without them; links that come out the same are shown once (for a test user, "same app" is "same
owner and app"). There is no "same reference" link: an A3 reference or an A2 archive reference belongs to one instance.

## Authentication

Production Authentication is also an OpenID Connect provider for registered clients
(`../components/authentication/README.md`, "As an OpenID Connect provider"). This feature runs that flow without a
browser for the two seeded clients, `localtest-smoke` (default) and `arbeidsflate-localtest`, acting as the client with
its seeded secret (`SeededClients.cs`, kept in step with `components/authentication/fakes/LocaltestOidcClients.cs`):

1. production `authorize` with the client's redirect URI, the four scopes (or `scope`), `state`, `nonce`, an S256 PKCE
   challenge and the level's `acr_values`;
2. the redirect to the fake ID-porten is answered for the chosen user without the picker, and production
   `upstream/callback` is called (the same steps `/Home` uses, `AuthenticationClient.SignInUpstream`);
3. the callback's `302` to the client's `redirect_uri` is read, not followed, for `code` and `state` (checked);
4. production `token` with `client_secret_basic`, the code and the verifier.

| Endpoint (`localtest/api/authentication/`, anonymous) | What |
| --- | --- |
| `GET token?client&userId&partyId&authenticationLevel&scope` | The whole flow; production's token response (`access_token`, `id_token`, `token_type`, `expires_in`, `scope`, `refresh_token`, `refresh_token_expires_in`) plus `pid`, the access token's `pid` claim (null when absent). Defaults as `/Home/GetTestUserToken`: `userId` required, level 2, the user's own party. Sets the session cookies production's callback set (party cookies on `partyId`; no `Secure` over http), so an `openid/logout` with them ends that session. Production's error status and body are passed through; a failure before the token call is a `502` problem naming the step |
| `GET code?…` (same parameters) | Steps 1-3 only: `{client_id, code, code_verifier, redirect_uri, state, nonce}`, for a test that redeems the code itself (wrong secret, spent code). Sets the cookies too |
| `POST refresh` (form or query: `client`, `refresh_token`) | Production's `refresh_token` grant as the client; the response as for `token` |
| `GET callback` | `localtest-smoke`'s registered redirect URI: answers its query parameters as JSON (`code`, `state`, or `error`, `error_description`), for a browser that drives the picker itself |

The access token carries `pid`, `acr`, `urn:altinn:authlevel`, `urn:altinn:userid`, the party claims, `sid` and
`scope` (`openid digdir:dialogporten.noconsent altinn:portal/enduser altinn:instances.read`, the session's scopes, not
the requested ones), which is what Dialogporten's end-user API needs; `/Home/GetTestUserToken`'s cookie JWT has no
`pid` by production design.

## Minimal mode

`studioctl env up -r localtest-v2 --minimal` runs `postgres`, `storage`, `workflow-engine` and this container, and
gives every other HTTP service of the default stack this container's own address
(`services__<name>__http__0=http://localtest:8080`). The front door then answers for Register, Profile, Authentication,
Authorization (a PDP that permits everything), Access Management, Events, Notifications, the Resource Registry (`501`)
and pdf3 (one static PDF) itself, in memory, from the test data, and marks every such answer with
`X-Localtest-Emulated: <service>`. Storage and the workflow engine are the real ones. Everything else here works the
same: the routes, the registration (provisioning into memory, and into Storage over HTTP), the fake ID-porten and
Maskinporten, Home (with a banner naming the mode). `GET localtest/api/routes` reports `emulated` for those services,
and the app routes are kept in memory (`Proxy__AppRoutesFile=`): every stop is a clean slate.

What it is for, what is lost (authorization rules, real Register data, PDF content, the optional groups) and why:
[`planned-components/minimal-emulation/README.md`](../../planned-components/minimal-emulation/README.md). What is
emulated, the token claim sets, the test-data copies and the seams it plugs into: [`Emulation/README.md`](Emulation/README.md).

## Telemetry

The stack's rule ([`../components/shared/README.md`](../components/shared/README.md#the-otlp-rule-inlined-in-each-component)): traces,
metrics and logs over OTLP exactly when `OTEL_EXPORTER_OTLP_ENDPOINT` is set, with `OTEL_EXPORTER_OTLP_PROTOCOL`
(`grpc` or `http/protobuf`) and `OTEL_SERVICE_NAME`; nothing otherwise. A per-signal endpoint
(`OTEL_EXPORTER_OTLP_TRACES_ENDPOINT` and the others) overrides the general one for its signal, but does not turn
telemetry on by itself: the exporter always sends all three signals, and one without an endpoint would go to the SDK's
default `localhost:4317`. studioctl sets the variables on every container while an OTLP receiver runs: the monitoring group's collector
(`http://otel-collector:4317`) or minimal mode's `otel-files` (`http://otel-files:4317`), with `grpc` and
`OTEL_SERVICE_NAME=localtest`.

- **Without the variable** nothing is registered: no tracer, meter or logger provider, no activity listener, no
  exporter, so no export errors and no extra log lines.
- **Name:** `service.name` is `localtest` unless `OTEL_SERVICE_NAME` is set (the helper `Telemetry/LocaltestOtlp.cs` adds the environment
  detector after the front door's own resource).
- **Traces:** ASP.NET Core and HttpClient instrumentation. A forwarded request is a server span (named after the route:
  `GET storage`, `GET ttd/app`, `GET frontend-dev-server`, with the route in `localtest.route`) and under it the
  forwarder's client span (`peer.service` = the route), whose `traceparent` goes to the destination. An app that sends
  its own `traceparent` is the parent of the server span, so app, front door and platform service are one trace.
- **Not traced:** the monitoring group's routes, `otlp` included. `/otlp`, because the span about forwarding an export would be exported
  through the same route and telemetry would feed on itself; `/grafana`, because it is the observer: every dashboard
  view would add a burst of front-door-only spans (Grafana exports none to join them) to the traces being looked at.
  Also `/health` (the runners' probes) and `/app-frontend/` (dozens of static files per page). Their child spans go
  with them: the sampler follows the parent. The metrics still count every request.
- **Minimal mode:** each emulated call is a span of the source `Localtest.Emulation` under the request's server span,
  named after the component and the endpoint's pattern (`Register GET /register/api/v1/parties/{partyId:int}`,
  `Authorization POST /authorization/api/v1/decision`), with `peer.service` set to the service (`register`) and
  `http.response.status_code`. One process has one resource, so these spans are `service.name` `localtest`; a span per
  call with the component in its name and `peer.service` keeps the trace readable ("Register", "Authorization") without
  a provider per component, which an `ActivitySource` per component would not have changed (the source is not the
  service). In-process calls (the provisioning into the emulated services, Home's sign-in) are not HTTP and get no span.
- **Metrics:** ASP.NET Core (hosting, Kestrel) and HttpClient meters. **Logs:** the existing log lines (warnings and
  the start-up lines), also over OTLP.
- **AOT:** OpenTelemetry 1.19.1 (`Extensions.Hosting`, `Exporter.OpenTelemetryProtocol`) and the instrumentation
  packages 1.19.0 publish for `linux-musl-arm64` without AOT or trim warnings (`podman build`, 2026-10-26); the image
  grew from 38.5 MB to 41.4 MB.

## Build notes

- `PublishAot` with `IsAotCompatible` and warnings as errors: the AOT and trim analysers run on every build. YARP 2.3.0
  publishes without AOT or trim warnings.
- All JSON goes through the source-generated `LocaltestJsonContext`; a new feature adds its types there. Responses that
  pass another service's JSON on (the Authentication feature's token responses) are rewritten with `JsonDocument` and
  `Utf8JsonWriter`, which need no serializer metadata.
- Give minimal-API lambdas an explicit return type (`async Task<IResult> (…) =>`) when the inferred one would be
  nullable: for `return error ?? Results.Json(…)` with an `IResult? error` the AOT request delegate generator emits
  uncompilable code for `Task<IResult?>`.
- The catch-all is `MapFallback("{**path}", RequestDelegate)`. The default fallback pattern (`{*path:nonfile}`) skips
  every path that looks like a file (`…/report.pdf`), and with Native AOT the request delegate generator rewrites the
  typed-lambda overload of `MapFallback` and loses an explicit pattern, so the plain `RequestDelegate` overload is used.
- `UseRouting()` comes after the static files: the catch-all matches every path, and the static file middleware does
  nothing for a request that already has an endpoint. A feature's endpoints are mapped before the catch-all and win
  over it by route precedence.
- The AOT publish is memory-hungry; don't run it alongside a Cypress run on a small machine.
- `Microsoft.Extensions.ServiceDiscovery` 10.8.0 and the provisioning code publish for `linux-musl` without AOT or trim
  warnings (task 26, `podman build`, arm64): the image grew from 35.5 MB to 36.5 MB.
- Settings are read from the built configuration in the service registrations (`sp => …`), not from
  `builder.Configuration` before `Build()`, so the test host's configuration (`WebApplicationFactory`) reaches them.
  The one exception is the minimal mode, which decides at `Emulation.Add` what to register; its tests pass their
  settings with `UseSetting`, which the builder sees ([Emulation/README.md](Emulation/README.md#how-the-mode-switches-on)).
- `tests/` sits inside the project folder: `Localtest.csproj` excludes it (`DefaultItemExcludes`) and so does
  `.dockerignore`.

## Verified (2026-12-27): a v9 app through the Nets fake in the browser, and the webhooks

Pinned images `sha-b5652ec` (the front door from this folder with `--dev-localtest` for the webhook fix), studioctl of
the same commit under an isolated home, default stack, service owner `ttd`.

- **A v9 app in Chromium**, through the browser-test library's `action pay` and `expect.payment`: the monorepo's
  `payment-test` from source (`c4e645bea2`, frontend `9.0.0-preview.20` from app-dist), its processor set to
  "Nets Easy" and its own `NetsPaymentSettings:BaseUrl` pointing nowhere (`127.0.0.1:9`); `studioctl app env` showed
  the fake. The three tests in `../browser-tests/tests/ttd/payment-test/` pass: paid; cancelled (back in the app, the
  fake's payment `cancelled`), then paid with a new payment; declined (`#nets-notice`, the fake's state `failed`), then
  paid on the same payment. Each ends with the process ended, the fake's payment `paid`, 187500 øre, NOK, both order
  lines, and the payment receipt PDF (text checked). The app shows the paid payment with a "Neste" button; the process
  moves only when it is pressed (`confirm`).
- **A downloaded service owner's app** (not public; app-lib 9 preview from NuGet with its bundled frontend, a
  signing task before a Nets payment task, and Nets' production API in its own `appsettings.json`): the effective
  base URL was the fake (`studioctl app env`, and the same value as an app argument); in Chromium declined then paid,
  and cancelled then paid, each to the end with the receipt PDF; its other six tests pass too.
- **Webhooks**, by API (`payment-test`, `Development`): with the fake marking the app's payment `paid` and no browser
  coming back, the instance stays on the payment task (no hook in the create request, `webhookDeliveries` empty). A
  hook registered on a second payment at the fake, pointing at the app's `nets-webhook-listener` with the secret
  app-lib derives from a `PaymentsCallback` code: on the pinned front door the delivery timed out after 30 s (the
  hairpin above); with the fix it reached the app in 30 ms. With the code added to the app's `app-codes.json` (a
  run-time edit, which app-lib polls) the app accepted the secret, updated the payment to `Paid` and asked its own
  `process/next` with `confirm` as the service owner, which the PDP refused (`403`; the app's policy, not traced
  further), so the listener answered `500`. Without the code it answers `500` at once. `--environment=Production` (to
  get app-lib's own hook) stops at sign-in: the OpenID document must be HTTPS outside `Development`.

## Verified (2026-12-26): the Nets fake on the stack

The front door built from this folder (`--dev-localtest`), studioctl from the same branch under an isolated home,
everything else on the pinned images (`sha-21cc6a4`).

- `../smoke/nets.sh`: 22 of 22 on the default stack and 22 of 22 in minimal mode.
- **A v8 app** (app-lib 8.12.15): the Aspire sample turned into `ttd/nets-payment` in a scratch folder, a payment task
  after `Task_1`, `PaymentProcessorId = "Nets Easy"`, two order lines (1 250,00 NOK), and in its own `appsettings.json`
  Nets' production base URL and a key of its own. `studioctl app env` showed the fake's base URL and the placeholder
  key; the fake recorded every payment and the app's log names no Nets host. In Chromium, default stack, user 20001:
  the payment task sent the browser straight to the hosted page ([screenshot](docs/nets/01-hosted-page.png)), `#nets-pay`
  brought it back to the app's "Du har betalt!" ([2](docs/nets/02-back-in-app.png)), "Neste" ended the process with
  the payment receipt PDF ([3](docs/nets/03-receipt.png)); `paymentInformation` `Paid`, `CARD`/`Visa`. Cancel path:
  `#nets-cancel` back to the app's payment page with "Betal" ([4](docs/nets/04-after-cancel.png)); "Betal" made the app
  terminate the cancelled payment and create a new one; `#nets-fail` showed the notice ([5](docs/nets/05-declined.png)),
  then `#nets-pay` paid it (fake: the first payment `created, cancelled/page, terminated/nets-api`, the second
  `created, failed/page, paid/page`). Minimal mode, by API: the `pay` action's `redirectUrl` was the fake's page, the
  inspection API's `outcome: paid`, the app's `GET payment` `Paid`, `confirm` ended the process with the receipt PDF.
- **A v9 app** (the monorepo's `src/test/apps/payment-test` at `c4e645bea2`, from source, `--runtime-version 9`, in a
  throwaway worktree with its processor id set to "Nets Easy", Nets' production base URL in its `appsettings.json`, and
  the PDF service task before the payment taken out of its process), minimal mode, user 1337, by API (the worktree had
  no built app frontend, so no browser): the `pay` action redirected to the fake's page with two lines (3 750,00 NOK),
  the page's form post answered `302` to the app's `returnUrl` (`…/instance/501337/<guid>`, v9's form), the app's `GET
  payment` said `Paid`, `confirm` ended the process with the receipt PDF.
- Not run: a private service owner's payment app (the one with a Nets payment task is on app-lib 9.0.0-preview.4,
  which studioctl's local-run rules do not run as v9, and as v8 it stops at start-up for want of the workflow engine's
  callback code); the v9 app through the browser; the webhooks on the stack (app-lib registers none in Development);
  Aspire (its tests compare with the same golden file and check the precedence; no AppHost was run).

## Verified (2026-10-26): the instances page on the stack

The image built from this folder (`--dev-localtest`), everything else on the pinned images, studioctl from the worktree
under a short `STUDIOCTL_HOME`. `ttd/testapp` with
`studioctl run`, four new instances as user 20001 (two for party 520001 with a text attachment, one of them completed;
one completed for the organisation 520100; one more running), next to the instances earlier runs had left.

- `--with dialogporten --with receipt --with arbeidsflate`: the list as the test user (`instanceOwner.partyId=520001`, 8
  instances) and as the service owner (`appId=ttd/testapp`, 15; `size=5` pages through `next` with the continuation
  token); the instance page; a similar-instances link opened the form filled in and its search ran (5 at `Task_1`).
- The attachment through its link: as the user and as the service owner, `200`, `text/plain`, Storage's
  `Content-Disposition` (`hello.txt`), the bytes; Chromium saved `hello.txt`; without a token `401`.
- Every link opened in Chromium after signing in: the receipt, the app at `Task_1`, the inbox with
  `?party=urn:altinn:organization:identifier-no:310520004` preselecting the organisation, and the dialog. The dialog
  ids answered `200` from Dialogporten's end-user API, and the derived id equals the adapter's `dataValues["dialog.id"]`.
  A party missing from the Register (500000, whose test data the app's replaced) gets the inbox without `party`.
- The default stack (no groups): only "Open in the app" and "Receipt in the app" (the app's receipt page opened); with
  the app stopped, no links.
- `smoke-test.sh` on the default stack: 83 of 84, the known `FRONTEND_DIST` check failing.

The inbox's sign-in drops `?party=` (the inbox opens on the user's own party the first time); once signed in the link
selects the party.

## Verified (2026-10-26): telemetry on the stack

The image built from this folder (`--dev-localtest`), `env up -r localtest-v2 --with monitoring`, and `ttd/testapp` run
with `studioctl run` and `OTEL_EXPORTER_OTLP_ENDPOINT=http://local.altinn.cloud:8000/otlp`,
`OTEL_EXPORTER_OTLP_PROTOCOL=http/protobuf`, `AppSettings__UseOpenTelemetry=true`. Creating an instance gave one trace
in Grafana with the app's client span as the parent of the front door's server span (`POST register`), which is the
parent of its forwarding client span (`peer.service` `register`), which is the parent of Register's server span; the
same for Authentication. Metrics (`http.server.request.duration` with `service.name` `localtest`) and the front door's
log lines arrived too. No span for `/otlp` or `/grafana` reached the collector while the app exported through `/otlp`
and Grafana was in use. Without the group the container has no `OTEL_*` variable and logs nothing new. The smoke
test: 85 of 86 with the group, 82 of 83 without (the `FRONTEND_DIST` check).

## Verified (2026-10-20): identity features and Home

- Authentication validates the fake's tokens with its production `UpstreamTokenValidator`, with
  `ValidateCallbackIssuer` and `StrictIdTokenValidation` on.
- The full Cypress suite (13 app folders, 419 tests) through it; the failures were a flaky spec and a timezone bug in
  two specs.
- Runs as the image's `app` user (uid 1654) on pinned base images.
