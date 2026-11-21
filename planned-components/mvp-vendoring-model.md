# The vendoring model: one folder per component, vendored source changed only by directives

## Status (2026-10-21)

The model is what every component in [`../localtest/components/`](../localtest/components/) follows, as described in
"The model as applied (2026-10-21)" below: no compose file (studioctl's `localtest-v2` runtime or the Aspire package
runs the stack), `git archive` copies instead of subtrees, fakes compiled into the vendored host, and no fake-only
platform components (Authentication, Profile, Events and Notifications are all vendored production code). "Where the
model was bent" lists the exceptions. The 2026-10-17 sketch it grew from (compose, subtrees, fake-only components) is
history.

## Build mechanics (verified in a scratch project today)

Upstream csproj files are never edited. The props and targets files do the overriding.

MSBuild lets an environment variable redirect the `Directory.Build.props` and `Directory.Build.targets` lookup.
The Dockerfile sets both before `dotnet restore`/`publish` of the vendored project:

```dockerfile
ENV DirectoryBuildPropsPath=/src/localtest.build.props \
    DirectoryBuildTargetsPath=/src/localtest.build.targets
RUN dotnet publish /src/vendor/src/Storage/Altinn.Platform.Storage.csproj -c Release -o /app
```

`localtest.build.props` imports the vendored chain first so nothing upstream is lost, then layers overrides:

```xml
<Project>
  <Import Project="$(MSBuildThisFileDirectory)vendor/Directory.Build.props" Condition="Exists('$(MSBuildThisFileDirectory)vendor/Directory.Build.props')" />
  <PropertyGroup>
    <DefineConstants>$(DefineConstants);LOCALTEST</DefineConstants>
    <TreatWarningsAsErrors>false</TreatWarningsAsErrors>
  </PropertyGroup>
</Project>
```

`localtest.build.targets` is evaluated after the project file, which is where item removal has to happen:

```xml
<Project>
  <ItemGroup Condition="'$(MSBuildProjectName)' == 'Altinn.Platform.Storage'">
    <Compile Remove="$(MSBuildProjectDirectory)/Repository/Pg*.cs" />          <!-- example -->
    <PackageReference Remove="Azure.Identity" />
    <ProjectReference Include="$(MSBuildThisFileDirectory)fakes/Storage.Localtest.csproj" />
  </ItemGroup>
</Project>
```

Checked: `LOCALTEST` is defined while the SDK's `NET10_0_OR_GREATER` and the csproj's own constants stay intact
(passing `-p:DefineConstants` on the command line would have clobbered them); a vendored root
`Directory.Build.props` value still flows through; `Compile Remove`, `PackageReference Remove` and the added
`ProjectReference` all take effect from the targets file. Also checked (2026-10-17): central package management in
the vendored tree does not reach a `fakes/` project that sits outside `vendor/`, because NuGet locates
`Directory.Packages.props` by walking up from the project directory; a fakes project with ordinary versioned
package references builds unchanged, and a conditional `ManagePackageVersionsCentrally=false` in the props file
works if it ever has to live inside. Not yet checked: analyzers pulled in by the vendored chain.

## Decisions (2026-10-17) still standing

| Question | Decision |
| --- | --- |
| Repository home | Separate repo first. Move into `altinn-studio` once the props/targets mechanism has survived one real upstream subtree pull. |
| altinn-auth subtree granularity | Two splits for the authorization component: `src/apps/Altinn.Authorization` and `src/libs/Altinn.Authorization.Api.Contracts` (not on NuGet), relative layout preserved. Ask the auth team to publish `Api.Contracts` in parallel so the lib tree can be dropped later. |

## The model as applied (2026-10-21)

Checked against `TODO.md`'s inherited rules, the component READMEs and their `vendor/UPSTREAM.md` files.

- **Directive sites.** A change to a `vendor/` file is only ever a `#if !LOCALTEST` (production first, unchanged) /
  `#else` / `#endif` block, or a pure addition in `#if LOCALTEST … #endif`. Every vendored .NET component has its hooks in
  `Program.cs` or the host builder; `#if !LOCALTEST` sites are kept for code hard-wired to infrastructure or to `https`
  (Storage's Key Vault connect and request links, Notifications' Wolverine bootstrap, the adapter's Service Bus and link
  builders, Events' and Authentication's https checks, Receipt's `goto`, Dialogporten's issuer caches). Blocks per
  component after task 63 (additions/replacements, from `vendor-sync.py status --all`): Access Management 7 (3/4),
  Authentication 2 (1/1), Authorization 5 (4/1), Correspondence 7 (4/3), Dialogporten 9 (3/6), the adapter 10 (4/6),
  Events 11 (7/4), Notifications 4 (2/2), Profile 4 (3/1), Receipt 4 (2/2), Register 1 (1/0), Resource Registry 3 (3/0),
  Storage 5 (2/3).
- **A directive instead of a small fake (the user's decision, 2026-10-29).** "Anywhere a Fake class only requires 3-4
  line changes with a preprocessor directive, should be in the directive, and the fake should be deleted." `fakes/`
  keeps real local behaviour (in-memory and file stores, controllers, inspection endpoints, seeders, token issuing,
  the shared Maskinporten fake) and what a directive cannot reach (classes from packages that are not vendored, such as
  the Key Vault signing-key provider). Such a site needs no report first. Task 63 applied it: Authorization's OED,
  policy-cache and audit-queue fakes, Dialogporten's two issuer caches, the Resource Registry's applications client and
  Correspondence's resource manager became six sites (the audit queue none); then, at the user's request, Correspondence's
  copy of the shared cookie policy, Access Management's token generator (two blocks in the vendored
  `Altinn.Authorization.Integration.Platform`, removed again in TODO.md task 66, which points the lib at the front door's mock of the test tool), Events' queue client (four
  blocks) and the shared OTLP helper (inlined in each of six `Program.cs` sites and two telemetry fakes;
  `components/shared/fakes/Otlp/` is gone, the front door keeps its own copy). Until then a brief named the expected
  sites and one more needed a report and the owner's approval (task 2, task 7b's
  [`correspondence/party-ids.md`](correspondence/party-ids.md)); that still holds for a site that is not replacing a
  fake.
