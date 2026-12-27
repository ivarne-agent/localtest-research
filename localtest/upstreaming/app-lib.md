# app-lib (the app frontend's asset base): upstreaming

- Upstream: [Altinn/altinn-studio](https://github.com/Altinn/altinn-studio) `src/App/backend` (app-lib 9),
  `src/Altinn.App.Api/Controllers/HomeController.cs` and `src/Altinn.App.Core/Configuration/AppSettings.cs`, and the
  monorepo's test apps (`src/test/apps/Directory.Build.props`).
- Not vendored: the apps bring app-lib themselves. Nothing of it is modified here.
- Localtest modifications this file accounts for: the runners' `AppSettings:AppFrontendAssetBaseUrl` for a v9 app that
  builds the library from source, from the manifest's `appFrontend` (task 78 in [`../../TODO.md`](../../TODO.md);
  `internal/localtestv2/manifest/README.md`, "`appFrontend`").

From v9 the app frontend comes with the `Altinn.App.Api` package (its `build/Altinn.App.Api.targets` adds it as static
web assets at `/{org}/{app}/altinn-app-frontend/`). An app with project references to the library instead serves none,
so the runners point it at the manifest's published version on app-dist.

## Phase 1: easy fixes

- [ ] **`AppFrontendAssetBaseUrl` is honoured outside `Development`.** `HomeController.Index` uses
      `AppSettings:AppFrontendAssetBaseUrl` only when `_env.IsDevelopment()` (since altinn-studio#18850), and the
      setting's documentation says so. It is an explicit setting that a deployed app never gets, so the environment
      name adds no safety, and a local run in `Production` (goal 4) loads no frontend: the runners' value is ignored and
      pdf3 times out. Honour it whenever it is set (keep the `frontendVersion` query parameter's Development/Staging
      rule, which a link sets, not the operator). Small. Removes: nothing here; the stack's app frontend then works in
      every environment.

## Phase 2: structural changes

- [ ] **An app built from source serves the frontend of its own source.** The monorepo's test apps could import the
      package's static-web-asset item for `src/App/frontend/dist` when it is built (`src/test/apps/Directory.Build.props`
      already reproduces the package's other wiring), so a run from source loads the frontend of the same commit rather
      than the nearest published version. Medium (needs a frontend build before a test app runs, or a fallback). Removes:
      the manifest's `appFrontend` and the runners' fallback (`appFrontendOf`, `AppEnvironment.AppFrontendOf`), and the
      `libraryPackage` field would be for warnings only.

## Stays local

- Nothing: the fallback exists only because the library's source serves no frontend.

Coverage: the one localtest modification (the runners' fallback from `appFrontend`) is accounted for by both items.
