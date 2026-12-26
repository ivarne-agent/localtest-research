# Fakes of the third-party services apps call

The owner (2026-12-26): "See if you can path out the external services with a fake service implementation or similar",
so that browser tests of an app run on the localtest stack without the real registries, receiving systems and AI APIs
its own code calls. This folder is the research, the proposal and a working prototype. Nothing here is wired into the
front door, the runners or the browser-test runner yet; [Integration](#9-integration) says what each needs.

| Path | What |
| --- | --- |
| [`src/Fakes/`](src/Fakes) | The fake: programmable routes per app and service, recorded requests, its HTTP API (`MapLocaltestFakes`). Source files the front door can compile in, AOT-clean |
| [`src/Localtest.Fakes.Host/`](src/Localtest.Fakes.Host) | The same on its own (the prototype ran this) |
| [`src/Localtest.Fakes.Redirect/`](src/Localtest.Fakes.Redirect) | A .NET startup hook that sends requests for hard-coded URLs to their fakes, with no app change |
| [`src/Localtest.Fakes.Tests/`](src/Localtest.Fakes.Tests) | The fake's tests: the shared fixtures and the API in a test host |
| [`schema/fakes.schema.json`](schema/fakes.schema.json) | The proposed `fake` step, `expect.requests` and the app's `localtest.fakes.json`, as JSON Schema 2020-12 `$defs` |
| [`spec/fixtures/matching.json`](spec/fixtures/matching.json) | The matching rules as data, which every implementation (C#, TypeScript) runs |
| [`ts/`](ts) | The API client and the `expect.requests` check for the TypeScript runner, the prototype's glue (`run-with-fakes.ts`, `env.ts`), tests |
| [`example/`](example) | Three tests and the `localtest.fakes.json` of a test app extended with three third-party calls ([`example/README.md`](example/README.md)) |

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

| | Mechanism | Covers | Cost | Verdict |
| --- | --- | --- | --- | --- |
| a | **Configuration override**: the runner gives the app `Section__Key=<fake URL>` from the app's `localtest.fakes.json` | 1, 2, 3 (with ≥ 10.2 or own client), 5, when the client joins relative paths; with literals, placeholder API keys | Small runner change in both runners (read a file, add variables), one golden case. Works for any language and in containers. Fails for root-relative request paths (the base's path is dropped) | **Yes**: the default |
| b | **Programmable HTTP fake** the overridden settings point at, its routes declared and its requests asserted by the test | Everything a/c′ point at it | See the comparison below | **Yes**: a route in the front door |
| c | Transparent interception: `HTTPS_PROXY` plus a local CA the app trusts, or a DNS/hosts override | 4, and 3 before 10.2 | A CA per installation; trusting it per process works on Linux only (`SSL_CERT_FILE` is honoured by .NET's OpenSSL), on macOS and Windows .NET uses the OS store, so the CA goes machine-wide; a DNS override needs the same CA for TLS. Every https call of the app then passes a MITM | **No.** The owner's worry is well founded: the cheap path from here is "no CA checking in test", and that is what leaks |
| c′ | **Startup-hook redirect** (also for configured addresses whose client uses root-relative paths): the runner sets `DOTNET_STARTUP_HOOKS` to [`Localtest.Fakes.Redirect.dll`](src/Localtest.Fakes.Redirect/StartupHook.cs) and `LOCALTEST_FAKES_REDIRECTS` (prefix → fake URL, from `redirects` in `localtest.fakes.json`); the hook rewrites a matching request's URL on System.Net.Http's diagnostic event, before the connection is chosen | 4 and 3 before 10.2, for every `HttpClient` in the process: factory, typed with a hard-coded base, `new HttpClient()`, third-party packages | ~100 lines; the DLL ships with studioctl's resources and the Aspire package. The replacement is plain http on the stack, so **no certificate is trusted or skipped**. A missing hook file stops the app at start, so a copied variable cannot redirect silently. Startup hooks are the supported mechanism OpenTelemetry's auto-instrumentation uses. Limits: .NET only, HTTP only, off if the app disables activity propagation, no AOT apps (none exist) | **Yes, for class 4 only**, as an explicit per-app `redirects` list; replaced by (d) when app-lib has it |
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

## 4. The test file

Consistent with the browser tests' steps: one new step type, one new `expect` property, one file per app for the
runner. JSON Schema: [`schema/fakes.schema.json`](schema/fakes.schema.json). Nothing in a test names a host or port: a
service has a name, and the app's `localtest.fakes.json` says which setting points it at the fake.

**The app declares its services**, in `localtest.fakes.json` at the root of the app's repository (outside `App/`, so
it is never deployed); the runner applies it when it starts the app:

```json
{
  "settings": {
    "EmployerRegistry:BaseUrl": "{{fake:employer-registry}}",
    "Receiver:BaseUrl": "{{fake:receiver}}",
    "Ai:ApiKey": "not-a-real-key"
  },
  "redirects": {
    "https://audit.example.invalid/": "{{fake:audit}}"
  }
}
```

`{{fake:<service>}}` is `{origin}/localtest/fakes/<org>/<app>/<service>/`; `{{origin}}` the stack's origin; any
other value is a literal. Each setting becomes `Section__Key` in the app's environment; `redirects` loads the hook.

**A `fake` step** declares what a service answers from then on (it replaces that service's routes; the others and the
recorded requests stay), so a test can switch a service to failing in the middle:

```json
{ "type": "fake", "service": "employer-registry", "routes": [
    { "method": "GET", "path": "/employers/Digdir", "respond": { "json": { "name": "Digdir", "active": true } } },
    { "method": "GET", "path": "/employers/*", "respond": { "status": 404 } }
] }
```

An illustration of a sequence (the paths are not the integrasjonspunkt's real API, which was not checked):

```json
{ "type": "fake", "service": "integrasjonspunkt", "routes": [
    { "method": "GET", "path": "/api/statuses/*", "times": 2, "respond": { "json": [{ "status": "SENDT" }] } },
    { "method": "GET", "path": "/api/statuses/*", "respond": { "json": [{ "status": "LEVERT" }] } },
    { "method": "POST", "path": "/api/messages/out/**", "respond": { "status": 200 } }
] }
```

Routes are tried in order; the first that matches and has answers left (`times`) answers. A request matches on
`method`, `path` (`*` one segment, `**` as the last segment any rest; decoded: `/employers/Digdir AS`), `query`,
`headers`, `body` (the JSON body must contain it) and `bodyContains`. `respond` has `status` (200), `headers`, one of
`json`, `text` or `file` (beside the test, content type from the extension), `contentType` and `delayMs`. A request no
route answers gets 501 with a problem naming it and the declared routes, and **fails the test** at the end: a test
cannot pass while the app called something it did not declare. A test starts with no routes and no recorded requests.

**`expect.requests`** asserts on what the app sent since the test started; in an `expect` step, and in the `expect`
of `data`, `action` and `click`:

```json
{ "type": "expect", "requests": [
    { "service": "employer-registry", "method": "GET", "path": "/employers/Digdir" },
    { "service": "receiver", "method": "POST", "path": "/submissions", "count": 1,
      "body": { "name": "Ola Nordmann", "employers": ["Digdir"] },
      "tokenClaims": { "scope": "ttd:fakes.receiver" } },
    { "service": "audit", "count": 0 }
] }
```

Without `count`, at least one matching request; with it, exactly that many. `tokenClaims` must be contained in the
bearer token's decoded payload (not verified: the test checks what the app sent, here that it asked Maskinporten for
the right scope). The runner waits up to its timeout for the expectations without `count: 0`, because calls at a
task's end arrive after the process moved; a failure names what the service got instead
(`… expected at least 1 matching request(s), got 0; the service got: GET /employers/Skatt`).

A C# runner implements the same: the step is an HTTP `PUT` of the routes (a `file` read and sent as `base64`), the
check a pure function over the recorded JSON, both pinned by [`spec/fixtures/matching.json`](spec/fixtures/matching.json).

## 5. The fake's HTTP API

Local, anonymous, in memory, per app (`org/app`), like the front door's other test endpoints:

| Request | Does |
| --- | --- |
| `ANY /localtest/fakes/{org}/{app}/{service}/{**path}` | The fake: first matching route answers; otherwise 501 problem. Every request is recorded |
| `PUT /localtest/api/fakes/{org}/{app}/services/{service}` `{"routes": [...]}` | Replaces the service's routes; 400 with the reason for an invalid route (unknown property, path without `/`, two bodies) |
| `GET /localtest/api/fakes/{org}/{app}` | Routes (each with `remaining` when it has `times`) and requests |
| `GET /localtest/api/fakes/{org}/{app}/requests` | The requests: method, path as sent, query, headers (lower case), `body` (JSON) or `bodyText` or `bodyBase64`, `tokenClaims` of a bearer JWT, `matched`, `route`, `status` |
| `DELETE /localtest/api/fakes/{org}/{app}` | Forgets the app's routes and requests (a test's start) |

