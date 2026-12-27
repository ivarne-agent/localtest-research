using Aspire.Hosting.ApplicationModel;
using Microsoft.Extensions.DependencyInjection;
using Microsoft.Extensions.Diagnostics.HealthChecks;
using Microsoft.Extensions.Logging;

namespace Altinn.App.Aspire;

/// <summary>
/// Registers an app with the front door, which routes it and provisions it from the app's own API (test users,
/// metadata, texts, policy, Access Management, Dialogporten when its adapter runs): one
/// <c>PUT localtest/api/apps/{org}/{app}</c> with the app's address, as studioctl-server does for the apps it
/// discovers. A failure (the platform failed) is logged with the front door's answer and reported as a degraded health
/// check of the app (the dashboard's warning state), not as a failed start: the app runs, and the <c>provision</c>
/// command registers it again. A rejection (422: the app's own artefacts, such as test data with errors, make the
/// provisioning impossible) stops the app, as <c>studioctl run</c> does (the owner, 2026-12-27: "Errors in testData.json
/// should make the app registration fail and the app should stop with an obvious error"): every error in the app's
/// console log and the AppHost's, the health check unhealthy, the provisioning property with the errors, and the app
/// stopped and shown as <see cref="KnownResourceStates.FailedToStart" />, so a resource that waits for it fails too.
/// </summary>
internal sealed class AppProvisioning
{
    /// <summary>The resource property that shows the last outcome in the dashboard.</summary>
    public const string StatusProperty = "altinn.provisioning";

    private readonly Func<int> _appPort;
    private readonly Func<Uri> _platformUri;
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

    /// <summary>Registers the app (route and provisioning); never throws but for cancellation.</summary>
    public Task<ProvisioningStatus> ProvisionAsync(
        IServiceProvider services,
        IResource resource,
        CancellationToken cancellationToken
    ) =>
        RunAsync(
            services,
            resource,
            "provision",
            ct =>
                FrontDoorClient.PutAsync(
                    PlatformUri,
                    FrontDoorClient.AppPath(AppId),
                    FrontDoorClient.HostAddress(_appPort()),
                    ct
                ),
            cancellationToken
        );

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
                _ = Task.Run(() => StopRejectedAsync(services, resource, console), CancellationToken.None);
            }
            else if (answer.Succeeded)
            {
                Status = new ProvisioningStatus(ProvisioningState.Succeeded, message);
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
    private async Task StopRejectedAsync(IServiceProvider services, IResource resource, ILogger console)
    {
        try
        {
            await services
                .GetRequiredService<ResourceCommandService>()
                .ExecuteCommandAsync(resource, KnownResourceCommands.StopCommand, CancellationToken.None)
                .ConfigureAwait(false);
            using var timeout = new CancellationTokenSource(TimeSpan.FromSeconds(60));
            var notifications = services.GetRequiredService<ResourceNotificationService>();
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
/// The app's provisioning as a health check: healthy until a call fails, then degraded with the front door's answer,
/// which the dashboard shows as the app's warning state while the app keeps running; unhealthy with the errors when the
/// front door rejected it.
/// </summary>
internal sealed class ProvisioningHealthCheck(AppProvisioning provisioning) : IHealthCheck
{
    public Task<HealthCheckResult> CheckHealthAsync(
        HealthCheckContext context,
        CancellationToken cancellationToken = default
    ) =>
        Task.FromResult(
            provisioning.Status.State switch
            {
                ProvisioningState.Rejected => HealthCheckResult.Unhealthy(provisioning.Status.Message),
                ProvisioningState.Failed => HealthCheckResult.Degraded(provisioning.Status.Message),
                _ => HealthCheckResult.Healthy(provisioning.Status.Message),
            }
        );
}
