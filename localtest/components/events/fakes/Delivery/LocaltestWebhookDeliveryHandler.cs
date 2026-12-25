#nullable enable
using System;
using System.Collections.Generic;
using System.Diagnostics;
using System.Linq;
using System.Net;
using System.Net.Http;
using System.Text.Json;
using System.Threading;
using System.Threading.Tasks;
using Microsoft.Extensions.Logging;
using Microsoft.Extensions.Options;

namespace Altinn.Platform.Events.Localtest.Delivery;

/// <summary>
/// Sits on the production named client <c>WebhookService</c>, which sends every event delivery and every subscription
/// validation. Records each POST, and either lets it through or answers it
/// itself with a synthetic <c>200</c> (header <c>X-Localtest-Captured: true</c>), so no event leaves the stack. The
/// production <c>WebhookService</c>, its trace log entries and the retry handling see an ordinary response.
/// Records go to <c>localtest.delivery</c> in eventsdb through <see cref="LocaltestDeliveryLog"/>.
/// </summary>
public sealed class LocaltestWebhookDeliveryHandler(LocaltestDeliveryLog log, IOptions<LocaltestEventsOptions> options, ILogger<LocaltestWebhookDeliveryHandler> logger) : DelegatingHandler
{
    private const int MaxRecordedResponseBody = 4096;
    private const string ValidationType = "platform.events.validatesubscription";

    protected override async Task<HttpResponseMessage> SendAsync(HttpRequestMessage request, CancellationToken cancellationToken)
    {
        string body = request.Content is null ? string.Empty : await request.Content.ReadAsStringAsync(cancellationToken);
        var headers = request.Headers.Concat(request.Content?.Headers ?? Enumerable.Empty<KeyValuePair<string, IEnumerable<string>>>())
            .ToDictionary(h => h.Key, h => h.Key.Equals("Authorization", StringComparison.OrdinalIgnoreCase) ? "(redacted)" : string.Join(", ", h.Value));
        (string? eventId, string? eventType) = ReadEvent(body);
        string endpoint = request.RequestUri?.ToString() ?? string.Empty;
        bool deliver = ShouldDeliver(request.RequestUri);
        var stopwatch = Stopwatch.StartNew();

        DeliveryRecord Record(int? status, string? responseBody, string? error) => new(
            eventId,
            eventType,
            eventType == ValidationType ? "validation" : "event",
            endpoint,
            deliver ? "delivered" : "captured",
            headers,
            body,
            status,
            responseBody,
            stopwatch.ElapsedMilliseconds,
            error);

        if (!deliver)
        {
            await TryRecord(Record((int)HttpStatusCode.OK, null, null), cancellationToken);
            var captured = new HttpResponseMessage(HttpStatusCode.OK) { RequestMessage = request, Content = new StringContent(string.Empty) };
            captured.Headers.Add("X-Localtest-Captured", "true");
            return captured;
        }

        HttpResponseMessage response;
        try
        {
            response = await base.SendAsync(request, cancellationToken);
        }
        catch (Exception e)
        {
            await TryRecord(Record(null, null, $"{e.GetType().Name}: {e.Message}"), CancellationToken.None);
            throw;
        }

        string responseBody = await response.Content.ReadAsStringAsync(cancellationToken);
        if (responseBody.Length > MaxRecordedResponseBody)
        {
            responseBody = responseBody[..MaxRecordedResponseBody];
        }

        await TryRecord(Record((int)response.StatusCode, responseBody, null), cancellationToken);
        return response;
    }

    /// <summary>
    /// Records the delivery for the inspection API. A failure here must not fail the delivery: production's retries
    /// would then send a webhook that already arrived once more.
    /// </summary>
    private async Task TryRecord(DeliveryRecord record, CancellationToken cancellationToken)
    {
        try
        {
            await log.Record(record, cancellationToken);
        }
        catch (Exception e) when (e is not OperationCanceledException)
        {
            logger.LogWarning(e, "Localtest delivery record for {Endpoint} could not be written", record.Endpoint);
        }
    }

    private bool ShouldDeliver(Uri? uri)
    {
        switch (options.Value.Delivery)
        {
            case WebhookDelivery.All:
                return true;
            case WebhookDelivery.CaptureAll:
                return false;
        }

        if (uri is null)
        {
            return false;
        }

        string platformHost = new Uri(options.Value.PlatformEndpoint).Host;
        string host = uri.Host;
        return !host.Contains('.')
            || host.Equals("host.docker.internal", StringComparison.OrdinalIgnoreCase)
            || host.Equals(platformHost, StringComparison.OrdinalIgnoreCase)
            || host.EndsWith("." + platformHost, StringComparison.OrdinalIgnoreCase);
    }

    /// <summary>
    /// The CloudEvent's id and type from the body. Most endpoints get the CloudEvent itself; endpoints on
    /// <c>hooks.slack.com</c> get production's <c>SlackEnvelope</c>, <c>{"text": "&lt;event&gt;"}</c>, built as
    /// <c>{"text": "</c>, the serialized event with every <c>"</c> replaced by <c>\"</c>, and <c>"}</c>. That is not
    /// always a JSON string (the formatter writes a quote inside a value as <c>"</c>, which the wrapping leaves
    /// alone), so the event is recovered by undoing exactly that replacement rather than by reading <c>text</c>.
    /// </summary>
    private static (string? Id, string? Type) ReadEvent(string body)
    {
        const string SlackPrefix = "{\"text\": \"";
        const string SlackSuffix = "\"}";
        if (body.StartsWith(SlackPrefix, StringComparison.Ordinal) && body.EndsWith(SlackSuffix, StringComparison.Ordinal)
            && body.Length >= SlackPrefix.Length + SlackSuffix.Length)
        {
            body = body[SlackPrefix.Length..^SlackSuffix.Length].Replace("\\\"", "\"", StringComparison.Ordinal);
        }

        try
        {
            using var document = JsonDocument.Parse(body);
            var root = document.RootElement;
            if (root.ValueKind != JsonValueKind.Object)
            {
                return (null, null);
            }

            return (
                root.TryGetProperty("id", out var id) && id.ValueKind == JsonValueKind.String ? id.GetString() : null,
                root.TryGetProperty("type", out var type) && type.ValueKind == JsonValueKind.String ? type.GetString() : null);
        }
        catch (JsonException)
        {
            return (null, null);
        }
    }
}
