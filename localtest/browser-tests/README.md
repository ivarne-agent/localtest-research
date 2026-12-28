# Browser tests for apps on the localtest stack

A test is one JSON file: the app, and an ordered list of steps, each with a `type`. The runner signs in, drives the
app frontend in Chromium (Playwright), and checks what the app stored and showed. Tests are written against the data
model (`dataTypeId` and data model paths), not against components: the runner finds the components bound to each field
in the task's layouts and fills them, page by page, so a test survives layout changes.

| Folder                                     | What                                                                                                                                                     |
| ------------------------------------------ | -------------------------------------------------------------------------------------------------------------------------------------------------------- |
| [`spec/`](spec)                            | Language-neutral: the JSON Schema of a test file, [`semantics.md`](spec/semantics.md) (what every step does, merge, resolution, comparison, validation), and the fixtures every implementation must pass |
| [`ts/`](ts)                                | The runner in TypeScript with Playwright, and its unit tests (they run `spec/fixtures`)                                                                  |
| [`Dockerfile`](Dockerfile)                 | The runner as an image, which `studioctl app test` runs, for app developers without Node                                                                 |
| [`tests/<org>/<app>/`](tests)              | Tests per app: `*.json`, with `files/` (uploads), `expected/` (expected documents) and the generated `app-tests.schema.json` beside them                    |

## A test

```json
{
  "$schema": "./app-tests.schema.json",
  "name": "Submit as a person, then sign as the employer",
  "app": "ttd/frontend-test",
  "steps": [
    { "type": "signIn", "userId": 1337, "party": "self" },
    { "type": "data", "task": "Task_1",
      "data": { "model": { "Innledning": { "Navn": "Ola Nordmann", "Alder": 17 } } },
      "expect": { "validation": { "model": { "Innledning.Alder": "Du må være over 18 år" } }, "cannotSubmit": true } },
    { "type": "data", "task": "Task_1",
      "data": { "model": { "Innledning": { "Alder": 42 } }, "vedlegg": ["files/kvittering.pdf"] },
      "expect": { "validation": {}, "stored": { "model": "expected/task1-model.xml" }, "text": ["Ola Nordmann"] },
      "submit": true },
    { "type": "signIn", "userId": 1001, "party": "500000" },
    { "type": "action", "task": "Task_2", "action": "sign", "expect": { "process": "ended" } },
    { "type": "expect", "pdf": { "dataTypeId": "ref-data-as-pdf", "contains": ["Ola Nordmann"] } }
  ]
}
```

Working tests against a real app: [`tests/ttd/expression-validation-test/`](tests/ttd/expression-validation-test)
(an in-repo test app of the monorepo, run from source). All four pass on the stack. Two more monorepo test apps, run the same way (monorepo `c4e645bea2`, frontend
`9.0.0-preview.20`, pinned images `sha-b5652ec`), all passing on 2026-12-27:

- [`tests/ttd/payment-test/`](tests/ttd/payment-test): the payment task through the stack's Nets Easy fake in Chromium:
  `paid.json`, `cancelled-then-paid.json`, `declined-then-paid.json`, each ending with the process ended, the fake's
  payment (`expect.payment`: state, amount 187500 øre, NOK, both order lines) and the payment receipt PDF holding the
  order lines. The app ships with app-lib's fake processor, so start a copy with two changes: in
  `App/logic/OrderDetailsCalculator.cs` `PaymentProcessorId = "Nets Easy"`, and a `NetsPaymentSettings` section in
  `App/appsettings.json` with a `TermsUrl` (the fake requires one; the runners set only `BaseUrl` and the key, which win
  over whatever `BaseUrl` the section names).
- [`tests/ttd/component-library/`](tests/ttd/component-library), as it is: `lookup.json` (PersonLookup and
  OrganizationLookup against the stack's Register: the names come back for the seed's 01899699552 and 897069644),
  `address.json` (Address, the post place from the zip code), `attachment-tags.json` (two uploads to a `FileUpload`
  with tag options, stored with the tags chosen).

