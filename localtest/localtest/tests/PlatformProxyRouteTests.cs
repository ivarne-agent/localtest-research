using System.Net;
using System.Text.Json;
using Localtest.Proxy;
using Microsoft.AspNetCore.Http;
using Microsoft.Extensions.DependencyInjection;

namespace Localtest.Tests;

/// <summary>
/// The platform proxy's route (task 71): a registered app's own base, the prefix removed, the identity set by the front
/// door and never the client's, a 404 for an app that is not registered, the default stack's 503 when the container is down.
/// </summary>
public sealed class PlatformProxyRouteTests
{
    private static CancellationToken Ct => TestContext.Current.CancellationToken;

    // Echoes the path and the l5d- headers the proxy got, one per line.
    private static Task<FakeServer> Proxy() => FakeServer.Start(context =>
    {
        var linkerd = context.Request.Headers
            .Where(h => h.Key.StartsWith("l5d-", StringComparison.OrdinalIgnoreCase))
            .OrderBy(h => h.Key, StringComparer.OrdinalIgnoreCase)
            .Select(h => $"{h.Key.ToLowerInvariant()}={h.Value}");
        return context.Response.WriteAsync(string.Join('\n', [context.Request.Path + context.Request.QueryString, .. linkerd]));
    });

    private static HttpRequestMessage Get(string path)
    {
        var request = new HttpRequestMessage(HttpMethod.Get, path);
        request.Headers.Host = "local.altinn.cloud:8000";
        return request;
    }

    private static void Register(FrontDoor door, string org, string app)
        => door.Services.GetRequiredService<AppRoutes>().Set(new AppRoute(org, app, "http://127.0.0.1:1", DateTimeOffset.UtcNow, null));

    [Fact]
    public async Task ARegisteredAppsCallGoesToTheProxyUnderTheApisPathWithTheAppsIdentity()
    {
        await using var proxy = await Proxy();
        await using var door = new FrontDoor(new Dictionary<string, string?> { [PlatformProxyRoute.Service] = proxy.Origin });
        Register(door, "ttd", "frontend-test");
        using var client = door.Client();

        using var request = Get("/platform-proxy/ttd/frontend-test/register/api/v1/parties/partylist?x=1");
        // What an app must not be able to do: name another app, or add a Linkerd header of its own.
        request.Headers.TryAddWithoutValidation("l5d-client-id", "ttd-other-app-deployment.default.serviceaccount.identity.linkerd.cluster.local");
        request.Headers.TryAddWithoutValidation("L5D-Dst-Override", "x");
        using var response = await client.SendAsync(request, Ct);

        Assert.Equal(HttpStatusCode.OK, response.StatusCode);
        Assert.Equal(
            "/register/api/v1/parties/partylist?x=1\n"
                + "l5d-client-id=ttd-frontend-test-deployment.default.serviceaccount.identity.linkerd.cluster.local",
            await response.Content.ReadAsStringAsync(Ct));
        Assert.Equal("local.altinn.cloud:8000", Assert.Single(proxy.Requests).Host);
    }

    [Theory]
    [InlineData("/platform-proxy/ttd/unknown-app/register/api/v1/x")]
    [InlineData("/platform-proxy/ttd/frontend-test")]
    [InlineData("/platform-proxy/ttd/frontend-test/")]
    [InlineData("/platform-proxy")]
    [InlineData("/platform-proxy/TTD/frontend-test/register/x")]
    public async Task APathThatNamesNoRegisteredAppIsA404(string path)
    {
        await using var proxy = await Proxy();
        await using var door = new FrontDoor(new Dictionary<string, string?> { [PlatformProxyRoute.Service] = proxy.Origin });
        Register(door, "ttd", "frontend-test");
        using var client = door.Client();

        using var response = await client.SendAsync(Get(path), Ct);

        Assert.Equal(HttpStatusCode.NotFound, response.StatusCode);
        Assert.Equal("application/problem+json", response.Content.Headers.ContentType?.MediaType);
        Assert.Empty(proxy.Requests);
    }