Bodies over 1 MB are cut; the last 1000 requests per app are kept. Tests of one app run one at a time (the runner's
order already): the fakes are per app, not per test.

## 6. The prototype

Built here and run on the stack (`env up -r localtest-v2`, default group) with an in-repo test app extended locally
with three third-party calls ([`example/README.md`](example/README.md) has the change and how to repeat it):

- a **validator** that looks up each employer in the CV in an employer registry, a typed client whose base URL is a
  setting (class 1), on every save;
- a **task-end handler** that posts the submission to the service owner's receiving system with
  `UseMaskinportenAuthorization("ttd:fakes.receiver")` (class 2), then
- an **audit event** to a hard-coded `https://` address on `new HttpClient()` (class 4).

The fake ran as the standalone host on a free loopback port (the front door has no route yet), the settings came from
`localtest.fakes.json` through `env.ts` as the shell environment of `studioctl run` (the runner does not read the file
yet), and the three tests ran in Chromium through the unchanged browser-test runner, with `run-with-fakes.ts`
declaring the leading `fake` steps and checking the trailing `requests`.

Run on 2026-12-26 (stack time 13 minutes, default group, process mode, app-lib from source at altinn-studio
`c4e645bea2`, app frontend 9.0.0-preview.20). The app's log starts with the hook's line:

