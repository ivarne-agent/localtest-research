# Plan: the new localtest in studioctl

## Status (2026-11-21)

Built in the vendored studioctl ([`../localtest/studioctl/`](../localtest/studioctl/UPSTREAM.md)): the `localtest-v2`
runtime (`studioctl env up -r localtest-v2`), a thin loader of manifest v2 with the localtest container as the front
door and provisioner; the rules are in [`../localtest/CONVENTIONS.md`](../localtest/CONVENTIONS.md). The upstream pull
requests and their branches are listed in [`../localtest/studioctl/UPSTREAM.md`](../localtest/studioctl/UPSTREAM.md).
The options behind the choices are in [`studioctl-integration-options.md`](studioctl-integration-options.md).

Still open, as task 13 (unapproved, the maintainer's): sections 1, 2 and 6 (the move to `src/Runtime/localtest-v2/`
with its image workflow, the rollout and the default flip), the `/health` body (`ok` against the integration tests'
`Healthy` snapshot, section 5), Cypress and `StudioctlEnvironment` tests in CI, the docs (section 3.5), re-push on app
change (section 3.4), the frontend version override and cookie-domain rewriting (section 3.2). The rest of the plan
(images and containers in studioctl, studioctl-server as the front door and provisioner, the generated certificate) was
built differently or is done.

## 1. Where the code lives in the monorepo

- `src/Runtime/localtest/` holds the new stack, laid out as in this research repo: the localtest app at the root of
  it (or in `app/`), one folder per component under `components/<name>/` with `vendor/`, `fakes/`, the two
  MSBuild override files, the Dockerfile and `UPSTREAM.md`.
- Today's localtest has to keep working during the rollout (section 6), so the new stack lands next to it first:
  `src/Runtime/localtest-v2/`, renamed over `src/Runtime/localtest/` when the old one is deleted. Its git history
  (the `git subtree` from app-localtest) stays reachable.
- **Vendoring.** The monorepo brings external repositories in with non-squashed `git subtree` of whole repositories.
  The components vendor *parts* of repositories (Register: two folders and root build files; Access Management: six
  folders, `containers/` and build files), which `git subtree` cannot take without `git subtree split` per folder
  in a clone of each upstream. Keep the copy-plus-`UPSTREAM.md` model with `tools/vendor-sync.py` (since task 58: the pin
  and paths in a metadata block, `sync` merges the `LOCALTEST` files and reports conflicts, `check` enforces the
  "unmodified except directives" rule from blobs; a CI job could run `check --all`).
- Root `Makefile`: a `repin-<component>` target per component (or one per upstream repository: the three
  altinn-auth components re-pin together) next to the existing subtree targets.

## 2. Images

- One image per component and one for the localtest app, built by a GitHub workflow on changes under
  `src/Runtime/localtest/**` (per component path filter), pushed as `ghcr.io/altinn/altinn-studio/localtest-<name>`
  with the commit SHA and `latest` from `main`, as today's localtest image follows `main`.
- Build contexts are the component folders, exactly as the Dockerfiles here expect; each Dockerfile mirrors its
  upstream's (pinned digests, non-root user) with `localtest:` deviations.
- The localtest app is a Native AOT build for the build machine's architecture. The workflow needs a matrix
  (`linux/amd64`, `linux/arm64`) and a manifest list, because developers run Apple silicon. The .NET components are
  multi-arch through their base images.
- [`.github/actions/setup-localtest-images`](https://github.com/Altinn/altinn-studio/blob/447e53eb9797d4fffe63d0c61d05a1f692b4ec48/.github/actions/setup-localtest-images/action.yaml):
  add every new image to the cache key's source list and to `docker image save`.

## 3. studioctl (`src/cli`) changes

### 3.2 Routing

- Features of today's proxy the new front door does not have yet: the frontend version override (`FrontendVersionOverride`
  on proxied HTML and the `frontendVersion` cookie) and cookie-domain rewriting. Port them, or decide they go.

### 3.4 Re-push on change

A change to an app's metadata, texts or policy needs a re-push: on app restart, or on a file watch in
`studioctl run --watch`, or a `studioctl app sync` command.

### 3.5 Docs and agent material

`src/cli/README.md` and the bundled skill
([`resources/agent/skills/app-development/SKILL.md`](https://github.com/Altinn/altinn-studio/blob/447e53eb9797d4fffe63d0c61d05a1f692b4ec48/src/cli/resources/agent/skills/app-development/SKILL.md))
describe localtest's endpoints and data folder; the AGENTS rule requires keeping them current. The docs site's local
testing pages (`altinn-studio-docs`) need the same update.

## 4. Changes in the components and the localtest app

- Each component already takes its settings from the environment; nothing studioctl-specific is needed beyond the
  upstream URLs, the certificate path and the database connection strings.
- `run-app.sh`, `stop-apps.sh` and `smoke-test.sh` stay as developer tools for running the stack without studioctl;
  the smoke tests become CI checks against `studioctl env up` in dev mode.

## 5. Contracts to keep (from today's localtest)

| Contract | New stack |
| --- | --- |
| `GET /Home/Localtest/Version` (app-lib's `LocaltestValidation`, ≥ 6) | The localtest app answers `8` |
| `/`, `/Home/LogInTestUser`, `/Home/GetTest*Token` (Cypress, scripts) | The localtest app's Home feature, same contract |
| `{storage authority}/health` (integration tests' connectivity check, snapshot `Healthy`) | The localtest app's `/health` answers `ok`, not `Healthy`: align, or update the snapshot |
| Storage self links `https://platform.local.altinn.cloud/…` (58 integration-test snapshots) | Production Storage builds `https://platform.{GeneralSettings:Hostname}`; with `Hostname=local.altinn.cloud` they match (paging `next` links differ by design) |
| Test users and party ids (`12345.512345`, `1337.500000`, …) | The register seed keeps them |
| StorageExplorer, `/LocalPlatformStorage`, Tenor and debug-user pages | Not in the new stack; Storage data is in Postgres (pgAdmin is already a studioctl tool) and the blob volume |

## 6. Rollout

Today's localtest image follows `main` while developers run older studioctl versions, and the cli AGENTS rule is to
keep the previous spelling working for at least one studioctl release. The new stack changes the container set, so:

1. Land the stack in `src/Runtime/localtest-v2/` with its images, and a studioctl that runs it as a second runtime
   (`-r localtest-v2`). Default stays the old localtest.
2. Run the app-frontend Cypress suite and the app-lib integration tests (`StudioctlEnvironment`) against both in CI.
3. Flip the default in a studioctl release, with a migration that resets local data (the old file storage cannot be
   carried over).
4. After the supported studioctl window, delete the old localtest and its image, and move `localtest-v2` into place.

## Open questions

- Frontend version override and cookie-domain rewriting: port or drop.
- Re-push on change: watch, restart, or an explicit `studioctl app sync`.
