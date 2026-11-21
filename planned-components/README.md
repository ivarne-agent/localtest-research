# Planned components

Plans and research for the localtest stack that runs vendored production code. What is built is described by
[`../localtest/README.md`](../localtest/README.md), [`../localtest/CONVENTIONS.md`](../localtest/CONVENTIONS.md) and
the component READMEs; what we propose upstream is in [`../localtest/upstreaming/`](../localtest/upstreaming/README.md);
task status is [`../TODO.md`](../TODO.md). What stays here is open or deferred work, and the analysis of upstream's
code that the implementation and the upstream proposals rest on. Background research is in
[`../localtest-components/`](../localtest-components/).

Corrections the plans' own status lines may not cover: groups imply nothing (manifest v2, task 27): a group names its
root containers and starts what they depend on, so where a plan says "`correspondence` implying `dialogporten`",
`--with correspondence` now starts Dialogporten's WebApi, Service host and Redis, not the GraphQL host or the adapter.
Database roles, databases and passwords are localtest's init scripts with passwords generated per installation (tasks
60 and 62): a static role password or a `LocaltestDatabase` fake in a plan is history
([`../localtest/CONVENTIONS.md`](../localtest/CONVENTIONS.md#the-manifest)). A fake that a 3-4 line directive can
replace is the directive (task 63).

## Open or deferred

| Plan | Status |
| --- | --- |
| [`studioctl-integration.md`](studioctl-integration.md), [`studioctl-integration-options.md`](studioctl-integration-options.md) | The `localtest-v2` runtime is built in [`../localtest/studioctl/`](../localtest/studioctl/UPSTREAM.md) and proposed upstream; the move into the monorepo, its images, CI, the rollout and the rest are task 13 (unapproved) |
| [`egress-control/README.md`](egress-control/README.md): apps declare the hosts they call, localtest enforces and records them | **Plan**, task 45 (2026-10-23); phase 1 is task 46 (brief drafted); not built |
| [`minimal-emulation/README.md`](minimal-emulation/README.md): minimal mode, the rest emulated in the localtest container | Phases 1 and 2 **built** (tasks 35 and 37; [`../localtest/localtest/Emulation/`](../localtest/localtest/Emulation/README.md)); the page is the spec, phase 3 and the risks of its section 8 are open |
| [`aspire/README.md`](aspire/README.md), [`aspire/aspire.md`](aspire/aspire.md), [`aspire/https.md`](aspire/https.md) | The hosting package is **built** ([`../localtest/aspire/Altinn.App.Aspire/`](../localtest/aspire/Altinn.App.Aspire/README.md)); kept: the app side and the open questions about Aspire as a supported way in, and the HTTPS research (task 23) for the HTTPS mode, task 24 (unapproved) |
| [`inspection-gui/README.md`](inspection-gui/README.md) | **Deferred**: task 8 (2026-10-20), pending the owner's decision after task 17 |
| [`admin-running-services/README.md`](admin-running-services/README.md) | **Research done**, task 17 (2026-10-20); its recommendation (build task 8, do not reuse admin) stands, task 8 stays deferred |

## Implemented, kept for the analysis

| Plan | What it still holds |
| --- | --- |
| [`mvp-vendoring-model.md`](mvp-vendoring-model.md) | The vendoring model as applied: the build mechanics, directive sites, copies with `vendor/UPSTREAM.md`, where the model was bent |
| [`service-discovery.md`](service-discovery.md) | The components' call sites before task 40, the registration's behaviour, the per-component settings, the port and health changes still open |
| [`access-management-ui/plan.md`](access-management-ui/plan.md) | The reading of the Access Management GUI's code: outbound calls, the `amui` token, routes, hard-coded hosts, cookies, the system resources' policies, links |
| [`register/production-register-analysis.md`](register/production-register-analysis.md) | Production Register |
| [`authentication/production-authentication-analysis.md`](authentication/production-authentication-analysis.md) | Production Authentication |
| [`access-management/production-access-management-analysis.md`](access-management/production-access-management-analysis.md) | Production Access Management |
| [`profile/profile.md`](profile/profile.md) | Production Profile: API, callers and dependencies |
| [`notifications/notifications.md`](notifications/notifications.md) | Production Notifications |
| [`correspondence/correspondence.md`](correspondence/correspondence.md), [`correspondence/party-ids.md`](correspondence/party-ids.md) | Correspondence's consumers and production behaviour; the party-id rule (fixed upstream in #2157) |
| [`receipt/receipt.md`](receipt/receipt.md) | How the production receipt app works |
| [`dialogporten/README.md`](dialogporten/README.md) | Index of the Dialogporten, adapter, Arbeidsflate, Resource Registry and shared-prerequisites research |
