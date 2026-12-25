using Altinn.App.Aspire.Manifest;
using Aspire.Hosting;
using Aspire.Hosting.ApplicationModel;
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
    /// Adds an Altinn app project (<c>Projects.App</c> from the AppHost's <c>#:project</c> or project reference) that
    /// runs against <paramref name="localtest" />: the environment <c>studioctl run</c> gives an app (the platform
    /// endpoints, host name and base URL, the OpenID well-known endpoint, the test certificate, the secrets directory
    /// with the development app codes), one HTTP endpoint on an Aspire-assigned port on every interface, its
    /// registration with the front door once the app is ready (route and provisioning), and the <c>provision</c> and
    /// <c>deprovision</c> commands. The app id is read from the project's <c>config/applicationmetadata.json</c>.
    /// </summary>
    /// <typeparam name="TProject">The project's metadata type.</typeparam>
    /// <param name="builder">The AppHost's builder.</param>
    /// <param name="localtest">
    /// The platform, from <see cref="AltinnLocaltestExtensions.AddAltinnLocaltest" /> or
    /// <see cref="AltinnLocaltestMinimalExtensions.AddAltinnLocaltestMinimal" />.
    /// </param>
    /// <param name="name">The app resource's name.</param>
    /// <param name="configure">Sets the options.</param>
    /// <returns>The app's project resource.</returns>
    /// <exception cref="InvalidOperationException">
    /// The project has no readable application metadata with an id, or its app is added already.
    /// </exception>
    public static IResourceBuilder<ProjectResource> AddAltinnApp<TProject>(
        this IDistributedApplicationBuilder builder,
        IResourceBuilder<AltinnLocaltestResourceBase> localtest,
        [ResourceName] string name = "app",
        Action<AltinnAppOptions>? configure = null
    )
        where TProject : IProjectMetadata, new()
    {
        ArgumentNullException.ThrowIfNull(builder);
        return AddAltinnApp(
            builder,
            localtest,
            name,
            new TProject().ProjectPath,
            configure,
            () => builder.AddProject<TProject>(name, ProjectOptions)
        );
    }

    /// <summary>
    /// Adds an Altinn app project by the path of its <c>.csproj</c> (absolute, or relative to the AppHost's
    /// directory), as <see cref="AddAltinnApp{TProject}" /> does: for an AppHost without the generated
    /// <c>Projects.*</c> metadata.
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
    public static IResourceBuilder<ProjectResource> AddAltinnApp(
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
        return AddAltinnApp(
            builder,
            localtest,
            name,
            fullPath,
            configure,
            () => builder.AddProject(name, fullPath, ProjectOptions)
        );
    }

    private static void ProjectOptions(ProjectResourceOptions options)
    {
        // The template's launch profile (local.altinn.cloud:8000) and Kestrel endpoint (port 5005) are studioctl's; the
        // package gives the app its own endpoint.
        options.ExcludeLaunchProfile = true;
        options.ExcludeKestrelEndpoints = true;
    }

    private static IResourceBuilder<ProjectResource> AddAltinnApp(
        IDistributedApplicationBuilder builder,
        IResourceBuilder<AltinnLocaltestResourceBase> localtest,
        string name,
        string projectPath,
        Action<AltinnAppOptions>? configure,
        Func<IResourceBuilder<ProjectResource>> addProject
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

        var app = addProject();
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

        // studioctl run's configuration (AppEnvironment and AppRuntimeDirectory, held to its golden file), with the
        // package's certificate, runtime and secrets directories; Aspire sets the OpenTelemetry settings to its dashboard,
        // and the Kestrel URL is above.
        var appRoot = Path.GetDirectoryName(projectDirectory) ?? projectDirectory;
        var runtimeVersion = options.RuntimeVersion ?? RuntimeVersionOf(projectPath);
        var runtimeDirectory = AppSecrets.RuntimeDirectory(stack.DataDirectory, appId.Org, appId.App);
        var secretsDirectory = AppSecrets.Directory(stack.DataDirectory, appId.Org, appId.App);
        if (runtimeVersion == AppRuntimeDirectory.RuntimeVersion)
        {
            var keysDirectory = AppSecrets.KeysDirectory(stack.DataDirectory, appId.Org, appId.App);
            app.WithEnvironment(context =>
            {
                foreach (var (key, value) in RuntimeVersionEnvironmentOf(appId, runtimeDirectory, keysDirectory))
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
                        RuntimeConfigurationOf(stack, appId),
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
                foreach (var (key, value) in EnvironmentOf(stack, secretsDirectory, certificate))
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
        // v8 compatibility: app-lib 8 uses Application Insights unless told otherwise; a v9 app always exports over OTLP.
        if (options.OpenTelemetry && runtimeVersion == 0)
        {
            app.WithEnvironment("AppSettings__UseOpenTelemetry", "true");
        }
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

    /// <summary>The optional group that runs the platform proxy, which a v9 app's platform APIs go through.</summary>
    internal const string PlatformProxyGroup = "platform-proxy";

    /// <summary>What the stack adds to an app's configuration: its optional groups.</summary>
    internal static StackRun StackRunOf(LocaltestStack stack) =>
        new(
            stack.EnabledGroups.Contains(ArbeidsflateGroup),
            stack.EnabledGroups.Contains(AccessManagementGroup),
            stack.EnabledGroups.Contains(PlatformProxyGroup)
        );

    private static OriginValue? FrontendOf(LocaltestStack stack) =>
        stack.FrontendDevServerPort is null ? null : stack.Origin.SubdomainUrl(Topology.FrontendDevServerSubdomain);

    /// <summary>
    /// The environment of an app without a runtime version (v8): studioctl run's, less the variables Aspire or the
    /// endpoint set.
    /// </summary>
    internal static IEnumerable<KeyValuePair<string, OriginValue>> EnvironmentOf(
        LocaltestStack stack,
        string secretsDirectory,
        AppCertificate certificate
    ) =>
        AppEnvironment
            .Build([], "", stack.Origin, FrontendOf(stack), secretsDirectory, "", certificate, StackRunOf(stack))
            .Where(kv => kv.Key is not AppEnvironment.KestrelUrl and not AppEnvironment.OtlpEndpoint);

    /// <summary>
    /// The environment of an app on runtime version 9: studioctl run's, less the variables Aspire or the endpoint set
    /// (the Kestrel URL, and every <c>OTEL_</c> setting: Aspire points the app at its dashboard and names it there).
    /// </summary>
    internal static IEnumerable<KeyValuePair<string, OriginValue>> RuntimeVersionEnvironmentOf(
        AppId appId,
        string runtimeDirectory,
        string keysDirectory
    ) =>
        AppRuntimeDirectory
            .Version9.Environment([], appId, runtimeDirectory, keysDirectory, "", KestrelUrlPlaceholder)
            .Where(kv =>
                kv.Key is not AppEnvironment.KestrelUrl && !kv.Key.StartsWith("OTEL_", StringComparison.Ordinal)
            );

    /// <summary>A v9 app's runtime configuration files against the stack.</summary>
    internal static SortedDictionary<string, SortedDictionary<string, object>> RuntimeConfigurationOf(
        LocaltestStack stack,
        AppId appId
    ) =>
        AppRuntimeDirectory.Version9.Configuration(
            AppEnvironment.PlatformValues([], stack.Origin, FrontendOf(stack), StackRunOf(stack), appId)
        );

    /// <summary>
    /// The runtime version of the project's app library: 9 when it references the <c>Altinn.App.Api</c> package at
    /// version 9, 0 (no runtime version, v8) when it references another version or not the package. A reference whose
    /// version the project file does not spell out (central package management, a property) is not guessed at: the
    /// app names it in <see cref="AltinnAppOptions.RuntimeVersion" />.
    /// </summary>
    /// <exception cref="InvalidOperationException">The reference's version is not in the project file.</exception>
    internal static int RuntimeVersionOf(string projectPath)
    {
        System.Xml.Linq.XDocument project;
        try
        {
            project = System.Xml.Linq.XDocument.Load(projectPath);
        }
        catch (Exception e) when (e is IOException or System.Xml.XmlException or UnauthorizedAccessException)
        {
            return 0;
        }
        var reference = project
            .Descendants()
            .FirstOrDefault(e =>
                e.Name.LocalName == "PackageReference" && (string?)e.Attribute("Include") == "Altinn.App.Api"
            );
        if (reference is null)
        {
            return 0;
        }
        var version =
            (string?)reference.Attribute("Version")
            ?? (string?)reference.Elements().FirstOrDefault(v => v.Name.LocalName == "Version");
        if (version is null || version.Contains('$', StringComparison.Ordinal))
        {
            throw new InvalidOperationException(
                $"{projectPath} references Altinn.App.Api without a version the package can read; set "
                    + "AltinnAppOptions.RuntimeVersion (9 for a v9 app, 0 for v8)."
            );
        }
        return version.TrimStart('[', '(').StartsWith("9.", StringComparison.Ordinal)
            ? AppRuntimeDirectory.RuntimeVersion
            : 0;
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
        IResourceBuilder<ProjectResource> app,
        AppId appId,
        EndpointReference endpoint,
        AltinnAppOptions options
    )
    {
        var provisioning = new AppProvisioning(appId, () => localtest.Resource.PlatformUri, () => endpoint.Port);
        var key = $"{app.Resource.Name}_provisioning";
        builder
            .Services.AddHealthChecks()
            .Add(new HealthCheckRegistration(key, _ => new ProvisioningHealthCheck(provisioning), null, null));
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
        if (options.ProvisionWhenReady)
        {
            builder.Eventing.Subscribe<ResourceReadyEvent>(
                app.Resource,
                (e, ct) => provisioning.ProvisionAsync(e.Services, e.Resource, ct)
            );
        }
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
        status.State == ProvisioningState.Failed
            ? CommandResults.Failure(status.Message)
            : CommandResults.Success(status.Message);
}

/// <summary>Holds an app's provisioning on its resource, for the AppHost's own code and the tests.</summary>
/// <param name="Provisioning">The provisioning.</param>
internal sealed record AppProvisioningAnnotation(AppProvisioning Provisioning) : IResourceAnnotation;
