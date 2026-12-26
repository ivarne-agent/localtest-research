using System.Collections.Concurrent;
using System.Security.Cryptography.X509Certificates;
using System.Text;
using System.Xml.Serialization;
using KS.Fiks.Arkiv.Models.V1.Arkivering.Arkivmeldingkvittering;
using KS.Fiks.Arkiv.Models.V1.Feilmelding;
using KS.Fiks.Arkiv.Models.V1.Meldingstyper;
using KS.Fiks.Crypto;
using KS.Fiks.IO.Crypto.Asic;
using KS.Fiks.IO.Crypto.Configuration;
using KS.Fiks.IO.Crypto.Models;

namespace Localtest.FiksIO;

/// <summary>A message the fake received on its send endpoint, as a test reads it back.</summary>
public sealed record RecordedMessage(
    Guid MessageId, string MessageType, Guid Sender, Guid Receiver, Guid? InReplyTo, long TtlMs,
    IReadOnlyDictionary<string, string> Headers, int EncryptedBytes, DateTimeOffset Received,
    IReadOnlyList<RecordedFile>? Files, string? DecryptionError);

/// <summary>A decrypted file of a message to an archive account; the text is kept for XML (the arkivmelding).</summary>
public sealed record RecordedFile(string Name, int Size, string? Text);

/// <summary>How the archive answers an <c>arkivmelding.opprett</c> from now on, set by a test.</summary>
/// <param name="Outcome"><c>receipt</c> (mottatt, then kvittering), <c>error</c> (mottatt, then ugyldigforespoersel), <c>none</c> (nothing: the app's reply wait runs out), <c>received</c> (mottatt only).</param>
/// <param name="DelaySeconds">Before the replies.</param>
public sealed record ArchiveOutcome(string Outcome = "receipt", double DelaySeconds = 0, string? Description = null)
{
    public static readonly string[] Known = ["receipt", "error", "none", "received"];
}

public sealed class MessageLog
{
    private readonly ConcurrentQueue<RecordedMessage> _messages = new();

    public void Add(RecordedMessage message)
    {
        _messages.Enqueue(message);
        while (_messages.Count > 1000 && _messages.TryDequeue(out _)) { }
    }

    public IReadOnlyList<RecordedMessage> All => [.. _messages];

    public void Clear() => _messages.Clear();
}

/// <summary>
/// The Fiks Arkiv archive behind each <c>archive</c> account: decrypts what arrives (with the account's private key, the
/// KS library's AsicDecrypter), records the files, and answers the sender the way an archive does, through Fiks IO:
/// <c>…arkivmelding.opprett.mottatt</c>, then <c>…arkivmelding.opprett.kvittering</c> with an
/// <c>arkivmelding-kvittering.xml</c> (or an error message type), each <c>svar-til</c> the original message and echoing
/// its <c>klientKorrelasjonsId</c>, encrypted with the sender's certificate from the catalog.
/// </summary>
public sealed class Archive(Accounts accounts, Broker broker, MessageLog log, ILogger<Archive> logger)
{
    private volatile ArchiveOutcome _outcome = new();

    public ArchiveOutcome Outcome { get => _outcome; set => _outcome = value; }

    public async Task<IReadOnlyList<RecordedFile>?> Receive(Account archive, Guid messageId, string messageType, Guid sender,
        IReadOnlyDictionary<string, string> headers, byte[] encrypted)
    {
        IReadOnlyList<RecordedFile> files;
        try
        {
            var decrypter = new AsicDecrypter(DecryptionService.Create(archive.PrivateKeyPem!));
            var payloads = await decrypter.DecryptAndExtractPayloads(Task.FromResult<Stream>(new MemoryStream(encrypted)));
            var list = new List<RecordedFile>();
            foreach (var payload in payloads)
            {
                using var buffer = new MemoryStream();
                // The KS decrypter hands each payload's stream back at its end.
                if (payload.Payload.CanSeek) payload.Payload.Position = 0;
                await payload.Payload.CopyToAsync(buffer);
                var bytes = buffer.ToArray();
                var text = payload.Filename.EndsWith(".xml", StringComparison.OrdinalIgnoreCase) ? Encoding.UTF8.GetString(bytes) : null;
                list.Add(new RecordedFile(payload.Filename, bytes.Length, text));
            }

            files = list;
        }
        catch (Exception e)
        {
            logger.LogWarning(e, "Could not decrypt message {MessageId} to archive {Archive}", messageId, archive.AccountId);
            throw;
        }

        if (messageType == FiksArkivMeldingtype.ArkivmeldingOpprett)
        {
            var outcome = _outcome;
            headers.TryGetValue("klientKorrelasjonsId", out var correlationId);
            _ = Task.Run(() => Answer(archive, sender, messageId, correlationId, outcome));
        }
        else
        {
            logger.LogInformation("Archive {Archive} does not answer {MessageType}", archive.AccountId, messageType);
        }

        return files;
    }

