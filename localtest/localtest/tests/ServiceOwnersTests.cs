using System.Net;
using Altinn.Register.Localtest.TestData;
using Localtest.Emulated;
using Localtest.Tests.Emulation;
using Microsoft.AspNetCore.Http;
using Microsoft.Extensions.DependencyInjection;
using Microsoft.Extensions.Logging.Abstractions;

namespace Localtest.Tests;

/// <summary>
/// The service owners from the CDN's organisation list (<c>ServiceOwners/ServiceOwners.cs</c>, a copy of the Register
/// fake's): every service owner is a party whatever test data the apps bring, and <c>/Home/GetTestOrgToken</c> gives an
/// app's service-owner token the app's own org, in the default stack and in minimal mode.
/// </summary>
public sealed class ServiceOwnersTests
{
    /// <summary>A cut of altinn-orgs.json: ttd has no number, as in the real list.</summary>
    private const string OrgsJson = """
        {"orgs":{
          "digdir":{"name":{"en":"Norwegian Digitalisation Agency","nb":"Digitaliseringsdirektoratet","nn":"Digitaliseringsdirektoratet"},"orgnr":"991825827"},
          "skd":{"name":{"en":"Norwegian Tax Administration","nb":"Skatteetaten","nn":"Skatteetaten"},"orgnr":"974761076"},
          "ttd":{"name":{"en":"Test Ministry","nb":"Testdepartementet","nn":"Testdepartementet"},"orgnr":""},
          "brg":{"name":{"nb":"Brønnøysundregistrene"},"orgnr":"974760673"}
        }}
        """;

    private static CancellationToken Ct => TestContext.Current.CancellationToken;

    [Fact]
    public void TheListGivesEveryOrgWithANumberAndAlwaysDigdir()
    {
        var owners = ServiceOwnerList.Parse(OrgsJson);

        Assert.Equal(
            [new("digdir", "991825827", "Digitaliseringsdirektoratet"), new("skd", "974761076", "Skatteetaten"), new("brg", "974760673", "Brønnøysundregistrene")],
            owners);
        Assert.Equal([new ServiceOwner("digdir", "991825827", "Digitaliseringsdirektoratet")], ServiceOwnerList.Parse("""{"orgs":{}}"""));
    }

    [Fact]
    public async Task TtdIsDigdirWithoutTheCdnAndAnotherOrgIsItsOwnNumber()
    {
        var (list, requests) = List(_ => (HttpStatusCode.OK, OrgsJson));

        Assert.Equal("991825827", await list.OrgNumberFor("ttd", Ct));
        Assert.Equal(0, requests());
        Assert.Equal("974761076", await list.OrgNumberFor("skd", Ct));
        Assert.Equal("974761076", await list.OrgNumberFor("SKD", Ct));
        Assert.Null(await list.OrgNumberFor("unlisted", Ct));
        Assert.Equal("skd", list.OrgFor("974761076"));
        Assert.Equal(1, requests());
    }

    [Fact]
    public async Task AFailedDownloadLeavesDigdirAndIsNotRetriedWithinAMinute()
    {
        var (list, requests) = List(_ => (HttpStatusCode.ServiceUnavailable, string.Empty));
        var loaded = false;
        list.Loaded += () => loaded = true;

        Assert.Equal(["991825827"], (await list.Get(Ct)).Select(o => o.OrgNumber));
        Assert.Null(await list.OrgNumberFor("skd", Ct));
        Assert.Equal(1, requests());
        Assert.False(loaded);
    }

    [Fact]
    public async Task AnEmptyUrlDownloadsNothing()
    {
        var list = new ServiceOwnerList(new HttpClient(new Stub(_ => throw new InvalidOperationException("no request expected"))), string.Empty, NullLogger.Instance);

        Assert.Equal(["991825827"], (await list.Get(Ct)).Select(o => o.OrgNumber));
        await list.LoadUntilDone(Ct);
    }

