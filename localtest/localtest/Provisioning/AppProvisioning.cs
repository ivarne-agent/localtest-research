using Localtest.Home;
using Localtest.Proxy;

namespace Localtest.Provisioning;

/// <summary>
/// Deploys a registered app to the platform the way Altinn Studio deploys one, from the running app's own API, and
/// removes its test users again; the steps are <see cref="LocaltestProvisioner"/>'s. Platform calls go by service name
/// through the resolving factory client; the app is reached at the address the runner gave, through a plain client
/// (a name the configuration does not know does not resolve). One provisioning at a time, as the provisioner expects.
/// </summary>
public sealed class AppProvisioning : IDisposable
{
    /// <summary>The factory client for the platform calls (service discovery, as every factory client here).</summary>
    public const string PlatformClientName = "localtest-provisioning";

    private readonly LocaltestProvisioner _provisioner;
    private readonly HttpClient _appClient;
    private readonly SemaphoreSlim _lock = new(1, 1);

    /// <param name="inProcess">Where steps 1, 3, 3b, 4 and 4b go in minimal mode (registered by <c>Emulation/</c>); null: over HTTP.</param>
    public AppProvisioning(IHttpClientFactory httpClientFactory, StudioToken studioToken, IdPorten.TestUsers testUsers, IConfiguration configuration, ILogger<AppProvisioning> logger, IProvisioningTarget? inProcess = null)
    {
        _appClient = new HttpClient(new SocketsHttpHandler { UseProxy = false, ConnectTimeout = TimeSpan.FromSeconds(5) })
        {
            Timeout = TimeSpan.FromSeconds(30),
        };
        _provisioner = new LocaltestProvisioner(
            new LocaltestProvisionerOptions
            {
                StudioToken = async cancellationToken =>
                {
                    var (token, error, _) = await studioToken.Get(cancellationToken);
                    return token ?? throw new HttpRequestException($"No Studio token: {error}");
                },
                // Dialogporten runs when its adapter has an address: the adapter is what turns instances into dialogs.
                DialogportenRunning = () => !string.IsNullOrEmpty(configuration["services:dialogporten-adapter:http:0"]),
                // The sign-in's cached test-user list would hide the app's users for up to its 5 s after it is provisioned.
                TestDataChanged = testUsers.Invalidate,
            },
            httpClientFactory.CreateClient(PlatformClientName),
            logger,
            inProcess);
    }

    /// <summary>Provisions <c>{org}/{app}</c> from the app at <paramref name="url"/>; the outcome, never an exception but cancellation.</summary>
    public async Task<ProvisioningStatus> Provision(string org, string app, string url, CancellationToken cancellationToken)
    {
        await _lock.WaitAsync(cancellationToken);
        try
        {
            var result = await _provisioner.Provision(AppId.Parse($"{org}/{app}"), new RunningAppSource(_appClient, new Uri(url)), cancellationToken);
            return ProvisioningStatus.Succeeded(result);
        }
        catch (Exception ex) when (Failed(ex, cancellationToken))
        {
            return ProvisioningStatus.Failed(ex);
        }
        finally
        {
            _lock.Release();
        }
    }

    /// <summary>Removes the app's test users from the Register and refreshes Access Management and the PDP's caches; the error, or null.</summary>
    public async Task<string?> Deprovision(string org, string app, CancellationToken cancellationToken)
    {
        await _lock.WaitAsync(cancellationToken);
        try
        {
            await _provisioner.Deprovision(AppId.Parse($"{org}/{app}"), cancellationToken);
            return null;
        }
        catch (Exception ex) when (Failed(ex, cancellationToken))
        {
            return ProvisioningStatus.Describe(ex);
        }
        finally
        {
            _lock.Release();
        }
    }

    public void Dispose()
    {
        _appClient.Dispose();
        _lock.Dispose();
    }

    private static bool Failed(Exception ex, CancellationToken cancellationToken)
        => !(ex is OperationCanceledException && cancellationToken.IsCancellationRequested);
}

/// <summary>
/// The outcome of an app's last provisioning: <c>succeeded</c> with what was pushed; <c>rejected</c> when the app's own
/// artefacts make it impossible (<see cref="ProvisioningRejectedException"/>: its test data has errors, or a service
/// refused an artefact as invalid), with every error in <see cref="Errors"/>, so registering again changes nothing until
/// the app is fixed; or <c>failed</c> when the platform failed (a service down or not answering), which a retry may cure.
/// </summary>
public sealed record ProvisioningStatus(string State, DateTimeOffset At, ProvisionResult? Result, string? Error, IReadOnlyList<string>? Errors = null)
{
    public const string RejectedState = "rejected";

    public bool Rejected => State == RejectedState;

    public static ProvisioningStatus Succeeded(ProvisionResult result) => new("succeeded", DateTimeOffset.UtcNow, result, null);

    public static ProvisioningStatus Failed(Exception exception) => exception switch
    {
        ProvisioningRejectedException rejected => new(RejectedState, DateTimeOffset.UtcNow, null, rejected.Message, rejected.Errors),
        // A platform service refused an artefact of the app as invalid: the same artefact is refused again.
        HttpRequestException { StatusCode: System.Net.HttpStatusCode.BadRequest or System.Net.HttpStatusCode.UnprocessableEntity } refused
            => new(RejectedState, DateTimeOffset.UtcNow, null, $"a platform service refused an artefact of the app as invalid: {refused.Message}", [refused.Message]),
        _ => new("failed", DateTimeOffset.UtcNow, null, Describe(exception)),
    };

    /// <summary>The failure in one line: the failing request and its answer, or why it was not sent.</summary>
    public static string Describe(Exception exception) => ServiceCalls.NoAddress(exception)
        ? $"{exception.Message} (the service has no address: services__<name>__http__0 is not set, so it is not running)"
        : exception.Message;
}
