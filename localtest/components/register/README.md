# register

Production Altinn Register (`vendor/`, see `UPSTREAM.md`) running on an in-memory register seeded from
`testdata/testData.json` plus the `testData.json` of registered apps. Production Profile is its own component ([`../profile/`](../profile/README.md)), which reads the test
data through this component's localtest API (`test-users`, `organizations` and the KRR stand-in).

| Path | What |
| --- | --- |
| `vendor/` | Unmodified upstream copy except `#if LOCALTEST` blocks (`git diff` against the baseline commit shows them all); syncing is described in `vendor/UPSTREAM.md` |
| `localtest.build.props` / `.targets` | MSBuild overrides selected by `DirectoryBuildPropsPath` / `DirectoryBuildTargetsPath`: define `LOCALTEST`, link the fakes project |
| `fakes/Altinn.Register.Localtest/` | In-memory `IPartyPersistence`, `IPartyExternalRolePersistence` over a swappable `RegisterStore` snapshot (`RegisterStoreProvider`), test-data merging, static role definitions, rate limiter, signing keys from the shared test certificate, the localtest-only controllers, DI composition |
| `testdata/testData.json` | Seed: the old localtest's built-in users with valid synthetic identifiers (see [`testdata/README.md`](testdata/README.md) for the conversion, the old→new identifier mapping and what v3 added). The format, shared with apps' `testData.json`, is documented in [`../../testdata/`](../../testdata/README.md) with its JSON Schema (v3) |
| `smoke-test.sh` | Curl checks against a running register, with a stub app for registration: the seed, the party list, the system users with their access packages, the KRR stand-in, the refusal of test data with errors (18 checks; the Profile checks are in `../profile/smoke-test.sh`) |
| `Dockerfile` | Mirrors the upstream `vendor/Dockerfile` (same pinned Alpine images, build and publish, tzdata, non-root `dotnet` user); each difference is marked `localtest:` |

Directive sites in `vendor/`: one, in `RegisterHost.cs` (`AddLocaltestRegister(builder)` after the production
persistence block). Everything else is replaced through DI or switched off by configuration
(`Altinn:IsTest=true` skips MassTransit, jobs, leases and CCR federation; `Altinn:register:ApiSource:Default=DB`
makes the v1 endpoints answer from persistence). These defaults are added inside `RegisterHost`, after `AltinnHost`
has read its own settings, so ServiceDefaults runs in environment `UNKNOWN` (not `LOCAL`) with the descriptor's
`IsTest` off. That is intended: `LOCAL` would get platform tokens from the remote test token generator instead of
signing them with the shared certificate. A setting ServiceDefaults must see has to come from the environment.

