# Localtest app review (2026-10-20)

> **Status (2026-11-21):** findings 1 to 11 and 13 to 15 were fixed (2026-10-20), and the localtest app has since become
> the front door in both runtimes (task 26, see [`localtest/CONVENTIONS.md`](../CONVENTIONS.md)); they are removed from
> this record. Open: `HEAD` on the endpoints other than the start page (12), and the WebSocket pass-through is still
> untested (16). Both are in `TODO.md` task 12.

Scope: `localtest/localtest/` in ivarne-agent/localtest-research. Paths below are relative to `localtest/localtest/`.

## Findings

12. **`HEAD` on the localtest app's own endpoints falls through to the proxy's 404.** Severity: low.
    - Fixed for the start page (`Home/HomeApi.cs`, `MapMethods` with `GET` and `HEAD`); the other endpoints, such as
      `/health` (`Program.cs`, `MapGet` only), still answer `GET` only.
    - Why it matters: link checkers and some health probes use HEAD. The old MVC localtest had the same limitation, so
      this is not a regression.
    - Fix: `MapMethods(..., ["GET","HEAD"], ...)` for `/health` and the other `GET` endpoints.

16. **Smoke-test gaps.** Severity: low.
    - WebSocket pass-through is claimed in `README.md` ("WebSocket upgrades are passed on") but never tested.
