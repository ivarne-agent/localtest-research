using System.Net;
using System.Text;
using System.Text.Json.Nodes;
using Microsoft.AspNetCore.Builder;
using Microsoft.AspNetCore.Hosting;
using Microsoft.AspNetCore.TestHost;
using Xunit;

namespace Localtest.Fakes.Tests;

public sealed class FakesTests
{
    private static readonly JsonNode Fixtures = JsonNode.Parse(File.ReadAllText(Path.Combine(AppContext.BaseDirectory, "matching.json")))!;

    [Fact]
    public void Paths_match_as_the_fixtures_say()
    {
        foreach (var c in Fixtures["paths"]!.AsArray())
        {
            Assert.True(
                FakeRoute.PathMatches(c!["pattern"]!.GetValue<string>(), c["path"]!.GetValue<string>()) == c["matches"]!.GetValue<bool>(),
                c.ToJsonString());
        }
    }

    [Fact]
    public void Bodies_are_contained_as_the_fixtures_say()
    {
        foreach (var c in Fixtures["bodies"]!.AsArray())
        {
            Assert.True(JsonSubset.Contains(c!["actual"], c["expected"]) == c["contains"]!.GetValue<bool>(), c.ToJsonString());
        }
    }

    [Fact]
    public void Unknown_route_property_is_refused()
    {
        var e = Assert.Throws<FakeDeclarationException>(() => FakeRoute.Parse(JsonNode.Parse("""{"pathx": "/"}"""), "r"));
        Assert.Contains("pathx", e.Message);
    }

    [Fact]
    public async Task Routes_answer_in_order_record_requests_and_501_the_rest()
    {
        await using var app = await Start();
        var client = app.GetTestClient();
        var put = await client.PutAsync("/localtest/api/fakes/ttd/a/services/reg", Json("""
            {"routes": [
              {"method": "GET", "path": "/e/*", "times": 1, "respond": {"status": 503}},
              {"method": "GET", "path": "/e/Digdir AS", "respond": {"json": {"ok": true}, "headers": {"x-fake": "1"}}},
              {"method": "POST", "path": "/s", "body": {"n": 1}, "respond": {"status": 202, "base64": "aGk=", "contentType": "text/plain"}}
            ]}
            """));
        Assert.Equal(HttpStatusCode.NoContent, put.StatusCode);

        var first = await client.GetAsync("/localtest/fakes/ttd/a/reg/e/Digdir%20AS");
        Assert.True(first.StatusCode == HttpStatusCode.ServiceUnavailable, await first.Content.ReadAsStringAsync() + await client.GetStringAsync("/localtest/api/fakes/ttd/a/requests"));
        var ok = await client.GetAsync("/localtest/fakes/ttd/a/reg/e/Digdir%20AS?q=1");
        Assert.Equal(HttpStatusCode.OK, ok.StatusCode);
        Assert.Equal("""{"ok":true}""", await ok.Content.ReadAsStringAsync());
        Assert.Equal("1", ok.Headers.GetValues("x-fake").Single());
        var posted = await client.PostAsync("/localtest/fakes/ttd/a/reg/s", Json("""{"n": 1, "m": 2}"""));
        Assert.Equal(HttpStatusCode.Accepted, posted.StatusCode);
        Assert.Equal("hi", await posted.Content.ReadAsStringAsync());
        var none = await client.GetAsync("/localtest/fakes/ttd/a/other/x");
        Assert.Equal(HttpStatusCode.NotImplemented, none.StatusCode);
        Assert.Contains("no fake step declared this service", await none.Content.ReadAsStringAsync());

        var requests = JsonNode.Parse(await client.GetStringAsync("/localtest/api/fakes/ttd/a/requests"))!.AsArray();
        Assert.Equal(4, requests.Count);
        Assert.Equal("/e/Digdir%20AS", requests[1]!["path"]!.GetValue<string>());
        Assert.Equal("1", requests[1]!["query"]!["q"]!.GetValue<string>());
        Assert.Equal(2, requests[2]!["body"]!["m"]!.GetValue<int>());
        Assert.False(requests[3]!["matched"]!.GetValue<bool>());

        var state = JsonNode.Parse(await client.GetStringAsync("/localtest/api/fakes/ttd/a"))!;
        Assert.Equal(0, state["services"]!["reg"]!["routes"]![0]!["remaining"]!.GetValue<int>());

        Assert.Equal(HttpStatusCode.NoContent, (await client.DeleteAsync("/localtest/api/fakes/ttd/a")).StatusCode);
        Assert.Empty(JsonNode.Parse(await client.GetStringAsync("/localtest/api/fakes/ttd/a/requests"))!.AsArray());
    }

    [Fact]
    public async Task A_bearer_token_is_recorded_with_its_claims()
    {
        await using var app = await Start();
        var client = app.GetTestClient();
        await client.PutAsync("/localtest/api/fakes/ttd/a/services/r", Json("""{"routes": [{}]}"""));
        string payload = Convert.ToBase64String(Encoding.UTF8.GetBytes("""{"scope":"ttd:x"}""")).TrimEnd('=').Replace('+', '-').Replace('/', '_');
        var request = new HttpRequestMessage(HttpMethod.Get, "/localtest/fakes/ttd/a/r/");
        request.Headers.TryAddWithoutValidation("Authorization", $"Bearer eyJhbGciOiJub25lIn0.{payload}.sig");
        Assert.Equal(HttpStatusCode.OK, (await client.SendAsync(request)).StatusCode);
        var r = JsonNode.Parse(await client.GetStringAsync("/localtest/api/fakes/ttd/a/requests"))!.AsArray()[0]!;
        Assert.Equal("ttd:x", r["tokenClaims"]!["scope"]!.GetValue<string>());
    }

    [Fact]
    public async Task An_invalid_declaration_is_a_400_naming_the_problem()
    {
        await using var app = await Start();
        var res = await app.GetTestClient().PutAsync("/localtest/api/fakes/ttd/a/services/r", Json("""{"routes": [{"path": "x"}]}"""));
        Assert.Equal(HttpStatusCode.BadRequest, res.StatusCode);
        Assert.Contains("must start with '/'", await res.Content.ReadAsStringAsync());
    }

    private static StringContent Json(string s) => new(s, Encoding.UTF8, "application/json");

    private static async Task<WebApplication> Start()
    {
        var builder = WebApplication.CreateSlimBuilder();
        builder.WebHost.UseTestServer();
        builder.Services.AddLocaltestFakes();
        var app = builder.Build();
        app.MapLocaltestFakes();
        await app.StartAsync(TestContext.Current.CancellationToken);
        return app;
    }
}
