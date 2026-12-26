using System.Diagnostics;
using System.Text.Json;

/// <summary>
/// <para>A .NET startup hook: with <c>DOTNET_STARTUP_HOOKS=&lt;path&gt;/Localtest.Fakes.Redirect.dll</c> and
/// <c>LOCALTEST_FAKES_REDIRECTS</c>, a JSON object of URL prefix to URL prefix
/// (<c>{"https://registry.example.com/": "http://local.altinn.cloud:8000/localtest/fakes/ttd/app/registry/"}</c>), every
/// request of every <c>HttpClient</c> in the process whose URL starts with a prefix is sent to the replacement
/// instead: a factory client, a typed client with a hard-coded base address, <c>new HttpClient()</c>, a third-party
/// package's client alike. The replacement is plain http on the stack's origin, so no certificate is involved and
/// none is trusted or skipped.</para>
/// <para>How: System.Net.Http's diagnostic listener raises <c>System.Net.Http.HttpRequestOut.Start</c> with the
/// request before the connection is chosen; the hook rewrites <c>RequestUri</c> there. The same mechanism
/// OpenTelemetry's automatic instrumentation loads with. A prototype for the localtest stack: the runner sets both
/// variables for the app process only. Without <c>LOCALTEST_FAKES_REDIRECTS</c> it does nothing; with the hook's
/// file missing, the .NET host refuses to start the app, so a copied variable cannot silently redirect anywhere.</para>
/// </summary>
internal static class StartupHook
{
    public const string Variable = "LOCALTEST_FAKES_REDIRECTS";

    public static void Initialize()
    {
        string? json = Environment.GetEnvironmentVariable(Variable);
        if (string.IsNullOrWhiteSpace(json))
        {
            return;
        }
        var redirects = JsonSerializer.Deserialize<Dictionary<string, string>>(json, JsonOptions.Default)
            ?? throw new InvalidOperationException($"{Variable} is not a JSON object of URL prefixes.");
        var rules = redirects
            .Select(r => (From: r.Key, To: new Uri(r.Value, UriKind.Absolute)))
            .OrderByDescending(r => r.From.Length)
            .ToArray();
        Console.Error.WriteLine($"localtest fakes: redirecting {string.Join(", ", rules.Select(r => $"{r.From} -> {r.To}"))}");
        DiagnosticListener.AllListeners.Subscribe(new ListenerObserver(rules));
    }

    private static class JsonOptions
    {
        public static readonly JsonSerializerOptions Default = new();
    }

    private sealed class ListenerObserver((string From, Uri To)[] rules) : IObserver<DiagnosticListener>
    {
        public void OnNext(DiagnosticListener listener)
        {
            if (listener.Name == "HttpHandlerDiagnosticListener")
            {
                listener.Subscribe(new RequestObserver(rules), name => name == "System.Net.Http.HttpRequestOut" || name == "System.Net.Http.HttpRequestOut.Start");
            }
        }

        public void OnError(Exception error) { }

        public void OnCompleted() { }
    }

    private sealed class RequestObserver((string From, Uri To)[] rules) : IObserver<KeyValuePair<string, object?>>
    {
        public void OnNext(KeyValuePair<string, object?> e)
        {
            if (e.Key != "System.Net.Http.HttpRequestOut.Start" || e.Value is null)
            {
                return;
            }
            if (e.Value.GetType().GetProperty("Request")?.GetValue(e.Value) is not HttpRequestMessage { RequestUri: { } uri } request)
            {
                return;
            }
            string url = uri.AbsoluteUri;
            foreach (var (from, to) in rules)
            {
                if (url.StartsWith(from, StringComparison.OrdinalIgnoreCase))
                {
                    request.RequestUri = new Uri(to, url[from.Length..]);
                    request.Headers.Host = null;
                    request.Headers.TryAddWithoutValidation("X-Localtest-Original-Url", url);
                    return;
                }
            }
        }

        public void OnError(Exception error) { }

        public void OnCompleted() { }
    }
}
