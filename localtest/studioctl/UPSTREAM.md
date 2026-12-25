# Vendored copy of studioctl from Altinn/altinn-studio

- Repository: https://github.com/Altinn/altinn-studio
- Commit: [`c4e645bea2`](https://github.com/Altinn/altinn-studio/commit/c4e645bea2) (2026-12-23), plain `main`.
  [altinn-studio#21483](https://github.com/Altinn/altinn-studio/pull/21483) (the shared env stack and the Runtime/Env
  interface, which the localtest-v2 change sits on) is open and conflicting upstream, so it is not in the baseline: the
  commit after the baseline carries it, rebased onto `c4e645bea2` (its head `9600a68774` cherry-picked and resolved in
  main's structure; its parent, the CA bundle commit, merged as altinn-studio#21843). When #21483 merges, sync to the
  `main` commit that contains it and drop that commit.
- Copied paths, monorepo layout preserved under `localtest/studioctl/` so relative references resolve as upstream:
  - `src/cli`: studioctl (Go CLI), `studioctl-server` (C#, .NET 11), `studioctl-server-tests` and `common/dotnet`.
  - `src/Runtime/devenv`: Go module `altinn.studio/devenv`; `src/cli/go.mod` replaces it with `../Runtime/devenv`.
  - `src/common/go` and `src/common/app-contract`: Go modules `altinn.studio/common` and `altinn.studio/app-contract`,
    which `src/cli/go.mod` replaces with `../common/go` and `../common/app-contract`; the app contract's
    `runtime-versions/9.json` is also what the Aspire package embeds.
  - `src/common/dotnet/Altinn.Studio.Common`, `Altinn.Studio.Common.AppTesting`, `Altinn.Studio.Common.Sources.props`
    and `src/common/dotnet/.editorconfig`: `studioctl-server.csproj` and the tests reference them.
  - `src/Runtime/common/dotnet/Altinn.Studio.Runtime.Common`: `studioctl-server.csproj` compiles its `HostBridge/**`
    and `EnvTopology/**` sources by relative path.
  - `src/App/base-images/9-11.0/app.Dockerfile` (+ `.dockerignore`) and `src/App/template/v8/src/Dockerfile`
    (+ `.dockerignore`): embedded by `studioctl-server.csproj` (Studio's default Dockerfiles, altinn-studio#22379).
  - `src/App/template/v9/src`: `internal/appimage`'s tests build specs from it.
  - `src/App/backend/test/Altinn.App.Core.Tests/PublicApiTests.PublicApi_ShouldNotChange_Unintentionally.verified.txt`:
    the App library's public API snapshot, which `studioctl-server-tests` checks the v9 upgrade's names against.
  - `src/Runtime/localtest/infra`: staged into the install by `src/cli/cmd/dev/main.go` during `make dev-install`.
  - `agents/_skills/app-development` (as `localtest/studioctl/agents/...`): the bundled app-development skill, which
    `src/cli/cmd/dev/main.go` reads from `../../agents/_skills/app-development` and `install/dist.go` ships in the
    resources archive.
- Copied with `git archive` of that commit, no subtree. Baseline commit in this repository: `186203cb`
  ("vendor altinn-studio at c4e645bea2 (baseline, unmodified)"). It is never amended. Earlier baselines: `be07516c`
  (altinn-studio `35c9f5dc83`, 2026-10-27, the head of #21483 rebased onto the docs restructuring
  [altinn-studio#21512](https://github.com/Altinn/altinn-studio/pull/21512); the change on it is
  `git log be07516c..199462a2 -- localtest/studioctl/src`), `3f0dc1e6` (altinn-studio `9b678de2aa`, #21483
  before its rebase onto the docs restructuring; the change on it is `git log 3f0dc1e6..206073cb --
  localtest/studioctl/src`), `8ec94546` (altinn-studio `8e4650664e`, #21483
  before the CA bundle's digest-named copy; the change on it is `git log 8ec94546..94df77d0 -- localtest/studioctl/src`), `890a0366` (altinn-studio `eae0a7ea65`, #21483
  before its CA bundle commits; the change on it is `git log 890a0366..9deb53bc -- localtest/studioctl/src`), `9a6609eb` (altinn-studio `fd53bd173b`, #21483
  before its review fixes; the change on it is `git log 9a6609eb..b9e79879 -- localtest/studioctl/src`), `58c58a6b` (altinn-studio `e45c348eac`,
  2026-10-25; the interface itself was developed on it in `9d4f10b7` with both runtimes, then upstreamed without
  localtest-v2), `24562cba` (altinn-studio `b908931519`,
  2026-10-23; the change on it is `git log 24562cba..e56ab475 -- localtest/studioctl/src`) and `3ecc3fb` (altinn-studio
  `89b1d7bc70`, 2026-10-20; `git log 3ecc3fb..a1a5df42 -- localtest/studioctl/src`).
- Everything after the baseline is our change to upstream: #21483 rebased (`30efd2c7`), then the localtest-v2 runtime.
  There is no `#if LOCALTEST` here: this code is meant to be upstreamed as-is, so changes are ordinary commits
  (`git log --oneline 186203cb..HEAD -- localtest/studioctl`). localtest-v2 implements the interface in
  `internal/cmd/env/localtestv2/runtime.go`. [`README.md`](README.md) "What the localtest-v2 change adds" describes the
  result file by file.
- Upstream, the change was a stack of branches on `ivarne-agent/altinn-studio`: `refactor/studioctl-env-shared-runtime`
  ([altinn-studio#21483](https://github.com/Altinn/altinn-studio/pull/21483), head `9600a68774`) and
  `feat/studioctl-localtest-v2-stack` ([altinn-studio#21394](https://github.com/Altinn/altinn-studio/pull/21394), head
  `796106745a`), both on `ef0edb5360` (2026-11-10) and conflicting with `main` since. They are not updated to this
  tree yet: re-authoring them from it, onto current `main`, is the next upstream step (the owner opens and pushes them).

## Regenerating the upstream patch

From the root of this repository, the whole change since the baseline, with paths already relative to the monorepo
root (`src/...`); `--binary` is needed for the `.pfx` asset:

```sh
git diff --binary --relative=localtest/studioctl 186203cb HEAD -- localtest/studioctl/src localtest/studioctl/agents \
  > studioctl.patch
git -C <monorepo> checkout -b <branch> c4e645bea2
git -C <monorepo> apply --index < studioctl.patch
```

On the pinned commit the patch applies without a three-way merge; on a newer `origin/main` use `apply -3`, which needs
the monorepo's own blobs and has them there.

## Syncing to a newer upstream commit

The procedure used for `24562cba` (task 32, 2026-10-23) and `186203cb` (2026-12-25), from the root of this repository:

1. Save the change: `git diff --binary <old-baseline> HEAD -- localtest/studioctl/src localtest/studioctl/agents > ours.patch`.
2. Replace the vendored tree with upstream's at the new commit and commit it unmodified, as the new baseline:

   ```sh
   git rm -rq localtest/studioctl/src && rm -rf localtest/studioctl/src
   git rm -rq localtest/studioctl/agents && rm -rf localtest/studioctl/agents
   git -C <monorepo> archive --format=tar --prefix=localtest/studioctl/ <new-commit> <the copied paths above> \
     | tar -x -C .
   git add -A localtest/studioctl/src localtest/studioctl/agents && git commit -m "studioctl: vendor ... at <new-commit> (baseline, unmodified)"
   ```

   Check that `git diff --numstat --no-renames <old-baseline> HEAD` over the copied paths under `localtest/studioctl/`
   equals the monorepo's `git diff --numstat --no-renames <old-pin> <new-pin> -- <the copied paths>` (`--stat`'s bars
   differ with the path widths). A path copied for the first time is checked by its blob list instead:
   `git ls-files -s localtest/studioctl/<path>` against `git -C <monorepo> ls-tree -r <new-pin> -- <path>`.
3. Re-apply the change: `git apply -3 --index ours.patch`. This repository has the blobs of both sides (the old
   baseline and our files), so a conflict becomes markers, not a rejected hunk. Resolve in favour of upstream's
   structure with our behaviour kept, and commit as one "re-apply" commit.
4. Rebuild and test (`go build ./... && CI=true go test ./...` and `make lint` in `src/cli`: without `CI`, main's
   snapshot tests (`src/common/go/snapshot`) rewrite a differing snapshot and pass, so review `git diff` of
   `_snapshots/`; `dotnet test studioctl-server-tests/Studioctl.Tests.csproj`), then update the pin and the baseline
   above.

For `58c58a6b` (2026-10-25) the re-apply conflicted where the refactor moved code: `internal/cmd/env.go`, the
localtest runtime's `env.go`, and the moved `log_streamer.go` and `status.go`, which `apply -3` cannot follow. Those two
were excluded from the patch (`--exclude`) and ported to `stack/log_streamer.go` and `env/status.go` by hand.

For `8ec94546` (2026-10-27) only `AGENTS.md` and `CHANGELOG.md` conflicted, where #21483 added the CA bundle; both
sides were kept. localtest-v2's own CA bundle code (task 57) was then replaced by the shared code.

For `3f0dc1e6` (2026-10-27) the re-apply had no conflict: #21483 had taken the digest-named copy from this tree,
so the change re-applied unchanged.

For `be07516c` (2026-10-27) this repository's own patch was not used. #21483 was rebased onto `main` with the docs
restructuring (altinn-studio#21512: the `AGENTS.md` files folded into READMEs, the skill moved to
`agents/_skills`), and #21394 was re-applied there upstream, with its docs moved to `src/cli/docs/localtest-v2.md`,
`src/cli/README.md` and the skill, and `internal/cmd/app/env.go` merged with #21481's inbox and logout defaults. The
baseline added the skill's path, and the re-apply is the monorepo's
`git diff --binary 35c9f5dc83 d9163a934c -- <the five paths>`, applied with `--directory=localtest/studioctl`.
Before it, `diff -r` of this repository's tree against #21394's previous head `7f548efa73` was empty, so nothing of
ours was left out of the upstream branch; afterwards `diff -r` against `d9163a934c` was empty.

For `24562cba` the re-apply had no conflict: of the 57 changed files only `CHANGELOG.md` and
`internal/cmd/run.go` had also changed upstream, in other places.

For `186203cb` (2026-12-25) the baseline is plain `main` (`c4e645bea2`), and #21483 is its own commit after it
(`30efd2c7`): #21483's head cherry-picked onto `main` in a throwaway worktree of the monorepo, resolved there (main's
one container client per command, altinn-studio#22301, replaced #21483's own connect-and-close; `env up --port`,
altinn-studio#21835, became localtest's own flag; `env status`'s URL line from main), built and tested, and applied
here as the monorepo's `git diff c4e645bea2 <that commit>` with `--directory=localtest/studioctl`. Our patch was then
`git diff --binary be07516c 199462a2`, which includes task 71's studioctl commit. Eleven files conflicted, and the
app runner was ported by hand to main's two setups (an environment for v8 apps, a runtime directory for v9 apps,
altinn-studio#22365/#22373); the re-apply commit (`f5e21365`) lists every hunk dropped or rewritten. Twelve paths are
copied for the first time (above), which main's `go.mod` replaces, the csproj references and the tests need.
