using System.Text;
using System.Text.Json;
using System.Text.Json.Nodes;
using Microsoft.AspNetCore.Builder;
using Microsoft.AspNetCore.Http;
using Microsoft.AspNetCore.Http.Features;
using Microsoft.AspNetCore.Routing;
using Microsoft.Extensions.DependencyInjection;
using Microsoft.Extensions.Logging;

namespace Localtest.Fakes;

/// <summary>
/// <para>Programmable fakes of the third-party services an app's own code calls (a registry, the service owner's
/// receiving system, an AI API), for browser tests: the app's configured base URL for a service points at
/// <c>{origin}/localtest/fakes/{org}/{app}/{service}/</c>, a test declares what each request gets, and asserts on
/// the requests the app made. Written to be mounted in the front door (<c>MapLocaltestFakes</c>); the standalone host
/// beside it serves the same for the prototype.</para>
/// <list type="bullet">
/// <item><c>ANY localtest/fakes/{org}/{app}/{service}/{**path}</c>: the fake. The first route of the service that
/// matches and has answers left answers; with none, 501 with a problem naming the request and the declared routes.
/// Every request is recorded, matched or not.</item>
/// <item><c>PUT localtest/api/fakes/{org}/{app}/services/{service}</c> <c>{"routes": [...]}</c>: replaces the
/// service's routes (the recorded requests stay).</item>
/// <item><c>GET localtest/api/fakes/{org}/{app}</c>: the routes (with <c>remaining</c> answers) and the requests;
/// <c>GET …/requests</c> the requests only.</item>
/// <item><c>DELETE localtest/api/fakes/{org}/{app}</c>: forgets the app's routes and requests (a test's start).</item>
/// </list>
/// <para>Local only and anonymous, like the front door's other test endpoints. Nothing persists.</para>
/// </summary>
public static class FakesEndpoints
{
    public const string FakePrefix = "/localtest/fakes";
    public const string ApiPrefix = "/localtest/api/fakes";

    public static IServiceCollection AddLocaltestFakes(this IServiceCollection services) =>
        services.AddSingleton<FakeStore>();

    public static IEndpointRouteBuilder MapLocaltestFakes(this IEndpointRouteBuilder endpoints)
    {
        endpoints.Map(FakePrefix + "/{org}/{app}/{service}/{**path}", Fake);
        endpoints.Map(FakePrefix + "/{org}/{app}/{service}", Fake);

        var api = endpoints.MapGroup(ApiPrefix + "/{org}/{app}");
        api.MapGet("", (string org, string app, FakeStore store) => Json(store.For(org, app).State()));
        api.MapGet("/requests", (string org, string app, FakeStore store) => Json(store.For(org, app).Requests()));
        api.MapDelete("", (string org, string app, FakeStore store) =>
        {
            store.Reset(org, app);
            return Results.NoContent();
        });
        api.MapPut("/services/{service}", async (string org, string app, string service, HttpRequest request, FakeStore store) =>
        {
            JsonNode? body;
            try
            {
                body = await JsonNode.ParseAsync(request.Body, cancellationToken: request.HttpContext.RequestAborted);
            }
            catch (JsonException e)
            {
                return Problem(400, "Not JSON", e.Message);
            }
            if (body?["routes"] is not JsonArray routes)
            {
                return Problem(400, "No routes", "Expected {\"routes\": [...]}.");
            }
            var parsed = new List<FakeRoute>();
            try
            {
                for (int i = 0; i < routes.Count; i++)
                {
                    parsed.Add(FakeRoute.Parse(routes[i], $"{service}.routes[{i}]"));
                }
            }
            catch (Exception e) when (e is FakeDeclarationException or InvalidOperationException or FormatException)
            {
                return Problem(400, "Invalid route", e.Message);
            }
            store.For(org, app).SetRoutes(service, parsed);
            return Results.NoContent();
        });
        return endpoints;
    }

