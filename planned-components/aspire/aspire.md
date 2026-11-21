# Aspire host for the components: the app side and the open questions

**Status (2026-11-21).** What remains of the task 20 research (2026-10-21): the hosting package it weighed was built
(task 21, [`localtest/aspire/Altinn.App.Aspire/`](../../localtest/aspire/Altinn.App.Aspire/README.md)), so its
mapping, front-door, provisioning, hybrid and recommendation sections are gone. Kept: the app side (section 5.1, the
template and app-lib changes it points at), who would use Aspire (section 6) and the product owner's questions that are
still open (section 7.4). Section numbers are the original ones.

Research date 2026-10-21 (Europe/Oslo), task 20 of [`../../TODO.md`](../../TODO.md). Written against this repository
at `2c2d3aa` (the vendored studioctl's `localtestv2/` runtime, image pin `tagLocaltestV2 = "sha-3143730"` in
`internal/config/images.go`), `Altinn/altinn-studio` `origin/main` at `3ccccf7867` (app-lib v9 and the app template
under `src/App/`), and Aspire **13.6.2** (`Aspire.AppHost.Sdk`, `Aspire.Hosting`, `Aspire.Hosting.Yarp`,
`Aspire.Hosting.PostgreSQL`, `Aspire.Hosting.Redis`, `Aspire.Hosting.Docker`, `Aspire.Hosting.Testing`: all 13.6.2 on
nuget.org that day; `Aspire.Hosting.Kubernetes` only as `13.6.2-preview.1`).

## 5. The app side

### 5.1 Adding the app

`builder.AddProject<Projects.App>("app")` needs a `ProjectReference` from the AppHost to `App/App.csproj` (compiles
with a stand-in `net10.0` web project; the template's project is `Microsoft.NET.Sdk.Web`, `net11.0` for v9, assembly
`Altinn.Application`; a C# AppHost needs the .NET 10 SDK, and whether a `net10.0` AppHost references a `net11.0` app
project cleanly was **not verified**, an AppHost on `net11.0` would sidestep it). Aspire builds the project and runs it
as a DCP executable with its launch profile, injecting `ASPNETCORE_URLS` (rewritten to a random internal port when the
endpoint is proxied), `DOTNET_LAUNCH_PROFILE`, `OTEL_EXPORTER_OTLP_ENDPOINT` and `services__*`
([project resources](https://aspire.dev/integrations/dotnet/project-resources/)). The template carries two URL sources:
`Properties/launchSettings.json` sets `applicationUrl: http://local.altinn.cloud:8000` (the front door's own address)
and `appsettings.json` sets `Kestrel:Endpoints:Http:Url: http://*:5005`. Aspire's documentation says an AppHost throws
when both a launch-profile `applicationUrl` and Kestrel endpoint configuration are active, so the template app as it
is would likely not start under `AddProject` without
`AddProject<Projects.App>("app", o => { o.ExcludeLaunchProfile = true; o.ExcludeKestrelEndpoints = true; })` (compiles)
or a template change. **Not verified by running.** The environment it needs is exactly what `studioctl run` sets (`internal/cmd/app/env.go`,
`addRunDefaults`):

- `ASPNETCORE_ENVIRONMENT=Development`, a Kestrel URL (`http://0.0.0.0:5005`,
  `WithHttpEndpoint(port: 5005, isProxied: false)`).
- `GeneralSettings__HostName=local.altinn.cloud`, `GeneralSettings__ExternalAppBaseUrl`,
  `AppSettings__OpenIdWellKnownEndpoint`, and the eleven `PlatformSettings__Api*Endpoint` values (Storage, Register,
  Profile, Authentication, Authorization, Events, Notifications, Correspondence, Access Management on the public
  origin; Pdf2 and the workflow engine on their hosts).
- The certificate: `AccessTokenSettings__AccessTokenSigningCertificateFullPath`, `...KeysFolder` (a relative
  traversal from the app root, for the 1.x client), `...FileName`.
- `RUNTIME_APP_SECRETS_DIR`, `RUNTIME_APP_SECRETS_MASKINPORTEN_FILENAME`, `RUNTIME_APP_SECRETS_APPCODES_FILENAME`, with
  a directory holding the development callback codes (`appsecrets.WriteDevelopmentAppCodes`) and, when stored, the
  Maskinporten client. The AppHost would have to create these, or ask studioctl.
- **`STUDIOCTL_APP_RUN=1`**, or app-lib does something unexpected: in Development, when that variable is unset,
  app-lib v9 runs `studioctl app env --json --project ...` at startup and adds the result as configuration *after* the
  environment sources (`StudioctlLocalConfiguration`, called from `WebHostBuilderExtensions`), so a developer with
  studioctl installed would get studioctl's values over the AppHost's. Without studioctl on the machine it is a
  silent no-op.

`LocaltestValidation` (Development only) calls `{platform}/Home/Localtest/Version` and stops the app below version 6
or on 404; the localtest app answers it, so nothing changes. OpenTelemetry in app-lib is opt-in
(`AppSettings__UseOpenTelemetry=true`); with it set the app's traces, metrics and logs reach the dashboard through the
`OTEL_EXPORTER_OTLP_ENDPOINT` Aspire injects. studioctl sets that variable but not the switch.

## 6. Fit

**Who would use it.** App developers who already use Aspire for their own app's dependencies (service owners with
custom backends, a database or an external API mocked in the same solution), in Rider or Visual Studio, where the
AppHost is the start project and debugging the app is F5. That is a minority of Altinn app developers today: neither
the app template nor app-lib nor the monorepo references Aspire anywhere (no `Aspire.Hosting`, AppHost or
ServiceDefaults project in `altinn-studio` or `app-lib-dotnet`). Studio's guidance, the docs and the bundled agent
skill all say `studioctl`. CI: `Aspire.Hosting.Testing` (`DistributedApplicationTestingBuilder`) can start an AppHost
from an xUnit test and wait for resources, which is a plausible way to run app integration tests against the stack;
the monorepo's own CI would use studioctl (task 13), so this would only be for service owners' pipelines.

## 7. Recommendation, effort, risks

### 7.4 Open questions for the product owner

1. Is Aspire a way in that Altinn Studio wants to offer app developers at all (docs, template, support), or is
   studioctl the one supported runtime?
2. Should the hybrid (an AppHost running the app next to `studioctl env up`) be documented in altinn-studio-docs, with a
   sample AppHost, once a run confirms it?
3. Should the app template change so an AppHost can add it without options (one URL source instead of a launch-profile
   `applicationUrl` plus Kestrel endpoints)?
8. Is running app integration tests through `Aspire.Hosting.Testing` against the stack something service owners have
   asked for?
