# The altinn-auth services on their published images (2026-12-25)

The question: what happens when the localtest-v2 stack runs upstream's published production images for Authorization,
the Resource Registry, Access Management and Authentication, unmodified, with configuration only? The hypotheses are
findings M2, M5, M8, M10, M12, M13 and M14 of [`../2026-12-25-goal-alignment.md`](../2026-12-25-goal-alignment.md).

**Result: none of the four images can start on this machine.** Every published altinn-auth image is `linux/amd64`
only, the machine is `linux/arm64`, and no emulation is installed. Per the brief, emulation was not set up, so steps 1
to 5 (start, iterate, smoke tests, memory) **were not run for any image**. What follows is what was measured without
starting a container: the registry, the image artefacts, and upstream's build and deploy files.

## What was measured

### Tags and digests

Tag chosen: the published commit nearest the vendored pin `189fab6d` (main, 2026-12-04, shared by all four components).
Upstream tags each image with the commit SHA it was built from; `git diff 189fab6d <tag>` over `src/apps/Altinn.Authorization`,
`Altinn.ResourceRegistry`, `Altinn.Authentication` and `src/pkgs` is empty for the tags picked, so each image is built
from the same source as the vendored copy.

| Image (`ghcr.io/altinn/altinn-auth/…`) | Tag (commit)                                                                      | Index digest                                                              | Architectures | Image created |
| -------------------------------------- | --------------------------------------------------------------------------------- | ------------------------------------------------------------------------- | ------------- | ------------- |
| `authorization-api`                    | `7ee2666e02a2c8389bf0ee6e6215bffa6dabfb93` (3 commits after the pin, same source) | `sha256:80ea03e9030af82c275a7d7e5f3d001992ab6695b4722d7985b39d6ab85eebff` | amd64         | 2026-12-07    |
| `resource-registry-api`                | `7ee2666e02a2c8389bf0ee6e6215bffa6dabfb93` (same source)                          | `sha256:7073447494db0e7b347d7534e0b1032c0d8b3f01af6a306a8a752b54e63012ed` | amd64         | 2026-12-07    |
| `access-management-api`                | `189fab6d7cc7b01a9f329494e8c824bec110933b` (the pin itself)                       | `sha256:6520d4e50923aecbc22ed52789bd2f9529dc638bd6bec1c65f3cff6e9288f686` | amd64         | 2026-12-04    |
| `authentication-api`                   | `ce6b3f317ee1c207710ecfbe3c71ade4228437fe` (5 commits after, same source)         | `sha256:3b3b3049e8d8adfefb699115494532557ee9b40cbf9e66722c9a039c0068a8f8` | amd64         | 2026-12-07    |

The second entry in each index is an attestation (`unknown/unknown`), not a platform. The newest tag on 2026-12-25
(`b2b72f8e…`) is amd64 only for all four as well, and so are `ghcr.io/altinn/altinn-profile:main-b261f94` and
`ghcr.io/altinn/altinn-correspondence:1.3.0-90378f9` (a side check for the Profile/Correspondence experiment).
[`check-arch.sh`](check-arch.sh) repeats the measurement.

### How far each got

| Image             | Result                                    |
| ----------------- | ----------------------------------------- |
| Authorization     | did not start: no arm64 image (blocker 1) |
| Resource Registry | did not start: blocker 1                  |
| Access Management | did not start: blocker 1                  |
| Authentication    | did not start: blocker 1                  |

Emulation check: `/proc/sys/fs/binfmt_misc` has no `qemu-x86_64` entry (binfmt_misc is not even mounted), and no
`qemu-user-static` package or `qemu-x86_64` binary exists. Not usable, so not tried.

### The obstacle that was measured

