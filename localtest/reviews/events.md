# Events review (2026-10-20)

> **Status (2026-12-25):** findings 1 to 5, 7, 9 and 11 were fixed on 2026-10-20, finding 10 on 2026-10-21 (task
> 12: two directive sites for Dialogporten's sources), and findings 6 and 8 on 2026-12-25 (task 12, both in `fakes/`:
> the reset drops what Wolverine still has queued, and Slack deliveries are read back to their event); they are removed
> from this record, as are the review's summary, vendored-code, drift, Dockerfile, fakes and verification sections (the
> component README has the current directive sites and fakes). Kept: 12, which `../upstreaming/events.md` cites.

## Differences from production

| Area | Production | Localtest |
| --- | --- | --- |
| Transport | Azure Service Bus queues, durable, `SendInline`/`ProcessInline`, N listeners per queue | Wolverine local in-memory queues. Messages are not durable: a container stop loses queued outbound deliveries and scheduled retries |
| Retry schedule | Outbound: 30 s … 12 h, 10 steps (upstream appsettings) | Outbound: 2 s … 60 s, 10 steps (~7 min); the other queues 2–10 s |
| Final failure | ASB dead-letter queue | `MoveToErrorQueue` on a non-durable local queue. Where it ends up is not verified |
| Caches | Subscriptions 3600 s (appsettings), main units default | 5 s, 30 s; claim-loop idle delay 1 s (prod 2 s) |
| Subscription endpoint and source filter | https only | http or https |
| Webhook delivery | Every endpoint is POSTed | `LocalOnly`: POSTs only to the platform host, its subdomains and single-label hosts; everything else gets a synthetic 200 and is marked validated/delivered |
| App detection | `AppsDomain=apps.altinn.no` | `AppsDomain=local.altinn.cloud` (the platform host is also the apps host) |
| Data lifetime | Persistent; 90-day cron cleanup on Azure | Emptied on every container start; cron migration is a no-op |
| Environment | Production: Warning logging, `/events/api/v1/error` handler, no Swagger, https OpenID metadata | Development: developer exception page with stack traces, Swagger, `RequireHttpsMetadata=false`, AlwaysOn trace sampler |
| Platform access tokens | Keys per issuer from Key Vault | One shared test certificate for every issuer (the issuer-to-org check in `AppController` still applies) |
| Extra API | none | anonymous `events/api/localtest/*` (read, SSE, `DELETE events`, which also drops the messages still queued for the events it removes) and a `localtest` schema in `eventsdb` |

## Findings

12. **`prepare.sql` future conflict.** `fakes/Startup/prepare.sql:7-15` creates yearly partitions ahead of upstream
    (2027 today). Upstream's own `events.create_logs_partition()` (`Migration/FunctionsAndProcedures/createlogspartition.sql`)
    creates **monthly** partitions. If ops or a future migration switches to monthly partitions, they would overlap
    the localtest yearly ones and the migration would fail on start. Today nothing calls that function.

    Fix: none needed now. Re-check on each sync.

    Severity: **low**.
