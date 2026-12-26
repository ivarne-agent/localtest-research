# Fakes of the third-party services apps call: the survey

The owner (2026-12-26): "See if you can path out the external services with a fake service implementation or similar",
so that browser tests of an app run on the localtest stack without the real registries, receiving systems and AI APIs
its own code calls. This folder was the research, the proposal and a prototype (a programmable fake for the front door,
a .NET startup hook for hard-coded hosts, an app-level `localtest.fakes.json`).

**Replaced (2026-12-26, task 76).** The owner wanted less: "Can we do a really simple version in the test scripts? Just
an environment variable that points to a url accesible from the running app that returns static files or inline json?"
and "I think I would favor a solution where the test runner hosts the fake apis on the container network". A test now
declares its fakes at the top (`fakes`: name, the app's variable, routes with a static file or inline JSON), the runner
serves them and starts the app with the variables set, a `fake` step changes routes, and a request no route answers
fails the test: [`../README.md`](../README.md#fakes-of-external-services) and
[`../spec/semantics.md`](../spec/semantics.md#fakes). The prototype's code (the front-door fake, the startup hook, its
schema, fixtures and TypeScript glue) is removed; `git log -- localtest/browser-tests/fakes` has it. What stays here is
the survey of what apps call (sections 1, 2, 7, 8), which still holds, the mechanisms compared (section 3, as history),
and [`example/`](example/README.md): the test app with two third-party calls and its tests in the new format.

| Path | What |
| --- | --- |
| [`example/`](example) | A patch giving a public test app two third-party calls, and three tests of it with fakes ([`example/README.md`](example/README.md)) |

## 1. What apps call (the survey)

Read-only survey of the 59 apps on app library v9 in altinn.studio (2026-12-26): every call their own code makes
outside the platform, how the app gets the address and the credentials, when in the flow it happens and what a test
needs from it. App names and hosts are kept out of this repository; the counts are below. The owner's priority:
service-owner organisations first, the test organisation second, personal accounts briefly.

| Owner type | Apps | Apps with a third-party call from the backend (classes 1–6) |
| --- | --- | --- |
| Service-owner organisation (8 owners) | 12 | 3 |
| Test organisation | 28 | 8 |
| Personal account | 19 | 0 |

A second pass read the v9 upgrade branches of organisation-owned apps (65 branches), which the owner ranks first: the
production apps of three real service owners (13 apps, most on a `tt02` branch). 10 of the 13 call nothing outside
the platform. The other three: one case-handling app calls the owner's own API with app-lib's Maskinporten client
from instantiation, data processing and data lists (five endpoints, a subscription it creates and deletes), and
Dialogporten through `Altinn.ApiClients.Dialogporten` with `Altinn.ApiClients.Maskinporten` 10.0.1; two application
apps take a **Nets payment** (the processor named in the app's own code) and call three of the owner's systems
through a private package (customer register at instantiation, case number at task end, a national-register lookup
in an option provider, with two secrets).

| Priority branches (13 apps) | Apps | Fakeable by |
| --- | --- | --- |
| Nothing outside the platform | 10 | — |
| Owner's API with app-lib Maskinporten, root-relative paths | 1 | the redirect hook (c′), not a settings override: see "Path joining" below |
| Dialogporten with Maskinporten 10.0.1 | 1 | the real Dialogporten on the stack (`--with dialogporten`) and the hook for the Maskinporten host |
| A call gated on Production/Staging (an in-app canned file otherwise) | 1 | nothing until the gate is a setting |
| Nets payment | 2 | a Nets emulation in the fake (section 7); not plain routes |
| The owner's systems through a private package, addresses in Staging/Production settings only | 2 | settings (a), if the package uses the URL it is given (not inspected) |

So most apps need no fake at all; the real-organisation apps that do are few but are the hardest: one calls four
services (a public register, a sector authority's open API twice, and the owner's own system with Maskinporten) from
search-as-you-type controllers, data processors and option providers; one calls a supervisory authority's API with
Maskinporten through an old standalone client at instantiation, and a public register through a third-party package;
one runs an AI step and an eFormidling shipment as service tasks.

The classes, counted per dependency (an app can have several):

| Class | What | Org | Test org | Personal | How a test fakes it |
| --- | --- | --- | --- | --- | --- |
| 1 | HTTP API, base URL in configuration (typed or named `HttpClient`), no auth or a configured key | 2 | 5 | 0 | Setting → fake (mechanism a + b) |
| 2 | As 1, with app-lib's own Maskinporten client (`UseMaskinportenAuthorization`) | 1 | 1 | 0 | As 1; the token is the stack's fake Maskinporten's, the test asserts its `scope` |
| 3 | Maskinporten through another client: `Altinn.ApiClients.Maskinporten` before 10.2 (host from `Environment`, hard-coded), the app's own client, or app-lib's per-section client from before preview.6 | 2 | 3 | 0 | Settings to the stack's fake plus a throwaway key; before 10.2 the redirect hook (c′) |
| 4 | Hard-coded https URL in code (a typed client's `BaseAddress`, an absolute URL on `CreateClient()`, inside a third-party package) | 1 | 4 | 0 | Redirect hook (c′) |
| 5 | App-lib or Altinn package integration with a configured address: eFormidling's integrasjonspunkt, Nets, the AI enrichment package (OpenAI-compatible) | 2 | 5 | 0 | As 1, with routes that speak the protocol (`times` for status sequences) |
| 6 | Not HTTP: SFTP, Fiks IO (AMQP) | 0 | 2 | 0 | Not with an HTTP fake ([section 7](#7-what-cannot-be-faked-sensibly)) |
| 7 | Called by the browser: map tiles, the payment provider's hosted page, WebRTC to an AI API, a wallet | 0 | 4 | 3 | Browser-side interception, or out of scope |
| 8 | On the stack already: platform services, another app, the app itself | 2 | 2 | 0 | Run it for real |
| 9 | Registration gated on `IsDevelopment()`, so the stack never wires the integration | 1 | 2 | 0 | Nothing, until the gate is an explicit setting ([section 7](#7-what-cannot-be-faked-sensibly)) |

When the calls happen: on every save of the form (data processors, data-write processors, validators: an AI call on
every write in one app), from the app's own controllers behind a custom component (search as you type), in option
providers, at instantiation, at task end and in service tasks (AI, eFormidling, SFTP, Fiks Arkiv, a home-made
external approval that answers later through the workflow engine's mailbox), and at startup (a hosted service that
gets a Maskinporten token; one that checks SFTP credentials).

What tests need from a fake: canned answers (search hits, a register entry, an AI completion), failures (5xx, 404,
timeouts) to test the app's error paths, sequences (eFormidling's status polling: sent, then delivered), and the
recorded requests to assert on (the receiving system got the submission, with a Maskinporten token for the right
scope; nothing was sent when validation failed).

Findings that shape the design:

- **Addresses are mostly settings.** Of the 26 backend dependencies in classes 1–5 (organisations and test organisation), 20
  take their address from configuration, and every one of those is overridable by an environment variable (`Section__Key`), which beats
  `appsettings*.json` in app-lib 8 and 9 alike. The hard-coded ones (class 4) are mostly in the test organisation.
- **Maskinporten is solved already for app-lib's own client.** Since app-lib preview.6 the built-in client reads only
  the provisioned client, which both runners write against localtest-v2 (task 67), pointing at the front door's fake;
  the fake issues any scope to any client and does not check the grant's signature. A class-2 call therefore reaches
  the fake service with a real-looking bearer token and no setting at all. The other clients need settings (class 3).
- **In-app caches outlive a test's fakes.** The richest app caches register answers in `IMemoryCache` for 5 minutes to
  an hour. Tests must use distinct keys, or the runner restarts the app between tests that reuse one.
- **Root-relative paths defeat a path-prefixed fake.** A client that requests `/cases/x` resolves it against the
  host and drops the base URL's path, so a base of `{origin}/localtest/fakes/<org>/<app>/<service>/` sends the
  request to `{origin}/cases/x`. The highest-priority app does exactly that. The redirect hook rewrites the final
  absolute URL by prefix and is immune; a settings override needs a client that joins relative paths.
- **A local run can reach production today.** The two payment apps' base settings name the production payment API
  (Staging overrides it with the test API); a Development run sends its (placeholder) key there. Pointing the setting at
  a fake removes that.
- **`IsDevelopment()` gates hide integrations.** All three eFormidling apps register eFormidling (and its Maskinporten
  and Events wiring) only outside Development; both runners start apps as Development. No fake can help there (goal 4).

## 2. What exists already

| Where | What it gives |
| --- | --- |
| Front door, `localtest/api/maskinporten/` | Fake Maskinporten: discovery, JWKS, `token` for any client and scope (unsigned grants accepted); Authentication's exchange trusts it |
| Both runners | The local Maskinporten client in the app's secrets (`maskinporten-settings.json`) pointing at that fake; the app's platform settings as environment variables or runtime-directory files |
| App-lib 9 configuration | From low to high: `appsettings.json`, `appsettings.{env}.json`, (Development) `appsettings.Local.json`, environment variables, the runtime directory's `app-secrets/`, provisioned services, `runtime-config/`. Runtime configuration is "values we own"; the app's own third-party settings belong in environment variables (or `app-secrets/` for a placeholder secret), not there |
| App-lib 9 payment | `FakePaymentProcessor`, registered when the environment is not Production; an app selects it in its process, so a test cannot switch to it from outside. Nets' `BaseUrl` is a setting |
| App-lib 9 eFormidling | The integrasjonspunkt's address is `EFormidlingClientSettings:BaseUrl`; a task can be disabled per environment in the BPMN |
| `Altinn.ApiClients.Maskinporten` | Since 10.2.0 (2026-10-26): `TokenEndpoint`, `AssertionAudience`, `TokenExchangeEndpoint`. Before it, the host follows `Environment` in code |
| App-lib 9 HTTP | No global handler hook: nothing an outside runner can switch on to redirect a client |
| Planned egress control ([`planned-components/egress-control`](../../../planned-components/egress-control/README.md)) | The front door as a forward proxy that tunnels (no TLS interception) to inventory and block hosts; complementary: it sees hosts, a fake answers requests |

## 3. Mechanisms, least intrusive first

**History.** The comparison that led to the prototype. Of it, the test-declared fakes keep (a), a configuration
override (now the test's `env`, set by the runner through `studioctl run --env`), and (b), a fake the setting points at
(now served by the test runner, not the front door). (c′), the startup hook for hard-coded hosts, is out of scope (the
owner, 2026-12-26); (d) is still the upstream proposal for those.


| | Mechanism | Covers | Cost | Verdict |
| --- | --- | --- | --- | --- |
| a | **Configuration override**: the runner gives the app `Section__Key=<fake URL>` from the app's `localtest.fakes.json` | 1, 2, 3 (with ≥ 10.2 or own client), 5, when the client joins relative paths; with literals, placeholder API keys | Small runner change in both runners (read a file, add variables), one golden case. Works for any language and in containers. Fails for root-relative request paths (the base's path is dropped) | **Yes**: the default |
| b | **Programmable HTTP fake** the overridden settings point at, its routes declared and its requests asserted by the test | Everything a/c′ point at it | See the comparison below | **Yes**: a route in the front door |
| c | Transparent interception: `HTTPS_PROXY` plus a local CA the app trusts, or a DNS/hosts override | 4, and 3 before 10.2 | A CA per installation; trusting it per process works on Linux only (`SSL_CERT_FILE` is honoured by .NET's OpenSSL), on macOS and Windows .NET uses the OS store, so the CA goes machine-wide; a DNS override needs the same CA for TLS. Every https call of the app then passes a MITM | **No.** The owner's worry is well founded: the cheap path from here is "no CA checking in test", and that is what leaks |
| c′ | **Startup-hook redirect** (also for configured addresses whose client uses root-relative paths): the runner sets `DOTNET_STARTUP_HOOKS` to `Localtest.Fakes.Redirect.dll` (removed with the prototype) and `LOCALTEST_FAKES_REDIRECTS` (prefix → fake URL, from `redirects` in `localtest.fakes.json`); the hook rewrites a matching request's URL on System.Net.Http's diagnostic event, before the connection is chosen | 4 and 3 before 10.2, for every `HttpClient` in the process: factory, typed with a hard-coded base, `new HttpClient()`, third-party packages | ~100 lines; the DLL ships with studioctl's resources and the Aspire package. The replacement is plain http on the stack, so **no certificate is trusted or skipped**. A missing hook file stops the app at start, so a copied variable cannot redirect silently. Startup hooks are the supported mechanism OpenTelemetry's auto-instrumentation uses. Limits: .NET only, HTTP only, off if the app disables activity propagation, no AOT apps (none exist) | **Yes, for class 4 only**, as an explicit per-app `redirects` list; replaced by (d) when app-lib has it |
| d | **App-lib seam**: app-lib registers `ConfigureHttpClientDefaults(b => b.AddHttpMessageHandler<LocalRedirectHandler>())` only when an explicit setting holds a redirect map (in v9 a runtime-configuration key the runner writes, e.g. `Altinn:Local:HttpRedirects`; refused unless every target is on the platform's own origin) | 4 for factory clients (most of them), and it is in the open instead of injected | An upstream PR; never tied to `Development` (goal 4): the setting is the switch, and the deployed runtime never writes it | **Propose upstream**; misses `new HttpClient()` and packages' own clients, which c′ catches |
| e | Change the app's code in a test-only overlay | Anything, 6 included | Per app, drifts from the app, and the test no longer tests the app | **Last resort**, for class 6 only |

**b, which fake.** Compared for the stack (image facts from the projects' documentation as of this writing, not
measured here):

| | WireMock (`wiremock/wiremock`) | MockServer | mountebank | **Route in the front door** (this prototype) |
| --- | --- | --- | --- | --- |
| Runtime, size | JVM, a few hundred MB | JVM, similar | Node | none new: compiled into the front door (AOT) |
| arm64 | yes (3.x) | yes | yes | yes (the front door's image) |
| Start | seconds, plus JVM memory | similar | fast | nothing to start |
| Ports | one more container port | one more | one port per fake service (against goal 5 and the one origin) | none: `{origin}/localtest/fakes/…`, reachable from process apps, container apps and the browser alike |
| Runners | a new manifest container in both runners | same | same | none: the front door is in both runners and in minimal mode |
| Features | request matching (JSONPath, regex), templating, stateful scenarios, record and replay, a well-known mapping JSON | similar, plus a MITM proxy | predicates, injection | method, path globs, query, headers, JSON-subset body, `bodyContains`; status, headers, JSON/text/file body, delay; `times` for sequences; per-app recording with decoded bearer claims |
| Maintenance | active | slowed | slowed | ours (~400 lines with tests) |

The route wins on what the stack cares about (no container, no port, both runners and minimal mode for free, one
origin) and covers every need the survey found except a callback after a delay (the home-made external approval
pattern) and response templating, neither needed by a test yet. The test syntax below is ours and engine-neutral: if
the needs outgrow the route, WireMock can sit behind the same `fake` steps as a manifest container.

**Recommendation.** (a) + (b) as the default; (c′) for the hard-coded addresses and the root-relative clients an app
lists in `redirects` (the highest-priority app needs it); propose
(d) upstream to retire most of (c′); no MITM proxy, no local CA; (e) only for non-HTTP protocols.

## 4. The test file (replaced)

The prototype's `fake` step (a list of routes with `query`, `headers`, `body` matching, `times` sequences) and
`expect.requests` are replaced by the simpler format in [`../spec/semantics.md`](../spec/semantics.md#fakes): routes
keyed by `METHOD /path` with `*`, static file or inline JSON. `expect.requests` is not added yet; the runner records
every request so it can be.

## 5. The fake's HTTP API (removed)

The front-door API (`/localtest/fakes/…`, `/localtest/api/fakes/…`) was never merged and is removed: the runner serves
the fakes itself.

## 6. The prototype (removed)

Run once on 2026-12-26 with a standalone host on a loopback port; the record is in `git log -p --
localtest/browser-tests/fakes/README.md`. The same app change, without the hard-coded audit call, is the example of the
new fakes ([`example/README.md`](example/README.md)).

## 7. What cannot be faked sensibly

| Case | Why | What a test does instead |
| --- | --- | --- |
| SFTP, Fiks IO (AMQP), any non-HTTP protocol | An HTTP fake cannot speak them; the redirect hook is HTTP-only | Test up to the service task: assert the data the task would ship (`expect.stored`, the PDF) and stop before it. For the transport, a protocol fake (an SFTP server container, a RabbitMQ with a Fiks IO stub) is a component of its own, not worth it for two disabled uses in the test organisation |
| Integrations registered only outside `Development` | The app never wires them on the stack, whatever the fake | The app gates on its own setting (`EFormidling:Enabled`), which the test's fakes cannot set (a test sets only base URLs; `--app-env` on the runner sets any variable); or the stack runs apps as Production (goal 4, tracked upstream work) |
| **Payment (Nets), first priority** | The flow crosses the browser: the app creates a payment (server), the browser goes to the provider's hosted page, comes back to the `returnUrl` the app sent, and the app asks for the status (server). Plain routes can answer the two server calls but not send the browser back to a URL from an earlier request. App-lib's `FakePaymentProcessor` exists but is registered on the environment name and an app that names "Nets Easy" in its own code cannot select it | Build a **Nets emulation** into the fake, as the front door emulates Maskinporten: `POST v1/payments` records the order and answers a `paymentId` and a `hostedPaymentPageUrl` on the stack; that page redirects to the recorded `returnUrl` (or `cancelUrl`); `GET v1/payments/{id}` answers the outcome a `fake` step chose (`charged`, `cancelled`, `failed`, a 5xx). The app is unchanged (only `NetsPaymentSettings:BaseUrl` and a placeholder key), and a test asserts the order lines it sent. Built as the front door's fake Nets Easy (task 74, [`../../localtest/README.md`](../../localtest/README.md#nets-easy)): the runners point `NetsPaymentSettings` at it for every app. Real Nets test cards stay a manual check |
| Browser-side third parties: the payment provider's hosted page, WebRTC to an AI API, a wallet on a phone, map tiles | The browser leaves the stack; a server-side fake never sees it | Map tiles: the runner answers off-stack browser requests with an empty response (Playwright routing; a C# runner has the same). Payment: the Nets emulation above. Altinn Broker (the `BrokerFileTransfer` component's browser calls): a platform service the stack lacks, a component to add rather than a fake. WebRTC and wallets: out of scope; test the server half |
| A home-made external system that answers later through the workflow engine | Needs a callback, which the fake does not do | Run it: the app's own controller plays the external system on the stack (class 8). A `then call back` action is a later feature if real apps need it |
| Data the app caches in memory | The fake answers once; the app keeps the answer | Distinct keys per test, or restart the app between tests |
| Real-service contract drift | A fake answers what the test says, so it cannot catch a provider's change | Keep the canned answers small and taken from the provider's documented examples; contract tests against the provider's test environment are a different job |

## 8. Upstream changes worth proposing

1. **App-lib: an explicit HTTP redirect seam** (mechanism d): a `ConfigureHttpClientDefaults` handler, registered only
   when the runtime directory names a redirect map, refused unless every target is on the platform origin, never tied
   to `Development`. Retires the startup hook for factory clients.
2. **App-lib: `FakePaymentProcessor` behind an explicit setting** instead of "not Production", and selectable without
   changing the process, so a payment test can run without Nets (goal 4 says the same of every `IsDevelopment()`).
3. **App templates and docs: gate integrations on a setting, not on the environment name** (eFormidling's example
   registration does `!IsDevelopment()`), so the stack can wire them to fakes.
4. **Studio/app templates: a place for browser tests** beside the app, and their schema (the fakes are in the tests).
5. **`Altinn.ApiClients.Maskinporten` users: upgrade to ≥ 10.2** to set the token endpoint; a note in its README that
   localtest's fake Maskinporten is a valid target.

## 9. Integration (done differently)

See task 76 in [`../../../TODO.md`](../../../TODO.md) and the browser tests' README.

## 10. Decisions for the owner (answered)

Answered on 2026-12-26 by the simpler design: no front-door fake, no startup hook, the declaration in the test file,
undeclared requests fail the test.
