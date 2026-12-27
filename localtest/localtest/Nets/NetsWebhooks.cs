using System.Security.Cryptography;
using System.Text;
using System.Text.Json.Nodes;
using Microsoft.AspNetCore.Hosting.Server;
using Microsoft.AspNetCore.Hosting.Server.Features;

namespace Localtest.Nets;

/// <summary>
/// Delivers the webhooks an app registered with a payment (<c>notifications.webHooks</c>), as Nets does: a
/// <c>POST</c> of <c>{id, merchantId, timestamp, event, data}</c> to the hook's <c>url</c> with its <c>authorization</c>
/// as the <c>Authorization</c> header, in the background, once per event. app-lib registers
/// <c>payment.checkout.completed</c> only outside <c>Development</c> (an <c>IsDevelopment()</c> gate, so not under the
/// runners' default environment); its listener checks the header against the app's callback codes, which the runners
/// provision. A client of its own: the URL is on the public origin, which the factory clients (service names only) do
/// not resolve; inside the stack the public host is mapped to the host gateway, where the front door is published.
/// A hook on the public origin itself (an app's listener behind this front door, the usual case) is sent to the
/// front door's own listener with the public authority as <c>Host</c>: from inside its container the host gateway's
/// published port leads back to the container itself, which Podman's port forwarding does not hairpin (the delivery
/// timed out on the stack, 2026-12-27). Each attempt is recorded on the payment; the header value is never logged.
/// </summary>
public sealed class NetsWebhooks(ILogger<NetsWebhooks> logger, LocaltestSettings settings, IServer server)
{
    private readonly HttpClient _client = new(new SocketsHttpHandler { PooledConnectionLifetime = TimeSpan.FromMinutes(2) })
    {
        Timeout = TimeSpan.FromSeconds(30),
    };

    private const int MerchantId = 100017120;

    /// <summary>Sends each of <paramref name="events"/> to the payment's hooks for it, without waiting.</summary>
    public void Send(NetsPayment payment, string[] events)
    {
        if (payment.Request["notifications"]?["webHooks"] is not JsonArray hooks)
        {
            return;
        }

        foreach (var hook in hooks.OfType<JsonObject>())
        {
            var eventName = Text(hook["eventName"]);
            var url = Text(hook["url"]);
            if (eventName is null || url is null || !events.Contains(eventName, StringComparer.Ordinal))
            {
                continue;
            }

            _ = Deliver(payment, eventName, url, Text(hook["authorization"]));
        }
    }

    private async Task Deliver(NetsPayment payment, string eventName, string url, string? authorization)
    {
        var body = new JsonObject
        {
            ["id"] = Convert.ToHexStringLower(RandomNumberGenerator.GetBytes(16)),
            ["merchantId"] = MerchantId,
            ["timestamp"] = NetsPayment.Timestamp(DateTimeOffset.UtcNow),
            ["event"] = eventName,
            ["data"] = new JsonObject
            {
                ["paymentId"] = payment.Id,
                ["order"] = new JsonObject
                {
                    ["amount"] = new JsonObject { ["amount"] = payment.Amount, ["currency"] = payment.Currency },
                    ["reference"] = payment.Reference,
                    ["orderItems"] = payment.Items.DeepClone(),
                },
            },
        };
        try
        {
            var (target, host) = Route(new Uri(url), settings, OwnAddress());
            using var request = new HttpRequestMessage(HttpMethod.Post, target) { Content = new StringContent(body.ToJsonString(), Encoding.UTF8, "application/json") };
            if (host is not null)
            {
                request.Headers.Host = host;
            }

            if (authorization is { Length: > 0 })
            {
                request.Headers.TryAddWithoutValidation("Authorization", authorization);
            }

            using var response = await _client.SendAsync(request);
            payment.Delivered(new NetsWebhookDelivery(DateTimeOffset.UtcNow, eventName, url, (int)response.StatusCode, null));
            logger.LogInformation("Nets webhook {Event} for payment {PaymentId} to {Url}: {Status}", eventName, payment.Id, url, (int)response.StatusCode);
        }
        catch (Exception ex) when (ex is HttpRequestException or TaskCanceledException or InvalidOperationException or UriFormatException)
        {
            payment.Delivered(new NetsWebhookDelivery(DateTimeOffset.UtcNow, eventName, url, null, ex.Message));
            logger.LogWarning("Nets webhook {Event} for payment {PaymentId} to {Url} failed: {Error}", eventName, payment.Id, url, ex.Message);
        }
    }

    /// <summary>
    /// Where a hook is sent: a URL on the public origin (its host or a subdomain of it, at the public port) goes to
    /// <paramref name="ownAddress"/>, the front door's own listener, with the URL's authority as the <c>Host</c>
    /// header; any other URL, or no own listener (the test server), as given.
    /// </summary>
    public static (Uri Target, string? Host) Route(Uri url, LocaltestSettings settings, string? ownAddress)
    {
        var host = url.Host;
        var onPublicOrigin = url.Port == settings.PublicPort
            && (string.Equals(host, settings.PublicHostName, StringComparison.OrdinalIgnoreCase)
                || host.EndsWith("." + settings.PublicHostName, StringComparison.OrdinalIgnoreCase));
        if (!onPublicOrigin || ownAddress is null || !Uri.TryCreate(ownAddress, UriKind.Absolute, out var own))
        {
            return (url, null);
        }

        return (new UriBuilder(url) { Scheme = own.Scheme, Host = own.Host, Port = own.Port }.Uri, url.Authority);
    }

    /// <summary>The front door's own HTTP listener on loopback (<c>http://+:8080</c> becomes <c>http://127.0.0.1:8080</c>).</summary>
    private string? OwnAddress()
    {
        var address = server.Features.Get<IServerAddressesFeature>()?.Addresses
            .FirstOrDefault(a => a.StartsWith("http://", StringComparison.OrdinalIgnoreCase));
        if (address is null)
        {
            return null;
        }

        var rest = address["http://".Length..];
        var port = rest[(rest.LastIndexOf(':') + 1)..].TrimEnd('/');
        return int.TryParse(port, out var p) ? $"http://127.0.0.1:{p}" : null;
    }

    private static string? Text(JsonNode? node) => node is JsonValue value && value.TryGetValue<string>(out var text) ? text : null;
}
