# Vendored copy of Altinn/altinn-auth (Authorization PDP)

```json vendor-sync
{
  "repository": "Altinn/altinn-auth",
  "branch": "main",
  "commit": "189fab6d7cc7b01a9f329494e8c824bec110933b",
  "date": "2026-12-04",
  "paths": [
    ".editorconfig",
    "containers/Dockerfile.aspnet-builder",
    "containers/Dockerfile.aspnet-runtime",
    "global.json",
    "src/Altinn.ruleset",
    "src/Directory.Build.props",
    "src/Directory.Build.targets",
    "src/Directory.Packages.props",
    "src/Stylecop.json",
    "src/apps/Altinn.Authorization",
    "src/apps/Directory.Build.props",
    "src/apps/Directory.Build.targets",
    "src/libs/Altinn.Authorization.Api.Contracts",
    "src/libs/Altinn.Authorization.Xacml",
    "src/libs/Directory.Build.props",
    "src/libs/Directory.Build.targets",
    "src/pkgs/Altinn.Authorization.ABAC",
    "src/pkgs/Altinn.Authorization.PEP",
    "src/pkgs/Directory.Build.props",
    "src/pkgs/Directory.Build.targets",
    "src/pkgs/Directory.Packages.props",
    "src/pkgs/README.md"
  ],
  "group": "altinn-auth",
  "local": "directives",
  "mirrors": [
    {
      "upstream": "containers/Dockerfile.aspnet-builder",
      "ours": "Dockerfile"
    },
    {
      "upstream": "containers/Dockerfile.aspnet-runtime",
      "ours": "Dockerfile"
    },
    {
      "upstream": "src/apps/Altinn.Authorization/containers/Dockerfile.api",
      "ours": "Dockerfile"
    }
  ],
  "watch": [
    "src/apps/Altinn.Authorization/docker-bake.hcl"
  ],
  "projects": [
    "src/apps/Altinn.Authorization/src/Altinn.Authorization"
  ],
  "follow": [],
  "reminders": []
}
```

<!-- vendor-sync:begin pin -->

