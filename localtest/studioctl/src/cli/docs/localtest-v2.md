# localtest-v2

`studioctl env up -r localtest-v2` runs the Altinn Platform's own services instead of localtest's emulation of them,
so an app can be tested against the real Register, Profile, Authentication, the PDP, Access Management, Storage,
Events, the Resource Registry and Notifications. The images are built in the
[localtest-research](https://github.com/ivarne-agent/localtest-research) repository, with small local stand-ins for
Azure. Beside them run a localtest app for the test-user login and the token helpers, a shared Postgres, and the same
pdf3 and workflow engine as the `localtest` runtime.

Apps run against it as they run against localtest. `studioctl run` gives them the same platform URLs.

## The front door

The localtest app's container is the front door. It is the only container with a published port, and serves
`http://local.altinn.cloud:8000`. It forwards each platform path prefix to the service behind it, and `/{org}/{app}`
to the app.

studioctl-server registers each app it discovers with the front door, whether `studioctl run` or an IDE started it.
The front door then deploys the app to the platform the way Altinn Studio does:

- the application metadata and texts to Storage
- the policy to the PDP
- the users in the app's `testData.json` to the Register

The Resource Registry and Access Management then pick up the app's resource, policy subjects and test users.

The front door reaches an app on the host as `host.docker.internal:<port>`, so apps listen on every interface while
localtest-v2 runs. `studioctl run` waits until the front door has registered the app. With `--dev-frontend`, it also
routes `http://app-frontend.local.altinn.cloud:8000` to the frontend dev server on the host's port 8080 for as long as
the run lasts.

## Which runtime runs

Only one runtime runs at a time, since both serve the same host names and port. `env up` refuses to start one while
the other runs. `env down`, `env status`, `env logs` and `env reset` act on the one that runs, unless `-r` names
another.

studioctl reads whether localtest-v2 runs from its containers. When they are gone without `env down`, such as after a
restart, studioctl treats it as down. When they run but the front door does not answer, `studioctl run` stops and
names `env up -r localtest-v2` and `env down -r localtest-v2`.

## Component groups

Optional groups of services are off by default. `--with <group>` starts a group with what it depends on, and
`--without <group>` leaves out a group's own containers. `env up --help` lists the groups. `--with arbeidsflate` serves
the Altinn inbox on `http://af.local.altinn.cloud:8000`, and `--with access-management` the Access Management GUI, where
a test user sees their parties, roles and access packages and delegates them, on
`http://am.ui.local.altinn.cloud:8000/accessmanagement/ui`. Both need `studioctl env hosts add`. While the
access-management group runs, an app's party switch on the way to the inbox and its access management link go to the
GUI. A request to a service whose group is off answers `503` with the `env up` command that starts it.

## The platform proxy

The default stack runs the platform proxy of the runtime clusters, which adds the platform access token and
subscription key that apps on the v9 app libraries no longer send. Each registered app has its own route to it,
`http://local.altinn.cloud:8000/platform-proxy/<org>/<app>/<api>/`; a v9 app whose platform endpoints go there gets its
calls to production Register and Profile accepted, one whose endpoints go to the platform directly gets `403`. In
minimal mode the front door answers the same route itself, from the services it emulates. `studioctl run` and
`studioctl app env` write a v9 app's platform endpoints there, in its runtime directory, whenever it runs against
localtest-v2, in both modes, and a v8 app's in its environment (it still signs its own token, which the proxy
replaces).

A stack serves one service owner, as a runtime cluster does: `env up -r localtest-v2 --service-owner <org>` (default
`ttd`; `env status` shows it). The proxy signs for that owner's apps; `studioctl run` and `app env` refuse an app of
another org with the command that starts the stack for it, and the front door answers its proxy route with the same
message. A running stack keeps its service owner; another value recreates the proxy and the front door.

## Minimal mode

`--minimal` runs five containers: Postgres, Storage, the workflow engine, the front door, which then emulates the other
services, and `otel-files` (below).
Use it for quick work and an app's own tests, not to test authorization:

