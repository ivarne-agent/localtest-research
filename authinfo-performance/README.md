# What does a platform access token on Storage's `process/authinfo` cost?

Question (2026-12-06): Altinn/altinn-storage#1253 makes Storage require a platform access token from the PDP on
`GET instances/{party}/{guid}/process/authinfo`, and Altinn/altinn-auth#5224 makes the PDP send one. The PDP calls
`authinfo` for every decision request that names an instance but not its task, which app-lib's `AppAccessHandler` does
on every request (altinn-auth#4282). What does the token add per call?

## Answer

- **PDP:** nothing measurable. `AccessTokenGenerator` (Altinn.Common.AccessTokenClient 3.2.12) keeps the signing
  credentials in a static field and caches the signed token for its lifetime, so each call is a cache lookup.
- **Storage:** about **0.06 ms CPU per `authinfo` call** (0.12 → 0.18 ms, +48% for this tiny endpoint), and
  0.08 ms per decision that reaches `authinfo`. Each request parses the token three times (the requirement handler
  once, `AccessTokenValidator` twice) and checks one RSA signature; the signing keys are cached.
- **End to end**, a decision that needs `authinfo`: the median went from 3.31 to 3.70 ms and throughput down 9% on this
  machine, which runs the load generator, the front door and every service on 4 shared cores. The CPU of the two
  services together went from about 0.86 to 0.96 ms per decision.
- For scale: the `authinfo` lookup itself (Storage's read and the PDP's HTTP call) costs about 0.3 ms CPU per decision
  compared with a decision that names the task (the control below), so the token adds roughly a third to the cost
  of a lookup that #4282, #4286 and #4326 aim to remove. At 500 `authinfo` calls per second the token would cost about
  0.04 CPU cores in Storage. The production call rate is not known here; #4282 is about measuring it.
- If it matters: the PDP sends the same token for its whole lifetime, so Storage could cache a successful validation
  per token string until it expires. Not done.

## Method

`authinfo.k6.js` (k6) and `run.sh` against the localtest-v2 default stack, with Storage and Authorization built from
source (`--dev-storage`, `--dev-authorization`); the other components at their pins.

- **A**: `main` at `b955ffac` (no token required, none sent by the PDP).
- **B**: branch `authinfo-platform-access-token` at `cba48877`: A plus both pull requests applied to the vendored copies.

Scenarios, each 8 VUs for 30 s after a 10 s warm-up, run three times per variant:

| Scenario             | Request                                                                                                |
| -------------------- | ------------------------------------------------------------------------------------------------------ |
| `decision`           | PDP decision, `write` on a real instance in `Task_1`, no task in the request: the PDP calls `authinfo` |
| `decision-with-task` | The same with `urn:altinn:task`: no `authinfo` call (control)                                          |
| `authinfo`           | Storage `authinfo` with a valid platform access token (ignored in A, validated in B)                   |
| `authinfo-no-token`  | Storage `authinfo` without a token (200 in A, 401 in B)                                                |

CPU per request is the difference of the containers' cgroup `usage_usec` around the measured run, divided by k6's
iterations. Machine: 4 cores, 8 GB, arm64, rootful Podman 5.7, the agents' sandbox; k6 and the front door share the
cores, so latencies are relative, not absolute.

## Results (mean of three runs; each run in `results/`)

| Scenario             | Variant | req/s | median ms | p95 ms | Storage CPU ms/req | PDP CPU ms/req |
| -------------------- | ------- | ----: | --------: | -----: | -----------------: | -------------: |
| `decision`           | A       |  2093 |      3.31 |   6.88 |              0.188 |          0.667 |
| `decision`           | B       |  1909 |      3.70 |   7.39 |              0.265 |          0.698 |
| `decision-with-task` | A       |  3603 |      1.62 |   4.85 |              0.001 |          0.541 |
| `decision-with-task` | B       |  3546 |      1.70 |   4.74 |              0.001 |          0.539 |
| `authinfo`           | A       |  6102 |      1.06 |   2.50 |              0.121 |              – |
| `authinfo`           | B       |  5338 |      1.28 |   2.67 |              0.179 |              – |
| `authinfo-no-token`  | A       |  6172 |      1.06 |   2.48 |              0.118 |              – |
| `authinfo-no-token`  | B       | 14434 |      0.43 |   1.05 |              0.046 |              – |

The PDP's CPU per `decision` differs by 0.03 ms between A and B, within the spread of the runs (0.60 to 0.76 ms);
the control with the task is the same in both. No request failed a check in any run.

## Not verified

- Production hardware, data volume and call rates; amd64; the PDP's and Storage's other load.
- Storage behind more than one instance or with a remote database (the instance read dominates `authinfo` here).

## Reproduce

```sh
# a running stack (localtest/README.md), from this folder:
./run.sh A 8 30s                    # without the token requirement
REQUIRES_TOKEN=1 ./run.sh B 8 30s   # with Storage requiring the token (authinfo-no-token then expects 401)
```
