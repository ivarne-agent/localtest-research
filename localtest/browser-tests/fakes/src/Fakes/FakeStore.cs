using System.Buffers.Text;
using System.Collections.Concurrent;
using System.Text;
using System.Text.Json;
using System.Text.Json.Nodes;

namespace Localtest.Fakes;

/// <summary>A request an app made to a fake service, as the state API returns it.</summary>
public sealed class RecordedRequest
{
    public required string Service { get; init; }

    public required string Method { get; init; }

    /// <summary>The path below the service's root, as sent (percent-encoded), starting with '/'.</summary>
    public required string Path { get; init; }

    public required IReadOnlyDictionary<string, string> Query { get; init; }

    /// <summary>Header names in lower case; several values joined by ", ".</summary>
    public required IReadOnlyDictionary<string, string> Headers { get; init; }

    public string? BodyText { get; init; }

    public JsonNode? BodyJson { get; init; }

    public byte[]? BodyBytes { get; init; }

    public DateTimeOffset At { get; init; } = DateTimeOffset.UtcNow;

    /// <summary>The index of the route that answered, in the service's routes; <c>null</c> when none matched.</summary>
    public int? Route { get; set; }

    public int Status { get; set; }

    /// <summary>
    /// The JSON the state API returns: the request, the claims of a bearer JWT (unverified: a test asserts on what the
    /// app sent, such as a Maskinporten token's <c>scope</c>), and which route answered.
    /// </summary>
    public JsonObject ToJson()
    {
        var headers = new JsonObject();
        foreach (var (k, v) in Headers.OrderBy(h => h.Key, StringComparer.Ordinal))
        {
            headers[k] = v;
        }
        var query = new JsonObject();
        foreach (var (k, v) in Query.OrderBy(h => h.Key, StringComparer.Ordinal))
        {
            query[k] = v;
        }
        var json = new JsonObject
        {
            ["at"] = At.ToString("O"),
            ["service"] = Service,
            ["method"] = Method,
            ["path"] = Path,
            ["query"] = query,
            ["headers"] = headers,
            ["matched"] = Route is not null,
            ["route"] = Route,
            ["status"] = Status,
        };
        if (BodyJson is not null)
        {
            json["body"] = BodyJson.DeepClone();
        }
        else if (BodyText is not null)
        {
            json["bodyText"] = BodyText;
        }
        else if (BodyBytes is { Length: > 0 })
        {
            json["bodyBase64"] = Convert.ToBase64String(BodyBytes);
        }
        if (BearerClaims() is { } claims)
        {
            json["tokenClaims"] = claims;
        }
        return json;
    }

    private JsonNode? BearerClaims()
    {
        if (!Headers.TryGetValue("authorization", out var auth) || !auth.StartsWith("Bearer ", StringComparison.OrdinalIgnoreCase))
        {
            return null;
        }
        var parts = auth[7..].Trim().Split('.');
        if (parts.Length != 3 || !Base64Url.IsValid(parts[1]))
        {
            return null;
        }
        try
        {
            return JsonNode.Parse(Base64Url.DecodeFromChars(parts[1]));
        }
        catch (JsonException)
        {
            return null;
        }
    }
}

/// <summary>
/// The fakes of every app, in memory: per app (<c>org/app</c>) the routes of each service and the requests the app
/// made. Nothing persists; a test resets its app's fakes when it starts.
/// </summary>
public sealed class FakeStore
{
    /// <summary>The largest request body kept, so a runaway upload cannot fill the memory.</summary>
    public const int MaxBody = 1024 * 1024;

    /// <summary>The most requests kept per app; older ones are dropped first.</summary>
    public const int MaxRequests = 1000;

    private readonly ConcurrentDictionary<string, AppFakes> _apps = new(StringComparer.Ordinal);

    public AppFakes For(string org, string app) => _apps.GetOrAdd($"{org}/{app}", _ => new AppFakes());

    public void Reset(string org, string app) => _apps.TryRemove($"{org}/{app}", out _);

    public sealed class AppFakes
    {
        private readonly Lock _lock = new();
        private readonly Dictionary<string, List<FakeRoute>> _services = new(StringComparer.Ordinal);
        private readonly LinkedList<RecordedRequest> _requests = new();

        /// <summary>Replaces the routes of <paramref name="service"/>; the recorded requests stay.</summary>
        public void SetRoutes(string service, List<FakeRoute> routes)
        {
            lock (_lock)
            {
                _services[service] = routes;
            }
        }

        /// <summary>Records <paramref name="request"/> and finds the first matching route with answers left.</summary>
        public FakeRoute? Answer(RecordedRequest request)
        {
            lock (_lock)
            {
                _requests.AddLast(request);
                while (_requests.Count > MaxRequests)
                {
                    _requests.RemoveFirst();
                }
                if (!_services.TryGetValue(request.Service, out var routes))
                {
                    return null;
                }
                for (int i = 0; i < routes.Count; i++)
                {
                    if (routes[i].Matches(request) && routes[i].TryTake())
                    {
                        request.Route = i;
                        return routes[i];
                    }
                }
                return null;
            }
        }

        public JsonObject State()
        {
            lock (_lock)
            {
                var services = new JsonObject();
                foreach (var (name, routes) in _services.OrderBy(s => s.Key, StringComparer.Ordinal))
                {
                    var list = new JsonArray();
                    foreach (var route in routes)
                    {
                        var r = (JsonObject)route.Source.DeepClone();
                        if (route.Remaining is { } remaining)
                        {
                            r["remaining"] = remaining;
                        }
                        list.Add((JsonNode)r);
                    }
                    services[name] = new JsonObject { ["routes"] = list };
                }
                return new JsonObject { ["services"] = services, ["requests"] = Requests() };
            }
        }

        public JsonArray Requests()
        {
            lock (_lock)
            {
                var list = new JsonArray();
                foreach (var r in _requests)
                {
                    list.Add((JsonNode)r.ToJson());
                }
                return list;
            }
        }

        public string DescribeRoutes(string service)
        {
            lock (_lock)
            {
                if (!_services.TryGetValue(service, out var routes) || routes.Count == 0)
                {
                    return "none: no fake step declared this service";
                }
                var sb = new StringBuilder();
                foreach (var r in routes)
                {
                    sb.Append(sb.Length > 0 ? "; " : string.Empty)
                        .Append(r.Method ?? "any").Append(' ').Append(r.Path)
                        .Append(r.Remaining is 0 ? " (used up)" : string.Empty);
                }
                return sb.ToString();
            }
        }
    }
}
