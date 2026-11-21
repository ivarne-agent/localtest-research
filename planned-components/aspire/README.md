# Research: an Aspire host for the components

## Status (2026-11-21)

- **Built** as the hosting package [`localtest/aspire/Altinn.App.Aspire/`](../../localtest/aspire/Altinn.App.Aspire/README.md)
  (task 21, on manifest v2 with the localtest container as its front door since task 27); its README is the current
  description, the rules are in [`localtest/CONVENTIONS.md`](../../localtest/CONVENTIONS.md). The task 20 research
  recommended against a second runtime; the owner chose the package, so that research's mapping, front-door,
  provisioning and recommendation sections are gone. What is kept of it in [`aspire.md`](aspire.md) is the app side
  (the template and app-lib, task 22 upstream) and the open questions about Aspire as a supported way in.
- **HTTPS researched** (2026-10-22, task 23): [`https.md`](https.md). Aspire 13.6 can terminate TLS on the front door
  with a package-made certificate and give every component the CA without image changes (run in a scratch AppHost
  under Podman); the dev certificate cannot carry the stack's host names. Recommendation: termination at the front
  door, a localtest CA in the package's data directory, Aspire first behind an opt-in, studioctl after; 4.5 to 6 days,
  plus 2 to 3 for studioctl. The HTTPS mode is task 24, unapproved.
- Open upstream: task 22 (app-lib honours an explicit localtest environment and sets `keepAlive`'s `Secure` from the
  request).

| Report | What it covers |
| --- | --- |
| [`aspire.md`](aspire.md) | The app under an AppHost (the template's two URL sources, app-lib's studioctl import), who would use Aspire, the open questions for the product owner |
| [`https.md`](https.md) | Task 23: https on `local.altinn.cloud:8000` for the Aspire-hosted stack: Aspire 13.6's certificate and CA-trust APIs, the certificate (a localtest CA versus the dev certificate), trust in the browser and in every image, termination and `X-Forwarded-Proto`, what https changes, studioctl parity, experiments; effort 4.5 to 6 days for Aspire, 2 to 3 more for studioctl |
