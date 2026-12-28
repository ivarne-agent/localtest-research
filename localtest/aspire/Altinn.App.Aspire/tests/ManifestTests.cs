using System.Text;
using Altinn.App.Aspire.Manifest;

namespace Altinn.App.Aspire.Tests;

/// <summary>The manifest reader: the embedded file, the defaults, the start order and the Go loader's validation.</summary>
public sealed class ManifestTests
{
    private const string Valid = """
        {
          "groups": [
            { "name": "default", "containers": ["web"] },
            { "name": "extra", "containers": ["worker"] }
          ],
          "public": { "host": "example.test", "port": 8000, "serviceOwner": "ttd", "subdomains": ["pdf"] },
          "appFrontend": { "distribution": "https://altinn.studio/designer/app-dist", "version": "9.0.0" },
          "tools": { "browserTests": { "registry": "example.org/runner", "tag": "sha-1" } },
          "containers": {
            "db": { "registry": "example.org/db", "tag": "1", "port": 5432, "health": "tcp",
                    "volumes": { "db-data": "/data" } },
            "web": { "registry": "example.org/web", "tag": "sha-1", "envs": { "A": "b" }, "dependsOn": ["db"] },
            "worker": { "registry": "example.org/worker", "tag": "2", "port": 81, "health": "/ready",
                        "dependsOn": ["web", "db"] }
          }
        }
        """;

    private const string AppFrontend =
        "\"appFrontend\": { \"distribution\": \"https://altinn.studio/designer/app-dist\", \"version\": \"9.0.0\" },";

    private const string Tools =
        "\"tools\": { \"browserTests\": { \"registry\": \"example.org/runner\", \"tag\": \"sha-1\" } },";

    private static LocaltestManifest Parse(string json) => LocaltestManifest.Parse(Encoding.UTF8.GetBytes(json));

    [Fact]
    public void TheEmbeddedManifestIsStudioctls()
    {
        var manifest = LocaltestManifest.Default;

        Assert.Equal(
            [
                "default",
                "minimal",
                "dialogporten",
                "receipt",
                "correspondence",
                "arbeidsflate",
                "access-management",
                "monitoring",
            ],
            manifest.GroupNames
        );
        Assert.Equal(30, manifest.Names.Count);
        Assert.StartsWith(
            "https://altinn.studio/designer/app-dist/9.",
            manifest.AppFrontend.AssetBaseUrl,
            StringComparison.Ordinal
        );
        Assert.Equal("postgres", manifest.Names[0]);
        var localtest = manifest.Containers["localtest"];
        Assert.Equal((8080, "/health", true), (localtest.HttpPort, localtest.HealthCheck, localtest.IsHttp));
        Assert.False(manifest.Containers["redis"].IsHttp);
        Assert.Equal(
            "ghcr.io/ivarne-agent/localtest-research/localtest-storage:" + manifest.Containers["storage"].Tag,
            manifest.Containers["storage"].Image
        );
        // The runner's image is a research image like the stack's and carries the same pin (bump-tag.sh moves both).
        Assert.Equal(
            "ghcr.io/ivarne-agent/localtest-research/localtest-browser-tests:" + manifest.Containers["storage"].Tag,
            manifest.Tools.BrowserTests.Image
        );
        Assert.DoesNotContain(manifest.Containers.Values, c => c.Registry == manifest.Tools.BrowserTests.Registry);
    }

    [Fact]
    public void DefaultsAndStartOrder()
    {
        var manifest = Parse(Valid);

        Assert.Equal(["db", "web", "worker"], manifest.Names);
        Assert.Equal((8080, "/health"), (manifest.Containers["web"].HttpPort, manifest.Containers["web"].HealthCheck));
        Assert.Equal(["db", "web"], manifest.Select(["default"]));
        Assert.Equal(["db", "web", "worker"], manifest.Select(["default", "extra", "unknown"]));
        Assert.Equal(["db-data"], manifest.VolumeIds);
    }

