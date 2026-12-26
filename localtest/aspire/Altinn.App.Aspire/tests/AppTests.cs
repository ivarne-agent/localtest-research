using System.Net;
using System.Net.Sockets;
using Altinn.App.Aspire.Manifest;
using Aspire.Hosting.ApplicationModel;
using Aspire.Hosting.Dotnet;
using Microsoft.Extensions.DependencyInjection;

namespace Altinn.App.Aspire.Tests;

/// <summary>The app side: <c>AddAltinnApp</c> in the sample's model, the app section, the secrets, the guards.</summary>
public sealed class AppTests
{
    private readonly SampleModel _model;
    private readonly DotnetProjectResource _app;

    public AppTests()
    {
        _model = SampleModel.Build();
        _app = _model.App!.Resource;
    }

    /// <summary>
    /// The app runs with studioctl run's environment (<see cref="AppEnvironment" />, held to studioctl's golden file
    /// by <see cref="GoldenComparisonTests" />) with the package's certificate and secrets directory; Aspire sets the
    /// OpenTelemetry endpoint, the package the Kestrel URL from the allocated port.
    /// </summary>
    [Fact]
    public async Task TheAppGetsStudioctlRunsEnvironment()
    {
        var environment = await _model.Environment(_app);
        var appRoot = Path.GetDirectoryName(Path.GetDirectoryName(SampleProjects.App))!;
        var expected = AppEnvironment.Build(
            [],
            "unused",
            LocaltestManifest.Default.Origin(),
            null,
            "/data-directory/apps/ttd/testapp/runtime/provisioned-secrets",
            "",
            "http://dashboard",
            AppCertificate.ForProcess(appRoot, "/data-directory/certs"),
            new StackRun(Arbeidsflate: false, AccessManagement: false),
            new AppId("ttd", "testapp")
        );

        foreach (
            var (key, value) in expected.Where(kv =>
                kv.Key is not "Kestrel__EndPoints__Http__Url" and not "OTEL_EXPORTER_OTLP_ENDPOINT"
            )
        )
        {
            Assert.Equal((key, value.Text), (key, environment[key]));
        }
        Assert.DoesNotContain("AppSettings__AppFrontendAssetBaseUrl", environment.Keys);
        Assert.Equal("true", environment["AppSettings__UseOpenTelemetry"]);
        Assert.Equal(
            "/data-directory/certs/localtest-accesstoken.pfx",
            environment["AccessTokenSettings__AccessTokenSigningCertificateFullPath"]
        );
        var keysFolder = environment["AccessTokenSettings__AccessTokenSigningKeysFolder"];
        Assert.Equal("/data-directory/certs", Path.GetFullPath(Path.Combine(appRoot, keysFolder.Trim('/'))));
        Assert.Equal(
            "/data-directory/apps/ttd/testapp/runtime/provisioned-secrets",
            environment["RUNTIME_APP_SECRETS_DIR"]
        );
    }

    /// <summary>
    /// Under Aspire the dashboard is the stack's telemetry receiver, as the monitoring group's collector or minimal
    /// mode's otel-files are under studioctl: a v9 app (whose contract fixes OTLP over gRPC) and a v8 app (app-lib 8's
    /// default is gRPC) both get Aspire's OTLP endpoint with the gRPC protocol, never the contract's or studioctl's
    /// endpoint. A v8 app also gets the settings that turn its OTLP export on (studioctl's, beside a receiver).
    /// </summary>
    [Theory]
    [InlineData(0)]
    [InlineData(9)]
    public async Task TheAppSendsOtlpOverGrpcToTheDashboard(int runtimeVersion)
    {
        using var v9 = runtimeVersion == 9 ? LocalRunApps.Write("v9-exact") : null;
        var model = SampleModel.Build(withApp: v9 is null);
        var app = v9 is null ? model.App! : model.Builder.AddAltinnApp(model.Localtest, v9.Project);

        var environment = await model.RawEnvironment(app.Resource);

        Assert.True(environment.ContainsKey("OTEL_EXPORTER_OTLP_ENDPOINT"));
        Assert.Equal("grpc", environment["OTEL_EXPORTER_OTLP_PROTOCOL"]);
        if (runtimeVersion == 0)
        {
            Assert.Equal("true", environment["AppSettings__UseOpenTelemetry"]);
            Assert.Equal("true", environment["AppSettings__UseOpenTelemetryCollector"]);
            Assert.Equal("15000", environment["OTEL_METRIC_EXPORT_INTERVAL"]);
        }
        else
        {
            Assert.DoesNotContain("AppSettings__UseOpenTelemetry", environment.Keys);
        }
    }

