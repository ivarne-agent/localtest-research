#:package Aspire.Hosting.AppHost@17.0.2
#:project ../../../Altinn.App.Aspire/src/Altinn.App.Aspire.csproj

// The sample apps ttd/testapp (../App) and ttd/testapp2 (../App2, a copy of ../App that exists only to show two apps
// in one AppHost) against the localtest platform (the default stack plus the dialogporten group), as
// `studioctl env up -r localtest-v2 --with dialogporten` and `studioctl run` run them: the manifest's containers as
// persistent containers under the resource altinn-localtest, the localtest container as the front door and the only
// published port (http://local.altinn.cloud:8000). Once an app is healthy it is registered with the front door
// (PUT localtest/api/apps/ttd/testapp and .../ttd/testapp2), which routes it and provisions it from the app's own API
// (test users, metadata, texts, policy); each app's provision and deprovision commands register and deregister that
// app only, and altinn-localtest's reset command removes the containers and the package's own volumes
// (altinn-localtest-<id>; studioctl's localtest-v2-<id> stay). Ctrl-C leaves the containers running; the next start
// reuses them. Conventions: localtest/CONVENTIONS.md.
//
// Run it with Podman: ASPIRE_CONTAINER_RUNTIME=podman ASPIRE_ENABLE_CONTAINER_TUNNEL=false dotnet run apphost.cs
// (the tunnel's image does not build on Podman 5.7, see the package README), with no studioctl stack and no other
// AppHost running: the package refuses to start while port 8000 is taken by anything but its own front door.
// local.altinn.cloud must resolve to this machine (studioctl env hosts add), since the AppHost registers the app
// through the front door. Since Aspire 17, dotnet run hands a C# AppHost to the Aspire CLI (aspire run), which it
// fetches through dnx when no aspire command is installed. The AppHost keeps the values it generates (the dashboard's
// OTLP API key, which is in every container's environment) in ~/.aspire/secrets/<apphost id>/<environment>.json in
// every environment, so the persistent containers are reused from run to run in Production as in Development; a run in
// another environment has its own key and recreates them once. The CLI runs it in Development unless DOTNET_ENVIRONMENT
// or --environment names another, and serves the dashboard on https with the development certificate, which it trusts
// for the dashboard and the AppHost itself.
using Altinn.App.Aspire;

var builder = DistributedApplication.CreateBuilder(args);

var localtest = builder.AddAltinnLocaltest().WithDialogporten();
builder.AddAltinnApp(localtest, "../App/App.csproj");
// A second app: one AddAltinnApp per app, each with its own resource name.
builder.AddAltinnApp(localtest, "../App2/App2.csproj", "app2");

await builder.Build().RunAsync();
