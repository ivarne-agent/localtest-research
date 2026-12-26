using System.Text.Json.Nodes;

namespace Localtest.EFormidling;

/// <summary>What the fake integrasjonspunkt does with a shipment to a receiver, set by a test.</summary>
/// <param name="Outcome">
/// <c>delivered</c> (MOTTATT then LEVERT), <c>failed</c> (FEIL with <paramref name="Description"/>), <c>pending</c>
/// (stays SENDT, so the app's delivery wait runs out), <c>rejected</c> (the create call answers 400, as the
/// integrasjonspunkt does for a receiver that does not accept the process).
/// </param>
/// <param name="DelaySeconds">How long after the send the outcome's statuses appear.</param>
/// <param name="Description">The status description of <c>failed</c> and the error message of <c>rejected</c>.</param>
public sealed record EFormidlingOutcome(string Outcome, double DelaySeconds = 0, string? Description = null)
{
    public static readonly string[] Known = ["delivered", "failed", "pending", "rejected"];

    public static readonly EFormidlingOutcome Default = new("delivered");
}

/// <summary>One status entry, as the integrasjonspunkt's <c>GET /api/statuses</c> lists it.</summary>
public sealed record EFormidlingStatus(int Id, DateTimeOffset LastUpdate, string Status, string? Description);

/// <summary>A file uploaded to a shipment (<c>PUT /api/messages/out/{messageId}</c>).</summary>
public sealed record EFormidlingFile(string Name, string ContentType, byte[] Content);

/// <summary>A shipment the app created, as recorded for a test to assert on.</summary>
public sealed class EFormidlingMessage
{
    public required string MessageId { get; init; }
    public required string? ConversationId { get; init; }
    public required string? Sender { get; init; }
    public required string? Receiver { get; init; }
    public required string? Process { get; init; }
    public required string? Standard { get; init; }
    public required JsonNode Sbd { get; init; }
    /// <summary>The decoded payload of the bearer token the app sent (a service owner token in production).</summary>
    public JsonNode? AuthorizationClaims { get; init; }
    /// <summary>The decoded payload of <c>AltinnIntegrationPointToken</c> (the platform proxy's access token naming the app).</summary>
    public JsonNode? IntegrationPointTokenClaims { get; init; }
    public required DateTimeOffset Created { get; init; }
    public DateTimeOffset? Sent { get; set; }
    public EFormidlingOutcome? Outcome { get; set; }
    public List<EFormidlingFile> Files { get; } = [];
    public List<EFormidlingStatus> Statuses { get; } = [];
}

/// <summary>The fake integrasjonspunkt's state: in memory, one per front door, reset by a test.</summary>
public sealed class EFormidlingStore(TimeProvider time)
{
    private readonly Lock _lock = new();
    private readonly Dictionary<string, EFormidlingMessage> _messages = new(StringComparer.Ordinal);
    private readonly Dictionary<string, EFormidlingOutcome> _outcomes = new(StringComparer.Ordinal);
    private int _nextStatusId = 1;

    /// <summary>Keeps the store bounded like the other test endpoints: the oldest message goes first.</summary>
    private const int MaxMessages = 1000;

    public TimeProvider Time => time;

    public void SetOutcome(string receiver, EFormidlingOutcome outcome)
    {
        lock (_lock)
        {
            _outcomes[receiver] = outcome;
        }
    }

    /// <summary>The outcome for a receiver (its org number without the <c>0192:</c> prefix), else the <c>*</c> one.</summary>
    public EFormidlingOutcome OutcomeFor(string? receiver)
    {
        lock (_lock)
        {
            if (receiver is not null && _outcomes.TryGetValue(receiver, out var specific))
            {
                return specific;
            }

            return _outcomes.TryGetValue("*", out var fallback) ? fallback : EFormidlingOutcome.Default;
        }
    }

    public IReadOnlyDictionary<string, EFormidlingOutcome> Outcomes()
    {
        lock (_lock)
        {
            return new Dictionary<string, EFormidlingOutcome>(_outcomes);
        }
    }

    public void Reset()
    {
        lock (_lock)
        {
            _messages.Clear();
            _outcomes.Clear();
        }
    }

    /// <summary>Adds a new message; false when one with the id exists (the integrasjonspunkt's MessageAlreadyExistsException).</summary>
    public bool TryAdd(EFormidlingMessage message)
    {
        lock (_lock)
        {
            if (_messages.ContainsKey(message.MessageId))
            {
                return false;
            }

            if (_messages.Count >= MaxMessages)
            {
                var oldest = _messages.Values.MinBy(m => m.Created)!;
                _messages.Remove(oldest.MessageId);
            }

            _messages[message.MessageId] = message;
            AddStatus(message, "OPPRETTET", null, message.Created);
            return true;
        }
    }

    public EFormidlingMessage? Get(string messageId)
    {
        lock (_lock)
        {
            return _messages.GetValueOrDefault(messageId);
        }
    }

    public IReadOnlyList<EFormidlingMessage> All()
    {
        lock (_lock)
        {
            return [.. _messages.Values.OrderBy(m => m.Created)];
        }
    }

    public enum UploadResult { Stored, NotFound, DuplicateFilename, AlreadySent }

    public UploadResult Upload(string messageId, EFormidlingFile file)
    {
        lock (_lock)
        {
            if (!_messages.TryGetValue(messageId, out var message))
            {
                return UploadResult.NotFound;
            }

            if (message.Sent is not null)
            {
                return UploadResult.AlreadySent;
            }

            if (message.Files.Exists(f => string.Equals(f.Name, file.Name, StringComparison.Ordinal)))
            {
                return UploadResult.DuplicateFilename;
            }

            message.Files.Add(file);
            return UploadResult.Stored;
        }
    }

    /// <summary>
    /// Sends the message: SENDT now, and the receiver's outcome's statuses after its delay. A second send of a sent
    /// message is accepted and changes nothing, as the integrasjonspunkt from v4.2.5 drops a queued copy of a message
    /// it has sent (the app's resume path sends again).
    /// </summary>
    public bool Send(string messageId)
    {
        lock (_lock)
        {
            if (!_messages.TryGetValue(messageId, out var message))
            {
                return false;
            }

            if (message.Sent is not null)
            {
                return true;
            }

            var now = time.GetUtcNow();
            var outcome = OutcomeFor(message.Receiver);
            message.Sent = now;
            message.Outcome = outcome;
            AddStatus(message, "SENDT", null, now);
            var at = now.AddSeconds(outcome.DelaySeconds);
            switch (outcome.Outcome)
            {
                case "delivered":
                    AddStatus(message, "MOTTATT", null, at);
                    AddStatus(message, "LEVERT", null, at);
                    break;
                case "failed":
                    AddStatus(message, "FEIL", outcome.Description ?? "The receiver could not take the shipment (localtest fake).", at);
                    break;
            }

            return true;
        }
    }

    /// <summary>The statuses whose time has come, as the integrasjonspunkt would have them now.</summary>
    public IReadOnlyList<EFormidlingStatus> StatusesNow(string messageId)
    {
        lock (_lock)
        {
            if (!_messages.TryGetValue(messageId, out var message))
            {
                return [];
            }

            var now = time.GetUtcNow();
            return [.. message.Statuses.Where(s => s.LastUpdate <= now)];
        }
    }

    private void AddStatus(EFormidlingMessage message, string status, string? description, DateTimeOffset at) =>
        message.Statuses.Add(new EFormidlingStatus(_nextStatusId++, at, status, description));
}