    /// <summary>A v8 app with <see cref="AltinnAppOptions.OpenTelemetry" /> off keeps Application Insights.</summary>
    [Fact]
    public async Task AV8AppWithoutOpenTelemetryGetsNoneOfItsSettings()
    {
        var model = SampleModel.Build(configureApp: options => options.OpenTelemetry = false);

        var environment = await model.RawEnvironment(model.App!.Resource);

        Assert.DoesNotContain("AppSettings__UseOpenTelemetry", environment.Keys);
        Assert.DoesNotContain("AppSettings__UseOpenTelemetryCollector", environment.Keys);
    }

    [Fact]
    public async Task TheFrontendDevServerRoutesAppFrontendToTheHost()
    {
        var model = SampleModel.Build(withApp: true);
        model.Localtest.WithFrontendDevServer(5173);

        var environment = await model.Environment(model.App!.Resource);

        Assert.Equal(
            "http://app-frontend.local.altinn.cloud:8000",
            environment["AppSettings__AppFrontendAssetBaseUrl"]
        );
        Assert.Equal(5173, model.Localtest.Resource.Stack.FrontendDevServerPort);
    }

    [Fact]
    public async Task TheAppListensOnEveryInterfaceOnAnAspireAssignedPort()
    {
        var endpoint = Assert.Single(_app.Annotations.OfType<EndpointAnnotation>());

        Assert.Equal(AltinnAppExtensions.HttpEndpoint, endpoint.Name);
        Assert.Equal("http", endpoint.UriScheme);
        Assert.False(endpoint.IsProxied);
        Assert.Equal("0.0.0.0", endpoint.TargetHost);
        Assert.Null(endpoint.Port);
        Assert.Equal(
            "http://0.0.0.0:{app.bindings.http.targetPort}",
            await _model.EnvironmentExpression(_app, "Kestrel__EndPoints__Http__Url")
        );
    }

    [Fact]
    public async Task TheOpenTelemetryOptionTurnsTheExportOff()
    {
        var model = SampleModel.Build(configureApp: o => o.OpenTelemetry = false);

        var environment = await model.Environment(model.App!.Resource);

        Assert.DoesNotContain("AppSettings__UseOpenTelemetry", environment.Keys);
    }

    [Fact]
    public void TheAppWaitsForThePlatformAndIsHealthyOnItsHealthPathAndItsProvisioning()
    {
        Assert.Contains(
            _app.Annotations.OfType<WaitAnnotation>(),
            w => w.Resource == _model.Localtest.Resource && w.WaitType == WaitType.WaitUntilHealthy
        );
        var checks = _app.Annotations.OfType<HealthCheckAnnotation>().Select(h => h.Key).ToList();
        Assert.Equal(2, checks.Count);
        Assert.Contains("app_provisioning", checks);
        Assert.Single(_app.Annotations.OfType<AppProvisioningAnnotation>());
    }

    [Fact]
    public void TheCommandsAreThereWithTheirConfirmations()
    {
        var appCommands = _app.Annotations.OfType<ResourceCommandAnnotation>().ToList();
        Assert.Contains(appCommands, c => c.Name == AltinnAppExtensions.ProvisionCommand);
        var deprovision = Assert.Single(appCommands, c => c.Name == AltinnAppExtensions.DeprovisionCommand);
        Assert.Contains("ttd/testapp", deprovision.ConfirmationMessage, StringComparison.Ordinal);

        var reset = Assert.Single(
            _model.Localtest.Resource.Annotations.OfType<ResourceCommandAnnotation>(),
            c => c.Name == LocaltestReset.CommandName
        );
        Assert.Equal(LocaltestReset.Confirmation, reset.ConfirmationMessage);
    }

