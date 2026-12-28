#:package Aspire.Hosting.AppHost@17.0.2
#:project ../../../Altinn.App.Aspire/src/Altinn.App.Aspire.csproj

// An experiment, not a sample to copy (task "aspire-waitfor", 2026-12-28): does `WaitFor(app)` on another resource wait
// for the app's ResourceReadyEvent handlers, the package's provisioning among them, or only for the app's health? The
// default stack, the v8 sample app (ttd/testapp) and two probes that run ./probe.sh: `late` WaitFor(app) and `early`
// WaitForStart(app). The AppHost writes a timeline (every snapshot of the app, the ready event's subscribers, what
// ResourceNotificationService.WaitForResourceHealthyAsync returns and when) to $AWF_OUT/timeline.txt.
//
// AWF_DELAY=<seconds> (default 0): the package does not provision on the ready event (ProvisionWhenReady = false);
// instead a ready-event subscriber of this AppHost waits that long and then runs the app's own `provision` command (the
// same ProvisionAsync), so the window between "healthy" and "provisioned" is long enough to see. The delay lives in this
// experiment only, never in the package.
// AWF_APP=<path to App.csproj> (default ../App/App.csproj): another app, such as a copy with test data the front door
// rejects.
// AWF_PORT=<port> (default 8000): the public port, when 8000 is taken by a studioctl stack.
// Run: ASPIRE_CONTAINER_RUNTIME=podman ASPIRE_ENABLE_CONTAINER_TUNNEL=false AWF_OUT=<dir> dotnet run apphost.cs
using Altinn.App.Aspire;
using Aspire.Hosting.ApplicationModel;
using Microsoft.Extensions.DependencyInjection;

var outDir = Environment.GetEnvironmentVariable("AWF_OUT") ?? Path.Combine(Path.GetTempPath(), "awf");
Directory.CreateDirectory(outDir);
var delay = int.TryParse(Environment.GetEnvironmentVariable("AWF_DELAY"), out var d) ? d : 0;
var port = int.TryParse(Environment.GetEnvironmentVariable("AWF_PORT"), out var p) ? p : 8000;
var origin = $"http://local.altinn.cloud:{port}";
var timeline = Path.Combine(outDir, "timeline.txt");
var gate = new object();
void Log(string line)
{
    lock (gate)
    {
        File.AppendAllText(timeline, $"{DateTimeOffset.Now:HH:mm:ss.fff} {line}{Environment.NewLine}");
    }
}
Log($"apphost start delay={delay} origin={origin}");

var builder = DistributedApplication.CreateBuilder(args);

// Subscribed before AddAltinnApp, so it runs first of the app's ready-event subscribers (they run one after another).
builder.Eventing.Subscribe<ResourceReadyEvent>(
    (e, _) =>
    {
        if (e.Resource.Name == "app")
        {
            Log("READY_EVENT first subscriber (before the package's)");
        }
        return Task.CompletedTask;
    }
);

var localtest = builder.AddAltinnLocaltest(configure: o => o.PublicPort = port);
var project = Environment.GetEnvironmentVariable("AWF_APP") ?? "../App/App.csproj";
var app = builder.AddAltinnApp(localtest, project, configure: o => o.ProvisionWhenReady = delay == 0);

app.OnResourceReady(
    async (resource, e, ct) =>
    {
        Log("READY_EVENT last subscriber start");
        if (delay > 0)
        {
            await Task.Delay(TimeSpan.FromSeconds(delay), ct);
            Log("READY_EVENT last subscriber: provision command start");
            var result = await e
                .Services.GetRequiredService<ResourceCommandService>()
                .ExecuteCommandAsync(resource, "provision", ct);
            Log($"READY_EVENT last subscriber: provision command end success={result.Success}");
        }
        Log("READY_EVENT last subscriber end");
    }
);

var probe = Path.Combine(builder.AppHostDirectory, "probe.sh");
builder
    .AddExecutable("late", "bash", builder.AppHostDirectory, probe, "late")
    .WithEnvironment("ORIGIN", origin)
    .WithEnvironment("AWF_OUT", outDir)
    .WaitFor(app);
builder
    .AddExecutable("early", "bash", builder.AppHostDirectory, probe, "early")
    .WithEnvironment("ORIGIN", origin)
    .WithEnvironment("AWF_OUT", outDir)
    .WaitForStart(app);

var distributed = builder.Build();
var notifications = distributed.Services.GetRequiredService<ResourceNotificationService>();

static string Describe(CustomResourceSnapshot s)
{
    var reports = string.Join(
        " ",
        s.HealthReports.Select(r => $"{r.Name}={r.Status?.ToString() ?? "null"}@{r.LastRunAt:HH:mm:ss.fff}")
    );
    var provisioning = s.Properties.FirstOrDefault(x => x.Name == "altinn.provisioning")?.Value?.ToString() ?? "-";
    if (provisioning.Length > 60)
    {
        provisioning = provisioning[..60];
    }
    return $"state={s.State?.Text} health={s.HealthStatus?.ToString() ?? "null"} [{reports}] provisioning='{provisioning}'";
}

_ = Task.Run(async () =>
{
    string? last = null;
    await foreach (var e in notifications.WatchAsync())
    {
        if (e.Resource.Name == "app")
        {
            var line = Describe(e.Snapshot);
            Log($"SNAPSHOT app {line}{(line == last ? " (unchanged but for nothing shown)" : "")}");
            last = line;
        }
        else if (e.Resource.Name is "late" or "early")
        {
            Log($"SNAPSHOT {e.Resource.Name} state={e.Snapshot.State?.Text}");
        }
    }
});

_ = Task.Run(async () =>
{
    await notifications.WaitForResourceAsync("app", KnownResourceStates.Running);
    Log("WAIT WaitForResourceAsync(app, Running) returned");
    var healthy = await notifications.WaitForResourceAsync(
        "app",
        re => re.Snapshot.HealthStatus == Microsoft.Extensions.Diagnostics.HealthChecks.HealthStatus.Healthy
    );
    Log($"WAIT first snapshot with HealthStatus Healthy: {Describe(healthy.Snapshot)}");
});

_ = Task.Run(async () =>
{
    var e = await notifications.WaitForResourceHealthyAsync("app");
    Log($"WAIT WaitForResourceHealthyAsync(app) returned: {Describe(e.Snapshot)}");
});

await distributed.RunAsync();