| #   | Symptom                                                                                          | Cause                                                                                                                                                                                                                                                                                                                                                                                                                            | Class                                                                                     | Repository site                                                                                                                      |
| --- | ------------------------------------------------------------------------------------------------ | -------------------------------------------------------------------------------------------------------------------------------------------------------------------------------------------------------------------------------------------------------------------------------------------------------------------------------------------------------------------------------------------------------------------------------- | ----------------------------------------------------------------------------------------- | ------------------------------------------------------------------------------------------------------------------------------------ |
| 1   | `skopeo inspect --raw` lists only `linux/amd64`; Podman on arm64 cannot run it without emulation | Every altinn-auth bake file builds one platform: `platforms = ["linux/amd64"]` at line 21 of `src/apps/Altinn.Authorization/docker-bake.hcl`, `Altinn.ResourceRegistry/docker-bake.hcl`, `Altinn.AccessManagement/docker-bake.hcl`, `Altinn.Authentication/docker-bake.hcl` (also Register, Mockporten, RepoCtl.Daemon), at `189fab6d`; CI builds them with `repoctl vertical containers build` (`.github/workflows/ci.yml:198`) | (b) small upstream change: `platforms = ["linux/amd64", "linux/arm64"]` in the bake files | none: the research images exist partly because of this (the manifest's research images are built for amd64 and arm64, `TODO.md:349`) |

Why (b) is small, measured from the artefacts:

- **The application layer is architecture-neutral.** Every `.dll` under `/app` in the four images has PE machine
  `0x14c` with no ReadyToRun (Authorization 114 of 114, Resource Registry 140, Access Management 147, Authentication
  105); there are no native `.so` files. Only the base layers (`mcr.microsoft.com/dotnet/aspnet:10.0-noble-chiseled-extra`,
  which Microsoft publishes for arm64) are amd64.
- **The same Dockerfiles already build for arm64 here.** Each research image's Dockerfile inlines upstream's
  `containers/Dockerfile.aspnet-builder`, `containers/Dockerfile.aspnet-runtime` and the app's `containers/Dockerfile.api`
  (`components/authorization/Dockerfile:5-63`), and `localtest-authorization:sha-cb7a254` is published for amd64 and
  arm64 by `images.yml`. So the upstream change is the bake line plus the CI runner time for a second platform
  (QEMU or an arm64 runner in `ci.yml`); no source change.

### The image contract, read from the published image configs

Not obstacles yet (nothing ran), but the first things the manifest would have to change:

| Item                       | Published image                                                                                                                                                                                                                                                               | Research image / manifest today                                         | Class when run                                                                                            |
| -------------------------- | ----------------------------------------------------------------------------------------------------------------------------------------------------------------------------------------------------------------------------------------------------------------------------- | ----------------------------------------------------------------------- | --------------------------------------------------------------------------------------------------------- |
| Port                       | `ASPNETCORE_URLS=http://+:8080`, `EXPOSE 8080` (all four)                                                                                                                                                                                                                     | `port` 5070 / 5100 / 5080 / 5101                                        | (a) `"port": 8080` in the manifest, or `ASPNETCORE_URLS`                                                  |
| User                       | `dotnet` (uid 1000, gid 3000 from the runtime Dockerfile; `APP_UID=1654` in the env is the base image's, unused)                                                                                                                                                              | same base                                                               | mounts (`/certs`, `/policy-store`) must be readable by uid 1000                                           |
| Entrypoint                 | `dotnet Altinn.<App>.dll` in `/app`                                                                                                                                                                                                                                           | same                                                                    | none                                                                                                      |
| Config files in the image  | `appsettings.json`, `appsettings.Development.json` (all four), `appsettings.Staging.json` (Authorization, Authentication), `appsettings.Startup.json` (Access Management)                                                                                                     | same files plus the `fakes/` compiled in                                | (e) `ASPNETCORE_ENVIRONMENT=Development` would load the repositories' Development files                   |
| Production config route    | `envFrom: configMapRef environment` and Kubernetes `env`; a secret mounted at `/altinn-appsettings` (Authorization reads `/altinn-appsettings/altinn-dbsettings-secret.json`, `Program.cs:121`), platform token certificate at `/accesstoken`; probes on `/health/` port 8080 | env in the manifest plus C# defaults in `fakes/Localtest*Extensions.cs` | (a) for the env and mounted files; a file at `/altinn-appsettings/…` can be mounted                       |
| Upstream `environment.env` | only Authorization has one (`manifests/deploy/<env>/config/environment.env`); the Resource Registry, Access Management and Authentication deploy manifests carry no config map file at `189fab6d` (their prod `kustomization.yaml` patches only the route and the deployment) | —                                                                       | the configuration contract for three of the four is not in the repository; it is in Key Vault and secrets |

## What was not run

Everything that needs a running container, for all four images:

- step 1 (the image in the stack, by manifest or `podman run`), step 3 (the iterate-and-record loop), step 4 (the
  components' `smoke-test.sh` and the root `localtest/smoke-test.sh` against the pinned baseline), step 5 (resident
  memory and start-up time against the research image);
- no neighbour (Azurite or other) was added;
- the stack lock was never taken: when the work started the stack was held by task 71 (platform proxy) and nothing
  here needed it. No `self install`, no studioctl build, no image build.

So the obstacle tables per image that the brief asks for hold one row each. Any further row would be a prediction from
reading the source, which is what the goal-alignment review already did; it is not repeated here.

## Verdict

**Shortest path to any altinn-auth service running unmodified in the stack:** one upstream pull request to altinn-auth
adding `linux/arm64` to the bake files' `platforms` (and the CI capacity to build it). Until then, on an arm64
developer machine (this sandbox, and every Apple Silicon Mac under Docker Desktop or Podman), "the exact same container
as production" means emulating x86-64. Alternatives on this side, each with a cost:

1. **Emulation** (`qemu-user-static` plus a binfmt registration, a system change). Under Podman this selects the amd64
   image with `--platform linux/amd64`. Microsoft does not support .NET under QEMU user emulation, and the start-up
   and memory numbers would measure the emulator, so this answers the configuration question (step 3) but not the
   resource question (step 5), and it is not a developer setup.
2. **An amd64 machine** for the experiment (a CI runner, `ubuntu-latest`), which also gives the CI job of M22.
3. **Copying the published `/app` layer onto the arm64 base**: the assemblies are byte-identical and portable, but it is
   a rebuilt image, which the brief rules out; it would still answer the configuration question.

The configuration experiment itself (steps 1 to 5) is unchanged by this and should be run once 1, 2 or the upstream
change is available; the tags and digests above are the ones to use.

### The review's findings

| Finding                                                                  | This run                                                                                                                                                                                                                                                                                                                                                                                                                                           |
| ------------------------------------------------------------------------ | -------------------------------------------------------------------------------------------------------------------------------------------------------------------------------------------------------------------------------------------------------------------------------------------------------------------------------------------------------------------------------------------------------------------------------------------------- |
| **M2** (published images exist and are neither used nor recorded)        | **Confirmed and changed.** The images exist, are anonymously pullable and are built from exactly the vendored source (SHA tags, empty diff). But "measured instead of estimated" was blocked on this machine by architecture, which M2 did not consider: the images cannot be "used" on arm64 at all. M2's closing step needs an arm64 build upstream or an amd64 host first. The same holds for Profile and Correspondence (both amd64 only).     |
| **M21** (platforms untested; "the amd64 images are built and never run") | **Changed.** The reverse also holds: upstream's production images exist only for amd64, so the goal "same container as production" is unreachable on arm64 developer machines without an upstream change. This belongs in M1's ordered route as step zero.                                                                                                                                                                                         |
| **M5** (plain http forces production code off its production path)       | Not tested. The published images listen on plain http 8080 behind ingress in production too (`ASPNETCORE_URLS=http://+:8080`), so http inside the stack is production's own topology; what M5 is about (cookies, metadata over http on the public origin) needs a run.                                                                                                                                                                             |
| **M8** (in-process fakes where an emulator would be configuration)       | Not tested. No neighbour was started.                                                                                                                                                                                                                                                                                                                                                                                                              |
| **M10** (local-only API inside the services)                             | Not tested; follows by construction: the published images contain no `Localtest*` assembly (no file under `/app` matches `Localtest`, `Mock` or `Fake`), so every `api/localtest/...` route (Authorization's `LocaltestDecisionController`, Access Management's refresh) would answer 404.                                                                                                                                                         |
| **M12** (configuration written in C#)                                    | Partly supported, statically: the published images read the same `appsettings.json` and environment as production, and Authorization's upstream `environment.env` holds the feature flags and endpoints that `LocaltestAuthorizationExtensions.cs:47-74` writes in C#, as plain `__` variables. Not tested by a run. Changed: for the other three services upstream has no `environment.env`, so there is no published file to copy the keys from. |
| **M13** (service discovery by name)                                      | Supported, statically: upstream's production `environment.env` gives full URLs (`PlatformSettings__ApiRegisterEndpoint=http://altinn-register.default.svc.cluster.local/register/api/v1/`), the same shape the C# defaults use with `http://register/...`. Not tested by a run.                                                                                                                                                                    |
| **M14** (database bootstrap differs from production's mechanism)         | Not tested.                                                                                                                                                                                                                                                                                                                                                                                                                                        |

## Clean-up record

- Nothing was pulled into Podman's store; the four amd64 manifests and layers were copied with `skopeo copy` into a
  scratch directory (about 325 MB) and deleted after reading.
- A shallow clone of altinn-auth at `189fab6d` was made at `/home/agent/code/.reference/altinn-auth` (75 MB) and kept
  as reference material.
- No system packages installed, no containers, no volumes, no studioctl home, no lock taken.
