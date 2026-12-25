using System.Net;
using System.Text.Json;
using Localtest.Proxy;
using Microsoft.AspNetCore.Http;
using Microsoft.Extensions.DependencyInjection;

namespace Localtest.Tests.Emulation;

/// <summary>
/// The platform proxy's route in minimal mode (task 71): a registered app's <c>/platform-proxy/{org}/{app}/{api}/…</c>
/// is answered as <c>/{api}/…</c>, by the emulation or the forwarder, so an app's platform base is the same in both
/// modes; the same 404 as the default stack's for an app that is not registered.
/// </summary>
public sealed class PlatformProxyTests
{
    private static CancellationToken Ct => TestContext.Current.CancellationToken;

    private static void Register(MinimalFrontDoor door, string org, string app)
        => door.Services.GetRequiredService<AppRoutes>().Set(new AppRoute(org, app, "http://127.0.0.1:1", DateTimeOffset.UtcNow, null));

    [Fact]
    public async Task ARegisteredAppsCallIsAnsweredByTheEmulatedServiceWithoutThePrefix()
    {
        await using var door = new MinimalFrontDoor();
        Register(door, "ttd", "frontend-test");
        using var client = door.Client();

        using var response = await client.GetAsync("/platform-proxy/ttd/frontend-test/profile/api/v1/users/1337", Ct);

        Assert.Equal(HttpStatusCode.OK, response.StatusCode);
        Assert.Equal("profile", Assert.Single(response.Headers.GetValues(Localtest.Emulation.Header)));
        using var profile = JsonDocument.Parse(await response.Content.ReadAsStringAsync(Ct));
        Assert.Equal(1337, profile.RootElement.GetProperty("userId").GetInt32());
    }

    [Fact]
    public async Task ACallToARealServiceIsForwardedWithoutThePrefix()
    {
        await using var storage = await FakeServer.Start(context => context.Response.WriteAsync("storage"));
        await using var door = new MinimalFrontDoor(new Dictionary<string, string?> { ["storage"] = storage.Origin });
        Register(door, "ttd", "frontend-test");
        using var client = door.Client();

        using var response = await client.GetAsync("/platform-proxy/ttd/frontend-test/storage/api/v1/applications/ttd/frontend-test?x=1", Ct);

        Assert.Equal(HttpStatusCode.OK, response.StatusCode);
        Assert.Equal("GET /storage/api/v1/applications/ttd/frontend-test?x=1", Assert.Single(storage.Calls));
    }

    [Theory]
    [InlineData("/platform-proxy/ttd/unknown-app/profile/api/v1/users/1337")]
    [InlineData("/platform-proxy/ttd/frontend-test")]
    [InlineData("/platform-proxy/ttd/frontend-test/")]
    [InlineData("/platform-proxy")]
    [InlineData("/platform-proxy/TTD/frontend-test/profile/api/v1/users/1337")]
    public async Task APathThatNamesNoRegisteredAppIsA404(string path)
    {
        await using var door = new MinimalFrontDoor();
        Register(door, "ttd", "frontend-test");
        using var client = door.Client();

        using var response = await client.GetAsync(path, Ct);

        Assert.Equal(HttpStatusCode.NotFound, response.StatusCode);
        Assert.Equal("application/problem+json", response.Content.Headers.ContentType?.MediaType);
        Assert.Equal("No such app", JsonDocument.Parse(await response.Content.ReadAsStringAsync(Ct)).RootElement.GetProperty("title").GetString());
    }

    // Minimal mode accepts the same apps as the default stack: an app of another org than the service owner (default
    // ttd) gets the same 403 problem, though nothing checks a token here.
    [Fact]
    public async Task AnAppOfAnotherOrgIsTheSameProblemAsInTheDefaultStack()
    {
        await using var door = new MinimalFrontDoor();
        Register(door, "digdir", "some-app");
        using var client = door.Client();

        using var response = await client.GetAsync("/platform-proxy/digdir/some-app/profile/api/v1/users/1337", Ct);

        Assert.Equal(HttpStatusCode.Forbidden, response.StatusCode);
        var detail = JsonDocument.Parse(await response.Content.ReadAsStringAsync(Ct)).RootElement.GetProperty("detail").GetString();
        Assert.Contains("serves the service owner ttd", detail);
        Assert.Contains("--service-owner digdir", detail);
    }

    [Fact]
    public async Task TheRoutesApiReportsItEmulated()
    {
        await using var door = new MinimalFrontDoor();
        using var client = door.Client();

        using var routes = JsonDocument.Parse(await client.GetStringAsync("/localtest/api/routes", Ct));
        var proxy = routes.RootElement.GetProperty("platform").EnumerateArray().First(r => r.GetProperty("service").GetString() == PlatformProxyRoute.Service);
        Assert.Equal("emulated", proxy.GetProperty("address").GetString());
    }
}
