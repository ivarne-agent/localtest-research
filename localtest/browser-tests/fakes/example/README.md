# The example: a test app with two third-party calls

[`expression-validation-test.patch`](expression-validation-test.patch) extends the monorepo's
`src/test/apps/expression-validation-test` (altinn-studio `c4e645bea2`) with:

| Call | Code | Base URL setting |
| --- | --- | --- |
| Employer registry, `GET employers/{name}`, for each employer in the CV on every save | `EmployerValidator`, typed `EmployerRegistryClient` | `EmployerRegistry:BaseUrl` |
| Receiving system, `POST submissions` when Task_1 ends, with a Maskinporten token for `ttd:fakes.receiver` | `SubmissionHandler` (`IOnTaskEndingHandler`), typed `ReceiverClient` with `UseMaskinportenAuthorization` | `Receiver:BaseUrl` |

Both clients join relative paths onto the configured base, so a base with a path (`…/employer-registry/`) works. The
app's own `appsettings.json` names `.invalid` hosts: without the fakes every call fails. (The prototype's third call, an
audit event to a hard-coded `https://` address, is gone with the startup hook.)

The tests in [`tests/ttd/expression-validation-test/`](tests/ttd/expression-validation-test), in the format of
[`../../spec/semantics.md`](../../spec/semantics.md#fakes):

| Test | Shows |
| --- | --- |
| `registry-found-submission-sent.json` | The registry's answer (inline JSON) lets the form through; at task end the receiving system's route answers 202 with a file |
| `registry-recovers.json` | The registry answers 503 (the app's message at the field, submit refused); a `fake` step changes the route to an answer, the next save clears the message and the form is submitted |
| `undeclared-employer.json` | **Fails on purpose**: every step passes, and the test fails at the end on the undeclared `GET /employers/Ukjent AS` |

## Repeat it

```sh
git -C ~/code/altinn-studio worktree add --detach ../.worktrees/fakes-app c4e645bea2
git -C ~/code/.worktrees/fakes-app apply "$PWD/expression-validation-test.patch"
APP=~/code/.worktrees/fakes-app/src/test/apps/expression-validation-test
# The stack up (studioctl env up -r localtest-v2), no app running; from ../../ts (npm ci done):
STUDIOCTL=<the localtest-v2 studioctl> node src/cli.ts run ../fakes/example/tests --app-dir "$APP" --runtime-version 9 \
  --app-env AppSettings__AppFrontendAssetBaseUrl=https://altinn.studio/designer/app-dist/9.0.0-preview.20
# The same with the app in a container: add --app-mode container. A monorepo test app does not build in container
# mode (studioctl's localtest-v2 docs, "Apps in containers"), so publish it on the host and pass the image:
#   dotnet publish "$APP/App/App.csproj" -c Release -o pub   # then an aspnet:11.0-alpine image that copies pub/
#   ... --app-mode container --app-image localhost/<tag>
```

The runner writes `app-tests.schema.json` beside the tests; it is not committed here (the patched app is not in the
repository). `studioctl` must be the localtest-v2 build of this repository with `run --env`
(`localtest/docs/verify-after-sync.md`, 3.2).

## Verified (2026-12-27)

On the default localtest-v2 stack (studioctl of this branch, isolated install), the patched app built from source at
altinn-studio `c4e645bea2`, app frontend 9.0.0-preview.20 by `--app-env`, the runner with Node on the host:

| App | `registry-found-submission-sent` | `registry-recovers` | `undeclared-employer` |
| --- | --- | --- | --- |
| Process (`--app-mode process`), fakes on `127.0.0.1`, app given `http://local.altinn.cloud:<port>/<name>/` | passed: 6 requests, all declared; the receiver got the submission (202 with the file) and the process left Task_1 | passed: the 503 shown at the field, the `fake` step, the next save without the message, submitted; 8 requests | failed as intended: all steps ok, then `GET employer-registry/employers/Ukjent%20AS -> 501` four times |
| Container (`--app-mode container --app-image`, the image of the host's publish output), fakes on `0.0.0.0`, the same address given | passed, 6 requests | passed, 8 requests | failed as intended, the same four requests |

The container run was registered with the front door at `http://ttd-expression-validation-test:5005` (on the stack's
network), and reached the fakes through `local.altinn.cloud`, which the container maps to the host gateway. Also run:
two tests with different sets of variables restart the app between them without a rebuild (`app: starting … no
rebuild`, both passed); an app started beforehand with `studioctl run -d` is refused with the stop command, and with
`--app-running` a test with fakes fails with the reason; every app the runner started was stopped. A first attempt of
the same run lost 18 minutes to a pause of the whole machine (studioctl-server's 5 s polling stopped too) and failed
two tests on timeouts and a 403 after it; the repeat right after passed as above.

Not run: the runner in its container (it cannot start the app), Aspire, minimal mode (the fakes do not depend on the
stack's mode: the app's address of the public host is the same), a v8 app.
