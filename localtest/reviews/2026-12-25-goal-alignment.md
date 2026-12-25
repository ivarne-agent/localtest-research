# Misalignments with the goals (2026-12-25)

A review of the repository at `3eeddd67` against the owner's two goals, quoted as given on 2026-12-25:

1. "Building a good environment for localt testing that uses the real services in a way that eventually can lead to
   running the exact same containers as production with different config"
2. "Another goal is to have studio-ctl and aspire as equivalent options for apps to run their infrastructure locally"

The end state goal 1 implies: every platform service runs upstream's published production image, unmodified, and
everything local is configuration (environment, mounted files, seed data) plus neighbouring emulators for what lies
outside Altinn's platform. Today every component is a vendored copy compiled with `LOCALTEST`.

**How this was made.** Four reviewers read the repository in slices (the altinn-auth group and Register; Storage,
Events, Profile, Notifications, Receipt and Correspondence; the front door, minimal mode and the UI components;
strategy, process and the two runners). Nothing was built or run. Each finding below says how far it was checked:

- **checked**: the claim's evidence was read again in the code or the registry when this file was written.
- **reviewer**: one reviewer's reading, with its evidence, not read again.
- **inferred**: a conclusion nobody read or ran; it needs an experiment before anyone acts on it.

Severity: **blocks** (the goal cannot be reached while it stands), **slows**, **cosmetic**. "Tracked" says whether
`TODO.md` or `localtest/upstreaming/` already holds it.

## The short version

Numbers on 2026-12-25 (checked): 75 directive sites in `vendor/`, 14,313 lines of C# under the components' `fakes/`,
7 patches, 14,567 of 16,096 tracked files vendored; 19 of the manifest's 21 research images are built here, and no
platform team's published image runs in the stack. Seven of 119 upstreaming items are done after two months.

Six things account for most of the distance:

1. **The topology is not production's** (plain http, one origin, no `platform.` or `<org>.apps.` hosts). Around 30
   code sites and about 10 planned upstream requests exist only to cope with that (M5, M6).
2. **Fakes are compiled into the services where an emulator beside them would do**, and upstream's own local setups
   use the emulators (M8, M9).
3. **Test data, reset, capture and inspection live inside the services**, and the plan marks them "Stays local",
   which rules out the unmodified image by design (M10, M11).
4. **Configuration that the unmodified images already accept is written in C#**, and service discovery by name is a
   requirement the stack set for itself (M12, M13).
5. **There is no ordered route or milestone** to the first service on its published image, the published images that
   exist are not used or even recorded, and the upstreaming has stalled (M1, M2, M3).
6. **The runners are behind the monorepo's app contract** and cannot reach developers: the vendored studioctl is 109
   commits behind, v9 apps now expect a platform proxy and a runtime directory, and the two runners are equivalent in
   static tests only (M4, M17, R1 to R6).

## Goal 1: direction and plan

### M1. No route, order or milestone to "upstream's image plus config" — blocks

- **Evidence (reviewer; the totals checked).** The end state is stated once, in `upstreaming/README.md:5-7`. The index
  counts items per service but orders nothing, has no dates and no milestone such as "first service on its unmodified
  image". `TODO.md` task 59: "Nothing is opened upstream until the user picks the services; the user opens the pull
  requests." Every upstream pull request of this effort was opened between 2026-10-27 and 10-30; merged since:
  altinn-storage#1174, #1175 and altinn-profile#1076; untouched since the day they were opened: altinn-storage#1173,
  #1178 and altinn-auth#4764. Directive sites removed by an upstream merge in two months: one (Storage's OTLP).
- **Closing it.** An order of services with "runs image X with manifest-only config" as the done criterion and a
  date; one service chosen as the first milestone (candidates in M2); the agent opens pull requests and the owner
  reviews, if the owner's time is the bottleneck.
- **Tracked.** The items are (task 59). The order, the milestone and the rate are not.

### M2. Published production images exist and are neither used nor recorded — blocks

