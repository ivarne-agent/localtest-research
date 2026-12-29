# Browser test semantics

What a test file means, independent of the implementation. [`test.schema.json`](test.schema.json) is the format; this
page is the behaviour every runner (the TypeScript one in [`../ts`](../ts), a later C# one) must have. The
[`fixtures/`](fixtures) are the executable part of this page: each runner reads them and must produce the expected
output. Where this page and a fixture disagree, fix one of them; neither wins silently.

Terms: **data type** is an entry of the app's `applicationmetadata.json` `dataTypes`, addressed by its `id`
(`dataTypeId`). A **form data type** has `appLogic.classRef`; every other data type (except those with `maxCount: 0`,
such as `ref-data-as-pdf`) is an **attachment data type**. A **path** is a data model path: property names joined by
`.`, with `[n]` (n from 0) after a list property, for example `root.arbeidserfaring[1].stilling`. A **field** is a path
without the indices (`root.arbeidserfaring.stilling`), the form layouts bind.

## The run

1. Every test file is validated against its schema (the per-app schema below when the app is known, else
   `test.schema.json`) with a standard JSON Schema 2020-12 validator that ignores unknown keywords. An invalid file
   fails without running.
2. Each test runs in a fresh browser session (no cookies). Steps run in order; the first failing step fails the test
   and the rest are skipped. On failure the runner keeps a screenshot and a trace.
3. The **origin** of the stack is given to the runner (or discovered from the runner that started it). Apps are at
   `<origin>/<org>/<app>`. Nothing in a test names a host or port.
   **The app is started for the test** ([The app](#the-app)) before its first step, with the environment its
   [fakes](#fakes) need: by the runner, or by the tool that runs the runner (`studioctl app test`), or not at all
   when the runner is told to test an app that runs already.
4. The runner reads the app's metadata from the running app (`/api/v1/applicationmetadata`) and chooses the
   **driver** by the app-lib major in `altinnNugetVersion`. Layouts come from the app checkout when one is given
   (`ui/<taskId>/` in v9; `ui/layout-sets.json` in v8), else from the running app (`/api/layouts/<set>`,
   `/api/layoutsettings/<set>`).
5. A run keeps, per test: the signed-in user and party, the current **instance**, per form data type the **supplied
   document** (all documents steps gave for it, merged), per attachment data type the **uploaded file names**, and per
   data type the paths that were **not filled** with the reason.

## Steps

### signIn

Signs in as test user `userId` acting for `party`: `"self"` (default) is the user's own party; otherwise a party id the
user can act for. `authenticationLevel` defaults to 2. Cookies from earlier steps are dropped first. The instance (if
any) is kept, so a later step opens the same instance as the new user. Fails when the stack does not know the user or
the user cannot act for the party.

On the localtest stack: the start page's user picker (`#UserSelect`, option values `userId.partyId`, the own party
first) names the choices; `POST /Home/LogInTestUser` with `action=reauthenticate` signs in. The session cookie's token
is the user's token for API reads.

### instantiate

Creates a new instance for the signed-in user's party and makes it current (supplied documents, uploads and not-filled
paths are reset). Optional: the first step that needs an instance creates one this way when there is none.

### data

`task` is the task the process must be on; otherwise the step fails ("the process is on X, not Y"). The instance is
opened in the app frontend on that task. Then, for each entry of `data`, in the order written:

- **Attachment data type** (a list of files): the files (paths relative to the test file's folder) are uploaded with the
  upload component for that data type (a `FileUpload` or `FileUploadWithTag` whose `id` is the dataTypeId), on its page.
  Their file names are added to the uploaded names. An item `{ "file", "tag" }` also chooses the tag option with that
  value for the file and saves it; the stored check then also requires the stored file to carry that tag.
- **Form data type** (a document): the document (inline, or read from an `.xml` or `.json` file) is merged onto the
  supplied document ([Merging](#merging)) and filled into the form ([Driving the form](#driving-the-form)). Only the
  leaves of this step's document are filled; earlier values stay as they are.

Giving a list of files to a form data type, or a document to an attachment data type, fails the step.

Then, in this order:

1. **Stored data.** Wait until the frontend has saved. For each form data type this step supplied, the stored document
   (read through the app API as JSON) must hold the supplied document ([Comparing documents](#comparing-documents)),
   unless `expect.stored` or `expect.storedExact` gives the expected document for that data type, which is used
   instead (for values the backend calculates). Both may also name data types the step did not supply. `stored`
   compares as a subset, `storedExact` exhaustively ([Comparing documents](#comparing-documents)); a data type is
   under one of them, not both (the step fails). The check of the supplied document is always a subset. When the check
   passes, an explicit expectation is merged into the supplied document, so later steps compare against what is
   stored now (a value the backend set or cleared). A row deletion at an index the supplied document has no row for
   (a row the app made) takes that list out of the supplied document, since what it holds afterwards is not known. For each attachment data
   type uploaded to so far, the file names stored must equal the uploaded names (as multisets). A mismatch at a path
   that was not filled is reported as `no visible component for <path> (...)`; it passes when the stored value equals
   the supplied one anyway (the backend set it). The check is retried until it passes or the timeout (default 30 s)
   ends, since saving and backend calculation are asynchronous.
2. **Submit refused**, when `expect.cannotSubmit` is true: the submit button is clicked; an error report must appear
   and the process must still be on `task`.
3. **Validation**, when `expect.validation` is present ([Validation](#validation)).
4. **Text**, when `expect.text` is present: each text must be visible, on the current page or else on some page of
   the task (pages visited in page order). Visible text includes the values shown in text fields, since that is what
   a user sees there.
5. **Submit**, when `submit` is true: the submit button is clicked and the process must leave `task` (or reach
   `expect.process`, `"ended"` or a task id). When it does not, the step fails with the error report's messages.

`submit: true` together with `expect.cannotSubmit: true` is invalid. The **submit button** is the last `Button`
component (no `mode`, or `mode: "submit"`) in the task's layouts, in page order; in a task without one, the last
`ActionButton` with `action` `confirm` or `sign` (apps that send a data task with a process action). When the
frontend does not show that button's page (a page hidden by an expression), or the button, the one before it is used.

A page the frontend does not show (hidden by an expression) is never visited: its components count as not visible.

### action

For non-data tasks and buttons that are not form fields. `task` must be the current task. The button is, in this
order: an `ActionButton` with `action` equal to the step's `action`; a `CustomButton` with an action whose `id` is it;
for `sign`, the `SigningActions` component; for `confirm`, a `Button` with `mode: "confirm"`, else the default
confirmation page's button when the task has no layouts. No button fails the step. Then `expect.process` and
`expect.text` as for `data`.

**Paying** (`action: "pay"` with `outcome`). The payment task has no button of the app's layouts: the frontend starts
the payment itself when the task opens (or shows its pay button for an unpaid one, which is pressed) and sends the
browser to the payment provider, on the stack the front door's Nets Easy fake. There the payer's button is pressed:
`paid` → `#nets-pay`, `cancelled` → `#nets-cancel` (shown only when the app sent a cancel URL; else the step fails),
`declined` → `#nets-fail`. For `paid` and `cancelled` the step waits until the browser is back on the app; for
`declined` the payer stays on the provider's page (`#nets-notice` shown, state `failed`), as at Nets, and a later
`pay` step can still pay. With `expect.process`, a paid payment that leaves the process on the task is followed by the
payment page's next button. Without `outcome`, `pay` is an ordinary action button. While the browser shows the
instance the frontend navigates by itself (to the payment task after the submit that moved the process, and from there
to the provider), so the step does not open the task over it: it waits for the frontend to reach the task or the
provider, and opens the task only when the browser is elsewhere (or the frontend has not followed within 10 s).

### expect

Assertions without driving the form: `process` (`"ended"` or a task id; waits up to the timeout), `stored` and
`storedExact` (as in `data`, explicit documents only), `attachments` (dataTypeId → the stored file names, any order), `pdf` (the data
element of `dataTypeId` must exist, waiting up to the timeout; its text, with runs of white space collapsed to one
space, must contain each of `contains`, also white-space collapsed; a private-use character (U+E000 to U+F8FF) in the
PDF text matches any one character, since a font's alternate glyph without a Unicode mapping comes out as one: the app
frontend's Inter "l" (feature cv05) is written as U+E050; fixture `pdf.json`), `text` (visible on the current page), `payment` (the instance's payment at the stack's payment fake, read from its
inspection API `GET {origin}/localtest/api/nets/payments` and matched on `myReference`, the instance guid app-lib
sends, the latest when there are several; `state`, `amount` in the minor unit, `currency`, and `orderLines` compared
as a subset document; fixture `payment.json`). The fake's store is shared by every app and test on the stack, so a test
matches on its instance and never counts or clears payments.

### fake

Adds or replaces routes of the fake `name`, which the test's top-level `fakes` must declare, from this step on; a route
whose value is `null` is removed. The other routes, the other fakes and the requests recorded so far stay. Routes and
responses are as in [Fakes](#fakes); a response file is read when the step runs (a missing file fails the step). A
runner checks before the app starts that every `fake` step names a declared fake and that its route keys and files are
valid, and refuses the test file otherwise, as for a schema error.

### fill and click (escape hatches)

Address one component by its `id` (inside a repeating group the indexed id, `child-0`, `child-1-0`), in `task` or the
current task. The component's page is found from the layouts; the component must be visible there. `fill` sets the
value as the data-driven fill would for that component type; `click` clicks the button the component renders, then
checks `expect.process` and `expect.text`. Neither updates the supplied documents: a later stored check does not know
about them (use `expect.stored`).

## The app

The app under test is started and stopped for the tests, so that its environment can be set for their fakes (the
owner, 2026-12-26: "The test runner should be responsible for starting the app, so it can easily set the environment
variable if it is declared outside of the steps"). It is started the way the stack runs apps, never in a way of its
own: under studioctl, as `studioctl run -p <app checkout> -d` does (process mode by default, container mode on request,
`--runtime-version` when asked), with each environment variable as `--env KEY=VALUE`, which wins over the shell and
over studioctl's defaults in both modes. studioctl decides ports, the front door's registration and the v8 or v9 setup;
a start returns once the front door lists the app. Two placements do it, with the same rules:

- **The runner on the host** (Node) starts it itself with `studioctl run -d` and serves the fakes in its own process.
- **`studioctl app test`** starts it and runs the runner in its container ([Where the fakes are
  served](#where-the-fakes-are-served)); the runner then only serves the fakes and drives the browser (it is told the
  app runs, and which fakes the app was started with).

The rules:

- **One model for every test.** The app is started also for a test without fakes (with no extra variables).
- **Tests that need the same environment share a start.** The environment a test needs is each of its fakes' variable
  and value. The runner on the host runs tests in file order and compares before each: the same, and the app keeps
  running (a test cannot rely on a fresh app); different, and the app is stopped (`studioctl stop -p <checkout>`) and
  started again with the new environment (without building it again). `studioctl app test` groups the tests by the
  set of fakes they declare (each fake's name and `env`), and per group, in the order of each group's first test file,
  starts the runner and the app, runs the group's tests in file order, and stops both; it builds the app once.
- **An app the run did not start.** If the app answers (`GET <origin>/<org>/<app>/api/v1/applicationmetadata` is 200)
  before the first start, its environment cannot be set, so it is refused with what to do (stop it, or test it as it
  runs). Told to test the running app instead, the runner does not start or stop it, and each test that declares a
  fake the app was not started with fails with a message that says its variables cannot be set.
- **Stopping.** What a run started is stopped at the end of the run (of the group) and when it is interrupted.
- **One checkout per run.** A test for an app other than the checkout's fails without running (`studioctl app test`
  refuses the run before it starts anything).

Under Aspire the AppHost starts the app, so a runner cannot. The equivalent is the AppHost doing what `studioctl app
test` does: the runner image as a container resource on the AppHost's network, and the app resource given each fake's
variable (`WithEnvironment`) at that resource's endpoint, per set of fakes, which means a resource per set of variables
or an AppHost that restarts the app; not built (the README, "Aspire").

## Fakes

Some apps call external HTTP services (a registry, the service owner's receiving system). A test declares fakes of
them at the top of the file, outside the steps (the owner, 2026-12-26: "Just an environment variable that points to a
url accesible from the running app that returns static files or inline json?"; "Steps can later declare what the
response for a particular request should be. The built in assertions should verify that no undeclared url has been
called on the fake server"; "I think I would favor a solution where the test runner hosts the fake apis on the
container network").

```json
"fakes": {
  "skatt": {
    "env": "SkattClient__BaseUrl",
    "routes": {
      "GET /api/v1/person/*": { "file": "fakes/person.json" },
      "POST /api/v1/innsending": { "status": 202, "json": { "id": "abc" } }
    }
  }
}
```

- **Each fake has an address of its own**, `http://<host>:<port>/` with nothing after the slash: a port per fake
  ([where](#where-the-fakes-are-served)), so a client that requests a root-relative path (`/api/…`) reaches the fake
  as well as one that joins relative paths onto its base. The app is started with `env` set to that address. `env` is
  the app's configuration key as an environment variable (`Section__Key`); an environment variable wins over the app's
  `appsettings*.json` in app-lib 8 and 9. Two fakes of one test cannot set the same variable.
- **Routes** are keyed `METHOD /path`: one of `GET POST PUT PATCH DELETE HEAD OPTIONS`, one space, the request's path
  starting with `/`. In the path `*` matches any characters except `/`, `**` any characters. A request
  matches a route with its method and a pattern that matches its path, without the query and
  percent-decoded per segment (`/employers/Ukjent%20AS` matches `/employers/Ukjent AS` and `/employers/*`).
  **Precedence**, when several match: a path without wildcards first; then the pattern with more characters that are
  not wildcards; then the route added or replaced last (a `fake` step's, over the declaration's).
- **Responses**: `status` (default 200), `headers` (names compared without case), and the body: `file` (relative to
  the test file's folder; content type from the extension: `.json` application/json, `.xml` application/xml, `.txt`,
  `.html`, `.csv` as text with charset utf-8, `.pdf`, `.png`, `.jpg`/`.jpeg`, `.gif`, `.svg`, otherwise
  application/octet-stream), or `json` (any JSON value, `null` included; application/json), or neither (an empty
  body). `contentType` overrides the content type; a `content-type` in `headers` overrides both. `file` and `json`
  together are invalid.
- **Undeclared requests fail the test** (always on, no opt-out): a request to a fake that no route matches, or to a
  fake the running test does not declare (a port another test's fake has), is answered `501` with an RFC 9457 problem (`application/problem+json`) whose `detail` names the
  method and the path, and is recorded. After the steps, also when a step failed, a test with any such request fails,
  listing each as `METHOD <fake><path> -> 501` with the path as the app sent it (the same request repeated: once, with
  `(n times)`). 501 rather than 404 so that an app does not take it for a domain
  answer ("no such person") and carry on.
- **Recorded requests.** The runner records every request to a fake during the test: the fake, the method, the path
  with the query, the headers (names in lower case), the body as text (cut at 1 MiB), the route that
  answered (or none) and the status. They are the basis of a later `expect.requests` assertion; there is none yet.
- **State is per test.** Each test starts with exactly its own declaration's routes and no recorded requests. A
  request that arrives while no test runs is answered `501` and reported as a note at the end of the run.

Fixtures: `fakes.json` (matching, precedence, responses, `fake` steps, undeclared requests, the app's environment).

### Where the fakes are served

The fakes are served by the runner, one HTTP listener per fake name (its own port) for the whole run, and the app is
started with each fake's address as the app can reach it. That depends on where the runner and the app run:

| Runner | App | Each fake listens on | The app is given |
| --- | --- | --- | --- |
| On the host (Node), starting the app | A process on the host (studioctl's default) | `127.0.0.1`, a free port | `http://<public host>:<port>/` |
| On the host (Node), starting the app | A container on the stack's network (`--app-mode container`) | every interface, a free port | the same: the public host is mapped to the host gateway in the app container |
| In its container on the stack's network, with a network alias (`studioctl app test`) | A container on the stack's network | a port of the container | `http://<alias>:<port>/`; nothing is published on the host |
| The same | A process on the host | a port of the container, published on a free port of `127.0.0.1` | `http://127.0.0.1:<published port>/` |

The rule for the runner on the host: the app reaches the platform at the stack's public host (`local.altinn.cloud` by
default), on the host and in an app container alike (there that name resolves to the host gateway, where the front
door publishes the public port), so the fakes are on that host at their own ports; the ports are free (goal 5). In its
container the runner is on the stack's network under an alias, where an app container reaches it directly; an app on
the host reaches it only through a published port, which is free and on loopback only. The runner's options
(`--fakes-listen`, `--fake-port`) set the interface and the ports; with `--app-running` the caller that started the app
names each fake's port (`--fake-port`), and only those fakes are served. The README says which rows were run.

**The browser** inside the runner's container reaches the app, the front door and sign-in exactly as a developer's
browser does, at the stack's public origin: the public host and its subdomains resolve to the host gateway in that
container, as in every container of the stack (pdf3's Chromium reaches the app's page the same way), so cookies and
redirects are the ones a developer gets.

## Documents

### Merging

`merge(base, patch)`, for a partial document merged onto what earlier steps supplied:

- **Objects** merge key by key. A key missing from the patch keeps the base's value; a key in the patch is merged onto
  the base's value of that key (absent when the base lacks it).
- **Explicit `null` deletes.** `null` for a field clears it (the stored value is then expected empty). `null` for a list
  of rows (a repeating group) deletes every row; `null` for a list of values (a multi-value component) clears it.
- **Lists merge by index.** Item `i` of the patch is merged onto row `i` of the base; rows of the base beyond the
  patch's length are kept, items beyond the base's length are new rows. `{}` leaves a row as it is.
- **A `null` item deletes that row.** Indices in one patch are the rows' positions **before** the patch: `[null,
  {"x": 1}, null]` deletes rows 0 and 2 and changes row 1, which ends at index 0. Nested lists alike, with the outer
  rows' indices also as before the patch; deleting a row deletes the rows inside it.
- A `null` item is only for a list of rows. In a list of values it is an error (the per-app schema refuses it, and
  the runner fails the step); to clear a multi-value field give `null` or `[]` for the field.
- Anything else (text, number, boolean) replaces.

A list is a **list of rows** when one of its items (in the patch or the base) is an object, or when a repeating group
is bound to its field in the task's layouts; otherwise it is a list of values. Fixtures: `merge.json`; deletions and
their order: `resolve.json` (`plan`).

### Leaves

The leaves of a document, in document order (the order keys appear in the file): a text, number, boolean, null, an
empty object, or a list whose items are all non-objects (one value for a multi-value component such as `Checkboxes`).
A list holding objects is a repeating group: each item is walked with its index in the path. Fixtures: `leaves.json`.

### XML documents

An XML document is read into the same shape as the JSON the app API returns: the document element itself is dropped
(it is the model's class) and its content is the document. Child elements become keys (namespace prefixes removed),
siblings with the same name become a list, an element's text (trimmed) becomes a text value, an empty element or one
with `xsi:nil="true"` becomes null, attributes are ignored. Values stay text; [comparison](#comparing-documents) makes
`42` equal `"42"`. A single element cannot be told from a one-item list; comparison allows for that. Fixtures:
`xml.json`.

### Comparing documents

`compare(expected, actual)` lists the paths where they differ. It is a **subset** comparison: every leaf of `expected`
must be equal in `actual`; fields only in `actual` are ignored.

- **Objects** compare key by key; a missing key in `actual` is an empty value. A key matches the same key, else the
  one key of the other document that equals it without case (an app's JSON may spell a property differently from the
  model schema the test is written against: Seres attributes are `versjon` in the JSON and `Versjon` in the schema).
- **Lists** compare item by item and must have the same length (an empty list equals a missing one). A non-list
  equals a list holding just it.
- **Leaves** are equal when, in this order: both are empty (null, `""`, missing or an empty list all count as empty;
  an empty and a non-empty value differ); either is a boolean and both are the boolean or its text `true`/`false`
  (lower case); both are numbers or decimal texts (optional sign, digits with an optional fraction, optional exponent)
  with the same numeric value; both are a date `YYYY-MM-DD` or that date at midnight (`T00:00`, `T00:00:00`, optional
  fraction of zeros, optional `Z` or any offset such as `+01:00`: a Datepicker with `timeStamp` stores local midnight) with
  the same date; otherwise the text is exactly the same
  (case and white space count).

`compareExact(expected, actual)` is the **exhaustive** comparison (`storedExact`): the differences of `compare`, then
every path where `actual` holds something `expected` lacks: each non-empty leaf of `actual` at a path `expected` does
not give (an empty stored value, an empty object or an empty list there is not a difference), listed with its stored
value in document order. Extra list rows are already a length difference of `compare`; a list `expected` lacks
entirely is listed leaf by leaf with its row indices. The same normalisation applies, including a single value against a
one-item list (the path then carries `[0]`).

Fixtures: `compare.json` (`"mode": "exact"` for the exhaustive comparison).

## Resolving a field

For a field of a data type in a task, the **candidates** are the components in the task's layout set with a
`dataModelBindings` entry (any key) whose target is that field and data type, in page order (the layout settings'
`pages.order`, or the `order` lists of `pages.groups` one after the other, else file name order) and then layout order. A binding is either a field text, whose data type is the
layout set's `defaultDataType`, or `{ "field", "dataType" }` (`dataType` defaulting likewise). `RepeatingGroup`
components are not candidates for fields (their `group` binding names a list). Each candidate carries the repeating
groups around it, outermost first, found through `children` (a `n:` prefix in a child reference is ignored).

A candidate is **fillable** when its type is one of `Input`, `TextArea`, `Dropdown`, `RadioButtons`, `Checkboxes`,
`Datepicker`, `MultipleSelect`, `TimePicker`, `Address`, `PersonLookup`, `OrganisationLookup`, `OrganizationLookup`
(compared without case) and it is not `readOnly: true`. A candidate carries the `dataModelBindings` key it is bound
with (`zipCode` of an `Address`). Only candidates with as many
groups around them as the path has indices are used. Fixtures: `resolve.json` (`resolve`).

## Driving the form

For one document (the step's patch): first take out its **row deletions** (each `null` item of a list of rows, and
each `null` for a whole list of rows); a deleted row's place is `{}` for what follows, and a `{}` row produces no fill.
Then take the [leaves](#leaves); a leaf with no fillable candidate is **not filled** (reason: nothing is
bound, the list depth does not match a group, or why each candidate is not fillable). The rest are filled in this
order: the page of the first candidate, the top-level component on that page that holds it (the outermost group, or
the component itself), the row indices (shorter first when one is a prefix), then layout order (fixture:
`resolve.json`, `plan`).

A leaf is filled with the first candidate that is visible: go to its page; select the tab of each `Tabs` component
around it (a component in a tab's `children` shows only while that tab is selected); for each group around it, the group must be
visible and row `i` must be open (an existing row is opened for editing; the row after the last is added with the
group's add button; any later row fails); the component's id in the row is `<id>-<row>` (`<id>-<outer>-<inner>`
nested). When no candidate is visible, the leaf is not filled (`no visible component for <path>`). That is not a
failure by itself: the stored check decides.

After the fills, the row deletions are performed, so the fills' row indices (rows before the patch) are still right:
deletions inside a row that is itself deleted are dropped, and the rest run highest index first, comparing the index
vectors (outer rows, then the row) outermost first, so no deletion moves a row still to be deleted. Each uses the
repeating group bound to the list with as many groups around it as the list has outer rows: the group must be visible
(else the step fails), and its row's delete button is clicked (and the frontend's delete warning confirmed); a group
that offers no delete button for the row, or a row that does not exist, fails the step. Deleting every row deletes
every row the group shows, also rows the steps did not supply.

How a value is entered, per type: the text of the value (`Input`, `TextArea`; a number into an `Input` with
`formatting.number.decimalSeparator` is typed with that separator); `YYYY-MM-DD` typed in the
component's `format` (day, month and year tokens such as `DD/MM/YYYY` or `dd.MM.yyyy`), else `DD.MM.YYYY`
(`Datepicker`); `HH:mm` or `HH:mm:ss` as hours, minutes and seconds (`TimePicker`); the input of the binding key
(`address`, `careOf`, `zipCode`, `houseNumber`; `postPlace` is looked up by the frontend from the zip code and only
compared) (`Address`); for a lookup only the key binding is entered (`ssn` of a `PersonLookup`, with the supplied
`lastName`, else the last word of `fullName`, as the surname the lookup requires; `orgnr` of an
`OrganisationLookup`) and the search started, after which the frontend sets the other bindings from the registry, so
their supplied values are compared, not entered; the option whose value is the value's text (`Dropdown`, `RadioButtons`); each
option whose value is in the list, or in the comma-separated text, checked and the rest unchecked (`Checkboxes`,
`MultipleSelect`). An option that does not exist fails the step. `null` clears a text field.

## Validation

`expect.validation` maps a form dataTypeId to paths and, for each path, the message or messages expected there; an
attachment dataTypeId maps straight to the message or messages expected at its upload component (shown at the
component, or error report entries linking to it), and then no error on that data type is unexpected.

- **Expected messages:** for each path, the visible candidates (any type) bound to it are found as for filling; a
  candidate in a closed repeating-group row has its row opened first (the frontend shows a row's messages only while
  it is open). The messages they show (errors, warnings and information) and, after a refused submit, the error report
  entries that link to them are collected; an entry that links to the component without a row (the report's form for
  a field of a closed row) counts for every row of it. Each expected message must be contained in one of them after white space is collapsed
  (case counts). When no candidate is visible (a field of a subform's data element, or one no component of the task
  shows), the messages the app's validation API reports at that data type and path are used instead; none there fails
  the path.
- **No other errors:** every validation error of the instance must be at a listed path. The errors are those the
  app's validation API reports with severity error (`GET …/validate`; field and data element give the data type and
  path), and, after a refused submit, the error report's entries (an entry links to a component, whose binding and row
  give the path; an entry linking to a component in a repeating group without its row gives the path without indices,
  which matches a listed path of that field in any row; an entry without a component is always unexpected). Warnings and information are not required to be listed.

- **Errors not at a field** (a task validator's, such as missing signatures, or one about a form data element as a
  whole; error report entries without a component) are listed under the key `$task`: each message there must be among
  them, and then the ones matching it are expected.

So `"validation": {}` means: no validation errors on the instance. Paths are addressed by data model path, never by
component id, so a test survives layout changes.

## The per-app schema

Generated from an app checkout: the base schema with `data`, `expect.stored` (and `expect.storedExact`, which shares its definition), `expect.validation` and
`expect.attachments` narrowed to the app. A runner regenerates it on every run that has the app checkout and writes it
as `app-tests.schema.json` beside each folder of that app's tests, only when the content changed; with a check option
it fails instead of writing. A runner in a container with the tests mounted read-only writes it to a file it is told
(`--schema-out`) instead, and its caller (`studioctl app test`) copies it beside the tests under the same rule. A test file names it with `"$schema": "./app-tests.schema.json"`.

- `app` must be the app's id.
- `data` accepts only the app's data types: a form data type takes the model's partial document or a path ending in
  `.xml` or `.json`; an attachment data type takes a list of paths. `expect.stored` and `expect.storedExact` take form data types only.
- The model schema is `models/<last segment of classRef>.schema.json`, else `models/<dataTypeId>.schema.json`
  (matched without case). Without one, any object is accepted (and the runner says so).
- The partial copy keeps only structure: `type`, `properties`, `items`, `prefixItems`, `additionalProperties`, `$ref`,
  `allOf`, `anyOf`, `oneOf`, `title`, `description`, and the `$defs`/`definitions` containers. `required`, value
  constraints (`minimum`, `maxLength`, `pattern`, `enum`, …) and Altinn's `@xsd…` keywords are dropped: documents are
  partial and tests feed invalid values on purpose. Every `type` also allows `null` (null clears a field). An object
  with `properties` and no `additionalProperties` gets `additionalProperties: false`, so a misspelt field is an error.
  An `allOf` is closed where it stands instead: its branches (and the definitions an `allOf` branch refers to by
  `$ref`) stay open, since each branch sees only its own properties, and the node holding the `allOf` gets
  `unevaluatedProperties: false`, which sees the properties of every branch.
  Every internal `$ref` (`#…`) is rebased to the copy's place in the generated document (`#/$defs/model:<dataTypeId>…`).
- `expect.validation.<dataTypeId>` keys must be paths of the model, a leaf or an object or list itself (a backend
  validator may report at a repeating group's list): the paths are listed (`propertyNames`): those
  without lists by `enum`, those with lists by an ECMA-262 regular expression where each list index is `\[\d+\]`.
- Output is deterministic: keys sorted at every level, two-space indentation, a final newline, no timestamps.

Fixtures: `appschema.json` with the app in `fixtures/app`. The format is plain JSON Schema 2020-12, so any standard
validator works (in .NET, for example, JsonSchema.Net); unknown keywords must be ignored.
