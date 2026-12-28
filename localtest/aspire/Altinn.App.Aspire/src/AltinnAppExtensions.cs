using Altinn.App.Aspire.Manifest;
using Aspire.Hosting;
using Aspire.Hosting.ApplicationModel;
using Aspire.Hosting.Dotnet;
using Microsoft.Extensions.DependencyInjection;
using Microsoft.Extensions.Diagnostics.HealthChecks;

namespace Altinn.App.Aspire;

/// <summary>Adds an Altinn app project to an Aspire AppHost, run against the localtest platform.</summary>
public static class AltinnAppExtensions
{
    /// <summary>The name of the app's HTTP endpoint.</summary>
    public const string HttpEndpoint = "http";

    /// <summary>The health path of an app without a runtime version (app-lib 8's <c>/health</c>).</summary>
    public const string HealthPath = "/health";

    /// <summary>The readiness path of an app on runtime version 9 (the contract's <c>health.readiness</c>).</summary>
    public const string ReadinessPath = "/health/ready";

    /// <summary>The app command that provisions the app again.</summary>
    public const string ProvisionCommand = "provision";

    /// <summary>The app command that deregisters the app (its test users and its route).</summary>
    public const string DeprovisionCommand = "deprovision";

    /// <summary>
    /// Adds an Altinn app project by the path of its <c>.csproj</c> (absolute, or relative to the AppHost's directory)
    /// that runs against <paramref name="localtest" />, with Aspire's <c>AddDotnetProject</c>, which builds it when the
    /// AppHost starts: the environment <c>studioctl run</c> gives an app (the platform endpoints, host name and base
    /// URL, the OpenID well-known endpoint, the test certificate, the secrets directory with the development app
    /// codes), one HTTP endpoint on an Aspire-assigned port on every interface, its registration with the front door
    /// once the app answers (route and provisioning; the app is healthy only once it is provisioned), and the <c>provision</c> and <c>deprovision</c> commands. The
    /// app id is read from the project's <c>config/applicationmetadata.json</c>.
    /// </summary>
    /// <param name="builder">The AppHost's builder.</param>
    /// <param name="localtest">
    /// The platform, from <see cref="AltinnLocaltestExtensions.AddAltinnLocaltest" /> or
    /// <see cref="AltinnLocaltestMinimalExtensions.AddAltinnLocaltestMinimal" />.
    /// </param>
    /// <param name="projectPath">The app's project file.</param>
    /// <param name="name">The app resource's name.</param>
    /// <param name="configure">Sets the options.</param>
    /// <returns>The app's project resource.</returns>
    /// <exception cref="InvalidOperationException">
    /// The project has no readable application metadata with an id, or its app is added already.
    /// </exception>
    public static IResourceBuilder<DotnetProjectResource> AddAltinnApp(
        this IDistributedApplicationBuilder builder,
        IResourceBuilder<AltinnLocaltestResourceBase> localtest,
        string projectPath,
        [ResourceName] string name = "app",
        Action<AltinnAppOptions>? configure = null
    )
    {
        ArgumentNullException.ThrowIfNull(builder);
        ArgumentException.ThrowIfNullOrWhiteSpace(projectPath);
        var fullPath = Path.GetFullPath(projectPath, builder.AppHostDirectory);
        return AddApp(builder, localtest, name, fullPath, configure);
    }

    private static void ProjectOptions(ProjectResourceOptions options)
    {
        // The template's launch profile (local.altinn.cloud:8000) and Kestrel endpoint (port 5005) are studioctl's; the
        // package gives the app its own endpoint.
        options.ExcludeLaunchProfile = true;
        options.ExcludeKestrelEndpoints = true;
    }

