using Localtest.Proxy;

namespace Localtest.Emulated;

/// <summary>
/// The platform proxy in minimal mode (task 71): the same route as in the default stack,
/// <c>/platform-proxy/{org}/{app}/{api}/…</c>, only for an app the front door has registered (the same 404 otherwise),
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
    /// Removes a registered app's base from the request's path; false (nothing changed) when the path names no
    /// registered app, which the caller answers with <see cref="PlatformProxyRoute.WriteNoApp"/>.
    /// </summary>
    public static bool TryRewrite(HttpContext context, AppRoutes apps)
    {
        var path = context.Request.Path.Value ?? "/";
        if (!PlatformProxyRoute.TryParse(path, out var org, out var app) || apps.Get(org, app) is null)
        {
            return false;
        }

        context.Request.Path = new PathString(path[PlatformProxyRoute.BaseOf(org, app).Length..]);
        return true;
    }
}
