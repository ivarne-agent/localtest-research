# Fakes of eFormidling and Fiks Arkiv

The owner (2026-12-26): "Draft fakes for eformidling and fix arkiv also, but evaluate the dependency requirement and see
if it should be put in a separate container instead." ("fix arkiv" is Fiks Arkiv, KS's archive protocol over Fiks IO.)
This folder is the evaluation and the eFormidling fake's draft; the Fiks IO fake is a component,
[`../components/fiks-io/`](../components/fiks-io/README.md). Neither is wired into the front door, the manifest or the
runners yet: [eFormidling, merging](#28-merging-into-the-front-door) and [Fiks Arkiv, wiring](#38-wiring-in-both-runners)
say what each needs. It builds on the survey and mechanisms of
[`../browser-tests/fakes/README.md`](../browser-tests/fakes/README.md) (class 5: eFormidling; class 6: Fiks IO).

| | eFormidling | Fiks Arkiv |
| --- | --- | --- |
| What the app talks | HTTP/JSON, four calls, through the platform proxy | HTTPS to Fiks IO's API (send, catalog) and AMQP over TLS to Fiks IO's broker (receive), ASiC-E encrypted, Maskinporten |
| A published component? | The real integrasjonspunkt image: amd64 only, 448 MB compressed, JVM, needs an enterprise certificate, Maskinporten and a service registry, and is not what the app calls (Altinn's gateway is). Rejected | No mock or test image from KS. KS's own local setups run the stock RabbitMQ image with an HTTP auth stub: **used**, config only |
| Dependencies | JSON only. AOT-clean; **+534 KB** (+2.3 %) to the front door binary, measured | An AMQP broker (Erlang), TLS, BouncyCastle, Newtonsoft.Json, XmlSerializer. AOT publish: **52 trim/AOT warnings**, 29.6 MB binary: not front-door material |
| Port | none (`{origin}/eformidling/api/`) | AMQP needs a port of its own: 5672, published on a free loopback port (goal 5) |
| **Decision** | **Front door route**, like Maskinporten and ID-porten | **Separate containers in an optional group `fiks`**: the stock RabbitMQ image plus a small fake (Fiks IO's HTTP API, the broker's auth backend, an archive that answers) |
| Built | [`eformidling/src/EFormidling/`](eformidling/src/EFormidling/) (source files the front door compiles in), a standalone AOT host, a harness on app-lib's own client: **all 8 checks pass** | [`../components/fiks-io/`](../components/fiks-io/README.md): image, broker config, harness: the KS client (plain transport) and **app-lib's own `FiksIOClient` unchanged (TLS)** both get `mottatt` and `kvittering` back |
| Works with an unchanged app on the stack today? | **No**: the v9 runtime contract supplies eFormidling only in tt02 and production, so an app with an enabled eFormidling task refuses to start locally. One contract change upstream ([2.11](#211-upstream-changes-that-make-it-config-only)) | **No**: app-lib requires `https` on port 443 for the API and TLS for AMQP. One app-lib change (and a one-line KS fix) upstream ([3.7](#37-what-stops-an-unchanged-app-today-and-the-upstream-changes)) |

## 1. What the apps use

From the survey of the 59 app-library-v9 apps and the organisations' v9 branches (anonymised, as in the fakes README):
three apps have an eFormidling service task, and every one of them registers eFormidling (with its Maskinporten and
Events wiring) only outside `Development`; one app uses Fiks Arkiv, and has it commented out "for local testing", with
a custom configuration section for Fiks IO, Fiks Arkiv and Maskinporten. So no app exercises either integration
locally today, and the owner's interest is that they could.

## 2. eFormidling

### 2.1 How the app library integrates

**v9** (altinn-studio `src/App/backend`, read at `c4e645bea2`; the harness ran the published 9.0.0-preview.20):

- `services.AddEFormidling().WithMetadata<T>()` registers `IEFormidlingClient` → `EFormidlingClient` (internal, in
  Altinn.App.Core; `Altinn.Common.EFormidlingClient` is gone) and `DefaultEFormidlingService`. Settings:
  `EFormidlingClientSettings:BaseUrl` and `AppSettings:EFormidlingSender` (the sender's organisation number), both
  **runtime configuration** in the v9 contract (`src/common/app-contract/runtime-versions/9.json`, `deployed:
  environment`, `localRun: false`). Receiver, process, standard, type, type version, security level, data types and
  `disabled` come from the task's `<altinn:eFormidlingConfig>` in the BPMN, each with an optional `env` attribute.
- In a runtime cluster the base URL is the platform proxy: `EFormidlingClientSettings__BaseUrl:
  http://platform-proxy.runtime-platform-proxy.svc.cluster.local/eformidling/api/` (`infra/runtime/apps-config/tt02`),
  and the proxy forwards `eformidling` (`src/Runtime/platform-proxy/internal/proxy/route.go`) to Altinn's eFormidling
  gateway with the app's platform access token in `AltinnIntegrationPointToken` and the subscription key; the gateway
  introspects that token with Authentication and passes the call to an integrasjonspunkt. The app sends a service
  owner token as the bearer (the gateway authenticates the introspection with it).
- The service task runs two stages on the workflow engine: **send** (create, upload the metadata file and the data
  elements, send) and **await delivery**, which polls the statuses and defers between polls (15 s twice, then 1 min,
  5 min, 15 min) within a 2.5 h wait budget. There is **no webhook or event back to the app**: the workflow engine's
  defer is the reminder. A 4xx other than 408/429 ends the task as a permanent failure.

**v8** (app-lib-dotnet main, `Altinn.Common.EFormidlingClient` 1.3.3): the same four calls; the status loop is an
Altinn Events reminder the app subscribes to itself (`app.eformidling.reminder.checkinstancestatus`, `EformidlingStartup`)
and handles by polling the statuses and then moving the process on. Events is on the stack, so a v8 app needs nothing
more from the fake.

### 2.2 Protocol surface

The integrasjonspunkt's REST API (move-integrasjonspunkt `NextMoveMessageOutController`, `MessageStatusController`),
only what app-lib calls:

| Call | App-lib | The fake |
| --- | --- | --- |
| `POST messages/out` (JSON StandardBusinessDocument) | `CreateMessage`; message id = `documentIdentification.instanceIdentifier` (the instance guid) | records the SBD, sender, receiver (without `0192:`), process, the decoded bearer and `AltinnIntegrationPointToken` claims; answers the SBD; status `OPPRETTET`. An existing id: 400 `no.difi.meldingsutveksling.exceptions.MessageAlreadyExistsException` (what app-lib's resume path matches). A receiver set to `rejected`: 400 `ReceiverDoNotAcceptProcessException` |
| `PUT messages/out/{id}?title=` (the file, `Content-Disposition: attachment; filename=`) | `UploadAttachment` | stores the file; a second file of the same name: 400 `DuplicateFilenameException` (app-lib's resume path); unknown id: 404 `MessageNotFoundException` |
| `POST messages/out/{id}` | `SendMessage` | `SENDT` now; after the receiver's delay `MOTTATT` + `LEVERT` (delivered), `FEIL` with a description (failed), or nothing (pending). A second send is accepted and changes nothing (as the integrasjonspunkt from v4.2.5) |
| `GET statuses?messageId=` | `GetMessageStatusById` | a Spring page (`content`, `totalElements`, …) of the statuses whose time has come, upper case as the integrasjonspunkt writes them (app-lib compares case-insensitively) |

Errors carry Spring Boot's body (`timestamp`, `status`, `error`, `exception`, `message`, `path`), which app-lib reads for
the exception name and the message. Nothing is encrypted or signed at this layer; capabilities, the service registry
and the transports (DPO/DPV/DPF) are behind the gateway and never seen by the app.

### 2.3 What a test wants, and the test API

Canned receivers and outcomes, the shipment recorded for assertions, and a status that moves the process on
(immediately, delayed, failure, never). Under `/localtest/api/eformidling/`, anonymous and in memory like the front
door's other test endpoints:

| Request | Does |
| --- | --- |
| `PUT outcomes/{receiver}` `{"outcome": "delivered"\|"failed"\|"pending"\|"rejected", "delaySeconds": 0, "description": "…"}` | the outcome of shipments sent from now on to a receiver (its organisation number), or to any (`*`); default `delivered`, no delay |
| `GET messages`, `GET messages/{id}` | the shipments: SBD, sender, receiver, process, files (name, type, size), statuses, bearer and integration-point token claims |
| `GET messages/{id}/files/{name}` | a file as uploaded (the arkivmelding, the PDF) |
| `GET outcomes`, `DELETE` | the outcomes; forget everything (a test's start) |

A browser test would use it through the fakes' `fake` and `expect.requests` steps or a dedicated
`eformidling` step (decision for the owner, [4](#4-decisions-for-the-owner)). Because the first poll comes right after
the send, `delivered` with no delay moves the process on at once; `delaySeconds: 20` shows the waiting state for one
15 s defer.

### 2.4 Published components considered

- **The integrasjonspunkt** (`ghcr.io/felleslosninger/efm-integrasjonspunkt`, v4.4.4 the current approved version):
  a Spring Boot JVM image, **linux/amd64 only** (emulated on Apple silicon), **448 MB compressed**, measured from the
  registry's manifest. To start it needs an enterprise certificate keystore, a Maskinporten client (Digdir's, or a mock
  profile), the service registry and the transports. And it is not what the app calls: the app calls Altinn's gateway,
  which introspects `AltinnIntegrationPointToken` first. Running it would test Digdir's software, not the app.
- **Digdir's move-mocks** (`felleslosninger/efm-mocks`, last pushed 2024-12): five containers built from source (no
  published images: WireMock as the service registry, a DPI mock in Java, Node mocks for DPO/DPV/DPF/DPE and a
  sak/arkiv system, a receiving integrasjonspunkt), in front of a real integrasjonspunkt run with the `mock` profile.
  Heavier than the integrasjonspunkt alone, for the same mismatch.

Goal 1 prefers real components, but the real component here sits two hops behind the app's contract (proxy and
gateway) and does not run natively on half the developers' machines. The fake stands where the gateway stands, behind
the stack's real platform proxy.

### 2.5 Dependencies against the front door's constraints

| Constraint | eFormidling fake |
| --- | --- |
| No reflection, source-generated JSON | `JsonNode` for the SBD (kept and echoed as sent) and one `JsonSerializerContext` for the pages, errors and test API |
| Trimmed, AOT | `PublishAot` with `TreatWarningsAsErrors`: **0 warnings** (standalone host, and compiled into a copy of the front door) |
| Image size | the front door's AOT binary (linux-arm64) **23,545,016 → 24,079,192 bytes, +534,176 (+2.3 %)**, measured by publishing a copy of `localtest/localtest` with and without the sources |
| Start, memory | nothing new to start; the standalone AOT host answers `/health` 167 ms after exec, 52 MB RSS (all of it ASP.NET; in the front door the state is a dictionary per shipment) |
| Attack surface | four anonymous endpoints and the test API on the local front door, like the Maskinporten fake; uploads capped at 50 MB, the last 1000 shipments kept |
| Ports | none: the public origin's main host |

### 2.6 Decision: a front-door route

`/eformidling/api/` on the main host is exactly where the stack's platform proxy sends an app's eFormidling calls
(`PLATFORM_PROXY_UPSTREAM_URL` is `{{origin}}`, so `/platform-proxy/<org>/<app>/eformidling/api/…` arrives at the front
door as `/eformidling/api/…` with the proxy's token in `AltinnIntegrationPointToken`). In minimal mode the front door's
proxy emulation removes the same prefix and the request lands on the same endpoints, so both modes and both runners
get it with no container, no port, no manifest entry. A separate container would add a manifest entry, a health check,
start time and an image for four JSON endpoints.

### 2.7 What was built and what it proved

| Path | What |
| --- | --- |
| [`eformidling/src/EFormidling/`](eformidling/src/EFormidling/) | The fake: `EFormidlingStore` (state, outcomes, status timeline) and `EFormidlingEndpoints` (`AddEFormidlingFake`, `MapEFormidlingFake`, the JSON context) |
| [`eformidling/src/Localtest.EFormidling.Host/`](eformidling/src/Localtest.EFormidling.Host/) | The same on its own, with the front door's build settings (AOT, warnings as errors) |
| [`eformidling/harness/`](eformidling/harness/) | A console on **Altinn.App.Core 9.0.0-preview.20**: the app's own DI registration (`AddEFormidling().WithMetadata<T>()`), app-lib's internal `EFormidlingClient` and token resolver, the calls in `DefaultEFormidlingService`'s order, the statuses classified by app-lib's own `EFormidlingStatusReader`, and its own error matchers (`IsMessageAlreadyExistsError`, `IsDuplicateFilenameError`), reached by reflection |

Run on 2026-12-26 against the AOT-published host (`dotnet run -- http://127.0.0.1:<port>/eformidling/api`):

```text
app-lib 9.0.0.0 (9.0.0-preview.20+68df6d2bc2d4), client Altinn.App.Core.EFormidling.Implementation.EFormidlingClient
1. delivered after 2 s (receiver 910075918)
  ok   create answers the SBD with the message id
  ok   right after the send: Pending (SENDT)
  ok   after 2.0 s: Delivered (LEVERT)
2. the retry paths DefaultEFormidlingService takes
  ok   second create: 400, IsMessageAlreadyExistsError = true
  ok   second upload: 400, IsDuplicateFilenameError = true
3. failed (receiver 974760673)
  ok   Failed (FEIL: Mottaker finnes ikke i adresseregisteret)
4. rejected at create (receiver 889640782)
  ok   create: 400, body {"timestamp":…,"status":400,"error":"Bad Request","exception":"no.difi.meldingsutveksling.exceptions.ReceiverDoNotAcceptProcessException",…}
5. pending (receiver 983887457)
  ok   Pending (SENDT)
all checks passed
```

and the test API's record of the first shipment shows the two files (`arkivmelding.xml` 15 bytes, `skjema.pdf` 2048),
the timeline `OPPRETTET`, `SENDT`, `MOTTATT`, `LEVERT`, and the bearer's claims with the scopes app-lib asked for
(`altinn:serviceowner altinn:serviceowner/instances.read altinn:serviceowner/instances.write`).

It proves the protocol against app-lib's own client and judgement. It does not prove the chain through the platform
proxy and the front door, nor an app's service task on the workflow engine (not run: the stack was not used, and an
unchanged app cannot enable the task locally, [2.9](#29-wiring-in-both-runners-and-the-environment-gates)).

### 2.8 Merging into the front door

When the Nets fake (branch `nets-fake`, `localtest/localtest/Nets/`) has landed:

1. Move `eformidling/src/EFormidling/*.cs` to `localtest/localtest/EFormidling/` (namespace `Localtest.EFormidling`
   stays); delete the standalone host or keep it for the harness.
2. `Program.cs`: `builder.Services.AddEFormidlingFake();` beside the other fakes, `app.MapEFormidlingFake();` beside
   `MaskinportenApi.Map(app)`. (Both were done in a scratch copy for the size measurement and published clean.)
3. Reserve `eformidling` as an org name, as `localtest`, `mockporten` and `platform-proxy` are, and list
   `/eformidling` in `GET localtest/api/routes`.
4. `smoke-test.sh`: create, upload, send and read `LEVERT` through `/platform-proxy/ttd/<app>/eformidling/api/` for a
   registered app, which also proves the proxy's `eformidling` route and the minimal-mode emulation.
5. Docs: CONVENTIONS.md "The front door" (the route and the test API), the front door's README.

### 2.9 Wiring in both runners and the environment gates

What each runner would give the app, against localtest-v2:

| Setting | v9 app (runtime-config `20-environment.json`, both runners) | v8 app (environment) |
| --- | --- | --- |
| `EFormidlingClientSettings:BaseUrl` | `{origin}/platform-proxy/<org>/<app>/eformidling/api/` (`platformAPIBase` + `eformidling/api/`, studioctl `env.go`, Aspire `AppEnvironment.PlatformApiBase`) | the same, `EFormidlingClientSettings__BaseUrl` |
| `AppSettings:EFormidlingSender` | the stack's service owner's organisation number (`ttd`: 991825827, from the front door's service-owner list) | the same, `AppSettings__EFormidlingSender` |

One golden case per runner (`app-environment.golden.json`) keeps them alike. **But an unchanged app cannot use it
today**, because three gates in a row turn eFormidling off on the stack, and none of them is a setting the runner may
set (goal 4):

1. **The runtime contract** (upstream, decisive): `features.eFormidling.onlyIn: ["tt02", "production"]`. App-lib's
   `RuntimeConfigurationCheck` reads `ALTINN_ENVIRONMENT` (the runners set `local`), and an app with an enabled
   eFormidling task on the built-in service **fails at startup**: "The app uses eFormidling, which a local run does not
   have. Turn its service task off for Development: add `<altinn:disabled env="development">true</altinn:disabled>`".
   Running the app as `Production` does not help: the check keys on `ALTINN_ENVIRONMENT`, and setting that to
   `production` locally would be exactly the environment trick goal 4 forbids.
2. **The BPMN's `env` attributes**: `disabled`, receiver and the other values resolve by `ASPNETCORE_ENVIRONMENT`
   (`AltinnEnvironments`: `development`, `dev`, `local`, `localtest` all mean Development). The startup message above
   tells every developer to disable the task by environment name.
3. **The apps' own `Program.cs`**: all three surveyed apps register eFormidling only when `!IsDevelopment()` (app
   code, copied from documentation examples).

So: the stack does **not** need to run apps in another environment, and must not; the change is upstream
([2.11](#211-upstream-changes-that-make-it-config-only)). With it, the runner supplies the two keys, an app that wants
local eFormidling leaves its task enabled for `development` (or the BPMN's local value becomes a setting), and the
app's `Program.cs` gate becomes its own explicit setting (the fakes README's proposal 3).

### 2.10 What tests would assert

- The shipment exists for the instance (message id = instance guid) with the receiver, process and standard the BPMN
  names for the environment, and the files: the metadata file first, then each data type the task ships, with
  app-lib's file naming.
- The arkivmelding's content (`GET …/files/arkivmelding.xml`).
- The tokens: the bearer is a service owner token with `altinn:serviceowner/instances.*`; `AltinnIntegrationPointToken`
  names the app (`urn:altinn:app`) and the service owner as issuer, proving the proxy route.
- The process: delivered → the task completes and `eFormidlingShipmentStatus` is `LEVERT` on the instance; failed →
  the task fails permanently with the integrasjonspunkt's description; rejected → permanent failure at send; pending
  → the waiting state; a duplicate create → the resume path, no second shipment.

### 2.11 Upstream changes that make it config-only

1. **App contract** (altinn-studio `src/common/app-contract/runtime-versions/9.json`): let a local run have
   eFormidling: add `local` to `features.eFormidling.onlyIn` (or drop `onlyIn`), and `localRun: true` for
   `EFormidlingClientSettings:BaseUrl` and `AppSettings:EFormidlingSender`, which studioctl (and the Aspire package)
   then supply against a stack that has the fake. The regenerated `RuntimeContract` and the startup message follow.
2. **App-lib**: resolve the BPMN's environment values by an explicit setting (the runtime's environment name,
   `ALTINN_ENVIRONMENT`, rather than `ASPNETCORE_ENVIRONMENT`), so `local` is its own value and not a side effect of
   `Development` (task 22's theme).
3. **Templates and docs**: register eFormidling unconditionally (or on the app's own setting), never on
   `IsDevelopment()`.
4. Optional, platform proxy: nothing; it forwards `eformidling` already.

## 3. Fiks Arkiv

### 3.1 How the app library integrates

`Altinn.App.Clients.Fiks` (v9, its own package, pins `KS.Fiks.IO.Client` 8.0.2 and `KS.Fiks.Arkiv.Models.V1` 1.0.10):

- `AddFiksArkiv()` registers the `FiksArkivServiceTask`, a hosted `FiksArkivSubscriber` that keeps an AMQP subscription
  open, `FiksArkivMessageSender`, the default payload generator (the arkivmelding from the instance) and the config
  validation. `AddFiksIOClient()` binds `FiksIOSettings` (`AccountId`, `IntegrationId`, `IntegrationPassword`,
  `AccountPrivateKeyBase64` (a PEM, base64), `ApiHost`, `AmqpHost`); `FiksArkivSettings` holds the recipient (Fiks
  account, identifier, name), receipts' data types, metadata, documents and error/success actions. Apps can use their
  own section names (`WithFiksIOConfig("…")`, `WithFiksArkivConfig`, `WithMaskinportenConfig`), as the surveyed app does.
- **Sending**: app-lib's `FiksIOClient.SendMessage` builds KS's `FiksIOSender` with `https`, the `ApiHost`'s host and
  port **443**, the integration id and password, and app-lib's `IMaskinportenClient` (scope `ks:fiks`); the sender
  looks up the recipient's public key in the catalog, encrypts the payload as ASiC-E (CMS with the recipient's
  certificate, signed with a throwaway certificate app-lib generates) and posts it. The reply address rides in
  `klientKorrelasjonsId`, the one header Fiks IO echoes on replies.
- **Receiving**: KS's `FiksIOClient.CreateAsync` checks the app's own key against the catalog, then logs in to the
  broker on `AmqpHost` (default port 5671) **over TLS with strict certificate validation** (app-lib passes no
  `SslOption`), user name the integration id, password `"<integration password> <Maskinporten token>"`, and consumes
  `fiksio.konto.<accountId>`. Each reply is decrypted with the account's private key and forwarded to the workflow
  engine's reply address; the service task ends on the `kvittering` (stores the receipt), on an error type (the
  configured error action), or when the reply address times out (a day).

### 3.2 Protocol surface

| Leg | What | The fake |
| --- | --- | --- |
| `POST /fiks-io/api/v1/send` | multipart `metadata` (`MeldingSpesifikasjonApiModel`) and `data` (encrypted ASiC-E); headers `Authorization: Bearer`, `IntegrasjonId`, `IntegrasjonPassord`; answers **202** `SendtMeldingApiModel` | checks the integration and the bearer's presence, records, delivers to the receiver's queue with Fiks IO's AMQP headers (`melding-id`, `type`, `avsender-id`, `svar-til`, `egendefinert-header.*`, expiration = ttl) |
| `GET /fiks-io/katalog/api/v1/kontoer/{id}/offentligNokkel` (and `kontoer/{id}`, `…/status`, `lookup`) | the certificate a sender encrypts with | the accounts' certificates from `accounts.json` |
| AMQP login | `rabbitmq_auth_backend_http` → `POST /rabbitmq/auth/{user,vhost,resource,topic}` | allows a known integration id with its password before the token; the fake's own login is the broker's internal user |
| The archive | decrypt, `…arkivmelding.opprett.mottatt`, then `…opprett.kvittering` with `arkivmelding-kvittering.xml` (or `…feilmelding.ugyldigforespoersel`) | the fake decrypts with the archive account's key (KS's `AsicDecrypter`), records the files, and answers through the broker, encrypted with the sender's certificate (KS's `AsicEncrypter`), `svar-til` and `klientKorrelasjonsId` set; outcome `receipt`, `error`, `received` (mottatt only) or `none`, with a delay |

### 3.3 Published components considered

KS publishes **no Fiks IO mock or test image** (searched the `ks-no` organisation: no simulator, mock or stub
repository; `fiks-protokoll-validator`'s *client validator* is an archive simulator, but only as an account in KS's
test environment, reached through real Fiks IO with a real account). KS's own local compose files
(`ks-no/fiks-protokoll-validator`, `ks-no/fiks-arkiv/dotnet-source`) run the **stock RabbitMQ image** (TLS on 5671, the
HTTP auth backend pointing at a WireMock stub that answers `allow`, queues `fiksio.konto.<id>`) and an
`oidc-provider-mock` from KS's private registry (`docker-all.artifactory.fiks.ks.no`, not public); the Fiks IO HTTP API
is not part of them. The fake takes the published part as it is: **`docker.io/library/rabbitmq:4.4.2-alpine`, pinned by
digest, configured only by files** (goal 1), with the auth backend in the fake instead of WireMock, and adds the HTTP
API and the archive, which nobody publishes.

### 3.4 Dependencies against the front door's constraints

| Need | Front door? |
| --- | --- |
| An AMQP 0-9-1 broker | RabbitMQ is Erlang; a broker cannot live in the front door's process. Kestrel could tunnel raw TCP on a second listener, which is still a second port |
| TLS on AMQP and HTTPS on 443 | required by app-lib today ([3.7](#37-what-stops-an-unchanged-app-today-and-the-upstream-changes)) |
| ASiC-E and CMS (decrypt what the app sends, encrypt the replies) | KS's crypto on BouncyCastle (5 MB) |
| KS's models | Newtonsoft.Json (reflection), `KS.Fiks.Arkiv.Models.V1` with `XmlSerializer` |
| Measured: the fake published with `PublishAot` (linux-arm64) | **52 trim/AOT warnings** (IL2026/IL3050 ×24 each for Newtonsoft.Json and `XmlSerializer`, IL2104/IL3053 for Newtonsoft.Json and KS.Fiks.ASiC-E), which the front door's `TreatWarningsAsErrors` refuses and which mean reflection at run time; a 29.6 MB binary against 10.9 MB for the eFormidling host, so roughly **+18.7 MB** to the front door if it built at all |
| A port other than HTTP | AMQP 5672 (plain) or 5671 (TLS), which the app must be told (goal 5) |

As containers (measured on this arm64 machine, 2026-12-26): RabbitMQ image **175 MB**, the fake's image **145 MB**
(137 MB of it the shared `aspnet:10.0-alpine` base); after a harness run **107 MB** and **61 MB** of memory; both up,
the fake healthy and the queues declared, **5.6 s** after `podman run` (the broker's boot; the fake retries until it
answers).

### 3.5 Decision: separate containers in an optional group

`fiks-io-broker` (the stock RabbitMQ image, config in `files`) and `fiks-io` (the fake), in an optional group `fiks`
(`--with fiks`, `.WithFiks()`), never in `default` or minimal mode. Every reason points the same way: a broker the
front door cannot host, a port of its own, libraries that break AOT, and a use that only one surveyed app has (and it
disabled). The front door adds only a route, `/fiks-io/` on the main host to `http://fiks-io` (a service name, `503`
"Component not running" with `--with fiks` when the group is off), so the app's `ApiHost` is the public origin.

### 3.6 What was built and what it proved

[`../components/fiks-io/`](../components/fiks-io/README.md): the fake (`src/FiksIO.Fake/`), its `Dockerfile`, the broker's
and the accounts' configuration (`config/`), `try.sh` (both containers on a network of their own, free loopback ports),
and a harness (`harness/`, on `Altinn.App.Clients.Fiks` 9.0.0-preview.20, which brings KS.Fiks.IO.Client 8.0.2).

1. **KS's client as app-lib configures it, with plain transports** (`ks-plain`: `SslOption.Enabled = false`, `http`
   and the port; what app-lib would do after the upstream change):

   ```text
   KS.Fiks.IO.Client 5.0.0.0: API http://127.0.0.1:33463/, AMQP 127.0.0.1:32777 (plain)
     ok   connected (catalog lookup of its own key, AMQP login through the auth backend) in 315 ms
   archive outcome 'receipt'
     ok   sent no.ks.fiks.arkiv.v1.arkivering.arkivmelding.opprett as 3bbab1d2-…
       got no.ks.fiks.arkiv.v1.arkivering.arkivmelding.opprett.mottatt after 507 ms, svar-til 3bbab1d2-…, klientKorrelasjonsId aac5f1a7-…
       got no.ks.fiks.arkiv.v1.arkivering.arkivmelding.opprett.kvittering after 599 ms, svar-til 3bbab1d2-…, klientKorrelasjonsId aac5f1a7-…, files [arkivmelding-kvittering.xml 646 chars]
     ok   both answer the sent message and echo klientKorrelasjonsId
   archive outcome 'error'
       got …arkivmelding.opprett.mottatt …, then no.ks.fiks.arkiv.v1.feilmelding.ugyldigforespoersel …, files [feilmelding.xml 440 chars]
     ok   the fake decrypted and recorded the arkivmelding (GET /fiks-io/localtest/api/messages)
   all checks passed
   ```

   (KS.Fiks.IO.Client reports assembly version 5.0.0.0 for the 8.0.2 package.)

2. **App-lib's settings validation today** (`applib-validate`):

   ```text
   ApiHost http://local.altinn.cloud:8000: refused: FiksIOSettings.ApiHost must use HTTPS on port 443.
   ApiHost https://local.altinn.cloud:8443: refused: FiksIOSettings.ApiHost must use HTTPS on port 443.
   ApiHost https://local.altinn.cloud: accepted
   ```

3. **App-lib's own `FiksIOClient`, unchanged** (`applib https://localhost amqps://localhost:<port>`), from the app's DI
   registration (`AddFiksIOClient()`, the `FiksIOSettings` section), sending and subscribing as the service task and
   the subscriber do. It needed what the stack must not ask of a developer: the fake's API on **127.0.0.1:443** (this VM's
   `net.ipv4.ip_unprivileged_port_start` lowered to 443 for the run and restored), the broker's TLS listener, both with a
   server certificate for `localhost` from a throwaway CA, and that CA trusted by the process (`SSL_CERT_FILE`, which
   .NET honours on Linux only):

   ```text
     ok   app-lib FiksIOClient subscribed in 1360 ms
     ok   app-lib sent no.ks.fiks.arkiv.v1.arkivering.arkivmelding.opprett as 3f122bcb-…
       got no.ks.fiks.arkiv.v1.arkivering.arkivmelding.opprett.mottatt, in reply to 3f122bcb-…, correlation f84be213-…
       got no.ks.fiks.arkiv.v1.arkivering.arkivmelding.opprett.kvittering, in reply to 3f122bcb-…, correlation f84be213-…
   all checks passed
   ```

   Without the CA: `The remote certificate is invalid because of errors in the certificate chain: PartialChain`.

So the fake speaks the protocol app-lib's unchanged client speaks, and the placement is right; what stands between it
and an unchanged app is transport policy in app-lib, below.

### 3.7 What stops an unchanged app today, and the upstream changes

| Blocker | Where | Change |
| --- | --- | --- |
| `ApiHost` must be `https` on port 443 (options validation), and `GetApiConfiguration` hard-codes `https`/443 | app-lib `Extensions/ServiceCollectionExtensions.cs`, `FiksIO/FiksIOClient.cs` | honour the scheme and port of `ApiHost` (e.g. `http://local.altinn.cloud:8000`) |
| The catalog lookup on send ignores scheme and port (the reason for app-lib's rule) | KS.Fiks.IO.Send.Client `FiksIOSender`: `new KatalogConfiguration(host: configuration?.Host)` | KS: pass `scheme` and `port` too (one line); or app-lib sends through `KS.Fiks.IO.Client.FiksIOClient.Send`, whose catalog uses the full `ApiConfiguration` (the `ks-plain` run shows it honours both) |
| AMQP always TLS with strict validation | app-lib passes no `SslOption` to `AmqpConfiguration` | `amqp://` in `AmqpHost` means `SslOption { Enabled = false }`, `amqps://` (and no scheme) TLS as today |
| Default hosts and the "acknowledge unreadable messages" rule follow `IsProduction()` | `FiksIOClient`, `FiksArkivSubscriber` | not a blocker with explicit settings; goal 4 would make both explicit |

None of them touches production behaviour: production keeps `https` hosts and `amqps`. The alternative that needs no
upstream change, a per-installation CA trusted by the app and the front door on 443, is the MITM path the fakes README
rejected (machine-wide trust on macOS and Windows, a fixed privileged port against goal 5).

### 3.8 Wiring in both runners

The manifest entry, described rather than added (the image is not published, and the non-HTTP published port needs
runner code in both runners first, so the golden and parity tests would not stay green):

```json
"groups": [ …, { "name": "fiks", "containers": ["fiks-io"] } ],
"fiks-io-broker": {
  "registry": "docker.io/library/rabbitmq",
  "tag": "4.4.2-alpine@sha256:7238c0fb55d0f18f338b675113e8d09222a2bf9749cd3bccc74e88a8fae99151",
  "port": 5672, "health": "tcp",
  "amqp": { "published": true },
  "files": { "/etc/rabbitmq/rabbitmq.conf": "fiks-io/rabbitmq.conf", "/etc/rabbitmq/enabled_plugins": "fiks-io/enabled_plugins" }
},
"fiks-io": {
  "registry": "ghcr.io/ivarne-agent/localtest-research/localtest-fiks-io", "tag": "sha-<commit>",
  "envs": { "FiksIO__Amqp__Host": "fiks-io-broker" },
  "files": { "/etc/fiks-io": "fiks-io" },
  "dependsOn": ["fiks-io-broker"]
}
```

`amqp.published` is new: like `otlpReceiver.published` (task 54), studioctl publishes the port on a **free loopback
port** at `env up`, records it in the state file and shows it in `env status`; Aspire gives the endpoint no port and
lets Aspire allocate it. Nothing on the developer's machine is fixed (goal 5). The broker's HTTP auth backend calls
`http://fiks-io:8080`, the fake's alias, and the fake logs in with the broker's internal user, so the cycle is only at
run time and `dependsOn` stays one-way.

What the runner would give a Fiks app (with the upstream change), from the app's `localtest.fakes.json` because apps
name their own sections (the fakes README's mechanism (a)), with these defaults for the default section names:

| Setting | Process app | Container app |
| --- | --- | --- |
| `FiksIOSettings:ApiHost` | `{origin}` (the front door's `/fiks-io/` route) | the same |
| `FiksIOSettings:AmqpHost` | `amqp://127.0.0.1:<published port>` | `amqp://fiks-io-broker:5672` |
| `FiksIOSettings:AccountId`, `IntegrationId`, `IntegrationPassword`, `AccountPrivateKeyBase64` | the client account of `accounts.json` and its test key (public test material, like `localtest/certs`) | the same |
| `FiksArkivSettings:Recipient:FiksAccount` | the archive account | the same |
| Maskinporten | app-lib's provisioned local client (the stack's fake issues `ks:fiks`); an app's own section needs its settings | the same |

One golden case per runner. A per-app account (an id derived from org and app, its key generated by the runner and
its certificate registered with the fake) instead of one shared client account is the next step if two Fiks apps run
at once: on one account they would consume each other's replies (harmless today only because the reply address is the
shared workflow engine's).

### 3.9 What tests would assert

- The arkivmelding the app generated (`GET /fiks-io/localtest/api/messages`: the decrypted `arkivmelding.xml` and the
  attachments, by name and size), its message type, recipient and `klientKorrelasjonsId`.
- The process: `receipt` → the task completes and the confirmation record (the kvittering) and the archive record are
  stored as the configured data types; `error` → the error action (`reject` by default) and the gateway's branch;
  `received` or `none` → the task waits (a reply-timeout test needs the timeout shortened, which app-lib does not
  offer as a setting).

## 4. Decisions for the owner

1. **eFormidling as a front-door route** at the proxy's path (recommended), merged after the Nets fake.
2. **Fiks IO as an optional group `fiks`** of two containers (the stock RabbitMQ image and the fake), recommended; or
   stop at "test up to the service task" as the fakes README proposed for class 6, given one disabled use.
3. **Upstream**: which to open: the app-contract change for local eFormidling (2.11 #1, the one that unlocks the
   eFormidling fake), the app-lib Fiks transport change and the KS one-liner (3.7), environment values by an explicit
   setting (2.11 #2, task 22's theme).
4. **The new manifest key** for a non-HTTP port on a free loopback port (`amqp.published`, or a general
   `published: [<port>]` with a runner-provided address per port), needed by the `fiks` group.
5. **Test syntax**: the eFormidling and Fiks outcomes as `fake` steps of the generic fakes (a service per fake) or
   steps of their own (`eformidling`, `fiksArkiv`).

## 5. Not verified

- Nothing ran on the stack (no `env up`; no lock taken). The eFormidling chain through the platform proxy, the front
  door and minimal mode's proxy emulation is read from the code, not run; nor was the fake compiled into the real front
  door image (only a scratch copy of its project, published with `dotnet publish`).
- No app's service task ran on the workflow engine, for either fake: the harnesses call app-lib's clients directly.
  App-lib's `FiksArkivServiceTask` reading the fake's `kvittering` into the receipt data element is untested; the fake
  serialises KS's own `ArkivmeldingKvittering` type with `XmlSerializer`, the type the task deserialises, but that
  round trip was not run.
- The fake's `arkivmelding-kvittering.xml` and `feilmelding.xml` were not validated against KS's XSDs.
- App-lib 8 (v8 apps) with the eFormidling fake: not run; the four calls are the same, its headers were not checked.
- The integrasjonspunkt image was inspected in the registry, not run; efm-mocks was read, not run.
- The Fiks fake with the app-lib TLS variant ran on Linux only (`SSL_CERT_FILE`); macOS and Windows would need the CA in
  the OS store.
- Aspire: nothing run or written for either fake.