    [Fact]
    public void ServiceOwnersAreAddedBesideTheTestDataWithoutReplacingAnything()
    {
        var seed = TestDataFile.Parse("""{"orgs":[{"partyId":500006,"orgNumber":"991825827","name":"Digitaliseringsdirektoratet","unitType":"STAT"}]}""", "seed");
        var merged = TestDataFile.Parse("""
            {"persons":[{"ssn":"01839012345","userId":1337,"partyId":974760673,"lastName":"Salt"}],
             "orgs":[{"partyId":510000,"orgNumber":"974761076","name":"Skatt fra appen"}]}
            """, "app");

        ServiceOwnerList.AddTo(merged, seed, ServiceOwnerList.Parse(OrgsJson));

        // Digdir from the seed, skd as the app defined it, brg left out: its number is a person's party id here.
        Assert.Equal(
            [(510000, "974761076", "Skatt fra appen"), (500006, "991825827", "Digitaliseringsdirektoratet")],
            merged.Orgs.Select(o => (o.PartyId, o.OrgNumber, o.Name)));
    }

    [Fact]
    public void AServiceOwnerWithoutASeedDefinitionIsItsNumberAsPartyId()
    {
        var merged = new TestDataFile();

        ServiceOwnerList.AddTo(merged, new TestDataFile(), ServiceOwnerList.Parse(OrgsJson));

        Assert.Contains(merged.Orgs, o => o is { PartyId: 974761076, OrgNumber: "974761076", Name: "Skatteetaten", UnitType: "ORGL" });
        Assert.Contains(merged.Orgs, o => o is { PartyId: 991825827, OrgNumber: "991825827" });
    }

    [Theory]
    [InlineData("org=skd&orgNumber=991825827", "974761076", "true")]
    [InlineData("org=skd", "974761076", "true")]
    [InlineData("org=ttd&orgNumber=991825827", "991825827", "true")]
    [InlineData("org=digdir", "991825827", "false")]
    [InlineData("org=unlisted", "991825827", "true")]
    [InlineData("org=unlisted&orgNumber=974760673", "974760673", "true")]
    [InlineData("orgNumber=974760673", "974760673", "true")]
    [InlineData("", "991825827", "true")]
    public async Task GetTestOrgTokenAsksTheExchangeForTheAppsOwnOrg(string query, string orgNumber, string test)
    {
        await using var cdn = await FakeServer.Start(context => context.Response.WriteAsync(OrgsJson));
        await using var authentication = await FakeServer.Start(context => context.Response.WriteAsync("\"org-token\""));
        await using var frontDoor = new FrontDoor(
            new Dictionary<string, string?> { ["authentication"] = authentication.Origin },
            settings: new Dictionary<string, string?> { ["Localtest:ServiceOwnersUrl"] = cdn.Origin + "/orgs/altinn-orgs.json" });
        using var client = frontDoor.Client();

        Assert.Equal("org-token", await client.GetStringAsync("/Home/GetTestOrgToken?" + query, Ct));

        var exchange = Assert.Single(authentication.Requests);
        Assert.Equal($"GET /authentication/api/v1/exchange/maskinporten?test={test}", exchange.Call);
        var maskinporten = MinimalFrontDoor.Claims(exchange.Authorization["Bearer ".Length..]);
        Assert.Equal("0192:" + orgNumber, maskinporten.GetProperty("consumer").GetProperty("ID").GetString());
    }

    [Fact]
    public async Task GetTestOrgTokenTakesTheOrgFromThePathToo()
    {
        await using var cdn = await FakeServer.Start(context => context.Response.WriteAsync(OrgsJson));
        await using var authentication = await FakeServer.Start(context => context.Response.WriteAsync("\"org-token\""));
        await using var frontDoor = new FrontDoor(
            new Dictionary<string, string?> { ["authentication"] = authentication.Origin },
            settings: new Dictionary<string, string?> { ["Localtest:ServiceOwnersUrl"] = cdn.Origin + "/orgs/altinn-orgs.json" });
        using var client = frontDoor.Client();

        await client.GetStringAsync("/Home/GetTestOrgToken/skd?orgNumber=991825827", Ct);

        var maskinporten = MinimalFrontDoor.Claims(Assert.Single(authentication.Requests).Authorization["Bearer ".Length..]);
        Assert.Equal("0192:974761076", maskinporten.GetProperty("consumer").GetProperty("ID").GetString());
    }

