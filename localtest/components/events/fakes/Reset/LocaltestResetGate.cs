#nullable enable
using System;
using System.Threading;
using System.Threading.Tasks;
using Altinn.Platform.Events.Wolverine.Commands;
using Microsoft.Extensions.Logging;
using Wolverine;

namespace Altinn.Platform.Events.Localtest.Reset;

/// <summary>
/// Makes <c>DELETE events/api/localtest/events</c> leave nothing pending in Wolverine's local queues. Production runs
/// on durable Service Bus queues; localtest routes the same commands to Wolverine's in-memory local queues, whose
/// buffer, in-process cooldown retries and scheduled retries (outbound: up to about seven minutes) have no public way
/// to be emptied. So the queues are not emptied: every message is checked when its handler starts, by
/// <see cref="LocaltestResetMiddleware"/>, and one sent (<see cref="Envelope.SentAt"/>, kept across retries) before
/// the last reset is completed without running. The reset itself waits for the handlers already running, so none of
/// them writes a delivery or trace log row after the tables are emptied.
/// </summary>
public sealed class LocaltestResetGate(ILogger<LocaltestResetGate> logger)
{
    private readonly object _sync = new();
    private readonly SemaphoreSlim _oneReset = new(1, 1);
    private int _inFlight;
    private TaskCompletionSource? _closed;
    private TaskCompletionSource? _idle;
    private DateTimeOffset _eventsResetAt = DateTimeOffset.MinValue;
    private DateTimeOffset _subscriptionsResetAt = DateTimeOffset.MinValue;

    /// <summary>
    /// Called before a handler runs. Waits while a reset is in progress; returns <c>false</c> for a message sent before
    /// the last reset that covers it (a subscription validation only when that reset also removed the subscriptions),
    /// otherwise counts the handler as running until <see cref="Exit"/>.
    /// </summary>
    public async Task<bool> Enter(Envelope envelope, CancellationToken cancellationToken)
    {
        while (true)
        {
            Task wait;
            lock (_sync)
            {
                if (_closed is null)
                {
                    var resetAt = envelope.Message is ValidateSubscriptionCommand ? _subscriptionsResetAt : _eventsResetAt;
                    if (envelope.SentAt < resetAt)
                    {
                        logger.LogInformation(
                            "Localtest reset: dropped {MessageType} {EnvelopeId} sent at {SentAt:O}, before the reset at {ResetAt:O} (attempt {Attempts})",
                            envelope.Message?.GetType().Name,
                            envelope.Id,
                            envelope.SentAt,
                            resetAt,
                            envelope.Attempts);
                        return false;
                    }

                    _inFlight++;
                    return true;
                }

                wait = _closed.Task;
            }

            await wait.WaitAsync(cancellationToken);
        }
    }

    /// <summary>Called when a handler that <see cref="Enter"/> let through has finished, successfully or not.</summary>
    public void Exit()
    {
        lock (_sync)
        {
            _inFlight--;
            if (_inFlight == 0)
            {
                _idle?.TrySetResult();
            }
        }
    }

    /// <summary>
    /// Holds new handlers back and waits, up to <paramref name="timeout"/>, for the running ones to finish. Empty the
    /// tables while holding the result, then <see cref="Hold.Commit"/> it: messages sent until then are dropped. Disposing
    /// the hold lets the waiting handlers go on.
    /// </summary>
    public async Task<Hold> Close(bool subscriptions, TimeSpan timeout, CancellationToken cancellationToken)
    {
        await _oneReset.WaitAsync(cancellationToken);
        Task idle;
        int running;
        lock (_sync)
        {
            _closed = new TaskCompletionSource(TaskCreationOptions.RunContinuationsAsynchronously);
            _idle = new TaskCompletionSource(TaskCreationOptions.RunContinuationsAsynchronously);
            running = _inFlight;
            if (_inFlight == 0)
            {
                _idle.TrySetResult();
            }

            idle = _idle.Task;
        }

        var hold = new Hold(this, subscriptions);
        try
        {
            await idle.WaitAsync(timeout, cancellationToken);
        }
        catch (TimeoutException)
        {
            logger.LogWarning(
                "Localtest reset: {Running} message handler(s) still running after {Timeout}; resetting anyway, they may record a delivery after it",
                running,
                timeout);
        }
        catch
        {
            hold.Dispose();
            throw;
        }

        return hold;
    }

    private void Open(bool committed, bool subscriptions)
    {
        lock (_sync)
        {
            if (committed)
            {
                var now = DateTimeOffset.UtcNow;
                _eventsResetAt = now;
                if (subscriptions)
                {
                    _subscriptionsResetAt = now;
                }
            }

            _closed?.TrySetResult();
            _closed = null;
            _idle = null;
        }

        _oneReset.Release();
    }

    /// <summary>A reset in progress (<see cref="Close"/>).</summary>
    public sealed class Hold(LocaltestResetGate gate, bool subscriptions) : IDisposable
    {
        private bool _committed;
        private bool _disposed;

        /// <summary>The tables are empty: from now on, every message sent before this moment is dropped.</summary>
        public void Commit() => _committed = true;

        public void Dispose()
        {
            if (_disposed)
            {
                return;
            }

            _disposed = true;
            gate.Open(_committed, subscriptions);
        }
    }
}

/// <summary>
/// Wolverine middleware on the four Events command handlers (registration, inbound, outbound, subscription
/// validation): asks <see cref="LocaltestResetGate"/> whether the message is still wanted. Wolverine builds one instance
/// per execution, so the field pairs <c>Before</c> with <c>Finally</c>; a retry is a new execution.
/// </summary>
public sealed class LocaltestResetMiddleware(LocaltestResetGate gate)
{
    private bool _entered;

    public async Task<HandlerContinuation> BeforeAsync(Envelope envelope, CancellationToken cancellationToken)
    {
        _entered = await gate.Enter(envelope, cancellationToken);
        return _entered ? HandlerContinuation.Continue : HandlerContinuation.Stop;
    }

    public void Finally()
    {
        if (_entered)
        {
            _entered = false;
            gate.Exit();
        }
    }
}