    [Fact]
    public void AnAppWithoutReadableMetadataIsRefusedWithTheFileItNeeds()
    {
        var folder = Directory.CreateTempSubdirectory("altinn-app-aspire-");
        try
        {
            var project = Path.Combine(folder.FullName, "App", "App.csproj");
            Directory.CreateDirectory(Path.GetDirectoryName(project)!);
            var model = SampleModel.Build(withApp: false);

            var error = Assert.Throws<InvalidOperationException>(() =>
                model.Builder.AddAltinnApp(model.Localtest, project)
            );

            Assert.Contains(
                Path.Combine(folder.FullName, "App", "config", "applicationmetadata.json"),
                error.Message,
                StringComparison.Ordinal
            );
            Assert.Contains("org/app", error.Message, StringComparison.Ordinal);

            Directory.CreateDirectory(Path.Combine(folder.FullName, "App", "config"));
            File.WriteAllText(
                Path.Combine(folder.FullName, "App", "config", "applicationmetadata.json"),
                """{ "id": "no-slash" }"""
            );
            Assert.Throws<InvalidOperationException>(() => model.Builder.AddAltinnApp(model.Localtest, project));
        }
        finally
        {
            folder.Delete(recursive: true);
        }
    }

    [Fact]
    public void TheCertificateKeysFolderIsATraversalFromTheAppRootAsStudioctlComputesIt()
    {
        var certificate = AppCertificate.ForProcess(
            "/home/dev/apps/testapp",
            "/home/dev/.altinn-studio/localtest-v2/certs"
        );

        Assert.Equal("/home/dev/.altinn-studio/localtest-v2/certs/localtest-accesstoken.pfx", certificate.FullPath);
        Assert.Equal("localtest-accesstoken.pfx", certificate.FileName);
        Assert.Equal("/../../.altinn-studio/localtest-v2/certs/", certificate.KeysFolder);
    }

    [Fact]
    public void TheAppCodesAreTheBytesStudioctlWrites()
    {
        var folder = Directory.CreateTempSubdirectory("altinn-app-aspire-");
        try
        {
            var directory = Path.Combine(folder.FullName, "apps", "ttd", "testapp", "secrets");
            var path = AppSecrets.WriteDevelopmentAppCodes(directory, "app-codes.json");

            Assert.Equal(
                File.ReadAllBytes(Path.Combine(AppContext.BaseDirectory, "golden", "app-codes.golden.json")),
                File.ReadAllBytes(path)
            );
            if (!OperatingSystem.IsWindows())
            {
                Assert.Equal(UnixFileMode.UserRead | UnixFileMode.UserWrite, File.GetUnixFileMode(path));
                Assert.Equal(
                    UnixFileMode.UserRead | UnixFileMode.UserWrite | UnixFileMode.UserExecute,
                    File.GetUnixFileMode(directory)
                );
            }
            var written = File.GetLastWriteTimeUtc(path);
            AppSecrets.WriteDevelopmentAppCodes(directory, "app-codes.json");
            Assert.Equal(written, File.GetLastWriteTimeUtc(path));
            Assert.Single(Directory.EnumerateFiles(directory));
        }
        finally
        {
            folder.Delete(recursive: true);
        }
    }

    [Fact]
    public void AHeldPortIsRefusedAndItsHolderNamed()
    {
        using var listener = new TcpListener(IPAddress.Loopback, 0);
        listener.Start();
        var port = ((IPEndPoint)listener.LocalEndpoint).Port;

        var error = Assert.Throws<InvalidOperationException>(() => PortGuard.EnsureFree(port));

        Assert.Contains($"Port {port} is in use", error.Message, StringComparison.Ordinal);
        Assert.Contains("another localtest stack or AppHost", error.Message, StringComparison.Ordinal);
        if (OperatingSystem.IsLinux())
        {
            Assert.Contains($"(pid {Environment.ProcessId})", error.Message, StringComparison.Ordinal);
        }
        // The AppHost's own persistent front door from its previous run holds the port: the next run reuses it.
        PortGuard.EnsureFree(port, () => true);
        Assert.Throws<InvalidOperationException>(() => PortGuard.EnsureFree(port, () => false));
        listener.Stop();
        PortGuard.EnsureFree(port);
    }

    [Fact]
    public void TheResetRemovesTheContainersThenThePackagesVolumesThatExist()
    {
        var ids = LocaltestManifest.Default.VolumeIds;

        // studioctl's volumes of the same ids are not the package's: the reset leaves them alone.
        var commands = LocaltestReset.Commands(
            ["c1", "c2"],
            ids,
            new HashSet<string>([
                "altinn-localtest-postgres-data",
                "altinn-localtest-policy-store",
                "localtest-v2-postgres-data",
                "localtest-v2-storage-blobs",
                "unrelated",
            ])
        );

        Assert.Equal(
            [
                ["rm", "--force", "--volumes", "c1", "c2"],
                ["volume", "rm", "--force", "altinn-localtest-policy-store", "altinn-localtest-postgres-data"],
            ],
            commands
        );
        Assert.Equal(5, ids.Count);
        Assert.Empty(LocaltestReset.Commands([], ids, new HashSet<string>()));
    }