    private static IResourceBuilder<DotnetProjectResource> AddApp(
        IDistributedApplicationBuilder builder,
        IResourceBuilder<AltinnLocaltestResourceBase> localtest,
        string name,
        string projectPath,
        Action<AltinnAppOptions>? configure
    )
    {
        ArgumentNullException.ThrowIfNull(localtest);
        var options = new AltinnAppOptions();
        configure?.Invoke(options);
        var stack = localtest.Resource.Stack;

        var projectDirectory =
            Path.GetDirectoryName(Path.GetFullPath(projectPath))
            ?? throw new ArgumentException($"{projectPath} has no folder.", nameof(projectPath));
        var appId = ReadAppId(projectDirectory, name);
        // One resource per app id: two would share the front door's route and the secrets directory, and deprovisioning
        // one would deregister both.
        var other = builder.Resources.FirstOrDefault(r =>
            r.Annotations.OfType<AppProvisioningAnnotation>().Any(a => a.Provisioning.AppId == appId)
        );
        if (other is not null)
        {
            throw new InvalidOperationException(
                $"AddAltinnApp(\"{name}\"): {appId} is already added as \"{other.Name}\"; add each app once."
            );
        }
        // The stack serves one service owner, as a runtime cluster does (the owner, 2026-12-26: "Go with one configurable
        // org per stack, default ttd"): studioctl run refuses an app of another org the same way.
        if (!string.Equals(appId.Org, stack.Origin.ServiceOwner, StringComparison.OrdinalIgnoreCase))
        {
            throw new InvalidOperationException(
                OtherServiceOwnerMessage(name, appId, stack.Origin.ServiceOwner, stack.Minimal)
            );
        }

        // The setup studioctl run gives the app (studioctl-server's rules, compiled into the package), with the runtime
        // version the developer names as studioctl's --runtime-version: an app the rules refuse fails here, with their
        // reason, before its resource is added. What would refuse a release is a warning in the app's log, as studioctl
        // warns.
        var appRoot = Path.GetDirectoryName(projectDirectory) ?? projectDirectory;
        var decision = AppRuntimeVersion.Decide(appRoot, options.RuntimeVersion);
        var runtimeVersion = AppRuntimeVersion.Of(decision, name);
        var libraryFromSource = AppRuntimeVersion.LibraryFromSource(decision);

        var app = builder.AddDotnetProject(name, projectPath, ProjectOptions);
        // One endpoint without a proxy: Aspire assigns the port (the same for Port and TargetPort), and the app listens
        // on every interface (ASPNETCORE_URLS uses the target host), so the front door reaches it through the host
        // gateway. The template's appsettings.json names a Kestrel endpoint, which wins over ASPNETCORE_URLS, so the
        // Kestrel URL is set too, as studioctl sets it.
        app.WithHttpEndpoint(name: HttpEndpoint, isProxied: false)
            .WithEndpoint(HttpEndpoint, endpoint => endpoint.TargetHost = "0.0.0.0");
        var endpoint = app.GetEndpoint(HttpEndpoint);
        app.WithEnvironment(
            AppEnvironment.KestrelUrl,
            ReferenceExpression.Create(
                $"{Uri.UriSchemeHttp}://0.0.0.0:{endpoint.Property(EndpointProperty.TargetPort)}"
            )
        );

        if (AppRuntimeVersion.ReleaseOf(decision) is { } release)
        {
            builder.Eventing.Subscribe<BeforeResourceStartedEvent>(
                app.Resource,
                (e, _) =>
                {
                    e.Services.GetRequiredService<ResourceLoggerService>()
                        .GetLogger(app.Resource)
                        .LogReleaseRefused(AppRuntimeVersion.Describe(release));
                    return Task.CompletedTask;
                }
            );
        }

        // studioctl run's configuration (AppEnvironment and AppRuntimeDirectory, held to its golden file), with the
        // package's certificate, runtime and secrets directories; Aspire sets the OpenTelemetry settings to its dashboard,
        // and the Kestrel URL is above.
        var runtimeDirectory = AppSecrets.RuntimeDirectory(stack.DataDirectory, appId.Org, appId.App);
        var secretsDirectory = AppSecrets.Directory(stack.DataDirectory, appId.Org, appId.App);
        if (runtimeVersion == AppRuntimeDirectory.RuntimeVersion)
        {
            var keysDirectory = AppSecrets.KeysDirectory(stack.DataDirectory, appId.Org, appId.App);
            app.WithEnvironment(context =>
            {
                foreach (var (key, value) in RuntimeVersionEnvironmentOf(stack, appId, runtimeDirectory, keysDirectory))
                {
                    context.EnvironmentVariables[key] = stack.EnvironmentValue(value);
                }
            });
            builder.Eventing.Subscribe<BeforeResourceStartedEvent>(
                app.Resource,
                (_, _) =>
                {
                    AppSecrets.CreateOwnerOnlyDirectory(keysDirectory);
                    AppRuntimeDirectory.Version9.Write(
                        runtimeDirectory,
                        RuntimeConfigurationOf(stack, appId, libraryFromSource),
                        stack.PlatformUri.Port
                    );
                    return Task.CompletedTask;
                }
            );
        }
        else if (runtimeVersion == 0)
        {
            var certificate = AppCertificate.ForProcess(appRoot, stack.CertificateDirectory);
            app.WithEnvironment(context =>
            {
                foreach (
                    var (key, value) in EnvironmentOf(
                        stack,
                        secretsDirectory,
                        certificate,
                        options.OpenTelemetry,
                        appId
                    )
                )
                {
                    context.EnvironmentVariables[key] = stack.EnvironmentValue(value);
                }
            });
        }
        else
        {
            throw new InvalidOperationException(
                $"AddAltinnApp(\"{name}\"): runtime version {runtimeVersion} is not one the package knows (0 or "
                    + $"{AppRuntimeDirectory.RuntimeVersion})."
            );
        }
        // The local Maskinporten client, once the origin is known (an allocated public port is, by the time the app
        // starts); a client of the developer's in the directory stays and is used (the stack's exchange trusts test and
        // production Maskinporten too).
        builder.Eventing.Subscribe<BeforeResourceStartedEvent>(
            app.Resource,
            (_, _) =>
            {
                LocalMaskinportenClient.Provision(secretsDirectory, stack.PlatformUri.ToString(), appId.Org);
                return Task.CompletedTask;
            }
        );
        builder.Eventing.Subscribe<BeforeStartEvent>(
            (_, _) =>
            {
                AppSecrets.WriteDevelopmentAppCodes(secretsDirectory, AppEnvironment.AppCodesFileName);
                return Task.CompletedTask;
            }
        );

        // A v9 app answers on the contract's readiness path; app-lib 8 on /health.
        app.WithHttpHealthCheck(
                runtimeVersion == AppRuntimeDirectory.RuntimeVersion ? ReadinessPath : HealthPath,
                endpointName: HttpEndpoint
            )
            .WaitFor(localtest);
        app.WithUrlForEndpoint(
            HttpEndpoint,
            url =>
            {
                url.DisplayText = "Direct (no front door)";
                url.DisplayLocation = UrlDisplayLocation.DetailsOnly;
            }
        );
        var frontDoorUrl = stack.Origin.Url.Then($"/{appId.Org}/{appId.App}/");
        if (frontDoorUrl.IsLiteral)
        {
            app.WithUrl(frontDoorUrl.Text, "App (front door)");
        }
        else
        {
            app.WithUrl((ReferenceExpression)stack.EnvironmentValue(frontDoorUrl), "App (front door)");
        }

        AddProvisioning(builder, localtest, app, appId, endpoint, options);
        return app;
    }

