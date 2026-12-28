using Aspire.Hosting.ApplicationModel;
using Microsoft.Extensions.DependencyInjection;
using Microsoft.Extensions.Diagnostics.HealthChecks;
using Microsoft.Extensions.Logging;

namespace Altinn.App.Aspire;

/// <summary>
/// Registers an app with the front door, which routes it and provisions it from the app's own API (test users,
/// metadata, texts, policy, Access Management, Dialogporten when its adapter runs): one
/// <c>PUT localtest/api/apps/{org}/{app}</c> with the app's address, as studioctl-server does for the apps it
/// discovers. With <see cref="AltinnAppOptions.ProvisionWhenReady" /> (the default) the app's health check runs it
/// (<see cref="ProvisioningHealthCheck" />), so the app is not healthy until it is provisioned; a failure (the platform
/// failed) is logged with the front door's answer and keeps the app unhealthy while each health check tries again. A
/// rejection (422: the app's own artefacts, such as test data with errors, make the
/// provisioning impossible) stops the app, as <c>studioctl run</c> does (the owner, 2026-12-27: "Errors in testData.json
/// should make the app registration fail and the app should stop with an obvious error"): every error in the app's
/// console log and the AppHost's, the health check unhealthy, the provisioning property with the errors, and the app
/// stopped and shown as <see cref="KnownResourceStates.FailedToStart" />, so a resource that waits for it fails too.
/// </summary>
// CA1001: the semaphore lives as long as the AppHost, and a SemaphoreSlim whose wait handle is never read holds nothing to
// dispose.
#pragma warning disable CA1001
internal sealed class AppProvisioning
#pragma warning restore CA1001
{
    /// <summary>The resource property that shows the last outcome in the dashboard.</summary>
    public const string StatusProperty = "altinn.provisioning";

    private readonly Func<int> _appPort;
    private readonly Func<Uri> _platformUri;
    private readonly SemaphoreSlim _gate = new(1, 1);
    private Uri? _platformOverride;

    /// <param name="appId">The app.</param>
    /// <param name="platformUri">The front door, once Aspire allocated its port when the stack's port is allocated.</param>
    /// <param name="appPort">The app's port on the host, once Aspire allocated it.</param>
    public AppProvisioning(AppId appId, Func<Uri> platformUri, Func<int> appPort)
    {
        AppId = appId;
        _platformUri = platformUri;
        _appPort = appPort;
    }

    public AppId AppId { get; }

    /// <summary>The front door, read when it is called; the tests point it at a fake.</summary>
    public Uri PlatformUri
    {
        get => _platformOverride ?? _platformUri();
        set => _platformOverride = value;
    }

    /// <summary>The last outcome; <see cref="ProvisioningState.NotRun" /> until the first call.</summary>
    public ProvisioningStatus Status { get; private set; } = ProvisioningStatus.NotRun;

    /// <summary>Forgets the last outcome, when the app starts again.</summary>
    public void Reset() => Status = ProvisioningStatus.NotRun;

    /// <summary>
    /// Provisions the app unless it is provisioned, rejected or deregistered by the <c>deprovision</c> command since it
    /// started; the status either way. One call at a time with the <c>provision</c> and <c>deprovision</c> commands.
    /// </summary>
    public async Task<ProvisioningStatus> EnsureProvisionedAsync(
        IServiceProvider services,
        IResource resource,
        CancellationToken cancellationToken
    )
    {
        if (!NeedsProvisioning(Status.State))
        {
            return Status;
        }
        await _gate.WaitAsync(cancellationToken).ConfigureAwait(false);
        try
        {
            return NeedsProvisioning(Status.State)
                ? await RunCoreAsync(services, resource, "provision", Put, cancellationToken).ConfigureAwait(false)
                : Status;
        }
        finally
        {
            _gate.Release();
        }
    }

    private static bool NeedsProvisioning(ProvisioningState state) =>
        state is ProvisioningState.NotRun or ProvisioningState.Failed;

    private Task<FrontDoorAnswer> Put(CancellationToken cancellationToken) =>
        FrontDoorClient.PutAsync(
            PlatformUri,
            FrontDoorClient.AppPath(AppId),
            FrontDoorClient.HostAddress(_appPort()),
            cancellationToken
        );

    /// <summary>Registers the app (route and provisioning); never throws but for cancellation.</summary>
    public Task<ProvisioningStatus> ProvisionAsync(
        IServiceProvider services,
        IResource resource,
        CancellationToken cancellationToken
    ) => RunAsync(services, resource, "provision", Put, cancellationToken);

    /// <summary>Deregisters the app (test users and route removed); never throws but for cancellation.</summary>
    public Task<ProvisioningStatus> DeprovisionAsync(
        IServiceProvider services,
        IResource resource,
        CancellationToken cancellationToken
    ) =>
        RunAsync(
            services,
            resource,
            "deprovision",
            ct => FrontDoorClient.DeleteAsync(PlatformUri, FrontDoorClient.AppPath(AppId), ct),
            cancellationToken
        );

    private async Task<ProvisioningStatus> RunAsync(
        IServiceProvider services,
        IResource resource,
        string operation,
        Func<CancellationToken, Task<FrontDoorAnswer>> call,
        CancellationToken cancellationToken
    )
    {
        await _gate.WaitAsync(cancellationToken).ConfigureAwait(false);
        try
        {
            return await RunCoreAsync(services, resource, operation, call, cancellationToken).ConfigureAwait(false);
        }
        finally
        {
            _gate.Release();
        }
    }

    private async Task<ProvisioningStatus> RunCoreAsync(
        IServiceProvider services,
        IResource resource,
        string operation,
        Func<CancellationToken, Task<FrontDoorAnswer>> call,
        CancellationToken cancellationToken
    )
    {
        var logger = services.GetRequiredService<ResourceLoggerService>().GetLogger(resource);
        var console = services.GetRequiredService<ILoggerFactory>().CreateLogger("Altinn.App.Aspire");
        var app = AppId.ToString();
        try
        {
            var answer = await call(cancellationToken).ConfigureAwait(false);
            var message = $"{operation} {DateTimeOffset.Now:yyyy-MM-dd HH:mm:ss}: {answer}";
            if (answer.Rejected && operation == "provision")
            {
                var errors = string.Concat((answer.Errors ?? []).Select(e => Environment.NewLine + "- " + e));
                var detail = answer.Detail ?? answer.ToString();
                Status = new ProvisioningStatus(
                    ProvisioningState.Rejected,
                    $"{operation} {DateTimeOffset.Now:yyyy-MM-dd HH:mm:ss}: rejected: {detail}{errors}"
                );
                logger.LogProvisioningRejected(app, detail, errors);
                console.LogProvisioningRejected(app, detail, errors);
                // Resolved now: the services may be a scope that ends with this call (a health check run's), and the stop
                // outlives it.
                var commands = services.GetRequiredService<ResourceCommandService>();
                var notifications = services.GetRequiredService<ResourceNotificationService>();
                _ = Task.Run(
                    () => StopRejectedAsync(commands, notifications, resource, console),
                    CancellationToken.None
                );
            }
            else if (answer.Succeeded)
            {
                Status = new ProvisioningStatus(
                    operation == "deprovision" ? ProvisioningState.Deprovisioned : ProvisioningState.Succeeded,
                    message
                );
                logger.LogProvisioned(app, operation, answer.ToString());
                console.LogProvisioned(app, operation, answer.ToString());
            }
            else
            {
                Status = new ProvisioningStatus(ProvisioningState.Failed, message);
                logger.LogProvisioningRefused(app, operation, answer.ToString());
                console.LogProvisioningRefused(app, operation, answer.ToString());
            }
        }
        catch (Exception exception)
            when (exception is not OperationCanceledException || !cancellationToken.IsCancellationRequested)
        {
            var url = new Uri(PlatformUri, FrontDoorClient.AppPath(AppId));
            Status = new ProvisioningStatus(
                ProvisioningState.Failed,
                $"{operation} failed ({url}): {exception.Message}"
            );
            logger.LogProvisioningFailed(exception, app, operation, url.ToString());
            console.LogProvisioningFailed(exception, app, operation, url.ToString());
        }
        await PublishStatusAsync(services, resource).ConfigureAwait(false);
        return Status;
    }

    private Task PublishStatusAsync(IServiceProvider services, IResource resource) =>
        services
            .GetRequiredService<ResourceNotificationService>()
            .PublishUpdateAsync(
                resource,
                s =>
                    s with
                    {
                        Properties =
                        [
                            .. s.Properties.Where(p => p.Name != StatusProperty),
                            new ResourcePropertySnapshot(StatusProperty, Status.Message),
                        ],
                    }
            );

    /// <summary>
    /// Stops the app after a rejected provisioning with Aspire's own stop command and shows it as failed to start once it
    /// has stopped. Runs beside the ready event that provisioned it; a failure is logged.
    /// </summary>
    private async Task StopRejectedAsync(
        ResourceCommandService commands,
        ResourceNotificationService notifications,
        IResource resource,
        ILogger console
    )
    {
        try
        {
            await commands
                .ExecuteCommandAsync(resource, KnownResourceCommands.StopCommand, CancellationToken.None)
                .ConfigureAwait(false);
            using var timeout = new CancellationTokenSource(TimeSpan.FromSeconds(60));
            await notifications
                .WaitForResourceAsync(resource.Name, KnownResourceStates.TerminalStates, timeout.Token)
                .ConfigureAwait(false);
            await notifications
                .PublishUpdateAsync(
                    resource,
                    s =>
                        s with
                        {
                            State = new ResourceStateSnapshot(
                                KnownResourceStates.FailedToStart,
                                KnownResourceStateStyles.Error
                            ),
                            Properties =
                            [
                                .. s.Properties.Where(p => p.Name != StatusProperty),
                                new ResourcePropertySnapshot(StatusProperty, Status.Message),
                            ],
                        }
                )
                .ConfigureAwait(false);
        }
#pragma warning disable CA1031 // A background task: any failure is logged, never thrown into nowhere.
        catch (Exception exception)
#pragma warning restore CA1031
        {
            console.LogRejectedStopFailed(exception, AppId.ToString());
        }
    }
}

