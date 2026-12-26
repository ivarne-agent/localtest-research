using System.Runtime.CompilerServices;
using System.Text.Encodings.Web;
using System.Text.Json;
using System.Text.Json.Nodes;
using Altinn.Studio.StudioctlServer.Studioctl;

namespace Studioctl.Tests.Studioctl;

/// <summary>
/// studioctl's decision for each app of <c>testdata/local-run-apps.json</c>, held to <c>testdata/local-run.golden.json</c>,
/// which the Aspire package's tests hold its own decision to as well (localtest/aspire, <c>LocalRunParityTests</c>), so
/// that the two runners cannot drift apart. Each app is written to a folder outside any git repository and decided with
/// the runtime version the case names. <c>STUDIOCTL_UPDATE_GOLDEN=1</c> writes the golden file instead of comparing.
/// </summary>
public sealed class LocalRunGoldenTests
{
    private static readonly JsonSerializerOptions _writeOptions = new()
    {
        WriteIndented = true,
        IndentSize = 2,
        Encoder = JavaScriptEncoder.UnsafeRelaxedJsonEscaping,
    };

    private static string TestData([CallerFilePath] string source = "") =>
        Path.Combine(Path.GetDirectoryName(source) ?? ".", "testdata");

    private static string GoldenPath => Path.Combine(TestData(), "local-run.golden.json");

    private static bool Updating => Environment.GetEnvironmentVariable("STUDIOCTL_UPDATE_GOLDEN") == "1";

    private static JsonElement Cases =>
        JsonElement.Parse(File.ReadAllText(Path.Combine(TestData(), "local-run-apps.json"))).GetProperty("cases");

    private static JsonElement Golden => JsonElement.Parse(File.ReadAllText(GoldenPath)).GetProperty("cases");

    private static string NameOf(JsonElement testCase) => testCase.GetProperty("name").GetString() ?? "";

    public static TheoryData<string> CaseNames => [.. Cases.EnumerateArray().Select(NameOf)];

    [Theory]
    [MemberData(nameof(CaseNames))]
    public void The_decision_matches_the_golden_file(string name)
    {
        if (Updating)
        {
            return;
        }

        JsonNode? expected = JsonNode.Parse(Golden.GetProperty(name).GetRawText());
        JsonObject actual = Decide(Cases.EnumerateArray().Single(c => NameOf(c) == name));

        Assert.Equal(expected?.ToJsonString(_writeOptions), actual.ToJsonString(_writeOptions));
    }

    [Fact]
    public void The_golden_file_has_every_case_and_no_other()
    {
        if (Updating)
        {
            var cases = new JsonObject();
            foreach (JsonElement testCase in Cases.EnumerateArray())
            {
                cases[NameOf(testCase)] = Decide(testCase);
            }

            File.WriteAllText(GoldenPath, new JsonObject { ["cases"] = cases }.ToJsonString(_writeOptions) + "\n");
            return;
        }

        Assert.Equal(Cases.EnumerateArray().Select(NameOf), Golden.EnumerateObject().Select(c => c.Name));
    }

    /// <summary>The decision for the case's app and runtime version, as the golden file has it.</summary>
    private static JsonObject Decide(JsonElement testCase)
    {
        DirectoryInfo root = Directory.CreateTempSubdirectory("studioctl-local-run-");
        try
        {
            foreach (JsonProperty file in testCase.GetProperty("files").EnumerateObject())
            {
                string path = Path.Combine(root.FullName, file.Name);
                Directory.CreateDirectory(Path.GetDirectoryName(path) ?? root.FullName);
                File.WriteAllText(path, file.Value.GetString());
            }

            int? declared = testCase.TryGetProperty("runtimeVersion", out JsonElement version)
                ? version.GetInt32()
                : null;
            return Describe(new LocalRunAcceptance().Decide(root.FullName, declared));
        }
        finally
        {
            root.Delete(recursive: true);
        }
    }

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