- authorization permits every request
- each container keeps its data in memory, so nothing is kept between starts and `env reset` has nothing to delete
- it takes no `--with` or `--without`, and `--dev-<container>` only for the containers it starts

`env status` says when the stack runs in minimal mode. `env up` stops a stack that runs in the other mode first.

### Telemetry files

Minimal mode also runs `otel-files`, an OpenTelemetry collector that writes what the stack sends to JSON Lines files on
the host. A failed test can then be debugged without starting anything else. The containers always send to it, and so
does an app started with `studioctl run` or from an IDE (`app env`), v8 or v9: see [The app's telemetry](#the-apps-telemetry).

The files are under `<studioctl home>/data/infra/localtest-v2/telemetry/`, with a folder per service name and a file
per signal. `env up` in minimal mode empties the folder, and `env down` deletes it. The files rotate, so metrics,
which every container sends every 5 seconds, keep about the last hour. The bundled
[app-development skill](../../../agents/_skills/app-development/SKILL.md#telemetry-files-in-minimal-mode) has the
`jq` commands that read them.

## Monitoring

`--with monitoring` starts an OpenTelemetry collector, VictoriaMetrics, VictoriaTraces, VictoriaLogs and Grafana at
`http://local.altinn.cloud:8000/grafana/`, with the Altinn Studio dashboards. Every other container then exports
OpenTelemetry under its container's name, and the apps send theirs there too ([The app's telemetry](#the-apps-telemetry)).
The data lives in the containers and goes with `env down`.

### The app's telemetry

While the stack runs an OTLP receiver (the monitoring group's collector, or minimal mode's `otel-files`), `studioctl run`
and `app env` point the app at it over OTLP/gRPC, the protocol a v9 app's runtime version fixes and app-lib 8's default:

- an app on the host: `OTEL_EXPORTER_OTLP_ENDPOINT=http://127.0.0.1:<port>`, the receiver's gRPC port, which the stack
  publishes on loopback only, on a free port `env up` picks when the receiver starts and records in the state file
  (the manifest's `otlpReceiver.published`). A running receiver keeps its port across `env up`; after `env down` it
  may get another, and an app started before then learns it when it restarts. `env status`
  shows it, for another program to point at. It is the same with `--host` and `--port`: it is no public origin, and
  nothing in a browser reaches it. A collector of your own on 4317 does not get in the way;
- an app container (`--mode container`): the receiver on the stack's network, `http://otel-collector:4317` or
  `http://otel-files:4317`;
- a v9 app also gets its runtime version's `OTEL_EXPORTER_OTLP_PROTOCOL=grpc`, service name and resource attributes; a
  v8 app `AppSettings__UseOpenTelemetry=true` and `AppSettings__UseOpenTelemetryCollector=true`, and both
  `OTEL_METRIC_EXPORT_INTERVAL=15000`.

Without a receiver (the default stack without `monitoring`) none of these are set, as against the localtest runtime
without its collector. An endpoint in the shell wins. The front door's `/otlp` forwards OTLP over HTTP on the public
origin to the running receiver, for a program that cannot send gRPC, such as a browser or a script
(`OTEL_EXPORTER_OTLP_ENDPOINT=http://local.altinn.cloud:8000/otlp` with `http/protobuf`); the apps get the gRPC receiver.

app-lib starts a trace of its own for each request it receives (it ignores the caller's `traceparent`, by design), so an
app's request shows as two traces: the front door's span that forwarded it, and the app's trace with its own spans, the
front door's spans of the app's calls to the platform, and the platform services' spans.

## Another address

`--host <name> --port <n>` serves the stack on `http://<name>:<n>`, and `--port 0` picks a free port. `env status`
prints the origin, and `studioctl run` and `app env` use it. The name and its subdomains must resolve to 127.0.0.1, and
`env up` prints the hosts-file line to add when they do not.

## Maskinporten

An app that runs against the stack needs no Maskinporten client of yours. `studioctl run` and `app env` write a local
client into the app's secrets directory, for the stack's own Maskinporten at
`http://local.altinn.cloud:8000/localtest/api/maskinporten/` (or the `--host` and `--port` you chose), with the client
id `<org>-localtest` and a key generated once for the app and kept. Nothing in it expires, and nothing rotates it. The
app then gets its service-owner tokens the way it does in a cluster: a token from Maskinporten, exchanged by the
platform's Authentication. The stack's exchange makes a `<org>-localtest` client act as `ttd`.

A client you store with `studioctl app maskinporten set` is used instead, and is never overwritten. The stack's
exchange also accepts tokens from test and production Maskinporten, checked against their own published keys, so such a
client works against the stack too. The exchange then gives the organisation that Altinn's organisation list names for
the client's organisation number, as the real platform does. Reaching test or production Maskinporten needs the
internet, and the local client works without it. `studioctl app maskinporten remove` goes back to the local client on
the next run. `show` and `doctor` report only a client you stored.

## Apps in containers

`studioctl run --mode container` builds the app's image from its `Dockerfile` and runs it on the stack's network,
`localtest-v2_network`, where the front door reaches it as `http://<org>-<app>:5005`. The public host names map to
the host inside the container, so the app calls the platform through `http://local.altinn.cloud:8000`, as a process
does. It gets the same settings as a process run, with the access-token certificate mounted at `/certs` and the secrets
directory, with the local Maskinporten client, at `/mnt/app-secrets`. `env down`
removes an app container that still runs.

- Container mode works only at the default address, so `run --mode container` is refused after `env up --host` or
  `--port`.
- A monorepo test app that references projects under `src/App` does not build in container mode, because the
  generated `Dockerfile` does not copy `src/App/PackageVersioning.props`. The `localtest` runtime has the same
  limit. Run such an app as a process.

The apps share the stack's network rather than a network of their own, because a separate network does not work with
Podman 5.7 and netavark. With the front door on both networks, netavark forwards the published port to the front
door's address on one network only, and isolates the bridges from each other, so callers on the other network time
out. With the front door on the stack's network only, the same isolation keeps the app and the front door from
reaching each other through the host gateway, and the Docker API that studioctl uses cannot create a network without
it. A separate network would need the front door to listen on the public port on the apps' network, under an alias
for the public host names.

## Images

The embedded [manifest](../internal/localtestv2/manifest/README.md) pins every localtest-v2 image, so
`STUDIOCTL_IMAGE_*` does not apply. `--latest` runs the newest build from the research repository's main branch of
each image built there. `--dev-<container>[=<path>]` builds a container from a `Dockerfile`, or from the directory that holds one,
and runs it instead. The path defaults to the current directory:

```sh
cd localtest-research/localtest/components/storage
studioctl env up -r localtest-v2 --dev-storage
```

## Not supported yet

- pgAdmin. `env up -r localtest-v2` refuses `--monitoring` and `--pgadmin`, and its monitoring is `--with monitoring`.
- Apps in containers at another address than the default.
- `studioctl doctor` checks.

## How it is built

- The [manifest](../internal/localtestv2/manifest/README.md) describes the containers, and its README holds the
  conventions the runtime and the images share, such as tags, ports, health, the certificate, volumes and service
  names. Change a container in the manifest, not in Go code. The golden file in
  `internal/cmd/env/localtestv2/testdata/` shows the effect.
- The runtime in `internal/cmd/env/localtestv2` follows the [env runtime rules](../README.md#development). It starts
  the containers, gives them each other's addresses as service discovery variables, checks their health from a probe
  container, and builds the `--dev-<container>` images.
- studioctl carries no proxy, route table or provisioning for localtest-v2. Those are the localtest image's, and
  studioctl-server and `studioctl run` only register apps and routes with the front door.
- `internal/localtestv2` holds the state file, which records the configuration the stack was started with. Code
  outside the `env` commands asks `localtestv2.Current` whether the stack runs. It checks the containers as
  `Env.Active` does, and only then reads the state file, since a state file alone does not mean that the stack runs.