    private static async Task<IResult> Fake(HttpContext context, string org, string app, string service, FakeStore store, ILoggerFactory loggers)
    {
        var request = context.Request;
        string rawPath = RawPathBelow(context, $"{FakePrefix}/{org}/{app}/{service}");
        byte[] body = await ReadBody(request);
        string contentType = request.ContentType ?? string.Empty;
        string? text = null;
        JsonNode? json = null;
        if (body.Length > 0 && (contentType.Contains("json", StringComparison.OrdinalIgnoreCase) || contentType.StartsWith("text/", StringComparison.OrdinalIgnoreCase)
            || contentType.Contains("xml", StringComparison.OrdinalIgnoreCase) || contentType.Contains("x-www-form-urlencoded", StringComparison.OrdinalIgnoreCase)))
        {
            text = Encoding.UTF8.GetString(body);
            if (contentType.Contains("json", StringComparison.OrdinalIgnoreCase))
            {
                try
                {
                    json = JsonNode.Parse(text);
                }
                catch (JsonException)
                {
                    json = null;
                }
            }
        }
        var recorded = new RecordedRequest
        {
            Service = service,
            Method = request.Method.ToUpperInvariant(),
            Path = rawPath,
            Query = request.Query.ToDictionary(q => q.Key, q => q.Value.ToString(), StringComparer.Ordinal),
            Headers = request.Headers.ToDictionary(h => h.Key.ToLowerInvariant(), h => h.Value.ToString(), StringComparer.Ordinal),
            BodyText = text,
            BodyJson = json,
            BodyBytes = text is null ? body : null,
        };
        var fakes = store.For(org, app);
        var route = fakes.Answer(recorded);
        var logger = loggers.CreateLogger("Localtest.Fakes");
        if (route is null)
        {
            recorded.Status = 501;
            logger.LogWarning("Fake {Org}/{App}/{Service}: no route for {Method} {Path}", org, app, service, recorded.Method, rawPath);
            return Problem(501, "No fake route matches",
                $"{recorded.Method} {rawPath} to the fake service '{service}' of {org}/{app} matched no declared route. Declared: {fakes.DescribeRoutes(service)}.");
        }
        recorded.Status = route.Status;
        if (route.DelayMs > 0)
        {
            await Task.Delay(route.DelayMs, context.RequestAborted);
        }
        var response = context.Response;
        response.StatusCode = route.Status;
        foreach (var (name, value) in route.ResponseHeaders)
        {
            response.Headers[name] = value;
        }
        if (route.ResponseBody is { } b)
        {
            if (!route.ResponseHeaders.Keys.Any(k => k.Equals("content-type", StringComparison.OrdinalIgnoreCase)))
            {
                response.ContentType = b.ContentType;
            }
            await response.Body.WriteAsync(b.Bytes, context.RequestAborted);
        }
        return Results.Empty;
    }

    /// <summary>The request's path below <paramref name="prefix"/> as the client sent it, percent-encoding kept.</summary>
    private static string RawPathBelow(HttpContext context, string prefix)
    {
        string raw = context.Features.Get<IHttpRequestFeature>()?.RawTarget ?? string.Empty;
        if (Uri.TryCreate(raw, UriKind.Absolute, out var absolute) && raw.Contains("://", StringComparison.Ordinal))
        {
            raw = absolute.AbsolutePath; // a proxy-style request target (and the test server's)
        }
        int q = raw.IndexOf('?');
        if (q >= 0)
        {
            raw = raw[..q];
        }
        if (!raw.StartsWith(prefix + "/", StringComparison.OrdinalIgnoreCase) && !raw.Equals(prefix, StringComparison.OrdinalIgnoreCase))
        {
            raw = context.Request.Path.ToString(); // PathString's own escaping, when the raw target is not available
        }
        string rest = raw.Length >= prefix.Length ? raw[prefix.Length..] : string.Empty;
        return rest.Length == 0 ? "/" : rest;
    }

    private static async Task<byte[]> ReadBody(HttpRequest request)
    {
        using var buffer = new MemoryStream();
        var chunk = new byte[16 * 1024];
        int read;
        while ((read = await request.Body.ReadAsync(chunk, request.HttpContext.RequestAborted)) > 0)
        {
            if (buffer.Length + read > FakeStore.MaxBody)
            {
                buffer.Write(chunk, 0, (int)(FakeStore.MaxBody - buffer.Length));
                break;
            }
            buffer.Write(chunk, 0, read);
        }
        return buffer.ToArray();
    }

    /// <summary>Readable output: the messages quote names (<c>'reg'</c>) that the default encoder would escape.</summary>
    private static readonly JsonSerializerOptions Readable = new() { Encoder = System.Text.Encodings.Web.JavaScriptEncoder.UnsafeRelaxedJsonEscaping };

    private static IResult Json(JsonNode node) => Results.Text(node.ToJsonString(Readable), "application/json", Encoding.UTF8);

    private static IResult Problem(int status, string title, string detail) =>
        Results.Text(new JsonObject { ["type"] = "about:blank", ["title"] = title, ["status"] = status, ["detail"] = detail }.ToJsonString(Readable),
            "application/problem+json", Encoding.UTF8, status);
}
