using System.Net;
using System.Text;
using System.Text.Json;
using Microsoft.AspNetCore.Http;
using Microsoft.Extensions.DependencyInjection;

namespace Localtest.Tests;

/// <summary>
/// <c>PUT/DELETE/GET localtest/api/apps</c> against a fake app and a fake platform on loopback ports: validation, the
/// provisioning calls (the provisioning library's tests give the order), idempotency, failures, persistence; and the
/// frontend dev server's pushed route.
/// </summary>
public sealed class RegistrationTests : IAsyncLifetime
{
    private const string Org = "ttd";
    private const string App = "fake-app";
    private const string Metadata = """{"id":"ttd/fake-app","org":"ttd"}""";
    private const string TestData = """{"persons":[],"orgs":[]}""";
    private const string Texts = """{"language":"nb","resources":[]}""";

    private static readonly string[] ProvisionCalls =
    [
        "GET /authentication/api/v1/exchange/altinnstudio?test=true",
        "PUT /register/api/localtest/apps/ttd/fake-app",
        "POST /storage/api/v1/applications?appId=ttd/fake-app",
        "POST /storage/api/v1/applications/ttd/fake-app/texts",
        "POST /authorization/api/v1/policies?org=ttd&app=fake-app",
        "GET /resourceregistry/api/v1/resource/app_ttd_fake-app/policy/subjects?reloadFromXacml=true",
        "POST /accessmanagement/api/localtest/refresh",
        "POST /authorization/api/localtest/refresh",
    ];

    private static readonly string[] DeprovisionCalls =
    [
        "DELETE /register/api/localtest/apps/ttd/fake-app",
        "POST /accessmanagement/api/localtest/refresh",
        "POST /authorization/api/localtest/refresh",
    ];

    private FakeServer _app = null!;
    private readonly System.Collections.Concurrent.ConcurrentDictionary<string, bool> _registered = new();
    private FakeServer _platform = null!;

    // What the fake Access Management answers to the refresh (its summary); empty body by default.
    private string _refreshAnswer = string.Empty;

    // The app's testData.json.
    private string _testData = TestData;

    // What the fake Register answers to the test data, when set: its status and body.
    private (int Status, string Body)? _registerAnswer;

    // What the fake Storage answers to the metadata, when set (POST and PUT alike).
    private int? _storageStatus;

    // What the fake PDP answers to its cache refresh, when set.
    private int? _authorizationRefreshStatus;

    // Runs while the fake Access Management handles its refresh (between step 1 and the end of the provisioning).
    private Func<Task>? _duringAccessManagementRefresh;

    private static CancellationToken Ct => TestContext.Current.CancellationToken;

