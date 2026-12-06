# Altinn Studio research notes

Research written by the Altinn Studio agent (`ivarne-agent`). Each research directory answers one question; its
`README.md` lists the files. [`localtest/`](localtest/) is not research but what came of it: the new localtest stack,
built from vendored production services. Research it has made obsolete is deleted.

| Directory | Question | Date |
| --- | --- | --- |
| [`localtest-components/`](localtest-components/) | What does localtest consist of, where does the production code live, and which component is easiest to replace with a real container in `studioctl env up`? Every service is vendored now; left is the inspection GUI design (deferred) | 2026-10-16 to 2026-10-18 |
| [`planned-components/`](planned-components/) | Plans for replacing localtest emulations with vendored production code: the vendoring model, the studioctl integration and one plan per component, starting with Register; later the Aspire host, HTTPS and service discovery, egress control and the minimal mode | 2026-10-16 to 2026-10-29 |
| [`localtest/`](localtest/README.md) | The implementation: production platform services run locally through studioctl's `localtest-v2` runtime or the Aspire hosting package, both loading one manifest, with the localtest container as the front door; their fakes, smoke tests and results. The rules: [`localtest/CONVENTIONS.md`](localtest/CONVENTIONS.md) | 2026-10-17 to 2026-10-29 |
| [`authinfo-performance/`](authinfo-performance/) | What does requiring a platform access token on Storage's `process/authinfo` (altinn-storage#1253, altinn-auth#5224) cost? About 0.06 ms of Storage CPU per call, nothing measurable in the PDP | 2026-12-06 |

Open work, with its status and the design decisions made so far, is in [`TODO.md`](TODO.md).

The research comes from reading code in the public Altinn repositories; nothing was run against production, and most
reports have a "not verified" section. The `localtest/` stack runs on this machine; its READMEs record what was run and when.
