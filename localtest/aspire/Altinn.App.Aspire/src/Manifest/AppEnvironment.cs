namespace Altinn.App.Aspire.Manifest;

/// <summary>
/// v8 compatibility: the certificate an app-lib 8 app signs its platform access tokens with, as the runner finds it;
/// the v9 libraries sign none (altinn-studio#22656), the platform proxy adds them. app-lib 8 is on
/// Altinn.Common.AccessTokenClient 1.1.5, which appends <see cref="KeysFolder" /> and <see cref="FileName" /> to the
/// parent of the app's working directory; <see cref="FullPath" /> is for the clients that open it directly.
/// </summary>
/// <param name="FullPath">The certificate's path.</param>
/// <param name="KeysFolder">The certificate's directory as a path from the app root, with both slashes.</param>
/// <param name="FileName">The certificate's file name.</param>
internal sealed record AppCertificate(string FullPath, string KeysFolder, string FileName)
{
    /// <summary>
    /// The certificate of a process run, as studioctl computes it: a traversal from the app root (the parent of the
    /// project folder, the app's working directory) to the certificate directory, both with every symbolic link
    /// resolved, as the operating system gives the app its working directory.
    /// </summary>
    public static AppCertificate ForProcess(string appRoot, string certificateDirectory)
    {
        var directory = PhysicalPath(certificateDirectory);
        var relative = Path.GetRelativePath(PhysicalPath(appRoot), directory);
        return new AppCertificate(
            Path.Combine(directory, Topology.CertificateFileName),
            "/" + relative.Replace('\\', '/') + "/",
            Topology.CertificateFileName
        );
    }

    /// <summary>
    /// The full path with every symbolic link resolved, as Go's <c>filepath.EvalSymlinks</c> gives it; a path that does
    /// not exist stays as it is.
    /// </summary>
    internal static string PhysicalPath(string path)
    {
        var full = Path.GetFullPath(path);
        if (!Directory.Exists(full) && !File.Exists(full))
        {
            return full;
        }
        var root = Path.GetPathRoot(full) ?? "";
        var current = root;
        foreach (
            var segment in full[root.Length..].Split(Path.DirectorySeparatorChar, StringSplitOptions.RemoveEmptyEntries)
        )
        {
            var next = Path.Combine(current, segment);
            FileSystemInfo info = Directory.Exists(next) ? new DirectoryInfo(next) : new FileInfo(next);
            current = info.LinkTarget is null
                ? next
                : info.ResolveLinkTarget(returnFinalTarget: true)?.FullName ?? next;
        }
        return current == full ? full : PhysicalPath(current);
    }
}

/// <summary>
/// What the stack an app runs against adds to its configuration: the optional groups the app frontend's links depend
/// on. studioctl's <c>stackRun</c>.
/// </summary>
/// <param name="Arbeidsflate">Whether the stack runs the <c>arbeidsflate</c> group.</param>
/// <param name="AccessManagement">Whether the stack runs the <c>access-management</c> group.</param>
internal sealed record StackRun(bool Arbeidsflate, bool AccessManagement);

/// <summary>
/// The configuration an app runs with against the stack: a port of studioctl's <c>internal/cmd/app/env.go</c>, held to
/// the same golden file (<c>internal/cmd/app/testdata/app-environment.golden.json</c>). <see cref="Build" /> is the
/// environment of an app without a runtime version (the setup v8 apps have); a v9 app's values go into its runtime
/// directory (<see cref="PlatformValues" />, <see cref="AppRuntimeDirectory" />).
/// </summary>
internal static class AppEnvironment
{
    /// <summary>The variable naming the app's secrets directory.</summary>
    public const string SecretsDirectory = "RUNTIME_APP_SECRETS_DIR";

    /// <summary>The variable naming the Maskinporten client's file in it.</summary>
    public const string MaskinportenFileNameVariable = "RUNTIME_APP_SECRETS_MASKINPORTEN_FILENAME";

    /// <summary>The variable naming the app codes' file in it.</summary>
    public const string AppCodesFileNameVariable = "RUNTIME_APP_SECRETS_APPCODES_FILENAME";

    /// <summary>The Maskinporten client's file name.</summary>
    public const string MaskinportenFileName = "maskinporten-settings.json";

    /// <summary>The app codes' file name.</summary>
    public const string AppCodesFileName = "app-codes.json";