    [Fact]
    public async Task WithoutTheContainerTheRouteIsTheDefaultStacks503()
    {
        await using var door = new FrontDoor();
        Register(door, "ttd", "frontend-test");
        using var client = door.Client();

        using var response = await client.SendAsync(Get("/platform-proxy/ttd/frontend-test/profile/api/v1/users/1337"), Ct);

        Assert.Equal(HttpStatusCode.ServiceUnavailable, response.StatusCode);
        using var problem = JsonDocument.Parse(await response.Content.ReadAsStringAsync(Ct));
        Assert.Equal("platform-proxy", problem.RootElement.GetProperty("component").GetString());
        Assert.Equal(JsonValueKind.Null, problem.RootElement.GetProperty("group").ValueKind);
        Assert.Contains("part of the default stack", problem.RootElement.GetProperty("detail").GetString());
    }

    // The stack serves one service owner (Localtest:ServiceOwner, default ttd): a registered app of another org gets a
    // problem that names both and the command, never the proxy's bare 403; the stack's own org's app goes through.
    [Fact]
    public async Task AnAppOfAnotherOrgIsAProblemNamingBothAndTheCommand()
    {
        await using var proxy = await Proxy();
        await using var door = new FrontDoor(
            new Dictionary<string, string?> { [PlatformProxyRoute.Service] = proxy.Origin },
            settings: new Dictionary<string, string?> { ["Localtest:ServiceOwner"] = "digdir" });
        Register(door, "ttd", "frontend-test");
        Register(door, "digdir", "some-app");
        using var client = door.Client();

        using var refused = await client.SendAsync(Get("/platform-proxy/ttd/frontend-test/profile/api/v1/users/1337"), Ct);
        Assert.Equal(HttpStatusCode.Forbidden, refused.StatusCode);
        Assert.Equal("application/problem+json", refused.Content.Headers.ContentType?.MediaType);
        var detail = JsonDocument.Parse(await refused.Content.ReadAsStringAsync(Ct)).RootElement.GetProperty("detail").GetString();
        Assert.Contains("ttd/frontend-test is an app of ttd", detail);
        Assert.Contains("serves the service owner digdir", detail);
        Assert.Contains("studioctl env up -r localtest-v2 --service-owner ttd", detail);
        Assert.Contains("ServiceOwner = \"ttd\"", detail);

        using var served = await client.SendAsync(Get("/platform-proxy/digdir/some-app/profile/api/v1/users/1337"), Ct);
        Assert.Equal(HttpStatusCode.OK, served.StatusCode);
        Assert.Equal(
            "/profile/api/v1/users/1337\nl5d-client-id=digdir-some-app-deployment.default.serviceaccount.identity.linkerd.cluster.local",
            await served.Content.ReadAsStringAsync(Ct));
        Assert.Single(proxy.Requests);
        using var routes = JsonDocument.Parse(await client.GetStringAsync("/localtest/api/routes", Ct));
        Assert.Equal("digdir", routes.RootElement.GetProperty("serviceOwner").GetString());
    }

    [Fact]
    public async Task NoAppCanBeRegisteredUnderTheRoutesPrefix()
    {
        await using var door = new FrontDoor();
        using var client = door.Client();

        using var response = await client.PutAsync(
            "/localtest/api/apps/platform-proxy/x",
            new StringContent("""{"url":"http://127.0.0.1:1"}""", System.Text.Encoding.UTF8, "application/json"),
            Ct);

        Assert.Equal(HttpStatusCode.BadRequest, response.StatusCode);
    }

    [Theory]
    [InlineData("ttd", "frontend-test", "ttd-frontend-test-deployment")]
    [InlineData("ttd", "a23456789012345678901234567890", "ttd-a23456789012345678901234567890-deployment")]
    // A release of 53 characters, Helm's limit: the account is cut at 63.
    [InlineData("abcdefghijklmnopqrstuv", "a2345678901234567890123456789b", "abcdefghijklmnopqrstuv-a2345678901234567890123456789b-deploymen")]
    public void TheServiceAccountIsTheAppCharts(string org, string app, string account)
        => Assert.Equal(account, PlatformProxyRoute.ServiceAccount(org, app));
}
