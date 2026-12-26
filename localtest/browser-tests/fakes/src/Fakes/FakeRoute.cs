using System.Text;
using System.Text.Json;
using System.Text.Json.Nodes;

namespace Localtest.Fakes;

/// <summary>
/// One declared route of a fake service: what a request must look like (<c>method</c>, <c>path</c>, <c>query</c>,
/// <c>headers</c>, <c>body</c>, <c>bodyContains</c>) and what the fake answers (<c>respond</c>), at most
/// <c>times</c> times. The JSON is the same in a test file's <c>fake</c> step and on the wire (fakes.schema.json),
/// except that a test's <c>respond.file</c> arrives here as <c>respond.base64</c>.
/// </summary>
public sealed class FakeRoute
{
    private int _remaining;

    private FakeRoute(JsonObject source)
    {
        Source = source;
    }

    /// <summary>The route as declared, returned by the state API.</summary>
    public JsonObject Source { get; }

    public string? Method { get; private init; }

    public string Path { get; private init; } = "/**";

    public IReadOnlyDictionary<string, string> Query { get; private init; } = new Dictionary<string, string>();

    public IReadOnlyDictionary<string, string> Headers { get; private init; } = new Dictionary<string, string>();

    public JsonNode? Body { get; private init; }

    public string? BodyContains { get; private init; }

    public int Status { get; private init; } = 200;

    public IReadOnlyDictionary<string, string> ResponseHeaders { get; private init; } = new Dictionary<string, string>();

    /// <summary>The response body and its default content type, if the route has one.</summary>
    public (byte[] Bytes, string ContentType)? ResponseBody { get; private init; }

    public int DelayMs { get; private init; }

    /// <summary>How many more times the route answers; <c>null</c> without a limit.</summary>
    public int? Remaining => Source["times"] is null ? null : Volatile.Read(ref _remaining);

    /// <summary>Reads a route, or says what is wrong with it.</summary>
    public static FakeRoute Parse(JsonNode? node, string where)
    {
        if (node is not JsonObject obj)
        {
            throw new FakeDeclarationException($"{where}: a route is an object.");
        }
        foreach (var (key, _) in obj)
        {
            if (key is not ("method" or "path" or "query" or "headers" or "body" or "bodyContains" or "respond" or "times" or "comment"))
            {
                throw new FakeDeclarationException($"{where}: unknown property '{key}'.");
            }
        }
        var respond = obj["respond"] as JsonObject ?? [];
        foreach (var (key, _) in respond)
        {
            if (key is not ("status" or "headers" or "json" or "text" or "base64" or "contentType" or "delayMs"))
            {
                throw new FakeDeclarationException($"{where}.respond: unknown property '{key}'.");
            }
        }
        string path = obj["path"]?.GetValue<string>() ?? "/**";
        if (!path.StartsWith('/'))
        {
            throw new FakeDeclarationException($"{where}: path must start with '/' ('{path}').");
        }
        (byte[], string)? body = null;
        int bodies = (respond["json"] is not null ? 1 : 0) + (respond["text"] is not null ? 1 : 0) + (respond["base64"] is not null ? 1 : 0);
        if (bodies > 1)
        {
            throw new FakeDeclarationException($"{where}.respond: at most one of json, text, base64.");
        }
        if (respond.ContainsKey("json"))
        {
            body = (Encoding.UTF8.GetBytes(respond["json"]?.ToJsonString() ?? "null"), "application/json");
        }
        else if (respond["text"] is { } text)
        {
            body = (Encoding.UTF8.GetBytes(text.GetValue<string>()), "text/plain; charset=utf-8");
        }
        else if (respond["base64"] is { } b64)
        {
            body = (Convert.FromBase64String(b64.GetValue<string>()), "application/octet-stream");
        }
        if (body is { } b && respond["contentType"]?.GetValue<string>() is { } contentType)
        {
            body = (b.Item1, contentType);
        }
        int? times = obj["times"]?.GetValue<int>();
        if (times is < 1)
        {
            throw new FakeDeclarationException($"{where}: times is at least 1.");
        }
        return new FakeRoute((JsonObject)obj.DeepClone())
        {
            Method = obj["method"]?.GetValue<string>().ToUpperInvariant(),
            Path = path,
            Query = Strings(obj["query"], $"{where}.query"),
            Headers = Strings(obj["headers"], $"{where}.headers"),
            Body = obj["body"]?.DeepClone(),
            BodyContains = obj["bodyContains"]?.GetValue<string>(),
            Status = respond["status"]?.GetValue<int>() ?? 200,
            ResponseHeaders = Strings(respond["headers"], $"{where}.respond.headers"),
            ResponseBody = body,
            DelayMs = respond["delayMs"]?.GetValue<int>() ?? 0,
            _remaining = times ?? 0,
        };
    }