    /// <summary>The optional group that runs Arbeidsflate, which the app frontend's inbox links go into.</summary>
    internal const string ArbeidsflateGroup = "arbeidsflate";

    /// <summary>
    /// The optional group that runs the Access Management GUI, which the app frontend's party switch and access
    /// management link go to.
    /// </summary>
    internal const string AccessManagementGroup = "access-management";

    /// <summary>
    /// The Kestrel URL the contract's environment is built with; the package sets the variable from the allocated port
    /// and leaves this one out.
    /// </summary>
    private const string KestrelUrlPlaceholder = "allocated";

    /// <summary>What the stack adds to an app's configuration: its optional groups.</summary>
    internal static StackRun StackRunOf(LocaltestStack stack) =>
        new(stack.EnabledGroups.Contains(ArbeidsflateGroup), stack.EnabledGroups.Contains(AccessManagementGroup));

    private static OriginValue? FrontendOf(LocaltestStack stack) =>
        stack.FrontendDevServerPort is null ? null : stack.Origin.SubdomainUrl(Topology.FrontendDevServerSubdomain);

    /// <summary>
    /// The environment of an app without a runtime version (v8): studioctl run's, less the variables Aspire or the
    /// endpoint set. With <paramref name="openTelemetry" /> the receiver is Aspire's dashboard, whose OTLP/gRPC
    /// endpoint Aspire sets on every project, so the app gets the settings studioctl gives a v8 app beside a receiver,
    /// without the endpoint itself.
    /// </summary>
    internal static IEnumerable<KeyValuePair<string, OriginValue>> EnvironmentOf(
        LocaltestStack stack,
        string secretsDirectory,
        AppCertificate certificate,
        bool openTelemetry,
        AppId appId
    ) =>
        AppEnvironment
            .Build(
                [],
                "",
                stack.Origin,
                FrontendOf(stack),
                secretsDirectory,
                "",
                openTelemetry ? DashboardEndpoint : "",
                certificate,
                StackRunOf(stack),
                appId
            )
            .Where(kv => kv.Key is not AppEnvironment.KestrelUrl and not AppEnvironment.OtlpEndpoint);

