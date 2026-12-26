using System.Security.Cryptography;
using System.Text;
using System.Text.Json.Nodes;

namespace Localtest.Nets;

/// <summary>
/// Delivers the webhooks an app registered with a payment (<c>notifications.webHooks</c>), as Nets does: a
/// <c>POST</c> of <c>{id, merchantId, timestamp, event, data}</c> to the hook's <c>url</c> with its <c>authorization</c>
/// as the <c>Authorization</c> header, in the background, once per event. app-lib registers
/// <c>payment.checkout.completed</c> only outside <c>Development</c> (an <c>IsDevelopment()</c> gate, so not under the
/// runners' default environment); its listener checks the header against the app's callback codes, which the runners
/// provision. A client of its own: the URL is on the public origin, which the factory clients (service names only) do
/// not resolve; inside the stack the public host is mapped to the host gateway, where the front door is published.
/// Each attempt is recorded on the payment; the header value is never logged.
/// </summary>
public sealed class NetsWebhooks(ILogger<NetsWebhooks> logger)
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
            using var request = new HttpRequestMessage(HttpMethod.Post, url) { Content = new StringContent(body.ToJsonString(), Encoding.UTF8, "application/json") };
            if (authorization is { Length: > 0 })
            {
                request.Headers.TryAddWithoutValidation("Authorization", authorization);
            }

            using var response = await _client.SendAsync(request);
            payment.Delivered(new NetsWebhookDelivery(DateTimeOffset.UtcNow, eventName, url, (int)response.StatusCode, null));
            logger.LogInformation("Nets webhook {Event} for payment {PaymentId} to {Url}: {Status}", eventName, payment.Id, url, (int)response.StatusCode);
        }
        catch (Exception ex) when (ex is HttpRequestException or TaskCanceledException or InvalidOperationException)
        {
            payment.Delivered(new NetsWebhookDelivery(DateTimeOffset.UtcNow, eventName, url, null, ex.Message));
            logger.LogWarning("Nets webhook {Event} for payment {PaymentId} to {Url} failed: {Error}", eventName, payment.Id, url, ex.Message);
        }
    }

    private static string? Text(JsonNode? node) => node is JsonValue value && value.TryGetValue<string>(out var text) ? text : null;
}
