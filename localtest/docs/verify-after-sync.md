# Verifying the stack after a sync

A checklist for an agent that has just synced part of this repository with upstream and must show that everything
still works. It is ordered from cheap to expensive: run the levels in order and **stop at the first failure** that is
not listed in [Known failures and false alarms](#6-known-failures-and-false-alarms). It assumes a machine like the
agents' sandbox: Podman (with `docker` as a compatibility command), about 8 GB of RAM, perhaps a TLS-intercepting
proxy, other agents' containers beside yours, and no context beyond this repository.

A **sync** is any of:

- a component's vendored source moved to a newer upstream commit (`localtest/components/<name>/vendor`, staged by
  [`tools/vendor-sync.py`](../tools/vendor-sync.py) `sync` and finished by the agent as [`vendor-sync.md`](vendor-sync.md)
  describes; `sync` prints which levels below apply);
- the vendored studioctl re-based ([`studioctl/UPSTREAM.md`](../studioctl/UPSTREAM.md));
- the image pins moved ([`tools/bump-tag.sh`](../tools/bump-tag.sh), [`CONVENTIONS.md`](../CONVENTIONS.md#tags));
- the Aspire package changed ([`aspire/Altinn.App.Aspire/`](../aspire/Altinn.App.Aspire/README.md)).

Every command below uses these variables; set them first:

```sh
WT=/home/agent/code/.worktrees/<task>          # the worktree with the sync
L=$WT/localtest
CLI=$L/studioctl/src/cli
EV=/home/agent/code/.handover/<task>           # evidence (logs, screenshots), outside the repository
mkdir -p "$EV"
```

What "proven" meant for earlier work, with the exact numbers, is recorded in the git history of
[`../../TODO.md`](../../TODO.md) (done tasks are removed from it; `git log -p -- TODO.md`, search for "Proven on the
stack", "Pinned check" and "root 26") and in each component README's "Verified" section. Where this
page gives a number it names its source; numbers marked **from TODO records, not re-run** were not checked when this
page was written.

## 1. What changed

```sh
git -C "$WT" fetch -q origin
git -C "$WT" diff --stat origin/main...HEAD -- localtest | tail -1
git -C "$WT" diff --name-only origin/main...HEAD -- localtest | cut -d/ -f2-3 | sort | uniq -c
```

| Paths that changed                                                                   | Layer               | Levels to run                                                                                                                   |
| ------------------------------------------------------------------------------------ | ------------------- | ------------------------------------------------------------------------------------------------------------------------------- |
| `components/<name>/vendor/`, `fakes/`, `Dockerfile*`, `localtest.build.*`            | A component         | 2.1 for that component; 5.1 (`--dev-<container>`); 4.2 and the component's smoke test, on its group (4.3) when it is optional   |
| `localtest/` (the front door's source)                                               | The front door      | 2.3; 5.1 (`--dev-localtest`); 4.1 (the emulation) and 4.2 with `localtest/smoke-test.sh`                                        |
| `postgres/`, `postgres-init/`, `components/*/postgres-init/`, `redis/`               | The shared images   | 5.1 (`--dev-postgres`), after `env reset` (init scripts run only on an empty volume); 4.2                                       |
| `studioctl/src/`, `studioctl/agents/`                                                | studioctl (re-base) | 2.2, 2.4 (parity), 2.5; 3; 4.1, 4.2, 4.4                                                                                        |
| `studioctl/src/cli/internal/localtestv2/manifest/manifest.json`, only `"tag"` values | The pins            | 2.2 (golden), 2.4 (parity); 5.2; 4.1, 4.2 and the groups whose images moved (all research images share one pin, so all of them) |
| `aspire/`                                                                            | The Aspire package  | 2.4; 4.6                                                                                                                        |
| Markdown only                                                                        | Docs                | 2.5                                                                                                                             |

A sync usually touches several layers. Run the union, each level once.

## 2. Static checks, no containers

None of these start a container (except where noted), so they need no lock. Run one build at a time: the machine has
about 8 GB.

### 2.1 Components

Each .NET component builds its host from `vendor/` with the overrides that define `LOCALTEST` and compile `fakes/`
(the same variables the Dockerfile sets). Run from the component folder, not from `vendor/`, so that `vendor/global.json`
(several pin an SDK with `rollForward: disable`) does not apply:

```sh
cd "$L/components/<name>"
DirectoryBuildPropsPath=$PWD/localtest.build.props DirectoryBuildTargetsPath=$PWD/localtest.build.targets \
  dotnet build -c Release <host project>
```

| Component            | Host project (under the component folder)                                                                                                                                     |
| -------------------- | ----------------------------------------------------------------------------------------------------------------------------------------------------------------------------- |
| access-management    | `vendor/src/apps/Altinn.AccessManagement/src/Altinn.AccessManagement`                                                                                                         |
| authentication       | `vendor/src/apps/Altinn.Authentication/src/Altinn.Platform.Authentication`                                                                                                    |
| authorization        | `vendor/src/apps/Altinn.Authorization/src/Altinn.Authorization`                                                                                                               |
| correspondence       | `vendor/src/Altinn.Correspondence.API/Altinn.Correspondence.API.csproj`                                                                                                       |
| dialogporten         | `vendor/src/Digdir.Domain.Dialogporten.WebApi` (with `-c Debug`, see below), `vendor/src/Digdir.Domain.Dialogporten.GraphQL`, `vendor/src/Digdir.Domain.Dialogporten.Service` |
| dialogporten-adapter | `vendor/src/Altinn.DialogportenAdapter.WebApi/Altinn.DialogportenAdapter.WebApi.csproj`                                                                                       |
| events               | `vendor/src/Events/Altinn.Platform.Events.csproj`                                                                                                                             |
| notifications        | `vendor/components/api/src/Altinn.Notifications/Altinn.Notifications.csproj`                                                                                                  |
| profile              | `vendor/src/Altinn.Profile/Altinn.Profile.csproj`                                                                                                                             |
| receipt              | `vendor/src/backend/Altinn.Receipt/Altinn.Platform.Receipt.csproj`                                                                                                            |
| register             | `vendor/src/apps/Altinn.Register/src/Altinn.Register/Altinn.Register.csproj`                                                                                                  |
| resource-registry    | `vendor/src/apps/Altinn.ResourceRegistry/src/Altinn.ResourceRegistry`                                                                                                         |
| storage              | `vendor/src/Storage/Altinn.Platform.Storage.csproj`                                                                                                                           |

**Expected:** `0 Error(s)`. Warnings come from upstream; compare the count with the same build on `origin/main` rather
than expecting zero (on 2026-10-27: Access Management 10, Authentication 306, Authorization 2, Correspondence 24,
Dialogporten 4/1/1, Resource Registry 10, Storage 4, the rest 0). Each build took 1 to 13 s with a warm NuGet cache.

- **Dialogporten:** the WebApi's Release build runs NSwag after the build, which fails on the host
  (`MSB3073 … dotnet-nswag.dll … exited with code 255`, "Unable to retrieve project metadata"); build it with
  `-c Debug`. The image (5.1) builds it in Release. The three builds also rewrite each host's `packages.lock.json`
  (the service-discovery package changes the dependencies); restore them afterwards:
  `git -C "$WT" checkout -- localtest/components/dialogporten/vendor`.
- **Arbeidsflate** (Node, pnpm) has no host build here; its check is the image build (5.1). Neither has the **Access
  Management GUI** (`access-management-ui`): its `vendor/` is pristine and its changes are patches applied in the image's
  `source` stage, so the image build is the check (or a scratch copy with the patches applied, built with the overrides,
  as its README records).
- **The platform proxy** (Go, task 71): `components/platform-proxy/go-test.sh` builds the patched tree in a scratch
  directory and runs `go vet`, `go build` and upstream's `go test ./...` without and with the `localtest` tag.
  **Expected:** "both builds pass" (on 2026-12-25: 7 packages with tests `ok` in each build). No container.
- **Fidelity to upstream:** `python3 tools/vendor-sync.py check --all` (from `$L`; `VENDOR_SYNC_CLONES` names the
  blobless clones, created when missing): every `vendor/` is upstream at its pin plus well-formed `LOCALTEST` blocks,
  the groups share one commit, Arbeidsflate's patches apply, and the copies of `components/shared/fakes/` are
  identical. **Expected:** one `ok` line per component and `ok shared fakes`, exit 0; notes for Register's two CRLF
  `.sln` files (tolerated) and warnings only for `follow` versions after a host build that moved them. How a sync is
  staged and finished: [`vendor-sync.md`](vendor-sync.md).
- Some READMEs record more (upstream's own tests built with the overrides, "Running without Docker"); run them when
  that component changed.

The shared fakes and their tests, no stack needed (the third part of `components/shared/smoke-test.sh` needs the
stack, 4.2):

```sh
cd "$L/components/shared"
dotnet run --project Cookies.Smoke      # every line "ok", exit 0
dotnet test Otlp.Tests                  # Passed: 10 (2026-10-29; it tests the front door's LocaltestOtlp.cs)
```

### 2.2 studioctl

```sh
cd "$CLI"
go build ./... && CI=true go test ./...                 # every package "ok"
make lint                                               # "0 issues." (downloads golangci-lint into bin/ once)
STUDIOCTL_UPDATE_GOLDEN=1 go test ./internal/cmd/env/localtestv2/ ./internal/cmd/app/ ./internal/appsecrets/
git -C "$WT" status --porcelain -- localtest/studioctl  # empty: the golden files and snapshots are unchanged
dotnet test studioctl-server-tests/Studioctl.Tests.csproj   # needs the .NET 11 SDK (studioctl-server is net11.0)
(cd ../Runtime/devenv && go build ./... && go test ./pkg/...)
```

**Expected** (2026-12-25, on altinn-studio `c4e645bea2`): `go test` all `ok`; lint `0 issues.`; golden regeneration
leaves no diff. `CI=true` matters: without it main's snapshot tests (`src/common/go/snapshot`, the `_snapshots/`
folders) rewrite a differing snapshot and pass, so the `git status` line is the check. A golden diff after a pin bump or
a manifest change is expected: review it (only the changed values move) and commit it. studioctl-server's tests:
`Passed: 4637, Skipped: 3`, no failures. devenv: every package `ok` except six tests that need the monorepo's root
(6.3). devenv's `test/e2e/container` (run by `go test ./...` in devenv, not by `./pkg/...`) starts containers: run it
only under the lock (3.5).

**For a studioctl re-base**, also UPSTREAM.md's check that the baseline commit is upstream unmodified: the numstat of
the previously copied paths against the monorepo's, and the blob list of newly copied paths against `git ls-tree`
([`studioctl/UPSTREAM.md`](../studioctl/UPSTREAM.md#syncing-to-a-newer-upstream-commit), step 2). When an upstream
branch carries our change (#21394's head, or the `main` commit it merged in), the vendored tree must equal it:

```sh
M=/home/agent/code/altinn-studio; HEAD_UP=<upstream commit>; T=$(mktemp -d)
mkdir "$T/up" "$T/ours"
git -C "$M" archive "$HEAD_UP" <the copied paths UPSTREAM.md lists> | tar -x -C "$T/up"
git -C "$WT" archive HEAD:localtest/studioctl src agents | tar -x -C "$T/ours"
diff -r "$T/up" "$T/ours" && echo identical
```

**Expected:** `identical` (it was for `d9163a934c` on 2026-10-27). For the re-baseline of 2026-12-25 no upstream
branch has the change yet: #21394 and #21483 are on `ef0edb5360`.

### 2.3 The front door

```sh
cd "$L/localtest"
dotnet test tests            # Passed: 213 (2026-10-30)
dotnet build -c Release      # 0 Warning(s), 0 Error(s): the AOT and trim analysers run on every build
```

### 2.4 The Aspire package and parity

```sh
cd "$L/aspire/Altinn.App.Aspire"
dotnet build src -c Release
dotnet test tests -c Release     # Passed: 255 (2026-12-26, Aspire 17.0.2); the parity with studioctl's golden files is part of it
dotnet csharpier check .         # "Checked 55 files", exit 0
cd ../samples/app && (cd AppHost && dotnet build apphost.cs) && (cd AppHostMinimal && dotnet build apphost.cs)   # 0 Error(s)
dotnet build App/App.csproj && dotnet build App2/App2.csproj   # the AppHosts add the apps by path and do not build them
```

Since Aspire 17 an AppHost's build needs the Aspire CLI's bundle: an installed `aspire`, or `dnx` on `PATH`, which
fetches the CLI matching the AppHost package (in the sandbox only a `dotnet` symlink is on `PATH`, so
`export PATH=/usr/local/share/dotnet:$PATH`; without it `ASPIRE009`). Warnings: `NU1903` for `YamlDotNet` 18.1.0
(through Aspire's `KubernetesClient`), nothing else.

This is what [`manifest-parity.yml`](../../.github/workflows/manifest-parity.yml) runs on a pull request (`go build`
and `go test` in `$CLI`, `dotnet test tests -c Release` here). The parity tests read studioctl's golden files, so run
them after 2.2's regeneration.

### 2.5 Scripts, workflows, spelling, formatting

```sh
cd "$L"
git ls-files '*.sh' | grep -v '/vendor/\|^studioctl/' | xargs shellcheck -x -S warning   # no output, exit 0
actionlint "$WT"/.github/workflows/*.yml                                                 # no output
bash tools/bump-tag.sh; echo "exit $?"        # "… usage: bump-tag.sh sha-<commit>", exit 1: changes nothing
cd "$WT"
git diff --name-only origin/main...HEAD | grep -v '/vendor/\|^localtest/studioctl/src/' | xargs -r typos
git diff --name-only origin/main...HEAD -- '*.md' | grep -v '/vendor/' | xargs -r npx --yes prettier@3 --check
```

**Expected:** shellcheck and actionlint silent; typos silent on the files the sync changed (the whole tree has about
130 hits in dated files and upstream text, so check only changed files). Prettier: several long documents
(`localtest/README.md`, `CONVENTIONS.md`, `TODO.md`) already differ from Prettier's output; a file the sync changed
must not differ more than it did on `origin/main`. Behind the proxy, npm needs
`NODE_EXTRA_CA_CERTS=/etc/ssl/certs/ca-certificates.crt`.

## 3. Machine setup

### 3.1 Before anything starts

```sh
free -g; df -h /                           # about 4 GB available is enough for the default stack and one group
podman ps -a --format '{{.Names}}\t{{.Status}}'   # note what is not yours; never touch it
pgrep -af studioctl-server                 # other homes' servers; leave the ones you did not start
ls -la /home/agent/code/.locks/            # see 3.5
```

Containers named `storage_*` (another agent's Storage development setup) and anything not named `localtest-v2-*`
belong to someone else. Never run `podman rm -a`, `podman system prune`, `podman volume prune` or `podman network
prune`. Remove only what you created, by name.

### 3.2 An isolated studioctl install

Build and install the studioctl of the worktree into its own home, so that the normal install
(`~/.local/bin/studioctl`, home `~/.config/altinn-studio`) stays as it was. The home must be a **short** path:
studioctl-server listens on a Unix socket under it, and a path over 107 characters fails `env up` with "invalid
argument". Point a short symlink at a scratch folder. `self install` (like `make dev-install`) **stops every
localtest-v2 environment** on the machine, so take the lock (3.5) first.

```sh
cd "$CLI"
go run ./cmd/dev dist      # build/studioctl and build/studioctl-resources-<os>-<arch>.tar.gz, about 10 s
mkdir -p <scratch>/home && ln -sfn <scratch>/home /home/agent/<task>-home
export STUDIOCTL_HOME=/home/agent/<task>-home NO_COLOR=1
STUDIOCTL_RESOURCES_ARCHIVE=$PWD/build/studioctl-resources-$(go env GOOS)-$(go env GOARCH).tar.gz \
  build/studioctl self install --path "$STUDIOCTL_HOME/bin"
S=$STUDIOCTL_HOME/bin/studioctl
"$S" --version             # v0.1.0-preview.0 (the dev build); the normal install reports its release
```

**Expected:** "Installation completed"; `$STUDIOCTL_HOME` holds `bin/studioctl`, `bin/studioctl-server` and `agent/`
(the bundled skills). Keep `STUDIOCTL_HOME` exported in every shell that runs `$S`, and use `$S`, never the `studioctl`
on `PATH`. For a studioctl re-base the install itself is a check: the bundled app-development skill must be there
(`find "$STUDIOCTL_HOME/agent" -name SKILL.md`).

### 3.3 Host names

```sh
"$S" env hosts status -r localtest-v2      # every name "managed 127.0.0.1"
sudo "$S" env hosts add -r localtest-v2    # only when a name is missing
```

The names: `local.altinn.cloud` and its `pdf.`, `workflow-engine.`, `app-frontend.`, `af.` and `am.ui.` subdomains
(`am.ui.` since task 68: a hosts file from before needs `env hosts add` once more, or `env up` refuses). A custom
origin (`--host`) needs a line of your own in `/etc/hosts` ([README](../README.md#run-it), "Another origin").

### 3.4 Behind a TLS-intercepting proxy

```sh
export STUDIO_CA_BUNDLE=/etc/ssl/certs/ca-certificates.crt   # a PEM file with the proxy's CA
```

before every `env up`. Without it pdf3 cannot load the app frontend from `altinncdn.no` and PDF generation fails (6.4).
The .NET and Node components trust what the container runtime gives them; this sandbox's Podman already provides it.
Image builds behind the proxy are covered in the Dockerfiles themselves (for example `Dockerfile.bff` exports
`NODE_EXTRA_CA_CERTS` for its install step).

### 3.5 One stack at a time, and the lock

The machine runs one stack: memory is the limit (2.7 GB used with the 13 default containers idle before the platform proxy joined them, about 20 MB more; 4.1 GiB available
after `--with everything` started, 2.0 GiB with an app and Chromium on top: tasks 38 and 53), and both runtimes
(studioctl and an Aspire AppHost) need port 8000. Agents share the machine through a lock file. Wait for it, then take
it atomically:

```sh
until (set -o noclobber; echo "<task> ($WT), since $(date -Is)" > /home/agent/code/.locks/stack-busy) 2>/dev/null; do
  sleep 30
done
```

Hold it from the first `self install` or `env up` until your containers are down (7.2). Also run image builds (5.1)
and Cypress (4.5) under it, never beside another build or a Cypress run. Watch memory between levels:
`free -g` and `podman stats --no-stream --format '{{.Name}} {{.MemUsage}}'`.

## 4. Stack levels

Run the smoke tests from `$L`, with the stack's origin in the default (`http://local.altinn.cloud:8000`; for another
origin set `LOCALTEST_ORIGIN`). Save each run's output: `./smoke-test.sh 2>&1 | tee "$EV/<level>-root.txt"`. Count with
`grep -c '^ok' <file>` and `grep '^FAIL' <file>`. Each script exits non-zero when a check fails.

Times and memory below are this machine's (4 cores, 8 GB, arm64, rootful Podman 5.7), with the images already pulled
unless stated.

### 4.1 Minimal mode and its telemetry files

```sh
"$S" env up -r localtest-v2 --minimal 2>&1 | tee "$EV/minimal-up.txt"
"$S" env status | tee "$EV/minimal-status.txt"
./smoke-test.sh 2>&1 | tee "$EV/minimal-root.txt"
sleep 15   # the collector writes within about 10 s
ls "$STUDIOCTL_HOME/data/infra/localtest-v2/telemetry/"*/ | tee "$EV/minimal-telemetry.txt"
"$S" env down -r localtest-v2
ls "$STUDIOCTL_HOME/data/infra/localtest-v2/telemetry" 2>&1   # No such file or directory
```

**Expected:**

- `env up`: five containers (`localtest`, `postgres`, `storage`, `workflow-engine`, `otel-files`), about 6 s (task 55);
  `env status` says "running (minimal mode)" and lists the emulated services (register, profile, authentication,
  authorization, access-management, events, resource-registry, notifications, platform-proxy, pdf3; platform-proxy since
  task 71: the front door answers its route), and "OTLP/gRPC receiver (apps on this machine): http://127.0.0.1:<port>",
  a free port, not 4317 (goal 5; `podman port localtest-v2-otel-files` shows the same `127.0.0.1:<port>`).
- Root smoke test, about 1 s: "minimal mode: …" first, then 26 `ok`, no `FAIL`, exit 0, and four `skip` lines: the
  three checks that need real authorization decisions and the OTLP span check (no `monitoring` group). Without
  Podman the Storage log check is skipped too.
- Telemetry: a folder per `service.name` (`localtest`, `storage`, `workflow-engine`) with `traces.jsonl`, `logs.jsonl`
  and `metrics.jsonl`, written within about 10 s of a request. How to read them: the bundled skill
  ([`SKILL.md`](../studioctl/agents/_skills/app-development/SKILL.md#telemetry-files-in-minimal-mode)).
- `env down` deletes the `telemetry/` folder.
- Memory: the five containers about 0.64 GB by `podman stats` (Postgres 249 MB, Storage 148, the engine 128,
  `otel-files` 81, the front door 33).

Also useful in minimal mode: `localtest/smoke-test.sh` (one check per emulated service and the platform proxy's emulated route; 103 `ok` since the service owner checks (task 71, 2026-12-26; 100 with the route alone, 95 before), and the one known
`FAIL`, 6.1, on 2026-10-27) and
`components/register/smoke-test.sh http://local.altinn.cloud:8000` (the emulated Register: 7 `ok` and 10 `skip`, task 79's three checks among the skips, since they need the real Register's localtest API; pin `sha-537b7af`, 2026-12-27, and the same on `sha-487a06c`, 2026-12-28).

### 4.2 The default stack and the root smoke test

```sh
"$S" env up -r localtest-v2 2>&1 | tee "$EV/default-up.txt"
"$S" env status | tee "$EV/default-status.txt"
./smoke-test.sh 2>&1 | tee "$EV/default-root.txt"
localtest/smoke-test.sh 2>&1 | tee "$EV/default-frontdoor.txt"
```

Then, for a changed component, its own smoke test (4.3 lists them with the group they need). Run the suites with no
app registered (6.6).

**Expected:**

- `env up`: 14 containers (13 before the platform proxy joined the default stack, task 71), `env status` lists them
  `running`; 17 s with the images present (2026-10-27), 43 s with pulls (task 27).
- Root smoke test, about 3 s: 29 `ok`, no `FAIL`, exit 0, one `skip` line (the OTLP span check;
  with the `monitoring` group it runs and makes 30).
- `localtest/smoke-test.sh`, about 6 s: 86 `ok` and one `FAIL`, `app-frontend bundle with CORS (needs FRONTEND_DIST)`
  (6.1), exit 1.
- Memory: the 13 containers 1.7 GB by `podman stats` (2026-10-27; the platform proxy adds 13-26 MB). Release the .NET build servers that section 2 left behind
  before the stack levels, when no other agent is building: `dotnet build-server shutdown` (on 2026-10-27 the
  compiler server and three MSBuild nodes held 1.5 GB, and `free -m` showed 1.5 GB available with the default stack).

After `env reset -r localtest-v2 --yes` (needed when an init script changed), the first `env up` runs every init script
and migration: 21.6 s (task 27a).

### 4.3 The optional groups and the component smoke tests

**From TODO records, not re-run** for this page. Start a group on top of the default stack (`env up` converges a running
stack to the new selection), run its suites, and go back with `--without <group>` or `env down` before the next group
if memory is short. `--with everything --with monitoring` was 27 containers with 4.1 GiB available after start
(task 53).

| Group (`env up -r localtest-v2 …`) | Suites, from `$L`                                                                                                                                                                                                                                                      | Last recorded result                                                                                                                                                                                   |
| ---------------------------------- | ---------------------------------------------------------------------------------------------------------------------------------------------------------------------------------------------------------------------------------------------------------------------- | ------------------------------------------------------------------------------------------------------------------------------------------------------------------------------------------------------ |
| none (default)                     | `components/{authentication,authorization,events,notifications,platform-proxy,profile,resource-registry}/smoke-test.sh` (platform-proxy's starts a second proxy container and a capture server on the host for its last checks; needs podman and python3), `components/register/smoke-test.sh http://local.altinn.cloud:8000`, `components/dialogporten-adapter/smoke-test.sh --off`, `components/shared/smoke-test.sh` | authentication 43 (2026-12-25, the ID-porten exchange fix; 41 with `dialogporten` before it), authorization 39 (2026-12-06, with the instance check through `process/authinfo`), events 37 (2026-12-25), platform-proxy 22 (task 71, 2026-12-26: the service owner read from the stack, an app event accepted, the problem for another org), notifications 64, profile 52, resource registry 43, register 18 (2026-12-27, pin `sha-537b7af`: task 79's three checks; 15 before); every one of these counts again on the pin `sha-487a06c` (2026-12-28, the altinn-auth sync of task 83), adapter `--off` 7, shared "all ok" |
| `--with dialogporten`              | `components/dialogporten-adapter/smoke-test.sh` **before** `components/dialogporten/smoke-test.sh` (6.7)                                                                                                                                                               | adapter 39, dialogporten 60                                                                                                                                                                            |
| `--with correspondence`            | `components/correspondence/smoke-test.sh` (`CORRESPONDENCE_RESTART=1` adds the restart)                                                                                                                                                                                | 79 (task 65, 2026-10-29: `--with correspondence` alone, 17 containers)                                                                                                                                 |
| `--with receipt`                   | `components/receipt/smoke-test.sh`                                                                                                                                                                                                                                     | 27                                                                                                                                                                                                     |
| `--with arbeidsflate`              | `components/arbeidsflate/smoke-test.sh`                                                                                                                                                                                                                                | 59 (task 68, 2026-10-30, with `--with everything`)                                                                                                                                                     |
| `--with access-management`         | `components/access-management-ui/smoke-test.sh`                                                                                                                                                                                                                        | 40 (task 68, 2026-10-30: `--with access-management` alone and `--with everything`)                                                                                                                     |
| `--with monitoring`                | every suite above adds one OTLP span check; root 30; with an app running (4.4), `smoke/app-telemetry.sh <org>/<app> [user party]` (the app's spans in one trace with the front door's and Storage's) | root 30 (2026-12-25, task 54); `app-telemetry.sh` 3 of 3 for the v9 app and the v8 sample (task 54) |

Counts are from 2026-10-21 to 2026-11-04 (README "Tests" and tasks 21, 27, 53, 65, 68 and 69); they grow when a suite
gains a check, so a different count is a reason to read the suite's history, a `FAIL` is a failure. Run Events before
the adapter and Dialogporten suites (6.7). The workflow engine's own test (`smoke/workflow-engine.sh`, the image studioctl
runs; the engine is not vendored) starts its own Postgres container: run it under the lock.

### 4.4 An app with `studioctl run`, through to a PDF

The sample app `localtest/aspire/samples/app/App` (`ttd/testapp`, app-lib 8.12.15, net8.0) does not create a PDF as
committed. Copy it to a scratch folder and turn PDF creation on, as earlier agents' `testapp-pdf` did:

```sh
APP=<scratch>/testapp-pdf; mkdir -p "$APP"
cp -r "$L/aspire/samples/app/App" "$L/aspire/samples/app/global.json" "$APP/"
rm -rf "$APP/App/bin" "$APP/App/obj"      # left by 2.4's sample build, if it ran
python3 -I - "$APP/App/config/applicationmetadata.json" <<'EOF'
import json, sys
p = sys.argv[1]; m = json.load(open(p))
for d in m["dataTypes"]:
    if d["id"] == "model":
        d["enablePdfCreation"] = True
m["dataTypes"].append({"id": "ref-data-as-pdf", "allowedContentTypes": ["application/pdf"], "maxCount": 0, "minCount": 0})
json.dump(m, open(p, "w"), indent=2)
EOF
cd "$APP" && "$S" run -d 2>&1 | tee "$EV/app-run.txt"
curl -s http://local.altinn.cloud:8000/localtest/api/apps | tee "$EV/app-registered.json"
```

Then one instance as the app's test user 20001 (party 520001, from its `testData.json`), moved to the end, and the PDF
downloaded:

```sh
B=http://local.altinn.cloud:8000; A=$B/ttd/testapp
TOKEN=$(curl -sf "$B/Home/GetTestUserToken?userId=20001&authenticationLevel=2" | tr -d '"')
ID=$(curl -sf -X POST "$A/instances?instanceOwnerPartyId=520001" -H "Authorization: Bearer $TOKEN" \
  | python3 -I -c 'import json,sys; print(json.load(sys.stdin)["id"])')
curl -s -o /dev/null -w 'process/next %{http_code} in %{time_total} s\n' -X PUT "$A/instances/$ID/process/next" \
  -H "Authorization: Bearer $TOKEN" -H 'Content-Type: application/json' -d '{}'
PDF=$(curl -sf "$A/instances/$ID" -H "Authorization: Bearer $TOKEN" \
  | python3 -I -c 'import json,sys; print(next(e["id"] for e in json.load(sys.stdin)["data"] if e["dataType"] == "ref-data-as-pdf"))')
curl -sf "$A/instances/$ID/data/$PDF" -H "Authorization: Bearer $TOKEN" -o "$EV/receipt.pdf" && file "$EV/receipt.pdf"
cd "$APP" && "$S" stop
```

**Expected** (2026-10-27, default stack, `STUDIO_CA_BUNDLE` set): `run -d` reports "App ready" in about 5 s;
`GET localtest/api/apps` lists `ttd/testapp` with provisioning `"state":"succeeded"`, `"hasTestData":true`;
`process/next 200` in 1.5 s; `file` says "PDF document, version 1.4, 1 page(s)". A 500 after 30 s is pdf3 without the
CA bundle (6.4). While the app is registered its `testData.json` replaces the Register's seed, so stop it before any
smoke suite (6.6): the root suite run with the app registered gave 15 `ok` and 11 `FAIL`, and 26 `ok` after `stop` and
the PDP refresh.

**A v9 app** (runtime version 9) of the monorepo's main, from a throwaway worktree of altinn-studio, for example
`src/test/apps/expression-validation-test`: `"$S" run -d --runtime-version 9` (an app that builds the libraries from
source needs the flag), then `ls -R "$STUDIOCTL_HOME/apps/<org>/<app>/runtime"` (`runtime-config/10-common.json`,
`20-environment.json` with the platform APIs on `/platform-proxy/<org>/<app>/`) and an instance as user 1337
(`instanceOwnerPartyId=501337`). **Expected** (2026-12-25): the app starts, registers and provisions. Without the
platform proxy its first platform call (Register `partylist`) fails, and the instance answers 404 "Unknown party";
with the proxy (in the default stack since task 71) the instance answers 201, and the app's log shows every platform
call through its proxy route answered 200 or 201. In minimal mode the front door answers the route: 201 as well.
Such an app serves no frontend of its own (it builds the library from source), so `run` gives it the manifest's
published one (`AppFrontendAssetBaseUrl` on app-dist in `runtime-config/20-environment.json`, task 78); without it
pdf3 times out on `#readyForPrint`. Take it through its PDF service task with the browser tests, which start the app
themselves, with no variable set by hand. **Expected** (2026-12-27, `9.0.0-preview.20`, task 78): the four tests for
`expression-validation-test` pass on the default stack, the process ends, and the PDF holds the form's values
([`browser-tests/README.md`](../browser-tests/README.md)). In minimal mode the page loads the same frontend, but the
front door emulates the PDF ("Minimal PDF without content") and the process ends at once, so only `attachment` passes
(1 of 4, the same under the Aspire package's minimal mode).

**The app's telemetry** (task 54). While the stack has an OTLP receiver (`--with monitoring`, or minimal mode), an app
started with `run` sends its traces, metrics and logs to it over gRPC (`"$S" app env` shows
`OTEL_EXPORTER_OTLP_ENDPOINT=http://127.0.0.1:<port>`, the free loopback port that `"$S" env status` shows as "OTLP/gRPC
receiver"; not 4317, goal 5). With the app running, from `$L`:

```sh
smoke/app-telemetry.sh ttd/expression-validation-test 2>&1 | tee "$EV/app-telemetry.txt"   # a v9 app, user 1337
smoke/app-telemetry.sh ttd/testapp 20001 520001 2>&1 | tee "$EV/app-telemetry-v8.txt"       # the v8 sample
```

**Expected** (2026-12-25): `receiver: monitoring` (or `files` in minimal mode, read from
`$STUDIOCTL_HOME/data/infra/localtest-v2/telemetry`), three `ok` (the instance 201, a server span of the app, one trace
with the app's, `localtest`'s and `storage`'s spans, its id and span counts printed), within about 30 s with the
monitoring group, and an `info` line showing that the caller's own trace holds only the front door's spans: app-lib
starts a trace of its own for each request it receives, so that is expected, not a failure. Stop the app before the
smoke suites (6.6).

**Another service owner** (task 71): `"$S" env up -r localtest-v2 --service-owner digdir` (a running stack keeps its
service owner unless the flag names another; `env status` shows it), then `components/platform-proxy/smoke-test.sh`
(it reads the owner from `GET localtest/api/routes`; 22 `ok` for `digdir` on 2026-12-26: the token's `iss` `digdir`,
an app event accepted by Events) and an app of `digdir` to an instance; a `ttd` app's `studioctl run` fails with the
message naming both orgs and `--service-owner ttd`. Go back with `--service-owner ttd` before the other levels.

### 4.5 The platform regression (Cypress)

**From TODO records, not re-run.** [`run-platform-regression.sh`](../run-platform-regression.sh): the six app-frontend
specs that once failed because of the platform, 44 tests in about six minutes, 44 of 44 on 2026-10-21 (README,
"Tests"). Needs an altinn-studio checkout with the frontend built (`MONOREPO`, default `altinn-studio` beside this
repository's checkout; `src/App/frontend/dist`) and the three apps (`frontend-test`, `signering-brukerstyrt`,
`process-transition-test`). Under localtest-v2 start them with `studioctl run --dev-frontend` and serve the built
frontend with `Access-Control-Allow-Origin`, then `./run-platform-regression.sh --no-apps`; with the released CDN
bundle every spec fails ([README](../README.md#run-it), "Cypress"). Never next to an image build. Output in
`$L/.run/cypress/platform-regression.log`.

### 4.6 The Aspire samples

`env down` the studioctl stack first (both need port 8000), then in `$L/aspire/samples/app/AppHost` (or
`AppHostMinimal`), with `dnx` or `aspire` on `PATH` (2.4):

```sh
ASPIRE_CONTAINER_RUNTIME=podman ASPIRE_ENABLE_CONTAINER_TUNNEL=false dotnet run apphost.cs
```

`dotnet run` hands the AppHost to the Aspire CLI, which prints the dashboard's login link (`https://localhost:17193/…`);
`aspire describe`, `aspire otel traces` and `aspire resource <resource> <command>` (as `dnx --yes aspire.cli@17.0.2 --
…` without an installed CLI) read the running AppHost. Recorded on Aspire 17.0.2 (2026-12-26, the package README's
"Run under Podman"): 19 containers, both apps provisioned 82 s after `dotnet run` on new containers and 11 to 17 s when
they are reused, in Production as in Development; the minimal AppHost's apps 21 s after `dotnet run`. Recorded on
Aspire 13.6 (from TODO records, not re-run): the default stack plus `dialogporten`, 18 containers, platform healthy 22 s after `dotnet run` (4 s when the
containers are reused, 32 s on empty volumes), the app provisioned 11 to 40 s after start, about 1.9 GB for the
containers; the minimal AppHost's four containers healthy in 8 s. Run the smoke suites against it as the
[README](../README.md#tests) says ("Against an Aspire-hosted stack": deprovision the app and refresh the PDP first),
with the same commands as 4.2 and 4.3. To compare with studioctl's default stack, run an AppHost with
`AddAltinnLocaltest()` and no app (the sample adds `dialogporten` and two apps).

**Expected** (Aspire 17.0.2, 2026-12-27, the pin `sha-b5652ec`, default stack, Production): the same counts and checks as
studioctl's (4.2, 4.3): root 29 (1 skip), `localtest/smoke-test.sh` 86 and the known `FRONTEND_DIST` FAIL (6.1),
authentication 43, authorization 39, Register 15, events 37, `components/platform-proxy/smoke-test.sh` 22,
`smoke/nets.sh` 22. The OTLP span checks skip, as without the `monitoring` group under studioctl: the package ignores
the group, and the spans are in the dashboard. Apps under Aspire (4.4's flows): the v8 sample with PDF creation on to a
one-page PDF; a v9 app of the monorepo with `RuntimeVersion = 9` and
`.WithEnvironment("AppSettings__AppFrontendAssetBaseUrl", …)` through the browser tests (4 of 4, PDF included);
`payment-test` (v9, processor id "Nets Easy", its own `NetsPaymentSettings:TermsUrl`) paid by API to the end event.
`ServiceOwner = "digdir"`: the proxy's suite 22 with `iss` `digdir`, a `digdir` app to a PDF, a `ttd` app refused when
the AppHost starts. The sample in Production and in Development: the same stack but for per-run values, the
per-environment OTLP key and Aspire's Development OTLP settings; root 29 in each. Details and timings: the package
README's "Run under Podman". Earlier, on Aspire 13.6 with the sample (task 27b): root 26, authentication 34,
dialogporten 60, authorization 31, `localtest/smoke-test.sh` 80 of 81.

An app resource turns healthy only once the front door has provisioned it (2026-12-28, the package README's
"Registration"): `WaitFor(app)` or `WaitForResourceHealthyAsync` is enough before a test that instantiates. The
front door drops its cached test-user list whenever a provisioning writes the Register's test data, so the app's users
sign in at once (task 84).

Stop with SIGINT to the process group, which the AppHost honours only if it was not started as a shell's background
job (such a job ignores SIGINT; reset the handler or use SIGTERM, package README). The persistent containers stay, so
remove them and the `altinn-localtest-*` volumes with the dashboard's `reset` command (7.2), then
`podman network rm aspire-persistent-network-<hash>-apphost`. Details: the package README's "Run under Podman" and
"Minimal mode".

## 5. Images

### 5.1 Locally built images, before the images workflow

The images workflow builds only when started by hand or by a version tag, so a branch's component change is tested with an image built
here: `--dev-<container>[=<path>]` builds a Dockerfile (or a folder holding one, default the current folder) and runs
it as `localtest-v2-dev-<container>` instead of the pin.

```sh
cd "$L/components/storage" && "$S" env up -r localtest-v2 --dev-storage                 # 46 s (task 27a)
cd "$L/components/dialogporten" && "$S" env up -r localtest-v2 --with dialogporten --dev-dialogporten-webapi=Dockerfile.webapi
cd "$L/localtest" && "$S" env up -r localtest-v2 --dev-localtest
cd "$L" && "$S" env up -r localtest-v2 --dev-postgres=postgres/Dockerfile
```

Build one image at a time, under the lock. The Arbeidsflate BFF image is the heaviest (1.47 GB, whole-workspace
install). A `--dev-` image can also be built on its own first: `podman build -t localtest-storage:dev .` in the
component folder. Then
run the levels of section 4 that the table in section 1 names, with the same `--dev-` flags on every `env up`.

### 5.2 The pinned check, after `bump-tag.sh`

Once the sync is merged, start [`images.yml`](../../.github/workflows/images.yml) for that commit
(`gh workflow run images.yml --ref main`, or push a version tag `v*`); it builds every research image as
`sha-<first 7 of the commit>`:

```sh
gh run list -R ivarne-agent/localtest-research -w images -L 3
gh run watch <run id> -R ivarne-agent/localtest-research       # must end "completed success"
"$L/tools/bump-tag.sh" sha-<commit>                              # "Pinned 23 images to sha-…" (22 containers and tools.browserTests)
cd "$CLI" && STUDIOCTL_UPDATE_GOLDEN=1 go test ./internal/cmd/env/localtestv2/ && git -C "$WT" diff --stat
```

**Expected:** the golden diff changes only the image tags; then 2.2 and 2.4 pass, and levels 4.1 and 4.2 (and the
groups of 4.3 whose images changed) pass on the pinned images **without** any `--dev-` flag, after a fresh
`go run ./cmd/dev dist` and `self install` (the manifest is embedded in studioctl). Earlier records of this step:
"Pinned check" in tasks 55 and 56, in the git history of `TODO.md`; `sha-487a06c` (2026-12-28) in task 83; the latest, `sha-90823ae` (2026-12-29, the runner image
only, so a reduced check: default root, front door and platform-proxy, minimal root, and `app test` with the pinned
runner), in task 80.
Since the runner image joined the workflow (task 80), also check that `studioctl app test` pulls the pinned
`localtest-browser-tests` with no `--runner-image` or `--dev-runner`, and that every package, a new one included, is
pullable without credentials (an anonymous token from `https://ghcr.io/token?scope=repository:<package>:pull` and a
manifest request with it answer 200).

## 6. Known failures and false alarms

Do not chase these; do report them.

1. **`localtest/smoke-test.sh`: `/app-frontend/`** fails on every stack: the check needs the built frontend mounted
   (`FRONTEND_DIST`), which neither runtime does. 86 of 87 is a pass.
2. **studioctl-server's tests need the .NET 11 SDK** (`dotnet --list-sdks`; studioctl-server is `net11.0` since
   altinn-studio#22702). With it they all pass (2026-12-25); the 13 `V8Tov9UpgradeTargetFrameworkTests` failures
   recorded before were the missing SDK.
3. **devenv's tests that need the monorepo's root** fail with `marker ".altinn-studio-root" not found`, which the
   vendored copy does not have: `pkg/runtimes/kind`'s `TestGraph_IncludeMonitoring`, `TestMonitoringOverlaysRender`,
   `TestAppsRuntimeManifest` and `TestAppsResources`, and `pkg/runtimecluster`'s
   `TestKubernetesClientsAreWithinOneMinorOfTheCluster` and `TestKubectlIsWithinOneMinorOfTheCluster` (2026-12-25).
4. **pdf3 behind a proxy without `STUDIO_CA_BUNDLE`**: `process/next` answers 500 "Pdf generation failed" after 30 s,
   pdf3's log (`"$S" env logs -c pdf3`) has `net::ERR_CERT_AUTHORITY_INVALID` and the `#readyForPrint` timeout. Set
   the variable (3.4) and `env up` again; only pdf3 is recreated.
5. **The Arbeidsflate BFF's readiness after a slow front door**: with `--dev-localtest` (the front door built while
   the rest starts), `env up --with arbeidsflate` failed once with `localtest-v2-arbeidsflate-bff not ready: not
healthy after 3m0s: http://arbeidsflate-bff:80/api/readiness`; the next `env up` came up healthy, and on the pinned
   images it did not recur (task 56). `env up` leaves the containers for inspection: read
   `"$S" env logs -c arbeidsflate-bff`, then run `env up` again.
6. **User 1337 unknown, or the seed's parties missing, while an app is registered**: a registered app's
   `testData.json` replaces the Register's seed (when every registered app posted test data, only theirs is loaded),
   so the suites' users (1337, 1003, …) do not exist. `"$S" stop` the app (studioctl-server registers a running app
   again, so a `DELETE` by hand does not stick); the deprovisioning refreshes Access Management and then the PDP's
   caches (step 4b, task 82), so the seed's users are back for the next decision. Before task 82 it needed
   `curl -X POST http://local.altinn.cloud:8000/authorization/api/localtest/refresh` for the PDP's caches. In minimal mode with an app registered, `localtest/smoke-test.sh` fails six such checks (task 55).
7. **Order of the Dialogporten-related suites**: the adapter's suite straight after Dialogporten's answered 404 once
   (Dialogporten's last step deletes every dialog); Events straight after the adapter fails "stored once". Order:
   Events, the adapter, Dialogporten. Events also failed "third event registered" once on a freshly started stack and
   passed on the rerun (task 53).
8. **`env up` on a healthy, unchanged stack** says "already running" and does nothing, so it does not pick up a new
   studioctl's manifest `files`; `env down` first when you installed a new build.
9. **`self install` stops every localtest-v2 environment**, also another agent's: only under the lock.
10. **An orphaned `studioctl-server`** from another home (`pgrep -af studioctl-server`) is someone else's; it does not
    block your stack.
11. **pdf3 with the monitoring group**: its first trace export fails (`name resolver error`) because it starts before
    the collector; pdf3 sends nine metric series and no logs (task 53). Not a failure.
12. **The register suite's default URL** is a standalone Register (`http://127.0.0.1:5020`); against the stack pass
    `http://local.altinn.cloud:8000`.

## 7. Evidence and cleanup

### 7.1 Evidence

Save to `$EV` (`/home/agent/code/.handover/<task>/`), never into the repository: each level's `env up`, `env status`
and suite output (as in section 4), the static checks' summaries, `podman stats --no-stream` and `free -m` where memory
matters, and screenshots (`playwright-cli --browser chromium`) for anything checked in a browser. Name files by level
(`minimal-root.txt`, `default-root.txt`).

### 7.2 Teardown

```sh
"$S" stop --all                                        # apps started with run -d ("No matching apps running.")
"$S" env down -r localtest-v2                          # "Environment stopped"; minimal mode's telemetry/ too
podman ps -a --format '{{.Names}}' | grep '^localtest-v2-'   # nothing
"$S" server down                                       # "studioctl-server shutdown requested."
pgrep -af studioctl-server                             # none from your home (others' are not yours to stop)
```

- **Volumes:** `env down` keeps the `localtest-v2-*` volumes (the default stack's data). Delete them with
  `"$S" env reset -r localtest-v2 --yes` only when you created them or the sync needs empty volumes; they are shared by
  every studioctl home on the machine. An Aspire run: the dashboard's `reset` command removes its containers and the
  `altinn-localtest-*` volumes.
- **`--dev-` images:** `podman rmi localhost/localtest-v2-dev-<container>` for the ones you built (`podman images`
  lists others' too: remove only yours).
- **The isolated home:** `rm /home/agent/<task>-home` (the symlink) and its scratch folder; the scratch app folder.
- **The lock**, last: `rm /home/agent/code/.locks/stack-busy`, only when you created it.
- Check the normal install is untouched: `ls -la ~/.local/bin/studioctl ~/.config/altinn-studio` shows the same
  times as before, and nothing of yours runs (`podman ps -a`, `pgrep -af studioctl`).

### 7.3 What to report

- The sync's commits and what changed (section 1's output), and the levels that change required.
- Per level: the commands, the counts (`ok`, `FAIL`, `skip`), the time, and the path of the evidence.
- Every failure: listed in section 6 (name the item) or new (the output and what you found).
- What was not run, and why (memory, time, a level this page marks "from TODO records").
- Confirmation of the cleanup: no containers, no server, the lock released, the normal install untouched.