- Repository: https://github.com/Altinn/altinn-auth
- Commit: [`189fab6d7cc7b01a9f329494e8c824bec110933b`](https://github.com/Altinn/altinn-auth/tree/189fab6d7cc7b01a9f329494e8c824bec110933b) (main, 2026-12-04)

<!-- vendor-sync:end pin -->
- Copied paths, relative layout preserved:
  - `src/apps/Altinn.Authorization/` (the PDP host and its tests)
  - `src/libs/Altinn.Authorization.Api.Contracts/` (project reference from the host, not on NuGet)
  - `src/pkgs/Altinn.Authorization.ABAC/` and `src/pkgs/Altinn.Authorization.PEP/` (project references from the
    host; PEP references ABAC)
  - build files on the path from the repository root: `.editorconfig`, `global.json`, `src/Directory.Build.props`,
    `src/Directory.Build.targets`, `src/Directory.Packages.props`, `src/Altinn.ruleset`, `src/Stylecop.json`,
    `Directory.Build.props/targets` in `src/apps/`, `src/libs/` and `src/pkgs/`, `src/pkgs/Directory.Packages.props`
    and `src/pkgs/README.md` (package readme fallback).
- Copied with `rsync`, no subtree (later syncs: `tools/vendor-sync.py sync`, task 58). The first commit holds the files unmodified; every later change inside this
  folder is a `#if !LOCALTEST` / `#else` / `#endif` block, production code first, or a pure `#if LOCALTEST` addition.

## Directive sites

<!-- vendor-sync:begin sites -->

| File                                                                                                         | Lines   | Kind        | First line of the `LOCALTEST` branch                                           |
| ------------------------------------------------------------------------------------------------------------ | ------- | ----------- | ------------------------------------------------------------------------------ |
| `src/apps/Altinn.Authorization/src/Altinn.Authorization/Program.cs`                                          | 53-58   | addition    | `global::Localtest.Shared.ServiceDiscovery.LocaltestServiceDiscovery....`      |
| `src/apps/Altinn.Authorization/src/Altinn.Authorization/Program.cs`                                          | 67-71   | addition    | `Altinn.Platform.Authorization.Localtest.LocaltestAuthorizationExtensions....` |
| `src/apps/Altinn.Authorization/src/Altinn.Authorization/Program.cs`                                          | 278-304 | replacement | `Altinn.Platform.Authorization.Localtest.LocaltestAuthorizationTelemetry....`  |
| `src/apps/Altinn.Authorization/src/Altinn.Authorization/Services/Implementation/OedRoleAssignmentWrapper.cs` | 48-51   | addition    | `return [];`                                                                   |
| `src/apps/Altinn.Authorization/src/Altinn.Authorization/Services/Implementation/PolicyRetrievalPoint.cs`     | 55-58   | addition    | `_memoryCache.Remove(policyPath);`                                             |

<!-- vendor-sync:end sites -->

Five sites, three in `src/apps/Altinn.Authorization/src/Altinn.Authorization/Program.cs`, the first two pure additions:

- Right after `WebApplication.CreateBuilder`: the service-discovery registration (`LocaltestServiceDiscovery.AddLocaltestServiceDiscovery(builder.Services)` from `fakes/ServiceDiscovery/`, no pass-through since task 40; site from task 25, `planned-components/service-discovery.md`); the package comes transitively from
  `Altinn.Authorization.ServiceDefaults`.
- `AddLocaltestAuthorization(builder)` after `ConfigureServices`.
- Task 53: a `#if !LOCALTEST` / `#else` around the Application Insights block in `ConfigureServices`, whose `#else` calls
  `LocaltestAuthorizationTelemetry.AddLocaltestTelemetry(services, config)` (OpenTelemetry over OTLP when
  `OTEL_EXPORTER_OTLP_ENDPOINT` is set, `../fakes/LocaltestAuthorizationTelemetry.cs`).

Two additions in place of fakes (task 63), in `src/apps/Altinn.Authorization/src/Altinn.Authorization/Services/Implementation/`:

- `OedRoleAssignmentWrapper.cs`, `GetOedRoleAssignments`: returns an empty list before the Maskinporten call (no OED locally).
- `PolicyRetrievalPoint.cs`, `GetPolicyAsync(org, app)`: removes the app policy's cache entry before the read, so a
  pushed policy applies to the next decision.

## Syncing

Run it for the group: Authentication, Authorization and Access Management vendor one `Altinn/altinn-auth` commit and
share libraries (`Api.Contracts`, `ABAC`, `PEP`): they are the group `altinn-auth`, which the tool moves as one (`sync
altinn-auth`, or any of the three). `python3 localtest/tools/vendor-sync.py sync altinn-auth` from the repository root
stages the sync and prints what to triage, build and verify; the agent finishes it by hand as
[`docs/vendor-sync.md`](../../../docs/vendor-sync.md) describes (resolve, `check`, build, verify, two commits). Without
`--to` it takes the head of `main`. The metadata block above drives it: the copied `paths`, the `mirrors` it merges or
reports, the `watch`ed paths, the `projects` to build, the package versions that `follow` the host, and the `reminders`
it prints.

`../Dockerfile` follows the release image: `src/apps/Altinn.Authorization/docker-bake.hcl` builds
`src/apps/Altinn.Authorization/containers/Dockerfile.api` on the shared `containers/Dockerfile.aspnet-builder` and
`-runtime` (Ubuntu SDK, chiseled `aspnet` runtime), and the k8s manifests deploy that image. Podman has no bake, so the
three files follow each other in `../Dockerfile`, as in Access Management's, and every deviation is marked `localtest:`.
The tool prints each changed hunk of the three (`mirrors`, no merge) to carry over by hand. The app folder's own
`Dockerfile` is still copied but no longer followed; the bake file is watched. Decided at the 2026-12-04 sync
(`189fab6`), when the bake file's default group started building the image.
