namespace Localtest.Proxy;

/// <summary>
/// The platform proxy's route (task 71): <c>/platform-proxy/{org}/{app}/{api}/…</c> goes to the <c>platform-proxy</c>
/// service as <c>/{api}/…</c>, with <c>l5d-client-id</c> naming the app. In a runtime cluster Linkerd sets that header
/// from the app pod's mTLS identity, its service account <c>&lt;org&gt;-&lt;app&gt;-deployment</c> in <c>default</c>,
/// and removes any value the app sent; the proxy (upstream's code) identifies the app from it, then signs a platform
/// access token that names the app. Locally the apps are processes on the host or containers that all reach the front
/// door through the host gateway, so the address is what tells them apart: each app gets its own base address, the
/// runners point an app's <c>PlatformSettings</c> endpoints at it, and the front door stands where Linkerd does: it
/// removes every <c>l5d-</c> header the client sent and sets <c>l5d-client-id</c> from the path, only for an app it has
/// registered. An app could still call another registered app's address; production has the same hole one step further
/// out (any pod in the apps' namespace can mount the certificate and sign for any app, upstream's
/// <c>identity</c> package says so), and locally every app is the developer's. In minimal mode, which has no proxy,
/// <c>PlatformProxyEmulation</c> answers the same route.
/// </summary>
public static class PlatformProxyRoute
{
    /// <summary>The route's path prefix on the main host.</summary>
    public const string Prefix = "/platform-proxy";

    /// <summary>The service the route forwards to, a container of the default stack.</summary>
    public const string Service = "platform-proxy";

    /// <summary>The header Linkerd's inbound proxy sets to the caller's identity (upstream's <c>identity.ClientIDHeader</c>).</summary>
    public const string ClientIdHeader = "l5d-client-id";

    /// <summary>Every header Linkerd owns starts with this; the proxy removes them before it forwards.</summary>
    public const string LinkerdHeaderPrefix = "l5d-";

    // The app chart's name, the suffix of the service account it gives each release, and where it cuts a name
    // (the proxy's localtest fake creates the same account: fakes/cmd/platform-proxy/kubernetes_localtest.go).
    private const string ChartName = "deployment";
    private const int MaxServiceAccountName = 63;
    private const string IdentitySuffix = ".default.serviceaccount.identity.linkerd.cluster.local";

    /// <summary>True for the prefix itself and every path below it.</summary>
    public static bool Matches(string path)
        => path.StartsWith(Prefix, StringComparison.Ordinal) && (path.Length == Prefix.Length || path[Prefix.Length] == '/');

    /// <summary>
    /// The app and the rest of the path in <c>/platform-proxy/{org}/{app}/{rest}</c>; false without an org, an app or a
    /// rest (the proxy forwards only below an API's segment).
    /// </summary>
    public static bool TryParse(string path, out string org, out string app)
    {
        org = app = string.Empty;
        var segments = path.Split('/', 5);
        // "/platform-proxy/ttd/app/register/x" → ["", "platform-proxy", "ttd", "app", "register/x"].
        if (segments.Length < 5 || segments[4].Length == 0 || !AppRoutes.Segment().IsMatch(segments[2]) || !AppRoutes.Segment().IsMatch(segments[3]))
        {
            return false;
        }

        org = segments[2];
        app = segments[3];
        return true;
    }

    /// <summary>The app's own base: <c>/platform-proxy/{org}/{app}</c>, which the forwarder removes.</summary>
    public static string BaseOf(string org, string app) => $"{Prefix}/{org}/{app}";

    /// <summary>The service account the app chart gives the release <c>{org}-{app}</c>: <c>{org}-{app}-deployment</c>, cut at 63.</summary>
    public static string ServiceAccount(string org, string app)
    {
        var name = $"{org}-{app}-{ChartName}";
        return name.Length > MaxServiceAccountName ? name[..MaxServiceAccountName] : name;
    }

    /// <summary>The Linkerd identity of the app's service account, the value of <c>l5d-client-id</c>.</summary>
    public static string ClientId(string org, string app) => ServiceAccount(org, app) + IdentitySuffix;

    /// <summary>The route for a registered app: the prefix and the app removed, the identity set.</summary>
    public static Route For(string org, string app)
        => Route.Platform(Service, new PathRewrite(BaseOf(org, app), string.Empty)) with { ClientId = ClientId(org, app) };

    /// <summary>
    /// The 403 for a registered app of another org than the stack's service owner: the proxy would refuse it with a bare
    /// 403 (upstream's <c>identity</c> identifies only its service owner's apps), so the front door says why, as the
    /// runners do before an app starts (the owner, 2026-12-26: "Go with one configurable org per stack, default ttd").
    /// </summary>
    public static Task WriteOtherServiceOwner(HttpContext context, string path, string org, string app, string serviceOwner)
    {
        context.Response.StatusCode = StatusCodes.Status403Forbidden;
        context.Response.Headers.CacheControl = "no-store";
        var code = org.ToLowerInvariant();
        return context.Response.WriteAsJsonAsync(
            new PlatformProxyProblem(
                "about:blank",
                "App of another service owner",
                StatusCodes.Status403Forbidden,
                $"{org}/{app} is an app of {org}, and this stack serves the service owner {serviceOwner}. A stack serves one service owner, "
                    + $"as a runtime cluster does: its platform proxy signs for that owner's apps only. Start the stack for {code} with: "
                    + $"studioctl env up -r localtest-v2 --service-owner {code}, or in an Aspire AppHost with ServiceOwner = \"{code}\" in AddAltinnLocaltest's options.",
                path),
            LocaltestJsonContext.Default.PlatformProxyProblem,
            contentType: "application/problem+json");
    }

    /// <summary>Whether the registered app's org is the stack's service owner (codes are lower case; the route's org is compared ignoring case).</summary>
    public static bool IsServiceOwners(string org, string serviceOwner)
        => string.Equals(org, serviceOwner, StringComparison.OrdinalIgnoreCase);

    /// <summary>The 404 for a path that names no registered app.</summary>
    public static Task WriteNoApp(HttpContext context, string path)
    {
        context.Response.StatusCode = StatusCodes.Status404NotFound;
        context.Response.Headers.CacheControl = "no-store";
        return context.Response.WriteAsJsonAsync(
            new PlatformProxyProblem(
                "about:blank",
                "No such app",
                StatusCodes.Status404NotFound,
                $"{path} names no app the front door has registered. The platform proxy's route is each registered app's own base, "
                    + $"{Prefix}/{{org}}/{{app}}/{{api}}/…, which the runners give an app in its PlatformSettings endpoints; start the app with studioctl run or an Aspire AppHost.",
                path),
            LocaltestJsonContext.Default.PlatformProxyProblem,
            contentType: "application/problem+json");
    }
}

/// <summary>An RFC 9457 problem of the platform proxy's route.</summary>
public sealed record PlatformProxyProblem(string Type, string Title, int Status, string Detail, string Instance);
