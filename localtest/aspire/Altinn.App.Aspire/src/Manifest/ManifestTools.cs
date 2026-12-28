namespace Altinn.App.Aspire.Manifest;

/// <summary>
/// The manifest's <c>tools</c>: images a runner uses on request, beside the stack. No group selects them and the
/// package never adds them as resources; the command that needs one pulls it on first use (studioctl's
/// <c>app test</c>). studioctl's <c>manifest.Tools</c> (<c>tools.go</c>), checked alike.
/// </summary>
internal sealed record ManifestTools
{
    /// <summary>The browser-test runner's image (<c>localtest/browser-tests</c> in the research repository).</summary>
    public ManifestToolImage BrowserTests { get; set; } = new();

    /// <summary>What is wrong with it, or <c>null</c>.</summary>
    internal string? Fault() =>
        (BrowserTests.Registry, BrowserTests.Tag) switch
        {
            var (registry, _) when registry.Trim().Length == 0 || registry.Contains(' ', StringComparison.Ordinal) =>
                $"tools.browserTests.registry \"{registry}\"",
            var (_, tag) when tag.Trim().Length == 0 || tag.Contains(' ', StringComparison.Ordinal) =>
                $"tools.browserTests.tag \"{tag}\"",
            _ => null,
        };
}

/// <summary>A tool's image: its repository and tag, pinned like the containers' (<c>bump-tag.sh</c> moves a sha- tag).</summary>
internal sealed record ManifestToolImage
{
    /// <summary>The image repository, with the registry host.</summary>
    public string Registry { get; set; } = "";

    /// <summary>The image tag (a digest may follow it).</summary>
    public string Tag { get; set; } = "";

    /// <summary>The image reference.</summary>
    public string Image => Registry + ":" + Tag;
}
