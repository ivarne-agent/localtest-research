using System.Text;
using RabbitMQ.Client;

namespace Localtest.FiksIO;

/// <summary>
/// The fake's own connection to the broker (RabbitMQ's internal user, not an integration): it declares each account's
/// queue and delivers a message the way Fiks IO does, to <c>fiksio.konto.&lt;receiver&gt;</c> with the headers the KS
/// client's ReceivedMessageParser reads (<c>melding-id</c>, <c>type</c>, <c>avsender-id</c>, <c>svar-til</c>,
/// <c>egendefinert-header.*</c>) and the time to live as the AMQP expiration.
/// </summary>
public sealed class Broker(IConfiguration configuration, Accounts accounts, ILogger<Broker> logger) : IAsyncDisposable
{
    private readonly SemaphoreSlim _lock = new(1, 1);
    private IConnection? _connection;
    private IChannel? _channel;

    public async Task Start(CancellationToken cancellationToken)
    {
        var factory = new ConnectionFactory
        {
            HostName = configuration["FiksIO:Amqp:Host"] ?? "fiks-io-broker",
            Port = int.Parse(configuration["FiksIO:Amqp:Port"] ?? "5672"),
            UserName = configuration["FiksIO:Amqp:User"] ?? "fiks-io-fake",
            Password = configuration["FiksIO:Amqp:Password"] ?? "fiks-io-fake",
            ClientProvidedName = "localtest fiks-io fake",
        };

        // The broker may still be starting: the manifest's dependsOn waits for its port, not for its boot to finish.
        for (var attempt = 1; ; attempt++)
        {
            try
            {
                _connection = await factory.CreateConnectionAsync(cancellationToken);
                break;
            }
            catch (Exception e) when (attempt < 60 && !cancellationToken.IsCancellationRequested)
            {
                logger.LogInformation("Broker not ready ({Message}), retrying", e.Message);
                await Task.Delay(TimeSpan.FromSeconds(1), cancellationToken);
            }
        }

        _channel = await _connection.CreateChannelAsync(cancellationToken: cancellationToken);
        foreach (var account in accounts.All)
        {
            await _channel.QueueDeclareAsync(account.Queue, durable: true, exclusive: false, autoDelete: false,
                cancellationToken: cancellationToken);
            logger.LogInformation("Queue {Queue} for {Name} ({Role})", account.Queue, account.Name, account.Role);
        }
    }

    public async Task Deliver(
        Guid receiver, Guid messageId, string messageType, Guid sender, Guid? inReplyTo, long ttlMs,
        IReadOnlyDictionary<string, string>? customHeaders, ReadOnlyMemory<byte> body)
    {
        var headers = new Dictionary<string, object?>
        {
            ["melding-id"] = Encoding.UTF8.GetBytes(messageId.ToString()),
            ["type"] = Encoding.UTF8.GetBytes(messageType),
            ["avsender-id"] = Encoding.UTF8.GetBytes(sender.ToString()),
        };
        if (inReplyTo is { } replyTo)
        {
            headers["svar-til"] = Encoding.UTF8.GetBytes(replyTo.ToString());
        }

        foreach (var (key, value) in customHeaders ?? new Dictionary<string, string>())
        {
            headers["egendefinert-header." + key] = Encoding.UTF8.GetBytes(value);
        }

        var properties = new BasicProperties
        {
            Headers = headers,
            Persistent = true,
            MessageId = messageId.ToString(),
            Expiration = ttlMs > 0 ? ttlMs.ToString(System.Globalization.CultureInfo.InvariantCulture) : null,
        };

        await _lock.WaitAsync();
        try
        {
            await _channel!.BasicPublishAsync("", $"fiksio.konto.{receiver}", mandatory: false, properties, body);
        }
        finally
        {
            _lock.Release();
        }
    }

    public async ValueTask DisposeAsync()
    {
        if (_channel is not null) await _channel.DisposeAsync();
        if (_connection is not null) await _connection.DisposeAsync();
    }
}

public sealed class BrokerStarter(Broker broker) : IHostedService
{
    public Task StartAsync(CancellationToken cancellationToken) => broker.Start(cancellationToken);
    public Task StopAsync(CancellationToken cancellationToken) => Task.CompletedTask;
}
