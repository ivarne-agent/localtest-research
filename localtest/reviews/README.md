# Reviews of the localtest components

Reviews of how each component is "localtestified": the vendored production code and its fidelity to upstream, the
directive sites, the Dockerfile against upstream's, what the fakes replace, what a developer sees differently from
production, and findings. One file per component, newest status at the top of each. Fixed findings are removed; a
dated note at the top of each review says what was removed and what later tasks changed.

| Component | Review | State |
| --- | --- | --- |
| Storage | [`storage.md`](storage.md) | Reviewed and fixed 2026-10-19 (re-pin, Dockerfile mirrors upstream); open: upstream's vulnerable `System.Security.Cryptography.Pkcs` |
| Register | [`register.md`](register.md) | Reviewed and fixed 2026-10-19/20 (Dockerfile, Profile authorization, `userType` at load) |
| Authentication | [`authentication.md`](authentication.md) | Reviewed 2026-10-19; identity fakes moved to the localtest app 2026-10-20 |
| Localtest app | [`localtest-app.md`](localtest-app.md) | Reviewed 2026-10-20; handled except `HEAD` on most endpoints and a WebSocket test |
| Authorization (PDP) | [`authorization.md`](authorization.md) | Reviewed 2026-10-20; all findings handled |
| Access Management | [`access-management.md`](access-management.md) | Reviewed 2026-10-20; all findings handled (two documented as known gaps) |
| Events | [`events.md`](events.md) | Reviewed 2026-10-20; all findings handled (one, a future partition conflict, kept to re-check on each sync; 6 and 8 fixed 2026-12-25) |
| Test apps (monorepo `src/test/apps`) | [`test-apps.md`](test-apps.md) | Checked 2026-10-21: 8 of 13 policies fail the Resource Registry's `policy/rules` and `policy/rights` (one template `delete` rule); test data valid. Not fixed here, for upstream |
| Cookies with `Secure` across the stack (task 21b) | [`cookies.md`](cookies.md) | Inventory 2026-10-21: one cookie policy in Authentication's `fakes/`, a third Arbeidsflate patch; app routes keep the front door's stripping (app-lib's `keepAlive`) |
| Application Insights to OpenTelemetry (task 53) | [`otel/README.md`](otel/README.md) | Per service, 2026-10-26: the upstream change for "OTLP when the endpoint is set" and the localtest change |

## Research reports

| Report | State |
| --- | --- |
| [`2026-10-23-memory.md`](2026-10-23-memory.md) | Task 38: memory per container and host process for each stack configuration, with raw snapshots in [`memory/`](memory/) |
| [`2026-10-23-app-maskinporten.md`](2026-10-23-app-maskinporten.md) | Task 43: how the apps' Maskinporten clients decide, and the switch to the proper fakes (TODO.md task 67) |
| [`2026-10-23-egress-domains.md`](2026-10-23-egress-domains.md) | Task 44: static inventory per process (monorepo app, browser as a CSP, pdf3, workflow engine, components), enforcement options, capture scripts in `../tools/egress/`; phase 2 (observed on the stack) done 2026-10-24, captures in [`egress/`](egress/). Input to egress control (tasks 45, 46) |
| [`2026-10-24-maskinporten-pr92.md`](2026-10-24-maskinporten-pr92.md) | Task 47: altinn-apiclient-maskinporten#92 against our change; #92 merged and released in 10.2.0 |
| [`2026-12-25-goal-alignment.md`](2026-12-25-goal-alignment.md) | Misalignments with the two goals (the same containers as production with different config; studioctl and Aspire as equivalent options): 24 findings and 6 on the runners, each with how far it was checked, and the decisions for the owner |

## Across components

- **Dockerfiles.** Storage, Register, Authentication, Authorization and Access Management mirror the upstream image
  definition (pinned digests, non-root user, the same steps; deviations marked `localtest:`); for Access Management
  that is the release image built through `docker-bake.hcl` from the shared `containers/` files. Events followed on
  2026-10-20 as well. The workflow engine is no longer vendored (task 58, 2026-10-27: studioctl runs the monorepo's
  `tt02` image).

- **HEALTHCHECK** lines are dead everywhere: podman builds OCI images, which drop them. Both runtimes check each
  container's health path from inside the stack's network; see [`../CONVENTIONS.md`](../CONVENTIONS.md#port-and-health).
- **Re-pinning.** Authentication, Authorization and Access Management vendor the same `Altinn/altinn-auth` commit and
  share libraries, so they are re-pinned together (`3d518103` since 2026-10-20; `../tools/vendor-sync.py` since task 58).
- **Sync instructions** (`vendor/UPSTREAM.md`) exist for every vendored component.
- **`ASPNETCORE_ENVIRONMENT=Development`** everywhere, for http metadata and local queues: developer exception pages,
  Debug logging (Authorization and Events default to Information in their images), Swagger.
- **Internet.** Authentication's `exchange/maskinporten` (org code), Storage's Studio and metrics endpoints and pdf3's
  fonts and logo read from `altinncdn.no`. A local copy served by the localtest app would remove that; task 3 (a local
  altinncdn.no) was decided against on 2026-10-20.
- **Profile.** Production Profile is its own component (`../components/profile/`, task 14); Authentication,
  Authorization and Access Management call it with their production Profile clients.