    [Theory]
    [InlineData("skd-localtest", "974761076")]
    [InlineData("ttd-localtest", "991825827")]
    [InlineData("unlisted-localtest", "991825827")]
    [InlineData("974760673", "974760673")]
    public async Task AnAppsLocalMaskinportenClientGetsItsServiceOwnersNumber(string clientId, string orgNumber)
    {
        await using var cdn = await FakeServer.Start(context => context.Response.WriteAsync(OrgsJson));
        await using var frontDoor = new FrontDoor(settings: new Dictionary<string, string?> { ["Localtest:ServiceOwnersUrl"] = cdn.Origin + "/orgs/altinn-orgs.json" });
        using var client = frontDoor.Client();
        static string Part(string json) => System.Buffers.Text.Base64Url.EncodeToString(System.Text.Encoding.UTF8.GetBytes(json));
        var assertion = $"{Part("""{"alg":"RS256"}""")}.{Part($$"""{"iss":"{{clientId}}","scope":"altinn:serviceowner/instances.read"}""")}.c2ln";

        using var response = await client.PostAsync(
            "/localtest/api/maskinporten/token",
            new FormUrlEncodedContent(new Dictionary<string, string> { ["grant_type"] = "urn:ietf:params:oauth:grant-type:jwt-bearer", ["assertion"] = assertion }),
            Ct);

        Assert.Equal(HttpStatusCode.OK, response.StatusCode);
        using var body = System.Text.Json.JsonDocument.Parse(await response.Content.ReadAsStringAsync(Ct));
        var token = MinimalFrontDoor.Claims(body.RootElement.GetProperty("access_token").GetString()!);
        Assert.Equal("0192:" + orgNumber, token.GetProperty("consumer").GetProperty("ID").GetString());
    }

    [Fact]
    public async Task InMinimalModeTheTokenIsTheAppsOrgAndItsServiceOwnerIsAPartyWithTheAppsTestData()
    {
        await using var cdn = await FakeServer.Start(context => context.Response.WriteAsync(OrgsJson));
        await using var frontDoor = new MinimalFrontDoor(settings: new Dictionary<string, string?> { ["Localtest:ServiceOwnersUrl"] = cdn.Origin + "/orgs/altinn-orgs.json" });
        using var client = frontDoor.Client();

        foreach (var (org, orgNumber) in new[] { ("skd", "974761076"), ("ttd", "991825827"), ("digdir", "991825827") })
        {
            var claims = MinimalFrontDoor.Claims(await client.GetStringAsync($"/Home/GetTestOrgToken?org={org}&orgNumber=991825827", Ct));
            Assert.Equal(org, claims.GetProperty("urn:altinn:org").GetString());
            Assert.Equal(orgNumber, claims.GetProperty("urn:altinn:orgNumber").GetString());
        }

        // Every registered app brings its own test data, so the seed is left out; the service owners stay.
        var store = frontDoor.Services.GetRequiredService<TestDataStore>();
        var data = store.Register("skd", "app", """{"persons":[{"ssn":"01839012345","userId":1337,"partyId":501337,"lastName":"Salt"}],"orgs":[]}"""u8.ToArray());
        Assert.Equal("apps", data.Source);
        Assert.Equal(974761076, data.ByOrgNumber["974761076"].PartyId);
        Assert.Equal(500006, data.ByOrgNumber["991825827"].PartyId);

        using var lookup = await client.PostAsync("/register/api/v1/parties/lookup", MinimalFrontDoor.Json("""{"orgNo":"974761076"}"""), Ct);
        Assert.Equal(HttpStatusCode.OK, lookup.StatusCode);
    }

    private static (ServiceOwnerList List, Func<int> Requests) List(Func<HttpRequestMessage, (HttpStatusCode Status, string Body)> answer)
    {
        var count = 0;
        var handler = new Stub(request =>
        {
            Interlocked.Increment(ref count);
            var (status, body) = answer(request);
            return new HttpResponseMessage(status) { Content = new StringContent(body) };
        });
        return (new ServiceOwnerList(new HttpClient(handler), "https://cdn.test/orgs/altinn-orgs.json", NullLogger.Instance), () => count);
    }

    private sealed class Stub(Func<HttpRequestMessage, HttpResponseMessage> answer) : HttpMessageHandler
    {
        protected override Task<HttpResponseMessage> SendAsync(HttpRequestMessage request, CancellationToken cancellationToken)
            => Task.FromResult(answer(request));
    }
}
