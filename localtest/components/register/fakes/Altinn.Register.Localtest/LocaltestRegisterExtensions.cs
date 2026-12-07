using Altinn.Common.AccessToken.Services;
using Altinn.Register.Core.ExternalRoles;
using Altinn.Register.Core.Parties;
using Altinn.Register.Core.RateLimiting;
using Altinn.Register.Localtest.Auth;
using Altinn.Register.Localtest.Controllers;
using Altinn.Register.Localtest.Persistence;
using Altinn.Register.Localtest.TestData;
using Microsoft.AspNetCore.Builder;
using Microsoft.Extensions.Configuration;
using Microsoft.Extensions.Configuration.Memory;
using Microsoft.Extensions.DependencyInjection;
using Microsoft.Extensions.DependencyInjection.Extensions;
using Microsoft.Extensions.Logging;
using Microsoft.Extensions.Options;

namespace Altinn.Register.Localtest;

/// <summary>
/// Localtest composition for the vendored Register host. Called from the single <c>#if LOCALTEST</c> block in
/// <c>RegisterHost.cs</c>, after the production registrations, so it only replaces what must differ locally.
/// </summary>
public static class LocaltestRegisterExtensions
{
    public static WebApplicationBuilder AddLocaltestRegister(this WebApplicationBuilder builder)
    {
        // Lowest-priority defaults; environment variables and appsettings still win. They only reach what is read from
        // here on (the rest of RegisterHost, options, request time). AltinnHost reads its own settings when the builder
        // is created, so the service descriptor stays IsTest=false in environment UNKNOWN; that is intended: LOCAL would
        // fetch platform tokens from the remote test token generator instead of signing them with the shared certificate.
        builder.Configuration.Sources.Insert(0, new MemoryConfigurationSource
        {
            InitialData = new Dictionary<string, string?>
            {
                ["Altinn:IsTest"] = "true",                       // RegisterHost: no MassTransit, import jobs, leases or CCR federation
                ["Altinn:register:ApiSource:Default"] = "DB",     // v1 endpoints answer from persistence, not the A2 bridge
                ["GeneralSettings:JwtCookieName"] = "AltinnStudioRuntime",
                ["AccessTokenSettings:AccessTokenHeaderId"] = "PlatformAccessToken",
            },
        });

        var services = builder.Services;
        services.AddOptions<LocaltestRegisterOptions>().BindConfiguration("Localtest:Register");

        // Service discovery: AddAltinnServiceDefaults registered AddServiceDiscovery() (with the pass-through provider)
        // and the factory clients' handler; this drops the pass-through, so a service name without an entry fails at
        // once (the PDP is http://authorization/…, from services__authorization__http__0), and keeps real hosts as they are.
        global::Localtest.Shared.ServiceDiscovery.LocaltestServiceDiscovery.AddLocaltestServiceEndpointProviders(services);

        // Telemetry: AddAltinnServiceDefaults exports logs, metrics and traces over OTLP exactly when
        // OTEL_EXPORTER_OTLP_ENDPOINT is set, named by its own resource detector, which gives the manifest's name
        // (OTEL_SERVICE_NAME is the same); nothing to add here (TODO.md task 61).

        // Persistence: in-memory snapshots built from testData.json plus registered apps' test data, reached
        // through Core's own unit-of-work manager. Everything reads RegisterStoreProvider.Current.
        services.TryAddSingleton(TimeProvider.System);
        services.AddSingleton<StaticExternalRoleDefinitionPersistence>();
        services.AddSingleton<IExternalRoleDefinitionPersistence>(sp => sp.GetRequiredService<StaticExternalRoleDefinitionPersistence>());
        services.AddSingleton(sp => new ServiceOwnerList(
            sp.GetRequiredService<IHttpClientFactory>().CreateClient(nameof(ServiceOwnerList)),
            sp.GetRequiredService<IOptions<LocaltestRegisterOptions>>().Value.ServiceOwnersUrl,
            sp.GetRequiredService<ILogger<ServiceOwnerList>>()));
        services.AddHostedService<ServiceOwnerLoader>();
        services.AddSingleton<RegisterStoreProvider>();
        services.AddSingleton<InMemoryPartyPersistence>();
        services.AddSingleton<InMemoryPartyExternalRolePersistence>();
        services.AddUnitOfWorkService<IPartyPersistence>(sp => sp.GetRequiredService<InMemoryPartyPersistence>());
        services.AddUnitOfWorkService<IPartyExternalRolePersistence>(sp => sp.GetRequiredService<InMemoryPartyExternalRolePersistence>());
        services.AddSingleton<IRateLimitProvider, InMemoryRateLimitProvider>();

        // Production code paths that are never taken locally (A2 bridge imports, CCR federation) still have
        // scoped handlers whose dependencies only the skipped MassTransit/CCR blocks register. Startup
        // validation needs them resolvable; actually resolving one is a bug, so they throw.
        services.TryAddSingleton<Altinn.Authorization.ServiceDefaults.MassTransit.ICommandSender>(_ => throw NotAvailable("ICommandSender (MassTransit)"));
        services.TryAddSingleton<Altinn.Register.Core.Ccr.ICcrUpdateFederator>(_ => throw NotAvailable("ICcrUpdateFederator (CCR federation)"));
        services.TryAddSingleton<Altinn.Register.Core.Location.ILocationLookupProvider>(_ => throw NotAvailable("ILocationLookupProvider (CCR import)"));

        // Platform access tokens: the production handler validates them against the shared localtest certificate
        // instead of Key Vault certificates (see LocaltestPublicSigningKeyProvider).
        services.RemoveAll<IPublicSigningKeyProvider>();
        services.AddSingleton<IPublicSigningKeyProvider, LocaltestPublicSigningKeyProvider>();

        // Localtest-only controllers. The host uses AddControllersAsServices, so they must be in DI too.
        services.AddControllers().AddApplicationPart(typeof(LocaltestTestUsersController).Assembly);
        services.AddTransient<LocaltestTestUsersController>();
        services.AddTransient<LocaltestAppsController>();
        services.AddTransient<LocaltestKrrController>();

        return builder;
    }

    private static NotSupportedException NotAvailable(string what)
        => new($"{what} is not available in localtest; the vendored code path that asked for it should not run here.");
}
