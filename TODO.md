# TODO

The open work on the new localtest, gathered from the "Not yet" paragraph of [`localtest/README.md`](localtest/README.md),
the components' "Known gaps", [`localtest/reviews/`](localtest/reviews/README.md) and the plan indexes under
[`planned-components/`](planned-components/). Each task is written so it can become a subagent's brief once approved.

Status values: **unapproved** (not yet discussed, or discussed and not yet released to an agent), **approved**
(design settled, an agent may be dispatched), **deferred** (discussed, parked until something needs it), **in
progress** (agent name, worktree, branch). Older rows also use **plan written** and **brief drafted** (stages of an
approved task before dispatch); read them as the nearest of the values above.
Nothing is dispatched while it is unapproved.
Done tasks are removed from this file. Task numbers elsewhere ("task 53") refer to them: `git log --grep 'task 53'`
finds the commits, and `git log -p -- TODO.md` the task as it was written.

Rules every brief inherits: work in a worktree of this repository under `/home/agent/code/.worktrees/<task>/`; a
change to a `vendor/` file is only ever a `#if !LOCALTEST` (production first) / `#else` / `#endif` block or an additive
`#if LOCALTEST` block; anywhere a fake class only requires 3-4 line changes with a preprocessor directive, it goes in the
directive and the fake is deleted (the user's decision of 2026-10-29, task 63; such a site needs no report first), and
real local behaviour (stores, controllers, seeders, token issuing) goes in `fakes/`; localtest owns the initialization of the database and the creation of the users (the component's `postgres-init/NN-*.sh`, role passwords as `{{password:<role>}}` from the runner's generated file, never a fixed value in an image, fake or the manifest), and platform services that run Yuniql or other migration software at startup do so in localtest too (the user's principles, task 62; `localtest/CONVENTIONS.md`); a component's Dockerfile mirrors upstream's with `localtest:` deviations; the old localtest in
`altinn-studio/src/Runtime/localtest` is reference only, never a basis; one image build or AOT publish at a time on
this machine (7.8 GB RAM), never next to a Cypress run; extend the component's `smoke-test.sh`; update the component
README and `vendor/UPSTREAM.md`; no `Co-Authored-By` trailers. The studioctl side of a
component (container spec, image pin, proxy prefix, provisioning calls, health) is changed in the vendored studioctl
source under `localtest/studioctl/src/cli/` (ordinary commits on top of the baseline, see
`localtest/studioctl/UPSTREAM.md`), built with `make dev-install` there and verified with
`studioctl env up -r localtest-v2 --dev-<container>`; nothing is edited in an altinn-studio checkout.

| # | Task | Status | Size | Needs the stack |
| --- | --- | --- | --- | --- |
| 8 | [Inspection GUI](#8-inspection-gui) | deferred (2026-10-20: possible overlap with Altinn Studio's admin of running services; task 17's research, `planned-components/admin-running-services/`, found that not straightforward and recommends building 8 as planned with admin's instance labels; plan in `planned-components/inspection-gui/`) | medium | yes |
| 12 | [Review leftovers](#12-review-leftovers) | approved as one filler task (2026-10-21; the audit findings are done); still open: HEAD on the localtest app, a WebSocket test, the Altinn 2 roles stub | small each | mostly |
| 13 | [studioctl integration leftovers](#13-studioctl-integration-leftovers) | unapproved | medium | yes |
| 22 | [app-lib honours an explicit localtest environment](#22-app-lib-honours-an-explicit-localtest-environment) | unapproved (follow-up of 21; two items: the explicit environment, and `keepAlive`'s `Secure` from the request, decided 2026-10-21) | small | no |
| 24 | [HTTPS mode for the Aspire package](#24-https-mode-for-the-aspire-package) | unapproved (follow-up of 23) | medium | no |
| 28 | [Browser-visible links across the stack](#28-browser-visible-links-across-the-stack) | unapproved: the full link inventory, narrowed by the owner 2026-10-22; "back to inbox" is done (2026-10-23) and the platform links come from the settings since [altinn-studio#21481](https://github.com/Altinn/altinn-studio/pull/21481); the released v4 frontend's and Receipt's host rule are upstream PRs, not tasked | small | yes |
| 45 | [Egress control: declared hosts enforced on localtest](#45-egress-control-declared-hosts-enforced-on-localtest) | plan written (owner 2026-10-23: "block any domain not declared in applicationmetadata"; "a rather big feature, create a new folder for the planning"): `planned-components/egress-control/README.md`; open questions with the owner before phase 1 is briefed | large | yes |
| 46 | [Egress inventory (egress control phase 1)](#46-egress-inventory-egress-control-phase-1) | brief drafted (owner 2026-10-23: "draft the brief for phase 1 of egress control"), awaiting dispatch | large | yes (phase B) |
| 54 | [Apps and the front door on the same OTLP variable](#54-apps-and-the-front-door-on-the-same-otlp-variable) | in progress (2026-10-26); front-door half done (2026-10-26); apps half done (2026-12-25, the owner: "We need a grpc receiver to support v9": the receivers' gRPC port on loopback, branch `task54-otlp-grpc`); open: the owner's decisions in section 54 | small | yes |
| 59 | [Upstreaming the localtest modifications](#59-upstreaming-the-localtest-modifications) | in progress (the owner opens the PRs, tracked in `localtest/upstreaming/`; on 2026-12-25 merged: [altinn-storage#1174](https://github.com/Altinn/altinn-storage/pull/1174) (2026-11-20), [#1175](https://github.com/Altinn/altinn-storage/pull/1175) (2026-11-25, taken in by the Storage sync to `d8a1b59`) and [altinn-profile#1076](https://github.com/Altinn/altinn-profile/pull/1076) (2026-12-11, not synced yet); still open: [altinn-storage#1173](https://github.com/Altinn/altinn-storage/pull/1173) and [#1178](https://github.com/Altinn/altinn-storage/pull/1178); [altinn-accesstoken#280](https://github.com/Altinn/altinn-accesstoken/pull/280), another contributor's, relates to the signing-key items, open) | small each | no |
| 66 | [A test-tool token generator mock in the front door](#66-a-test-tool-token-generator-mock-in-the-front-door) | in progress: the mock is done (2026-10-29, pinned `sha-8023057`); the upstream follow-up waits on [altinn-auth#4764](https://github.com/Altinn/altinn-auth/pull/4764) (open); see section 66 | small | yes |
| 67 | [File-based Maskinporten token source for apps on localtest](#67-file-based-maskinporten-token-source-for-apps-on-localtest) | in progress (2026-10-29; approved by the owner: "Add the file based token source to the TODO and dispatch agents to fix all 4"); 67a done (2026-10-30, pinned `sha-d3bbf4a`); 67b opened as [altinn-studio#21647](https://github.com/Altinn/altinn-studio/pull/21647) and closed 2026-11-11 unmerged; 67c pushed to the app-lib-dotnet fork for the owner to open; see section 67 | medium | yes |
| 71 | [The platform proxy for v9 apps](#71-the-platform-proxy-for-v9-apps) | done (2026-12-26, pinned `sha-21cc6a4`): in the default stack, one configurable service owner per stack (the owner, 2026-12-26: "Go with one configurable org per stack, default ttd") with the refusal of other orgs, every app (v8 included) through its route; follow-ups in section 71 | medium | yes |
| 72 | [Browser tests for apps](#72-browser-tests-for-apps) | in progress (landed on main at `ea6f1089`; the owner's requirements of 2026-12-26 in section 72): 4 of 4 tests pass on `expression-validation-test`, the app getting its frontend from app-dist by itself (task 78); the PDF text check loses `l` (Inter `cv05`); v8 driver, `action`, `fill` and `click` never run; not wired into studioctl or Aspire | medium | yes |
| 73 | [Storage vendor sync for the workflow step lookup](#73-storage-vendor-sync-for-the-workflow-step-lookup) | done (2026-12-26, pinned `sha-b5652ec`): Storage `9c257e5` answers app-lib 9's lookup before a retried workflow step (204, the replay, 412; was 400), a v9 service task recovers after a failed attempt; Postgres at Storage's migration `v0.40` | medium | yes |
| 74 | [A Nets Easy fake in the front door](#74-a-nets-easy-fake-in-the-front-door) | in progress (2026-12-26; the owner: "Add a nets fake (payment) in the front door (similar to the other fakes). Use a global variable to hold payment state needed for the Apis."): pinned `sha-3a3afe6`; the webhooks' own listener (2026-12-27) pinned `sha-537b7af` and verified on the pin (a webhook reaches the app); open: the app's `PaymentsCallback` code and app-lib's Development gate (section 74) | medium | yes |
| 75 | [Test data with invalid check digits](#75-test-data-with-invalid-check-digits) | approved in principle, not started (the owner, 2026-12-26: "Seems like we need 2, but that ends up being a task for later"): the Register replaces an invalid number with the nearest valid one at load instead of skipping the party | medium | yes |
| 76 | [The 403 on the first instantiation: a seed number under another party](#76-the-403-on-the-first-instantiation-a-seed-number-under-another-party) | done (2026-12-26): diagnosed as test data Access Management cannot import, not a race; the visible failure is task 79; open: an Aspire app is healthy before it is provisioned; pinned `sha-537b7af` (`notImported`); a stale decision outliving the one-minute caches not reproduced on the pin (section 76) | small | yes |
| 78 | [The app frontend for v9 apps built from source](#78-the-app-frontend-for-v9-apps-built-from-source) | done (2026-12-27, branch `frontend-url`): both runners give a v9 app without the Altinn.App package the manifest's `appFrontend` on app-dist (runner code, on main with the pin commit `sha-537b7af`; no image involved); open for the owner in section 78 | small | yes |
| 77 | [Fakes of external services in the browser tests](#77-fakes-of-external-services-in-the-browser-tests) | in progress (2026-12-26, branch `test-fakes`; the owner's design quoted in section 77): the test declares fakes, the runner serves them and starts the app through `studioctl run --env`; runner on the host verified with the app as a process and as a container; the runner image cannot start the app yet | medium | yes |
| 79 | [Errors in testData.json fail the registration](#79-errors-in-testdatajson-fail-the-registration) | built and verified on the stack (2026-12-27, the owner: "Errors in testData.json should make the app registration fail and the app should stop with an obvious error"; branch `testdata-errors`); pinned `sha-537b7af` (Register, front door, Access Management) and verified on the pin: Access Management's rejection, minimal mode, container mode; the owner's decisions in section 79 | medium | yes |
| 80 | [`studioctl app test`: the browser tests in the runner's container](#80-studioctl-app-test-the-browser-tests-in-the-runners-container) | in progress (2026-12-27, branch `app-test`; the owner: "I think I would favor a solution where the test runner hosts the fake apis on the container network", "Not requireing node for apps would be nice"): built and verified on the stack, process and container apps; the runner image slimmed (687 MB) and pinned as `tools.browserTests` (branch `runner-image`, 2026-12-28); published and pinned `sha-487a06c` (2026-12-28, the package public), `app test` with no override verified on the pin; the runner's `pay` race and group-row fill fixed (branch `pay-race`) and pinned `sha-90823ae` (2026-12-29): `payment-test` 10 of 10 runs 3 of 3 with the CI-built runner, 5 of them under CPU load (section 80); Aspire documented, not built | medium | yes |
| 81 | [A development `PaymentsCallback` code for apps](#81-a-development-paymentscallback-code-for-apps) | built and verified on the stack (2026-12-28, branch `paycode-authzrefresh`; follow-up of 74, the owner's decision: provision a development code in both runners): runner code, no image (on main with the pin `sha-487a06c`); open: app-lib's Development gate on the webhook (74) and `payment-test`'s policy, which refuses the webhook's `process/next` (section 81) | small | yes |
| 82 | [The front door refreshes the PDP's caches](#82-the-front-door-refreshes-the-pdps-caches) | built and verified on the stack (2026-12-28, branch `paycode-authzrefresh`; follow-up of 76): step 4b, `POST authorization/api/localtest/refresh` after every provisioning and deprovisioning; a stale decision after an app switch went from 57 s to none; pinned `sha-487a06c` and verified on the pin (the decision follows at the first probe) | small | yes |
| 83 | [altinn-auth vendor sync for the PDP's platform access token](#83-altinn-auth-vendor-sync-for-the-pdps-platform-access-token) | synced and verified with dev images (2026-12-28): Authorization, Authentication, Access Management and Resource Registry at `d4b0d58`; pinned `sha-487a06c` (2026-12-28): the suites as before, the PDP's `PlatformAccessToken` to Storage seen on the pin |
| 84 | [Aspire: an app is healthy only once it is provisioned](#84-aspire-an-app-is-healthy-only-once-it-is-provisioned) | built and verified on a running AppHost (2026-12-28, branch `aspire-waitfor`); the front door's test-user cache dropped on every provisioning (branch `testuser-cache`); the platform proxy re-reads the app list before refusing an unknown app (branch `proxy-applist`); all three pinned `sha-487a06c` and verified on the pin (2026-12-28) |

## 8. Inspection GUI

**Goal.** One page in the localtest app that shows what the components' `api/localtest/` endpoints expose: test users
and parties (Register), events and webhook deliveries (Events), the refresh state and seeded roles (Access
Management), app routes and upstreams (proxy), later notification and correspondence captures. Replaces the old
localtest's StorageExplorer and debug pages for the things developers actually look at.

**Design to settle.** Static HTML plus fetch in the localtest app (Native AOT: no server rendering frameworks, no
build step, source-generated JSON only), under `/localtest/` with the data read from the components through the
front door, or a small SPA built in CI? Which endpoints are missing for a useful view (Storage has no `api/localtest/`
today: instances by app would need one, or pgAdmin stays the answer)?

**Open.** Scope of the first version; whether Storage gets a localtest listing endpoint.

## 12. Review leftovers

Small items from `localtest/reviews/` and the components' "Known gaps", each its own brief:

- Localtest app: `HEAD` on most endpoints; a WebSocket test in `localtest/localtest/smoke-test.sh`.
- Access Management: a stub for the SBL bridge's Altinn 2 roles calls (today a proxy 404), if any flow needs it.

## 13. studioctl integration leftovers

From `planned-components/studioctl-integration.md`, sections 1, 4, 5, 6 and its open questions, against the vendored
studioctl in `localtest/studioctl/src/cli/` (upstreamed later as one patch, see `localtest/studioctl/UPSTREAM.md`): moving the stack into the monorepo (`src/Runtime/localtest-v2/`) with its image workflow, the
`/health` body (`ok` versus the integration tests' `Healthy` snapshot), docs and the bundled skill, Cypress and
`StudioctlEnvironment` tests in CI against the new runtime, the rollout and the default flip, re-push on app change
(watch, restart or `studioctl app sync`), frontend version override and cookie-domain rewriting (port or drop). The maintainer's; not for a subagent until
split into pieces.

## 22. app-lib honours an explicit localtest environment

**Goal (2026-10-21, follow-up of 21).** app-lib v9 in Development runs `studioctl app env --json` and lets its values
override the process environment unless `STUDIOCTL_APP_RUN` is set. Propose an app-lib change (and template if needed)
so that an explicitly configured localtest environment, as an Aspire AppHost sets it, is honoured without the
variable. Upstream work in `Altinn/app-lib-dotnet`; unapproved.

**Second item (decided 2026-10-21 under 21b).** `AuthenticationController.KeepAlive` (monorepo `src/App/backend`,
`app-lib-dotnet` v8) re-issues `AltinnStudioRuntime` with `Secure = true` hard-coded in every environment, so an app
behind a plain-http front door loses its ten-minute token refresh: the browser refuses the cookie and the session fails
when the old token expires. Change it to take `Secure` from the request (`Request.IsHttps`, or
`CookieSecurePolicy.SameAsRequest` through a `CookieBuilder`); production behind TLS is unchanged. This is the one
cookie that still makes the front door strip `Secure`, scoped to app routes since 21b (`localtest/reviews/cookies.md`
rows 19 and A2). When it ships, the front door's app-route stripping can go, after a bridge period for apps on older
app-lib versions. Decision: the components fix their own cookies (21b as
built) rather than keeping the proxy stripping everywhere, because the end state has no front door rewriting cookies.

## 24. HTTPS mode for the Aspire package

**Goal (2026-10-22, follow-up of task 23).** An opt-in `Https` option on `AddAltinnLocaltest()`: the package generates
a CA and a server certificate for `local.altinn.cloud` and `*.local.altinn.cloud` in its data directory, the front door
terminates TLS on 8000 (`WithHttpsCertificate`, `WithHostHttpsPort`, the endpoint unproxied on `0.0.0.0`; https only on
8000), every container gets the CA through Aspire's certificate-authority collection (`SSL_CERT_DIR`; `NODE_EXTRA_CA_CERTS`
for the Arbeidsflate BFF; pdf3's `STUDIO_CA_BUNDLE`), the components get `ASPNETCORE_FORWARDEDHEADERS_ENABLED=true` so
they see https, the scheme becomes a topology setting in Go and C# (`{{platform}}` resolves to https), the five
hard-coded `http://af.local.altinn.cloud:8000` origins in the Authentication, Correspondence and Dialogporten fakes and
the localtest app become configuration, the developer trusts the CA once (documented per OS and browser), the smoke
tests take an https `BASE` with the CA. Under https the 21b cookie policies yield production's `Secure` cookies and
task 22's keepAlive gap disappears. studioctl parity (studioctl-server terminating TLS with the same files) is a
second step. Effort from the research: 4.5 to 6 days for the package, 2 to 3 more for studioctl. Not verified by the
research: the full stack over https, browsers, pdf3's Chromium trust, the app process trusting the CA, Docker.

## 28. Browser-visible links across the stack

**Goal (2026-10-22, owner's request).** Every URL a browser can be sent to or click on, in every system, works on the
stack: an inventory first (a Playwright crawl of `--with everything` signed in as a test user, plus a code reading of
where each URL is built), each link classified as into the stack through the public origin, into a host that does not
exist locally, or out to production; then fixes per component in the fakes or the front door, and a smoke test that
follows every link and expects the right destination. Named acceptance case: an app's "back to inbox" lands in
Arbeidsflate at `http://af.local.altinn.cloud:8000/`, signed in. Expected sites: apps (the inbox link app-frontend
builds for the Altinn 2 inbox `/ui/messagebox` or for Arbeidsflate, profile, logout, the receipt link, the
party-selection return, help and privacy links, CDN assets), Receipt (inbox, app, attachment links on the `platform.`
host the fake rewrites), Arbeidsflate (the adapter's GUI-action links into app instances, profile, logout and its
post-logout return, Altinn 2 links in menus), Authentication (every redirect target, logout's post-redirect, the
ID-porten round trip), the localtest start page, the PDF generator's fetch of the app. Open: whether links out to
production hosts (`altinn.no`, `info.altinn.no`, the CDN) stay as they are (coordinator's recommendation) or get a
localtest placeholder page.

**Back-to-inbox analysis (coordinator, 2026-10-22; owner asked to skip the full inventory).** Not possible by
configuration today in any version: the local-host branch is code in all three frontends. The released app-frontend
v4 (the CDN bundle the sample app loads; `src/utils/urls/urlHelper.ts`, `buildArbeidsflateRedirectUrl`) returns
`http://${host}/` for `local.altinn.cloud(:port)`, the localtest start page, and derives `https://af.${altinnHost}/`
from the host name otherwise, with no settings at all; the monorepo frontend (`src/App/frontend`) has the same local
branch and uses app-lib's `PlatformFrontendSettings` (`ArbeidsflateInboxUrl`, `ArbeidsflateDialogUrl`,
`ArbeidsflateProfileUrl`, `AccessManagementChangeAndRedirectUrl`, …, bound from the `PlatformFrontendSettings`
configuration section and sent in the bootstrap response) only for recognised production hosts; app-lib 8.12.15 and
`app-lib-dotnet` main have no `PlatformFrontendSettings` (monorepo backend only); Receipt's frontend
(`vendor/src/frontend/src/utils/urlHelper.ts`, `returnUrlToMessagebox`) has the identical local branch. Since the
inbox link and the "start page" link are the same URL locally, no front-door rule can tell them apart. Proposed
fixes, smallest first: (1) monorepo frontend (done differently: since
[altinn-studio#21481](https://github.com/Altinn/altinn-studio/pull/21481) every platform link comes from the settings
alone, and the runners set them): on a local host use `platformFrontendSettings.arbeidsflateInboxUrl` /
`arbeidsflateDialogUrl` when set, else the start page (a few lines); then it is configuration, and the app runner
(`studioctl run`, `AddAltinnApp`) sets `PlatformFrontendSettings__ArbeidsflateInboxUrl=http://af.local.altinn.cloud:8000/`,
`…DialogUrl=http://af.local.altinn.cloud:8000/inbox/{dialogId}`, `…ProfileUrl`, and
`…AccessManagementChangeAndRedirectUrl` on the local Access Management; (2) app-frontend v4 and Receipt's frontend:
no settings channel exists, so a convention, `http://af.${host}/` (and `/inbox/{dialogId}`) on a local host, three
lines each, upstream PRs; (3) the stack side needs nothing: `af.local.altinn.cloud` is Arbeidsflate's host, and with
the group off the front door's 503 "not running" page says how to start it; optionally the localtest start page
shows an inbox link when Arbeidsflate has an address. Party switching through Access Management's
`changeandredirect` is skipped locally in (2) (Arbeidsflate opens on the user's default party).

## 45. Egress control: declared hosts enforced on localtest

**Plan (2026-10-23) in `planned-components/egress-control/README.md`.** An `externalHosts` field in
`applicationmetadata.json` (platform origin, own host, pdf3, workflow engine, telemetry and the CDN implied); the
front door as a forward proxy for the app (the runners set the proxy variables with `NO_PROXY` for the public host),
allowing the implied and declared hosts, refusing the rest with 403 naming the host and the field, and keeping a
per-app inventory (host, port, allowed/refused, counts, classification) served at `localtest/api/apps/{org}/{app}/egress`,
on Home and by `studioctl app egress`; optional OTLP attribution; later the production egress rules and the CSP
generated from the same field. Gaps named: raw sockets (closed by container mode on a closed network) and clients
that opt out of the proxy (flagged by telemetry). Phases: 1 inventory (observe), 2 enforcement with `--strict`,
3 attribution, 4 upstream (model, schema, Studio, deploy). Open questions 1–5 for the owner, the first being the
default for apps without the field (recommendation: observe until the field is in the schema).

**Owner decisions 2026-10-23 (task 45).** Missing declaration = observe, present = enforce (no `--strict`). The
proxy attributes the calling app by proxy credentials in the runner-set proxy URL (to verify .NET sends them), a
container app also by address. DNS: the front door as the resolver for container-mode apps (records per app, NXDOMAIN
for undeclared names), host-wide observation only for process apps. The stack's components call nothing external but
`altinncdn.no`, so the stack network gets a firewall (host and the CDN only), the at22 paths are removed first. Plan
updated (sections 1b, 3a–3c, phases 3b and 3c).
Addendum (owner 2026-10-23): Events is different, its webhook deliveries are data-driven egress; the `events`
container stays open and observed, not blocked (the workflow engine's webhook command likewise).
Follow-ups for the plan from task 44's observed run (2026-10-24, `localtest/reviews/2026-10-23-egress-domains.md`):
MassTransit's telemetry (`usage-tracking.masstransit.io`) off in the Dialogporten fakes; the at22 paths removed; the
firewall's allow-list is `altinncdn.no` only (the Receipt page's font hosts are the browser's, not the stack's).

## 46. Egress inventory (egress control phase 1)

**Brief drafted 2026-10-23** from `planned-components/egress-control/README.md`. A forward proxy in the localtest
container (`localtest/localtest/Egress/`, CONNECT tunnelling and plain proxied requests, its own port published by
both runtimes and recorded), attribution by the user info of the runner-set proxy URL (fallback: a port per app if
.NET does not send `Proxy-Authorization` from the environment), a per-app in-memory inventory (host, port, scheme,
counts, first/last seen, classification platform/implied/declared/undeclared), `GET/DELETE
localtest/api/apps/{org}/{app}/egress`, a Home section with the `externalHosts` line to add, `studioctl app egress`,
the Aspire surface; nothing refused. Proof: the app-lib 8 sample with a scratch call to the CDN and example.com, the
monorepo app with a browser instantiate, task 44's capture as the cross-check, the custom origin once.

## 54. Apps and the front door on the same OTLP variable

**Origin (2026-10-26).** The other half of task 53's rule: the apps and the localtest container itself.

**Apps.**
- app-lib uses OpenTelemetry only when `AppSettings:UseOpenTelemetry` is true. Otherwise it uses Application Insights,
  which sends nothing locally without a connection string.
- `app env` always sets `OTEL_EXPORTER_OTLP_ENDPOINT=http://otel.<host>:4317`, even when nothing listens there.
- **Goal:** when a collector runs (task 52's monitoring group, or task 55's viewer in minimal mode), `app env` sets
  - `OTEL_EXPORTER_OTLP_ENDPOINT={{origin}}/otlp`,
  - `OTEL_EXPORTER_OTLP_PROTOCOL=http/protobuf`,
  - and `AppSettings__UseOpenTelemetry=true` as a default that the app's own settings or the shell can override.
- When no collector runs, `app env` sets none of these, so it stops pointing apps at an address with nothing behind it.
- Container-mode apps get the in-network address. The golden file gains the cases with and without a collector.
- Open: whether app-lib itself should switch to OpenTelemetry whenever `OTEL_EXPORTER_OTLP_ENDPOINT` is set. That is
  a product change with an issue of its own, and the studioctl default does not wait for it.

**The front door.**
- The `localtest` container has no telemetry today. Under task 53's rule it gets:
  - ASP.NET Core and HttpClient instrumentation, which includes YARP's forwarding;
  - the OTLP exporter;
  - the emulated services' calls in minimal mode as spans of their own, under their component's name, so a trace in
    minimal mode still shows "Register" and "Authorization".
- The front door also forwards `/otlp` to the collector (task 52) or to the viewer (task 55). Its own forwarding of
  OTLP is not traced, so it does not feed on itself.

**Proof.**
- `app env` golden cases.
- A front-door test that a forwarded request carries `traceparent` and creates a span.
- On the stack: a `studioctl run` with monitoring shows the app's spans and the front door's spans in one trace.

**Done: the front door (2026-10-26, branch `task54-frontdoor-otel`).**
- `localtest/localtest/Telemetry/`: OpenTelemetry 1.19.1 with ASP.NET Core and HttpClient instrumentation (1.19.0),
  registered only when `OTEL_EXPORTER_OTLP_ENDPOINT` is set, through a copy of the shared helper (the front door's Docker
  build context is its own folder, so it cannot reference `components/shared/`). `service.name` `localtest` unless
  `OTEL_SERVICE_NAME` is set. The AOT publish has no new warnings; the image grew from 38.5 MB to 41.4 MB.
- A forwarded request is a server span named after the route (`GET storage`, `POST ttd/testapp`) and the forwarder's
  client span with `peer.service`; `traceparent` goes to the destination.
- Not traced: `/otlp` (it would feed on itself) and `/grafana` (the observer's own traffic, front-door-only spans), the
  monitoring group's routes; `/health`; `/app-frontend/`. Metrics still count them.
- Minimal mode: a span per emulated call from the source `Localtest.Emulation`, named after the component and the
  endpoint pattern (`Register GET /register/api/v1/parties/{partyId:int}`), with `peer.service`; one resource, so
  `service.name` stays `localtest`.
- The shared helper: a per-signal endpoint alone no longer turns it on (it turned on all three signals, and the ones
  without an endpoint went to `localhost:4317`; a test of that sent spans to the real collector while the stack was up);
  both test projects clear inherited `OTEL_*` variables.
- Seen on the stack: app-lib's incoming server span (`POST {org}/{app}/instances`) starts a new trace instead of
  continuing the front door's span that forwarded the request; the app's own outgoing calls do join the front door.
  Not investigated.
- Open: the apps half above (`app env`); a minimal-mode trace on a stack.

**The apps half after the re-baseline (2026-12-25).** altinn-studio#21524 took the first half of the goal upstream:
`app env` sets the OTLP settings only while a collector runs, and none otherwise. The vendored studioctl took that rule
in place of the `{{origin}}/otlp` default above, which left a v9 app against localtest-v2 with nowhere to send.

**The owner, 2026-12-25: "We need a grpc receiver to support v9".** Done (branch `task54-otlp-grpc`):

- What the apps do (app-lib on altinn-studio `c4e645bea2`, app-lib 8 at `fa6bf9f8` = v8.12.19+8): a v9 app always
  runs OpenTelemetry and adds the three OTLP exporters (traces, metrics, logs) only when `OTEL_EXPORTER_OTLP_ENDPOINT`
  is set (`src/common/dotnet/Altinn.Studio.Common.Telemetry/src/AltinnStudioOpenTelemetry.cs:120,169,180,186`); the
  SDK (1.22) reads the endpoint and `OTEL_EXPORTER_OTLP_PROTOCOL` from configuration, so the protocol would work, but
  runtime version 9's contract fixes it, `"localRun": {"value": "grpc"}` (`src/common/app-contract/runtime-versions/9.json:53-56`),
  and studioctl lets a contract value override the shell (the endpoint alone is the shell's: `setup.go`). The endpoint is
  a startup value (environment), not runtime-directory configuration. An app-lib 8 app uses OpenTelemetry only with
  `AppSettings:UseOpenTelemetry` (`src/Altinn.App.Api/Extensions/ServiceCollectionExtensions.cs:104`), then OTLP for all
  three signals unless an Application Insights connection string wins (`:237-239`, `AddOtlpExporter()` at `:287,307,322`),
  with the SDK's (1.19) default protocol, gRPC.
- Design: the receivers' gRPC port published on the host's loopback (`otlpReceiver.hostPort` 4317 on `otel-collector`
  and `otel-files`), and the apps given `http://127.0.0.1:4317` on the host or `http://<receiver>:4317` in a container
  on the stack's network (`localtestv2.State.AppOTLPEndpoint`, `stackRun.otlpEndpoint`), nothing without a receiver.
  v8 and v9 apps get the same endpoint (one path; no v8-only protocol); a v9 app adds its contract's `grpc`. Aspire:
  the dashboard is the receiver and Aspire already sets its OTLP/gRPC endpoint on every project; a v8 app now gets
  studioctl's settings beside it too (`AppEnvironment.Build`'s receiver argument).
- Rejected: OTLP/gRPC through the front door. Kestrel takes HTTP/2 without TLS only with prior knowledge on an
  endpoint that speaks HTTP/2 alone, so it would be a second front-door port anyway (published, like this one), plus an
  image change, YARP routes for gRPC with `RequestVersionExact` 2.0 and gRPC-shaped "not running" answers; it would
  gain nothing over publishing the receiver's own port. The loopback port is no public origin (no host name, nothing a
  browser reaches) and does not move with `--host`/`--port`.
- The trace: app-lib roots every incoming request's span on purpose, "so callers cannot control app trace size"
  (`ConfigureRootRequestPropagation`, `src/App/backend/src/Altinn.App.Api/Extensions/ServiceCollectionExtensions.cs:271-291`
  on main; in app-lib 8 since v8.12.2, #1782), except for requests with `X-Altinn-IsPdf`. So the front door's span that
  forwards a request to the app stays in the caller's trace, and the app's trace holds the app's spans, the front door's
  spans of the app's platform calls and the platform services' spans. That is app-lib's, not ours: not worked around.
- Tests: golden cases with a receiver (`native-localtest-v2-receiver`, `…-custom-origin-receiver`, `…-receiver-inherited`,
  `container-receiver`; v9 `native-localtest-v2-receiver`, `…-receiver-inherited`, `container-localtest-v2-receiver`),
  compared by the Aspire package too; `TestBuildRunSpecs_GiveTheStacksOTLPReceiver` (v8 and v9, default, monitoring,
  another origin, minimal, container); the runner's port test (`TestOnlyTheFrontDoorAndTheReceiversPublishAPort`); the
  manifest's `hostPort` check; Aspire `TheAppSendsOtlpOverGrpcToTheDashboard`; `smoke/app-telemetry.sh` on the stack.

**Proof on the stack (2026-12-25, pinned images `sha-199462a`, isolated studioctl home, under the lock).**
- `--with monitoring`: `otel-collector` publishes `127.0.0.1:4317->4317`. The v9 app `src/test/apps/expression-validation-test`
  (monorepo `c4e645bea2`, `run -d --runtime-version 9`; `app env`: `OTEL_EXPORTER_OTLP_ENDPOINT=http://127.0.0.1:4317`,
  `OTEL_EXPORTER_OTLP_PROTOCOL=grpc`): `smoke/app-telemetry.sh` 3 of 3; its instance-creation trace
  `8462b1cbb4b01125897ee4727dd07c4a` holds 140 spans from ten services (the app 26, `localtest` 48, `storage` 10,
  `platform-proxy` 7, `access-management` 16, `authentication` 8, `profile` 8, `authorization` 6, `register` 6,
  `workflow-engine` 5); a workflow-engine callback's trace `e770a4ec8bb7041e02f113ed43eb3093` runs app → front door →
  platform proxy → front door → Storage. In 30 minutes: 68 of the app's spans, 128 log records in VictoriaLogs and 463
  metric series in VictoriaMetrics. The caller's trace (`a35ae71fca79ed9ab3a7bb8981b351a5`) held the front door's two
  spans only (app-lib's root spans). The v8 sample (`ttd/testapp`, app-lib 8.12.15, no protocol set): 3 of 3, trace
  `33f7de40c14e2c727e4b73774c98eb7d` (testapp 63, localtest 20, storage 19, authorization 10, access-management 12,
  profile 6, register 4, authentication 2). Root smoke test 30 of 30; the front door's 88 of 89 (the known
  `FRONTEND_DIST` check). A container on `localtest-v2_network` reached `otel-collector:4317`.
- Minimal mode (`--dev-localtest`: the pinned front door exits 139 on main since task 71's default flip, "platform-proxy,
  which the front door cannot emulate", until the next images build): `otel-files` publishes `127.0.0.1:4317`; the v9
  app 3 of 3 (trace `88d2e184321a712c2756f03db92f6656`: the app 8, localtest 5, storage 4; `traces`, `logs` and
  `metrics.jsonl` in `telemetry/expression-validation-test/`), the v8 sample 3 of 3 (`ecf55621b72e141033f20bd3061c6e38`).
- The default stack without `monitoring`: no published 4317, and neither app gets `OTEL_EXPORTER_OTLP_ENDPOINT`.
- Not run: an app in `--mode container` on the stack (golden and unit tests, and the TCP check above); an Aspire AppHost
  (unit and golden level only: `dotnet test` 255 of 255 after the rebase onto main).

**Open, for the owner.**
- The trace stays split at the app's door (app-lib's `ConfigureRootRequestPropagation`, by design upstream). Joining it
  is an app-lib change (for example honouring the caller's context, or a span link, when a local setting says so), not
  a localtest one: decide whether to ask for it.
- `/otlp` (OTLP over HTTP through the front door) is no longer what any runner gives an app. The owner, 2026-12-25:
  "If it is small and contained, it might be good to have": kept (one route, its 503 group and the tracing
  exclusion; no host port), its comments and docs now say what it is for, a browser or a script. Under Aspire it
  answers 503; announcing the dashboard's OTLP/HTTP endpoint there is not small (the Aspire README, "The front door's
  `/otlp`").
- Under Aspire a v9 app's `OTEL_` values are Aspire's (service name the resource's name, Aspire's resource attributes),
  not the contract's `altinn.service_owner`/`altinn.app` attributes that studioctl gives it.
- ~~The fixed host port 4317 clashes with a developer's own collector~~: done below (goal 5).

**Free ports (goal 5). The owner, 2026-12-25: "Add a project goal to use free ports when possible. Fixed ports are
often problematic".** Done (branch `free-ports`):

- The receiver's gRPC port is published on a free loopback port that `env up` picks when the receiver starts
  (`freePort`, as `--port 0`), records in the state file (`otlpHostPort`) and `env status` shows; the manifest's
  `otlpReceiver` says `"published": true` instead of `"hostPort": 4317`. Chosen by studioctl, not the container runtime:
  the number is then in the container's spec (a restart keeps it; Docker reallocates a runtime-chosen port on every
  start), known before the start, and `app env` reads it without asking the container runtime. A running receiver
  keeps its port across `env up`; a stack started with the fixed port is converged by the next `env up`. No option to
  pin the number: the package has no receiver to pin (its dashboard's port is Aspire's own setting), so it would be a
  studioctl-only flag.
- Aspire: no fixed port for telemetry in the package (the dashboard's ports are Aspire's, fixed only by the AppHost's
  own variables).
- The inventory of every host port in both runners: [`CONVENTIONS.md`](localtest/CONVENTIONS.md#host-ports), with the
  rule for adding one. Open there: the frontend dev server's 8080 cannot be changed under studioctl; `PostgresHostPort`
  has no free form; a fixed app port fails without naming it.
- Proof on the stack (2026-12-26, pinned images `sha-2e147aa`, isolated studioctl home, under the lock; port 4317 held
  by a dummy listener throughout): minimal mode, `env up` succeeded and `otel-files` published `127.0.0.1:33599`
  (state `otlpHostPort` 33599, `env status` and `--json` showed it); a second `env up` said "already running" and kept
  the port; the v8 sample `ttd/testapp` got `OTEL_EXPORTER_OTLP_ENDPOINT=http://127.0.0.1:33599`, `app-telemetry.sh` 3 of
  3 (trace `cbafc4ea3ab37c6bc9d8921e3421a6e7`: testapp 63, localtest 28, storage 19). The default stack: only the front
  door publishes (`0.0.0.0:8000`), no `otlpHostPort`, no endpoint for the app. `env up --with monitoring` on it:
  `otel-collector` published `127.0.0.1:33659`, kept across another `env up` and a `podman restart`; the sample 3 of 3
  (trace `566a4b51cac5b880fd42a23e5cd493af`, eight services, testapp 63); `/otlp/v1/traces` 200. Not run: a v9 app
  (the endpoint is the same code path, held by the golden and unit tests), an Aspire AppHost (unit level: 255 of 255).

## 59. Upstreaming the localtest modifications

The user's request (2026-10-27): one TODO document per service for pushing our changes back upstream, taken gradually,
the easy fixes first and the structural changes after. The documents are in
[`localtest/upstreaming/`](localtest/upstreaming/README.md): one file per vendored service plus
`authorization-utils.md`, each with phase 1 (easy fixes), phase 2 (structural changes) and "Stays local", every
directive site, fake and patch accounted for. Totals at `1d08adb4`: 58 easy and 57 structural items, 7 already merged
upstream. Progress is tracked in those files' checkboxes, not here. State on 2026-12-25 (checked with `gh`): Storage's
OTLP item (altinn-storage#1175) is merged and synced; Profile's start-up migration (altinn-profile#1076) and its OTLP
(altinn-profile#1073, merged 2026-10-30) are merged and wait for the next Profile sync. Nothing is opened upstream until the user picks the
services; the user opens the pull requests.

## 66. A test-tool token generator mock in the front door

The owner's decisions (2026-10-29, verbatim): "Can localtest just use a mock of the online token generator?" then "go
ahead with the mock in the front door. Make a task so we can configure the url through environment variables"; for
the route "By the way, use /mockporten/api/..." and "I don't need to configure the url front-door answers on"; for
Access Management, after the lib was found to call the test tool at an absolute path, "Upstream fix, keep current",
then "I would like to upstream an environment variable that have the full path", then "Can't we just use the root /api
in front-door for now?". The mock (`GET /mockporten/api/GetPlatformAccessToken`, for now also at the root
`/api/GetPlatformAccessToken`) is described in the front door's README, "Test tool"; Access Management runs
production's `TestTool` against it.

- **The upstream change**, open as [altinn-auth#4764](https://github.com/Altinn/altinn-auth/pull/4764):
  `feat(platform-integration): configure the full URL of the test tool's platform access token endpoint`, an optional
  `Platform:Token:TestTool:PlatformAccessTokenUrl` used as is when set (validation: `Endpoint` or it), 11 unit tests;
  `ivarne-agent/altinn-auth` branch `feat/test-tool-platform-access-token-url`; the item in
  [`localtest/upstreaming/access-management.md`](localtest/upstreaming/access-management.md), phase 1.
- **Follow-up**, when the upstream change is merged and synced: remove the front door's root `/api/GetPlatformAccessToken`
  route (and its tests and README paragraph) and the root use of `Platform__Token__TestTool__Endpoint`, and check that
  Access Management's log shows its calls at `/mockporten/api/GetPlatformAccessToken`.

## 67. File-based Maskinporten token source for apps on localtest

The owner's questions and decision (2026-10-29, verbatim): "The production version of apps gets maskinporten keys from a
volume mount that altinn operator manages. Is there any way we can run that code path in localtest?", "Is it feasable
to run the real operator code?" (answer: feasible only with a Kubernetes API, kind or a bare API server, and a sync of
the Secret out to the apps; not recommended by default; a contract test between the operator's writer, studioctl's
writer and the app libraries' reader covers the format drift), then "Add the file based token source to the TODO and
dispatch agents to fix all 4".

The four changes are those of task 43's review, "The switch to the proper fakes"
([`localtest/reviews/2026-10-23-app-maskinporten.md`](localtest/reviews/2026-10-23-app-maskinporten.md)):

1. **The runners write a local client** into the app's secrets directory (`RUNTIME_APP_SECRETS_DIR`, the file
   `RUNTIME_APP_SECRETS_MASKINPORTEN_FILENAME` names, the format the operator's `maskinporten-settings.json` and
   studioctl's `appsecrets` writer use) on every run against localtest-v2, unless the developer stored one: authority
   `<origin>/localtest/api/maskinporten/` (trailing slash), client id `<org>-localtest`, a generated RSA key. studioctl
   and the Aspire package alike. (67a)
2. **The exchange makes the app's org**: production Authentication's `exchange/maskinporten` turns the fake
   Maskinporten token for 991825827 into `ttd`, not `digdir`, through the Authentication fakes. (67a)
3. **The monorepo app libraries' `AuthenticationTokenResolver`** takes the real `MaskinportenClient` for `AltinnToken`
   whenever a client is configured, keeping the `/Home/GetTestOrgToken` short-cut only without one (the old localtest).
   A pull request to altinn-studio. (67b)
4. **app-lib 8**: the runners also set `AppSettings__RuntimeSecretsDirectory` for a process run (67a); the same
   resolver change in app-lib-dotnet, a pull request from the fork, which needs a release to take effect (67c).

Also in 67b: a contract test in the monorepo that the operator's Secret writer, studioctl's writer and the app
libraries' reader agree on the file name and format.

A client the developer stores (`studioctl app maskinporten set`, a real test client), settled by the owner (2026-10-29,
verbatim): "And also, let the authorization faces accept any envionments maskinporten keys (test or prod or local)
Ideally by config in the manifest." A stored client still wins over the local one, and now works: the stack's exchange trusts test and production Maskinporten too. No warning.

Key lifetime (the owner, 2026-10-29, verbatim): "If key rotation in localtest is hard, rather make the lifetime really
long." Nothing in the local client carries a validity (a bare JWK: no `x5c`, no dated key id, no expiry that the fake
or the operator's format checks), so the key is generated once per app and kept, and nothing rotates it. Rotation is
out of scope locally by the owner's decision; the operator's rotation stays covered by its own e2e test.

**67a done (2026-10-30)**, commits `2f8a249e`..`d3bbf4a2`, pinned `sha-d3bbf4a`: changes (1), (2) and the runner part
of (4), and the trusted Maskinporten instances (the owner's addition); described in `localtest/CONVENTIONS.md` ("The
local Maskinporten client", "Which Maskinporten tokens the stack trusts") and Authentication's README.

- **Other components that validate Maskinporten tokens themselves** keep the fake only: Dialogporten's WebApi and
  GraphQL (`JwtBearerTokenSchemas` is a configurable list, but `TokenIssuerCache` fetches every scheme's metadata in one
  initialisation, so one unreachable internet instance would fail every scheme's tokens offline; adding two schemes
  needs a directive there first), Correspondence (one `MetadataAddress` for its Maskinporten scheme, and upstream
  refuses `maskinporten.no` issuers there on purpose, asking for an exchanged token). Access Management's Development
  settings name test Maskinporten as an OIDC provider; not examined. Apps call the platform with exchanged Altinn
  tokens, so the exchange is the one that matters for a developer's client.
- **67b** (the monorepo resolver and the contract test) was opened as
  [altinn-studio#21647](https://github.com/Altinn/altinn-studio/pull/21647) and closed unmerged on 2026-11-11, with the
  comment "This does not work well with local apps interacting directly with the real maskinporten for third party
  apis". **67c** (app-lib 8's resolver) is on `ivarne-agent/app-lib-dotnet` branch
  `feat/use-maskinporten-client-on-localtest` (`34ecf70e`), not opened. Until a resolver change lands, the monorepo
  resolver and app-lib 8 take the `/Home/GetTestOrgToken` short-cut at the default origin.

## 71. The platform proxy for v9 apps

**Goal (the owner, 2026-12-25).** "Add the platform proxy, but use the real .go code, not something hacked together in
C#", and "(make it optional at least)"; then "Evaluate the value of --with or --without. If the container is cheap, it
might not matter (apart from minimal which can just not validate the tokens)"; and "v8 will obviously see less usage at
some point, so it should be somewhat isolated". altinn-studio#22656 (2026-12-18, 9.0.0-preview.19) removed the platform
access token and subscription key from the v9 app libraries; in production altinn-studio's `src/Runtime/platform-proxy`
(Go) adds both. Without it, a v9 app from the monorepo's main gets 403 from this stack's production Register and Profile.

**Done (2026-12-25, branch `task71-platform-proxy`).** `localtest/components/platform-proxy/`: upstream's Go code
vendored at `dfec4d2`, unmodified, built with a `localtest` tag; two build-time patches move upstream code unchanged into
`!localtest` files (the Kubernetes client, the https-only upstream rule), and the localtest build's counterparts give it
a client-go fake clientset (the front door's registered apps as service accounts and key Secrets, the stack's certificate
as the `accesstoken` Secret) and allow the front door's plain http. The front door's route
`/platform-proxy/{org}/{app}/{api}/…` (registered apps only) removes every `l5d-` header and sets `l5d-client-id` to the
app's service account, as Linkerd does. The optional group `platform-proxy` (`--with platform-proxy`,
`.WithPlatformProxy()`), a manifest `healthPort` (the proxy's probes are on 5041), `localtestv2.State.Runs`, the
image in `images.yml`, `upstreaming/platform-proxy.md`. Verified: both builds and upstream's tests, the component's smoke
test 19 of 19 (the minted token: `iss` ttd, `urn:altinn:app` the app, `kid` the hex thumbprint as mockporten writes it),
frontend-test from main with its runtime directory written by hand: 403 from Profile with the platform endpoints, sign-in
through the picker in a browser and instantiation (201) with them on its proxy route; the Aspire sample (app-lib 8.12.15)
under `studioctl run` with the group up instantiates calling the platform directly; minimal mode: a v9 app instantiates
without the proxy. Root 29 (1 skip), front door 86 (the known `FRONTEND_DIST` FAIL). The component's README has the
design and the numbers.

**Default (2026-12-25, branch `proxy-default`, for review).** The owner, 2026-12-25: "Make it default once the image
is pinned, and remove the fallback code." Pinned: the images workflow on `199462a2` (run 51846331107) succeeded, all 22
research images for linux/amd64 and linux/arm64, `localtest-platform-proxy` included; `tools/bump-tag.sh sha-199462a`
(the golden diff only the tags). The images of `9e718a34` (run 51852599908) completed after this check, the same
sources; not pinned. Pinned check (verify-after-sync 5.2; studioctl of the pin commit from `go run ./cmd/dev dist` and
`self install`, no `--dev-` flag): minimal mode root 26 and four skips, front door 95 (the known `FRONTEND_DIST` FAIL),
Register 7 and eight skips; the default stack root 29 and one skip, front door 86 (the known FAIL), authentication 43
(two skips), authorization 39, Register 15, events 37; `--with platform-proxy` the proxy's suite 19; `--with
access-management` the Access Management UI 40. Against the re-baseline's record on `sha-cb7a254`: equal, but
authentication 43 without its four FAILs (the ID-porten exchange fix is in this pin) and events 37 (27 in the earlier
pinned check; the Events fixes). Then the flip: `platform-proxy` in the `default` group (after `localtest`, which its fake
lists apps from), and removed: the `platform-proxy` group, `--with platform-proxy`, `.WithPlatformProxy()`,
`localtestv2.State.Runs` and `PlatformProxyContainer` (nothing used them), the front door's group mapping of the service
and with it the 503 that named the group (the route's 503 is now the default stack's), the tests and docs of the optional
case. Minimal mode: both runners already give every default HTTP container they do not start the front door's address,
so `platform-proxy` is emulated there; the front door answers the route itself (`Emulation/PlatformProxyEmulation.cs`):
for a registered app `/platform-proxy/{org}/{app}/{api}/…` is answered as `/{api}/…`, the same 404 otherwise. The
pinned front door refuses that address at start, so the flip and the route need the next images build and a pin bump
(verified with `--dev-localtest`: default 14 containers, root 29, front door 86, authentication 43, authorization 39,
Register 15, events 37, the proxy's suite 19; minimal root 26, front door 100 (five new checks), Register 7; a v9 app of
main, `expression-validation-test` with `--runtime-version 9`, instance 201 on the default stack with no flag and 201 in
minimal mode). Unit tests: studioctl `CI=true go test ./...` and lint, the Aspire package 218, the front door 255 (with
`-p:NuGetAudit=false`: restoring the test project fails on NU1903 for `Microsoft.Bcl.Cryptography` 10.0.2, from
`System.IdentityModel.Tokens.Jwt` 8.23.0, on main as well), `go-test.sh` both builds.

**Interim pin `sha-2e147aa` (2026-12-25, branch `pin-2e147aa`, for review).** Main had the proxy in the default group
but pinned `sha-199462a`, whose front door refuses minimal mode. The images workflow on `2e147aa5` (run 51854923319)
succeeded, all 22 research images for linux/amd64 and linux/arm64; `tools/bump-tag.sh sha-2e147aa` (the golden diff
only the tags). It contains the front door's minimal-mode proxy route and the single `ttd` proxy (its source unchanged
since `199462a`; the manifest keeps `PLATFORM_PROXY_SERVICEOWNER=ttd`, which that image needs). It does not contain
the supervisor (one proxy per org): its source is on main since `49e114d0` but not pinned, pending the owner's decision
on one proxy per org (a supervisor, a single service owner per stack, or a set of owners upstream). Pinned check (5.2,
no `--dev-` flag): minimal mode root 26 and four skips, front door 100 (the five proxy-route checks pass; the known
`FRONTEND_DIST` FAIL), Register 7 and eight skips; the default stack (14 containers) root 29 and one skip, front door 86
(the known FAIL), authentication 43, authorization 39, Register 15, events 37, the proxy's suite 16 ok and 4 FAILs, all
expected of this image with main's suite (`49e114d0`'s second-org checks): "via the proxy for digdir: profile" and
"register" (403: one `ttd` proxy), "through a capture instance: the request is forwarded" (000) and "nothing reached
the capture server" (the suite no longer passes `PLATFORM_PROXY_SERVICEOWNER` to its capture instance, and this image
exits without it), so the capture's token checks did not run. A v9 app of main (`expression-validation-test`,
`--runtime-version 9`) instance 201 on the default stack and 201 in minimal mode, no flag.

**One configurable service owner per stack (2026-12-26, branch `one-service-owner`, for review).** The owner's
decisions: 2026-12-25, option A, "The proxy system will likely be extended to have app information in some capacity.
Not sure exactly how yet. I think A is a good start."; then, after the finding that Events, Access Management and
Notifications read the token's issuer as the app's org (`events/.../Controllers/AppController.cs:77-87`,
`AppsInstanceDelegationController.cs:300-313`, `OrgExtractorMiddleware.cs:43-59`), 2026-12-26: "Go with one
configurable org per stack, default ttd". Built: the supervisor reverted (the component is upstream's proxy with
patches 0001 and 0002); `studioctl env up --service-owner <org>` and the Aspire package's `ServiceOwner` (default the
manifest's `public.serviceOwner`, `ttd`; upstream's `serviceowner.Parse` rule) fill `{{serviceOwner}}` for the proxy and
the front door, recorded in the state and shown by `env status`; `studioctl run`/`app env` and `AddAltinnApp` refuse
an app of another org with both orgs and the command or option for its org, and the front door's proxy route answers
such an app with a `403` problem saying the same, in both modes (minimal mode too, so both accept the same apps);
v8 apps through their proxy route in both runners (the direct-address branches gone; the certificate lines stay,
marked); the NU1903 fix (`System.IdentityModel.Tokens.Jwt` 8.26.0). Verified with `--dev-localtest
--dev-platform-proxy`: the default stack (14 containers) root 29, front door 86 (the known FAIL), authentication 43,
authorization 39, Register 15, events 37, the proxy's suite 22; a v9 app of main (`expression-validation-test`) 201;
the app-lib 8 sample to a one-page PDF; a `digdir` app refused by `studioctl run` with the message. With
`--service-owner digdir`: the proxy's suite 22 (the token's `iss` `digdir`, an app event accepted by Events), a
`digdir` copy of the sample to an instance and a PDF, the `ttd` sample refused. Minimal mode (`--service-owner ttd`):
root 26, front door 103 (the known FAIL), Register 7; the v9 app 201, the sample's PDF, the `digdir` app refused with
`--minimal --service-owner digdir`. Unit tests: studioctl `CI=true go test ./...` and lint, Aspire 261, front door 257,
`go-test.sh`. Considered and dropped: one proxy per org under a supervisor (branch `proxy-default`; 6 MB plus about
26 MB per org), every app signed as `localtest` (the three components above).

**Pinned (2026-12-26, `sha-21cc6a4`).** The images workflow on `21cc6a47` (run 51872065430) succeeded, all 22 research
images for linux/amd64 and linux/arm64; `tools/bump-tag.sh sha-21cc6a4` (the golden diff only the tags); studioctl
`CI=true go test ./...` and the Aspire tests (261) pass. Pinned check (verify-after-sync 5.2, studioctl of the pin
commit, no `--dev-` flag): the default stack (14 containers, service owner `ttd`) root 29 and one skip, front door 86
(the known `FRONTEND_DIST` FAIL), authentication 43, authorization 38 and one FAIL (see below), Register 15, events 37,
the proxy's suite 22 (no expected FAILs); a v9 app of main (`expression-validation-test`) 201; the app-lib 8 sample to a
one-page PDF; a `digdir` app refused by `studioctl run` with the message. `--service-owner digdir`: the proxy's suite
22, among them the pinned front door's `403` problem for a `ttd` app and an app event accepted by Events (the token's
`iss` `digdir`); a `digdir` copy of the sample to a PDF; the `ttd` sample refused. Minimal mode (`--service-owner ttd`):
root 26 and four skips, front door 103 (the known FAIL), Register 7 and eight skips; the v9 app 201, the sample's PDF,
the `digdir` app refused with `--minimal --service-owner digdir`. The pinned proxy runs one process, `./platform-proxy`
(the image's entrypoint; no supervisor). The authorization FAIL, new: Access Management's authorized parties for Ola
(12345) list organisations 700000-700006 besides his own party; the Register's seed gives him none, and the same check
passed at 01:20 on the same volumes, so it is Access Management data imported into the shared Postgres volume by
another agent's app test data in between (not reset: the volumes are shared).

**Left (follow-ups, the task is done):**

- **Apps of several orgs on one stack**: upstream's to lift, a proxy that serves a set of service owners
  (`localtest/upstreaming/platform-proxy.md`); not proposed while the owner expects upstream's proxy to get app
  information.
- **v8 without its certificate.** Through the proxy the app-lib 8 sample works with its `AccessTokenSettings__*`
  pointed at a missing file (2026-12-25), so the certificate mount, the three variables and the `KeysFolder` traversal
  (`// v8 compatibility:` in both runners) could go.
- **Not run**: the stack under Aspire with `ServiceOwner` set (unit tests and the golden comparison only), Cypress.

## 72. Browser tests for apps

**Goal (the owner, 2026-12-26).** Tests as JSON files, each with a list of steps that each have a `type`; data-model
centric, keyed by `dataTypeId`; a JSON Schema, including a per-app schema regenerated on every run; TypeScript first,
with C# still possible; no Node required for app developers.

**Done (landed on main at `ea6f1089`, `localtest/browser-tests/`).** The language-neutral spec (`spec/test.schema.json`,
`spec/semantics.md`, the fixtures), the TypeScript runner with Playwright and its unit tests on the fixtures, the
per-app schema written beside the tests on every run with `--app-dir` (`--check-schema` for CI), the container image
for developers without Node, and four tests for the monorepo's `ttd/expression-validation-test` (run from source with
`--frontend-version 9.0.0-preview.20`). Proven on the studioctl stack of 2026-12-26 with Node and with the image: three
of the four passed (`fill-and-submit`, `validation-then-fix`, `attachment`); `submit-to-pdf` stayed on the PDF service
task. All four pass (2026-12-26, the pdf-task branch) when the app is started with
`AppSettings__AppFrontendAssetBaseUrl=https://altinn.studio/designer/app-dist/9.0.0-preview.20`: an app built from
source serves no frontend, and pdf3 opens the app's page without the runner's `?frontendVersion=` (the README). The same
app on the NuGet `9.0.0-preview.20` packages (which bundle the frontend) passes `submit-to-pdf` with no setting: the
process ends and the PDF holds the name and the employer.

**Open.**

- ~~The PDF text check loses every `l` in a v9 PDF~~: fixed on main (`404c09e3`: no normalisation, a private-use
  character matches any one expected character). **Verified on a real run 2026-12-27**: `payment-test`'s PDFs from
  pdf3 hold U+E050 for every `l` (199 in the form PDF, 38 in the receipt); "Ola Nordmann", "Kjemikalier", "Klær" are
  found, where the old extraction finds none of them.
- **The "403 right after start" of the downloaded-app runs is task 76:** not a race but app test data that gives a seed
  organisation number another party; the runners' provisioning wait is enough, no extra wait in the library.
- **Verified 2026-12-27 (branch `verify-nets-drivers`):** `action pay` and `expect.payment` against a real app
  (monorepo `payment-test`, paid / cancelled / declined, tests in `tests/ttd/payment-test/`; and a downloaded service
  owner's app with a Nets payment task on app-lib 9 preview: declined then paid, cancelled then paid, each to the
  receipt PDF, 8 of 8 of its tests); PersonLookup, OrganizationLookup, Address and attachment tags (`tests/ttd/component-library/`, and a
  downloaded app's PersonLookup step). Bugs found and fixed: a lookup pressed the help text's button instead of
  search; a repeating group shown by an expression was given up on before it appeared; the pay action waited the full
  timeout before pressing the receipt's next button.
- **Stubbed, never run:** the v8 driver (`ts/src/drivers/v8.ts`, marked `v8 compatibility`, never run against an app-lib
  8 app), the `action` step (`sign`, `confirm`, `reject`, server actions), the `fill` and `click` escape hatches.
- **Wired into studioctl (task 80):** `studioctl app test` runs the image with the app started by studioctl. Aspire's
  equivalent is described in the README's "Aspire"; not built.
- The limits of the data-driven fill (the README's list: attachment tags, several component types, group rows, uploads
  in group rows) are design limits to revisit with the owner, not bugs.

## 73. Storage vendor sync for the workflow step lookup

**Found (2026-12-26, task 72).** App-lib 9 (since altinn-studio#22336, 2026-12-12; in `9.0.0-preview.20` and main) asks
Storage, before it retries a workflow step that an earlier attempt may have committed, with an empty
`POST storage/api/v1/instances/{party}/{guid}/mutations` under `Idempotency-Key` and `If-Instance-Version-Match`. The
vendored Storage (`2db1d2d`, 2026-12-04) answers 400 `invalid_mutation_request` "The mutation request must contain at
least one operation."; upstream answers it as a lookup (204, or the replay) since
[altinn-storage#1251](https://github.com/Altinn/altinn-storage/pull/1251) (`14dde00`, 2026-12-08). So any v9 workflow
callback step (the `pdf` service task among them) whose first attempt fails is retried for good and never completes: proven with the NuGet
`9.0.0-preview.20` app and pdf3 stopped for one attempt; after pdf3 was back every retry failed on the lookup. A first
attempt that succeeds never asks, which is why the released apps went through.

**Work.** Sync `components/storage/vendor` to upstream `main` (`9c257e5`, 2026-12-10: six commits, `src/Storage` +3435
-509 lines, including the Yuniql migration `v0.40` and #1254's problem-details and authorization changes), as
`docs/vendor-sync.md` describes; check the `LOCALTEST` sites and fakes against #1254's controller changes; then the
levels of `docs/verify-after-sync.md` for a component, plus the browser tests' `submit-to-pdf` with pdf3 stopped for the
first attempt (the step must complete once pdf3 is back). New images need the images workflow started by hand and a pin.

**Synced (2026-12-26, branch `storage-sync`).** `vendor/` moved `2db1d2d..9c257e5` (2026-12-10): 4 of the 6 upstream
commits touch the copied paths (#1254, #1251, #1244 NuGet updates with WolverineFx 6.67.1, #1263 .NET 11.0.1 images);
22 files, `src/Storage` +3435 -509, as estimated. The one directive site in a changed file
(`InstancesController.cs` `BuildRequestLink`) merged clean and is unchanged; the three in `Program.cs` were not touched
upstream; no fake implements a changed interface. The Dockerfile mirror's two base images moved to `sdk:11.0.101` and
`aspnet:11.0.1` by hand (the tool's merge conflicts on the digests). The migration `v0.40` (all functions, with the new
`read_instance_mutation_idempotency`) is run by Storage's own Yuniql at start, as every earlier one: nothing in
`postgres-init/`; the watched `infra/postgres_init.sql` did not change. #1254 changed the 404 problem of `process/authinfo`
("Unable to find instance {guid}", no party): the authorization suite's list of provoked log errors takes the new text.

**Proven** with `--dev-storage` on the default stack (14 containers): Postgres at `v0.40`; root 29 (1 skip, OTLP),
front door 86 (the known `FRONTEND_DIST` FAIL), events 37, platform proxy 22, adapter `--off` 7, authorization 38 and the
one FAIL above (39 of 39 on the pinned `sha-3a3afe6` in the same session; fixed in the suite after, not re-run). The
lookup by hand (user token, empty body, `Idempotency-Key`, `If-Instance-Version-Match`): pinned 400
`invalid_mutation_request`; synced 204 for an unused key, 200 with the replayed instance for a key committed by a
substatus mutation, 412 `instance_version_mismatch` for an unused key at a version the instance has left. The v9 app
(`expression-validation-test` on the NuGet `9.0.0-preview.20` packages) with pdf3 stopped: `submit-to-pdf` failed as
expected on `PdfTask_Task_1` (six failed attempts in the engine's log); 20 s after `podman start localtest-v2-pdf3` the
process ended with `ref-data-as-pdf`, the app's log showing six lookups answered 204, then the commits 200.
`scope-check-test.sh` pinned against synced: the same status codes everywhere; a missing instance on `GET instances/{id}`
now answers an `instance_not_found` problem instead of an empty 404. Not run: upstream's unit tests (not vendored),
minimal mode, the optional groups, the Aspire package, other component suites (authentication, profile, notifications,
resource registry, register).

**Pinned (2026-12-26, `sha-b5652ec`).** The images workflow on `b5652ecc` (run 52017925427) succeeded;
`tools/bump-tag.sh sha-b5652ec` (22 images, the golden diff only the tags); studioctl `CI=true go test ./...` and the
Aspire tests (265) pass. Pinned check (verify-after-sync 5.2, studioctl of the pin commit, no `--dev-` flag), the
authorization suite first after `env reset`: the default stack (14 containers) authorization 39 (the new
`process/authinfo` 404 text of `0568577a` seen in the PDP's log and filtered, the first run of that change on a stack),
root 29, front door 86 (the known `FRONTEND_DIST` FAIL), authentication 43, Register 15, events 37, the proxy's suite 22,
`smoke/nets.sh` 22; Postgres at `v0.40`; the lookup by hand 204, 200 (the commit), 200 (the replay), 412. Minimal mode:
root 26, front door 103 (the known FAIL), Register 7, `smoke/nets.sh` 22, the telemetry files of `localtest`, `storage`
and `workflow-engine`; Postgres at `v0.40` and the lookup alike. All equal to the last pinned check (task 74). Not run on
the pin: the v9 app with pdf3 stopped (proven with `--dev-storage` above), the other component suites and the optional
groups.
## 74. A Nets Easy fake in the front door

**The owner, 2026-12-26:** "Add a nets fake (payment) in the front door (similar to the other fakes). Use a global
variable to hold payment state needed for the Apis."

**Built** (branch `nets-fake`, 2026-12-26):

- `localtest/localtest/Nets/`: the Payment API app-lib's `NetsPaymentProcessor` calls (create, retrieve, terminate)
  under `localtest/api/nets/` and, for app-lib's absolute paths, at the root `/v1/payments` (org `v1` reserved); a
  hosted payment page with `#nets-pay`, `#nets-cancel`, `#nets-fail`; an inspection API (list, get, outcome, clear);
  the app's webhooks delivered. State: the process-wide `NetsState.Payments`, in memory, lost on restart. Changes the
  front door's image. [`localtest/localtest/README.md`](localtest/localtest/README.md#nets-easy).
- Both runners give every app on localtest-v2 `NetsPaymentSettings__BaseUrl` (the fake) and a placeholder
  `NetsPaymentSettings__SecretApiKey` as environment variables, v8 and v9 (studioctl `stackFakes`, Aspire
  `AppEnvironment.StackFakes`); golden snapshot regenerated; the precedence over an app's own appsettings that name
  Nets' production API is tested (`NetsSettingsTests`).
- Tests: 16 in the front door's `NetsTests.cs`; `localtest/smoke/nets.sh` (22 checks); Go `TestNetsPaymentsGoToTheStacksFake`.
- Upstream items: [`localtest/upstreaming/app-lib-payments.md`](localtest/upstreaming/app-lib-payments.md).
- Proven on the stack (2026-12-26, `--dev-localtest`): `smoke/nets.sh` 22/22 in both modes; a v8 app paid, cancelled,
  declined and paid again through the hosted page in Chromium, its process ended with the receipt PDF; a v9 app
  (the monorepo's `payment-test`) paid by API in minimal mode to the end event. Details: the front door README's
  "Verified (2026-12-26)".

**Pinned (2026-12-26, `sha-3a3afe6`).** The images workflow on `3a3afe6c` (run 51879276126) succeeded, all 22
research images for linux/amd64 and linux/arm64; `tools/bump-tag.sh sha-3a3afe6` (the golden diff only the tags);
studioctl `CI=true go test ./...` and the Aspire tests (265) pass. Pinned check (verify-after-sync 5.2, studioctl of the
pin commit, no `--dev-` flag): the default stack (14 containers) root 29, front door 86 (the known `FRONTEND_DIST`
FAIL), authentication 43, authorization 39, Register 15, events 37, the proxy's suite 22, `smoke/nets.sh` 22; a v9 app
of main (`expression-validation-test`) 201; the app-lib 8 sample to a one-page PDF. Minimal mode: root 26, front door
103 (the known FAIL), Register 7, `smoke/nets.sh` 22; the v9 app 201, the sample's PDF. All equal to the last pinned
check (authorization 39 again: its FAIL then was another agent's data in the shared volumes); the front door's suite
has no Nets checks, `smoke/nets.sh` is them.

**Open.**

- ~~The browser-test library's `pay` and `expect.payment`~~: on main, **verified 2026-12-27** with a v9 app in
  Chromium (monorepo `payment-test`: paid, cancelled then paid, declined then paid, to the receipt PDF; front door
  README, "Verified (2026-12-27)").
- **Webhooks (2026-12-27).** The fake's deliveries to an app on the public origin timed out (no hairpin from the front
  door's container to its own published port); fixed on branch `verify-nets-drivers` (own listener on loopback), proven
  with `--dev-localtest`, **pinned `sha-537b7af` and verified on the pin (2026-12-27)**: a payment created at the fake
  with a hook on the v8 sample's `nets-webhook-listener` (the app run by `studioctl run`, default stack), marked paid by
  the inspection API, was delivered at once and reached the app's `PaymentController` (the app's log shows the request),
  which answered `500` "AppCodes:PaymentsCallback is not configured", recorded in `webhookDeliveries`. A
  `PaymentsCallback` code added to the running v8 app's `app-codes.json` was not picked up (app-lib 8 reads the file
  at start, and `run` rewrites the file without it), so the validated path was not repeated on the pin. An app still gets no webhook on the stack: app-lib
  registers none in `Development`; in `Production` it cannot sign anyone in on the HTTP stack (OpenID document must be
  HTTPS); and studioctl (and Aspire) provision no `AppCodes:PaymentsCallback` code, so the listener answers `500`. With
  a code added at run time the listener validated the hook and set the payment `Paid`, then its `process/next` as the
  service owner got `403` from the PDP (not traced: `payment-test`'s policy or the stack's service-owner token).
  Owner's decisions: provision a development `PaymentsCallback` code in both runners (as for the workflow engine);
  whether app-lib's webhook registration gets an explicit setting instead of `IsDevelopment()` (goal 4).
- **The `PaymentsCallback` code: done in task 81** (2026-12-28): both runners provision it; with app-lib's gate patched
  out by hand a webhook reached `payment-test` and validated, and the next gap is the app's policy (section 81).
- The owner's decisions: every app gets the Nets settings (not only one with a payment task); the root `/v1/payments`
  until app-lib joins its paths relatively (or a `nets.` subdomain instead); the webhook's `IsDevelopment()` gate.

## 75. Test data with invalid check digits

Found 2026-12-26 by task 72: 32 of the 47 `testData.json` files in the downloaded v9 apps hold at least one national
identity number or organisation number that fails the mod-11 check (15 distinct values; about half are the old
localtest's built-in users and organisations copied from the docs example). The loader skips such a party
(`components/register/fakes/Altinn.Register.Localtest/Persistence/RegisterStore.cs`, the two `TryParse` sites), so the
app has no users to sign in as. It blocked 10 of the 35 apps task 72 tried.

**Since task 79 an invalid number is an error that fails the app's registration** (the owner, 2026-12-27: "Just fix the
testData.json files locally, and leave the real solution for another day"). The substitution below would turn such a
file into one that loads; it then has to run before `TestDataValidator` (or the validator accepts a number it can
substitute) and must not give a seed number another party, which the validator refuses.

Decided route: substitute at load. An invalid number becomes the nearest valid one by the seed's rule
(`components/register/testdata/README.md`, "Identifier mapping"; `01039012345` becomes `01839012345`), with a load
warning and the old-to-new mapping listed in `GET register/api/localtest/apps`. No vendored code changes, and it keeps
working with the published production images.

Rejected route: accepting the numbers as written. The check is in `Altinn.Register.Contracts`, which Authentication,
Authorization, Access Management, its UI and Profile take as a NuGet package, and Access Management, the PEP library,
Correspondence and Dialogporten have their own mod-11 code. It would need a directive or a package override in every
service and cannot work with production images (goal 1).

To do first: count the apps whose own code or tests depend on the exact invalid number (prefill shows the new number;
a comparison against a hard-coded number fails). Then: the substitution with its clash handling (the new number must
not be another party's), the mapping in the localtest API, the browser-test library resolving a user by the number in
the app's file, `testdata/README.md` and the Register README.

## 76. The 403 on the first instantiation: a seed number under another party

Found 2026-12-26 (branch `first-403`) while chasing task 72's "403 right after start", which had blocked two downloaded
apps and spoiled reruns of two others. **It is not a race.** For the two blocked apps (same test data: two persons and
Digitaliseringsdirektoratet, 991825827, under another `partyId` and its own `partyUuid`) the 403 is permanent: reproduced on a
fresh `--with monitoring` stack, 30 tries over 30 s after `studioctl run` returned, again 70 s and 140 s later, and after
two periodic Register syncs of Access Management.

The chain, with the evidence: the app is the only registered one and posted test data, so the Register serves its data
only (the seed left out) and gives 991825827 the app's UUID; Access Management imported the seed's Digdir
(`…000500006`) at start and keeps it. Step 4's import then fails the whole entity batch (`23505: duplicate key value
violates unique constraint "ix_entity_name_refid_typeid_variantid"`, Key (name, refid, typeid, variantid) =
(Digitaliseringsdirektoratet, 991825827, …)); the persons were in that batch, so the refresh logs `user … is not in
the register import, skipped` and `0 role assignments`, and still answered `200`, so the provisioning said `succeeded`.
`policyinformation/roles-and-accesspackages` for the user answers `{"roles":[],"accessPackages":[]}`, and
`authorization/api/localtest/decision` for `instantiate` answers `NotApplicable` (the policy's only user rule is
`urn:altinn:rolecode` `priv`). Proof by override: the same file posted to the Register with the org on the seed's
`partyId` and `partyUuid` (a run-time override, the app unchanged) makes the refresh write 2 role assignments, and the
next instantiation passes authorization (it then fails in the workflow engine: that preview of app-lib lacks the
`lockToken` the engine sends, a separate version skew). Of the downloaded apps' `testData.json` files, those two apps
(and their branches) and one more give a seed organisation number another UUID; files that copy a seed organisation with
the seed's `partyId` and no `partyUuid` get the same derived UUID and are fine.

**Which kind:** (d), something in those apps' test data, made invisible by a stack defect: the runners already wait for
the readiness signal (`studioctl run` for the front door's `provisioning.state` `succeeded`, Aspire's `altinn.provisioning`
property and health), but the signal said `succeeded` for a provisioning whose step 4 had silently imported nothing.

**Done on the branch:** Access Management's refresh lists the parties it could not find in the import (`notImported`
in its summary); the front door's provisioning still succeeds but carries a warning naming them
(`provisioning.result.warnings` of `GET localtest/api/apps`); the Register warns at the rebuild about an app entry that
gives a seed number another party (`warnings` of `GET register/api/localtest/apps`, with the seed's identity to copy);
the browser-test library explains a `403` at instantiation (provisioning state and warnings, the Register's warnings for
the app, the PDP's decision; `src/diagnose.ts`, unit-tested). The three component changes need the next images build
(or `--dev-access-management`, `--dev-register`, `--dev-localtest`). A first version answered `409` from the refresh
and failed the provisioning; on a stack that made it worse: studioctl-server re-registered the app every 3 s (each
time a full provisioning, the listing's `provisioning` `null` in between) and `studioctl run` gave up after its
timeout with "Localtest Storage did not return metadata", naming neither the front door's error nor the users. So a
warning, not a failure: the app runs, and other users (the service owner, users of other data) may still use it.

**Not reproduced: the reruns of the other two apps.** No 403 for seed users: a seed user instantiated in an app started
right after a clashing app had been stopped, and 75 refreshes across a periodic Register sync all wrote the seed's 152
role assignments. The previous run's logs are gone. What the probes did show, for a developer who clicks quickly:

- While the front door has the route but the provisioning has not finished (about 1 s here), instantiation answers
  `403` (the app's policy is not pushed yet; a deprovision removes it) and the app's own test users cannot sign in
  (`LogInTestUser` `404`). `studioctl run` returns after it. In one run the sign-in `404` lasted 2.3 s past the
  provisioning's `succeeded` while a probe had asked during the window (a negative cache somewhere; not traced).
- The PDP caches a user's roles (empty too) for a minute (`RolesAndAccPkgs`, `RoleCacheTimeout` 1): a decision asked
  between steps 1 and 4 would keep a new user at `403` for a minute after the provisioning. Not observed, since sign-in
  is refused until then.
- An Aspire app is healthy before it is provisioned (provisioning runs on its ready event), so `WaitFor(app)` alone does
  not cover the window.

**Options for the owner (not done):**

1. Make such data work instead of failing: (a) the Register keeps the seed's identity for a seed number in the
   apps-only mode (the app's party id would change: tests and prefill that name it break), or skips the entry with a
   conflict (Digdir then comes back as the seed's through the service-owner list); (b) the Access Management fake
   removes an imported party the Register no longer serves when its number comes back under another UUID (cascades its
   assignments and delegations). (a) fits task 75's substitution with its mapping in the localtest API.
2. Any failed provisioning: studioctl-server retries it on every discovery pass (about every 3 s, each a full
   provisioning), and `studioctl run`'s timeout message names Storage's metadata instead of the front door's error.
   The retry could back off, and the run could print the last `provisioning.error` (and the `warnings` this task adds);
   the Aspire package logs the answer already.
3. Aspire: a health check or a `WaitForProvisioned` that a test resource can wait for (goal 2: studioctl's `run` waits).
   Measured under Aspire 17 (2026-12-27): the v8 sample healthy 3.2 s before its provisioning finished; its test user's
   instantiation 401 for 2.4 s more (package README, "Run under Podman").

**Superseded by task 79** (2026-12-27): such test data is now refused at registration (the Register's identity check,
with the seed's party id and UUID to copy), the app stops with the errors in both runners, and the provisioning warning
remains only for parties of other data. Options 2 and 3 below are done there (option 2 for a rejection: no retry, the
real error printed; option 3: the Aspire app ends `FailedToStart`, which `WaitFor` sees).

**Verified 2026-12-26** on the studioctl stack with `--dev-access-management --dev-register --dev-localtest` and the
affected app started with `studioctl run`: provisioning `succeeded` with the warning naming the two users, the
Register's warning naming the organisation and the seed's identity, and the browser test's `403` printing both and the
PDP's `NotApplicable`; after the app stopped, the seed's refresh `notImported: []` and 152 role assignments; root smoke
29/29, `components/authorization/smoke-test.sh` 39/39, `components/register/smoke-test.sh` 15/15,
`localtest/smoke-test.sh` 86 + the known `FRONTEND_DIST` check. `dotnet test` of the front door 279/279; the browser
tests' `npm test` and typecheck pass. **Not verified:** the Aspire package with these images (it shows the front door's
answer, which now carries the warning); whether the earlier reruns' 403 had another cause.

**The unexplained reruns, reproduced (2026-12-27, branch `verify-nets-drivers`, pinned `sha-b5652ec`).** A downloaded
app's test data redefined a seed **user id** (1337, party 501337) under its own party UUID and another identity number.
The same mechanism as above, on another index: Access Management's import fails (`23505 … ix_entity_userid, Key
(userid)=(1337)`), all of the app's users are skipped and the refresh writes 0 role assignments while the app is
registered (the in-place testData fix of the downloaded apps aligned organisation numbers, not user ids). The new
part: that app's own tests asked for decisions as 1337 for an organisation (500000) in that window, and after the app
was stopped and Access Management's refreshes had written the seed's 152 role assignments again, the PDP still
answered `NotApplicable` for 1337 on 500000 for at least 3 minutes (twelve probes, 15 s apart), so the next app, which
had passed on a fresh stack, got `403` on every instantiation; 1337 on its own party and on a sub-unit stayed `Permit`.
Without those decisions in the window (the app started and stopped, no tests) the next app passed. Reproduced twice on
fresh stacks; not traced which cache keeps the empty answer past the PDP's one-minute role cache (the PDP's, Access
Management's PIP or its authorized parties). The library's 403 diagnosis printed the provisioning time and the PDP's
`NotApplicable` each time, but cannot point at the earlier app. Options: the Register's warning (above) also for a seed
user id under another party; a refresh that resets the PDP's and Access Management's caches; the runner's diagnosis
listing apps that were registered on the stack before.

**On the pin `sha-537b7af` (2026-12-27):** task 79's validation refuses the trigger above (a seed user id under another
party UUID, and any identifier the Register served earlier under another UUID), so a user id can no longer move to
another party within a stack's life. Probed with test data the validation accepts (the seed's party 512345 kept, its
user id, `ssn` and user name changed, and 500000's organisation number changed; section 79's "On the pin"): decisions as
the seed users 12345 and 1337 turned `NotApplicable` while the app was registered (the seed is not loaded when every
registered app has test data) and went back to `Permit` within 50 s of `studioctl stop`; the app's own user stayed
`Permit` for up to 45 s after it no longer existed. Both are the PDP's one-minute caches (`RoleCacheTimeout` and friends,
set to 1 by the fake); nothing outlived them over four minutes of probes. **Not reproduced**, so not traced; from the
code, the candidates for a longer stale answer are the PDP caches the fake does not shorten: Authorization's
`RegisterService` party lookup (`parties/lookup`, a hard-coded 10 minutes) and the delegation changes in
`DecisionController` (a hard-coded 5 minutes), and the front door never calls `authorization/api/localtest/refresh` (it
compacts the PDP's whole memory cache) when it provisions or deprovisions an app. Evidence:
`/home/agent/code/.handover/pin-537b7af/4d-*.txt`, `4a-*.txt`.

## Open follow-ups of done tasks

- **The Aspire package follows Aspire's conventions (2026-12-26, branch `aspire-conventions`).** The owner's decision on
  the open questions of the move to 17: "Don't add any compatibility code and follow aspire conventions wherever
  relevant. Just don't try to invent new fixed ports when we don't need to". Removed: `AddAltinnApp<TProject>` (the
  obsolete SDK's `Projects.*`), the `DOTNET_ASPIRE_CONTAINER_RUNTIME` fallback (Aspire 13's name) and the move of an
  earlier package's secrets folder; the samples' dashboard ports stay the Aspire CLI's, named nowhere as the
  package's. `dotnet test` 255 (no test was about the generic form alone). Left for the owner, each a public API
  change or a change at run time (package README, "Aspire conventions"): name-first `AddAltinnApp(name, projectPath,
  localtest)` and required names; fluent `WithImageTag`/`WithPublicOrigin`/`WithPostgresHostPort`/`WithDataDirectory`
  instead of the options callbacks, without `Groups` (after `one-service-owner` lands); `PostgresHostPort` on Aspire's
  allocation (null: allocated); the container runtime resolved as Aspire 17 detects it (`IContainerRuntimeResolver`)
  instead of defaulting to `docker`; the front door's dashboard link on the public origin; a public deferred
  `PlatformUri`. Kept by design: persistent full stack, its volumes, the package's own password file.

- **The Aspire package on Aspire 17.0.2 (2026-12-26, task 52's follow-up: the OTLP key fixed upstream for 17).**
  Moved from 13.6.2 (no 14 to 16 were released). The apps are added with `AddDotnetProject` (`AddProject` is obsolete;
  new dependency `Aspire.Hosting.Dotnet`, `AddAltinnApp` returns `IResourceBuilder<DotnetProjectResource>`), the
  samples are on `Aspire.Hosting.AppHost` instead of the obsolete `Aspire.AppHost.Sdk`, and the minimal sample moved to
  `AppHostMinimal/apphost.cs` (the CLI takes a single-file AppHost only as `apphost.cs`). Proven on the stack (Podman
  5.7, the pin `sha-2e147aa`): the samples' `apphost.run.json` are gone (goal 4): three runs in Production reused the
  19 containers and an AppHost with `PublicPort = 0` kept its port; the dashboard variables of Linux are not needed
  (the CLI serves it on https with a certificate it trusts); the container tunnel still fails to build on Podman, so
  `ASPIRE_ENABLE_CONTAINER_TUNNEL=false` and `DashboardTelemetry.HostWideOtlp` stay; an instance (201) and its trace of
  161 spans in eight resources in the dashboard; `dotnet test` 255. **Verified 2026-12-27** (branch `verify-aspire17`, pin `sha-b5652ec`): the default stack's suites
  under Aspire equal studioctl's pinned check line by line, the v8 sample and a v9 app to a PDF, a Nets payment by API,
  `ServiceOwner = "digdir"`, the dashboard's commands and links in Chromium (the front door's link now the public
  origin), the sample in Production and Development (package README, "Run under Podman"). Left: `/otlp`
  under Aspire is still an image change (the API key header); a C# AppHost now needs the Aspire CLI (installed, or
  fetched through `dnx`), and its dashboard ports are the CLI's fixed defaults (17193, 21293, 22086), changeable in
  `aspire.config.json` (decided 2026-12-26: the samples keep the CLI's defaults, entry above). Details: the package README,
  "Aspire 17".

- **The Aspire package decides the app's setup as studioctl does (2026-12-25).** It compiles studioctl-server's
  `LocalRunRules.cs` and the app model (`Altinn.Studio.Common`'s domain sources), held to
  `studioctl-server-tests/Studioctl/testdata/local-run.golden.json`. Left: the package reads every file of the app
  where studioctl leaves out what git ignores (LibGit2Sharp is not a dependency for every AppHost; a file the model
  reads in an ignored folder, such as a project under `bin/`, could tell them apart); the split of `LocalRunRules` out of
  `LocalRunAcceptance` is a studioctl-server change to upstream with the rest (task 59); there is no v9 sample app.

- **Task 15 / 47, `Altinn.ApiClients.Maskinporten`.** Configurable endpoints are released in 10.2.0
  ([altinn-apiclient-maskinporten#92](https://github.com/Altinn/altinn-apiclient-maskinporten/pull/92)); the consumer
  bumps that delete the `IMaskinportenService` fakes are tracked in `localtest/upstreaming/` (the
  `Altinn.ApiClients.Maskinporten` theme in its README). Each consumer needs a real throwaway RSA JWK (the placeholders
  `e30=`/`{"kty":"RSA"}` fail once the package signs).
- **Task 34, container mode.** The monorepo app's image build fails in studioctl's generated Dockerfile:
  `appimage/repo_context.go`'s `collectBuildMetadataFiles` copies only `Directory.Build.*`, `Directory.Packages.props`,
  `NuGet.config` and `global.json` on the way up, not the props they import, such as `src/App/PackageVersioning.props`
  (still so on altinn-studio main `c4e645bea2`; an upstream bug, not ours). The v8 half is resolved upstream: an app
  without a Dockerfile is built with Studio's default for its line of base images, or refused with a message that says
  to add one (altinn-studio#22379).
- **Task 58, vendor sync.** Notifications' `main` (`09fa8030`, #1930) calls `UseOtlpExporter()` when
  `OTEL_EXPORTER_OTLP_ENDPOINT` is set; at its next sync the OTLP replacement in its `Program.cs` shrinks to the service
  name (upstream keeps `platform-notifications` over `OTEL_SERVICE_NAME`), or goes if the stack accepts that name.
  Register still waits for altinn-auth#4056 (open).
- **Storage sync of 2026-12-02 (to `d8a1b59`).** Storage calls `UseOtlpExporter()` itself since altinn-storage#1175,
  so its OTLP directive site is gone (a second call throws at start). `OTEL_SERVICE_NAME` still wins over upstream's
  service name (upstream adds the environment detector after its attributes; the root suite's span check found
  `storage` with the monitoring group on `sha-cb7a254`, 2026-12-25); the exporter's HttpClient logging was not checked.
- **Sync of 2026-12-06: Storage to `2db1d2d`, the altinn-auth group to `189fab6`.** Storage moved to .NET 11 (base
  images in the mirror). Authentication, Authorization and the Resource Registry now mirror the release image that
  `docker-bake.hcl` builds (chiseled runtime), as Access Management did; Authentication needs a writable `HOME` there
  for Development's data-protection keys. The Resource Registry now copies `src/libs` and `src/pkgs` projects
  (`Altinn.Authorization.Xacml`, ABAC, Integration). Access Management's refresh carries its own copy of the
  assignment-package import that altinn-auth#5023 removed. Verified with `--dev-` images for the five components on
  the default stack: root 29 (1 skip), front door 86 (the known `FRONTEND_DIST` FAIL), authentication 39,
  authorization 39 (new: a decision on a real instance that needs `process/authinfo`), resource registry 43; with
  `--with access-management`, the Access Management UI 40. Not run: the other optional groups, Cypress, the Aspire
  samples.
  **Pinned** (2026-12-25): the images workflow on `cb7a254` (run 47936718708) succeeded, all 21 research images for
  linux/amd64 and linux/arm64; `tools/bump-tag.sh sha-cb7a254` (21 images; the golden diff only the tags), studioctl's
  `go test ./...` and lint, and the Aspire tests (209, with the parity) pass. On the pinned images without a `--dev`
  flag (studioctl from `go run ./cmd/dev dist` and `self install`): minimal mode root 26 and four skips, front door 95
  (the known `FRONTEND_DIST` FAIL), Register 7 and eight skips; the default stack root 29 and one skip, front door 86
  (the known FAIL), authentication 39, authorization 39, resource registry 43, events 27, notifications 64, profile 52,
  Register 15, adapter `--off` 7, shared all ok; `--with access-management` the Access Management UI 40;
  `--with dialogporten` adapter 39, Dialogporten 60, authentication 41; `--with correspondence` 79; `--with receipt`
  27; `--with arbeidsflate --with dialogporten` Arbeidsflate 59; `--with monitoring` root 30. Not run: Cypress, the app
  through to a PDF (4.4), the Aspire samples.
- **studioctl, process mode with a symlinked `STUDIOCTL_HOME`: fixed for app-lib 8 (2026-12-25, re-baseline branch).**
  The traversal in `AccessTokenSettings__AccessTokenSigningKeysFolder` was computed from `filepath.Abs` of the app and
  the certificate directory, while app-lib 8's AccessTokenClient 1.1.5 appends it to the parent of .NET's working
  directory, which has every symlink resolved; both ends now go through `filepath.EvalSymlinks` (and Aspire's
  `AppCertificate.ForProcess` likewise), with a test that fails without it. The 403 seen with that v9 app
  (`multiple-datamodels-test`) was the next bullet's cause: a v9 app signs no token at all.
- **v9 apps of monorepo main send no platform access token on localtest.** Since altinn-studio#22656 (2026-12-18) the
  v9 app libraries have no platform access token or subscription key code at all; in production the platform proxy adds
  both. The runners point a v9 app at its proxy route, which the default stack serves (the proxy) and minimal mode answers
  itself (section 71, branch `proxy-default`).
- **Re-baseline of studioctl onto altinn-studio main `c4e645bea2` (2026-12-25, branch `studioctl-rebaseline`, for
  review).** The baseline is plain main; altinn-studio#21483 (open, conflicting) is the commit after it; our change
  re-applied, task 71's studioctl commit included (`localtest/studioctl/UPSTREAM.md`). Static: `go test` all ok with
  `CI=true`, lint 0 issues, studioctl-server-tests 4637 passed and 3 skipped (no failures with the .NET 11 SDK), devenv
  all ok but the six tests that need the monorepo root, Aspire 218. Pinned images (`sha-cb7a254`), studioctl from
  `go run ./cmd/dev dist` and `self install`, no `--dev-` flag: minimal mode root 26 and four skips, front door 95 (the
  known `FRONTEND_DIST` FAIL), Register 7 and eight skips; the default stack root 29 and one skip, front door 86 (the
  known FAIL), authentication 39 (plus four FAILs: the `exchange/id-porten` checks of the fix that is not pinned yet),
  authorization 39, Register 15; `--with access-management` the Access Management UI 40. All equal to the pinned check
  of 2026-12-25. The app-lib 8 sample (`testapp-pdf`) through `studioctl run`: registered and provisioned, an
  instance, `process/next` 200 in 1.4 s, a one-page PDF. A v9 app of main (`src/test/apps/expression-validation-test`,
  `studioctl run --runtime-version 9`, which an app building the library from source needs, as main says): its
  runtime directory written with the stack's values and its proxy route, the app starts, registers and provisions;
  without the platform-proxy group its first platform call (Register `partylist`) fails (the pinned front door has
  no proxy route: 404; the same call direct is 403); with `--with platform-proxy --dev-platform-proxy --dev-localtest`
  an instance is created (201), every platform call through `/platform-proxy/ttd/expression-validation-test/` answered
  200/201. Not done: sign-in in a browser, Cypress, the Aspire samples, the other optional groups.
- **Cypress `self-identified-user.ts` expects the old localtest's name.** `test/e2e/config/localtest.json` has
  `selfIdentifiedFullName: "Selvregistrert Bruker"`; production Profile names the ID-porten e-mail user
  `epost:selvregistrert.bruker@example.com`, which the app header shows. Both tests of the spec fail on that assertion
  alone (2026-12-02); the instance is created. The other 43 `frontend-test` specs pass (255 of 258 tests, 1 pending),
  with Storage at altinn-storage#1235 and every scope check in Enforce.
- **Authentication's `exchange/id-porten` answers 500: fixed (2026-12-25, branch `fix-idporten-exchange`, not yet
  pinned).** The cause was not the exchange's own key fetch (that goes through `LocaltestSigningKeysRetriever`) but the
  JwtCookie handler in front of it: it reads the bearer token, finds the fake ID-porten's issuer among the OIDC
  providers and fetches that provider's metadata with its own `new HttpDocumentRetriever()`
  (`vendor/src/pkgs/JWTCookieAuthentication/.../JwtCookieHandler.cs:275-278`, called at `:149`, rethrown at `:256`), so
  the authentication middleware answered 500. Now a directive site there takes `RequireHttps` from the handler's
  `RequireHttpsMetadata` (false in Development, as upstream already does for its own metadata; upstreamable, see
  `localtest/upstreaming/authentication.md`), and `OidcProviders:idporten:WellKnownConfigEndpoint` is the public URL
  (that fetch is outside the client factory, so a service name does not resolve). The fake ID-porten's access token now
  carries the `authorize` request's `scope` (`openid` when none), so a user token with any scope is the picker's form
  post, the fake's `token` and `exchange/id-porten` (the authentication smoke test's `idp_token`; the component
  README). The browser sign-in still gets `DefaultPortalScopes`. Smoke test 39 to 43 ok on the stack.
- **Task 62, generated database passwords.** Under Aspire, DCP itself runs `podman create … -e KEY=VALUE` (the
  containers' environment), so the values are in that command line for its lifetime; the package could move the
  password variables to an owner-only `--env-file` of its own (with a digest variable so a changed file still recreates
  the containers). **Known gap, left as is (owner 2026-10-29: "Leave it as a known gap in TODO.md")**: the values are
  random per installation, work only against the local Postgres and are in the containers' environment anyway; the
  exposure is to other local users who can list processes but cannot reach the user's Podman.

## 77. Fakes of external services in the browser tests

**The owner, 2026-12-26** (the requirement): "Can we do a really simple version in the test scripts? Just an
environment variable that points to a url accesible from the running app that returns static files or inline json?"
— "The test runner should be responsible for starting the app, so it can easily set the environment variable if it is
declared outside of the steps. The front door might be a nice place to add the implementation if it is preferable over
calling the runner directly, but it needs a different port or probably IP if the app is running in docker. Steps can
later declare what the response for a particular request should be. The built in assertions should verify that no
undeclared url has been called on the fake server" — and, on where the fake is served: "I think I would favor a
solution where the test runner hosts the fake apis on the container network".

**Built** (branch `test-fakes`): a top-level `fakes` in the test file (name → `env`, the app's variable, and routes
`METHOD /path` with `*`/`**`, answering a static file or inline JSON with optional status and headers); a `fake` step
that adds, replaces or removes routes from then on; always on, a request no route answers gets 501 and fails the test
at the end with the list; every request recorded for a later `expect.requests` (not added). The runner serves the
fakes from its own process (no front-door code, no manifest change), starts the app through `studioctl run -d --env`
(new in studioctl: `run --env KEY=VALUE`, process and container mode), restarts it when the next test needs other
variables, refuses an app it did not start, and stops it; `--app-running` keeps the old way (no fakes). Spec:
`spec/semantics.md` ("The app", "Fakes", "fake"), schema, fixture `fakes.json`; the prototype in
`browser-tests/fakes/` is retired to its survey and a worked example.

**Verified** (2026-12-27, default stack): the example in `browser-tests/fakes/example/` (a public test app patched
with two third-party calls) with the runner on the host: the app as a process and as a container, each 2 passed and
the deliberately undeclared test failed on its undeclared request; a restart between tests with different variables;
the refusal of an app the run did not start. Record: the example's README, "Verified (2026-12-27)".

**Open.**

- ~~The runner in its image cannot start the app, so the image has no fakes~~: `studioctl app test` (task 80) starts
  the app and runs the image on `localtest-v2_network`, serving the fakes there; a fake now has a port of its own.
- Aspire: the AppHost would start the fakes and give the app the variables (browser tests README, "Aspire"); not built.
- `expect.requests` on the recorded requests; hard-coded hosts and root-relative clients (out of scope, the owner).

## 78. The app frontend for v9 apps built from source

**Found (2026-12-26, task 72).** A v9 app built and run from source served no app frontend, so pdf3 timed out on
`#readyForPrint` and the PDF service task never completed, unless `AppSettings__AppFrontendAssetBaseUrl` was set by
hand. **Confirmed (2026-12-27):** app-lib 9 writes the index page with the bundle at `/{org}/{app}/altinn-app-frontend/`
(`IndexPageGenerator`), which only the `Altinn.App.Api` package provides: its `build/Altinn.App.Api.targets` adds the
bundled frontend as static web assets (since altinn-studio#18947, 2026-06-08, every v9 package). An app with project
references to the library (the monorepo's test apps, `src/test/apps/Directory.Build.props`) imports no such targets, so
every app-lib 9 version run from source is affected; v8 apps load their frontend from `altinncdn.no` (their
`Index.cshtml` or the generated page) and are not. Neither runner injected anything but the frontend dev server
(`--dev-frontend`, `WithFrontendDevServer`), in either mode; the front door's `/app-frontend/` serves `FRONTEND_DIST`,
which neither mounts. The setting is read by the browser that renders the page, the developer's and pdf3's Chromium
alike; app-dist is on the internet, the same address for both. App-lib honours it only in `Development` (upstream gap,
`localtest/upstreaming/app-lib.md`).

**Done (branch `frontend-url`).** studioctl-server's `LocalRunRules` says whether the app's files reference an Altinn.App
package (`libraryPackage` on an `onRuntimeVersion` decision; the Aspire package compiles the same rules; the local-run
golden file carries it). The manifest names the published frontend, `appFrontend` (`distribution`
`https://altinn.studio/designer/app-dist`, `version` `9.0.0-preview.20`, checked by both loaders). Against localtest-v2
an app on runtime version 9 without the package gets `AppSettings:AppFrontendAssetBaseUrl=<distribution>/<version>` in
its runtime configuration (studioctl `appFrontendOf`, Aspire `AppEnvironment.AppFrontendOf`; six new golden cases both
runners are held to). Precedence, first wins: `--dev-frontend` / `WithFrontendDevServer`, the variable in studioctl's
shell (also `run --env`), the manifest's; an app's own appsettings value loses, as for every runtime configuration key.
No v8 code. Docs: the manifest README's "`appFrontend`", `CONVENTIONS.md`, the package README, the browser tests' README,
`docs/verify-after-sync.md`, studioctl's changelog.

**Proven (2026-12-27).** studioctl `CI=true go test ./...` all ok, `golangci-lint` 0 issues on the changed packages;
Aspire `dotnet test tests` 277; studioctl-server-tests `LocalRun|Endpoint` 78. On the stack (studioctl of the branch,
pinned images, no hand-set variable): the default stack, the browser tests for `expression-validation-test` (monorepo
`c4e645bea2`, `--runtime-version 9`) 4 of 4, `submit-to-pdf` reading the name in the PDF; the runtime configuration
holds the app-dist URL; the v8 sample (`testapp-pdf`) `process/next` 200 and a one-page PDF, its environment without the
variable. Minimal mode, studioctl and the Aspire package (a scratch AppHost, `AddAltinnLocaltestMinimal`,
`RuntimeVersion = 9`): the runtime configuration and the page's script tag name app-dist, 1 of 4 (minimal mode emulates
the PDF, so the three tests that expect the PDF task fail alike). Not run: the Aspire package's full stack (pdf3 under
Aspire), container mode (an app built from source does not build an image, task 34's follow-up), a frontend dev server
together with the fallback, `ASPNETCORE_ENVIRONMENT=Production` (app-lib ignores the setting there).

**With the pin `sha-537b7af` (2026-12-27).** The change is runner code (studioctl, studioctl-server's rules, the Aspire
package), in no image; the pin commit carries it, and its tests pass there (`CI=true go test ./...`, Aspire 279). Not
re-run on the pinned stack: the v9 app through its PDF (the stack-side images it uses did not change for it).

**Open for the owner.**

- `appFrontend.version` is a pin that moves by hand with the app libraries the stack is tested against (no tool bumps
  it); the frontend is the nearest published one, not the source's own. The alternatives: the latest from
  `designer/app-dist/versions` at start (network at start, not reproducible), or the source checkout's nearest
  `app/v*` tag (needs git and the tags, in both runners).
- The owner's planned egress firewall for the stack network (task 45: "host and the CDN only") would block pdf3's
  fetch from `altinn.studio`; it would need app-dist in the allow-list, or the front door serving app-dist itself.
- Upstream (`localtest/upstreaming/app-lib.md`): honour the setting outside Development (goal 4), and let the test
  apps serve the frontend of their own source, which would remove the fallback.

## 79. Errors in testData.json fail the registration

The owner's decision (2026-12-27): **"Errors in testData.json should make the app registration fail and the app should
stop with an obvious error"**. Before it, problems in an app's `testData.json` were load warnings of the Register or
provisioning warnings (task 76), and the app started and answered 403 with no visible reason; a first try at failing
the provisioning (a `409` from Access Management's refresh) made studioctl-server re-provision every 3 s and
`studioctl run` time out naming Storage's metadata.

**Built (branch `testdata-errors`):**

- **The classification** (`localtest/testdata/README.md`, "Errors and tolerances"): an error is anything the stack
  would drop, skip or change, or a service could not import; a tolerance loses nothing. Errors: invalid mod-11 numbers,
  a self-identified user without e-mail, ids below 1, duplicates in the file (user id, party id, user name, numbers,
  UUIDs, system ids), a key (`partyRoles`, `accessPackages`, `parentPartyId`, `preSelectedPartyId`, a system user's
  `orgNumber`) naming no party of the file or a service owner (a seed party included), an empty role or package, an
  identifier of the seed under another party UUID (Access Management's entity table has unique indexes on party id, user
  id, user name, both numbers and e-mail, and it holds the seed's), a service owner's number under another identity than
  the stack gives it, an identifier the Register served earlier under another party, an identifier another registered
  app uses differently, and what Access Management's refresh reports for the app's own entries (`notImported`,
  `unknownRoleCodes`, `unknownPackages`). Tolerances: a missing `unitType`, `null`s, unknown properties, identical
  duplicates, and a seed party (same identifiers and UUID) with other field values, which the app's entry now replaces
  in the seed+apps mode (it used to lose to the seed's). The checks do not depend on whether the seed is loaded.
- **The Register** (`TestDataValidator.cs`, shared byte-identically with minimal mode's front door, and
  `RegisterStoreProvider`'s memory of the identifiers it served) refuses such a file before anything changes: `422`
  problem details with `app`, `errors` (one line each: the entry by user id, party id and number, what is wrong, what to
  do) and `docs`; `400` in the same shape for a body that is not test data. `GET apps` lost `conflicts` and `warnings`.
  The seed passes the same rules (a test); a seed with errors stops the Register.
- **The front door**: a provisioning is `rejected` (new state, with `errors`) when the Register refuses the test data,
  when Access Management cannot apply the app's own entries (the app's test data is then taken out of the Register
  again), or when a service answers an artefact `400`/`422`; it answers `422` with the errors, and the app's route
  answers them (`503`, JSON or an HTML page) for an app started by hand. `failed` stays for platform failures (`502`).
- **studioctl**: `run` watches the front door while studioctl-server waits, so a rejection ends the run within about a
  second with the errors and the test data file, the app stopped, exit non-zero; a timeout after a `failed`
  provisioning names that failure instead of Storage's metadata. studioctl-server does not retry a `422` until the app
  restarts (another process or container), and logs the errors as an error.
- **Aspire**: a `422` logs every error in the app's console log and the AppHost's, turns the provisioning check
  unhealthy, puts the errors in `altinn.provisioning`, stops the app with Aspire's stop command and shows it
  `FailedToStart`.
- The browser tests' 403 diagnosis prints a rejection's errors; it no longer reads the Register's warnings.

**Verified 2026-12-27** with the worktree's Register and front door (`--dev-register --dev-localtest`, the rest the pin
`sha-b5652ec`) and the Aspire sample app copied as fixtures with hand-written test data: (a) an invalid national
identity number and (b) Digdir (991825827) under party 4100 with its own UUID: `studioctl run` exits 1 after 5 s and
3 s (build included) with the error, the file and the docs link, the app stopped, one registration in
studioctl-server's log and no retry; (c) the sample's own data: provisioned, `Permit` for its user. The same app (a)
started by hand: registered once by discovery, `rejected`, its route answers `503` with the error. Under Aspire 17.0.2
(the minimal AppHost with the worktree's front door under a local tag): (a) and (b) log the errors in the app's console
and the AppHost's, the app ends `FailedToStart` (error style) with the errors in `altinn.provisioning`; (c) `Running`,
`Healthy`. Suites on that stack: root 29, Register 18 (15 + the three new), authorization 39, front door 86 + the known
`FRONTEND_DIST` FAIL. Unit tests (after rebasing on main): front door 295, Aspire 279, studioctl-server 4665 (3 skipped), `CI=true go test ./...`
all ok, browser tests 163 (after the rebase). Not verified: Access Management's rejection on the stack (the pinned image
has no `notImported`; unit-tested), container mode, minimal mode under studioctl, the full Aspire stack.

Of the 47 downloaded apps' `testData.json` files (numbers only, `/home/agent/code/.handover/testdata-errors/`), 38
would fail registration as committed and 17 as edited locally on 2026-12-27; the remaining causes in the edited copies:
a seed party id, user id or user name for another party (10, the old localtest's users 1337 and 12345 and seed parties
500000 and 500700 with another UUID or person), a reference to a seed party the file does not contain (4), a service
owner's organisation under its own party id (3), a user name on two persons (2), party id `-1` (2).

**Decisions for the owner:** (1) a seed party with other field values replaces the seed's entry while the app is
registered (a tolerance) rather than being refused; (2) the Register's memory of served identifiers refuses a changed
party id/UUID for a number an earlier app (or the same app's earlier run) had, until the stack is reset; it stands in for
Access Management's database, and an alternative is the Access Management fake removing a stale party (task 76's option
1(b)); (3) unknown role codes and packages (Access Management's list) are errors for the app's own entries; (4) a
platform `400`/`422` for any artefact (metadata, texts, policy) is a rejection too; (5) a transient failure is still
retried on every discovery pass (about 3 s), without back-off.

**Pinned (2026-12-27, `sha-537b7af`).** The images workflow on `537b7af2` (run 52036484675, one job re-run) succeeded;
`tools/bump-tag.sh sha-537b7af` (22 images, the golden diff only the tags); studioctl `CI=true go test ./...` all ok and
the Aspire tests 279. Pinned check (verify-after-sync 5.2, studioctl of the pin commit, no `--dev-` flag), the
authorization suite first after `env reset`: the default stack (14 containers) authorization 39, root 29, front door 86
(the known `FRONTEND_DIST` FAIL), authentication 43, Register 18 (15 and this task's three checks: the `400` that says
so, the `422` with every error, the number served under another party), events 37, the proxy's suite 22,
`smoke/nets.sh` 22. Minimal mode: root 26, front door 103 (the known FAIL), Register 7 (this task's three checks skip:
they need the real Register's localtest API, which minimal mode emulates without it; 10 skips, 8 before),
`smoke/nets.sh` 22, the telemetry files of `localtest`, `storage` and `workflow-engine`. All equal to the last pinned
check but for the three new Register checks.

**On the pin (2026-12-27)**, with the v8 sample app (`localtest/aspire/samples/app/App`) copied as fixtures with
hand-written test data (evidence in `/home/agent/code/.handover/pin-537b7af/`):

- **Access Management's rejection** (verified): the sample's data with an unknown role code (`NOSUCHROLE`) and an
  unknown access package passes the Register and is refused by Access Management's refresh: `studioctl run` exits 1
  after 5 s (build included) with both errors, the file and the docs link, the app stopped; `GET localtest/api/apps`
  shows `rejected` with the two errors; the Register's listing is back to `seed+apps` with no app; the authorization
  suite 39 afterwards. The error for the package names it as Access Management's URN
  (`urn:altinn:accesspackage:no-such-package`), not as the file wrote it (`no-such-package`). The `notImported` branch
  could not be provoked with data the Register accepts (below), so it stays unit-tested only.
- **The suspected gap, a seed party's party id and UUID with other identifiers** (not a gap): party 512345 kept with
  another user id (42345), `ssn` and user name, and 500000 with another organisation number. The Register accepts it
  (none of the identifiers is another party's) and Access Management imports it: it updates its parties by UUID (its
  entity table showed the new identifiers under the seed's UUIDs), the refresh wrote 1 user and 3 role assignments, the
  user's decisions were `Permit` and its instantiations on 512345 and 500000 answered `201`. After `studioctl stop` the
  refresh took the seed back (8 users, 152 role assignments), the entity table showed the seed's identifiers again, and
  the authorization suite (39) and the root suite (29) passed. The validator is right to accept it; the tolerance is now
  stated in `localtest/testdata/README.md`. No validator change.
- **`studioctl run` with test data errors** (verified): an invalid national identity number, in minimal mode as a
  process (exit 1 after 3 s, build included) and in a container (exit 1 after 35 s including the first image build; the
  container removed), and on the default stack in a container (exit 1 after 4 s); each prints the error and the file,
  the front door lists the app `rejected` and forgets it within seconds of the stop. The same app with valid data in a
  container on the default stack: provisioned, instantiation `201`. A container run needs a Dockerfile at the app's
  root with a `build` stage and a final stage that copies `/app_output` (the sample has none; a two-stage one was
  added to the fixtures).
- **The Nets webhook** reaches an app on the pin: section 74.
- **A stale decision after an app** was not reproduced: section 76.

## 80. `studioctl app test`: the browser tests in the runner's container

**The owner** (2026-12-26/27): "I think I would favor a solution where the test runner hosts the fake apis on the
container network"; "Not requireing node for apps would be nice"; "Make running the tests update the custom schema for
this app". Follows tasks 72 (the runner) and 77 (fakes).

**Built (branch `app-test`).**

- **`studioctl app test [options] [TEST|FOLDER]...`** in an app's folder (default tests `browser-tests/`), against a
  running localtest-v2 stack (refused otherwise, and for an app that runs already or tests of another app). It groups
  the tests by their set of fakes (name and `env`); per group it starts the runner's image as a container on
  `localtest-v2_network` (alias `browser-tests-<org>-<app>`, the public host and its subdomains at the host gateway as
  for pdf3, the app read-only at `/work`, the results writable at `/results`, run as the developer), starts the app the
  way `run -d` does with each fake's variable (an app container: `http://<alias>:<port>/`, nothing on the host; a process
  app: `http://127.0.0.1:<free port>/` the runner container publishes on loopback only), hands over, streams the
  runner's output, stops both, copies the per-app schema beside the tests, prints a summary and exits 1 on a failure.
  The app is built once. The runner never starts the app and has no .NET, studioctl or container socket.
- **One port per fake** in both placements (the runner on the host too): a fake's address is `http://<host>:<port>/`,
  so a root-relative request works; the name as the first path segment is gone. The runner's new options:
  `--fake-port NAME=PORT`, `--fakes-listen <host>`, `--control-dir` (hand-over), `--schema-out`; `--fakes-url` is gone.
  Spec (`spec/semantics.md`: "The app", "Fakes", "Where the fakes are served", "The per-app schema"), schema
  descriptions and fixture `fakes.json` follow.
- The lint findings in `run --env` (main's six) fixed.
- Docs: browser tests README ("Without Node: `studioctl app test`", "Aspire"), the example's README, `CONVENTIONS.md`
  (host ports), studioctl's README and changelog.

**Open.**

- ~~No published runner image~~ **Published image, pending the first workflow run** (2026-12-28, branch
  `runner-image`): a matrix entry in `.github/workflows/images.yml` (`localtest-browser-tests`, amd64 and arm64), and
  the pin `tools.browserTests` in the manifest, which no group selects, so `env up` never pulls it; studioctl's and the
  Aspire package's loaders read and check it alike, the snapshot lists it under `tools` (compared by the package's
  `GoldenComparisonTests`), `bump-tag.sh` moves it with the containers' `sha-` tags, and both packages' tests require
  the same tag as the stack's. `app test` pulls it on first use; `--runner-image` and `--dev-runner` stay as
  overrides. Until the workflow has built it, the pinned tag has none: the pull fails (ghcr answers 403 for a missing
  package) and `app test` says the pin may predate the runner and names both overrides. ~~At pin time: run the
  images workflow for the commit, make the new ghcr package public, then `bump-tag.sh`~~ **Done (2026-12-28, pin
  `sha-487a06c`)**: the images workflow on `487a06cd` (run 52377317351) built `localtest-browser-tests` for amd64 and
  arm64 with the rest, the first build in CI and on amd64, no job failed or re-run. The package needed no click: an
  anonymous registry token and manifest request answered 200 for it at `sha-487a06c`, as for the 22 others (it took
  the repository's visibility). Verified on the pin below.
- ~~The image is 2.67 GB~~: 687 MB on arm64 (`node:24-bookworm-slim`, Chromium's headless shell and Playwright's
  packages for it less the X server and the CJK and Thai fonts, the runner compiled to JavaScript, production
  dependencies only). Verified with a local build on the stack: the example's five tests (4 passed, `undeclared-employer`
  failed as intended) with the app as a process and in a container, `component-library` 3 of 3, `payment-test` 3 of 3
  with the receipt PDF text checks (one earlier run of it failed a fill step once: `NiceClassification` got
  `25Klær`, the next field's text; passed on the rerun). Not verified: the amd64 build.
- **Verified on the pin `sha-487a06c` (2026-12-28)**, studioctl of the pin commit, default stack, no `--runner-image`
  or `--dev-runner`, `--ignore-https-errors` (this sandbox's proxy), the apps at monorepo `c4e645bea2` as the browser
  tests README describes: the first `app test` pulled
  `ghcr.io/ivarne-agent/localtest-research/localtest-browser-tests:sha-487a06c` (687 MB, arm64) by itself. The fakes
  example (`fakes/example/tests`, mounted below `/tests`): 4 passed, `undeclared-employer` failed as intended, exit 1,
  3 groups, with the app as a process (90 s with the pull and the app's build) and in a container (`--mode container
  --image-tag` of the host's publish output, `--skip-build`, 50 s). `component-library` 3 of 3. `payment-test` 3 runs
  as asked: 3 of 3, **2 of 3**, 3 of 3; three more: 2 of 3, 3 of 3, 3 of 3. Both failures are `cancelled-then-paid`'s
  step 3 (`action` `pay`), not the fill step seen once before (`25Klær`, not seen in these six runs): the driver's
  `pay` (`ts/src/drivers/v9.ts`) calls `page.goto(<Task_2 URL>)` when the page is not on the Nets fake yet, while the
  frontend, already on the instance after the submit, sends the browser to the fake's hosted payment page itself;
  Playwright then fails the `goto` ("Navigation … is interrupted by another navigation to
  …/localtest/api/nets/hostedpaymentpage/?pid=…", once `net::ERR_ABORTED`). A runner race, not the stack's: the
  `goto` could tolerate an interruption that lands on the provider (its loop already waits for `onProvider()`).
  Open; a fix changes the runner image (next pin). Evidence: `/home/agent/code/.handover/pin-487a06c/5c-*`.
  (Correction: the second failure was `paid`'s step 3, not `cancelled-then-paid`'s; both were the first `pay` right
  after the submit, never the one after a cancelled payment.)
- **The `pay` race and the `25Klær` fill: fixed (branch `pay-race`, 2026-12-29)**, both in `ts/src/drivers/v9.ts`
  (the v8 stub inherits both). Both reproduced with the pinned runner under CPU load (four busy loops on the four
  CPUs): 3 runs, 2 with a `pay` failure ("interrupted by another navigation to …/hostedpaymentpage"), 1 of them also
  with `NiceClassification` stored as `25Klær` and `GoodsAndServices` stored empty.
  - *`pay`, as the trace shows it*: the submit's `PUT process/next` took 2.5 s under load; the data step's polling saw
    the process on `Task_2` before the frontend had its answer, and the step ended. 20 ms later the frontend, still on
    the instance, fetched Task_2's form and the payment, posted the `pay` action and called
    `window.location.assign(<hosted payment page>)` (app frontend `PaymentProvider`: an `Uninitialized` payment starts
    by itself); the driver, not on the provider yet, issued `goto(<Task_2>)` 21 ms after that navigation began. After
    a cancelled payment there is no race: the payment is `Created` and the frontend shows its pay button and waits.
    Fix: `pay` opens the task with `goto` only when the browser is not on the instance; on it, it waits (up to 10 s,
    `FOLLOW_MS`) for the frontend to reach the task or the provider, and opens the task only if it did not follow; a
    `goto` waits for `commit` only, and the existing loop waits for the provider or presses the pay button. No error is
    swallowed. Helpers `urlOnInstance`, `urlOnTask` with unit tests (171 tests, was 165).
  - *`25Klær`*: the group (`services`, `edit.mode: onlyTable`, `editInTable`) shows the new row at once, but the add
    button's handler awaits the row's save (`useAddRow` → `waitUntilSaved`, which also waits for the save of whatever
    is typed meanwhile) and then calls `triggerFocus(row)`, which focuses the row's first input. Playwright's `fill`
    focuses its input and inserts the text in a second protocol call into whatever has the focus then; the trace shows
    `fill #servicesAndGoods-1` taking 9 ms right after the saves of the add and of "25" returned. So the focus moved
    back to `niceClassificationNumber-1` between the two calls. Fix: `ensureRow` after an add waits for the saves
    (`waitForSaved`) and then up to 3 s for the focus to be inside the row's first component.
  - The other `goto`s: `openInstance` (from `openTask`) runs only when the page is not on the task; it could still
    race a step that acts on a payment task other than `pay` right after a submit (no test does), and `signIn`'s
    `goto('about:blank')` one directly after a `pay` (none does). Not changed.
  - Verified (default stack, pinned images `sha-487a06c`, studioctl of this branch, `app test --runtime-version 9
    --dev-runner localtest/browser-tests --ignore-https-errors`, the apps at monorepo `c4e645bea2` as the README
    describes; a wall-clock recorder against the monotonic clock marked VM pauses): `npm test` 171, `tsc` clean.
    `payment-test` **15 consecutive runs, 3 of 3 each, no pause during any**: 5 idle, 5 under the four busy loops,
    4 side by side with `component-library` (both apps' tests and builds at once), then 1 idle. Before those, 6 more
    passing runs (4 idle, 2 under load); the runs a pause cut (11 of them, 10 to 15 min suspends) failed on the
    proxy's expired token below and are discarded. `component-library` 4 of 4 runs 3 of 3 (side by side). The fakes
    example once: 4 passed, `undeclared-employer` failed as intended, exit 1, 3 groups. Not verified: a v8 app (the
    driver is a stub); the runner image in CI (~~next pin~~ done, `sha-90823ae` below). Evidence:
    `/home/agent/code/.handover/pay-race/`.
  - Found on the way, **fixed locally by patch 0004, upstream draft prepared, not yet pinned**: the platform proxy
    reused an expired PlatformAccessToken after the VM was suspended. `accesstoken.Issuer.Token` (vendored
    `src/Runtime/platform-proxy`) compared `now.Before(renewAt)` with Go's monotonic reading, which does not advance
    while the machine sleeps; after a pause longer than `renewAfter` every app call through the proxy got `403`
    (Register: "IDX10223 … token is expired", ValidTo 23:28:44 at 23:39:43) until the proxy was restarted; a laptop
    that sleeps with the stack up hits the same. `components/platform-proxy/patches/0004-wallclock-renewal.patch`
    stores the renewal time as Unix seconds and compares `now.Unix()` with it, so renewal is decided on the wall clock
    (first as `Round(0)` on `now`, changed to Unix seconds on the owner's suggestion; 2026-12-29, branch
    `fix/proxy-wallclock-renewal`). The same diff is the local altinn-studio draft branch
    `fix/platform-proxy-wallclock-renewal`, not pushed and without a pull request until the owner approves
    ([`localtest/upstreaming/platform-proxy.md`](localtest/upstreaming/platform-proxy.md), phase 1). No other
    instance in the proxy (the certificate's validity compares with times parsed from it, which have no monotonic
    reading). The pinned images (`sha-90823ae`) still have the bug until the images workflow builds this patch and
    `bump-tag.sh` pins it. Evidence: `/home/agent/code/.handover/proxy-wallclock/`.
- **Pinned `sha-90823ae` (2026-12-29) and verified on the pin**: the runner image with both fixes, built by CI. The
  images workflow on `90823ae3` (run 52427964994) succeeded with no failed or re-run job (23 images on amd64 and arm64
  and their manifests, 69 jobs). `tools/bump-tag.sh sha-90823ae` (23 images; the golden diff is only the tags, 105
  lines as at the last pin); every package answered an anonymous token and manifest request with 200. Since
  `487a06cd` only `localtest/browser-tests/` (the driver, its tests and docs), TODO and docs changed, so the check was
  reduced to the pinned stack (studioctl of the pin commit, no `--dev-` flag): default root 29 (1 skip), front door 86
  and the known `FRONTEND_DIST` FAIL, platform-proxy 22; minimal root 26 (4 skips), all equal to the baseline. With
  `app test --runtime-version 9 --ignore-https-errors` and **no** `--runner-image` or `--dev-runner`, the apps at
  monorepo `c4e645bea2` as the browser tests README describes: the first run pulled
  `ghcr.io/ivarne-agent/localtest-research/localtest-browser-tests:sha-90823ae` by itself. `payment-test` **10
  consecutive runs, 3 of 3 each**: 5 idle (70 s with the pull, then 47-49 s), then 5 under four busy loops (61-63 s);
  no wall-clock jump during any run (the recorder against the monotonic clock), so no proxy restart; neither
  "interrupted by another navigation" nor `25Klær` in any output. `component-library` 2 runs, 3 of 3 each. The fakes
  example: 4 passed, `undeclared-employer` failed as intended, exit 1, 3 groups, with the app as a process (52 s) and
  in a container (`--mode container --image-tag` of the host's publish output, `--skip-build`, 50 s). Studioctl
  `CI=true go test ./...` 37 packages ok, Aspire tests 300, `npm test` 171, `tsc -p .` clean. Not run: the other
  suites of 5.2 (no component image changed), a v8 app, the amd64 image on a machine (CI built it; this one is
  arm64). Evidence: `/home/agent/code/.handover/pin-90823ae/`.
- **The proxy's CA in the runner's Chromium**: behind a TLS-intercepting proxy `--ignore-https-errors` is needed for
  app-dist's frontend; the stack's way (`STUDIO_CA_BUNDLE` imported into Chromium's NSS store, as pdf3 does) needs
  `certutil` in the image.
- **Aspire**: the equivalent resource is described in the browser tests README ("Aspire"); not built.
- ~~Two concurrent `app test` runs of one app share the container name and alias~~: a second run of an app is
  refused while one runs (a lock file per app below studioctl's home); verified with a second run refused and another
  app's run beside the first. Two studioctl homes on one container engine are not covered (one stack per engine).

## 81. A development `PaymentsCallback` code for apps

Follow-up of task 74's pinned check (2026-12-27): the Nets fake delivered its webhook to the app, which answered `500`
"AppCodes:PaymentsCallback is not configured". The owner's decision: the runners give apps a development value.

**What app-lib reads** (altinn-studio `c4e645bea2`, app-lib-dotnet `v8.12.15`): `AppCodesSettings.PaymentsCallback`, a
list of `{Id, Code, IssuedAt, ExpiresAt}`; `NetsWebhookSecretProvider` derives the webhook's `Authorization` from the
code (SHA-256, hex) when it registers the hook and validates the incoming one against every code. The platform injects
it as the operator's `app-codes.json` in the app's secrets mount (`src/Runtime/operator/.../appcodesync`, all three
kinds). app-lib 9 (main and the released `9.0.0-preview.20`) binds `AppCodes` from that file only
(`BindProvisionedSecret`), so an app's own appsettings cannot set it. app-lib 8 binds the `AppCodes` section of its
configuration and adds the secrets directory's JSON files to it only outside Development
(`WebHostBuilderExtensions.AddRuntimeConfigFiles`), above its appsettings files.

**Built (branch `paycode-authzrefresh`).**

- Both runners write a `PaymentsCallback` code (`local-dev`, `LOCAL-DEV-ONLY-payments-callback-secret`, valid
  2020-2999) into the development `app-codes.json` beside the workflow engine's, before every run, v8 and v9, process
  and container (studioctl `appsecrets.WriteDevelopmentAppCodes`, its golden file regenerated; Aspire
  `AppSecrets.DevelopmentAppCodes`, byte-equal by the existing test). Not in the manifest: the app codes are the
  appsecrets golden file both runners are held to, as for the workflow engine's code.
- `v8 compatibility:` a v8 app also gets the code as `ASPNETCORE_AppCodes__PaymentsCallback__0__{Id,Code,IssuedAt,ExpiresAt}`
  (studioctl `appsecrets.V8PaymentsCallbackDefaults` in `addV8Defaults`, Aspire `AppSecrets.V8PaymentsCallbackDefaults`
  in `AppEnvironment.Build`; the golden `cases` and the snapshots regenerated, every v8 case with the four variables).
  ASP.NET Core reads `ASPNETCORE_`-prefixed variables into the host configuration, the lowest-ranking source of the
  app's configuration, so **an app's own code wins**: in `appsettings.json`, `appsettings.{Environment}.json`, an
  unprefixed variable or the shell (checked in a real `WebApplication.CreateBuilder` in Development, Staging and
  Production, `PaymentsCallbackCodeTests`). Outside Development a v8 app reads the file as well, which ranks above its
  appsettings, as in a cluster. A v9 app gets no variable (it would not read one).
- Tests: Go `TestV8PaymentsCallbackDefaults_AreTheFilesCode`, `TestTheV8PaymentsCallbackCodeIsADefaultTheShellOverrides`;
  Aspire `PaymentsCallbackCodeTests` (8). Docs: `CONVENTIONS.md` ("What the app runner pushes"), the front door README
  (Nets), the package README, studioctl's changelog, `upstreaming/app-lib-payments.md` (app-lib 8 reading the file in
  Development would remove the variables).

**Verified on the stack (2026-12-28, studioctl of the branch, pinned images `sha-537b7af`, default stack).**

- **v8** (the Aspire sample, app-lib 8.12.15, Development): a payment created at the fake with a hook on an instance's
  `nets-webhook-listener` and the code's derived secret, marked paid: the app logged "Received valid Nets webhook
  callback" (the same hook with a wrong secret: `401`). It then answered `500`
  "Payment process task configuration is not valid: PaymentDataType is missing": the sample has no payment task.
- **v9** (`payment-test` of monorepo `c4e645bea2`, the two changes the browser tests README names): the browser test
  `paid.json` passes, but **no webhook**: app-lib registers none in Development (the fake's `webhookDeliveries` empty).
  With the gate removed by hand in a throwaway checkout (`if (!_env.IsDevelopment())`, verification only): the webhook
  reached the app at once, the secret validated, the app set its `paymentInformation` to `Paid` (read back: `Paid`,
  Nets' payment id), then its `process/next` with action `confirm` as the service owner got `403` from the PDP and the
  listener answered **`500`** ("Failed to advance process … Status code: 403"); the test still passed (the browser's
  return advanced the process). **The next gap is `payment-test`'s policy**: the service owner has `write`, not
  `confirm`, on `Task_2` (rule 3 names REGNA and DAGL only), and app-lib's webhook handler confirms as the service
  owner; production would refuse it the same way. With a rule giving `[ORG]` `confirm` added by hand (verification
  only), all three payment tests passed and every webhook was answered **`200`**, the webhook's `process/next` `200`
  ("Authorization result: True"), so the webhook, not the browser, ended the payment task.
- Evidence: `/home/agent/code/.handover/paycode-authzrefresh/a-*` (the throwaway diff in
  `a-verification-only-altinn-studio.diff`).

**With the pin `sha-487a06c` (2026-12-28).** Runner code, in no image; on main with the pin commit, whose studioctl
`CI=true go test ./...` and Aspire tests (300) pass. Not re-run on the pinned stack beyond `payment-test` (section 80).

**Not verified:** a v8 app with a payment task on the stack (no such app outside the private ones; the v8 path is the
variables, shown valid above); the Aspire package on the stack (its code is the same golden bytes and variables,
unit-tested); a container run on the stack (the file is in the mounted secrets directory, as for the workflow
engine's code; the snapshots cover the variables); an app started by `dotnet run` that reads `studioctl app env`
(app-lib 8 maps `ASPNETCORE_AppCodes__…` to `ASPNETCORE_AppCodes:…` there, so it gets no code that way).

**Open for the owner.**

- app-lib's `IsDevelopment()` gate on the webhook registration (task 74; `upstreaming/app-lib-payments.md` proposes
  `NetsPaymentSettings:WebhooksEnabled`): until then no app registers a webhook on the stack, so the code is used only
  outside Development.
- The webhook's `process/next` as the service owner needs `confirm` on the payment task in the app's policy:
  `payment-test`'s (and the Studio template's, not checked) lacks it. Upstream: the policy template or app-lib's
  handler (an app-lib action the service owner is granted).
- `NotificationCallback` (notification conditions) gets no development code; no local counterpart calls it yet.

## 82. The front door refreshes the PDP's caches

Follow-up of task 76's pinned check: stale "not allowed" decisions after an app's test data changed; Authorization
caches party lookups (`RegisterService`, a hard-coded 10 minutes), delegation changes (`DecisionController`, 5
minutes) and profiles, roles and packages, main units and key roles (one minute, the fake's minimum); the front door
never called `authorization/api/localtest/refresh`.

**What the endpoint clears** (`components/authorization/fakes/Controllers/LocaltestDecisionController.cs`,
unchanged): `MemoryCache.Compact(1.0)` on the host's one `IMemoryCache`. Every cache named above, and the policy and
resource-registry caches, are entries of that cache with priority `High` (`RegisterService`, `DecisionController`,
`AccessManagementWrapper`, `ContextHandler`, `PolicyRetrievalPoint`, `ResourceRegistryWrapper`); `Compact` removes
every entry but `NeverRemove`, which nothing uses. So it covers them all and needed no change; no Authorization file
changed (the component's README line on caching only).

**Built (branch `paycode-authzrefresh`).** Step 4b of the front door's provisioning, `IProvisioningTarget.RefreshAuthorization`:
after Access Management's refresh (the PDP reads roles and packages from it), also at the end of a deprovisioning and
of a rejection's rollback. Any answer but success fails the provisioning as the platform's failure (`failed`, `502`,
retried on the next registration; the exception carries no status code, so a `400`/`422` is not read as a rejection);
a failed deprovisioning still removes the route. Minimal mode skips it (the emulated PDP reads the store on every
decision). Five front door tests (a `500`, `400` and `422` refresh fail and a retry succeeds; a PDP without an address;
a failed refresh on deprovisioning); the existing call lists extended. Both runners provision through the front door,
so Aspire gets it too. Docs: root README (step 4b, the caches table, the Aspire suites), the front door README,
`verify-after-sync.md` 6.6, the Authorization README.

**Verified on the stack (2026-12-28).** Reproduction (`repro.sh` in the evidence): the Aspire sample as two fixtures,
user 20001 with `DAGL` on 520100 (`fix-with`) and without it (`fix-without`); a decision for `instantiate` on 520100
right after `fix-with` started, then `stop`, `run` of `fix-without`, probes every 2 s, and back.

| Front door | `fix-with` → `fix-without` (Permit → NotApplicable) | `fix-without` → `fix-with` (NotApplicable → Permit) |
| --- | --- | --- |
| pinned `sha-537b7af` | still `Permit` 57.6 s after `fix-without` was provisioned (62 s after the caching decision) | still `NotApplicable` 57.1 s after `fix-with` was provisioned |
| the branch (`--dev-localtest`) | `NotApplicable` at the first probe (0.1 s) | `Permit` at the first probe (0.0 s) |

Also: 1 s after `stop` alone the decision was `NotApplicable` (the deprovisioning's refresh). Suites on that stack
(`--dev-localtest`, the rest pinned): authorization 39 (1 skip), root 29 (1 skip), front door 86 + the known
`FRONTEND_DIST` FAIL, `smoke/nets.sh` 22; minimal mode with `--dev-localtest`: root 26 (4 skips), the sample provisioned
`succeeded`. Unit tests: front door 307 (302 + 5). Evidence: `/home/agent/code/.handover/paycode-authzrefresh/b-*`,
`default-*`, `minimal-*`.

**Not verified:** a failed refresh on the stack (unit-tested); the Aspire package's stack (same front door); Access
Management's own caches (none showed: the decision followed at once); task 76's three-minute stale answer, never
reproduced, whose candidates (the 10- and 5-minute PDP caches) the refresh now clears.

**Pinned (2026-12-28, `sha-487a06c`) and verified on the pin**: `repro.sh` with the published front door (studioctl of
the pin commit, default stack, no `--dev-` flag), two runs: `fix-with` → `fix-without` `NotApplicable` at the first
probe (0.0 and 0.1 s after `run` returned), `fix-without` → `fix-with` `Permit` at the first probe (0.1 s in both).
Evidence: `/home/agent/code/.handover/pin-487a06c/5a-repro*.txt`.

## 83. altinn-auth vendor sync for the PDP's platform access token

The owner asked for a test of Altinn/altinn-storage#1253 (Storage requires a platform access token from Authorization
on `process/authinfo`) against the merged Authorization change. That change is Altinn/altinn-auth#5325 (merged
2026-12-17 as `d4b0d58`; #5224, which the Storage pull request named, was closed unmerged), so the altinn-auth group
was synced to it.

**Done (2026-12-28).** `vendor-sync.py sync altinn-auth --to d4b0d58`: Authorization, Authentication, Access
Management and Resource Registry move together from `189fab6`, 33 upstream commits, no conflicts in the site files.
The four Dockerfiles take upstream's new base-image digests and name the framework on publish (`-f net10.0`, since
upstream now sets `TargetFrameworks`); Authentication's vendor also carries `src/Stylecop.json` and
`src/Altinn.ruleset`, which its build now needs. `vendor-sync.py check altinn-auth`: ok for all four.

**Verified with locally built images on the default stack:** root 29, authorization 39, authentication 43,
resource-registry 43, events 37, notifications 64, profile 52, platform-proxy 22, register 18, shared 13, all without
failures. The PDP's call to Storage carries a `PlatformAccessToken` header (issuer `platform`, app `authorization`),
and today's Storage answers 200. With the Storage pull request applied to the vendored Storage (test only, not on
main): authorization 39, root 29, front door 86 plus the known `FRONTEND_DIST` failure; without credentials the
endpoint answers 401.

**Pinned (2026-12-28, `sha-487a06c`).** The images workflow built the four changed Dockerfiles on amd64 and arm64
without a failure. `tools/bump-tag.sh sha-487a06c` (23 images: the 22 containers and `tools.browserTests`; the golden
diff only the tags). Pinned check (verify-after-sync 5.2, studioctl of the pin commit, no `--dev-` flag, after `env
reset`; the default stack's 14 containers up in 34 s with the pulls), the authorization suite first: authorization 39,
root 29, front door 86 (the known `FRONTEND_DIST` FAIL), authentication 43, register 18, events 37, platform-proxy 22,
`smoke/nets.sh` 22, resource-registry 43, notifications 64, profile 52. Minimal mode: root 26 (4 skips), front door 103
(the known FAIL), register 7 (10 skips), `smoke/nets.sh` 22, the telemetry files of `localtest`, `storage` and
`workflow-engine`. Every count equal to the baseline, no other failure. The PDP's request to Storage, captured in the Authorization container's network namespace while the authorization
suite ran: both `GET …/process/authinfo` carry a `PlatformAccessToken` (issuer `platform`, `urn:altinn:app`
`authorization`, audience `platform.altinn.no`; answered `404` for the suite's unknown instance and `200`). Evidence:
`/home/agent/code/.handover/pin-487a06c/5d-capture.txt`, `default-*`.

**Not run:** the access-management-ui group.

**Open.** Storage's side arrives with a Storage sync once Altinn/altinn-storage#1253 is merged.

## 84. Aspire: an app is healthy only once it is provisioned

Branch `aspire-waitfor` (2026-12-28). The owner: "If a simple and robust solution can be found, the app should not
show as green until its testData has been deployed." Evidence in `.handover/aspire-waitfor/` (outside the repository),
the experiment AppHost in `localtest/aspire/samples/app/AppHostWaitFor/` (the default stack, the v8 sample, a probe
that `WaitFor`s the app and one that `WaitForStart`s it, a timeline of every snapshot of the app).

**What Aspire 17.0.2 does** (source at `microsoft/aspire` `v17.0.2`, commit `5c94a63`, the package's NuGet commit):
`WaitFor` and `ResourceNotificationService.WaitForResourceHealthyAsync` wait for `Healthy` and then for the
`ResourceReadyEvent` subscribers to finish (`ResourceNotificationService.cs` `WaitUntilHealthyAsync`,
`WaitForResourceHealthyAsync`); the ready event fires once per start, on the first healthy round
(`Health/ResourceHealthCheckService.cs` 175 to 181), and the snapshot gets it only after its subscribers are done (255
to 290). Health checks run 1, 2, … 5 s apart while a running resource is not healthy and 30 s apart once it is (19 to
20, 222 to 226), and every round's per-check reports are published to `WatchAsync` subscribers (196 to 206), ready or
not. So, observed in three runs before the change: `WaitFor(app)` already released only after the provisioning (task
76's "WaitFor alone does not cover the window" was wrong), but the app showed `Healthy` (green) for the provisioning's
length (0.8 to 0.9 s, 4.7 s on new containers, 9 s with an experiment-only 8 s delay).

**Done:** the app's `app_provisioning` check provisions it once the app's HTTP check has passed in the round before (read
from the resource's published health reports), waits for the `PUT`, and is healthy only when it succeeded; unhealthy
and retried each round after a platform failure; unhealthy and never retried after a rejection (the app is stopped and
`FailedToStart`, as before, and never green); degraded after `deprovision`, without registering again until `provision`
or a restart. No ready-event subscriber any more; `ProvisionWhenReady = false` keeps the old ungated check and leaves
the registration to the `provision` command. Cost: one unhealthy interval, 2.0 s in each of three runs (1 to 5 s). Six
new tests (285). Verified on a running AppHost: three runs, the resource's first `Healthy` snapshot and the
`WaitFor` probe's start within 10 to 20 ms of the provisioning's `succeeded`; a copy of the sample with an invalid
national identity number never healthy, stopped, `FailedToStart`, its dependent never started; `deprovision`,
`provision` and `restart` through the Aspire CLI (green again only after the restart's provisioning). A first run found
that the health check's services are a scope that ends with the round, so the stop after a rejection failed
(`ObjectDisposedException`); fixed by resolving the services before the stop starts.

**Done: the 401 after provisioning** (branch `testuser-cache`, 2026-12-28). The front door cached the Register's test
users for 5 s (`localtest/localtest/IdPorten/TestUsers.cs`), so a sign-in asked within 5 s before step 1 posted the
app's test users answered `404` "No test user with userId …" until the cache expired, and the app answered the
instantiation without a token `401`. Now the provisioner tells its host after every write to the Register's test data
(step 1, a deprovisioning's removal, a rejection's rollback; also when the write failed, since it may have landed):
`LocaltestProvisionerOptions.TestDataChanged`, which the front door sets to `TestUsers.Invalidate`. The cache keeps a
generation counter: `Invalidate` increments it, a fetch records the generation it started in, and a cached list is
served only while its generation is current, so a fetch that started before the write and ends after the invalidation
stores a list nobody is served (no lock between the provisioning and the sign-in). The callback rather than an
invalidation at the end of `AppProvisioning`: it holds for any target, also minimal mode with the Register not emulated,
and the cache is never older than the last write. Minimal mode with the emulated Register reads the store uncached and
needed nothing. No other front door cache holds provisioned data (the routes are the source of truth; the service-owner
list is the CDN's; the authorization codes, tokens and the emulated Register's failed-lookup counter are not caches of
it). Five front door tests (312): read once within 5 s, `Invalidate` re-reads, the race (a read held in the Register
while the provisioning invalidates: neither it nor a read waiting behind it serves the old list), provisioning and
deprovisioning through the API, a rejection's rollback after a read during the provisioning; the race test fails with
an invalidation that only clears the field, the others without the invalidation.

Measured on the default stack (studioctl, `--dev-localtest`, the v8 sample `ttd/testapp`, user 20001), a probe signing
in and instantiating about every 0.13 s while `studioctl run -d` registers the app, each try also reading the listing
first, so "after `succeeded`" needs no clock. Main's front door, 7 runs with the app deregistered before each: tries
started after the listing showed `succeeded` and still failing with `404`/`401` in 4 runs (12, 5, 2, 6 tries; the last
failure up to 1.3 s after `succeeded`, the first success up to 1.4 s after; three more runs with the app kept
registered: 0, 4 and 14 tries, up to 1.6 s). The branch, 8 runs: no sign-in failure after `succeeded` (31 to 43 tries
each); minimal mode, 1 run: none (53 tries). Under the experiment AppHost (`AppHostWaitFor`, the branch's front door
image tagged as a `sha-` pin, 3 runs, new containers then reused): the `WaitFor` probe's first instantiation `201` in
every run, 60 of 60 tries, while the `WaitForStart` probe had last read the list (user unknown) 2.0 to 2.9 s before `succeeded` each time, so main's cache would have hidden the user for another 2.1 to 3.0 s. Suites
on the default stack (`--dev-localtest`): root 29 (1 skip), front door 86 and the known `FRONTEND_DIST` FAIL; minimal
mode (`--minimal --dev-localtest`): root 26 (4 skips). Evidence: `/home/agent/code/.handover/testuser-cache/`.

**Done: the platform proxy's 1 s app list** (branch `proxy-applist`, 2026-12-28). With sign-in working during the
provisioning, 2 of the 8 runs above showed one `403` from the app on the first try after `succeeded`: the platform proxy
refused the app's `register/api/v1/parties/partylist` ("The platform proxy forwards only requests from apps it can
identify", `unknown_service_account`), because its fake clientset read the front door's apps only every second
(`localSyncInterval`) and learned the app 103 and 218 ms after `succeeded`. Now the localtest build's `identifier` (new
patch `0003-identifier-seam.patch`: `start` passes `identifier(apps, keys)` to `proxy.New`, the `!localtest` file returns
`apps`) asks upstream's `identity.Apps` and, only for an unknown service account, waits for a read of the front door's
list that started after the request came, then for the informers to hold the account and its key Secret, and asks again;
an account the fresh list lacks is refused as before. One read runs at a time (the periodic one included), waiting
callers share it, and a forced read starts at most every 100 ms, so unlisted callers cost the front door at most ten
extra reads a second. Chosen over holding the front door's `succeeded` until the proxy knows the app: that would tie
both runners' provisioning to one component's cache and a new way to ask it, and minimal mode has no proxy (the front
door emulates its route, which follows the registrations directly). Deprovisioning unchanged: the route answers `404`
as soon as the `DELETE` returns (5 of 5), so a removed app's calls never reach the proxy, which drops the account at its
next periodic read (0.4 s after the `DELETE` returned in the one timed case; at most 1 s). Five new fake tests (an app
registered since the last read identified on its first request with its key from one read; an unlisted caller refused
after one read, other outcomes read nothing; 100 concurrent callers, half new app half unlisted, all right with at most
2 reads, and unlisted callers for 300 ms within one read per spacing; a read that started before the request does not
decide it; the periodic and forced syncs under `-race`); each mutation (no forced read, joining any read in flight, no
spacing) fails at least one, while the wait for the key Secret's informer is not caught (timing). `go-test.sh` both
builds; `vendor-sync.py check platform-proxy` ok, 3 patches apply.

Measured on the default stack (studioctl `--dev-localtest`, the probe and app as above, the app stopped before each run):
main's proxy (`sha-537b7af`), 8 runs: no failure after `succeeded` (25 to 41 tries each), but the proxy learned the app
only 0.2 to 2.8 s before `succeeded` and refused the app in 6 runs while it was still provisioning (11 tries, the
app's `partylist` call `403` in its log), so whether the window outlasts `succeeded` depends on the provisioning's
length (2 of 8 earlier today, 0 of 8 now); registering an app by hand and calling its route right after the `PUT`:
`403` 26 of 30. The branch's proxy (`--dev-platform-proxy`), 10 runs: no non-`201` after `succeeded` (42 or 43 tries
each, 424), no `403` during the provisioning either, no non-2xx platform call in the app's log; the proxy learned the
app 0.3 to 0.5 s before `succeeded` (the app's own first calls forced the read); by hand `200` 30 of 30, the first call
12 ms median against 1 ms. Remaining window after `succeeded`: none observed; before it, sign-in `404` "No test user"
and the app's `401` until step 1 has written the users (expected). Suites on that stack: platform proxy 22, root 29 (1
skip), front door 86 and the known `FRONTEND_DIST` FAIL. Minimal mode not rerun (no proxy container there; nothing
changed for it). Evidence: `/home/agent/code/.handover/proxy-applist/`.

**Pinned (2026-12-28, `sha-487a06c`) and verified on the pin** (the front door's cache and the proxy's app list are in
the images; the package's health check is runner code). Studioctl of the pin commit, no `--dev-` flag, the scripts of
`proxy-applist` (copied to the evidence):

- Sign-in and first instantiation after `succeeded`, default stack, 6 runs: by the listing, 250 tries started after
  it showed `succeeded` (40 to 42 per run), none failed; the first such try `204`/`201` in every run. The proxy learned
  the app 0.30 to 0.65 s before `succeeded`, no refusal in its log, no `403`. Minimal mode, 1 run: 52 tries, none
  failed. (Run 6 and the minimal run each have one try whose start the host's clock puts 34 and 153 ms after `at`
  that failed `404`/`404`; its own listing read before it showed no app, so it ran before `succeeded`.)
- Registering by hand and calling the proxy route right after the `PUT` (`direct.sh`): `200` in 30 of 30.
- The experiment AppHost `AppHostWaitFor` on the pin (the package reads the same manifest; Aspire 17.0.2, Podman),
  3 runs (new containers, then reused): the app's first `Healthy` snapshot 12, 7 and 5 ms after the provisioning's
  `succeeded`, never before (`null`, `Unhealthy`, then `Healthy`); the `WaitFor` probe started 16 to 34 ms after
  `succeeded` and its first instantiation was `201`, 60 of 60 tries `204`/`201` in each run. In the runs on reused
  containers the `WaitForStart` probe got `503` "Component not answering" before the provisioning: the reused front
  door still held the previous AppHost's route (the package's README: nothing is deregistered when the app stops).
- Aspire tests 300, front door tests 312, studioctl `CI=true go test ./...` all ok.

Evidence: `/home/agent/code/.handover/pin-487a06c/5b-*`, `5e-aspire-*`.