    /// <summary>The Kestrel endpoint variable, which the Aspire package sets from the allocated port.</summary>
    public const string KestrelUrl = "Kestrel__EndPoints__Http__Url";

    /// <summary>The OpenTelemetry endpoint variable, which Aspire sets to its dashboard.</summary>
    public const string OtlpEndpoint = "OTEL_EXPORTER_OTLP_ENDPOINT";

    /// <summary>
    /// The app-frontend asset base URL variable: the frontend dev server, or the manifest's published app frontend for a
    /// v9 app built from source (<see cref="AppFrontendOf" />).
    /// </summary>
    public const string AppFrontendAssetBaseUrl = "AppSettings__AppFrontendAssetBaseUrl";

    /// <summary>The variable that says studioctl (or the package) started the app.</summary>
    public const string AppRun = "STUDIOCTL_APP_RUN";

    /// <summary>The front door's route to the platform proxy: <c>/platform-proxy/{org}/{app}/{api}/…</c>.</summary>
    public const string PlatformProxyPath = "/platform-proxy/";

    /// <summary>Where apps read the shared code lists and texts from, in every environment.</summary>
    private const string Altinn3LibraryEndpoint =
        "https://studioprodsc.blob.core.windows.net/studioprodsharedcontentcontainer/";

    /// <summary>
    /// The environment of an app without a runtime version (v8), sorted: <paramref name="current" /> (the first value of
    /// a key wins, a malformed entry is skipped), the run's own variables (always set), and the platform's defaults at
    /// <paramref name="origin" /> (set unless <paramref name="current" /> has them). A value derived from an origin
    /// whose port Aspire allocates has a hole for the port. <paramref name="stack" /> is set when the app runs against
    /// the stack (always, for the package; studioctl's golden file also has runs against its localtest runtime); the
    /// app's platform APIs are then its route through the platform proxy (<see cref="PlatformApiBase" />), as a v9 app's.
    /// </summary>
    public static SortedDictionary<string, OriginValue> Build(
        IEnumerable<string> current,
        string kestrelUrl,
        PublicOrigin origin,
        OriginValue? appFrontendAssetBaseUrl,
        string secretsDirectory,
        string keysDirectory,
        string otlpEndpoint,
        AppCertificate? signing,
        StackRun? stack,
        AppId appId
    )
    {
        var values = Current(current);
        void DefaultText(string key, string value) => values.TryAdd(key, OriginValue.Literal(value));

        values[AppRun] = OriginValue.Literal("1");
        values[SecretsDirectory] = OriginValue.Literal(secretsDirectory);
        values[MaskinportenFileNameVariable] = OriginValue.Literal(MaskinportenFileName);
        values[AppCodesFileNameVariable] = OriginValue.Literal(AppCodesFileName);
        if (keysDirectory.Length > 0)
        {
            values["ALTINN_KEYS_DIRECTORY"] = OriginValue.Literal(keysDirectory);
        }
        DefaultText("ASPNETCORE_ENVIRONMENT", "Development");
        DefaultText(KestrelUrl, kestrelUrl);

        // v8 compatibility: app-lib 8 reads its Maskinporten client from AppSettings:RuntimeSecretsDirectory, not from
        // the three secrets variables above.
        DefaultText("AppSettings__RuntimeSecretsDirectory", secretsDirectory);
        // v8 compatibility: app-lib 8 reads that directory's app codes file only outside Development, so the payment
        // provider's callback code (the file's) is also given as ASPNETCORE_-prefixed variables, which rank below every
        // appsettings file: a code the app or the shell sets wins (AppSecrets.V8PaymentsCallbackDefaults).
        foreach (var (key, value) in AppSecrets.V8PaymentsCallbackDefaults())
        {
            DefaultText(key, value);
        }
        if (signing is not null)
        {
            // v8 compatibility: the certificate app-lib 8 signs its platform access tokens with.
            DefaultText("AccessTokenSettings__AccessTokenSigningCertificateFullPath", signing.FullPath);
            DefaultText("AccessTokenSettings__AccessTokenSigningKeysFolder", signing.KeysFolder);
            DefaultText("AccessTokenSettings__AccessTokenSigningCertificateFileName", signing.FileName);
        }
        AddPlatformDefaults(values, origin, appFrontendAssetBaseUrl, stack, PlatformApiBase(origin, stack, appId));
        foreach (var (key, value) in StackFakes(origin, stack))
        {
            values.TryAdd(key, value);
        }
        // Main's OTLP rule (altinn-studio#21524): the telemetry settings only with an endpoint, the shell's or the
        // receiver's (studioctl: the stack's OTLP receiver; the package: Aspire's dashboard, whose endpoint Aspire sets).
        // app-lib 8 sends gRPC by default, as a v9 app does by its contract, so no protocol is set.
        if (!(values.TryGetValue(OtlpEndpoint, out var endpoint) && endpoint.IsLiteral && endpoint.Text.Length > 0))
        {
            if (otlpEndpoint.Length == 0)
            {
                return values;
            }
            values[OtlpEndpoint] = OriginValue.Literal(otlpEndpoint);
        }
        DefaultText("OTEL_METRIC_EXPORT_INTERVAL", "15000");
        // v8 compatibility: app-lib 8 uses Application Insights unless UseOpenTelemetry is set, and prefers an
        // Application Insights connection string over OTLP unless UseOpenTelemetryCollector is; a v9 app reads neither.
        DefaultText("AppSettings__UseOpenTelemetry", "true");
        DefaultText("AppSettings__UseOpenTelemetryCollector", "true");
        return values;
    }