    public async ValueTask InitializeAsync()
    {
        _app = await FakeServer.Start(context =>
        {
            var path = context.Request.Path.Value ?? string.Empty;
            context.Response.Headers.SetCookie = "runtime=1; path=/; secure; httponly";
            return path switch
            {
                "/ttd/fake-app/api/v1/applicationmetadata" => Json(context, Metadata),
                "/ttd/fake-app/api/v1/meta/authorizationpolicy" => context.Response.WriteAsync("<Policy RuleId=\"[ORG]:[app]\"/>"),
                "/ttd/fake-app/api/v1/applicationlanguages" => Json(context, """[{"language":"nb"}]"""),
                "/ttd/fake-app/api/v1/texts/nb" => Json(context, Texts),
                "/ttd/fake-app/testData.json" => Json(context, _testData),
                _ => NotFound(context),
            };
        });
        _platform = await FakeServer.Start(context =>
        {
            var path = context.Request.Path.Value ?? string.Empty;
            if (context.Request.Method == "DELETE" && path.StartsWith("/register/", StringComparison.Ordinal) && !_registered.TryRemove(path, out _))
            {
                // As the Register: 404 for an app it has no test data for.
                context.Response.StatusCode = StatusCodes.Status404NotFound;
                return Task.CompletedTask;
            }

            if (context.Request.Method == "PUT" && path.StartsWith("/register/", StringComparison.Ordinal))
            {
                if (_registerAnswer is { } refused)
                {
                    context.Response.StatusCode = refused.Status;
                    context.Response.ContentType = "application/problem+json";
                    return context.Response.WriteAsync(refused.Body);
                }

                _registered[path] = true;
            }

            if (_storageStatus is { } storageStatus && path.StartsWith("/storage/api/v1/applications", StringComparison.Ordinal) && !path.Contains("/texts", StringComparison.Ordinal))
            {
                context.Response.StatusCode = storageStatus;
                return context.Response.WriteAsync("""{"title":"invalid metadata"}""");
            }

            if (path.StartsWith("/authentication/api/v1/exchange/altinnstudio", StringComparison.Ordinal))
            {
                return context.Response.WriteAsync("\"studio-token\"");
            }

            if (context.Request.Method == "POST" && path.StartsWith("/storage/", StringComparison.Ordinal))
            {
                context.Response.StatusCode = StatusCodes.Status201Created;
            }

            if (path == "/authorization/api/localtest/refresh")
            {
                context.Response.StatusCode = _authorizationRefreshStatus ?? StatusCodes.Status204NoContent;
                return _authorizationRefreshStatus is null ? Task.CompletedTask : context.Response.WriteAsync("""{"title":"refresh failed"}""");
            }

            if (path == "/register/api/localtest/test-users")
            {
                // As the Register: the app's user 1234 while its test data is registered.
                return Json(context, _registered.ContainsKey("/register/api/localtest/apps/ttd/fake-app")
                    ? """[{"userId":1234,"partyId":51234,"partyUuid":"00000000-0000-0000-0000-000000001234","ssn":"01899699552","displayName":"Ola","parties":[]}]"""
                    : "[]");
            }

            if (path == "/accessmanagement/api/localtest/refresh")
            {
                return RefreshAccessManagement(context);
            }

            return Task.CompletedTask;
        });
    }

    public async ValueTask DisposeAsync()
    {
        await _app.DisposeAsync();
        await _platform.DisposeAsync();
    }

    private Dictionary<string, string?> Platform(params string[] extra)
    {
        var services = new Dictionary<string, string?>();
        foreach (var name in new[] { "authentication", "register", "storage", "authorization", "resource-registry", "access-management" }.Concat(extra))
        {
            services[name] = _platform.Origin;
        }

        return services;
    }

    private async Task RefreshAccessManagement(HttpContext context)
    {
        if (_duringAccessManagementRefresh is { } during)
            await during();
        if (_refreshAnswer.Length > 0)
            await Json(context, _refreshAnswer);
    }

    private static Task Json(HttpContext context, string body)
    {
        context.Response.ContentType = "application/json";
        return context.Response.WriteAsync(body);
    }

    private static Task NotFound(HttpContext context)
    {
        context.Response.StatusCode = StatusCodes.Status404NotFound;
        return Task.CompletedTask;
    }

    private static Task<HttpResponseMessage> Put(HttpClient client, string path, string? url)
        => client.PutAsync(path, new StringContent(url is null ? "{}" : $$"""{"url":"{{url}}"}""", Encoding.UTF8, "application/json"), Ct);

    private static async Task<JsonElement> Body(HttpResponseMessage response)
    {
        using var document = JsonDocument.Parse(await response.Content.ReadAsStringAsync(Ct));
        return document.RootElement.Clone();
    }

    [Theory]
    [InlineData("ttd/Not_Valid", "http://127.0.0.1:5005")]
    [InlineData("storage/app", "http://127.0.0.1:5005")]
    [InlineData("localtest/app", "http://127.0.0.1:5005")]
    [InlineData("mockporten/api", "http://127.0.0.1:5005")]
    [InlineData("ttd/app", "http://127.0.0.1:5005/ttd/app")]
    [InlineData("ttd/app", "http://127.0.0.1:5005/?x=1")]
    [InlineData("ttd/app", "ftp://127.0.0.1:5005")]
    [InlineData("ttd/app", "not a url")]
    [InlineData("ttd/app", null)]
    public async Task AnInvalidRegistrationIsRefusedAndRoutesNothing(string orgApp, string? url)
    {
        await using var frontDoor = new FrontDoor(Platform());
        using var client = frontDoor.Client();

        using var response = await Put(client, "/localtest/api/apps/" + orgApp, url);

        Assert.Equal(HttpStatusCode.BadRequest, response.StatusCode);
        Assert.Equal(0, (await Body(await client.GetAsync("/localtest/api/apps", Ct))).GetArrayLength());
        Assert.Empty(_platform.Requests);
    }

