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
node src/cli.ts run ../fakes/example/tests --app-dir "$APP" --runtime-version 9 \
  --app-env AppSettings__AppFrontendAssetBaseUrl=https://altinn.studio/designer/app-dist/9.0.0-preview.20
# The same with the app in a container: add --app-mode container
```

The runner writes `app-tests.schema.json` beside the tests; it is not committed here (the patched app is not in the
repository). `studioctl` must be the localtest-v2 build of this repository with `run --env`
(`localtest/docs/verify-after-sync.md`, 3.2).