    /// <summary>
    /// Stands for the dashboard's OTLP endpoint in <see cref="EnvironmentOf" />, which leaves the endpoint out for
    /// Aspire to set.
    /// </summary>
    private const string DashboardEndpoint = "dashboard";

    /// <summary>
    /// The environment of an app on runtime version 9: studioctl run's, less the variables Aspire or the endpoint set
    /// (the Kestrel URL, and every <c>OTEL_</c> setting: Aspire points the app at its dashboard and names it there).
    /// </summary>
    internal static IEnumerable<KeyValuePair<string, OriginValue>> RuntimeVersionEnvironmentOf(
        LocaltestStack stack,
        AppId appId,
        string runtimeDirectory,
        string keysDirectory
    ) =>
        AppRuntimeDirectory
            .Version9.Environment(
                [],
                appId,
                runtimeDirectory,
                keysDirectory,
                "",
                KestrelUrlPlaceholder,
                AppEnvironment.StackFakes(stack.Origin, StackRunOf(stack))
            )
            .Where(kv =>
                kv.Key is not AppEnvironment.KestrelUrl && !kv.Key.StartsWith("OTEL_", StringComparison.Ordinal)
            );

    /// <summary>
    /// A v9 app's runtime configuration files against the stack. <paramref name="libraryFromSource" /> is an app whose
    /// files reference no Altinn.App package, which gets the manifest's published app frontend unless the frontend dev
    /// server runs (<see cref="AppEnvironment.AppFrontendOf" />).
    /// </summary>
    internal static SortedDictionary<string, SortedDictionary<string, object>> RuntimeConfigurationOf(
        LocaltestStack stack,
        AppId appId,
        bool libraryFromSource
    ) =>
        AppRuntimeDirectory.Version9.Configuration(
            AppEnvironment.PlatformValues(
                [],
                stack.Origin,
                AppEnvironment.AppFrontendOf([], FrontendOf(stack), libraryFromSource, StackRunOf(stack)),
                StackRunOf(stack),
                appId
            )
        );