    [Fact]
    public async Task RegisteringRoutesAndProvisionsFromTheRunningApp()
    {
        await using var frontDoor = new FrontDoor(Platform());
        using var client = frontDoor.Client();

        using var response = await Put(client, "/localtest/api/apps/ttd/fake-app", _app.Origin);

        Assert.Equal(HttpStatusCode.OK, response.StatusCode);
        var body = await Body(response);
        Assert.Equal(_app.Origin, body.GetProperty("url").GetString());
        var provisioning = body.GetProperty("provisioning");
        Assert.Equal("succeeded", provisioning.GetProperty("state").GetString());
        var result = provisioning.GetProperty("result");
        Assert.Equal(1, result.GetProperty("textCount").GetInt32());
        Assert.True(result.GetProperty("hasPolicy").GetBoolean());
        Assert.True(result.GetProperty("hasTestData").GetBoolean());
        Assert.Equal("Skipped", result.GetProperty("dialogporten").GetString());
        Assert.Equal(0, result.GetProperty("warnings").GetArrayLength());

        Assert.Equal(ProvisionCalls, _platform.Calls);
        var requests = _platform.Requests.ToArray();
        Assert.Equal("local.altinn.cloud:8000", requests[0].Host);
        // Designer's token on the deploy calls; the PDP's cache refresh (step 4b) is an anonymous localtest endpoint.
        Assert.All(requests.Where(r => r.Call.Contains(" /storage/", StringComparison.Ordinal) || r.Call.Contains(" /authorization/api/v1/", StringComparison.Ordinal)), r => Assert.Equal("Bearer studio-token", r.Authorization));
        Assert.Equal(("POST /authorization/api/localtest/refresh", ""), (requests[^1].Call, requests[^1].Authorization));
        Assert.Equal(TestData, requests[1].Body);
        Assert.Equal(Metadata, requests[2].Body);
        Assert.Equal(Texts, requests[3].Body);
        Assert.Equal("<Policy RuleId=\"ttd:fake-app\"/>", requests[4].Body);

        // The app answers through the front door, its cookie without Secure.
        using var request = new HttpRequestMessage(HttpMethod.Get, "/ttd/fake-app/api/v1/applicationmetadata");
        using var routed = await client.SendAsync(request, Ct);
        Assert.Equal(Metadata, await routed.Content.ReadAsStringAsync(Ct));
        Assert.Equal("runtime=1; path=/; httponly", Assert.Single(routed.Headers.GetValues("Set-Cookie")));
    }

    [Fact]
    public async Task RegisteringAgainProvisionsAgainAndKeepsOneRoute()
    {
        await using var frontDoor = new FrontDoor(Platform());
        using var client = frontDoor.Client();

        using var first = await Put(client, "/localtest/api/apps/ttd/fake-app", _app.Origin);
        using var second = await Put(client, "/localtest/api/apps/ttd/fake-app", _app.Origin);

        Assert.Equal(HttpStatusCode.OK, second.StatusCode);
        Assert.Equal((await Body(first)).GetProperty("registered").GetString(), (await Body(second)).GetProperty("registered").GetString());
        Assert.Equal(ProvisionCalls.Concat(ProvisionCalls), _platform.Calls);
        var listed = await Body(await client.GetAsync("/localtest/api/apps", Ct));
        Assert.Equal(1, listed.GetArrayLength());
        Assert.Equal("succeeded", listed[0].GetProperty("provisioning").GetProperty("state").GetString());
    }