    /// <summary>
    /// The value of each key of runtime configuration a local run gives an app on a runtime version, by the name of the
    /// environment variable that sets it in the setup v8 apps have (studioctl's <c>localPlatformValues</c>): the
    /// platform's defaults, with the shell's values winning. While the stack runs the platform proxy, the app's platform
    /// APIs are its own route on the front door (<see cref="PlatformApiBase" />).
    /// </summary>
    public static SortedDictionary<string, OriginValue> PlatformValues(
        IEnumerable<string> current,
        PublicOrigin origin,
        OriginValue? appFrontendAssetBaseUrl,
        StackRun? stack,
        AppId appId
    )
    {
        var values = Current(current);
        AddPlatformDefaults(values, origin, appFrontendAssetBaseUrl, stack, PlatformApiBase(origin, stack, appId));
        return values;
    }

    /// <summary>
    /// The <c>AppSettings:AppFrontendAssetBaseUrl</c> a run on a runtime version gets, or null for none (studioctl's
    /// <c>appFrontendOf</c>); first wins: <paramref name="devFrontend" /> (the frontend dev server), the shell's variable
    /// in <paramref name="current" /> (which <see cref="PlatformValues" /> keeps), and against the stack the manifest's
    /// published app frontend (<see cref="LocaltestManifest.AppFrontend" />) for an app that serves none of its own. From
    /// v9 the frontend comes with the Altinn.App.Api package; an app that builds the library from source
    /// (<paramref name="libraryFromSource" />: the monorepo's test apps) has no <c>/{org}/{app}/altinn-app-frontend/</c>,
    /// so its page loads nothing, in the developer's browser and in pdf3, whose PDF then never gets ready. app-dist is on
    /// the internet, the same address for the browser and pdf3's Chromium, whatever the environment's name or ports. An
    /// app with the package keeps its bundled frontend. The runtime configuration ranks above the app's appsettings
    /// files, so a value there does not win over any of these.
    /// </summary>
    public static OriginValue? AppFrontendOf(
        IEnumerable<string> current,
        OriginValue? devFrontend,
        bool libraryFromSource,
        StackRun? stack
    )
    {
        if (devFrontend is not null)
        {
            return devFrontend;
        }
        if (
            stack is null
            || !libraryFromSource
            || Current(current).TryGetValue(AppFrontendAssetBaseUrl, out var shell) && shell.Text.Length > 0
        )
        {
            return null;
        }
        return OriginValue.Literal(LocaltestManifest.Default.AppFrontend.AssetBaseUrl);
    }

    /// <summary>
    /// Where an app calls the platform's APIs, v8 and v9 alike: through the platform proxy, at the app's own route,
    /// whenever it runs against the stack (the proxy is part of the stack, in full and minimal mode, one per service
    /// owner), and null (the platform itself) otherwise, which only studioctl's localtest runtime is. A v8 app still
    /// signs its own token; the proxy replaces it.
    /// </summary>
    public static OriginValue? PlatformApiBase(PublicOrigin origin, StackRun? stack, AppId appId) =>
        stack is not null ? origin.Url.Then(PlatformProxyPath + appId) : null;

