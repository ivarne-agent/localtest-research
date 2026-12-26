using Altinn.App.Aspire.Manifest;
using Microsoft.AspNetCore.Builder;

namespace Altinn.App.Aspire.Tests;

/// <summary>The precedence test sets process environment variables: alone.</summary>
[CollectionDefinition(Name, DisableParallelization = true)]
public sealed class ProcessEnvironmentCollection
{
    public const string Name = "Process environment";

    private ProcessEnvironmentCollection() { }
}

/// <summary>
/// The Nets Easy settings a run against the stack gives every app (<see cref="AppEnvironment.StackFakes" />, studioctl's
/// <c>stackFakes</c>): the front door's fake and a placeholder key, v8 and v9 alike, and the safety they exist for: an
/// app whose own appsettings point at Nets' test or production API reaches the fake, in every environment name.
/// </summary>
[Collection(ProcessEnvironmentCollection.Name)]
public sealed class NetsSettingsTests
{
    private static readonly AppId _app = new("ttd", "testapp");

    private static PublicOrigin Origin(string? host = null, int port = 8000) =>
        LocaltestManifest.Default.Origin(host, port);

    private static Dictionary<string, string> Nets(IEnumerable<KeyValuePair<string, OriginValue>> environment) =>
        environment
            .Where(kv => kv.Key.StartsWith("NetsPaymentSettings__", StringComparison.Ordinal))
            .ToDictionary(kv => kv.Key, kv => kv.Value.Text);

    private static SortedDictionary<string, OriginValue> V8(
        PublicOrigin origin,
        StackRun? stack,
        string[]? current = null
    ) =>
        AppEnvironment.Build(current ?? [], "http://0.0.0.0:5005", origin, null, "/secrets", "", "", null, stack, _app);

    private static SortedDictionary<string, OriginValue> V9(PublicOrigin origin, StackRun? stack) =>
        AppRuntimeDirectory.Version9.Environment(
            [],
            _app,
            "/runtime",
            "/keys",
            "",
            "http://0.0.0.0:5005",
            AppEnvironment.StackFakes(origin, stack)
        );

    [Fact]
    public void EveryAppOnTheStackGetsTheFakeAndAPlaceholderKey()
    {
        var stack = new StackRun(false, false);
        var expected = new Dictionary<string, string>
        {
            [AppEnvironment.NetsBaseUrl] = "http://local.altinn.cloud:8000/localtest/api/nets/",
            [AppEnvironment.NetsSecretApiKey] = AppEnvironment.NetsPlaceholderKey,
        };

        Assert.Equal(expected, Nets(V8(Origin(), stack)));
        Assert.Equal(expected, Nets(V9(Origin(), stack)));
        Assert.Equal(
            "http://origin.test:18000/localtest/api/nets/",
            Nets(V8(Origin("origin.test", 18000), stack))[AppEnvironment.NetsBaseUrl]
        );
        Assert.Empty(Nets(V8(Origin(), stack: null)));
        Assert.Equal(
            "http://nets.example/",
            Nets(V8(Origin(), stack, [AppEnvironment.NetsBaseUrl + "=http://nets.example/"]))[
                AppEnvironment.NetsBaseUrl
            ]
        );
    }

    /// <summary>
    /// The runner's variables over an app's own appsettings that name Nets' production API (base file) and test API
    /// (an environment file), in the configuration the app's host builds (appsettings.json, appsettings.{environment}.json,
    /// then environment variables, which app-lib 9's configurationOrder keeps in the same order): the base URL and the key
    /// are the runner's whatever the environment name; the app's terms URL is its own.
    /// </summary>
    [Theory]
    [InlineData("Development")]
    [InlineData("Staging")]
    [InlineData("Production")]
    public void TheRunnersSettingsWinOverTheAppsOwnNetsSettings(string environmentName)
    {
        var contentRoot = Directory.CreateTempSubdirectory("nets-precedence-").FullName;
        try
        {
            File.WriteAllText(
                Path.Combine(contentRoot, "appsettings.json"),
                """
                {"NetsPaymentSettings": {"BaseUrl": "https://api.dibspayment.eu/", "SecretApiKey": "the-apps-own-key", "TermsUrl": "https://example.invalid/terms"}}
                """
            );
            File.WriteAllText(
                Path.Combine(contentRoot, $"appsettings.{environmentName}.json"),
                """
                {"NetsPaymentSettings": {"BaseUrl": "https://test.api.dibspayment.eu/"}}
                """
            );
            var fakes = Nets(V8(Origin(), new StackRun(false, false)));
            foreach (var (key, value) in fakes)
            {
                Environment.SetEnvironmentVariable(key, value);
            }
            try
            {
                var builder = WebApplication.CreateBuilder(
                    new WebApplicationOptions { ContentRootPath = contentRoot, EnvironmentName = environmentName }
                );

                Assert.Equal(
                    "http://local.altinn.cloud:8000/localtest/api/nets/",
                    builder.Configuration["NetsPaymentSettings:BaseUrl"]
                );
                Assert.Equal(
                    AppEnvironment.NetsPlaceholderKey,
                    builder.Configuration["NetsPaymentSettings:SecretApiKey"]
                );
                Assert.Equal("https://example.invalid/terms", builder.Configuration["NetsPaymentSettings:TermsUrl"]);
            }
            finally
            {
                foreach (var key in fakes.Keys)
                {
                    Environment.SetEnvironmentVariable(key, null);
                }
            }
        }
        finally
        {
            Directory.Delete(contentRoot, recursive: true);
        }
    }
}