    public static TheoryData<string, string, string> Faults =>
        new()
        {
            { "unknown key routes", "\"groups\": [", "\"routes\": {}, \"groups\": [" },
            { "hostPort", "\"tag\": \"1\",", "\"tag\": \"1\", \"hostPort\": 1," },
            { "implies", "{ \"name\": \"extra\",", "{ \"name\": \"extra\", \"implies\": [], " },
            { "unknown container", "\"dependsOn\": [\"db\"] }", "\"dependsOn\": [\"dbx\"] }" },
            { "unknown container", "\"containers\": [\"worker\"]", "\"containers\": [\"workerx\"]" },
            { "unknown container", "\"dependsOn\": [\"db\"] }", "\"dependsOn\": [\"web\"] }" },
            { "duplicate", "\"dependsOn\": [\"web\", \"db\"]", "\"dependsOn\": [\"web\", \"web\"]" },
            {
                "dependency cycle among db, web",
                "\"health\": \"tcp\",",
                "\"health\": \"tcp\", \"dependsOn\": [\"web\"],"
            },
            { "container no group reaches: worker", "\"containers\": [\"worker\"]", "\"containers\": [\"db\"]" },
            { "registry", "\"registry\": \"example.org/db\"", "\"registry\": \"\"" },
            { "tag", "\"tag\": \"1\"", "\"tag\": \" \"" },
            { "health \"ready\"", "\"health\": \"/ready\"", "\"health\": \"ready\"" },
            { "port 70000", "\"port\": 81", "\"port\": 70000" },
            { "no default group", "\"name\": \"default\"", "\"name\": \"base\"" },
            { "envs key", "\"envs\": { \"A\": \"b\" }", "\"envs\": { \"A=\": \"b\" }" },
            { "volume", "\"/data\"", "\"data\"" },
            { "volume \"Db_data\"", "\"db-data\":", "\"Db_data\":" },
            { "volume \"db--data\"", "\"db-data\":", "\"db--data\":" },
            { "duplicate group extra", "\"name\": \"default\"", "\"name\": \"extra\"" },
            {
                "appFrontend.distribution \"https://altinn.studio/designer/app-dist/\"",
                "\"distribution\": \"https://altinn.studio/designer/app-dist\"",
                "\"distribution\": \"https://altinn.studio/designer/app-dist/\""
            },
            {
                "appFrontend.distribution \"/app-frontend\"",
                "\"distribution\": \"https://altinn.studio/designer/app-dist\"",
                "\"distribution\": \"/app-frontend\""
            },
            { "appFrontend.version \"9.0.0/../x\"", "\"version\": \"9.0.0\"", "\"version\": \"9.0.0/../x\"" },
            { "appFrontend.distribution \"\"", AppFrontend, "" },
            { "latest", "\"version\": \"9.0.0\"", "\"version\": \"9.0.0\", \"latest\": true" },
            { "tools.browserTests.registry \"\"", Tools, "" },
            { "tools.browserTests.registry \"\"", Tools, "\"tools\": {}," },
            { "tools.browserTests.tag \"\"", "\"tag\": \"sha-1\" } }", "\"tag\": \"\" } }" },
            {
                "tools.browserTests.registry \"example.org/run ner\"",
                "\"registry\": \"example.org/runner\"",
                "\"registry\": \"example.org/run ner\""
            },
            { "k6", "\"tools\": {", "\"tools\": { \"k6\": {}," },
            { "port", "\"tag\": \"sha-1\" } }", "\"tag\": \"sha-1\", \"port\": 8001 } }" },
            {
                "caBundle: envs sets STUDIO_CA_BUNDLE",
                "\"envs\": { \"A\": \"b\" }",
                "\"caBundle\": true, \"envs\": { \"STUDIO_CA_BUNDLE\": \"b\" }"
            },
            {
                "caBundle: /tmp/studio-ca-bundle.pem is a volume's or a file's path too",
                "\"volumes\": { \"db-data\": \"/data\" }",
                "\"caBundle\": true, \"volumes\": { \"db-data\": \"/tmp/studio-ca-bundle.pem\" }"
            },
        };

    [Theory]
    [MemberData(nameof(Faults))]
    public void AnInvalidManifestIsRefused(string fault, string find, string replace)
    {
        Assert.True(Valid.Contains(find, StringComparison.Ordinal), find);
        var invalid = Valid.Replace(find, replace, StringComparison.Ordinal);

        var error = Assert.Throws<InvalidDataException>(() => Parse(invalid));

        Assert.Contains(fault, error.Message, StringComparison.Ordinal);
    }

    [Fact]
    public void ADuplicateContainerAndTrailingDataAreRefused()
    {
        Assert.Contains(
            "duplicate container db",
            Assert
                .Throws<InvalidDataException>(() =>
                    Parse(Valid.Replace("\"web\": {", "\"db\": {}, \"web\": {", StringComparison.Ordinal))
                )
                .Message,
            StringComparison.Ordinal
        );
        Assert.Throws<InvalidDataException>(() => Parse(Valid + "{}"));
        Assert.Throws<InvalidDataException>(() => Parse("""{ "groups": [] }"""));
    }
}
