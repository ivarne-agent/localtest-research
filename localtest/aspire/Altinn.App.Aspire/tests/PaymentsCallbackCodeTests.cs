using Altinn.App.Aspire.Manifest;
using Microsoft.AspNetCore.Builder;

namespace Altinn.App.Aspire.Tests;

/// <summary>
/// The payment provider's callback code a run gives every app: in the app codes file (a v9 app's only source, and app-lib
/// 8's outside Development), and, v8 compatibility, as <c>ASPNETCORE_</c>-prefixed variables for app-lib 8 (studioctl's
/// <c>appsecrets.V8PaymentsCallbackDefaults</c>), which an app's own code wins over in every environment name.
/// </summary>
[Collection(ProcessEnvironmentCollection.Name)]
public sealed class PaymentsCallbackCodeTests
{
    private const string Code = "LOCAL-DEV-ONLY-payments-callback-secret";

    private static readonly AppId _app = new("ttd", "testapp");

    private static SortedDictionary<string, OriginValue> V8(string[]? current = null) =>
        AppEnvironment.Build(
            current ?? [],
            "http://0.0.0.0:5005",
            LocaltestManifest.Default.Origin(null, 8000),
            null,
            "/secrets",
            "",
            "",
            null,
            new StackRun(false, false),
            _app
        );

    [Fact]
    public void AV8AppGetsTheFilesCodeAndTheShellWins()
    {
        var environment = V8();
        Assert.Equal(Code, environment["ASPNETCORE_AppCodes__PaymentsCallback__0__Code"].Text);
        Assert.Equal("local-dev", environment["ASPNETCORE_AppCodes__PaymentsCallback__0__Id"].Text);
        Assert.Contains(Code, AppSecrets.DevelopmentAppCodes, StringComparison.Ordinal);

        var shell = V8(["ASPNETCORE_AppCodes__PaymentsCallback__0__Code=the-shells-code"]);
        Assert.Equal("the-shells-code", shell["ASPNETCORE_AppCodes__PaymentsCallback__0__Code"].Text);
    }

    [Fact]
    public void AV9AppGetsNoVariable()
    {
        var environment = AppRuntimeDirectory.Version9.Environment(
            [],
            _app,
            "/runtime",
            "/keys",
            "",
            "http://0.0.0.0:5005",
            []
        );
        Assert.DoesNotContain(environment.Keys, key => key.Contains("AppCodes", StringComparison.Ordinal));
    }

    /// <summary>
    /// The runner's variables in the configuration a v8 app's host builds: the code without one of the app's own; the
    /// app's own code from <c>appsettings.json</c> or <c>appsettings.{environment}.json</c> wins, whatever the name.
    /// </summary>
    [Theory]
    [InlineData("Development", null)]
    [InlineData("Development", "appsettings.json")]
    [InlineData("Development", "appsettings.Development.json")]
    [InlineData("Production", null)]
    [InlineData("Production", "appsettings.json")]
    [InlineData("Staging", "appsettings.Staging.json")]
    public void TheAppsOwnCodeWins(string environmentName, string? appsFile)
    {
        var contentRoot = Directory.CreateTempSubdirectory("payments-callback-").FullName;
        var defaults = AppSecrets.V8PaymentsCallbackDefaults().ToList();
        try
        {
            if (appsFile is not null)
            {
                File.WriteAllText(
                    Path.Combine(contentRoot, appsFile),
                    """
                    {"AppCodes": {"PaymentsCallback": [{"Id": "own", "Code": "the-apps-own-code", "IssuedAt": "2025-01-01T00:00:00Z", "ExpiresAt": "2099-01-01T00:00:00Z"}]}}
                    """
                );
            }
            foreach (var (key, value) in defaults)
            {
                Environment.SetEnvironmentVariable(key, value);
            }
            var builder = WebApplication.CreateBuilder(
                new WebApplicationOptions { ContentRootPath = contentRoot, EnvironmentName = environmentName }
            );

            var (id, code) = appsFile is null ? ("local-dev", Code) : ("own", "the-apps-own-code");
            Assert.Equal(id, builder.Configuration["AppCodes:PaymentsCallback:0:Id"]);
            Assert.Equal(code, builder.Configuration["AppCodes:PaymentsCallback:0:Code"]);
            Assert.Null(builder.Configuration["AppCodes:PaymentsCallback:1:Code"]);
        }
        finally
        {
            foreach (var (key, _) in defaults)
            {
                Environment.SetEnvironmentVariable(key, null);
            }
            Directory.Delete(contentRoot, recursive: true);
        }
    }
}
