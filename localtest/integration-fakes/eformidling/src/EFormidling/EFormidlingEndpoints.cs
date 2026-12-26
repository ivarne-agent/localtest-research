using System.Buffers.Text;
using System.Net.Http.Headers;
using System.Text;
using System.Text.Json;
using System.Text.Json.Nodes;
using System.Text.Json.Serialization;
using Microsoft.AspNetCore.Builder;
using Microsoft.AspNetCore.Http;
using Microsoft.AspNetCore.Routing;
using Microsoft.Extensions.DependencyInjection;

namespace Localtest.EFormidling;

/// <summary>
/// A fake of the eFormidling integrasjonspunkt's REST API as the app libraries call it, at the platform's path
/// <c>/eformidling/api/</c> where a runtime cluster's platform proxy sends an app's <c>EFormidlingClientSettings:BaseUrl</c>
/// (<c>http://platform-proxy…/eformidling/api/</c> → Altinn's eFormidling gateway → an integrasjonspunkt). The four calls
/// app-lib 8 (Altinn.Common.EFormidlingClient) and 9 (<c>EFormidlingClient</c>) make, with the integrasjonspunkt's
/// status vocabulary and its two error answers the app library acts on (MessageAlreadyExistsException,
/// DuplicateFilenameException). Plus a test API under <c>/localtest/api/eformidling/</c>: the shipments and their files,
/// and the outcome per receiver. In memory, anonymous, local only. AOT-clean: JsonNode and a source-generated context.
/// </summary>
public static class EFormidlingEndpoints
{
    /// <summary>The integrasjonspunkt's API on the platform's host, the path the platform proxy forwards <c>eformidling</c> to.</summary>
    public const string ApiPrefix = "/eformidling/api";

    /// <summary>The test API.</summary>
    public const string ControlPrefix = "/localtest/api/eformidling";

    private const string ExceptionPrefix = "no.difi.meldingsutveksling.exceptions.";

    /// <summary>Uploads larger than this are refused (413), so a test cannot fill the front door's memory.</summary>
    private const long MaxFileBytes = 50 * 1024 * 1024;

    public static IServiceCollection AddEFormidlingFake(this IServiceCollection services)
    {
        services.AddSingleton(sp => new EFormidlingStore(sp.GetService<TimeProvider>() ?? TimeProvider.System));
        return services;
    }