    private async Task Answer(Account archive, Guid sender, Guid inReplyTo, string? correlationId, ArchiveOutcome outcome)
    {
        try
        {
            if (outcome.Outcome == "none")
            {
                return;
            }

            if (outcome.DelaySeconds > 0)
            {
                await Task.Delay(TimeSpan.FromSeconds(outcome.DelaySeconds));
            }

            var replyHeaders = correlationId is null
                ? new Dictionary<string, string>()
                : new Dictionary<string, string> { ["klientKorrelasjonsId"] = correlationId };
            await Reply(archive, sender, inReplyTo, FiksArkivMeldingtype.ArkivmeldingOpprettMottatt, replyHeaders, null);

            switch (outcome.Outcome)
            {
                case "receipt":
                    var receipt = new ArkivmeldingKvittering
                    {
                        RegistreringKvittering = new JournalpostKvittering
                        {
                            SystemID = new KS.Fiks.Arkiv.Models.V1.Metadatakatalog.SystemID { Value = Guid.NewGuid().ToString() },
                            Journalaar = DateTime.Now.Year,
                            Journalsekvensnummer = Random.Shared.Next(1, 99999),
                            Journalpostnummer = 1,
                        },
                    };
                    await Reply(archive, sender, inReplyTo, FiksArkivMeldingtype.ArkivmeldingOpprettKvittering, replyHeaders,
                        ("arkivmelding-kvittering.xml", Xml(receipt)));
                    break;
                case "error":
                    var error = new Ugyldigforespoersel { Feilmelding = outcome.Description ?? "Arkivmeldingen er ugyldig (localtest fake)" };
                    await Reply(archive, sender, inReplyTo, FiksArkivMeldingtype.Ugyldigforespørsel, replyHeaders,
                        ("feilmelding.xml", Xml(error)));
                    break;
            }
        }
        catch (Exception e)
        {
            logger.LogError(e, "Archive {Archive} failed to answer {InReplyTo}", archive.AccountId, inReplyTo);
        }
    }

    private async Task Reply(Account archive, Guid to, Guid inReplyTo, string messageType,
        Dictionary<string, string> headers, (string Name, string Content)? payload)
    {
        var receiver = accounts.Get(to) ?? throw new InvalidOperationException($"Unknown sender account {to}: no certificate to encrypt the reply with.");
        byte[] body = [];
        if (payload is { } file)
        {
            using var signing = X509Certificate2.CreateFromPem(archive.CertificatePem, archive.PrivateKeyPem);
            var encrypter = new AsicEncrypter(new AsiceBuilderFactory(), new EncryptionServiceFactory(),
                AsicSigningCertificateHolderFactory.Create(new AsiceSigningConfiguration(signing)));
            var receiverCertificate = new Org.BouncyCastle.X509.X509CertificateParser().ReadCertificate(Encoding.ASCII.GetBytes(receiver.CertificatePem));
            await using var encrypted = encrypter.Encrypt(receiverCertificate, [new StringPayload(file.Content, file.Name)]);
            using var buffer = new MemoryStream();
            // The KS encrypter hands its stream back at its end.
            if (encrypted.CanSeek) encrypted.Position = 0;
            await encrypted.CopyToAsync(buffer);
            body = buffer.ToArray();
        }

        var messageId = Guid.NewGuid();
        await broker.Deliver(to, messageId, messageType, archive.AccountId, inReplyTo, (long)TimeSpan.FromDays(1).TotalMilliseconds, headers, body);
        log.Add(new RecordedMessage(messageId, messageType, archive.AccountId, to, inReplyTo, 0, headers, body.Length,
            DateTimeOffset.UtcNow, payload is { } p ? [new RecordedFile(p.Name, Encoding.UTF8.GetByteCount(p.Content), p.Content)] : [], null));
        logger.LogInformation("Archive {Archive} answered {InReplyTo} with {MessageType}", archive.AccountId, inReplyTo, messageType);
    }

    private static string Xml<T>(T value)
    {
        var serializer = new XmlSerializer(typeof(T));
        using var writer = new Utf8StringWriter();
        serializer.Serialize(writer, value);
        return writer.ToString();
    }

    private sealed class Utf8StringWriter : StringWriter
    {
        public override Encoding Encoding => Encoding.UTF8;
    }
}
