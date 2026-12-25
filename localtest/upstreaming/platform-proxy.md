# Platform proxy: upstreaming

- Upstream: [Altinn/altinn-studio](https://github.com/Altinn/altinn-studio), `src/Runtime/platform-proxy` (Go) and the
  shared module `src/common/go`
- Pin: `dfec4d2` (main, 2026-12-21),
  [`../components/platform-proxy/vendor/UPSTREAM.md`](../components/platform-proxy/vendor/UPSTREAM.md)
- Group: none
- Reminders: a new environment variable or Kubernetes object the proxy reads needs a value in the manifest or an object
  in the fake clientset; a new API in `internal/proxy/route.go` changes which app endpoints go through the proxy; a
  change to how `identity` reads a service account must be followed by the fake and the front door's
  `PlatformProxyRoute`; run `go-test.sh` and move the base image digests when upstream's move.
- Localtest modifications: no directive sites in `vendor/` (Go has no `#if`). Two build-time patches in `patches/`, each
  moving a piece of upstream's code unchanged into a file built with `//go:build !localtest`; their localtest
  counterparts in `fakes/cmd/platform-proxy/` (`//go:build localtest`); the `localtest:` deviations in `Dockerfile`.

Paths in "Removes" are relative to `../components/platform-proxy/`; file paths in patches are relative to upstream's
repository root. Task 71 in [`../../TODO.md`](../../TODO.md) (`git log --grep 'task 71'`).

Upstream's README says the proxy "runs only in a cluster, since it reads the Kubernetes API with its pod's service
account". The two seams below are a small "runs without Kubernetes" mode: proposed together they let any local
environment (this stack, a developer's machine, an integration test) run the real proxy with a source of its own for the
three things it reads from the cluster, while a build without the tag stays the cluster's proxy byte for byte in
behaviour.

## Phase 1: easy fixes

- [ ] **The upstream health check follows the upstream's scheme.** `internal/health.NewUpstream` dials the upstream with
      `tls.Dialer` (and port 443 when none is given), so against an `http` origin `Reachable` never turns true:
      `/health/ready` and `/health/platform` answer `503 Not ready` for as long as the proxy runs, although it forwards.
      Dial plain TCP for an `http` upstream (only reachable once patch 0002's item is in).
  - Why: the stack's probe uses `/health/live` instead (the manifest's `health`), so readiness is not checked locally.
  - Size: trivial.
  - Removes: nothing today (the manifest could move to `/health/ready`).
  - Upstream: none.

## Phase 2: structural changes

- [ ] **A Kubernetes client from a function, chosen by build tag (patch 0001).** `run` in `cmd/platform-proxy/main.go`
      builds the client inline (`rest.InClusterConfig`, `kubernetes.NewForConfig`). Move those lines, unchanged, into
      `kubernetesClient()` in a file built `!localtest` (or `!local`), so that another build can return any
      `kubernetes.Interface`. The packages already take the interface (`identity.NewApps`, `subscriptionkey.New`,
      `signingsecret.NewWatcher`) and their tests use client-go's fake clientset; the local build here returns one filled
      from files and the front door's app list.
  - Why: the proxy runs without a cluster with its identity, subscription key, signing and request code untouched.
  - Size: small (the patch is 25 lines; a local source upstream would be a second, documented file, such as one that
    reads a directory of apps and the certificate's path).
  - Removes: patch `0001-kubernetes-client-seam.patch` (and, if upstream ships a local source, `fakes/cmd/platform-proxy/kubernetes_localtest.go`).
  - Upstream: none.

- [ ] **A plain http upstream behind an explicit opt-in (patch 0002).** `parseUpstream` in `cmd/platform-proxy/config.go`
      accepts only an `https` origin, rightly in a cluster (the proxy sends tokens there). Ask
      `plainHTTPUpstreamAllowed()` first, false in the cluster build; the local build allows `http` when
      `PLATFORM_PROXY_ALLOW_HTTP_UPSTREAM=true`, so upstream's `TestParseUpstream` keeps passing in both.
  - Why: the stack's platform, the front door, serves plain http only (HTTPS is the research repository's tasks 23/24).
  - Size: trivial.
  - Removes: patch `0002-plain-http-upstream.patch` and `fakes/cmd/platform-proxy/upstream_localtest.go`.
  - Upstream: none.

- [ ] **Publish the image, and build a local variant.** The deployment workflow builds the image for the clusters only
      (`deploy-runtime-platform-proxy.yaml`). With the two seams in, a `-tags local` variant of the same Dockerfile (one
      build argument) would let this stack pull upstream's image instead of building its own.
  - Why: localtest stops vendoring the proxy.
  - Size: small, after the two items above.
  - Removes: `vendor/`, `patches/`, `fakes/`, `Dockerfile`, `go-test.sh`.
  - Upstream: none.

## Stays local

- `fakes/cmd/platform-proxy/kubernetes_localtest.go`: the objects come from this stack's front door
  (`GET localtest/api/apps`, every second) and the stack's mounted certificate; the app chart's service account name
  (`<org>-<app>-deployment`) is mirrored in the front door's `PlatformProxyRoute`, which stands where Linkerd does and
  sets `l5d-client-id` from each registered app's own route. An upstream local source would read its own input.
- `fakes/cmd/platform-proxy/kubernetes_localtest_test.go`: the fake's tests.
- `Dockerfile`: the component folder as the context (`vendor/src/...`), `docker.io/library/` before the Go image, the
  sandbox's CA bundle for `go mod download`, the `source` steps (patches, fakes), `-tags localtest`, the comment on the
  health port.
- The manifest's `PLATFORM_PROXY_SERVICEOWNER=ttd`: one service owner per proxy, as one per runtime cluster. Apps of
  another org get `403` from the proxy (`not_an_app`); a proxy per org would be a container per org. The fake clientset
  cannot widen it: upstream's `identity.appOf` refuses a release of another org and `accesstoken.NewIssuer` signs with
  the configured owner as `iss`, so serving every org needs upstream code (a local mode whose issuer is the caller's
  org), an open decision for the owner (TODO.md task 71). Minimal mode's emulated route serves an app of any org.

Coverage: 2 patches (both phase 2 items), 3 fake files (2 in items, 1 stays local), the Dockerfile's deviations (stay
local), 1 upstream behaviour without a site (the health check, phase 1).