- **Fakes compiled in.** `localtest.build.props` (selected by `DirectoryBuildPropsPath`) imports upstream's props
  where there are any and defines `LOCALTEST`; `localtest.build.targets` adds `Compile Include="fakes/**/*.cs"` to the
  host, which also keeps upstream's `packages.lock.json` restores working (Dialogporten's `--locked-mode`). Only the
  Register links a separate fakes project (`fakes/Altinn.Register.Localtest/`).
- **Copies, not subtrees.** `vendor/` is a `git archive` (or an identical `rsync`) of the pinned upstream paths,
  committed unmodified first; `vendor/UPSTREAM.md` holds the pin, the copied paths, every directive site and the
  re-pin steps (then `localtest/tools/repin-vendor.py`; since task 58 the metadata block of
  `localtest/tools/vendor-sync.py`, whose `check` proves `vendor/` is upstream plus directive blocks).
- **Dockerfiles mirror upstream.** Same base images, build steps and runtime user, every difference a `localtest:`
  line; Correspondence pins upstream's floating tags by digest as such a deviation.
- **The shared Maskinporten fake is copied.** One canonical source in
  [`../localtest/components/shared/fakes/Maskinporten/`](../localtest/components/shared/README.md), copied unchanged
  into each consumer's `fakes/` (Notifications, Dialogporten, the adapter, Correspondence); no shared build context
  (task 4). Upstream made it unnecessary: [altinn-apiclient-maskinporten#92](https://github.com/Altinn/altinn-apiclient-maskinporten/pull/92)
  (`TokenEndpoint`, `AssertionAudience`; it superseded task 15) is released in 10.2.0 (2026-10-26); the consumers'
  bumps that delete the copies are items in [`../localtest/upstreaming/`](../localtest/upstreaming/README.md).
- **Groups.** A component the default stack does not need is in an optional group of the manifest
  (`localtest/studioctl/src/cli/internal/localtestv2/manifest/manifest.json`, since manifest v2, task 27):
  `dialogporten`, `receipt`, `correspondence`, `arbeidsflate` and `monitoring` (studioctl only), with `everything` a
  constant of each runner; all off by default, `--with` and `--without` on `env up`. A group names its root containers
  and starts what they depend on (`dependsOn`); no group implies another, so `--with correspondence` starts
  Dialogporten's WebApi, Service host and Redis (Correspondence creates its dialogs through the WebApi, and the Service
  host publishes their events), not the GraphQL host or the adapter. A route of a component that is off answers `503`
  problem details naming the `--with` command ([`../localtest/CONVENTIONS.md`](../localtest/CONVENTIONS.md#the-manifest)).
- **Orchestration.** No compose file; studioctl's `localtest-v2` runtime or the Aspire package starts the images built
  by `.github/workflows/images.yml`. Since task 26 the localtest container is the front door and provisions apps (not
  studioctl-server), and it keeps the fake ID-porten, Maskinporten and `/Home`.

## Where the model was bent (2026-10-21)

| Where | What | Why |
| --- | --- | --- |
| Dialogporten, Application project `FluentValidationStringExtensions.cs` (task 10) | A `#if !LOCALTEST` site added by the adapter's task in another component: `IsValidHttpsUrl` accepts `http` too | The stack is plain http, and production's validators refused every dialog the adapter built (400). It is a validation rule, not infrastructure, and lets a service owner create http links locally that production refuses (documented in `components/dialogporten/README.md`) |
| Events, `OutboundService.GetSourceFilter` and `SubscriptionController.IsAppSubscription` (task 12) | Two `#if !LOCALTEST` sites: a source on the platform host is an app's only when its first path segment is not a platform component's prefix | Production tells app sources by host (`apps.altinn.no`); the stack serves apps and platform components on one host, so Dialogporten's sources were cut to `.../dialogporten/api` (one cached authorization decision for every app's dialog events) and a Dialogporten source filter made an app subscription. Both are private decisions selecting a production code path; no fake reaches them. Reported first in `components/events/README.md`, "Directive sites" |
| Correspondence, `XacmlRequestFactory` (task 7b, done 2026-10-21; the site was removed in task 58's follow-up, 2026-10-27, after upstream #2157 took the change in) | The component's first `#if !LOCALTEST` site: any 64-bit integer party id is a party id | Production guesses a party id's type by its length (8 or 10 digits) and the seed's 6-digit ids fail every PDP-checked call; renumbering the seed would break Cypress and apps' test data. Reported first ([`correspondence/party-ids.md`](correspondence/party-ids.md)), approved 2026-10-21, with an upstream fix proposed |
| studioctl ([`../localtest/studioctl/`](../localtest/studioctl/UPSTREAM.md)) | Vendored, but changed by **ordinary commits** on top of an unmodified baseline commit, no `#if LOCALTEST` | The change is meant to be upstreamed to `Altinn/altinn-studio` as-is (branch `feat/studioctl-localtest-v2-stack` on `ivarne-agent/altinn-studio`); the patch is regenerated with `git diff <baseline> HEAD`, the current baseline and upstream commit being the ones [`../localtest/studioctl/UPSTREAM.md`](../localtest/studioctl/UPSTREAM.md) names |
| Register | Fakes in a separate project linked by `ProjectReference`, not compiled into the host | Built first (2026-10-17), before the compiled-in pattern settled; not changed since |