    public static IEndpointRouteBuilder MapEFormidlingFake(this IEndpointRouteBuilder app)
    {
        var api = app.MapGroup(ApiPrefix);

        // Create a message from a StandardBusinessDocument (app-lib: CreateMessage). The integrasjonspunkt takes the
        // message id from documentIdentification.instanceIdentifier (app-lib sets the instance guid) and answers the SBD.
        api.MapPost("/messages/out", async (HttpRequest request, EFormidlingStore store) =>
        {
            JsonNode? sbd;
            try
            {
                sbd = await JsonNode.ParseAsync(request.Body, cancellationToken: request.HttpContext.RequestAborted);
            }
            catch (JsonException e)
            {
                return Error(request, 400, "HttpMessageNotReadableException", $"The body is not JSON: {e.Message}");
            }

            var header = sbd?["standardBusinessDocumentHeader"];
            var messageId = header?["documentIdentification"]?["instanceIdentifier"]?.GetValue<string>();
            if (sbd is null || string.IsNullOrWhiteSpace(messageId))
            {
                return Error(request, 400, "MissingMessageIdException",
                    "standardBusinessDocumentHeader.documentIdentification.instanceIdentifier (the message id) is missing.");
            }

            var receiver = OrgNumber(header?["receiver"]?[0]?["identifier"]?["value"]?.GetValue<string>());
            var outcome = store.OutcomeFor(receiver);
            if (outcome.Outcome == "rejected")
            {
                return Error(request, 400, "ReceiverDoNotAcceptProcessException",
                    outcome.Description ?? $"Receiver {receiver} does not accept the process (localtest fake).", messageId);
            }

            var message = new EFormidlingMessage
            {
                MessageId = messageId,
                ConversationId = header?["businessScope"]?["scope"]?[0]?["instanceIdentifier"]?.GetValue<string>(),
                Sender = OrgNumber(header?["sender"]?[0]?["identifier"]?["value"]?.GetValue<string>()),
                Receiver = receiver,
                Process = header?["businessScope"]?["scope"]?[0]?["identifier"]?.GetValue<string>(),
                Standard = header?["documentIdentification"]?["standard"]?.GetValue<string>(),
                Sbd = sbd,
                AuthorizationClaims = BearerClaims(request.Headers.Authorization.ToString()),
                IntegrationPointTokenClaims = JwtClaims(request.Headers["AltinnIntegrationPointToken"].ToString()),
                Created = store.Time.GetUtcNow(),
            };
            if (!store.TryAdd(message))
            {
                return Error(request, 400, "MessageAlreadyExistsException",
                    $"Message with id {messageId} already exists.", messageId);
            }

            return Results.Text(sbd.ToJsonString(), "application/json");
        });

        // Upload a file (app-lib: UploadAttachment): the body is the file, the name in Content-Disposition, ?title= too.
        api.MapPut("/messages/out/{messageId}", async (string messageId, HttpRequest request, EFormidlingStore store) =>
        {
            if (request.ContentLength > MaxFileBytes)
            {
                return Error(request, 413, "MaxUploadSizeExceededException", $"Files over {MaxFileBytes} bytes are refused (localtest fake).", messageId);
            }

            var name = FileName(request) ?? request.Query["title"].ToString();
            if (string.IsNullOrWhiteSpace(name))
            {
                return Error(request, 400, "MissingFilenameException", "The file has no name (Content-Disposition filename or ?title=).", messageId);
            }

            using var buffer = new MemoryStream();
            await request.Body.CopyToAsync(buffer, request.HttpContext.RequestAborted);
            var file = new EFormidlingFile(name, request.ContentType ?? "application/octet-stream", buffer.ToArray());
            return store.Upload(messageId, file) switch
            {
                EFormidlingStore.UploadResult.Stored => Results.Ok(),
                EFormidlingStore.UploadResult.NotFound => Error(request, 404, "MessageNotFoundException", $"No message with id {messageId}.", messageId),
                EFormidlingStore.UploadResult.DuplicateFilename => Error(request, 400, "DuplicateFilenameException", $"The message already has a file named {name}.", messageId),
                _ => Error(request, 400, "MessageAlreadySentException", $"Message {messageId} has been sent; it takes no more files.", messageId),
            };
        });

        // Send (app-lib: SendMessage).
        api.MapPost("/messages/out/{messageId}", (string messageId, HttpRequest request, EFormidlingStore store) =>
            store.Send(messageId)
                ? Results.Ok()
                : Error(request, 404, "MessageNotFoundException", $"No message with id {messageId}.", messageId));

        // Statuses (app-lib: GetMessageStatusById), a Spring page as the integrasjonspunkt answers it.
        api.MapGet("/statuses", (HttpRequest request, EFormidlingStore store) =>
        {
            var messageId = request.Query["messageId"].ToString();
            var message = store.Get(messageId);
            var entries = store.StatusesNow(messageId)
                .Select(s => new StatusEntry(s.Id, s.LastUpdate, s.Status, s.Description, 0, message?.ConversationId, messageId))
                .ToList();
            var page = new StatusPage(entries, entries.Count, true, entries.Count == 0 ? 0 : 1, entries.Count, true,
                Math.Max(entries.Count, 10), 0, entries.Count == 0);
            return Results.Json(page, EFormidlingJsonContext.Default.StatusPage);
        });

        var control = app.MapGroup(ControlPrefix);
        control.MapGet("/messages", (EFormidlingStore store) =>
            Results.Json(store.All().Select(Describe).ToList(), EFormidlingJsonContext.Default.ListMessageView));
        control.MapGet("/messages/{messageId}", (string messageId, EFormidlingStore store) =>
            store.Get(messageId) is { } message
                ? Results.Json(Describe(message), EFormidlingJsonContext.Default.MessageView)
                : Results.NotFound());
        control.MapGet("/messages/{messageId}/files/{name}", (string messageId, string name, EFormidlingStore store) =>
            store.Get(messageId)?.Files.Find(f => f.Name == name) is { } file
                ? Results.File(file.Content, file.ContentType, file.Name)
                : Results.NotFound());
        control.MapGet("/outcomes", (EFormidlingStore store) =>
            Results.Json(store.Outcomes().ToDictionary(), EFormidlingJsonContext.Default.DictionaryStringEFormidlingOutcome));
        // The outcome of the shipments sent from now on to a receiver (its org number), or to any receiver ("*").
        control.MapPut("/outcomes/{receiver}", async (string receiver, HttpRequest request, EFormidlingStore store) =>
        {
            EFormidlingOutcome? outcome;
            try
            {
                outcome = await JsonSerializer.DeserializeAsync(request.Body, EFormidlingJsonContext.Default.EFormidlingOutcome);
            }
            catch (JsonException e)
            {
                return Results.Text($"Invalid outcome: {e.Message}", statusCode: 400);
            }

            if (outcome is null || !EFormidlingOutcome.Known.Contains(outcome.Outcome) || outcome.DelaySeconds < 0)
            {
                return Results.Text(
                    $"Invalid outcome: outcome must be one of {string.Join(", ", EFormidlingOutcome.Known)}, delaySeconds 0 or more.",
                    statusCode: 400);
            }

            store.SetOutcome(receiver, outcome);
            return Results.NoContent();
        });
        control.MapDelete("", (EFormidlingStore store) =>
        {
            store.Reset();
            return Results.NoContent();
        });

        return app;
    }

