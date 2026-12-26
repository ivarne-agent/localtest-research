using System.Collections.Concurrent;
using System.Globalization;
using System.Security.Cryptography;
using System.Text.Json.Nodes;

namespace Localtest.Nets;

/// <summary>
/// The payment state the fake Nets Easy keeps: one process-wide, in-memory store (the owner, 2026-12-26: "Use a global
/// variable to hold payment state needed for the Apis"). No database and no file: a front door restart (<c>env down</c>
/// and <c>env up</c>, a recreated container, an AppHost restart) loses every payment, and
/// <c>DELETE localtest/api/nets/payments</c> clears it, as the emulated Events and Notifications logs are cleared.
/// </summary>
public static class NetsState
{
    /// <summary>Every payment the fake has created since the front door started, by payment id.</summary>
    public static readonly NetsPaymentStore Payments = new();
}

/// <summary>Where a payment is in the fake's state machine.</summary>
public enum NetsPaymentState
{
    /// <summary>Created by the app; the payer has not finished the hosted page.</summary>
    Created,

    /// <summary>The payer pressed "Pay": the full amount is reserved and charged (the app asks for <c>charge: true</c>).</summary>
    Paid,

    /// <summary>The payer cancelled on the hosted page and went back to <c>cancelUrl</c>. Nets records no such state; nothing is charged.</summary>
    Cancelled,

    /// <summary>The payment attempt was declined; the payer stays on the hosted page, as at Nets, and may pay or cancel.</summary>
    Failed,

    /// <summary>The app terminated the payment (<c>PUT v1/payments/{id}/terminate</c>). Final.</summary>
    Terminated,
}

/// <summary>The outcome of a transition.</summary>
public enum NetsTransition
{
    /// <summary>The payment moved to the new state.</summary>
    Changed,

    /// <summary>The payment was in that state already: nothing changed (idempotent).</summary>
    Unchanged,

    /// <summary>The transition is not allowed from the payment's state (it is paid, or terminated).</summary>
    Conflict,
}

/// <summary>A thread-safe store of payments by id; each payment guards its own state.</summary>
public sealed class NetsPaymentStore
{
    private readonly ConcurrentDictionary<string, NetsPayment> _payments = new(StringComparer.OrdinalIgnoreCase);

    /// <summary>Records a payment created from <paramref name="request"/> (the create request's body, kept as sent).</summary>
    public NetsPayment Create(JsonObject request, string hostedPaymentPageUrl)
    {
        var payment = new NetsPayment(Convert.ToHexStringLower(RandomNumberGenerator.GetBytes(16)), request, hostedPaymentPageUrl, DateTimeOffset.UtcNow);
        _payments[payment.Id] = payment;
        return payment;
    }

    public NetsPayment? Get(string id) => _payments.TryGetValue(id, out var payment) ? payment : null;

    /// <summary>Every payment, oldest first.</summary>
    public IReadOnlyList<NetsPayment> All() => [.. _payments.Values.OrderBy(p => p.Created).ThenBy(p => p.Id, StringComparer.Ordinal)];

    public void Clear() => _payments.Clear();
}

/// <summary>A payment's state and its timestamps at one moment.</summary>
public sealed record NetsPaymentSnapshot(NetsPaymentState State, DateTimeOffset? Charged, string? ChargeId, DateTimeOffset? Terminated);

/// <summary>A recorded state change, for the inspection API.</summary>
public sealed record NetsPaymentEvent(DateTimeOffset At, string State, string Source);

/// <summary>A webhook the app asked for (the create request's <c>notifications.webHooks</c>) and what delivering it gave.</summary>
public sealed record NetsWebhookDelivery(DateTimeOffset At, string EventName, string Url, int? Status, string? Error);

/// <summary>
/// One payment: the create request as the app sent it, and the state the fake keeps for it. The request is kept as JSON
/// (no model per field), and every answer is built from it, so a field the app sends reaches the inspection API as
/// sent. Transitions take the payment's lock.
/// </summary>
public sealed class NetsPayment
{
    private readonly Lock _lock = new();
    private readonly List<NetsPaymentEvent> _events = [];
    private readonly List<NetsWebhookDelivery> _deliveries = [];

    internal NetsPayment(string id, JsonObject request, string hostedPaymentPageUrl, DateTimeOffset created)
    {
        Id = id;
        Request = request;
        HostedPaymentPageUrl = hostedPaymentPageUrl;
        Created = created;
        _events.Add(new NetsPaymentEvent(created, "created", "nets-api"));
    }

    public string Id { get; }

