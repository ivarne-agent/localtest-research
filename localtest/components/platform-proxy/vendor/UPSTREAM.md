# Vendored copy of the platform proxy from Altinn/altinn-studio

```json vendor-sync
{
  "repository": "Altinn/altinn-studio",
  "branch": "main",
  "commit": "dfec4d2e217249ae2a7a65aadbbc4f1abbb8b88b",
  "date": "2026-12-21",
  "paths": [
    "src/Runtime/platform-proxy/go.mod",
    "src/Runtime/platform-proxy/go.sum",
    "src/Runtime/platform-proxy/cmd",
    "src/Runtime/platform-proxy/internal",
    "src/Runtime/platform-proxy/Dockerfile",
    "src/Runtime/platform-proxy/README.md",
    "src/common/go"
  ],
  "group": null,
  "local": "patches",
  "patches": "patches",
  "mirrors": [
    {
      "upstream": "src/Runtime/platform-proxy/Dockerfile",
      "ours": "Dockerfile"
    }
  ],
  "watch": [
    "src/Runtime/platform-proxy/cmd/platform-proxy/main.go",
    "src/Runtime/platform-proxy/cmd/platform-proxy/config.go",
    "src/Runtime/platform-proxy/internal/identity/identity.go",
    "src/Runtime/platform-proxy/internal/proxy/route.go",
    "src/Runtime/platform-proxy/infra/kustomize/base/deployment.yaml"
  ],
  "projects": [],
  "follow": [],
  "reminders": [
    "a new upstream environment variable or Kubernetes object the proxy reads needs a value in the `platform-proxy` envs of studioctl's manifest or an object in `fakes/cmd/platform-proxy/kubernetes_localtest.go`",
    "a new API in `internal/proxy/route.go` (or one removed) changes which `PlatformSettings` endpoints the runners point at the proxy (studioctl `internal/cmd/app/env.go`, the Aspire package's `AppEnvironment.cs`)",
    "a change to how `identity` reads a service account (name, annotation, label) must be followed by the fake's `LocalServiceAccountName` and the front door's `PlatformProxyRoute`",
    "run `../go-test.sh` (both builds) and move the base image digests of `../Dockerfile` when upstream's move"
  ]
}
```

<!-- vendor-sync:begin pin -->

- Repository: https://github.com/Altinn/altinn-studio
- Commit: [`dfec4d2e217249ae2a7a65aadbbc4f1abbb8b88b`](https://github.com/Altinn/altinn-studio/tree/dfec4d2e217249ae2a7a65aadbbc4f1abbb8b88b) (main, 2026-12-21)

<!-- vendor-sync:end pin -->

- Copied paths: the Go module of the platform proxy without its Kustomize manifests (`go.mod`, `go.sum`, `cmd/`,
  `internal/`), its `Dockerfile` (mirrored by `../Dockerfile`) and `README.md`, and the shared Go module
  `src/common/go`, which the proxy's `go.mod` replaces with `../../common/go`. The monorepo layout is kept under
  `vendor/`, so that replace resolves as upstream. Each file is upstream's blob at the commit, written with its mode
  (`git ls-tree -r` and `git cat-file blob` from a blobless clone). Left out: `infra/` (the cluster's Kustomize
  overlays), the `Makefile`, the linters' and editor's configuration, `Dockerfile.dockerignore` (its context is `src/`;
  ours is the component folder).
- **Pristine.** `vendor/` is never edited; this file is the only addition. The pin is the last commit that touched these
  paths (2026-12-21) on `main` at `c4e645bea2` (2026-12-23).

## Directive sites: the patches

Go has no `#if`; its equivalent is a build tag, which selects whole files. So every localtest change to upstream's code
is a unified diff in `../patches/`, applied at image build by the Dockerfile's `source` stage (`git apply --check`, then
`git apply`) and by `../go-test.sh`: each moves a piece of upstream's code, unchanged, into a new file built with
`//go:build !localtest` (Go's `#if !LOCALTEST`) and calls it from where it was. The localtest build's counterparts
(`//go:build localtest`, Go's `#else`) are our files in `../fakes/`, copied into the module at build. A build without the
tag is upstream's proxy: upstream's tests pass on it unchanged, and on the localtest build too.

| Patch                             | Files                                                                      | What                                                                                                                                                                                                                                                              |
| --------------------------------- | -------------------------------------------------------------------------- | ----------------------------------------------------------------------------------------------------------------------------------------------------------------------------------------------------------------------------------------------------------------- |
| `0001-kubernetes-client-seam.patch` | `cmd/platform-proxy/main.go`, new `cmd/platform-proxy/kubernetes.go`       | `run` calls `kubernetesClient()`; the new file holds upstream's `rest.InClusterConfig` and `kubernetes.NewForConfig`, moved from `run` unchanged (`!localtest`). The localtest build's `kubernetesClient` is a fake clientset (`fakes/…/kubernetes_localtest.go`) |
| `0002-plain-http-upstream.patch`  | `cmd/platform-proxy/config.go`, new `cmd/platform-proxy/upstream.go`       | `parseUpstream` accepts `http` when `plainHTTPUpstreamAllowed()`; the new file says never (`!localtest`). The localtest build says yes when `PLATFORM_PROXY_ALLOW_HTTP_UPSTREAM=true` (`fakes/…/upstream_localtest.go`)                                            |

Both are proposed upstream as a "runs without Kubernetes" mode in
[`../../../upstreaming/platform-proxy.md`](../../../upstreaming/platform-proxy.md).

## Upstream files mirrored by our own

| Upstream                                 | Ours            |
| ---------------------------------------- | --------------- |
| `src/Runtime/platform-proxy/Dockerfile`  | `../Dockerfile` |

## Syncing

`python3 localtest/tools/vendor-sync.py sync platform-proxy` from the repository root stages the sync and prints what to
triage, build and verify; the agent finishes it by hand as [`docs/vendor-sync.md`](../../../docs/vendor-sync.md)
describes. `sync` writes upstream's blobs for the paths, then carries each patch over (a clean cherry-pick rewrites it
with fresh context and its `Against` line; a conflict keeps the old text and is reported). Then `../go-test.sh` (both
builds), the image (`podman build -t localtest-v2-dev-platform-proxy .` from the component folder) and
`../smoke-test.sh` against a stack with `--with platform-proxy`.
