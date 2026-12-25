namespace Altinn.App.Aspire;

/// <summary>Options of <see cref="AltinnAppExtensions.AddAltinnApp{TProject}" />.</summary>
public sealed class AltinnAppOptions
{
    /// <summary>
    /// Whether the app exports OpenTelemetry (<c>AppSettings__UseOpenTelemetry=true</c>), so its traces, metrics and
    /// logs reach the dashboard through the OTLP endpoint Aspire gives every project. Default true.
    /// </summary>
    public bool OpenTelemetry { get; set; } = true;

    /// <summary>
    /// Whether the app is provisioned on the platform (test users, metadata, texts, policy) every time it is ready.
    /// Default true; the <c>provision</c> command runs it on demand either way.
    /// </summary>
    public bool ProvisionWhenReady { get; set; } = true;

    /// <summary>
    /// The runtime version of the app's library, for an app whose files don't show its library version, such as the
    /// monorepo's test apps, which build the library from source: studioctl's <c>run --runtime-version N</c>. Null (the
    /// default) decides from the app's files alone, as <c>studioctl run</c> and a release in Designer do: runtime version
    /// 9 for an exact <c>Altinn.App</c> 9 reference, which gets a runtime directory the package writes, and no runtime
    /// version (v8), which gets an environment, for an app before it. A version the files show is checked against it,
    /// and an app it does not fit fails <c>AddAltinnApp</c> with studioctl's reason.
    /// </summary>
    public int? RuntimeVersion { get; set; }
}
