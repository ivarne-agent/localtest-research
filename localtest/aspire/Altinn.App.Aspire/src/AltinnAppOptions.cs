namespace Altinn.App.Aspire;

/// <summary>Options of <see cref="AltinnAppExtensions.AddAltinnApp" />.</summary>
public sealed class AltinnAppOptions
{
    /// <summary>
    /// Whether the app exports OpenTelemetry (<c>AppSettings__UseOpenTelemetry=true</c>), so its traces, metrics and
    /// logs reach the dashboard through the OTLP endpoint Aspire gives every project. Default true.
    /// </summary>
    public bool OpenTelemetry { get; set; } = true;

    /// <summary>
    /// Whether the package provisions the app on the platform (test users, metadata, texts, policy) every time it starts,
    /// and holds its health until then. Default true: once the app's health path answers, its <c>_provisioning</c>
    /// health check runs the provisioning, so the app turns healthy (green in the dashboard), <c>WaitFor(app)</c> and
    /// <c>WaitForResourceHealthyAsync</c> release only when it is provisioned; a platform failure keeps it unhealthy
    /// and the next check tries again; a rejection stops it. False: the package never provisions by itself, the app is
    /// healthy when its health path answers, and the <c>provision</c> command (available either way) provisions it.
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