    /// <summary>Whether <paramref name="request"/> matches, without using up a <c>times</c>.</summary>
    public bool Matches(RecordedRequest request)
    {
        if (Method is not null && Method != request.Method)
        {
            return false;
        }
        if (!PathMatches(Path, request.Path))
        {
            return false;
        }
        foreach (var (name, value) in Query)
        {
            if (!request.Query.TryGetValue(name, out var actual) || actual != value)
            {
                return false;
            }
        }
        foreach (var (name, value) in Headers)
        {
            if (!request.Headers.TryGetValue(name.ToLowerInvariant(), out var actual) || actual != value)
            {
                return false;
            }
        }
        if (BodyContains is not null && (request.BodyText is null || !request.BodyText.Contains(BodyContains, StringComparison.Ordinal)))
        {
            return false;
        }
        if (Body is not null && (request.BodyJson is null || !JsonSubset.Contains(request.BodyJson, Body)))
        {
            return false;
        }
        return true;
    }

    /// <summary>Uses up one answer; false when the route has answered <c>times</c> times already.</summary>
    public bool TryTake()
    {
        if (Source["times"] is null)
        {
            return true;
        }
        while (true)
        {
            int current = Volatile.Read(ref _remaining);
            if (current <= 0)
            {
                return false;
            }
            if (Interlocked.CompareExchange(ref _remaining, current - 1, current) == current)
            {
                return true;
            }
        }
    }

    /// <summary>
    /// <c>*</c> matches one path segment (or the rest of a segment), <c>**</c> as the last segment any rest, including
    /// none. Everything else is literal and compared, case-sensitive, with the request's path segments decoded (the
    /// request splits on its literal slashes first, so an encoded <c>%2F</c> stays inside its segment): a route's
    /// <c>/employers/Digdir AS</c> matches the request <c>/employers/Digdir%20AS</c>.
    /// </summary>
    public static bool PathMatches(string pattern, string path)
    {
        string[] p = pattern.TrimStart('/').Split('/');
        string[] s = path.TrimStart('/').Split('/').Select(Uri.UnescapeDataString).ToArray();
        for (int i = 0; i < p.Length; i++)
        {
            if (p[i] == "**" && i == p.Length - 1)
            {
                return true;
            }
            if (i >= s.Length || !SegmentMatches(p[i], s[i]))
            {
                return false;
            }
        }
        return p.Length == s.Length;
    }

    private static bool SegmentMatches(string pattern, string segment)
    {
        if (!pattern.Contains('*'))
        {
            return pattern == segment;
        }
        string[] parts = pattern.Split('*');
        if (!segment.StartsWith(parts[0], StringComparison.Ordinal) || !segment.EndsWith(parts[^1], StringComparison.Ordinal))
        {
            return false;
        }
        int at = parts[0].Length;
        for (int i = 1; i < parts.Length - 1; i++)
        {
            int found = segment.IndexOf(parts[i], at, StringComparison.Ordinal);
            if (found < 0)
            {
                return false;
            }
            at = found + parts[i].Length;
        }
        return at <= segment.Length - parts[^1].Length;
    }

    private static Dictionary<string, string> Strings(JsonNode? node, string where)
    {
        var result = new Dictionary<string, string>(StringComparer.Ordinal);
        if (node is null)
        {
            return result;
        }
        if (node is not JsonObject obj)
        {
            throw new FakeDeclarationException($"{where}: an object of strings.");
        }
        foreach (var (key, value) in obj)
        {
            result[key] = value is JsonValue v && v.TryGetValue<string>(out var s)
                ? s
                : throw new FakeDeclarationException($"{where}.{key}: a string.");
        }
        return result;
    }
}

/// <summary>A route or service declaration that cannot be used; the API answers 400 with the message.</summary>
public sealed class FakeDeclarationException(string message) : Exception(message);

/// <summary>
/// The subset comparison of JSON documents: every property of the expected object must be in the actual one with a
/// contained value; arrays must have the same length with each item contained; other values are equal.
/// </summary>
public static class JsonSubset
{
    public static bool Contains(JsonNode? actual, JsonNode? expected)
    {
        switch (expected)
        {
            case null:
                return actual is null;
            case JsonObject e:
                if (actual is not JsonObject a)
                {
                    return false;
                }
                foreach (var (key, value) in e)
                {
                    if (!a.TryGetPropertyValue(key, out var av) || !Contains(av, value))
                    {
                        return false;
                    }
                }
                return true;
            case JsonArray e:
                if (actual is not JsonArray arr || arr.Count != e.Count)
                {
                    return false;
                }
                for (int i = 0; i < e.Count; i++)
                {
                    if (!Contains(arr[i], e[i]))
                    {
                        return false;
                    }
                }
                return true;
            default:
                return actual is JsonValue && JsonNode.DeepEquals(actual, expected);
        }
    }
}