    /// <summary>The create request's body; read it, never change it.</summary>
    public JsonObject Request { get; }

    public string HostedPaymentPageUrl { get; }

    public DateTimeOffset Created { get; }

    public NetsPaymentState State { get; private set; } = NetsPaymentState.Created;

    public DateTimeOffset? Charged { get; private set; }

    /// <summary>The charge's id, set when the payment is paid.</summary>
    public string? ChargeId { get; private set; }

    public DateTimeOffset? Terminated { get; private set; }

    public IReadOnlyList<NetsPaymentEvent> Events
    {
        get
        {
            lock (_lock)
            {
                return [.. _events];
            }
        }
    }

    public IReadOnlyList<NetsWebhookDelivery> Deliveries
    {
        get
        {
            lock (_lock)
            {
                return [.. _deliveries];
            }
        }
    }

    /// <summary><c>order.amount</c>, in the currency's lowest unit (øre).</summary>
    public long Amount => Order?["amount"]?.GetValue<long>() ?? 0;

    public string? Currency => Text(Order?["currency"]);

    public string? Reference => Text(Order?["reference"]);

    public string? MyReference => Text(Request["myReference"]);

    public string? ReturnUrl => Text(Checkout?["returnUrl"]);

    public string? CancelUrl => Text(Checkout?["cancelUrl"]);

    public string? TermsUrl => Text(Checkout?["termsUrl"]);

    public JsonArray Items => Order?["items"] as JsonArray ?? [];

    private JsonObject? Order => Request["order"] as JsonObject;

    private JsonObject? Checkout => Request["checkout"] as JsonObject;

    /// <summary>The payer paid: reserved and charged in full. From created, cancelled or failed; again is unchanged.</summary>
    public NetsTransition Pay(string source) => Move(NetsPaymentState.Paid, source, from => from is NetsPaymentState.Created or NetsPaymentState.Cancelled or NetsPaymentState.Failed);

    /// <summary>The payer cancelled. Not once paid or terminated.</summary>
    public NetsTransition Cancel(string source) => Move(NetsPaymentState.Cancelled, source, from => from is NetsPaymentState.Created or NetsPaymentState.Failed);

    /// <summary>The attempt was declined. Not once paid or terminated.</summary>
    public NetsTransition Fail(string source) => Move(NetsPaymentState.Failed, source, from => from is NetsPaymentState.Created or NetsPaymentState.Cancelled);

    /// <summary>The app terminated the payment. Not once paid (Nets terminates only an unfinished checkout).</summary>
    public NetsTransition Terminate(string source) => Move(NetsPaymentState.Terminated, source, from => from is NetsPaymentState.Created or NetsPaymentState.Cancelled or NetsPaymentState.Failed);

    /// <summary>The state and its timestamps read together, under the lock.</summary>
    public NetsPaymentSnapshot Snapshot()
    {
        lock (_lock)
        {
            return new NetsPaymentSnapshot(State, Charged, ChargeId, Terminated);
        }
    }

    internal void Delivered(NetsWebhookDelivery delivery)
    {
        lock (_lock)
        {
            _deliveries.Add(delivery);
        }
    }

    private NetsTransition Move(NetsPaymentState to, string source, Func<NetsPaymentState, bool> allowedFrom)
    {
        lock (_lock)
        {
            if (State == to)
            {
                return NetsTransition.Unchanged;
            }

            if (!allowedFrom(State))
            {
                return NetsTransition.Conflict;
            }

            var now = DateTimeOffset.UtcNow;
            State = to;
            if (to == NetsPaymentState.Paid)
            {
                Charged = now;
                ChargeId = Convert.ToHexStringLower(RandomNumberGenerator.GetBytes(16));
            }
            else if (to == NetsPaymentState.Terminated)
            {
                Terminated = now;
            }

            _events.Add(new NetsPaymentEvent(now, Name(to), source));
            return NetsTransition.Changed;
        }
    }

    /// <summary>The state's name in the inspection API and the outcome request: <c>created</c>, <c>paid</c>, …</summary>
    public static string Name(NetsPaymentState state) => state.ToString().ToLowerInvariant();

    /// <summary>A timestamp as Nets writes them (ISO 8601, UTC).</summary>
    public static string Timestamp(DateTimeOffset at) => at.UtcDateTime.ToString("yyyy-MM-dd'T'HH:mm:ss.fffffff'Z'", CultureInfo.InvariantCulture);

    private static string? Text(JsonNode? node) => node is JsonValue value && value.TryGetValue<string>(out var text) ? text : null;
}