Service discovery (task 25) needs no site: the Register registers it natively through `AltinnServiceDefaults`
(`AddServiceDiscovery()` with the factory clients' defaults), so a name resolves from `services__<name>__http__0`
([`../../CONVENTIONS.md`](../../CONVENTIONS.md#service-discovery)). It listens on 5020 in the stack, with no host port.
`AddLocaltestRegister` removes ServiceDefaults' pass-through provider
(`LocaltestServiceDiscovery.AddLocaltestServiceEndpointProviders`, `fakes/Altinn.Register.Localtest/ServiceDiscovery/`, a
copy of `../shared/fakes/`; ServiceDefaults has no setting for it), and the manifest names the PDP
`http://authorization/authorization/api/v1/`; the OpenID metadata stays on the public origin.

## Endpoints added by the fakes

Localtest-only (anonymous), under `register/api/localtest/`:

| Endpoint | What |
| --- | --- |
| `GET test-users` | Every user: ids, `ssn` (`""` for self-identified), `displayName`, `userUuid`, `partyType`, `profile` (`language`, `preSelectedPartyId`, `doNotPromptForParty`, `userType`, `userTypeName`), `customClaims`, `selfRoleCodes`, `parties` and `actingFor` (below), `reserved` (the test data's KRR reservation, default false) |
| `GET organizations` | Every organisation (what the Profile component seeds organisations' official notification addresses from) with `parentPartyId`, `unitType` (a missing `unitType` in a testData.json becomes `AS`, `BEDR` for sub-units, a documented tolerance: the production Register always has one and Access Management's import rejects an organisation without it) and `notificationAddresses` (`{ email, mobileNumber }`, one of them set, as in the test data) |
| `GET system-users` | Every loaded system user (task 69): `id` (its party UUID), `partyId`, `systemId`, `systemName`, `orgNumber`, the owner's `ownerPartyId` and `ownerPartyUuid`, and `accessPackages` as in the test data (what Access Management's refresh assigns from the owner to the system user). A system user whose organisation is unknown is an error in the file, so never loaded |
| `GET apps` | Registered apps and their test-data status (`TestData`, `NoTestData`), the mode (`source`: `apps` or `seed+apps`), users and parties |
| `PUT apps/{org}/{app}` with the app's `testData.json` as the body (empty body: no test data) | Register an app with the posted test data (replaces earlier data) and rebuild. Test data with errors is refused with `422` problem details listing every error (`app`, `errors`, `docs`; [below](#app-test-data)), a body that is not test data with `400` in the same shape; either way nothing changes |
| `DELETE apps/{org}/{app}` | Unregister and rebuild |
| `POST apps/refresh` | Re-read the seed and rebuild with the posted app data; an edited seed with errors is refused (`422` with `errors`) and the current one kept |
| `POST krr/rest/v2/personer` | The KRR stand-in for Correspondence and Profile (below) |

Per user in `test-users`:

- `parties`: the parties the user holds something for directly. The **own party comes first** (`orgNumber` null,
  `roleCodes` = the codes on oneself, such as `regna`, `priv`, `seln`), then other parties with `roles`
  (CCR identifiers such as `daglig-leder`), `roleCodes` (Altinn codes verbatim as in the seed: `DAGL`, `REGNA`,
  `A0239`, ...; a CCR identifier given in the seed shows up as its code), `accessPackages` and `unitType`. Derived
  sub-units are not listed here.
- `actingFor`: everything the user may act for, as the old `authorization/partylist` defined it: self, the parties
  above, then the sub-units of those organisations (`parentPartyId` set, empty role lists when the roles are only held
  for the main unit). Each entry has `partyType` (`person`, `organization`, `self-identified`), `orgNumber`/`ssn`,
  `unitType`.

`/profile` is routed to the Profile component;
production Profile serves those routes with its own semantics (see [`../profile/README.md`](../profile/README.md)).

## KRR stand-in

`POST register/api/localtest/krr/rest/v2/personer` (`LocaltestKrrController`, anonymous) answers in the shape of the contact
and reservation register (`kontaktregisteret.no`) for Altinn Correspondence's production client, which checks every person
recipient against it and fails without an answer (`GeneralSettings:ContactReservationRegistryBaseUrl` points here), and for
the Profile component's KRR change log, which turns its answer for every test person into the change log production
Profile's KRR sync reads (so Profile's `email`, `phoneNumber` and `isReserved` come from here). Body
`{ "personidentifikatorer": [...] }`; answer `{ "personer": [{ personidentifikator, reservasjon, status: "AKTIV",
varslingsstatus, kontaktinformasjon: { epostadresse, mobiltelefonnummer } }] }`, one entry per seeded person with the test
data's e-mail and number as stored. `reservasjon` is `"JA"` (and `varslingsstatus` `"KAN_IKKE_VARSLES"`) for a person with
`reserved: true` (Rik Forelder, 1003, in the seed), `"NEI"` (`"KAN_VARSLES"`) otherwise, which Profile's `isReserved`
becomes through its KRR sync; national identity numbers not in the test data get no entry, which the client reads as not reserved. Production KRR
wants a raw Maskinporten token with `krr:global/kontaktinformasjon.read`; nothing checks it here.

## Telemetry (task 53)

The stack's rule: traces, metrics and logs over OTLP exactly when `OTEL_EXPORTER_OTLP_ENDPOINT` is set, with
`OTEL_EXPORTER_OTLP_PROTOCOL` and `OTEL_SERVICE_NAME`; nothing otherwise. Production code already follows the first
half: `AltinnHost.CreateWebApplicationBuilder("register", ...)` runs `AddAltinnServiceDefaults`, which sets up logs,
metrics (runtime, ASP.NET Core, Kestrel, HttpClient) and traces (ASP.NET Core without health paths, HttpClient,
tail sampling), Register's own source and meter and adds the OTLP exporter for each signal when the variable is set (Application Insights only
without it, and only with a connection string, which localtest never has). Its resource detector sets
`service.name` `register` after the SDK's environment detector, so `OTEL_SERVICE_NAME` and `OTEL_RESOURCE_ATTRIBUTES` are
ignored and `service.instance.id` is the container's host name. Both runtimes set `OTEL_SERVICE_NAME` to that same
name (the manifest name), so localtest adds nothing and no vendored file changes (task 61). `AddLocaltestOtlp` is not an option:
`UseOtlpExporter()` throws next to ServiceDefaults' own exporters.

Verified (2026-10-28, task 61, a local image, `env up -r localtest-v2 --with monitoring`): `smoke-test.sh` 15 `ok` with its OTLP check;
under `service.name` `register` and `service.instance.id` the container's host name, 100 spans, 345 metric series, 23 log records in VictoriaTraces,
VictoriaMetrics and VictoriaLogs.

## Verified (schema v3)

2026-10-21, on main 902ddfc with this branch on top, `studioctl env up -r localtest-v2 --dev register` (the other
components from the pinned `sha-3c9b03f` images; Notifications unchanged): `smoke-test.sh` 27 of 27; Notifications'
smoke test 64 of 64 with person, reserved-person and organisation recipients resolved here; the platform regression 44 of
44. Details in [`../../testdata/README.md`](../../testdata/README.md#verified).

## App test data

The app runner (`../../run-app.sh`) registers an app with `PUT register/api/localtest/apps/{org}/{app}` and the app's
`App/wwwroot/testData.json` as the body, as is (an empty body registers an app without test data). The register
fetches nothing from apps. On every registration, unregistration and refresh it builds a new `RegisterStore` from the
built-in seed and the posted data, which replaces the current one atomically. Merge rule, as the old localtest: if
every registered app posted test data, only the apps' users exist; otherwise the apps' users are added to the seed.
Either way every service owner in the CDN's organisation list is an organisation, because an app acting as its service
owner (service tasks, the PDF generator) looks its own organisation up: the seed's definition when the seed has its
number (Digdir, 500006), otherwise one whose party id is the organisation number, unit type `ORGL`, and never one whose
organisation number or party id the test data already uses (`TestData/ServiceOwners.cs`). The list is downloaded at
start without holding it up, retried every minute until it arrives (Digdir alone until then, and offline), and the
register is rebuilt with it once.
**Errors refuse the registration** (task 77; the owner, 2026-12-27: "Errors in testData.json should make the app
registration fail and the app should stop with an obvious error"). Before anything changes, the posted file is checked
by `TestData/TestDataValidator.cs` (shared with minimal mode's front door) against itself, the seed, the service
owners and the other registered apps' files, and by `RegisterStoreProvider` against every identifier this Register has
served since it started. Test data with errors is answered with `422` problem details listing every error (the entry
by user id, party id and number, what is wrong, what to do), logged as an error, and the Register keeps its previous
data. The cases and the tolerances: [`../../testdata/README.md`](../../testdata/README.md#errors-and-tolerances). The
seed passes the same rules; a seed with errors stops the Register at start, and an edited one is refused at refresh.

Why the identifiers: Access Management imports the Register's parties into its own database and keeps them (its
entity table has a unique index on party id, user id, user name, organisation number, national identity number and
e-mail). An app that gives one of the seed's identifiers (or a service owner's, or one an earlier app had) another
party makes its import refuse the whole batch, and the app's users get no roles: the 403 of task 76. So such an entry
is refused here, with the party id and UUID to use. An app's entry for a seed party (the same identifiers and UUID)
with other field values is fine: in the seed+apps mode it is served in place of the seed's.
A file that copies a seed organisation with the seed's `partyId` and no `partyUuid` gets the same derived UUID and is
fine.

| Setting | Default | |
| --- | --- | --- |
| `Localtest:Register:TestDataPath` | `/testdata/testData.json` | Seed file |
| `Localtest:Register:ServiceOwnersUrl` | `https://altinncdn.no/orgs/altinn-orgs.json` | The service owners added as organisations; empty: Digdir alone (no download) |

## Self-identified users

A person without `ssn` is a self-identified user as ID-porten registers them today: identified by `email`, no
username, type `idporten-email`, external URN `urn:altinn:person:idporten-email:<email>`, display name = the e-mail
(what `register.get_or_create_email_user` does in production). The v1 party `name` is therefore the e-mail (or
`epost:<email>` when the lookup includes the self-identified fields, as production's mapper does); apps show that.
Legacy username users are not modelled; a person without `ssn` and without `email` is an error in the file.

Run locally without Docker:

```sh
export DirectoryBuildPropsPath=$PWD/localtest.build.props DirectoryBuildTargetsPath=$PWD/localtest.build.targets
ASPNETCORE_ENVIRONMENT=Development ASPNETCORE_URLS=http://127.0.0.1:5020 \
  AccessTokenSettings__AccessTokenSigningCertificateFullPath=$PWD/../../certs/localtest-accesstoken.pfx \
  Localtest__Register__TestDataPath=$PWD/testdata/testData.json \
  dotnet run --no-launch-profile --project vendor/src/apps/Altinn.Register/src/Altinn.Register
./smoke-test.sh http://127.0.0.1:5020
# InternalOrPlatformAccess: either a platform access token signed with ../../certs/localtest-accesstoken.pfx
# (set AccessTokenSettings__AccessTokenSigningCertificateFullPath on the register too), or a bearer token with the
# scope altinn:register/partylookup.admin, e.g. from the localtest app's /Home/GetTestOrgToken?scopes=...
curl -H "Authorization: Bearer $TOKEN" -H Content-Type:application/json \
  -X POST 'http://127.0.0.1:5020/register/api/v1/parties/partylist?fetchSubUnits=true' -d '[500000]'
```