- **Evidence (checked with `skopeo list-tags` on 2026-12-25).** Anonymous tag listings answer for
  `ghcr.io/altinn/altinn-auth/authentication-api` (251 tags), `authorization-api`, `access-management-api` (847),
  `resource-registry-api` (291) and `ghcr.io/altinn/altinn-profile` (44). `register-api` is not listable. The docs say
  otherwise: `upstreaming/README.md:46` ("image not published yet" for Authentication), `:160` (Authentication and the
  Resource Registry "have none localtest can pull"), `upstreaming/profile.md:135-138`. Reviewer: upstream's production
  Kubernetes manifests deploy exactly these images with `envFrom` only (altinn-auth#4760, #4774), which is a
  published configuration contract; Correspondence, Dialogporten and Arbeidsflate also publish public images.
- **Why.** The gap can be measured instead of estimated, and nobody has: no published image has been started under
  the manifest to see what fails.
- **Closing it.** One experiment task per published image: run it with environment and mounts only and record each
  failure. That turns the upstreaming lists into a measured delta. Correct the index.
- **Tracked.** No.

### M3. The vendor-and-directive approach grows instead of converging — slows

- **Evidence (reviewer; today's counts checked).** Directive sites: 13 on 10-19, 63 on 10-29, 75 on 10-30, 74 on
  12-25 at `3eeddd67`, 75 again after `b6ca9cc3`. `fakes/` grew by about 450 lines in a period that held only sync
  work. The 12-06 altinn-auth sync (`26d3b7e1`) added a local copy of code upstream had deleted (altinn-auth#5023)
  to Access Management's refresh. Pins: 10 of 15 components are more than eight weeks old; upstream commits since the
  pin: Dialogporten 194, dialogporten-frontend 157, Notifications 116, access-management-frontend 107, Events 63,
  Profile 57, Receipt 41. `docs/vendor-sync.md`: syncs are "by hand", with "no CI and no schedule".
- **Why.** Every upstream win costs a manual verify run instead of a tag bump, and an upstream refactor can turn a
  fake into a private fork of removed code.
- **Closing it.** "Sites gone" and "services on the published image" as tracked numbers; a scheduled
  `vendor-sync.py status`; no local copies of code upstream removed.
- **Tracked.** No (only the per-file site tables).

### M4. The rules every brief inherits state a different goal — slows

- **Evidence (reviewer).** `AGENTS.md`: "The goal is to find a new way to test altinn apps locally."
  `CONVENTIONS.md` states no goal. The rules in `TODO.md`'s header prefer a directive inside a vendor file over a fake
  (task 63) and say "real local behaviour goes in `fakes/`"; none says "first try configuration of the unmodified
  image" or "local-only endpoints go beside the service, not inside it".
- **Why.** Agents optimise for "runs on vendored code", which is reached, not for "runs on the published image".
- **Closing it.** Both goals verbatim at the top of `AGENTS.md` and `CONVENTIONS.md`, and an order of preference in
  the rules: configuration, then a neighbour, then an upstream change, then a directive, then a fake.
- **Tracked.** No.

## Goal 1: topology

### M5. Plain http forces production code off its production path — blocks

- **Evidence (reviewer, from three slices independently).** Sites that exist only because of http: the front door
  stripping `Secure` on app routes (`localtest/Proxy/Forwarder.cs`); the `LocaltestCookiePolicy` fake in
  Authentication and the Access Management GUI; `LocaltestSigningKeysRetriever`; the `LocaltestOidcMetadata` fakes in
  Access Management and the Resource Registry; Correspondence's `IdportenTokenValidator` and cookie sites;
  Dialogporten's `TokenIssuerCache` and `IsValidHttpsUrl` sites; the adapter's `RequireHttpsMetadata`; Arbeidsflate
  patches 0001 and 0003 (0003 turns a security fix's `secure: true` into `'auto'`); Access Management GUI patch 0001;
  app-lib's `keepAlive` (task 22); the `JwtCookieHandler` site added on 2026-12-25 (`b6ca9cc3`). Every service runs
  with `ASPNETCORE_ENVIRONMENT=Development` partly so the http allowances apply, and Development in turn selects
  other code paths (Storage's local Wolverine queues over Service Bus, developer exception pages, Swagger). About 10
  phase 1 upstream items ask teams to accept http or weaken a validation, while upstream's own local plan
  (altinn-auth#4048) targets https.
- **Closing it.** TLS in the front door with a local CA, for both runners, as the only mode; then delete the http
  items from `upstreaming/` instead of proposing them. `planned-components/aspire/https.md` keeps http as a second
  mode, which would keep every workaround.
- **Tracked.** Task 24, unapproved and Aspire first. Its effect on the upstreaming count is not recorded.

### M6. One origin without `platform.` and `<org>.apps.` hosts — blocks

- **Evidence (reviewer).** Production code builds `https://platform.{host}` and `{org}.apps.{host}` URLs. Sites that
  exist because the stack has neither host: Storage's `BuildRequestLink` (`InstancesController.cs:1553-1559`) and the
  self-link item in `Storage.Interface`; Receipt's `fakes/SelfLinksStorage.cs`; the adapter's `Settings.cs` and
  `StorageDialogportenDataMerger.cs` sites with `fakes/LocaltestLinks.cs`; Events' `SubscriptionController` and
  `OutboundService` sites with `fakes/Sources/LocaltestAppSources.cs`, a hard-coded list of platform prefixes needed
  because the apps' domain equals the platform host.
- **Closing it.** `platform.local.altinn.cloud` and `<org>.apps.local.altinn.cloud` as hosts on the front door and in
  the manifest's `public` section; `Hostname` and `AppsDomain` are then plain configuration. Inferred: wildcard DNS for
  `*.apps.local.altinn.cloud` and what the released app frontend accepts as a host; both need a check.
- **Tracked.** No.

### M7. The stack reuses the old localtest's host name, so apps take the old emulator's branches — blocks

- **Evidence (reviewer; the platform access token part corrected here).** app-lib's `IsLocaltestPlatform()` is true
  for `local.altinn.cloud` (altinn-studio `RuntimeEnvironment.cs:22-36`) and changes behaviour at about nine call
  sites: tokens read without validation, the `/Home/GetTestOrgToken` short-cut in `MaskinportenClient`, the
  Maskinporten start-up and provisioning checks. The token case the TODO recorded (altinn-studio#22165) is gone since
  altinn-studio#22656 removed the token code from v9 (see M17); the other branches remain.
- **Why.** The app under test runs a non-production path, chosen by a host name, against production services.
- **Closing it.** An explicit setting the runners set and app-lib honours (near task 22), or a host name for this
  stack that the old branches do not match.
- **Tracked.** Partly (tasks 22 and 67). The host-name switch as such is not.

## Goal 1: what is compiled into the services

### M8. In-process fakes where an emulator beside the service would be configuration — blocks

- **Evidence.**
  - Blob storage (checked): upstream Storage has an Azurite path (`BlobRepository.cs:510,549` branch on
    `devstoreaccount1`; `appsettings.json:12-14,48` point at Azurite), and Correspondence's fake sets
    `UseDevelopmentStorage=true` and then replaces the repository anyway
    (`components/correspondence/fakes/LocaltestCorrespondence.cs:54`). The stack uses `FileBlobRepository` and a
    file store. `upstreaming/storage.md:116-119`: "prefers no extra container", "I could not confirm that the Azurite
    path works": it was not tried.
  - Policy stores (reviewer): three hand-written file stores in Authorization, Access Management and the Resource
    Registry replace Azure Blob although upstream's defaults point at Azurite; `reviews/access-management.md:26` says
    Azurite is "ruled out by the project" and no reason is recorded anywhere. The plan asks three teams for a "file
    policy store local mode".
  - Messaging (reviewer): Notifications' Email and SMS hosts and providers are replaced in process; the emulator
    route was rejected because nothing would capture the messages, and upstream has since merged a Service Bus
    emulator setup with ACS and LinkMobility mocks and a control panel (altinn-notifications#1963, #1977, #1990). The
    Dialogporten adapter gets its messages through a localtest-only endpoint, and the plan asks upstream for a
    Development-only endpoint in a production service.
  - Signing keys (reviewer): `LocaltestPublicSigningKeyProvider` is copied into Storage, Events, Profile and
    Notifications; upstream's Events setup uses a Key Vault emulator with no code change.
  - File scan is a stub that answers Clean at once.
- **Why.** These are production paths an app exercises (blob I/O, queues, delivery, key lookup); none runs locally,
  and the proposed upstream "local modes" would put a non-production branch into the production image, which meets
  "same image" in letter only.
- **Closing it.** Azurite, the Service Bus emulator and a Key Vault emulator as neighbours (optional groups where
  memory needs it), with the existing settings as configuration. Inferred and to be measured first: the Service Bus
  emulator's memory on an 8 GB machine, Azurite's support for the blob versioning the policy stores use, per-org
  container creation.
- **Tracked.** Each fake has a phase 2 item; the "no extra container" stance and revisiting the rejections are not.

### M9. Events: upstream made Service Bus mandatory; the next sync breaks the in-process model — blocks

- **Evidence (reviewer).** The pin is `1a4a80c4` (2026-10-19), 63 commits behind. altinn-events#1216 (merged
  2026-12-13) always configures the Service Bus transport and fails at start without a connection string; the four
  `EventsQueueClient` directive sites target code that #1153 and #1216 removed or reshaped. Locally webhooks are
  delivered by the API's own handlers; `Events.Functions`, which delivers in production, is not vendored.
  `upstreaming/events.md` still describes the earlier design and calls altinn-events#1149 open (closed 2026-12-02;
  #1218 succeeds it and runs Events with no code change on emulators).
- **Closing it.** Sync Events onto the Service Bus emulator, and drop the publisher swap, the forced flags and the
  queue sites.
- **Tracked.** No.

### M10. Local-only API inside the services, accepted as permanent — blocks

- **Evidence (reviewer).** App provisioning calls endpoints compiled into the services (`localtest/README.md:83-90`):
  `PUT register/api/localtest/apps/...`, `POST accessmanagement/api/localtest/refresh`,
  `POST dialogporten/api/v1/localtest/sync`, Profile's `api/localtest/sync`. "Stays local" in `upstreaming/` keeps
  them, with Events' webhook capture, inspection stream and truncate-on-start, Notifications' inbox and capture,
  Profile's seed and sync jobs, Correspondence's inspection API, Authorization's `LocaltestDecisionController` and
  the Resource Registry's embedded seed. Events and Notifications create a `localtest` schema inside the production
  database. `upstreaming/README.md:6-7` states the end state as images that run "unchanged".
- **Why.** While the front door's provisioning and the smoke tests depend on these, those images cannot be
  upstream's.
- **Closing it.** Each has a home outside the service: the runner can reset (it already runs `psql` for the
  passwords); inspection can read Postgres from the front door; webhook capture belongs to the egress proxy of
  task 46 or a sink container; the Resource Registry seed and Profile's seed can go through public APIs as
  provisioning steps (the front door already pushes app policies that way); the decision helper can live in the front
  door, which serves the same route in minimal mode.
- **Tracked.** As "Stays local", which is the opposite of planned.

### M11. Register is an in-memory reimplementation and the stack's test-data hub — blocks

- **Evidence (checked: 2,462 lines of C# under `components/register/fakes`, `Altinn:IsTest=true` at
  `LocaltestRegisterExtensions.cs:35`; the rest reviewer).** The fake replaces all of Register's Postgres persistence
  with in-memory stores, writes throw, MassTransit and imports are off through the test switch. Its local API is a
  hard dependency of the front door (the ID-porten picker, Home links, provisioning), Access Management's refresh,
  Correspondence's KRR client and Profile. Its change-stream ids restart on every rebuild, which keeps Access
  Management's production `RegisterSync` off. Upstream is 12 commits past the pin, including a CVE fix;
  `upstreaming/register.md:12` says it "has not moved since". The move into altinn-auth (altinn-auth#4056) is open and
  the bake target there is a stub.
- **Why.** Every party lookup by apps, the PDP and Authentication runs hand-written LINQ, not production SQL.
- **Closing it.** Move the test-data hub out to a localtest-owned neighbour (the front door already serves the same
  routes in minimal mode); run Register on Postgres with its own migrations and a seed job. Inferred: that a seed job
  can write Register's schema or use its upsert path without an upstream seed format.
- **Tracked.** Partly (phase 2 items). Moving the hub out is not.

### M12. Configuration the unmodified images accept is written in C# — slows

- **Evidence (reviewer).** Each `AddLocaltest…Configuration` sets ordinary keys the image reads from the environment:
  about 50 in Authentication (`LocaltestAuthenticationExtensions.cs:61-115`), about 30 in Access Management,
  feature flags copied by hand from upstream's production `environment.env` in Authorization, cache lifetimes,
  endpoints and Wolverine settings in Storage, Events and Notifications. The manifest instead carries
  `Localtest__<Svc>__PlatformEndpoint`, which only the fakes read. `upstreaming/` says these move "with a published
  image"; nothing requires that order.
- **Why.** The manifest is to become the configuration contract; today it is a vocabulary of the fakes, and a
  developer cannot see in it how the stack differs from production.
- **Closing it.** Move every such key into the manifest's `envs` now; keep the hooks for DI swaps only.
- **Tracked.** No.

### M13. Service discovery by name is a requirement the stack set for itself — slows

- **Evidence (reviewer, from three slices).** A `#if LOCALTEST` site after `CreateBuilder` and a copied
  `fakes/ServiceDiscovery/` in 13 hosts; `LocaltestPrefixRouting` re-implements the front door's route table inside
  Dialogporten and Correspondence; `upstreaming/README.md:94-103` asks nine teams for `AddServiceDiscovery()`. The
  reason given is "how Aspire does it" and a clearer error when a group is off (`CONVENTIONS.md`, "Service
  discovery"). The unmodified images take full URLs from configuration, and the Arbeidsflate BFF already runs that way
  (`PLATFORM_BASEURL=http://localtest:8080`).
- **Closing it.** `host:port` URLs, or the front door's address as production's APIM, in the manifest; drop the sites,
  the fakes and the nine upstream items. A stopped group then answers with a connection error.
- **Tracked.** As an upstream request, never as removable.

### M14. Database bootstrap and init differ from production's mechanism — slows, with one bug

- **Evidence.**
  - Checked: `components/access-management/postgres-init/45-access-management.sh:24` runs
    `ALTER ROLE platform_authorization WITH SUPERUSER`. The Resource Registry uses the same role as its application
    role (`40-resource-registry.sh:3-4`), so a missing grant in one of its migrations passes locally. Untracked.
  - Reviewer: Access Management runs `Init()` and the refresh on every start through a `Program.cs` site, where
    production runs the same image as a job with `RunInitOnly=true`; the plan asks upstream for an "init, then serve"
    mode instead of giving the runners one-shot containers.
  - Checked: Authentication runs with `PostgreSQLSettings:EnableDBConnection=false`
    (`LocaltestAuthenticationExtensions.cs:96`). Reviewer: seven OIDC repositories are in-memory copies, while the
    production Npgsql repositories for system users, system register and self-identified credentials stay registered
    without a database, and the health checks that would report it are removed. Not in the README's known gaps;
    whether those flows fail at run time was not tried.
  - Reviewer: the custom Postgres image bakes nine init scripts that run only on an empty volume (a new component
    needs a reset); the custom Redis image exists only to set a command the manifest cannot express; the roles mirror
    upstream's `postgres_init.sql` by hand.
- **Closing it.** One-shot containers in the manifest and both runners; Authentication on Postgres with its own
  migrations and a SQL seed; the stock `postgres` and `redis` images with mounted scripts and a `command` field; the
  runner's reconcile step creates missing roles and databases.
- **Tracked.** The superuser grant for Access Management only (its review); the rest is not.

### M15. The UI components and Dialogporten are rebuilt although upstream publishes images — slows

- **Evidence (reviewer).** Arbeidsflate (4 patches) and the Access Management GUI (3 patches) are built from source;
  `components/arbeidsflate/vendor/UPSTREAM.md:70`: "Nothing is proposed upstream (decided 2026-10-21)". Their
  local-detection rules key on `location.protocol === 'http:'`, so they stop matching under https (M5) and are not in
  a shape to propose. Dialogporten runs in `Development` with its in-process bus; the adapter has no public image.
- **Closing it.** Under https, patches 0001 and 0003 and the GUI's `RequireHttpsMetadata` go; the cookie domain, the
  links and the CSP source need runtime settings upstream; the `/api/` split moves to the front door.
- **Tracked.** As items; the coupling to https is not.

### M16. Images and fakes around the services — slows

- **pdf3 and the workflow engine on a moving tag (checked: `"tag": "tt02"` in the manifest, no digest).** Reviewer:
  the deploy workflows move the tag on every tt02 deploy, so it is tt02's build, not production's, and recorded runs
  cannot be reproduced; `PDF3_ENVIRONMENT=localtest` makes the worker serve `/pdf` itself, where production's proxy
  does, so the proxy image never runs; the workflow engine connects as the Postgres superuser with a fixed password.
  Close by pinning digests in `bump-tag.sh` and running proxy and worker as production does. Untracked.
- **The fake Maskinporten verifies nothing (checked: `localtest/Maskinporten/MaskinportenApi.cs:113`, "the header
  and signature are not read, so an unsigned assertion passes").** A wrong key, `kid` or audience in an app's setup
  passes locally and fails in production, although the runners know the local client's public key. Close by
  verifying against the clients the runners register; altinn-auth#4052 (Mockporten) is the external candidate.
  Untracked.
- **The front door has no end-state document (reviewer).** Nothing classifies its features as production's
  equivalent (APIM, ingress, the platform proxy) or as local tooling that touches no request. Today the app-route
  `Secure` strip and the GraphQL rewrite change requests between real parties. Untracked.
- **The test-tool mock at the root `/api/GetPlatformAccessToken` (task 66)** waits on altinn-auth#4764. Tracked.

## Goal 1: apps and the platform contract

### M17. Production's app contract moved in December; the stack runs the old one — blocks

- **Evidence (checked: `git grep` for the token code on altinn-studio `origin/main` `c4e645bea2` finds nothing;
  `src/Runtime/platform-proxy` exists; the rest reviewer).** altinn-studio#22656 (2026-12-18) removed the platform
  access token and subscription key from v9 apps; production's platform proxy adds them. altinn-studio#22365 and
  #22373 make v9 apps read their configuration from a runtime directory in a deploy and a local run; the vendored
  studioctl has none. The stack's Register and Profile require the token, and nothing in the stack adds it: every v9
  app built from main gets 403 on `register/.../partylist` and `profile/.../users`. The only app sample here is
  app-lib 8.
- **Closing it.** Task 71 (in progress on 2026-12-25): the real platform proxy's Go code as a component. Then the
  runtime-directory contract in both runners, which needs the studioctl re-baseline (R3).
- **Tracked.** Task 71 since today; the runtime directory is not.

### M18. Minimal mode rebuilds the old localtest's emulations — slows

- **Evidence (checked: 3,518 lines of C# under `localtest/localtest/Emulation/`; the PDP's summary reads "`Permit`
  for every request", `Authorization/AuthorizationEmulation.cs:103`).** Reviewer: it emulates Register, Profile,
  Authentication, Access Management, Events, Notifications and the Resource Registry, and replaces pdf3 by a static
  PDF although the real image is in the manifest. The old localtest evaluated app policies; this permits everything,
  so it catches fewer policy errors than what it replaces. No test compares the emulation with the real services
  beyond six Register reads, and new features keep landing in it (task 69).
- **Why.** "Uses the real services" is the goal's first clause; a test in minimal mode proves the app's own logic,
  Storage and the workflow engine, and nothing about authorization, DTO shapes, tokens or PDF content.
- **Closing it.** Decide whether minimal is a product or a stopgap. If it stays: fewer real containers before
  emulations (real PDP and pdf3 first), no new features, and the same requests run against both as a contract test.
- **Tracked.** The plan is (`planned-components/minimal-emulation/`); the tension is not.

## Goal 1: a good environment for the developer

### M19. Differences from production a developer cannot see — slows

- **Evidence (checked: `components/events/fakes/LocaltestEventsOptions.cs:12,15`, `Delivery = LocalOnly`,
  `ResetOnStart = true`; the rest reviewer).** Webhooks to external endpoints get a synthetic 200 and are recorded as
  delivered: a subscription to an outside URL "works" and nothing arrives. Events wipes events and subscriptions on
  every container start while Storage keeps its instances. File scan is always Clean. Notifications always end
  Delivered. One certificate validates every issuer's platform access token. Access Management's outbox is off, so
  delegations send no notification although Notifications runs. PDP caches are one minute. Every service runs in
  Development.
- **Closing it.** One "how this differs from production" page for developers, and the start page linking to it;
  Events' default to deliver or to the observed egress; the reset as an explicit runner action.
- **Tracked.** Scattered over the READMEs' tables; the webhook default and the reset mismatch are not seen as
  problems.

### M20. Failures that do not name their cause, and surprising test data — slows

- **Evidence (reviewer).** A missing platform access token is a bare 403 from Register or Profile. A registered app's
  `testData.json` replaces the built-in seed when every registered app posted data, so users 1337 and 1003 vanish;
  this is documented as a step in running the suites, not as a warning. The old localtest's StorageExplorer and
  debug pages have no replacement (task 8 is deferred).
- **Closing it.** The front door or the proxy says "platform access token missing or invalid" with a pointer; merge
  app test data with the seed or warn at registration; decide what replaces StorageExplorer before a default flip.
- **Tracked.** Partly, as follow-ups.

### M21. Never compared with the old localtest; platforms untested; no developer documentation — slows

- **Evidence (reviewer).** Recorded: the default stack about 0.9 GiB over baseline, 20 to 32 s warm start, about
  3.1 GB of images for the default group. Not recorded: any number for the old localtest, a cold first run with
  pulls. Everything ran on Linux arm64 with Podman; Docker, rootless Podman, macOS and Windows are untested, and the
  amd64 images are built and never run. The developer-facing READMEs carry task numbers and dates; there is no
  "start here" page.
- **Closing it.** Old against new on one machine; one run on Docker Desktop for macOS and Windows; a one-page guide
  apart from the agents' history.
- **Tracked.** No.

## Goal 1: process

### M22. Nothing automated runs the stack — slows

- **Evidence (reviewer).** `images.yml` builds and pushes 21 images and `latest` and starts none; `manifest-parity`
  and `aspire-package` are static tests. No smoke suite, app or Cypress in CI. `docs/verify-after-sync.md` is 544
  lines for an agent on one 8 GB machine; the 2026-12-25 pinned check ran no app, Cypress or Aspire sample.
- **Closing it.** A CI job that brings up the default stack and minimal mode, runs the root, authentication,
  authorization and front-door suites and one app, under both runners (R2).
- **Tracked.** Partly ("Not yet" in `localtest/README.md`; task 13).

### M23. Effort goes to local-only surface while the goal-critical tasks wait — slows

- **Evidence (reviewer's classification).** Toward the goal and unapproved or owner-gated: 13 (the monorepo move), 22,
  24 (https), 59 (upstreaming). Adding local-only surface: 8 (inspection GUI), 45 and 46 (egress control, "large", a
  new `externalHosts` field production does not have), 66. Since 2026-10-25 the tagged commits went largely to the
  monitoring group, the OTLP viewer, the Storage query page, mockporten and access-package seeding. The old localtest
  is extended in parallel (26 commits on main since the baseline, access packages on the same day as task 69), with
  no date for a default flip.
- **Closing it.** An order in `TODO.md` by the goals; new local-only features wait until 13, 24 and the first
  milestone of M1 move; a feature freeze date for the old localtest.
- **Tracked.** No.

### M24. No exit plan that fits the monorepo — slows

- **Evidence (reviewer; file counts checked).** 14,567 of 16,096 files are vendored copies of 12 repositories. Task
  13 says "moving the stack into the monorepo"; read literally that imports them. altinn-studio#21394 (localtest-v2)
  is a draft of 29,000 lines, conflicting, without review since 2026-11-10. Images, the package feed and the forks are
  under `ivarne-agent`.
- **Closing it.** Decide that the manifest, the runners, the front door and the init scripts move, and that
  component images come from upstream or from a workflow that builds pinned upstream sources with a small overlay;
  split #21394 into reviewable slices.
- **Tracked.** No.

## Goal 2: studioctl and Aspire as equivalent options

Feature parity on 2026-12-25 (reviewer, from the Aspire package's README and the vendored studioctl):

| Capability | studioctl `-r localtest-v2` | Aspire package | Equivalent |
| --- | --- | --- | --- |
| Default platform | the old localtest unless `-r localtest-v2` | localtest-v2 only | no (R1) |
| Optional groups | `--with …`, `--without …` | `With…()`, additive only; `monitoring` ignored (its own dashboard) | partly |
| Minimal mode | `--minimal`, 5 containers with `otel-files` | `AddAltinnLocaltestMinimal()`, 4 containers | partly |
| A component built from source | `--dev-<container>` | no | no |
| Container-mode apps | `run --mode container` | no | no |
| Apps started outside the runner | discovered and registered again continuously | the AppHost's projects, once | no |
| Several apps, custom origin, provisioning, the local Maskinporten client | yes | yes | yes |
| Reset | `env reset` | a dashboard command; none in minimal mode | partly |
| Hosts entries | `env hosts add`, `env up` refuses unresolved names | not checked; the README points to studioctl | no |
| `/otlp` on the front door | forwarded to a receiver | 503 | no |
| Database passwords | an owner-only env file | on DCP's `podman create` command line (a known gap) | no |
| HTTPS | no | no (planned Aspire first) | both missing |
| Installable by a developer | built from this repository only | GitHub Packages with a token, `0.1.0-alpha` | neither |

### R1. A plain `studioctl env up` starts the old localtest; Aspire only knows the new stack — blocks

- **Evidence (checked: `studioctl/src/cli/internal/cmd/env/registry/registry.go:51-57`, "the default (localtest)
  first").** The two runners give a developer different platforms by default.
- **Closing it.** The default flip of task 13, with a date.
- **Tracked.** Task 13, unapproved.

### R2. Parity is proven statically; run-time behaviour is written twice with no shared test — slows

- **Evidence (reviewer).** The golden tests compare the container model, environment, mounts and ports. Written
  separately in Go and C#: provisioning and registration, health, password generation and reconciliation, reset, the
  port guard, CA-bundle parsing (which already differs: Go rejects a certificate .NET loads). The Aspire runtime last
  ran the smoke suites on 2026-10-22; `verify-after-sync.md` puts Aspire last, and the pinned checks since then
  skipped it.
- **Closing it.** The CI job of M22 under both runners against the same suites; shared test vectors for passwords,
  health and provisioning.
- **Tracked.** Only as "Not covered" in the package README.

### R3. Both runners implement an app contract that main has replaced — blocks for v9 apps

- **Evidence (reviewer).** The vendored studioctl baseline `35c9f5dc83` is 109 `src/cli` commits behind main, and 23
  of the 124 files changed here changed upstream too. Aspire's `Manifest/AppEnvironment.cs` is a C# copy of the
  vendored `app env`, held to its golden file; main replaced that with the runtime directory, and when studioctl is
  re-baselined the package must be rewritten to match. app-lib v9 in Development asks `studioctl app env` unless
  `STUDIOCTL_APP_RUN` is set, which Aspire sets: it works by imitating studioctl (task 22). The package's sample is a
  v8 app.
- **Closing it.** Re-baseline studioctl (estimated at one to two agent-days, after altinn-studio#21483 is rebased);
  make the app side contract-driven so Aspire writes the same runtime directory; a v9 sample; upstream task 22.
- **Tracked.** Task 22, unapproved. The contract drift and the re-baseline are not tasks.

### R4. Neither runner ships, and the package's build depends on studioctl staying in this repository — blocks

- **Evidence (checked: `aspire/Altinn.App.Aspire/src/Altinn.App.Aspire.csproj:34` embeds
  `../../../studioctl/src/cli/internal/localtestv2/manifest/manifest.json`).** It is one manifest file today, which
  is the guarantee, and it breaks when task 13 moves studioctl to the monorepo. Nothing ties a package version to a
  studioctl version. `planned-components/aspire/aspire.md:70-73` still asks whether Aspire is a supported way in;
  goal 2 answers that and is recorded nowhere.
- **Closing it.** Record goal 2; the package lives beside the manifest (the monorepo); publish to nuget.org; version
  the manifest and have both runners report it.
- **Tracked.** No.

### R5. Stack state is not interchangeable — slows

- **Evidence (reviewer).** Volumes `localtest-v2-<id>` against `altinn-localtest-<id>`, different container and
  network names, separate password files and data directories; each AppHost file gets a stack and data of its own;
  both bind port 8000; `studioctl env down` does not touch Aspire's persistent containers.
- **Closing it.** Decide what "equivalent" means. Interchangeable: one volume prefix, data directory and password
  file. Alternatives with separate state: say so in both READMEs.
- **Tracked.** Documented as by design.

### R6. Decisions made for one runner — slows

- **Evidence (reviewer).** studioctl only: the monitoring group, container mode, `--dev` builds, the egress plan's
  surfaces. Aspire first: https (task 24, studioctl "a second step"), which would split every cookie and metadata
  behaviour of M5 by runner. Accepted for Aspire only: the password exposure. Every recorded pinned check is a
  studioctl run.
- **Closing it.** A rule in `CONVENTIONS.md`: a runner feature is designed for both or declared runner-specific,
  with a row in the table above. TLS terminates in the front door image, which both runners run.
- **Tracked.** No.

## Statements in the repository that are no longer true

Found while reviewing; each is small and none is fixed by this file.

- `upstreaming/README.md:46,160` and `upstreaming/authentication.md:314-325`: Authentication's and the Resource
  Registry's images are published (M2). `upstreaming/profile.md:135-138`: Profile's is too.
- `upstreaming/notifications.md:20-26`: the mock-stack pull requests are merged, not open.
- `upstreaming/events.md`: altinn-events#1149 is closed, #1218 succeeds it; the 2027 `trace_log` partition is fixed
  upstream (altinn-events#1225); the transport items predate #1216.
- `upstreaming/register.md:12` and the "none of the 33 commits since touches the directive sites" lines in
  `authentication.md` and `authorization.md`: upstream has moved.
- `components/storage/vendor/UPSTREAM.md`: the prose says five sites, the table four.
- `docs/verify-after-sync.md` 6.2: the 13 studioctl-server upgrade tests passed on 2026-12-25.
- `TODO.md`: the bullet on app-lib sending no platform access token (rewritten by task 71), the symlinked
  `STUDIOCTL_HOME` bullet (the path was right; the 403 was the token), task 54's apps half
  (`AppSettings:UseOpenTelemetry` is gone in v9).
- `localtest/README.md`, "Status": the last full run it cites is from 2026-10-20.

## Decisions for the owner

1. **Topology.** https as the only mode, with `platform.` and `<org>.apps.` hosts, for both runners (M5, M6, R6).
   It deletes the largest group of sites and upstream requests without anyone else's review.
2. **Emulators.** Whether "no extra container" still holds against the goal (M8, M9). If not: Azurite first (it
   touches Storage, Correspondence and three policy stores), then the Service Bus emulator with a measured memory
   cost.
3. **A first service on its published image**, with a date (M1, M2). Profile and Authorization are the reviewers'
   nearest candidates; Dialogporten has public images and an upstream local mode. The experiment of M2 picks it.
4. **Where test data and local features live** (M10, M11): out of the services into the front door, the runners and
   seed jobs, or "Stays local" stays and the end state is restated.
5. **Minimal mode** (M18): product or stopgap.
6. **The runners** (R1 to R6): what "equivalent" means, where the Aspire package lives, and when studioctl is
   re-baselined and task 13 split.
7. **The rules** (M4): both goals at the top of `AGENTS.md` and `CONVENTIONS.md`, and configuration before
   directives in the rules every brief inherits.