**An app built from source serves no app frontend**, because the bundled frontend comes only with the NuGet package.
`--frontend-version` fixes the runner's browser alone: the PDF generator (pdf3) opens the app's page itself, without the
query parameter. Both runners therefore give such an app the manifest's published frontend on app-dist
(`AppSettings:AppFrontendAssetBaseUrl`, TODO task 78; the manifest README's "`appFrontend`"), which reaches pdf3 too;
neither `--frontend-version` nor a hand-set variable is needed. Without it pdf3 gets 404 for `altinn-app-frontend.js`,
waits 30 s for `#readyForPrint` and fails, so the process stays on the PDF service task.

After that first failure the process never recovers on Storage `2db1d2d` (pinned until the sync to `9c257e5`, TODO task 73, has images and a pin), even once pdf3 works: every retry of the
step first asks Storage whether an earlier attempt committed (an empty mutation under an idempotency key), which
Storage `2db1d2d` answers 400 "The mutation request must contain at least one operation." The lookup arrived upstream in
[altinn-storage#1251](https://github.com/Altinn/altinn-storage/pull/1251) (2026-12-08); see `TODO.md` task 73.

## Step types

The full rules are in [`spec/semantics.md`](spec/semantics.md); in short:

| `type`        | Does                                                                                                                                                                                                                                                                                               |
| ------------- | -------------------------------------------------------------------------------------------------------------------------------------------------------------------------------------------------------------------------------------------------------------------------------------------------- |
| `signIn`      | Signs in as test user `userId` acting for `party` (`"self"`, the default, or a party id). Several per test switch users on the same instance.                                                                                                                                                      |
| `instantiate` | Creates a new instance for the signed-in party. Optional: the first step that needs an instance creates one.                                                                                                                                                                                       |
| `data`        | On `task` (the process must be there): for each `dataTypeId` in `data`, a form data type's document (inline partial JSON, merged over earlier steps, or a path to an `.xml`/`.json` file) is filled into the form; an attachment data type's files are uploaded. Then checks that the stored data equals everything supplied so far (or `expect.stored`), `expect.cannotSubmit`, `expect.validation`, `expect.text`, and with `submit: true` submits and waits for the process to move (`expect.process`). |
| `action`      | Clicks the button for a process action or server action (`sign`, `confirm`, `reject`, a custom action) on `task`; `pay` with `outcome` (`paid`, `cancelled`, `declined`) acts as the payer on the stack's Nets Easy fake; `expect.process`, `expect.text`.                                                                                                                                              |
| `expect`      | Assertions only: `process`, `stored` (subset), `storedExact` (exhaustive), `attachments`, `pdf` (`dataTypeId`, `contains`), `text`, `payment` (the instance's payment at the Nets fake: `state`, `amount`, `currency`, `orderLines`).                                                                                                                                                                                                     |
| `fake`        | Adds, replaces (or with `null` removes) routes of a fake the test declares at the top, from this step on ([Fakes](#fakes-of-external-services)).                                                                                                                                                  |
| `fill`        | Escape hatch: sets a value on one component by id (`child-0` in a group row), for what the data-driven fill cannot reach.                                                                                                                                                                         |
| `click`       | Escape hatch: clicks the button of one component by id; `expect.process`, `expect.text`.                                                                                                                                                                                                          |

Points worth knowing:

- **The supplied document is input and assertion.** After a `data` step, every field supplied so far must be stored
  with the same value (a subset comparison: fields the test did not supply are not checked; numbers, booleans, dates
  and empty values are normalised, see "Comparing documents"). Give `expect.stored` for values the backend changes.
- **Subset or exhaustive.** `expect.stored` (on `data` and `expect` steps) compares as a subset: the leaves given must
  be stored. `expect.storedExact` is exhaustive: the stored document must also hold nothing else (no other non-empty
  leaf, no other list row); the failure lists each unexpected path with its stored value. Both take an inline document
  or a path to an `.xml`/`.json` file, keyed by dataTypeId, side by side for different data types.
- **Partial documents: missing keeps, `null` deletes.** A key a step leaves out keeps its earlier value; `null` clears a
  field, or deletes every row of a repeating group's list. Lists merge by row index, and a `null` row deletes that row:
  `"rader": [null, {"belop": 5}, null]` deletes rows 0 and 2 and changes row 1 (indices are the rows before the step).
  The runner fills first and then clicks the rows' delete buttons, highest index first.
- **A field without a visible component is not filled.** The stored check then passes when the backend set the value,
  else fails with `no visible component for <path> (...)`.
- **Validation is by data model path.** `"validation": {}` means no validation errors on the instance; listed paths
  must show their messages, and errors at paths not listed fail the step.

## Run it

Start the stack (`studioctl env up -r localtest-v2`). Two ways run the same tests with the same rules:

- **`studioctl app test`** in the app's folder, the way for an app developer: no Node on the machine. studioctl starts
  the app and runs the runner's image in a container on the stack's network ([Without Node: `studioctl app
  test`](#without-node-studioctl-app-test)).
- **The runner with Node on the host**, below, the way to debug a test (`--headed` shows the browser) and to develop
  the runner. It starts the app with studioctl itself; an Aspire AppHost uses `--app-running`.

From `ts/`, the runner on the host:

```sh
npm ci
node src/cli.ts run ../tests/ttd/expression-validation-test \
  --app-dir ~/code/altinn-studio/src/test/apps/expression-validation-test --runtime-version 9
```

| Option                     | Meaning                                                                                                                                                                                       |
| -------------------------- | --------------------------------------------------------------------------------------------------------------------------------------------------------------------------------------------- |
| `--app-dir <checkout>`     | The app checkout: the runner starts the app from it (`studioctl run -p <checkout> -d`), reads the layouts from it, and regenerates the per-app schema from it. Required unless `--app-running`. |
| `--app-mode process\|container` | studioctl's run mode (default `process`).                                                                                                                                            |
| `--app-image <tag>`        | Container mode: run this prebuilt image of the app (`--image-tag`, `--skip-build`) instead of building one.                                                                                     |
| `--runtime-version <N>`    | Passed to `studioctl run`, for an app whose files don't show its library version (the in-repo test apps: `9`).                                                                                 |
| `--app-env KEY=VALUE`      | An extra variable for the app on every start (`studioctl run --env`), such as the frontend base URL above; a fake's variable wins over it.                                                     |
| `--app-startup-timeout <s>`| `studioctl run --startup-timeout`.                                                                                                                                                            |
| `--app-running`            | Test the app that runs already: the runner neither starts nor stops it, `--app-dir` is optional (without it the layouts come from the running app's API), and a test that declares a fake the app was not started with (`--fake-port`) fails. |
| `--fakes-listen <host>`    | The interface the fakes listen on (default `127.0.0.1`, or `0.0.0.0` with `--app-mode container`). See [where the fakes are served](spec/semantics.md#where-the-fakes-are-served). |
| `--fake-port NAME=PORT`    | The port of fake `NAME` (default a free port per fake). With `--app-running`: the caller started the app with that fake's variable at this port, and only the fakes named so are served (`studioctl app test` passes them). |
| `--control-dir <dir>`      | For a caller that starts the app (`studioctl app test`): the runner writes `fakes-listening.json` there once the fakes listen, and waits for a file `app-started` before the first test. |
| `--schema-out <file>`      | Write the per-app schema to this file instead of beside the tests (a read-only tests mount; the caller copies it).                                                                         |
| `--base-url <origin>`      | The stack's public origin. Without it: `LOCALTEST_ORIGIN`, else `studioctl env status -json` (the studioctl in `STUDIOCTL`, else on `PATH`, with its `STUDIOCTL_HOME`). Under Aspire pass it. |
| `--frontend-version <v>`   | Load the published app frontend `<v>` from app-dist (`?frontendVersion=`), for apps that do not bundle it: the in-repo test apps built from source serve none.                                  |
| `--driver v9\|v8`          | Override the driver chosen from the app's `altinnNugetVersion`.                                                                                                                              |
| `--timeout <s>`            | Per wait (saving, process, PDF), default 30.                                                                                                                                                  |
| `--artifacts <dir>`        | Where a failed test's `failure.png` and `trace.zip` go (default `test-results`). Open a trace with `npx playwright show-trace`.                                                                |
| `--check-schema`           | Fail when the committed `app-tests.schema.json` differs from the generated one, instead of writing it (for CI).                                                                               |
| `--report <file>`          | Also write the results as JSON.                                                                                                                                                               |
| `--browser-path`, `--headed` | A Chromium to use (default `CHROME_PATH`, else Playwright's); show the browser.                                                                                                             |
| `--ignore-https-errors`    | Accept any certificate in the browser, behind a TLS-intercepting proxy whose CA the browser lacks.                                                                                           |

The studioctl is `STUDIOCTL`, else the one on `PATH`; it needs `run --env` (the localtest-v2 build of this repository).
The app keeps running between tests that need the same environment and is restarted (without a rebuild) when the next
test's fakes need other variables ([The app](spec/semantics.md#the-app)). An app that already runs when the run starts
is refused, because its environment cannot be set: stop it (`studioctl stop -p <checkout>`) or pass `--app-running`.

After `studioctl run` (the runner's, or yours with `--app-running`) the tests need no wait of their own: it returns only once the front door lists the app as
provisioned (`GET localtest/api/apps`). An Aspire app resource turns healthy first and is provisioned on that event, so
a job that starts the tests when the resource is healthy waits for the `altinn.provisioning` property, or for that
listing, too (a few seconds; until then sign-in of the app's own test users answers `404`). When an instantiation is
refused (`403`), the failing step says what the stack knows (`src/diagnose.ts`): the app's provisioning state and
warnings, the Register's warnings and conflicts for the app's test data, and the PDP's decision for `instantiate` from
`authorization/api/localtest/decision`. A `403` that stays is not a race (task 76).

Output is a line per step (`ok`/`FAIL`/`skip`, the time, notes such as fields that were not filled), a `fakes` line
when the test's fakes got requests, a summary, and exit code 0 when every test passed, 1 when one failed, 2 on a usage
or setup error.

## Fakes of external services

An app that calls an external HTTP service through a configurable base URL is tested against a fake the test
declares, at the top of the file (the owner's requirements of 2026-12-26 are quoted in
[`spec/semantics.md`](spec/semantics.md#fakes)):

```json
{
  "$schema": "./app-tests.schema.json",
  "name": "The registry is down, then answers",
  "app": "ttd/expression-validation-test",
  "fakes": {
    "employer-registry": {
      "env": "EmployerRegistry__BaseUrl",
      "routes": { "GET /employers/*": { "status": 503 } }
    },
    "receiver": {
      "env": "Receiver__BaseUrl",
      "routes": { "POST /submissions": { "status": 202, "file": "files/receipt.json" } }
    }
  },
  "steps": [
    { "type": "signIn", "userId": 1337 },
    { "type": "data", "task": "Task_1", "data": { "skjema": { "root": { "arbeidserfaring": [{ "arbeidsgiver": "Digdir" }] } } },
      "expect": { "validation": { "skjema": { "root.arbeidserfaring[0].arbeidsgiver": "Arbeidsgiverregisteret svarer ikke (503)" } }, "cannotSubmit": true } },
    { "type": "fake", "name": "employer-registry", "routes": { "GET /employers/*": { "json": { "name": "Digdir", "active": true } } } },
    { "type": "data", "task": "Task_1", "data": { "skjema": { "root": { "arbeidserfaring": [{ "stilling": "Utvikler" }] } } },
      "expect": { "validation": {} }, "submit": true }
  ]
}
```

- **The runner serves each fake at an address of its own**, a port per fake, and the app is started with each fake's
  `env` set to it: here `EmployerRegistry__BaseUrl=http://local.altinn.cloud:<port>/` from the runner on the host, or
  `http://browser-tests-ttd-expression-validation-test:8001/` from `studioctl app test` with the app in a container.
  The address has no path, so a client that requests root-relative paths (`/api/…`) works as well as one that joins
  relative ones.
- **Routes**: `METHOD /path`, the request's path, with `*` (within a segment) and `**` (across); an exact path wins,
  then the more literal pattern, then the route set last. **Responses**: a static file (relative to the test file,
  content type from the extension) or inline `json`, with optional `status`, `headers` and `contentType`.
- **A `fake` step** adds or replaces routes from that point on; `null` removes one.
- **Always on: a request no route answers fails the test.** The fake answers it `501` with a problem naming the method
  and path, the steps go on, and the test fails at the end with the list:
  `FAIL fakes  the app made 4 request(s) the test's fakes do not declare: GET employer-registry/employers/Ukjent%20AS -> 501 (4 times)`
  (the fake's name, then the path).
  (the path as the app sent it; the app's validator called on every save).
- Every request is recorded (method, path, headers, body, route, status) for a later `expect.requests`; there is no
  such assertion yet.
- Not covered: hard-coded hosts in the app's code (no redirect), stateful protocols (eFormidling, Fiks), https to the
  fake. Nets Easy has the front door's own fake, which every app gets.

A worked example with a patched public test app: [`fakes/example/`](fakes/example/README.md). The survey of what real
apps call, and the earlier prototype this replaced: [`fakes/README.md`](fakes/README.md).

**Where the fakes are reachable from** depends on where the runner and the app run; the table is in
[`spec/semantics.md`](spec/semantics.md#where-the-fakes-are-served). All four rows were run (2026-12-27, the example
below): the runner on the host with the app as a process and as a container, and `studioctl app test` with the app as
a process and as a container; the record is in [`fakes/example/`](fakes/example/README.md#verified-2026-12-27).

## Without Node: `studioctl app test`

In the app's folder, with the stack up and the app stopped:

```sh
studioctl app test                       # the tests in ./browser-tests/
studioctl app test --mode container browser-tests/registry.json other-tests/
```

studioctl reads the tests' `fakes`, **groups the tests by the set of fakes they declare** (each fake's name and
`env`), and per group, in the order of each group's first file:

1. starts the runner's container on the stack's network (`localtest-v2_network`) with the alias
   `browser-tests-<org>-<app>`, which serves the group's fakes, each on a port of its own (8001, 8002, … in name
   order, inside the container);
2. starts the app as `studioctl run -d` does, with `--env` for each fake's variable: `http://browser-tests-<org>-<app>:<port>/`
   for an app in a container on the stack's network (nothing is published on the host), or, for an app as a process on
   the host (the default), `http://127.0.0.1:<port>/` at a free loopback port the runner's container publishes for
   that fake (goal 5); it waits for the front door's provisioning as `run` does, and builds the app only for the first
   group;
3. hands the app over (the runner waits for a file in its control folder), streams the runner's output, and stops
   the app and the runner when the group's tests are done.

Tests without fakes are one group of their own. Then it prints a summary, `Browser tests: N passed, M failed (G
group(s))`, with each failed test, and exits 1 when a test failed or a group could not run. An app that runs already is
refused (its environment cannot be set), as are test files of another app, and a second `app test` of an app while
one runs (`another studioctl app test of this app is running (ttd/app)`): its runner would take the first's container
name and alias. Different apps can be tested at the same time.

| Option | Meaning |
| --- | --- |
| `[TEST.json\|FOLDER]...` | The tests, after the options (default `browser-tests/` in the app) |
| `-p`, `-m`/`--mode`, `--image-tag`, `--skip-build`, `--env KEY=VALUE`, `--runtime-version`, `--startup-timeout` | As for `studioctl run`; a fake's variable wins over `--env` |
| `--results DIR` | Reports (`report-<group>.json`), and each failed test's `failure.png` and `trace.zip` (default `test-results/` in the app). Emptied first, but only when an earlier run made it |
| `--runner-image IMAGE` | Use this runner image (pulled when missing) instead of the one studioctl pins |
| `--dev-runner PATH` | Build the runner image from `PATH` (this folder) as `localtest-v2-dev-browser-tests`, the way `env up --dev-<container>` builds a container |
| `--timeout SECONDS` | The runner's wait per step (default 30) |
| `--ignore-https-errors` | The runner's `--ignore-https-errors`, behind a TLS-intercepting proxy whose CA the image's Chromium lacks |

**The runner image** is the one studioctl pins: the manifest's `tools.browserTests`
(`ghcr.io/ivarne-agent/localtest-research/localtest-browser-tests:sha-<commit>`, built by the images workflow with the
stack's images and moved by `bump-tag.sh` with their pin). `app test` pulls it on first use; `env up` never does. A pin
made before the workflow built the runner has none in the registry: then the pull fails and `app test` says to build
one with `--dev-runner` or to name one with `--runner-image`.

How the container is set up:

- **The browser** reaches the app, the front door and sign-in exactly as a developer's browser does, at the stack's
  public origin (`http://local.altinn.cloud:8000`): the public host and its subdomains are mapped to the host gateway
  in the container (`--add-host <name>:host-gateway`), as studioctl does for every container of the stack, pdf3
  included, whose Chromium opens the app's page the same way. So the cookies and redirects are the ones a developer
  gets; sign-in, instantiation, submit and the PDF ran in it (the example's record).
- **Mounts**: the app's folder read-only at `/work` (the runner's working directory, so it prints a test's path as it
  is in the app); test folders outside the app read-only below `/tests`; the results folder writable at `/results`,
  the one place the runner writes (the runner prints container paths: `/results/<test>/failure.png` is
  `<results>/<test>/failure.png` on the host). It runs as the developer's user (with `keep-id` under Podman), so the results are
  theirs.
- **The per-app schema** is still regenerated on every run: the runner writes it to the results folder
  (`--schema-out`) and studioctl copies it as `app-tests.schema.json` beside each folder of the app's tests, when it
  changed.
- **The runner never starts the app**: the image has no studioctl, no .NET and no container socket. The runner gets
  `--app-running` with each fake's `--fake-port` and a `--control-dir`, so a fake's undeclared requests, the `fake` step
  and the recorded requests are the same code as on the host.
- **Teardown**: the container carries the stack's app-container label, so `env down` removes one a killed run left.

The image ([`Dockerfile`](Dockerfile)) is `node:24-bookworm-slim` (multi-arch) with Chromium's headless shell of the
runner's Playwright version and the Debian packages Playwright lists for it, less the X server and the Chinese,
Japanese and Thai fonts a headless run does not need; the runner compiled to JavaScript in a build stage
(`ts/tsconfig.build.json`), its production dependencies and the spec. No TypeScript sources, dev dependencies, Firefox
or WebKit. 687 MB on arm64 (255 MB the Node base, 367 MB Chromium and its packages, 65 MB the dependencies), down from
2.67 GB with Playwright's own image and its three browsers. A build with the base pulled takes about 45 s here; the
runner container starts and serves its fakes within about a second.

The image can also be run by hand, with `--app-running` against an app you started (then without fakes, unless you
start the app with each fake's variable and pass `--fake-port`):

```sh
podman run --rm --network localtest-v2_network \
  --add-host local.altinn.cloud:host-gateway --add-host app-frontend.local.altinn.cloud:host-gateway \
  -v "$PWD:/work:ro" -v "$PWD/test-results:/results" \
  localtest-v2-dev-browser-tests run browser-tests --app-running --app-dir /work \
  --base-url http://local.altinn.cloud:8000 --artifacts /results --schema-out /results/app-tests.schema.json
```

Behind a TLS-intercepting proxy (this sandbox) the image's Chromium does not trust the proxy's CA, so the frontend
from altinn.studio does not load; `--ignore-https-errors` lets it (a local test tool; leave it off elsewhere). The
stack's way for pdf3, the host's `STUDIO_CA_BUNDLE` imported into Chromium's NSS store, would need `certutil` in the
image (not built). On Docker Desktop (macOS, Windows) `host-gateway` should reach the host's published port as it does
for the stack's own containers (not tried).

## Editor support: `$schema`

Every test file starts with

```json
"$schema": "./app-tests.schema.json",
```

`app-tests.schema.json` is generated beside the tests from the app checkout: the base schema with `data`,
`expect.stored` and `expect.validation` narrowed to the app's data types and data models. In VS Code (and Rider) that
gives, with no setup: completion of step types and their properties, of the app's `dataTypeId`s under `data`, and of
the model's field names inside an inline document; red squiggles for a misspelt field (`Property Navnn is not
allowed.`), a value of the wrong JSON type, an unknown data type, a `validation` key that is not a path of the model,
and a property a step type does not have; property descriptions on hover.

- **The runner regenerates it on every run** with `--app-dir` and writes it beside each folder of that app's tests when
  the content changed. Output is deterministic (sorted keys, no timestamps), so an unchanged app gives no diff. Commit
  it with the tests. Before a first run, or for an editor only: `node src/cli.ts schema --app-dir <checkout> --out
  <tests folder>`. In CI, `--check-schema` fails instead of writing when the committed file differs. A read-only tests
  folder gives a warning, and the run validates against the generated schema in memory.
- **Inline documents are partial** (merged over earlier steps), so the generated schema is a structural copy of the
  model schema: no `required`, no value constraints (tests feed invalid values on purpose), `null` allowed everywhere,
  objects closed with `additionalProperties: false` so typos are caught. A path to an `.xml` or `.json` file is
  accepted wherever a document is. Details: [`spec/semantics.md`](spec/semantics.md#the-per-app-schema).
- **Without an app checkout** a test can point at the base schema instead: `"$schema":
  "../../../spec/test.schema.json"` (step structure only, any document).

It is standard JSON Schema 2020-12; the runner validates every test against the same schema with Ajv before running,
and a C# runner would use any 2020-12 validator (JsonSchema.Net, for example).

## Limits of the data-driven fill

Found on the proving app and by resolving every binding of 59 v9 apps' layouts; use `fill`/`click` for these:

- Filled from data since the app-test round of 2026-12-26: `TimePicker` (`HH:mm`), `Address` (each binding's input;
  `postPlace` comes from the zip code), `PersonLookup` and `OrganisationLookup` (the key binding is typed and searched;
  the registry's answer sets the rest), a `Datepicker`'s own `format`, and attachment tags (`{ "file", "tag" }`).
  Address, both lookups and tags ran against real apps on 2026-12-27 (the component-library tests above; a downloaded
  service owner's app passed its PersonLookup step, and another's Address in the earlier round): the lookup had pressed
  the component's help-text button instead of its search button, now fixed. Not yet run: tags on the older
  `FileUploadWithTag` type (the same markup in the current frontend).
- Component types not filled from data: `Likert`, `List`, `Map`, custom components (`Custom`, web components),
  `BrokerFileTransfer`; read-only components are never filled.
- Repeating group rows are filled in order; a row cannot be skipped (`{}` leaves a row as it is). Groups in all three
  edit modes (`showTable`, `hideTable`, `showAll`) are driven; `hideTable` rows are closed with their save button first.
- Upload components inside repeating group rows are not found (only a top-level upload whose id is the data type, or
  whose `dataTypeId` is).

## How it is built

- **Steps** are handlers in a registry keyed by `type` ([`ts/src/registry.ts`](ts/src/registry.ts),
  [`ts/src/steps/`](ts/src/steps)). A new step type is a handler and a branch in the schema.
- **Drivers** do everything that depends on the app frontend's markup and routing behind one interface
  ([`ts/src/drivers/driver.ts`](ts/src/drivers/driver.ts)). The runner picks one from the app-lib major in the app's
  `applicationmetadata` (`altinnNugetVersion`): [`v9.ts`](ts/src/drivers/v9.ts) for the current frontend,
  [`v8.ts`](ts/src/drivers/v8.ts) for app-lib 8 and frontend v4, a stub marked `v8 compatibility` that shares the v9
  driver and overrides only routing; it has not been run against a v8 app.
- **The pure parts** (merge, leaves, XML, comparison, field resolution, fill order, per-app schema) take data and
  return data, and are tested from the neutral fixtures: `npm test` in `ts/`. `npm run typecheck` runs `tsc`.
- Node runs the TypeScript directly (type stripping, Node 22.18 or later); there is no build step on the host. The
  image alone compiles it (`tsc -p tsconfig.build.json`, which rewrites the `.ts` imports to `.js`) and ships the
  JavaScript.

## Aspire

Goal 2 asks for both runners to offer the same. The Aspire package has no equivalent yet (not built). It would be a
resource in the AppHost, `builder.AddAltinnBrowserTests(app, "browser-tests/")`, doing what `studioctl app test` does:
read the tests' `fakes` and group them; per group, run the runner image (the manifest's `tools.browserTests`, which
the package's loader already reads) as a container resource on the AppHost's
network with an endpoint per fake, give the app resource each fake's variable from that endpoint
(`WithEnvironment(env, ReferenceExpression)`; a process app gets the endpoint's localhost address, as it does for the
front door), wait for the app's `altinn.provisioning` property (healthy comes first), and run the runner with
`--app-running`, its `--fake-port`s and `--base-url` the front door's endpoint, the app's project folder mounted, its
exit code and log in the dashboard. Tests whose fakes differ need an app resource per group, or an AppHost that
restarts the app between groups. Nothing in the runner makes that harder: the fakes' ports, the hand-over and the
schema output are options, and the behaviour is in the spec.
