# Options: integrating the new localtest into studioctl

## Status (2026-11-21)

Decided and built, see [`../localtest/CONVENTIONS.md`](../localtest/CONVENTIONS.md): one container per component, a
second runtime (`-r localtest-v2`), the localtest container as the front door and provisioner, health checked by the
runtimes, one shared Postgres 18 image with baked init scripts, the test certificate shipped. Still open (task 13) is
where the code and images live when the stack moves upstream, below; the plan is
[`studioctl-integration.md`](studioctl-integration.md).

The constraint that shapes it:

- The localtest image follows `main` while a developer's studioctl is older: new container names, ports or settings
  must not break an older studioctl, and the old image must keep being published while old studioctl versions are
  supported.

## 6. Where the code and images live

| Option | What | For | Against |
| --- | --- | --- | --- |
| 6a. Monorepo `src/Runtime/localtest-v2` + ghcr images (the plan) | Workflow per component path filter publishes `ghcr.io/altinn/altinn-studio/runtime-localtest-<name>` | Dev-mode builds from the checkout, one PR changes studioctl and the stack together, the house rule | Seven vendored trees with their own build chains and analyzers in the monorepo's CI; AOT needs an amd64/arm64 matrix |
| 6b. Separate repository (`Altinn/localtest`, grown from this research repo) | Only images cross into studioctl | Keeps the vendored copies and their re-pin tooling out of the monorepo | Breaks the "change studioctl in the same PR" rule for container-spec changes; no dev-mode build from the monorepo |
| 6c. Owning teams publish localtest images | Each platform repo builds a `localtest`-flavoured image | The fakes live with the code they fake | Storage, Register and Events publish no public image today; out of our control |
