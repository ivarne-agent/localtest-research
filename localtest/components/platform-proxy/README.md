# platform-proxy

The runtime clusters' platform proxy (`vendor/`, upstream `Altinn/altinn-studio` `src/Runtime/platform-proxy`, Go; see
`vendor/UPSTREAM.md`): it forwards an app's calls to the platform's APIs and adds what the platform requires of them,
a **platform access token that names the app** and the app's APIM subscription key. Since
[altinn-studio#22656](https://github.com/Altinn/altinn-studio/pull/22656) (2026-12-18, 9.0.0-preview.19) the v9 app
libraries send neither: in a runtime cluster the proxy adds both, and production Register and Profile, which this stack
runs, refuse a call without the token (`403` on `register/api/v1/parties/partylist` and `profile/api/v1/users/{id}`, so
sign-in and instantiation fail). This component runs the real Go code, built with a `localtest` tag that gives it its
three Kubernetes inputs without Kubernetes (task 71; the owner, 2026-12-25: "Add the platform proxy, but use the real
.go code, not something hacked together in C#").

It is part of the **default stack** (the owner, 2026-12-25: "Make it default once the image is pinned, and remove the
fallback code"; it began as an optional group, see "Verified", "Cost"). It is stateless and small: one Go binary on `scratch`, no
database, nothing provisioned. Minimal mode runs no proxy container: the runners give `platform-proxy` the front door's
address there, as for every emulated service, and the front door answers the same route itself
(`localtest/Emulation/PlatformProxyEmulation.cs`): a registered app's `/platform-proxy/<org>/<app>/<api>/…` is answered
as `/<api>/…` by the emulated services, which check no token, and an unregistered app gets the same `404`. So an app's
platform base is `{origin}/platform-proxy/<org>/<app>/` in both modes.

| Path                                                                          | What                                                                                                                                                                                                    |
| ----------------------------------------------------------------------------- | ------------------------------------------------------------------------------------------------------------------------------------------------------------------------------------------------------- |
| `vendor/`                                                                     | Upstream's Go module of the proxy (`cmd/`, `internal/`, `go.mod`, `go.sum`, `Dockerfile`, `README.md`) and the shared module `src/common/go`, in the monorepo layout, blob for blob, plus `UPSTREAM.md` |
| `patches/0001-kubernetes-client-seam.patch`, `0002-plain-http-upstream.patch` | The two localtest changes to upstream's code, applied at build: each moves a piece of upstream's code unchanged into a new file built `//go:build !localtest` (Go's `#if !LOCALTEST`)                   |
| `fakes/cmd/platform-proxy/`                                                   | The localtest build's counterparts, `//go:build localtest`: `kubernetes_localtest.go` (a fake clientset), `upstream_localtest.go` (http allowed), and the fake's tests                                  |
| `Dockerfile`                                                                  | Mirrors upstream's (`golang:1.27.3-trixie` builder, `scratch` runtime); each difference is marked `localtest:`                                                                                          |
| `go-test.sh`                                                                  | Builds the patched tree in a scratch directory and runs `go vet`, `go build` and upstream's `go test ./...` without and with the tag                                                                    |
| `smoke-test.sh`                                                               | Through the front door, see "Tests"                                                                                                                                                                     |

## How a request goes

```text
v9 app ── http://local.altinn.cloud:8000/platform-proxy/<org>/<app>/register/api/v1/… ──▶ front door
front door: the app must be registered; every l5d- header removed; l5d-client-id: <org>-<app>-deployment.default.serviceaccount.identity.linkerd.cluster.local
          ── http://platform-proxy:5040/register/api/v1/… ──▶ platform proxy (upstream's code)
proxy: identifies the app from l5d-client-id (identity), replaces any token and key the app sent,
       signs a token (iss <org>, urn:altinn:app <app>) with the stack's certificate, adds Ocp-Apim-Subscription-Key
          ── http://local.altinn.cloud:8000/register/api/v1/… ──▶ front door ──▶ register
```

**App identity.** In a cluster Linkerd's inbound proxy sets `l5d-client-id` to the calling pod's mTLS identity, the
service account the app chart gives the app (`<org>-<app>-deployment` in `default`), and removes any value the app
sent; upstream's `identity` package takes the app from that account's Helm release. Locally the apps are host processes
(`studioctl run`, an IDE, an Aspire AppHost) or containers that all reach the front door through the host gateway, so
nothing in the connection tells them apart. The address does: each app gets its own base on the front door,
`/platform-proxy/<org>/<app>/`, and the front door stands where Linkerd stands. It answers only for an app it has
registered (a `404` problem otherwise), removes every `l5d-` header the client sent, sets `l5d-client-id` to the app's
account and strips the prefix (`localtest/Proxy/PlatformProxyRoute.cs`). An app therefore cannot name another by
sending the header; it could call another registered app's route, which is the local form of the hole upstream
documents itself: any pod in the apps' namespace can mount the certificate the proxy signs with and sign for any app.
Rejected: a listener per app (a port per app in the manifest, which knows no apps, or a dynamic port map in the proxy,
which is upstream code); the app sending its own identity (a production app sends nothing of the kind); one proxy per
app (a container per app). The app sends exactly what a deployed v9 app sends.

**What the fake clientset holds** (`fakes/cmd/platform-proxy/kubernetes_localtest.go`). Upstream's `identity`,
`subscriptionkey` and `signingsecret` packages take a `kubernetes.Interface` and run their informers and reads
unchanged against client-go's fake clientset, which the localtest `kubernetesClient` fills: the `accesstoken` Secret in
`default` from `/accesstoken/accesstokencredentials.pfx` (the stack's shared certificate, mounted in every container,
the path apps mount it at in a cluster; read again when it changes), and for each app the front door lists
(`GET http://localtest:8080/localtest/api/apps`, every second) its service account `<org>-<app>-deployment` (release
`<org>-<app>` in Helm's annotation and the chart's label) and its subscription key Secret `<org>-<app>` in the proxy's
namespace with the key `localtest`, which nothing in the stack checks. A deregistered app loses both.

**Signing.** Upstream's `accesstoken` package signs with the stack's certificate: header `alg` RS256, `kid` the SHA-1
thumbprint in upper-case hex and `x5t` its base64url (what IdentityModel's `X509SigningCredentials` write, as
`Altinn.Common.AccessTokenClient` does), claims `iss` the service owner, `urn:altinn:app` the app, `aud`
`platform.altinn.no`, five minutes. Every component's `IPublicSigningKeyProvider` fake returns the shared certificate for
any issuer, so production Register and Profile validate it unchanged. One proxy signs for one service owner, as one
proxy runs per runtime cluster: the manifest's `PLATFORM_PROXY_SERVICEOWNER` is `ttd`, and an app of another org gets
`403` from the proxy (`not_an_app`).

## What changed, and why

| Change            | What                                                                                                                                                                                                            | Why                                                                                                                                                                                               |
| ----------------- | --------------------------------------------------------------------------------------------------------------------------------------------------------------------------------------------------------------- | ------------------------------------------------------------------------------------------------------------------------------------------------------------------------------------------------- |
| Patch 0001        | `run` in `cmd/platform-proxy/main.go` calls `kubernetesClient()`; upstream's `rest.InClusterConfig` and `kubernetes.NewForConfig`, unchanged, move to the new `cmd/platform-proxy/kubernetes.go` (`!localtest`) | The proxy reads its three inputs from the Kubernetes API; the localtest build returns the fake clientset instead. Running a Kubernetes API server for three objects is out of proportion          |
| Patch 0002        | `parseUpstream` in `cmd/platform-proxy/config.go` accepts `http` when `plainHTTPUpstreamAllowed()`; the new `cmd/platform-proxy/upstream.go` (`!localtest`) says never                                          | The stack's platform, the front door, is plain http. The localtest build allows it only with `PLATFORM_PROXY_ALLOW_HTTP_UPSTREAM=true`, so upstream's `TestParseUpstream` passes with the tag too |
| `-tags localtest` | The Dockerfile's `go build`                                                                                                                                                                                     | Selects the fakes                                                                                                                                                                                 |

Nothing else of upstream's code is changed: the routing (`internal/proxy/route.go`), the request path and header
handling (`internal/proxy/proxy.go`), identification (`internal/identity`), token minting (`internal/accesstoken`),
the subscription keys, the signing certificate's watcher, the health and telemetry code all run as upstream wrote them.
Both patches are proposed upstream as a "runs without Kubernetes" mode ([`../../upstreaming/platform-proxy.md`](../../upstreaming/platform-proxy.md)).

**The image** (each `localtest:` line explains itself): the component folder as the context (`vendor/src/…` in the
monorepo layout), `docker.io/library/` before the Go image, `SSL_CERT_FILE` for `go mod download` behind the sandbox's
TLS-intercepting proxy (absent in CI), the patches and fakes, `-tags localtest`.

## Configuration

The manifest's `platform-proxy` envs; `port` 5040 (the apps' port, which the front door forwards to), `healthPort` 5041
with `health` `/health/live` (upstream's probe port, which forwards nothing).

| Variable                             | Value                                                                            | Why                                                                                                                                                                          |
| ------------------------------------ | -------------------------------------------------------------------------------- | ---------------------------------------------------------------------------------------------------------------------------------------------------------------------------- |
| `PLATFORM_PROXY_UPSTREAM_URL`        | `{{origin}}`                                                                     | The platform's origin, the public origin as apps see it, so the components see the `Host` they see from apps; reached through the host gateway as every container reaches it |
| `PLATFORM_PROXY_ALLOW_HTTP_UPSTREAM` | `true`                                                                           | Patch 0002                                                                                                                                                                   |
| `PLATFORM_PROXY_SERVICEOWNER`        | `ttd`                                                                            | The issuer of the tokens and the only org whose apps the proxy identifies                                                                                                    |
| `POD_NAMESPACE`                      | `platform-proxy`                                                                 | Upstream requires it; the fake keeps the subscription key Secrets there                                                                                                      |
| `PLATFORM_PROXY_LOCAL_APPS_URL`      | `http://localtest:8080/localtest/api/apps`                                       | The fake's list of apps: the front door's registrations                                                                                                                      |
| unset                                | `PLATFORM_PROXY_LOCAL_ACCESSTOKEN_FILE`, `PLATFORM_PROXY_LOCAL_SUBSCRIPTION_KEY` | Defaults `/accesstoken/accesstokencredentials.pfx` and `localtest`                                                                                                           |

`dependsOn`: `localtest` (the fake lists its apps at start) and `authentication`.

## Apps

A v9 app reaches the proxy when its platform API endpoints (`PlatformSettings:Api{Storage,Register,Profile,
Authentication,Authorization,Events,Notification,Correspondence,AccessManagement}Endpoint`, the nine a runtime cluster's
configuration points at the proxy) are `http://local.altinn.cloud:8000/platform-proxy/<org>/<app>/<api>/api/v1/`. A v8
app signs its own token and works on either address: through the proxy its token and key are replaced by equivalent ones
(`access_token: replaced`). Nothing in the component, the route or the smoke test exists for v8 apps.

**Set by the runners** (since the studioctl re-baseline onto altinn-studio `c4e645bea2`, 2026-12-25). v9 apps of the
monorepo's main take those endpoints from a runtime directory (`runtime-config/20-environment.json`,
altinn-studio#22365, #22373) and refuse to start without one. `studioctl run`, `studioctl app env` and the Aspire
package write it, and against the stack, in both modes, the app's nine platform API endpoints are always its route
here (`platformAPIBase` in studioctl's `internal/cmd/app/env.go`, `AppEnvironment.PlatformApiBase` in the package): the
proxy is in the default stack and minimal mode's front door answers the route, so neither runner asks whether the proxy
runs. The first proof below predates that and wrote the runtime directory by hand. v8 apps stay on direct addresses,
marked `// v8 compatibility: …` in both runners, because the proxy signs for `ttd` only (Differences 1): a v8 app of
another org that works directly would get `403` through it.

## Differences from production

1. One proxy for one service owner (`ttd`), in front of plain http, without Linkerd: the front door sets the identity
   from the app's route. **Known gap: apps of other orgs.** A runtime cluster belongs to one service owner, so
   production runs one proxy per org: upstream reads `PLATFORM_PROXY_SERVICEOWNER` once
   (`cmd/platform-proxy/config.go`) and fixes it into `accesstoken.NewIssuer` and `identity.NewApps` (`main.go`), and
   `identity.appOf` refuses a release of another org (`not_an_app`, `403`). The fake clientset cannot widen that. The
   stack, unlike a cluster, hosts apps of any org, so the faithful local form is one unmodified proxy per org: the
   planned shape (the owner, 2026-12-25, TODO.md task 71) is a small supervisor of our own in this container (outside
   `vendor/`) that starts one proxy process per org the front door has registered apps for, each with its own
   `PLATFORM_PROXY_SERVICEOWNER` and ports, and routes to it by the org in the path or `l5d-client-id` (13-26 MB per
   process). Rejected: a container per org started by the runners (the manifest knows no orgs), and a per-request
   service owner upstream (not production's model). Until then v8 apps stay on direct addresses, and a v9 app of
   another org gets `403` against the default stack (minimal mode's emulated route serves every org).
2. The Kubernetes objects come from the fake clientset: the front door's registered apps and the stack's certificate.
3. `/health/ready` and `/health/platform` answer `503 Not ready` for as long as the proxy runs: upstream's upstream
   check dials TLS, which plain http never answers (`../../upstreaming/platform-proxy.md`, phase 1). The stack probes
   `/health/live`.
4. Telemetry: exported when `OTEL_EXPORTER_OTLP_ENDPOINT` is set (the `monitoring` group), as upstream.

## Tests

`./go-test.sh`: both builds, with upstream's unit tests and the fake's. `./smoke-test.sh [BASE]` against the default
stack, see its header (in minimal mode it says so and exits 0: the front door's `localtest/smoke-test.sh` checks the
emulated route).

## Verified

**In the default stack** (2026-12-25, task 71, the owner's "Make it default"; branch `proxy-default`), this machine:

- **Pinned** (`sha-199462a`, the proxy's first image; studioctl of the pin commit, where the group was still optional,
  no `--dev-` flag): with `--with platform-proxy` the smoke test 19 of 19.
- **Default** (studioctl with the flip, `--dev-localtest`, the pinned proxy image): 14 containers, no flag; the smoke
  test 19 of 19. With the container stopped the route answers the default stack's `503` ("Component not answering",
  `group` null). A v9 app of main (`src/test/apps/expression-validation-test` at altinn-studio `c4e645bea2`,
  `studioctl run --runtime-version 9`): `profile/user` 200, `POST instances` 201 for user 1337.
- **Minimal** (`--minimal --dev-localtest`): `env status` lists `platform-proxy` as emulated; the same v9 app
  `profile/user` 200 and `POST instances` 201, its calls to storage, register, profile, authorization and
  accessmanagement on `/platform-proxy/ttd/expression-validation-test/`, none answered 4xx/5xx. With the pinned front
  door instead, the flip's studioctl cannot start minimal mode (the front door refuses `services__platform-proxy__http__0`
  as its own address: it had no emulation for it), so the flip needs the next images build.
- **A v8 app through the proxy**: the Aspire sample (`ttd/testapp`, app-lib 8.12.15) under `studioctl run` with its
  nine proxy-routed `PlatformSettings__Api*Endpoint`s set by hand to `/platform-proxy/ttd/testapp/<api>/api/v1/`
  (`ApiPdf2Endpoint` stays on pdf3's host, which the proxy does not route): `profile/user` 200, allowed parties 200,
  `POST instances` 201 for user 20001, `process/next` 200 and the process ended; the app's HTTP log shows every
  platform call (storage, register, profile, authorization) on the proxy route, all 2xx. The proxy replaced the app's
  own token. Not exercised by the sample: events, notifications, correspondence, accessmanagement, authentication.
- **Not run**: the stack under Aspire (unit tests and the golden comparison only), a browser sign-in, Cypress, an app of
  another org.

**As an optional group** (the first proof), 2026-12-25, task 71, on this machine (4 cores, 8 GB, arm64, Podman), the default stack at `sha-cb7a254` with
`--with platform-proxy --dev-platform-proxy --dev-localtest` (the front door with the route):

- **Builds**: `go-test.sh` passes both builds (upstream's 7 packages with tests `ok` without and with the tag, the
  fake's tests included); `vendor-sync.py check platform-proxy`: ok, 2 patches apply.
- **Smoke test**: 19 of 19. The minted token, captured as it left the proxy: header
  `{"alg":"RS256","kid":"3062E8B4007A1022A1990592FC3E5F4FC0DEBE53","typ":"JWT","x5t":"MGLotAB6ECKhmQWS_D5fT8DevlM"}`
  (`kid` and `x5t` equal to mockporten's, which writes them as `X509SigningCredentials` do), claims
  `{"urn:altinn:app":"proxy-smoke","iss":"ttd","aud":"platform.altinn.no","nbf":…,"exp":iat+300,"iat":…}`.
- **A v9 app from the monorepo's main** (`src/test/apps/frontend-test` at altinn-studio `c4e645bea2`, built and run with
  runtime version 9's startup values and a runtime directory written by hand as main's studioctl writes it, since the
  runners cannot start it, see "Apps"): with the platform endpoints on the platform, `api/v1/profile/user` 500 (the app
  log: "Getting the user profile of user 1337 failed with status code 403") and `POST instances` 403, the failure
  recorded on 2026-12-02; with them on `/platform-proxy/ttd/frontend-test/`, as user 1337 with a bearer token
  `profile/user`, `parties/current`, `parties?allowedToInstantiateFilter=true` 200 and `POST instances` 201
  (`Task_1`), and in Chromium the sign-in through the front door's picker and, with the browser's cookie, the same calls
  and an instantiation 201. The app's calls went to the proxy route for storage, register, profile, authorization and
  accessmanagement. (The page itself stays blank: the monorepo app loads the monorepo frontend from its own
  `altinn-app-frontend/` path, which needs `--dev-frontend`; not the proxy's concern.)
- **A v8 app**: the Aspire sample (`ttd/testapp`, app-lib 8.12.15) under `studioctl run` with the group up: its
  environment has no proxy route, `profile/user` and `parties/current` 200, `POST instances` 201 for user 20001.
- **Minimal mode**: `--minimal --with platform-proxy` is refused (the optional groups need the real services); without
  the proxy the emulated `partylist` and `users/1337` answer 200 without a token, and frontend-test with its endpoints
  on the platform instantiates (201).
- **Without the group** (then): the route answered the group's 503. Root smoke test 29 and the known skip; `localtest/smoke-test.sh` 86 and the known
  `FRONTEND_DIST` FAIL (verify-after-sync section 6).
- **Cost** (for the owner's default-or-optional question): image 84.7 MB on disk, 31.6 MB gzipped (`podman save`; Redis
  39.9 / 15.9 MB, the front door 35.4 / 14.7 MB); 26 MB resident after the smoke test, 13.5 MB after 900 calls (front
  door 36 MB, Storage 347 MB); ready about 80 ms after the container starts; `env up` from down took 15.3 / 12.7 s
  without the group and 13.3 / 13.8 s with it (cached images, so noise); 300 calls of Profile's `users/1337` took
  2.4 ms median (p90 3.0) through the front door and the proxy against 2.1 and 1.9 ms median direct with a token.
- **Known noise**: one `ERROR "The platform is unreachable" … tls: first record does not look like a TLS handshake` at
  start (Differences 3), and a request within the first second after an app registers gets `403` from the proxy
  (`unknown_service_account`): the fake lists the front door's apps every second.
- **Not run**: the stack under Aspire with `.WithPlatformProxy()` (its unit tests and the golden comparison only), a
  pinned image (none exists before the merge), Cypress.
