using System.Text.Encodings.Web;
using System.Text.Json;
using System.Text.Json.Nodes;
using System.Text.RegularExpressions;
using Altinn.Studio.StudioctlServer.Studioctl;

namespace Altinn.App.Aspire.Tests;

/// <summary>
/// The package's decision of an app's setup (<see cref="AppRuntimeVersion" />) against studioctl's, for every app of
/// studioctl-server's <c>testdata/local-run-apps.json</c>: the golden file <c>local-run.golden.json</c>, which
/// studioctl-server's <c>LocalRunGoldenTests</c> write and hold <c>studioctl run</c>'s decision to. The setup, the
/// runtime version, the refusal and the release warning are equal, in the same words, except where studioctl names
/// itself or its <c>--runtime-version</c> flag, which the package words as itself and
/// <see cref="AltinnAppOptions.RuntimeVersion" />.
/// </summary>
public sealed partial class LocalRunParityTests
{
    private static readonly JsonSerializerOptions _writeOptions = new()
    {
        WriteIndented = true,
        IndentSize = 2,
        Encoder = JavaScriptEncoder.UnsafeRelaxedJsonEscaping,
    };

    public static TheoryData<string> CaseNames => [.. LocalRunApps.Names];

    [Theory]
    [MemberData(nameof(CaseNames))]
    public void TheDecisionIsStudioctls(string name)
    {
        var expected = JsonNode.Parse(InPackageWords(LocalRunApps.Golden(name).GetRawText()));

        using var app = LocalRunApps.Write(name);
        var actual = Describe(AppRuntimeVersion.Decide(app.Root, app.RuntimeVersion));

        Assert.Equal(expected?.ToJsonString(_writeOptions), actual.ToJsonString(_writeOptions));
    }

    [Fact]
    public void TheGoldenFileHasEveryApp() => Assert.Equal(LocalRunApps.Names, LocalRunApps.GoldenNames);

    /// <summary><c>AddAltinnApp</c> fails for an app the rules refuse, with their reason, before it adds the app.</summary>
    [Fact]
    public void AddAltinnAppFailsWithTheReasonForARefusedApp()
    {
        using var app = LocalRunApps.Write("v8-runtime-version-9");
        var model = SampleModel.Build(withApp: false);

        var error = Assert.Throws<InvalidOperationException>(() =>
            model.Builder.AddAltinnApp(model.Localtest, app.Project, configure: o => o.RuntimeVersion = 9)
        );

        Assert.Equal(
            "AddAltinnApp(\"app\"): Altinn.App.Aspire can't tell which setup the app gets: "
                + "AltinnAppOptions.RuntimeVersion = 9 doesn't match Altinn.App.Api 8.12.15, which doesn't run on "
                + "runtime version 9. Reference a version that does, or leave out AltinnAppOptions.RuntimeVersion.",
            error.Message
        );
        Assert.DoesNotContain(model.Builder.Resources, r => r.Name == "app");
    }

    /// <summary>
    /// An app that builds the library from source, as the monorepo's test apps do, gets the v8 setup from its files
    /// alone, as in studioctl, and the runtime directory with the runtime version named.
    /// </summary>
    [Fact]
    public async Task TheLibraryFromSourceRunsOnTheRuntimeVersionTheDeveloperNames()
    {
        using var app = LocalRunApps.Write("library-source");
        var model = SampleModel.Build(withApp: false);

        var withoutName = model.Builder.AddAltinnApp(model.Localtest, app.Project, "v8");
        var environment = await model.Environment(withoutName.Resource);
        Assert.DoesNotContain("ALTINN_RUNTIME_DIRECTORY", environment.Keys);

        var other = SampleModel.Build(withApp: false);
        var named = other.Builder.AddAltinnApp(other.Localtest, app.Project, configure: o => o.RuntimeVersion = 9);
        environment = await other.Environment(named.Resource);
        Assert.Equal("/data-directory/apps/ttd/testapp/runtime", environment["ALTINN_RUNTIME_DIRECTORY"]);
    }

