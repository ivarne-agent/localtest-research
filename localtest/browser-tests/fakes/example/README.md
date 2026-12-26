# The example: a test app with three third-party calls

[`expression-validation-test.patch`](expression-validation-test.patch) extends the monorepo's
`src/test/apps/expression-validation-test` (altinn-studio `c4e645bea2`) with:

| Call | Class | Code | Address |
| --- | --- | --- | --- |
| Employer registry, `GET employers/{name}`, for each employer in the CV on every save | 1: setting | `EmployerValidator`, typed `EmployerRegistryClient` | `EmployerRegistry:BaseUrl` |
| Receiving system, `POST submissions` at the end of Task_1, with a Maskinporten token for `ttd:fakes.receiver` | 2: app-lib Maskinporten | `SubmissionHandler` (`IOnTaskEndingHandler`), typed `ReceiverClient` with `UseMaskinportenAuthorization` | `Receiver:BaseUrl` |
| Audit log, `POST https://audit.example.invalid/v1/events` after the receiving system | 4: hard-coded | `new HttpClient()` in `SubmissionHandler` | none: redirected by the startup hook |

[`localtest.fakes.json`](localtest.fakes.json) points the two settings and the hard-coded prefix at the fakes. The
tests in [`tests/ttd/expression-validation-test/`](tests/ttd/expression-validation-test):

| Test | Shows |
| --- | --- |
| `registry-found-submission-sent.json` | A canned register answer lets the form through; at task end the receiving system gets the submission (body subset, token scope) and the audit log gets its event through the redirect |
| `registry-unknown-employer.json` | A 404 from the register becomes the app's validation message at the field; submit refused; nothing sent |
| `registry-down.json` | A 503 becomes "the register does not answer" at the field; nothing sent |

## Repeat it

```sh
git -C ~/code/altinn-studio worktree add --detach ../.worktrees/xf-app c4e645bea2
git -C ~/code/.worktrees/xf-app apply "$PWD/expression-validation-test.patch"
APP=~/code/.worktrees/xf-app/src/test/apps/expression-validation-test
F=$PWD/..                                   # this fakes folder
(cd $F/src/Localtest.Fakes.Host && dotnet build) && (cd $F/src/Localtest.Fakes.Redirect && dotnet build)
# The stack up (studioctl env up -r localtest-v2), then the fake on a free port:
PORT=$(python3 -c 'import socket;s=socket.socket();s.bind(("127.0.0.1",0));print(s.getsockname()[1])')
ASPNETCORE_URLS=http://127.0.0.1:$PORT dotnet $F/src/Localtest.Fakes.Host/bin/Debug/net10.0/Localtest.Fakes.Host.dll &
# The app with the settings and the hook (what the runners would do from localtest.fakes.json):
eval "$(node $F/ts/env.ts localtest.fakes.json --fakes http://127.0.0.1:$PORT --origin http://local.altinn.cloud:8000 \
  --app ttd/expression-validation-test --hook $F/src/Localtest.Fakes.Redirect/bin/Debug/net10.0/Localtest.Fakes.Redirect.dll)"
studioctl app run --runtime-version 9 -p "$APP" -d   # the in-repo app shows no library version
# The tests, through the browser-test runner (its ts/ folder with npm ci done):
node $F/ts/run-with-fakes.ts --fakes http://127.0.0.1:$PORT --runner <browser-tests>/ts --timeout 60 \
  tests/ttd/expression-validation-test/*.json -- --app-dir "$APP" --base-url http://local.altinn.cloud:8000 --frontend-version 9.0.0-preview.20
```

The runner writes `app-tests.schema.json` beside the tests (generated from the app, without the `fake` step yet); it
is not committed here.

`studioctl` is the localtest-v2 build of this repository (`localtest/docs/verify-after-sync.md`, 3.2).
