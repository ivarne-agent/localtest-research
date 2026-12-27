using System.Net;
using System.Text;
using System.Text.Encodings.Web;
using System.Text.Json;
using Localtest.Provisioning;

namespace Localtest.Proxy;

/// <summary>
/// What an app's route answers while the app's last provisioning was rejected (its test data has errors): the errors,
/// instead of an app whose users would get 403 for no visible reason. The runners stop such an app (the owner,
/// 2026-12-27: "Errors in testData.json should make the app registration fail and the app should stop with an obvious
/// error"); an app started by hand and registered by studioctl-server's discovery keeps running, and this is where its
/// developer sees why it does not work. 503, as RFC 9457 problem details with <c>errors</c>, or an HTML page for a browser.
/// </summary>
public static class AppRejected
{
    public const string Title = "App not provisioned";

    public static Task Write(HttpContext context, AppRoute route)
    {
        var status = route.Provisioning!;
        var app = $"{route.Org}/{route.App}";
        var detail = $"{app} runs at {route.Url}, but the localtest front door rejected its provisioning at {status.At:u}: {status.Error} "
            + "Fix what the errors name (usually App/wwwroot/testData.json) and start the app again (studioctl run, or the Aspire AppHost); an app started by hand is registered again when it restarts.";
        var errors = status.Errors ?? [];
        var response = context.Response;
        response.StatusCode = StatusCodes.Status503ServiceUnavailable;
        response.Headers.CacheControl = "no-store";
        if (ComponentUnavailable.PrefersHtml(context.Request))
        {
            response.ContentType = "text/html; charset=utf-8";
            var html = new StringBuilder();
            html.Append("<!doctype html>\n<html lang=\"en\">\n<head>\n<meta charset=\"utf-8\">\n");
            html.Append("<meta name=\"viewport\" content=\"width=device-width, initial-scale=1\">\n");
            html.Append("<title>").Append(WebUtility.HtmlEncode(Title)).Append("</title>\n");
            html.Append("<style>body{font-family:system-ui,sans-serif;max-width:56rem;margin:3rem auto;padding:0 1rem;"
                + "line-height:1.5;color:#1e2b3c;background:#fff}h1{font-size:1.5rem}li{margin:0 0 .5rem}</style>\n</head>\n<body>\n");
            html.Append("<h1>").Append(WebUtility.HtmlEncode(Title)).Append("</h1>\n");
            html.Append("<p>").Append(WebUtility.HtmlEncode(detail)).Append("</p>\n<ul>\n");
            foreach (var error in errors)
            {
                html.Append("<li>").Append(WebUtility.HtmlEncode(error)).Append("</li>\n");
            }

            html.Append("</ul>\n<p>503 Service Unavailable, from the localtest front door (the localtest app).</p>\n</body>\n</html>\n");
            return response.WriteAsync(html.ToString(), context.RequestAborted);
        }

        response.ContentType = "application/problem+json";
        using var buffer = new MemoryStream();
        using (var json = new Utf8JsonWriter(buffer, new JsonWriterOptions { Encoder = JavaScriptEncoder.UnsafeRelaxedJsonEscaping }))
        {
            json.WriteStartObject();
            json.WriteString("type", "https://www.rfc-editor.org/rfc/rfc9110#section-15.6.4");
            json.WriteString("title", Title);
            json.WriteNumber("status", StatusCodes.Status503ServiceUnavailable);
            json.WriteString("detail", detail);
            json.WriteString("instance", context.Request.Path.Value ?? "/");
            json.WriteString("app", app);
            json.WriteStartArray("errors");
            foreach (var error in errors)
            {
                json.WriteStringValue(error);
            }

            json.WriteEndArray();
            json.WriteEndObject();
        }

        return response.Body.WriteAsync(buffer.ToArray(), context.RequestAborted).AsTask();
    }
}
