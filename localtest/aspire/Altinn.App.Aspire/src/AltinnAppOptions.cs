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
    /// The app's runtime version: 9 for a v9 app, which reads its platform values from a runtime directory the package
    /// writes (as <c>studioctl run</c> does), or 0 for an app without one (v8), which gets an environment. Null (the
    /// default) reads it from the project's <c>Altinn.App.Api</c> package reference: 9 for version 9, 0 otherwise. An
    /// app that builds the library from source, as the monorepo's test apps do, names it.
    /// </summary>
    public int? RuntimeVersion { get; set; }
}