    /// <summary>The refusal of an app of another org than the stack's service owner, with the option that serves it.</summary>
    internal static string OtherServiceOwnerMessage(string name, AppId appId, string serviceOwner, bool minimal)
    {
        var org = appId.Org;
        var add = minimal ? "AddAltinnLocaltestMinimal" : "AddAltinnLocaltest";
        return $"AddAltinnApp(\"{name}\"): {appId} is an app of {appId.Org}, and the localtest stack serves the service owner "
            + $"{serviceOwner}. A stack serves one service owner, as a runtime cluster does: its platform proxy signs for that owner's "
            + $"apps only. Start the stack for {org} with {add}(configure: o => o.ServiceOwner = \"{org}\") "
            + $"(studioctl: env up -r localtest-v2 --service-owner {org}).";
    }

    private static AppId ReadAppId(string projectDirectory, string name)
    {
        try
        {
            return AppId.Read(projectDirectory);
        }
        catch (InvalidOperationException e)
        {
            throw new InvalidOperationException(
                $"AddAltinnApp(\"{name}\"): the app id is read from {AppId.MetadataPath(projectDirectory)}, "
                    + $"which the project folder must hold with an \"id\" of the form org/app: {e.Message}",
                e
            );
        }
    }

    private static void AddProvisioning(
        IDistributedApplicationBuilder builder,
        IResourceBuilder<AltinnLocaltestResourceBase> localtest,
        IResourceBuilder<DotnetProjectResource> app,
        AppId appId,
        EndpointReference endpoint,
        AltinnAppOptions options
    )
    {
        var provisioning = new AppProvisioning(appId, () => localtest.Resource.PlatformUri, () => endpoint.Port);
        var key = $"{app.Resource.Name}_provisioning";
        builder
            .Services.AddHealthChecks()
            .Add(
                new HealthCheckRegistration(
                    key,
                    services => new ProvisioningHealthCheck(
                        provisioning,
                        services,
                        app.Resource,
                        key,
                        options.ProvisionWhenReady
                    ),
                    null,
                    null
                )
            );
        app.WithHealthCheck(key);
        app.WithAnnotation(new AppProvisioningAnnotation(provisioning));

        builder.Eventing.Subscribe<BeforeResourceStartedEvent>(
            app.Resource,
            (_, _) =>
            {
                provisioning.Reset();
                return Task.CompletedTask;
            }
        );
        // With ProvisionWhenReady the health check provisions the app (ProvisioningHealthCheck): the app is not healthy, nor
        // ready, before it is provisioned, so WaitFor(app) and WaitForResourceHealthyAsync release only then.
        app.WithCommand(
            ProvisionCommand,
            "Provision",
            async context =>
                Result(
                    await provisioning
                        .ProvisionAsync(context.Services, app.Resource, context.CancellationToken)
                        .ConfigureAwait(false)
                ),
            new CommandOptions
            {
                Description =
                    "Register the app with the front door again, which provisions it from the running app (test users, metadata, texts, policy)",
                IconName = "CloudArrowUp",
            }
        );
        app.WithCommand(
            DeprovisionCommand,
            "Deprovision",
            async context =>
                Result(
                    await provisioning
                        .DeprovisionAsync(context.Services, app.Resource, context.CancellationToken)
                        .ConfigureAwait(false)
                ),
            new CommandOptions
            {
                Description =
                    "Deregister the app: its test users leave the Register and its route the front door (Storage and the PDP keep the app)",
                IconName = "CloudDismiss",
                ConfirmationMessage =
                    $"Remove {appId}'s test users from the Register and its route from the front door?",
            }
        );
    }

    private static ExecuteCommandResult Result(ProvisioningStatus status) =>
        status.State is ProvisioningState.Failed or ProvisioningState.Rejected
            ? CommandResults.Failure(status.Message)
            : CommandResults.Success(status.Message);
}

/// <summary>Holds an app's provisioning on its resource, for the AppHost's own code and the tests.</summary>
/// <param name="Provisioning">The provisioning.</param>
internal sealed record AppProvisioningAnnotation(AppProvisioning Provisioning) : IResourceAnnotation;
