using Localtest.Proxy;

namespace Localtest.Emulated;

/// <summary>
/// The platform proxy in minimal mode (task 71): the same route as in the default stack,
/// <c>/platform-proxy/{org}/{app}/{api}/…</c>, only for an app the front door has registered (the same 404 otherwise)
/// of the stack's service owner (the same 403 problem otherwise: nothing here checks a token, but both modes accept the
/// same apps),
/// with the prefix removed and the request answered as <c>/{api}/…</c> on the main host: by the emulated service, or
/// forwarded to a real one (Storage). The emulated services check no platform access token, so there is nothing to add,
/// and an app's platform base is <c>{origin}/platform-proxy/{org}/{app}/</c> in both modes. Unlike upstream's proxy
/// it does not refuse a path outside the platform's APIs (<c>internal/proxy/route.go</c>'s list): that answer is the
/// emulation's or the forwarder's for the path without the prefix.
/// </summary>
public static class PlatformProxyEmulation
{
    /// <summary>The service name: the default stack's container, emulated when it has the front door's address.</summary>
    public const string Service = PlatformProxyRoute.Service;

    /// <summary>
    /// Answers the route's refusals as the default stack does (a 404 for a path that names no registered app, the 403 for
    /// an app of another org than the stack's service owner, so both modes accept the same apps), or removes the
    /// registered app's base from the request's path and returns false for the pipeline to go on.
    /// </summary>
    public static async Task<bool> Refused(HttpContext context, AppRoutes apps, string serviceOwner)
    {
        var path = context.Request.Path.Value ?? "/";
        if (!PlatformProxyRoute.TryParse(path, out var org, out var app) || apps.Get(org, app) is null)
        {
            await PlatformProxyRoute.WriteNoApp(context, path);
            return true;
        }

        if (!PlatformProxyRoute.IsServiceOwners(org, serviceOwner))
        {
            await PlatformProxyRoute.WriteOtherServiceOwner(context, path, org, app, serviceOwner);
            return true;
        }

        context.Request.Path = new PathString(path[PlatformProxyRoute.BaseOf(org, app).Length..]);
        return false;
    }
}