    /// <summary>
    /// A v9 app (runtime version 9) gets the contract's environment, which points it at its runtime directory, and none
    /// of the platform values or v8 settings a v8 app gets in its environment; those go into the runtime directory.
    /// Its platform APIs are its route on the front door, through the platform proxy.
    /// </summary>
    [Fact]
    public async Task AV9AppGetsTheRuntimeDirectoryInsteadOfThePlatformEnvironment()
    {
        using var app = LocalRunApps.Write("v9-exact");
        var model = SampleModel.Build(withApp: false);
        var resource = model.Builder.AddAltinnApp(model.Localtest, app.Project);
        var environment = await model.Environment(resource.Resource);

        Assert.Equal("/data-directory/apps/ttd/testapp/runtime", environment["ALTINN_RUNTIME_DIRECTORY"]);
        Assert.Equal("/data-directory/apps/ttd/testapp/keys", environment["ALTINN_KEYS_DIRECTORY"]);
        Assert.Equal("Development", environment["ASPNETCORE_ENVIRONMENT"]);
        Assert.DoesNotContain(environment.Keys, k => k.StartsWith("PlatformSettings__", StringComparison.Ordinal));
        Assert.DoesNotContain(environment.Keys, k => k.StartsWith("AccessTokenSettings__", StringComparison.Ordinal));
        Assert.DoesNotContain("AppSettings__RuntimeSecretsDirectory", environment.Keys);
        Assert.DoesNotContain("AppSettings__UseOpenTelemetry", environment.Keys);

        var files = AltinnAppExtensions.RuntimeConfigurationOf(
            model.Localtest.Resource.Stack,
            new AppId("ttd", "testapp"),
            AppRuntimeVersion.LibraryFromSource(AppRuntimeVersion.Decide(app.Root, null))
        );
        var platform = (SortedDictionary<string, object>)files["20-environment.json"]["PlatformSettings"];
        Assert.Equal(
            "http://local.altinn.cloud:8000/platform-proxy/ttd/testapp/storage/api/v1/",
            ((OriginValue)platform["ApiStorageEndpoint"]).Text
        );
    }

    /// <summary>
    /// A v9 app that builds the library from source (no Altinn.App package in its files) serves no app frontend, so its
    /// runtime configuration names the manifest's published one on app-dist, as studioctl's does; the frontend dev
    /// server wins over it, and an app with the package keeps its own.
    /// </summary>
    [Fact]
    public void AV9AppBuiltFromSourceGetsTheManifestsAppFrontend()
    {
        using var source = LocalRunApps.Write("library-source-runtime-version-9");
        using var package = LocalRunApps.Write("v9-exact");
        var fromSource = AppRuntimeVersion.LibraryFromSource(AppRuntimeVersion.Decide(source.Root, 9));
        Assert.True(fromSource);
        Assert.False(AppRuntimeVersion.LibraryFromSource(AppRuntimeVersion.Decide(package.Root, null)));
        var appId = new AppId("ttd", "testapp");

        string? FrontendOf(SampleModel model, bool libraryFromSource) =>
            (
                (SortedDictionary<string, object>)
                    AltinnAppExtensions.RuntimeConfigurationOf(
                        model.Localtest.Resource.Stack,
                        appId,
                        libraryFromSource
                    )["20-environment.json"]["AppSettings"]
            ).TryGetValue("AppFrontendAssetBaseUrl", out var value)
                ? ((OriginValue)value).Text
                : null;

        var model = SampleModel.Build(withApp: false);
        Assert.Equal(LocaltestManifest.Default.AppFrontend.AssetBaseUrl, FrontendOf(model, libraryFromSource: true));
        Assert.StartsWith(
            "https://altinn.studio/designer/app-dist/",
            FrontendOf(model, true),
            StringComparison.Ordinal
        );
        Assert.Null(FrontendOf(model, libraryFromSource: false));

        model.Localtest.WithFrontendDevServer(5173);
        Assert.Equal("http://app-frontend.local.altinn.cloud:8000", FrontendOf(model, libraryFromSource: true));
    }
}