    private static MessageView Describe(EFormidlingMessage m) => new(
        m.MessageId, m.ConversationId, m.Sender, m.Receiver, m.Process, m.Standard, m.Created, m.Sent, m.Outcome,
        [.. m.Files.Select(f => new FileView(f.Name, f.ContentType, f.Content.Length))],
        [.. m.Statuses.Select(s => new StatusEntry(s.Id, s.LastUpdate, s.Status, s.Description, 0, m.ConversationId, m.MessageId))],
        m.AuthorizationClaims, m.IntegrationPointTokenClaims, m.Sbd);

    /// <summary>The integrasjonspunkt's error body: Spring Boot's, with the Java exception the app library matches on.</summary>
    private static IResult Error(HttpRequest request, int status, string exception, string message, string? messageId = null) =>
        Results.Json(
            new ErrorBody(DateTimeOffset.UtcNow, status, ReasonPhrases(status), ExceptionPrefix + exception, message,
                request.Path.Value ?? "", messageId),
            EFormidlingJsonContext.Default.ErrorBody,
            statusCode: status);

    private static string ReasonPhrases(int status) => status switch
    {
        400 => "Bad Request",
        404 => "Not Found",
        413 => "Payload Too Large",
        _ => "Error",
    };

    /// <summary>An ISO 6523 actor id (<c>0192:991825827</c>) without the scheme, or the value as it is.</summary>
    private static string? OrgNumber(string? identifier) =>
        identifier is null ? null : identifier.Contains(':') ? identifier[(identifier.IndexOf(':') + 1)..] : identifier;

    private static string? FileName(HttpRequest request)
    {
        if (!ContentDispositionHeaderValue.TryParse(request.Headers.ContentDisposition.ToString(), out var disposition))
        {
            return null;
        }

        var name = disposition.FileNameStar ?? disposition.FileName;
        return name?.Trim('"');
    }

    private static JsonNode? BearerClaims(string authorization) =>
        authorization.StartsWith("Bearer ", StringComparison.OrdinalIgnoreCase) ? JwtClaims(authorization[7..].Trim()) : null;

    /// <summary>A JWT's payload, unverified: what the app sent, for a test to assert on.</summary>
    private static JsonNode? JwtClaims(string token)
    {
        var parts = token.Split('.');
        if (parts.Length != 3)
        {
            return null;
        }

        try
        {
            var bytes = Base64Url.DecodeFromChars(parts[1]);
            return JsonNode.Parse(Encoding.UTF8.GetString(bytes));
        }
        catch (Exception e) when (e is FormatException or JsonException)
        {
            return null;
        }
    }
}

public sealed record StatusEntry(
    int Id, DateTimeOffset LastUpdate, string Status, string? Description, int ConvId, string? ConversationId, string MessageId);

public sealed record StatusPage(
    List<StatusEntry> Content, int TotalElements, bool Last, int TotalPages, int NumberOfElements, bool First, int Size,
    int Number, bool Empty);

public sealed record ErrorBody(
    DateTimeOffset Timestamp, int Status, string Error, string Exception, string Message, string Path, string? MessageId);

public sealed record FileView(string Name, string ContentType, int Size);

public sealed record MessageView(
    string MessageId, string? ConversationId, string? Sender, string? Receiver, string? Process, string? Standard,
    DateTimeOffset Created, DateTimeOffset? Sent, EFormidlingOutcome? Outcome, List<FileView> Files,
    List<StatusEntry> Statuses, JsonNode? AuthorizationClaims, JsonNode? IntegrationPointTokenClaims, JsonNode Sbd);

[JsonSourceGenerationOptions(JsonSerializerDefaults.Web, DefaultIgnoreCondition = JsonIgnoreCondition.WhenWritingNull)]
[JsonSerializable(typeof(StatusPage))]
[JsonSerializable(typeof(ErrorBody))]
[JsonSerializable(typeof(MessageView))]
[JsonSerializable(typeof(List<MessageView>))]
[JsonSerializable(typeof(EFormidlingOutcome))]
[JsonSerializable(typeof(Dictionary<string, EFormidlingOutcome>))]
internal sealed partial class EFormidlingJsonContext : JsonSerializerContext;
