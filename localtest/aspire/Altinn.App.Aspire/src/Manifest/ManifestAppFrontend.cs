using System.Text.RegularExpressions;

namespace Altinn.App.Aspire.Manifest;

/// <summary>
/// The manifest's <c>appFrontend</c>: the published app frontend the runners point an app at when the app serves none of
/// its own, an app on a runtime version whose files reference no Altinn.App package because it builds the library from
/// source. From v9 the frontend comes with the Altinn.App.Api package. studioctl's <c>manifest.AppFrontend</c>
/// (<c>appfrontend.go</c>), checked alike.
/// </summary>
internal sealed partial record ManifestAppFrontend
{
    /// <summary>
    /// Where the published versions are, without a trailing slash: Altinn Studio's app-dist, on the internet, the same
    /// address for the developer's browser and for pdf3's Chromium.
    /// </summary>
    public string Distribution { get; set; } = "";

    /// <summary>The published version the stack gives, such as <c>9.0.0-preview.20</c>.</summary>
    public string Version { get; set; } = "";

    /// <summary>The base the app's index page loads <c>altinn-app-frontend.js</c> and <c>.css</c> from.</summary>
    public string AssetBaseUrl => Distribution + "/" + Version;

    /// <summary>app-dist's rule for a version (Designer's <c>AppDistController.VersionPattern</c>).</summary>
    [GeneratedRegex(@"^[A-Za-z0-9_][A-Za-z0-9._-]{0,127}\z", RegexOptions.CultureInvariant)]
    private static partial Regex AppDistVersion();

    /// <summary>What is wrong with it, or <c>null</c>.</summary>
    internal string? Fault()
    {
        if (
            !Uri.TryCreate(Distribution, UriKind.Absolute, out var uri)
            || uri.Scheme is not ("https" or "http")
            || uri.UserInfo.Length > 0
            || uri.Query.Length > 0
            || uri.Fragment.Length > 0
            || Distribution.EndsWith('/')
        )
        {
            return $"appFrontend.distribution \"{Distribution}\" is not an absolute http(s) URL without a trailing slash";
        }
        return AppDistVersion().IsMatch(Version)
            ? null
            : $"appFrontend.version \"{Version}\" is not a version app-dist serves";
    }
}
