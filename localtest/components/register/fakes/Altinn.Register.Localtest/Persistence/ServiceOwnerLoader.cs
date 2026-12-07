using Altinn.Register.Localtest.TestData;
using Microsoft.Extensions.Hosting;

namespace Altinn.Register.Localtest.Persistence;

/// <summary>
/// Downloads the service owners at start, and every minute until it has them, without holding up the start: until
/// then Digdir is the one service owner (<see cref="ServiceOwnerList.Known"/>). <see cref="RegisterStoreProvider"/>
/// rebuilds the register when they arrive.
/// </summary>
public sealed class ServiceOwnerLoader(ServiceOwnerList owners, RegisterStoreProvider provider) : BackgroundService
{
    protected override Task ExecuteAsync(CancellationToken stoppingToken)
    {
        // Resolving the provider here subscribes it to the list before the download starts.
        _ = provider;
        return owners.LoadUntilDone(stoppingToken);
    }
}