/// <summary>Where a provisioning stands.</summary>
internal enum ProvisioningState
{
    /// <summary>The front door rejected it: the app's own artefacts make it impossible, and the app is stopped.</summary>
    Rejected,

    /// <summary>Not run since the app started.</summary>
    NotRun,

    /// <summary>The last call succeeded.</summary>
    Succeeded,

    /// <summary>The last call failed; the app runs anyway.</summary>
    Failed,

    /// <summary>The <c>deprovision</c> command deregistered it; not provisioned again until the <c>provision</c> command or a restart.</summary>
    Deprovisioned,
}

/// <summary>A provisioning's outcome.</summary>
/// <param name="State">Where it stands.</param>
/// <param name="Message">What happened, for the dashboard.</param>
internal sealed record ProvisioningStatus(ProvisioningState State, string Message)
{
    /// <summary>Not run yet.</summary>
    public static ProvisioningStatus NotRun { get; } = new(ProvisioningState.NotRun, "not provisioned yet");
}

/// <summary>
/// The app's provisioning as a health check. With <paramref name="gate" /> (<see cref="AltinnAppOptions.ProvisionWhenReady" />,
/// the default) the check provisions the app: unhealthy until the app's other health checks (its HTTP health path) have
/// passed, as the resource's last published health reports show them; then it runs the provisioning and waits for it,
/// healthy once it succeeded, unhealthy while it fails (the next check tries again) or after a rejection, degraded after
/// the <c>deprovision</c> command. So the resource turns healthy, <c>WaitFor</c> releases and the ready event fires only
/// once the app is provisioned. Without <paramref name="gate" /> the package does not provision by itself, and the check
/// only reports the <c>provision</c> command's outcome: healthy until a call fails, then degraded with the front door's
/// answer; unhealthy with the errors when the front door rejected it.
/// </summary>
/// <param name="provisioning">The app's provisioning.</param>
/// <param name="services">The AppHost's services, for the resource's health reports and the provisioning's logs.</param>
/// <param name="resource">The app.</param>
/// <param name="key">This check's registration name, left out when the other checks are read.</param>
/// <param name="gate">Whether the check provisions the app and holds its health until it is provisioned.</param>
internal sealed class ProvisioningHealthCheck(
    AppProvisioning provisioning,
    IServiceProvider? services = null,
    IResource? resource = null,
    string? key = null,
    bool gate = false
) : IHealthCheck
{
    public async Task<HealthCheckResult> CheckHealthAsync(
        HealthCheckContext context,
        CancellationToken cancellationToken = default
    )
    {
        if (!gate || services is null || resource is null)
        {
            return Reported(provisioning.Status);
        }
        if (provisioning.Status.State is ProvisioningState.NotRun or ProvisioningState.Failed && !AppAnswers())
        {
            return HealthCheckResult.Unhealthy(
                provisioning.Status.State == ProvisioningState.Failed
                    ? provisioning.Status.Message
                    : "not provisioned yet: waiting for the app's health check"
            );
        }
        var status = await provisioning
            .EnsureProvisionedAsync(services, resource, cancellationToken)
            .ConfigureAwait(false);
        return status.State switch
        {
            ProvisioningState.Succeeded => HealthCheckResult.Healthy(status.Message),
            ProvisioningState.Deprovisioned => HealthCheckResult.Degraded(status.Message),
            _ => HealthCheckResult.Unhealthy(status.Message),
        };
    }

    /// <summary>Whether every other health check of the app passed in its last run, as the resource's snapshot has it.</summary>
    private bool AppAnswers()
    {
        var notifications = services!.GetRequiredService<ResourceNotificationService>();
        if (!notifications.TryGetCurrentState(resource!.Name, out var current))
        {
            return false;
        }
        return current.Snapshot.HealthReports.Where(r => r.Name != key).All(r => r.Status == HealthStatus.Healthy);
    }

    private static HealthCheckResult Reported(ProvisioningStatus status) =>
        status.State switch
        {
            ProvisioningState.Rejected => HealthCheckResult.Unhealthy(status.Message),
            ProvisioningState.Failed => HealthCheckResult.Degraded(status.Message),
            _ => HealthCheckResult.Healthy(status.Message),
        };
}