    [Fact]
    public async Task TheSignInsTestUsersFollowEveryProvisioningAtOnce()
    {
        // Task 84: the front door caches the Register's test users for 5 s; a list read just before a provisioning wrote
        // the app's users hid them from the sign-in after the app was reported provisioned (404, then the app's 401).
        await using var frontDoor = new FrontDoor(Platform());
        using var client = frontDoor.Client();
        var testUsers = frontDoor.Services.GetRequiredService<Localtest.IdPorten.TestUsers>();
        Assert.Empty(await testUsers.GetAll(Ct));

        using var provisioned = await Put(client, "/localtest/api/apps/ttd/fake-app", _app.Origin);
        Assert.Equal(HttpStatusCode.OK, provisioned.StatusCode);
        Assert.Equal(1234, Assert.Single(await testUsers.GetAll(Ct)).UserId);

        using var deleted = await client.DeleteAsync("/localtest/api/apps/ttd/fake-app", Ct);
        Assert.Equal(HttpStatusCode.NoContent, deleted.StatusCode);
        Assert.Empty(await testUsers.GetAll(Ct));
    }

    [Fact]
    public async Task ARejectionsRollbackDropsTheSignInsTestUsersToo()
    {
        _testData = """{"persons":[{"ssn":"01899699552","userId":1234,"partyId":51234,"firstName":"Ola","partyRoles":{"51234":[{"type":"altinn","value":"PRIVX"}]}}],"orgs":[]}""";
        _refreshAnswer = """{"unknownRoleCodes":["PRIVX"]}""";
        await using var frontDoor = new FrontDoor(Platform());
        using var client = frontDoor.Client();
        var testUsers = frontDoor.Services.GetRequiredService<Localtest.IdPorten.TestUsers>();
        // Read during the provisioning, after step 1: the list with the app's user is cached when the rollback removes it.
        var duringProvisioning = Array.Empty<Localtest.IdPorten.TestUser>();
        _duringAccessManagementRefresh = async () =>
        {
            _duringAccessManagementRefresh = null;
            duringProvisioning = await testUsers.GetAll(Ct);
        };

        using var response = await Put(client, "/localtest/api/apps/ttd/fake-app", _app.Origin);

        Assert.Equal(HttpStatusCode.UnprocessableEntity, response.StatusCode);
        Assert.Equal(1234, Assert.Single(duringProvisioning).UserId);
        Assert.Empty(await testUsers.GetAll(Ct));
    }

    [Fact]
    public async Task TestUsersOfOtherDataAccessManagementDidNotImportAreAProvisioningWarning()
    {
        // Task 76: the import failed a batch; users that are not this app's are a warning on its provisioning.
        _refreshAnswer = """{"users":2,"roleAssignments":0,"notImported":["user 1234","user 1235"]}""";
        await using var frontDoor = new FrontDoor(Platform());
        using var client = frontDoor.Client();

        using var response = await Put(client, "/localtest/api/apps/ttd/fake-app", _app.Origin);

        Assert.Equal(HttpStatusCode.OK, response.StatusCode);
        var provisioning = (await Body(response)).GetProperty("provisioning");
        Assert.Equal("succeeded", provisioning.GetProperty("state").GetString());
        var warning = Assert.Single(provisioning.GetProperty("result").GetProperty("warnings").EnumerateArray()).GetString();
        Assert.StartsWith("Access Management did not import user 1234, user 1235 from the Register (not this app's test data)", warning, StringComparison.Ordinal);
    }

    [Fact]
    public async Task TheAppsOwnUsersAccessManagementCouldNotApplyRejectTheProvisioningAndTakeItsTestDataOut()
    {
        _testData = """{"persons":[{"ssn":"01899699552","userId":1234,"partyId":51234,"firstName":"Ola","partyRoles":{"51234":[{"type":"altinn","value":"PRIVX"}]},"accessPackages":{"51234":["no-such-package"]}}],"orgs":[]}""";
        _refreshAnswer = """{"notImported":["user 1234","user 99"],"unknownRoleCodes":["PRIVX"],"unknownPackages":["urn:altinn:accesspackage:no-such-package"]}""";
        await using var frontDoor = new FrontDoor(Platform());
        using var client = frontDoor.Client();

        using var response = await Put(client, "/localtest/api/apps/ttd/fake-app", _app.Origin);

        Assert.Equal(HttpStatusCode.UnprocessableEntity, response.StatusCode);
        var problem = await Body(response);
        Assert.Equal("Provisioning rejected", problem.GetProperty("title").GetString());
        var errors = problem.GetProperty("errors").EnumerateArray().Select(e => e.GetString()!).ToArray();
        Assert.Equal(3, errors.Length);
        Assert.StartsWith("person userId 1234 (partyId 51234, ssn 01899699552) Ola: Access Management did not import this user", errors[0], StringComparison.Ordinal);
        Assert.Contains("'PRIVX' is not a role code", errors[1], StringComparison.Ordinal);
        Assert.Contains("'urn:altinn:accesspackage:no-such-package' is not an access package", errors[2], StringComparison.Ordinal);
        // Rolled back: the test data out of the Register, Access Management and the PDP's caches refreshed without it.
        Assert.Equal(DeprovisionCalls, _platform.Calls.TakeLast(3));
        var listed = (await Body(await client.GetAsync("/localtest/api/apps", Ct)))[0].GetProperty("provisioning");
        Assert.Equal("rejected", listed.GetProperty("state").GetString());
        Assert.Equal(3, listed.GetProperty("errors").GetArrayLength());
    }