    /// <summary>The variable naming an app's Nets Easy API base URL.</summary>
    public const string NetsBaseUrl = "NetsPaymentSettings__BaseUrl";

    /// <summary>The variable naming an app's Nets Easy secret key.</summary>
    public const string NetsSecretApiKey = "NetsPaymentSettings__SecretApiKey";

    /// <summary>
    /// The front door's Nets fake on the public origin. app-lib's client joins two of its three paths absolutely
    /// (<c>"/v1/payments"</c>), which drops this path; the front door answers those at the root as well.
    /// </summary>
    public const string NetsFakePath = "/localtest/api/nets/";

    /// <summary>
    /// The secret key the fake accepts (any non-empty key); it replaces the key in the app's own settings, so a real key
    /// never leaves the machine.
    /// </summary>
    public const string NetsPlaceholderKey = "localtest-nets-fake-key";

    /// <summary>
    /// What a run against the stack gives every app so that its third-party integrations reach the stack's fakes
    /// (studioctl's <c>stackFakes</c>): Nets Easy's base URL and a placeholder key, which some apps' own
    /// <c>appsettings.json</c> set to Nets' test or production API. An environment variable wins over every appsettings
    /// file, v8 and v9 alike, so an app on the stack cannot reach the real Nets through its own settings; set unless the
    /// shell (here: nothing) has them. Every app gets them, not only one with a payment task: the safety must not depend
    /// on finding the app's Nets settings, and for an app without payments the section only registers app-lib's Nets
    /// processor, which nothing selects. Empty without the stack (studioctl's localtest runtime, never the package's).
    /// </summary>
    public static IEnumerable<KeyValuePair<string, OriginValue>> StackFakes(PublicOrigin origin, StackRun? stack)
    {
        if (stack is null)
        {
            yield break;
        }
        yield return new(NetsBaseUrl, origin.Url.Then(NetsFakePath));
        yield return new(NetsSecretApiKey, OriginValue.Literal(NetsPlaceholderKey));
    }

    private static SortedDictionary<string, OriginValue> Current(IEnumerable<string> current)
    {
        var values = new SortedDictionary<string, OriginValue>(StringComparer.Ordinal);
        foreach (var entry in current)
        {
            var at = entry.IndexOf('=', StringComparison.Ordinal);
            if (at > 0)
            {
                values.TryAdd(entry[..at], OriginValue.Literal(entry[(at + 1)..]));
            }
        }
        return values;
    }

