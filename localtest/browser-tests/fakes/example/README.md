# The example: a test app with two third-party calls

[`expression-validation-test.patch`](expression-validation-test.patch) extends the monorepo's
`src/test/apps/expression-validation-test` (altinn-studio `c4e645bea2`) with:

| Call | Code | Base URL setting |
| --- | --- | --- |
| Employer registry, `GET employers/{name}`, for each employer in the CV on every save | `EmployerValidator`, typed `EmployerRegistryClient` | `EmployerRegistry:BaseUrl` |
| Receiving system, `POST submissions` when Task_1 ends, with a Maskinporten token for `ttd:fakes.receiver` | `SubmissionHandler` (`IOnTaskEndingHandler`), typed `ReceiverClient` with `UseMaskinportenAuthorization` | `Receiver:BaseUrl` |

The registry's client joins a relative path (`employers/…`) onto the configured base; the receiver's requests a
root-relative one (`/submissions`), which a fake's own address (`http://<host>:<port>/`) serves as well. The
app's own `appsettings.json` names `.invalid` hosts: without the fakes every call fails. (The prototype's third call, an
audit event to a hard-coded `https://` address, is gone with the startup hook.)

The tests in [`tests/ttd/expression-validation-test/`](tests/ttd/expression-validation-test), in the format of
[`../../spec/semantics.md`](../../spec/semantics.md#fakes):

| Test | Shows |
| --- | --- |
| `registry-found-submission-sent.json` | The registry's answer (inline JSON) lets the form through; at task end the receiving system's route answers 202 with a file |
| `registry-recovers.json` | The registry answers 503 (the app's message at the field, submit refused); a `fake` step changes the route to an answer, the next save clears the message and the form is submitted |
| `undeclared-employer.json` | **Fails on purpose**: every step passes, and the test fails at the end on the undeclared `GET /employers/Ukjent AS` |
| `registry-only.json` | Only the registry is declared: another set of variables, so another app start (another group under `studioctl app test`) |
| `no-fakes.json` | No fakes: the app starts without the variables; a form without employers calls nothing |

## Repeat it

```sh
git -C ~/code/altinn-studio worktree add --detach ../.worktrees/fakes-app c4e645bea2
git -C ~/code/.worktrees/fakes-app apply "$PWD/expression-validation-test.patch"
APP=~/code/.worktrees/fakes-app/src/test/apps/expression-validation-test
# The stack up (studioctl env up -r localtest-v2), no app running.
# studioctl app test, no Node (the studioctl of this repository; --ignore-https-errors behind a TLS-intercepting proxy):
cd "$APP" && studioctl app test --runtime-version 9 --dev-runner <this repo>/localtest/browser-tests \
  <this repo>/localtest/browser-tests/fakes/example/tests
# The same with the app in a container: add --mode container. A monorepo test app does not build in container mode
# (studioctl's localtest-v2 docs, "Apps in containers"), so publish it on the host and pass the image:
#   dotnet publish "$APP/App/App.csproj" -c Release -o pub   # then an aspnet:11.0-alpine image that copies pub/
#   ... --mode container --image-tag localhost/<tag> --skip-build
# The runner on the host with Node instead, from ../../ts (npm ci done):
STUDIOCTL=<the localtest-v2 studioctl> node src/cli.ts run ../fakes/example/tests --app-dir "$APP" --runtime-version 9
#   with the app in a container: --app-mode container --app-image localhost/<tag>
```

The runner writes `app-tests.schema.json` beside the tests; it is not committed here (the patched app is not in the
repository). `studioctl` must be the localtest-v2 build of this repository with `run --env`
(`localtest/docs/verify-after-sync.md`, 3.2).

## Verified (2026-12-27)

On the default localtest-v2 stack (pinned images `sha-b5652ec`, studioctl of branch `app-test`, isolated install), the
patched app built from source at altinn-studio `c4e645bea2` (the frontend from app-dist by itself, task 78), the
five tests above, `--ignore-https-errors` (this sandbox's proxy):

| Runner | App | Groups | Result |
| --- | --- | --- | --- |
| `studioctl app test`, tests in the app's `browser-tests/` | process | 3 (no fakes; registry and receiver; registry only) | 4 passed, `undeclared-employer` failed as intended (`GET employer-registry/employers/Ukjent%20AS -> 501 (4 times)`), exit 1 |
| `studioctl app test`, the tests outside the app (mounted below `/tests`) | container (`--image-tag` of the host's publish output, `--skip-build`) | 3 | the same |
| `studioctl app test`, the four passing tests | process | 3 | 4 passed, exit 0 |
| `studioctl app test`, the four passing tests | container | 3 | 4 passed, exit 0 |
| The runner on the host (Node) | process | (4 starts, file order) | 4 passed, `undeclared-employer` failed as intended |
| The runner on the host (Node) | container | (4 starts) | the same |

In every run `registry-found-submission-sent` left Task_1 (the receiver answered the root-relative `POST /submissions`
202) with 6 requests all declared, and `registry-recovers` passed through its `fake` step with 8. Seen while the runs
ran (`podman ps`, the app process's environment, `podman inspect` of the app container, `ss -ltn`): with the app as a
process the runner container published `127.0.0.1:37683->8001`, `127.0.0.1:46163->8002` (free ports, loopback only)
and the app had `EmployerRegistry__BaseUrl=http://127.0.0.1:37683/`, `Receiver__BaseUrl=http://127.0.0.1:46163/`;
with the app in a container the runner published nothing (`ports=[]`), no new host listener but the app container's own
loopback port appeared, and the app had `http://browser-tests-ttd-expression-validation-test:8001/` and `:8002/`.
Also run: an app started beforehand with `studioctl run -d` is refused with the stop command; Ctrl-C during a group
stops the app and removes the runner (nothing left running); an invalid test file is reported without starting the
app; without the stack `app test` says to start it; the per-app schema was written beside the tests both inside the
app and outside it. A whole `app test` of the five tests took 73 s with the app's first build (21 s), 45 s for the four
passing ones with a prebuilt image.

Not run: Aspire (not built), minimal mode, a v8 app, Docker (only Podman 5.7, rootful, arm64), Docker Desktop's
`host-gateway`, a custom origin (`env up --host`; container mode refuses one anyway).