    [Fact]
    public async Task TestDataTheRegisterRefusesRejectsTheProvisioningAndTheRouteAnswersTheErrors()
    {
        _registerAnswer = (422, """{"title":"testData.json has errors","status":422,"errors":["person userId 1 (partyId 2, ssn 01039012345): ssn '01039012345' is not a valid national identity number"]}""");
        await using var frontDoor = new FrontDoor(Platform());
        using var client = frontDoor.Client();

        using var response = await Put(client, "/localtest/api/apps/ttd/fake-app", _app.Origin);

        Assert.Equal(HttpStatusCode.UnprocessableEntity, response.StatusCode);
        var problem = await Body(response);
        Assert.Equal("ttd/fake-app", problem.GetProperty("app").GetString());
        Assert.Contains("the Register refused it", problem.GetProperty("detail").GetString(), StringComparison.Ordinal);
        Assert.StartsWith("person userId 1 (partyId 2, ssn 01039012345)", Assert.Single(problem.GetProperty("errors").EnumerateArray()).GetString(), StringComparison.Ordinal);
        // Nothing after step 1.
        Assert.Equal(ProvisionCalls.Take(2), _platform.Calls);

        using var page = await client.GetAsync("/ttd/fake-app/", Ct);
        Assert.Equal(HttpStatusCode.ServiceUnavailable, page.StatusCode);
        var body = await Body(page);
        Assert.Equal("App not provisioned", body.GetProperty("title").GetString());
        Assert.Single(body.GetProperty("errors").EnumerateArray());

        using var html = new HttpRequestMessage(HttpMethod.Get, "/ttd/fake-app/");
        html.Headers.Accept.ParseAdd("text/html");
        using var htmlPage = await client.SendAsync(html, Ct);
        Assert.Contains("<li>person userId 1 (partyId 2, ssn 01039012345)", await htmlPage.Content.ReadAsStringAsync(Ct), StringComparison.Ordinal);
    }

    [Fact]
    public async Task AnArtefactAServiceRefusesAsInvalidRejectsTheProvisioningAndAServerErrorFailsIt()
    {
        _storageStatus = 400;
        await using var frontDoor = new FrontDoor(Platform());
        using var client = frontDoor.Client();

        using var rejected = await Put(client, "/localtest/api/apps/ttd/fake-app", _app.Origin);
        Assert.Equal(HttpStatusCode.UnprocessableEntity, rejected.StatusCode);
        Assert.Contains("returned 400", Assert.Single((await Body(rejected)).GetProperty("errors").EnumerateArray()).GetString(), StringComparison.Ordinal);

        _storageStatus = 500;
        using var failed = await Put(client, "/localtest/api/apps/ttd/fake-app", _app.Origin);
        Assert.Equal(HttpStatusCode.BadGateway, failed.StatusCode);
        var listed = (await Body(await client.GetAsync("/localtest/api/apps", Ct)))[0].GetProperty("provisioning");
        Assert.Equal("failed", listed.GetProperty("state").GetString());
        // A failed provisioning keeps the route: the app answers through the front door.
        using var routed = await client.GetAsync("/ttd/fake-app/api/v1/applicationmetadata", Ct);
        Assert.Equal(Metadata, await routed.Content.ReadAsStringAsync(Ct));
    }