    /// <summary>
    /// The platform values every setup gets. <paramref name="apiBase" /> is where the app calls the platform's APIs,
    /// null for the platform itself; the browser's pages (sign-in, logout) are always the platform's own.
    /// </summary>
    private static void AddPlatformDefaults(
        SortedDictionary<string, OriginValue> values,
        PublicOrigin origin,
        OriginValue? appFrontendAssetBaseUrl,
        StackRun? stack,
        OriginValue? apiBase
    )
    {
        void Default(string key, OriginValue value) => values.TryAdd(key, value);
        void DefaultText(string key, string value) => values.TryAdd(key, OriginValue.Literal(value));

        var platform = origin.Url;
        var api = apiBase ?? platform;
        if (appFrontendAssetBaseUrl is not null)
        {
            values[AppFrontendAssetBaseUrl] = appFrontendAssetBaseUrl;
        }
        Default("AppSettings__OpenIdWellKnownEndpoint", platform.Then("/authentication/api/v1/openid/"));
        Default("GeneralSettings__ExternalAppBaseUrl", platform.Then("/{org}/{app}/"));
        DefaultText("GeneralSettings__HostName", origin.Host);
        foreach (
            var (key, component) in new[]
            {
                ("ApiStorageEndpoint", "storage"),
                ("ApiRegisterEndpoint", "register"),
                ("ApiProfileEndpoint", "profile"),
                ("ApiAuthenticationEndpoint", "authentication"),
                ("ApiAuthorizationEndpoint", "authorization"),
                ("ApiEventsEndpoint", "events"),
                ("ApiNotificationEndpoint", "notifications"),
                ("ApiCorrespondenceEndpoint", "correspondence"),
                ("ApiAccessManagementEndpoint", "accessmanagement"),
            }
        )
        {
            Default("PlatformSettings__" + key, api.Then($"/{component}/api/v1/"));
        }
        Default("PlatformSettings__ApiPdf2Endpoint", origin.SubdomainUrl(Topology.PdfSubdomain).Then("/pdf"));
        Default(
            "PlatformSettings__ApiWorkflowEngineEndpoint",
            origin.SubdomainUrl(Topology.WorkflowEngineSubdomain).Then("/api/v1/")
        );
        if (stack is not null)
        {
            // The app frontend's Arbeidsflate links; it shows a platform link only when one is configured. With the
            // arbeidsflate group the inbox, dialog, profile and parties links go into the local Arbeidsflate; without
            // it (minimal mode included) only the inbox link is set, to the front door's Home, so "back to inbox" keeps
            // a target.
            if (!stack.Arbeidsflate)
            {
                Default("PlatformFrontendSettings__ArbeidsflateInboxUrl", platform.Then("/"));
            }
            else
            {
                var arbeidsflateUrl = origin.SubdomainUrl(Topology.ArbeidsflateSubdomain);
                Default("PlatformFrontendSettings__ArbeidsflateInboxUrl", arbeidsflateUrl.Then("/"));
                Default("PlatformFrontendSettings__ArbeidsflateDialogUrl", arbeidsflateUrl.Then("/inbox/{dialogId}"));
                Default("PlatformFrontendSettings__ArbeidsflateProfileUrl", arbeidsflateUrl.Then("/profile"));
                Default("PlatformFrontendSettings__ArbeidsflatePartiesUrl", arbeidsflateUrl.Then("/profile/parties"));
            }
            // With the access-management group the party switch on the way to the inbox (the GUI's
            // reportee/changeandredirect) and the link to the GUI; without it both stay unset, so the inbox links go
            // without a party switch and the access management link shows as not configured.
            if (stack.AccessManagement)
            {
                var accessManagementUrl = origin
                    .SubdomainUrl(Topology.AccessManagementUiSubdomain)
                    .Then("/accessmanagement");
                Default(
                    "PlatformFrontendSettings__AccessManagementChangeAndRedirectUrl",
                    accessManagementUrl.Then("/api/v1/reportee/changeandredirect?partyId={partyId}&goTo={goTo}")
                );
                Default("PlatformFrontendSettings__AccessManagementUrl", accessManagementUrl.Then("/ui"));
            }
            // The app frontend's "Logg ut", shown only when configured: the platform's own logout, which signs the user
            // out and lands on the front door's Home (production Authentication, or minimal mode's emulation of it).
            Default("PlatformFrontendSettings__LogoutUrl", platform.Then("/authentication/api/v1/logout"));
        }
        // studioctl's defaults for whatever the above left unset (altinn-studio#21481): the inbox and logout links go
        // to the start page, since the frontend shows an unconfigured link as broken. They take effect only without
        // the stack, which is studioctl's localtest runtime, never the package's; the golden file has both.
        Default("PlatformFrontendSettings__ArbeidsflateInboxUrl", platform.Then("/"));
        Default("PlatformFrontendSettings__LogoutUrl", platform.Then("/"));
        // The values that are the same in every environment, as runtime version 9's common runtime configuration has
        // them. A v8 app has the same in its appsettings.json.
        DefaultText("PlatformSettings__Altinn3LibraryApiEndpoint", Altinn3LibraryEndpoint);
        DefaultText("AppSettings__RuntimeCookieName", "AltinnStudioRuntime");
        DefaultText("GeneralSettings__AltinnPartyCookieName", "AltinnPartyId");
        DefaultText("PlatformFrontendSettings__PostalCodesUrl", "https://altinncdn.no/postcodes/registry.json");
        DefaultText("PlatformFrontendSettings__AltinnLogoUrl", "https://altinncdn.no/img/Altinn-logo-blue.svg");
        DefaultText(
            "PlatformFrontendSettings__HelpCircleIllustrationUrl",
            "https://altinncdn.no/img/illustration-help-circle.svg"
        );
        // The page the app sends a user to when they must log in, with {goTo} for where to return.
        Default(
            "PlatformFrontendSettings__LoginUrl",
            platform.Then("/authentication/api/v1/authentication?goto={goTo}")
        );
    }
}
