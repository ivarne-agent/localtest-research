# Vendored copy of the Resource Registry from Altinn/altinn-auth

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
    "src/apps/Altinn.ResourceRegistry/.editorconfig",
    "src/apps/Altinn.ResourceRegistry/Directory.Build.props",
    "src/apps/Altinn.ResourceRegistry/Directory.Build.targets",
    "src/apps/Altinn.ResourceRegistry/Directory.Packages.props",
    "src/apps/Altinn.ResourceRegistry/Dockerfile",
    "src/apps/Altinn.ResourceRegistry/src",
    "src/apps/Altinn.ResourceRegistry/stylecop.json",
    "src/libs/Altinn.Authorization.Api.Contracts/src/Altinn.Authorization.Api.Contracts/ResourceRegistry/Enums/ResourceAccessListMode.cs",
    "src/libs/Altinn.Authorization.Integration",
    "src/libs/Altinn.Authorization.Xacml",
    "src/libs/Directory.Build.props",
    "src/libs/Directory.Build.targets",
    "src/pkgs/Altinn.Authorization.ABAC",
    "src/pkgs/Directory.Build.props",
    "src/pkgs/Directory.Build.targets",
    "src/pkgs/Directory.Packages.props"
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
      "upstream": "src/apps/Altinn.ResourceRegistry/containers/Dockerfile.api",
      "ours": "Dockerfile"
    }
  ],
  "watch": [
    "src/apps/Altinn.ResourceRegistry/docker-bake.hcl"
  ],
  "projects": [
    "src/apps/Altinn.ResourceRegistry/src/Altinn.ResourceRegistry"
  ],
  "follow": [],
  "reminders": []
}
```

<!-- vendor-sync:begin pin -->

- Repository: https://github.com/Altinn/altinn-auth
- Commit: [`189fab6d7cc7b01a9f329494e8c824bec110933b`](https://github.com/Altinn/altinn-auth/tree/189fab6d7cc7b01a9f329494e8c824bec110933b) (main, 2026-12-04)

<!-- vendor-sync:end pin -->
- Copied paths, relative layout preserved: the vertical `src/apps/Altinn.ResourceRegistry/` of the altinn-auth
  monorepo, its `src/` (the host `Altinn.ResourceRegistry` and `.Core`, `.Persistence` with the embedded
  `Migration/**/*.sql`, `.Integration`, and `src/Directory.Build.props`), the vertical's own `Directory.Build.props`,
  `Directory.Build.targets`, `Directory.Packages.props` (none of them imports altinn-auth's `src/Directory.*`),
  `stylecop.json` and `.editorconfig` (it carries the StyleCop severities), the repository's `global.json`, and the
  upstream `Dockerfile` for reference. Since the 2026-12-04 sync the vertical is no longer self-contained: `.Core`
  references `src/libs/Altinn.Authorization.Xacml` (which references `src/pkgs/Altinn.Authorization.ABAC`) and
  `src/libs/Altinn.Authorization.Integration`'s Samarbeidsportalen project, and links one file of
  `src/libs/Altinn.Authorization.Api.Contracts` (`ResourceAccessListMode.cs`), so those are copied with the
  build files they resolve (`src/Directory.*`, `src/Altinn.ruleset`, `src/Stylecop.json`, `src/libs/Directory.*`,
  `src/pkgs/Directory.*`, the root `.editorconfig`), plus `containers/` for the image. Not copied: `test/`, `docs/`,
  `compose.yml`, `conf.json`, `docker-bake.hcl` (watched), the solution file, the agent files.
- Every change inside this folder is a `#if !LOCALTEST` / `#else` / `#endif` block, production code first, or a pure
  `#if LOCALTEST … #endif` addition; `vendor-sync.py check` proves it.
- History: vendored from `Altinn/altinn-resource-registry` at `a342241` (2026-09-25), the day that repository was
  archived and imported into altinn-auth with its history (`30a6fc91`); retargeted to altinn-auth in task 58's
  follow-up (2026-10-27) at the `altinn-auth` group's commit, which the vertical shares with Authentication,
  Authorization and Access Management.

## Directive sites

<!-- vendor-sync:begin sites -->

| File                                                                                                     | Lines   | Kind     | First line of the `LOCALTEST` branch                                        |
| -------------------------------------------------------------------------------------------------------- | ------- | -------- | --------------------------------------------------------------------------- |
| `src/apps/Altinn.ResourceRegistry/src/Altinn.ResourceRegistry.Integration/Clients/ApplicationsClient.cs` | 47-50   | addition | `_memoryCache.Remove(cacheKey);`                                            |
| `src/apps/Altinn.ResourceRegistry/src/Altinn.ResourceRegistry/ResourceRegistryHost.cs`                   | 49-52   | addition | `Altinn.ResourceRegistry.Localtest.LocaltestResourceRegistryExtensions....` |
| `src/apps/Altinn.ResourceRegistry/src/Altinn.ResourceRegistry/ResourceRegistryHost.cs`                   | 202-204 | addition | `Altinn.ResourceRegistry.Localtest.LocaltestResourceRegistryExtensions....` |

<!-- vendor-sync:end sites -->

All three are pure additions, two in `src/apps/Altinn.ResourceRegistry/src/Altinn.ResourceRegistry/ResourceRegistryHost.cs`:

1. Right after `AltinnHost.CreateWebApplicationBuilder(...)`: `Altinn.ResourceRegistry.Localtest.LocaltestResourceRegistryExtensions.AddLocaltestConfiguration(builder);`
2. Right before `return builder.Build();`: `Altinn.ResourceRegistry.Localtest.LocaltestResourceRegistryExtensions.AddLocaltestResourceRegistry(builder);`

and one in `src/apps/Altinn.ResourceRegistry/src/Altinn.ResourceRegistry.Integration/Clients/ApplicationsClient.cs`,
`GetApplicationList` (task 63): `_memoryCache.Remove(cacheKey);` before the lookup, so the application list is not cached.

## Syncing

`python3 localtest/tools/vendor-sync.py sync resource-registry` from the repository root stages the sync and prints what
to triage, build and verify; the agent finishes it by hand as [`docs/vendor-sync.md`](../../../docs/vendor-sync.md)
describes (resolve, `check`, build, verify, two commits). Without `--to` it takes the head of `main`. The metadata block
above drives it: the copied `paths`, the `mirrors` it merges or reports, the `watch`ed paths, the `projects` to build,
the package versions that `follow` the host, and the `reminders` it prints.

The Resource Registry is in the `altinn-auth` group: `sync altinn-auth` (or `sync resource-registry`) moves it with
Authentication, Authorization and Access Management to one commit, and `check` fails when their pins differ.

`../Dockerfile` follows the release image: `src/apps/Altinn.ResourceRegistry/docker-bake.hcl` builds
`src/apps/Altinn.ResourceRegistry/containers/Dockerfile.api` on the shared `containers/Dockerfile.aspnet-builder` and
`-runtime` (Ubuntu SDK, chiseled `aspnet` runtime), and the k8s manifests deploy that image. Podman has no bake, so the
three files follow each other in `../Dockerfile`, as in Access Management's, and every deviation is marked `localtest:`.
The tool prints each changed hunk of the three (`mirrors`, no merge) to carry over by hand. The app folder's own
`Dockerfile` is still copied but no longer followed; the bake file is watched. Decided at the 2026-12-04 sync
(`189fab6`), when the bake file's default group started building the image.

What the localtest code follows: `../fakes/`, the overrides and `../postgres-init/`.
