using Altinn.Register.Localtest.TestData;

namespace Localtest.ServiceOwners;

/// <summary>
/// Downloads the service owners at start, and every minute until it has them, without holding up the start.
/// <c>/Home/GetTestOrgToken</c> also downloads them on its first call; the minimal mode's test data adds them when they
/// arrive.
/// </summary>
public sealed class ServiceOwnerLoader(ServiceOwnerList owners) : BackgroundService
{
    protected override Task ExecuteAsync(CancellationToken stoppingToken) => owners.LoadUntilDone(stoppingToken);
}