    [Theory]
    [InlineData(500)]
    [InlineData(400)]
    [InlineData(422)]
    public async Task AFailedPdpCacheRefreshFailsTheProvisioningAsThePlatformsFailure(int status)
    {
        // The refresh is the platform's step: whatever it answers, the provisioning is failed (retried on the next
        // registration), never rejected as if the app's artefacts were wrong.
        _authorizationRefreshStatus = status;
        await using var frontDoor = new FrontDoor(Platform());
        using var client = frontDoor.Client();

        using var response = await Put(client, "/localtest/api/apps/ttd/fake-app", _app.Origin);

        Assert.Equal(HttpStatusCode.BadGateway, response.StatusCode);
        Assert.Contains($"POST http://authorization/authorization/api/localtest/refresh returned {status}", (await Body(response)).GetProperty("detail").GetString(), StringComparison.Ordinal);
        Assert.Equal(ProvisionCalls, _platform.Calls);
        var listed = (await Body(await client.GetAsync("/localtest/api/apps", Ct)))[0].GetProperty("provisioning");
        Assert.Equal("failed", listed.GetProperty("state").GetString());
        using var routed = await client.GetAsync("/ttd/fake-app/api/v1/applicationmetadata", Ct);
        Assert.Equal(Metadata, await routed.Content.ReadAsStringAsync(Ct));

        // The PDP answers again: registering again provisions.
        _authorizationRefreshStatus = null;
        using var retried = await Put(client, "/localtest/api/apps/ttd/fake-app", _app.Origin);
        Assert.Equal(HttpStatusCode.OK, retried.StatusCode);
        Assert.Equal("succeeded", (await Body(retried)).GetProperty("provisioning").GetProperty("state").GetString());
    }

    [Fact]
    public async Task APdpWithoutAnAddressFailsTheProvisioningByName()
    {
        var services = Platform();
        services.Remove("authorization");
        await using var frontDoor = new FrontDoor(services);
        using var client = frontDoor.Client();

        using var response = await Put(client, "/localtest/api/apps/ttd/fake-app", _app.Origin);

        // The policy push (step 3) is the first call to the PDP, and it names the service.
        Assert.Equal(HttpStatusCode.BadGateway, response.StatusCode);
        Assert.Contains("http://authorization/authorization/api/v1/policies", (await Body(response)).GetProperty("detail").GetString(), StringComparison.Ordinal);
    }

    [Fact]
    public async Task AFailedPdpCacheRefreshFailsTheDeprovisioningAndStillRemovesTheRoute()
    {
        await using var frontDoor = new FrontDoor(Platform());
        using var client = frontDoor.Client();
        (await Put(client, "/localtest/api/apps/ttd/fake-app", _app.Origin)).Dispose();
        _platform.Requests.Clear();
        _authorizationRefreshStatus = 500;

        using var deleted = await client.DeleteAsync("/localtest/api/apps/ttd/fake-app", Ct);

        Assert.Equal(HttpStatusCode.BadGateway, deleted.StatusCode);
        Assert.Contains("POST http://authorization/authorization/api/localtest/refresh returned 500", (await Body(deleted)).GetProperty("detail").GetString(), StringComparison.Ordinal);
        Assert.Equal(DeprovisionCalls, _platform.Calls);
        Assert.Equal(0, (await Body(await client.GetAsync("/localtest/api/apps", Ct))).GetArrayLength());
    }

    [Theory]
    [InlineData("", 0, 0, 0)]
    [InlineData("""{"users":8}""", 0, 0, 0)]
    [InlineData("""{"notImported":[]}""", 0, 0, 0)]
    [InlineData("""{"notImported":["user 1","party x of user 1"],"unknownRoleCodes":["x","x"],"unknownPackages":["urn:a"]}""", 2, 1, 1)]
    [InlineData("not json", 0, 0, 0)]
    public void TheRefreshSummaryIsRead(string body, int notImported, int codes, int packages)
    {
        var problems = Localtest.Provisioning.RefreshProblems.Parse(body);
        Assert.Equal((notImported, codes, packages), (problems.NotImported.Count, problems.UnknownRoleCodes.Count, problems.UnknownPackages.Count));
    }

