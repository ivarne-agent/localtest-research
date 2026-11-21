# Dialogporten, the Dialogporten adapter and Arbeidsflate: research

Research of 2026-10-20 for vendoring the components an end-user inbox needs. All of it is implemented (tasks 2, 4, 5,
9, 10 and 11 in `TODO.md`); the component READMEs under [`../../localtest/components/`](../../localtest/components/)
describe what runs, and [`../../localtest/upstreaming/`](../../localtest/upstreaming/README.md) what we propose
upstream. The plans have been cut down to the analysis of upstream's code that those documents rest on.

| Report | What it still holds |
| --- | --- |
| [`shared-prerequisites.md`](shared-prerequisites.md) | The app frontend's link to the local inbox: a small change in the monorepo frontend, not yet proposed |
| [`resource-registry.md`](resource-registry.md) | How production serves the registry's consumers (endpoints, the `updated` feed and search authorization) and where app resources come from |
| [`dialogporten-core.md`](dialogporten-core.md) | What each `LocalDevelopment` flag and feature toggle selects, Dialogporten's outbound calls and tokens, why no Janitor host, what its APIs require of a token |
| [`dialogporten-adapter.md`](dialogporten-adapter.md) | The transport alternatives weighed (Service Bus emulator, `syncDialog`, a local queue), how Storage authorizes the adapter, the Register call |
| [`arbeidsflate.md`](arbeidsflate.md) | What breaks over plain http and the first two patches, the BFF's login flow and token needs, everything the BFF and the SPA call, why the inbox has a host of its own |