    /// <summary>studioctl's words in the package's: itself, and <c>--runtime-version</c> as the option.</summary>
    private static string InPackageWords(string text) =>
        DeclaredFlag()
            .Replace(text, "AltinnAppOptions.RuntimeVersion = $1")
            .Replace("--runtime-version", "AltinnAppOptions.RuntimeVersion", StringComparison.Ordinal)
            .Replace("this studioctl", "this Altinn.App.Aspire", StringComparison.Ordinal)
            .Replace("Update studioctl", "Update Altinn.App.Aspire", StringComparison.Ordinal);

    [GeneratedRegex(@"--runtime-version (\d+)")]
    private static partial Regex DeclaredFlag();

    /// <summary>A decision as studioctl-server's golden test writes it.</summary>
    private static JsonObject Describe(LocalRunDecision decision) =>
        decision switch
        {
            LocalRunDecision.OnRuntimeVersion on => new JsonObject
            {
                ["setup"] = "runtimeVersion",
                ["runtimeVersion"] = on.RuntimeVersion,
                ["libraryPackage"] = on.LibraryPackage,
                ["releaseWarning"] = Describe(on.Release),
            },
            LocalRunDecision.WithoutRuntimeVersion without => new JsonObject
            {
                ["setup"] = "withoutRuntimeVersion",
                ["releaseWarning"] = Describe(without.Release),
            },
            LocalRunDecision.Refused refused => new JsonObject
            {
                ["setup"] = "refused",
                ["refusal"] = Describe(refused.Release),
            },
            _ => throw new InvalidOperationException("The runtime version is decided or refused."),
        };

    private static JsonObject? Describe(ReleaseRefusal? refusal) =>
        refusal is null
            ? null
            : new JsonObject
            {
                ["reason"] = refusal.Reason,
                ["details"] = new JsonArray([.. refusal.Details.Select(d => (JsonNode)d)]),
            };
}

/// <summary>
/// The apps of studioctl-server's <c>testdata/local-run-apps.json</c> and studioctl's decisions for them
/// (<c>local-run.golden.json</c>), copied beside the tests by relative path.
/// </summary>
internal static class LocalRunApps
{
    private static readonly JsonElement _apps = Load("local-run-apps.json").GetProperty("cases");
    private static readonly JsonElement _golden = Load("local-run.golden.json").GetProperty("cases");

    public static IReadOnlyList<string> Names =>
        [.. _apps.EnumerateArray().Select(c => c.GetProperty("name").GetString()!)];

    public static IReadOnlyList<string> GoldenNames => [.. _golden.EnumerateObject().Select(c => c.Name)];

    public static JsonElement Golden(string name) => _golden.GetProperty(name);

    /// <summary>The app's files in a new folder outside any git repository, removed when disposed.</summary>
    public static Folder Write(string name)
    {
        var testCase = _apps.EnumerateArray().Single(c => c.GetProperty("name").GetString() == name);
        var root = Directory.CreateTempSubdirectory("altinn-app-aspire-local-run-");
        foreach (var file in testCase.GetProperty("files").EnumerateObject())
        {
            var path = Path.Combine(root.FullName, file.Name);
            Directory.CreateDirectory(Path.GetDirectoryName(path)!);
            File.WriteAllText(path, file.Value.GetString());
        }
        return new Folder(root, testCase.TryGetProperty("runtimeVersion", out var version) ? version.GetInt32() : null);
    }

    private static JsonElement Load(string name) =>
        JsonElement.Parse(File.ReadAllText(Path.Combine(AppContext.BaseDirectory, "golden", name)));

    /// <summary>An app written to a folder, and the runtime version its case names.</summary>
    public sealed class Folder(DirectoryInfo root, int? runtimeVersion) : IDisposable
    {
        public string Root => root.FullName;

        public string Project => Path.Combine(root.FullName, "App", "App.csproj");

        public int? RuntimeVersion => runtimeVersion;

        public void Dispose() => root.Delete(recursive: true);
    }
}