    [Fact]
    public async Task DialogportenIsSyncedWhenTheAdapterHasAnAddress()
    {
        var services = Platform("dialogporten-webapi");
        services["dialogporten-adapter"] = _platform.Origin;
        await using var frontDoor = new FrontDoor(services);
        using var client = frontDoor.Client();

        using var response = await Put(client, "/localtest/api/apps/ttd/fake-app", _app.Origin);

        Assert.Equal("Synced", (await Body(response)).GetProperty("provisioning").GetProperty("result").GetProperty("dialogporten").GetString());
        Assert.Equal("POST /dialogporten/api/v1/localtest/sync", _platform.Calls.Last());
    }

    [Fact]
    public async Task AFailedProvisioningKeepsTheRouteAndAnswersTheProblem()
    {
        await using var frontDoor = new FrontDoor(Platform());
        using var client = frontDoor.Client();
        var closed = $"http://127.0.0.1:{FakeServer.ClosedPort()}";

        using var response = await Put(client, "/localtest/api/apps/ttd/fake-app", closed);

        Assert.Equal(HttpStatusCode.BadGateway, response.StatusCode);
        Assert.Equal("application/problem+json", response.Content.Headers.ContentType?.MediaType);
        var problem = await Body(response);
        Assert.Contains($"GET {closed}/ttd/fake-app/api/v1/applicationmetadata?checkOrgApp=false failed", problem.GetProperty("detail").GetString(), StringComparison.Ordinal);
        var listed = await Body(await client.GetAsync("/localtest/api/apps", Ct));
        Assert.Equal(closed, listed[0].GetProperty("url").GetString());
        Assert.Equal("failed", listed[0].GetProperty("provisioning").GetProperty("state").GetString());
        Assert.DoesNotContain(_platform.Requests, r => !r.Call.Contains("/authentication/", StringComparison.Ordinal));
    }

    [Fact]
    public async Task APlatformServiceWithoutAnAddressFailsTheProvisioningByName()
    {
        var services = Platform();
        services.Remove("storage");
        await using var frontDoor = new FrontDoor(services);
        using var client = frontDoor.Client();

        using var response = await Put(client, "/localtest/api/apps/ttd/fake-app", _app.Origin);

        Assert.Equal(HttpStatusCode.BadGateway, response.StatusCode);
        var detail = (await Body(response)).GetProperty("detail").GetString()!;
        Assert.Contains("POST http://storage/storage/api/v1/applications?appId=ttd/fake-app failed: The endpoint collection contains no endpoints", detail, StringComparison.Ordinal);
        Assert.Contains("services__<name>__http__0 is not set", detail, StringComparison.Ordinal);
    }

    [Fact]
    public async Task DeletingAnAppThatWasNeverProvisionedSucceeds()
    {
        await using var frontDoor = new FrontDoor(Platform());
        using var client = frontDoor.Client();

        using var deleted = await client.DeleteAsync("/localtest/api/apps/ttd/never-registered", Ct);

        Assert.Equal(HttpStatusCode.NoContent, deleted.StatusCode);
        Assert.Equal(["DELETE /register/api/localtest/apps/ttd/never-registered", "POST /accessmanagement/api/localtest/refresh", "POST /authorization/api/localtest/refresh"], _platform.Calls);
    }

    [Fact]
    public async Task DeletingDeprovisionsAndRemovesTheRouteAndCanBeRepeated()
    {
        await using var frontDoor = new FrontDoor(Platform());
        using var client = frontDoor.Client();
        (await Put(client, "/localtest/api/apps/ttd/fake-app", _app.Origin)).Dispose();
        _platform.Requests.Clear();

        using var deleted = await client.DeleteAsync("/localtest/api/apps/ttd/fake-app", Ct);
        using var again = await client.DeleteAsync("/localtest/api/apps/ttd/fake-app", Ct);

        Assert.Equal(HttpStatusCode.NoContent, deleted.StatusCode);
        Assert.Equal(HttpStatusCode.NoContent, again.StatusCode);
        Assert.Equal(DeprovisionCalls.Concat(DeprovisionCalls), _platform.Calls);
        Assert.Equal(0, (await Body(await client.GetAsync("/localtest/api/apps", Ct))).GetArrayLength());
        using var gone = await client.GetAsync("/ttd/fake-app/api/v1/applicationmetadata", Ct);
        Assert.Equal(HttpStatusCode.NotFound, gone.StatusCode);
    }

