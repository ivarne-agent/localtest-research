using Altinn.Studio.Common;
using Altinn.Studio.Common.Domain.App;
using Altinn.Studio.StudioctlServer.Studioctl;

namespace Altinn.App.Aspire;

/// <summary>
/// The setup an app gets, decided as <c>studioctl run</c> decides it: studioctl-server's <see cref="LocalRunRules" />,
/// compiled into the package from studioctl's tree, with the app model Designer decides a release with and the
/// contract's runtime versions. The developer's <see cref="AltinnAppOptions.RuntimeVersion" /> is studioctl's
/// <c>--runtime-version</c>. The package reads the app's files as studioctl reads an app outside a git repository: every
/// file the model needs, without asking git what it ignores.
/// </summary>
internal static class AppRuntimeVersion
{
    /// <summary>The runtime version of an app without one (v8), as the rest of the package compares it.</summary>
    public const int None = 0;

    /// <summary>The package's words for what studioctl calls itself and its <c>--runtime-version</c> flag.</summary>
    public static readonly LocalRunWording Wording = new(
        "Altinn.App.Aspire",
        "AltinnAppOptions.RuntimeVersion",
        n => $"AltinnAppOptions.RuntimeVersion = {n}"
    );

    private static readonly Lazy<AppContract> _contract = new(() =>
        AppContractResources.Read(typeof(AppRuntimeVersion).Assembly)
    );

    /// <summary>Decides for the app in <paramref name="appRoot" />, the folder with <c>App/</c> in it.</summary>
    /// <param name="appRoot">The folder with <c>App/</c> in it.</param>
    /// <param name="declared">The runtime version the developer names, or <c>null</c>.</param>
    public static LocalRunDecision Decide(string appRoot, int? declared) =>
        LocalRunRules.Decide(
            LocalRunRules.Read(appRoot, _ => false),
            _contract.Value,
            LocalRunRules.OwnerOf(appRoot),
            declared,
            Wording
        );

    /// <summary>
    /// The runtime version the app runs on, or <see cref="None" /> for an app without one (v8).
    /// </summary>
    /// <exception cref="InvalidOperationException">The decision refuses the app, with studioctl's reason.</exception>
    public static int Of(LocalRunDecision decision, string name) =>
        decision switch
        {
            LocalRunDecision.OnRuntimeVersion on => on.RuntimeVersion,
            LocalRunDecision.WithoutRuntimeVersion => None,
            LocalRunDecision.Refused refused => throw new InvalidOperationException(
                $"AddAltinnApp(\"{name}\"): Altinn.App.Aspire can't tell which setup the app gets: "
                    + Describe(refused.Release)
            ),
            _ => throw new InvalidOperationException("The runtime version is decided or refused."),
        };

    /// <summary>
    /// Whether the app runs on a runtime version with the library built from source: its files reference no Altinn.App
    /// package, so it serves no app frontend of its own (studioctl's <c>LocalSetup.LibraryFromSource</c>).
    /// </summary>
    public static bool LibraryFromSource(LocalRunDecision decision) =>
        decision is LocalRunDecision.OnRuntimeVersion { LibraryPackage: false };

    /// <summary>What would refuse a release of the app, which studioctl warns about, or <c>null</c>.</summary>
    public static ReleaseRefusal? ReleaseOf(LocalRunDecision decision) =>
        decision switch
        {
            LocalRunDecision.OnRuntimeVersion on => on.Release,
            LocalRunDecision.WithoutRuntimeVersion without => without.Release,
            _ => null,
        };

    /// <summary>A refusal as studioctl prints it: the reason, then each detail on a line of its own.</summary>
    public static string Describe(ReleaseRefusal refusal) =>
        string.Join("\n", [refusal.Reason, .. refusal.Details.Select(detail => "  - " + detail)]);
}