```
localtest fakes: redirecting https://audit.example.invalid/ -> http://127.0.0.1:39341/localtest/fakes/ttd/expression-validation-test/audit/
```

`registry-found-submission-sent.json`, **passed**, end to end:

```
  ok    1 signIn      user 1337, party self (0.1 s)
  ok    2 data        Task_1: skjema, submit (6.9 s)
  seen   GET employer-registry/employers/Digdir -> 200        (5 times: the validator on every save)
  seen   POST receiver/submissions -> 202 (bearer scope 'ttd:fakes.receiver')
  seen   POST audit/v1/events -> 201
  ok     3 request expectation(s), no unmatched request
```

The recorded requests (the fake's API) show what was proven: the receiving system got
`{"instanceId": "501337/…", "name": "Ola Nordmann", "employers": ["Digdir"]}` with a bearer token whose `scope` is
`ttd:fakes.receiver` and whose `iss` is `http://local.altinn.cloud:8000/localtest/api/maskinporten/`, so app-lib's
own Maskinporten client got it from the stack's fake through the runner's local client with no setting; the audit
event written to `https://audit.example.invalid/v1/events` on `new HttpClient()` arrived at the fake over plain http,
with `X-Localtest-Original-Url: https://audit.example.invalid/v1/events`, and no certificate was involved.

`registry-unknown-employer.json` and `registry-down.json`: the fakes did their part (the recorded requests:
`GET employer-registry/employers/Ukjent%20AS -> 404`, matched by the route's decoded `/employers/*`; nothing to the
receiver or the audit log) and the app showed exactly the expected messages, but the browser-test runner **failed the
steps** on its own validation check:

```
  FAIL  2 data        Task_1: skjema, cannot submit (8.0 s)
      skjema: root.arbeidserfaring[0].arbeidsgiver: no visible component shows validation for this field
      unexpected error at skjema: root.arbeidserfaring.arbeidsgiver: "Fant ikke 'Ukjent AS' i arbeidsgiverregisteret" (error report)
```

A message at a field inside a repeating group row that the frontend has closed is found only in the error report,
under the field without the row index, which the runner neither matches with the indexed path nor accepts as a key
(its schema requires `[n]`). That is a gap in the runner's validation check for group rows, not in the fakes; reported
for the browser-test library. The tests keep the indexed path the schema asks for.

Also learned on the way: an in-repo test app needs `studioctl app run --runtime-version 9` (it shows no library
version) and the runner `--frontend-version`; the startup hook loads into every .NET process that inherits the
variables (the `dotnet` host and the build too), harmless since it matches only the listed prefixes.

## 7. What cannot be faked sensibly

| Case | Why | What a test does instead |
| --- | --- | --- |
| SFTP, Fiks IO (AMQP), any non-HTTP protocol | An HTTP fake cannot speak them; the redirect hook is HTTP-only | Test up to the service task: assert the data the task would ship (`expect.stored`, the PDF) and stop before it. For the transport, a protocol fake (an SFTP server container, a RabbitMQ with a Fiks IO stub) is a component of its own, not worth it for two disabled uses in the test organisation |
| Integrations registered only outside `Development` | The app never wires them on the stack, whatever the fake | The app gates on its own setting (`EFormidling:Enabled`), which `localtest.fakes.json` sets; or the stack runs apps as Production (goal 4, tracked upstream work) |
| **Payment (Nets), first priority** | The flow crosses the browser: the app creates a payment (server), the browser goes to the provider's hosted page, comes back to the `returnUrl` the app sent, and the app asks for the status (server). Plain routes can answer the two server calls but not send the browser back to a URL from an earlier request. App-lib's `FakePaymentProcessor` exists but is registered on the environment name and an app that names "Nets Easy" in its own code cannot select it | Build a **Nets emulation** into the fake, as the front door emulates Maskinporten: `POST v1/payments` records the order and answers a `paymentId` and a `hostedPaymentPageUrl` on the stack; that page redirects to the recorded `returnUrl` (or `cancelUrl`); `GET v1/payments/{id}` answers the outcome a `fake` step chose (`charged`, `cancelled`, `failed`, a 5xx). The app is unchanged (only `NetsPaymentSettings:BaseUrl` and a placeholder key), and a test asserts the order lines it sent. Built as the front door's fake Nets Easy (task 72, [`../../localtest/README.md`](../../localtest/README.md#nets-easy)): the runners point `NetsPaymentSettings` at it for every app. Real Nets test cards stay a manual check |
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
4. **Studio/app templates: a place for `localtest.fakes.json`** beside the app (and for tests), and its schema.
5. **`Altinn.ApiClients.Maskinporten` users: upgrade to ≥ 10.2** to set the token endpoint; a note in its README that
   localtest's fake Maskinporten is a valid target.

## 9. Integration

| Where | What |
| --- | --- |
| Front door | `<Compile Include="../browser-tests/fakes/src/Fakes/*.cs" />`, `builder.Services.AddLocaltestFakes()` and `app.MapLocaltestFakes()`; `/localtest/` is already the front door's own prefix. Move the sources under `localtest/localtest/Fakes/` when it lands |
| studioctl `run` and Aspire `AddAltinnApp` | Read `localtest.fakes.json` from the app's repository root, add each setting as `Section__Key` with `{{fake:…}}` resolved on the public origin, and with `redirects` the hook (shipped in studioctl's resources and the Aspire package) and its map; an app's own environment still wins. A golden case in `app-environment.golden.json` keeps the two alike (goal 2) |
| Browser-test runner | A `fake` handler in the step registry (reset at the test's start, `PUT` per step), `requests` in `expect` (wait, then check with `checkRequests`), the unmatched-request failure at the test's end; the `$defs` into `test.schema.json` and the per-app schema; `matching.json` among the runner's fixtures. `ts/fakes.ts` is written to be moved in as it is |
| Docs | `localtest/README.md` (the route), `CONVENTIONS.md` ("What the app runner pushes": the file and the hook) |

## 10. Decisions for the owner

1. **The fake in the front door** (recommended) rather than WireMock as a manifest container.
2. **The startup-hook redirect for hard-coded URLs** (no CA, no app change, explicit per app) — acceptable as a
   localtest mechanism until app-lib has a seam? Or refuse class 4 and ask such apps to move the address to settings?
3. **Where the app's declaration lives**: `localtest.fakes.json` at the repository root (proposed), a section in a
   future app-level localtest file, or beside the tests.
4. **Unmatched requests fail the test** (proposed), or only warn.
5. **The Nets emulation** in the fake (first priority: the payment apps of a real service owner), built next?
6. **Upstream proposals** 1–3 of section 8: which to open now.

## 11. Not verified

- WireMock, MockServer and mountebank were not run; their rows are from their documentation.
- Only process mode was run. A container-mode app would reach the fake on the public origin once it is a front-door
  route; the startup hook in a container needs the DLL mounted (both untested). Aspire: nothing run.
- The fake was a separate host on a loopback port, not a front-door route; the runners did not read
  `localtest.fakes.json` (the settings were exported into `studioctl run`'s shell).
- The real apps were not built or run (by design); what their packages do (the AI enrichment package's request shape,
  a third-party register client's address, app-lib preview.3's handling of a missing eFormidling service) was not
  inspected.
- The redirect hook was tried with .NET 10 and 11 on Linux arm64, `new HttpClient()` and factory clients; not with an
  app that turns off activity propagation, nor on macOS or Windows.
- The redirect hook with a client that uses root-relative paths (the highest-priority app's case) was not run; it
  rewrites the absolute URL after .NET has joined it, which is why it should work.
- The Nets emulation was a design here; it is now the front door's fake Nets Easy (task 72), verified there. The survey of the priority apps' private package (customer register,
  case number, national register) is from the call sites; the package was not inspected.
- Two of the three example tests fail in the browser-test runner's validation check for group rows (section 6), so
  their `expect.requests` were checked from the fake's recordings by hand, not by the glue.
- A mid-test `fake` step and `requests` inside a `data` step's `expect` need the runner's own support; the glue runs
  leading `fake` steps and trailing `requests` only.
