#:package Aspire.Hosting.AppHost@17.0.2
#:project ../../../Altinn.App.Aspire/src/Altinn.App.Aspire.csproj

// The sample apps ttd/testapp and ttd/testapp2 against the localtest platform in minimal mode, as
// `studioctl env up -r localtest-v2 --minimal` runs it: four containers (postgres, storage, workflow-engine and the
// localtest container as the front door on http://local.altinn.cloud:8000) under the resource
// altinn-localtest-minimal; the localtest container emulates Register, Profile, Authentication, Authorization (it
// permits everything), Access Management, Events, the Resource Registry, Notifications and PDF. Nothing persists: the
// containers live for this run, each data path is a tmpfs, so Ctrl-C removes everything and the next start is a clean
// slate (the apps are registered and provisioned again once healthy). There are no optional groups and no reset
// command. The full stack: ../AppHost/apphost.cs. What minimal mode does not test: the package README, "Minimal mode".
// It has a folder of its own because Aspire 17's CLI, which dotnet run hands a C# AppHost to, takes a single-file
// AppHost only by the name apphost.cs.
//
// Run it as ../AppHost/apphost.cs (the Podman flags are there):
// ASPIRE_CONTAINER_RUNTIME=podman ASPIRE_ENABLE_CONTAINER_TUNNEL=false dotnet run apphost.cs
using Altinn.App.Aspire;

var builder = DistributedApplication.CreateBuilder(args);

var localtest = builder.AddAltinnLocaltestMinimal();
builder.AddAltinnApp(localtest, "../App/App.csproj");
builder.AddAltinnApp(localtest, "../App2/App2.csproj", "app2");

await builder.Build().RunAsync();