    [Fact]
    public async Task RoutesSurviveARestart()
    {
        string dataDirectory;
        await using (var frontDoor = new FrontDoor(Platform()))
        {
            dataDirectory = frontDoor.DataDirectory;
            using var client = frontDoor.Client();
            (await Put(client, "/localtest/api/apps/ttd/fake-app", _app.Origin)).Dispose();
            (await Put(client, "/localtest/api/routes/frontend-dev-server", _app.Origin)).Dispose();
        }

        await using var restarted = new FrontDoor(Platform(), dataDirectory);
        using var restartedClient = restarted.Client();
        using var routed = await restartedClient.GetAsync("/ttd/fake-app/api/v1/applicationmetadata", Ct);
        Assert.Equal(Metadata, await routed.Content.ReadAsStringAsync(Ct));
        var listed = await Body(await restartedClient.GetAsync("/localtest/api/apps", Ct));
        Assert.Equal("succeeded", listed[0].GetProperty("provisioning").GetProperty("state").GetString());
        var table = await Body(await restartedClient.GetAsync("/localtest/api/routes", Ct));
        Assert.Equal(_app.Origin, table.GetProperty("frontendDevServer").GetProperty("url").GetString());
    }

    [Fact]
    public async Task TheDevServerRouteTakesItsHostWhileItIsSet()
    {
        await using var frontDoor = new FrontDoor(Platform());
        using var client = frontDoor.Client();

        HttpRequestMessage OnDevHost()
        {
            var request = new HttpRequestMessage(HttpMethod.Get, "/ttd/fake-app/api/v1/applicationmetadata");
            request.Headers.Host = "app-frontend.local.altinn.cloud:8000";
            return request;
        }

        using var set = await Put(client, "/localtest/api/routes/frontend-dev-server", _app.Origin);
        Assert.Equal(HttpStatusCode.OK, set.StatusCode);
        using var routed = await client.SendAsync(OnDevHost(), Ct);
        Assert.Equal(Metadata, await routed.Content.ReadAsStringAsync(Ct));
        Assert.Equal("app-frontend.local.altinn.cloud:8000", _app.Requests.Last().Host);

        using var removed = await client.DeleteAsync("/localtest/api/routes/frontend-dev-server", Ct);
        Assert.Equal(HttpStatusCode.NoContent, removed.StatusCode);
        using var fallsThrough = await client.SendAsync(OnDevHost(), Ct);
        Assert.Equal(HttpStatusCode.NotFound, fallsThrough.StatusCode);

        using var invalid = await Put(client, "/localtest/api/routes/frontend-dev-server", "http://127.0.0.1:8080/path");
        Assert.Equal(HttpStatusCode.BadRequest, invalid.StatusCode);
    }

    [Fact]
    public async Task TheRouteTableListsEachServicesAddress()
    {
        await using var frontDoor = new FrontDoor(Platform());
        using var client = frontDoor.Client();

        var table = await Body(await client.GetAsync("/localtest/api/routes", Ct));

        var platform = table.GetProperty("platform").EnumerateArray().ToArray();
        Assert.Equal(_platform.Origin, platform.Single(r => r.GetProperty("prefix").GetString() == "/storage").GetProperty("address").GetString());
        Assert.Equal(JsonValueKind.Null, platform.Single(r => r.GetProperty("prefix").GetString() == "/receipt").GetProperty("address").ValueKind);
        Assert.Equal("/graphql", platform.Single(r => r.GetProperty("service").GetString() == "dialogporten-graphql").GetProperty("rewrite").GetString());
        Assert.Equal("pdf3", platform.Single(r => r.GetProperty("host").GetString() == "pdf.local.altinn.cloud").GetProperty("service").GetString());
    }
}
