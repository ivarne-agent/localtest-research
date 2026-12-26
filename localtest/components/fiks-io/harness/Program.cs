// Drives the Fiks IO fake. Usage:
//   dotnet run -- ks-plain <api origin, http://127.0.0.1:PORT> <amqp host:port>
//       KS.Fiks.IO.Client 8.0.2, configured as app-lib's FiksIOClient.ReplaceClient configures it, but with plain AMQP and
//       an http API: what app-lib would do with the proposed upstream change. Sends an arkivmelding.opprett to the
//       archive account and waits for mottatt + kvittering (then an error outcome).
//   dotnet run -- applib-validate
//       App-lib's own options validation of FiksIOSettings.ApiHost, as an app on the stack would meet it today.
//   dotnet run -- applib <https api host> <amqps host:port>
//       App-lib's own FiksIOClient (Altinn.App.Clients.Fiks), unchanged: needs TLS on both and the API on 443.
using System.Collections.Concurrent;
using System.Net.Http.Json;
using System.Security.Cryptography;
using System.Security.Cryptography.X509Certificates;
using System.Text;
using Altinn.App.Clients.Fiks.Extensions;
using Altinn.App.Clients.Fiks.FiksIO;
using Altinn.App.Clients.Fiks.FiksIO.Models;
using Altinn.App.Core.Features.Maskinporten;
using Altinn.App.Core.Features.Maskinporten.Models;
using Altinn.App.Core.Internal.App;
using Altinn.App.Core.Models;
using Altinn.Platform.Storage.Interface.Models;
using KS.Fiks.Arkiv.Models.V1.Meldingstyper;
using KS.Fiks.IO.Client;
using KS.Fiks.IO.Client.Configuration;
using KS.Fiks.IO.Client.Models;
using KS.Fiks.IO.Crypto.Configuration;
using KS.Fiks.IO.Crypto.Models;
using KS.Fiks.IO.Send.Client.Configuration;
using Microsoft.Extensions.Configuration;
using Microsoft.Extensions.DependencyInjection;
using Microsoft.Extensions.Hosting;
using Microsoft.Extensions.Logging;
using Microsoft.Extensions.Options;
using RabbitMQ.Client;
using AltinnMaskinporten = Altinn.App.Core.Features.Maskinporten.IMaskinportenClient;
using FiksMaskinporten = Ks.Fiks.Maskinporten.Client;

var appAccount = Guid.Parse("f1c5a000-0000-4000-8000-00000000c001");
var archiveAccount = Guid.Parse("f1c5a000-0000-4000-8000-00000000a001");
var integrationId = Guid.Parse("f1c5a000-0000-4000-8000-0000000001d1");
const string integrationPassword = "localtest";
var keysDir = Path.Combine(AppContext.BaseDirectory, "../../../../config/keys");
var appPrivateKey = File.ReadAllText(Path.Combine(keysDir, "app.key"));
var arkivmelding = """
    <?xml version="1.0" encoding="utf-8"?>
    <arkivmelding xmlns="https://ks-no.github.io/standarder/fiks-protokoll/fiks-arkiv/arkivmelding/opprett/v1">
      <system>Altinn Studio</system>
      <regel>localtest-harness</regel>
      <antallFiler>1</antallFiler>
      <registrering xmlns:xsi="http://www.w3.org/2001/XMLSchema-instance" xsi:type="journalpost">
        <tittel>Søknad fra localtest</tittel>
      </registrering>
    </arkivmelding>
    """;

int failures = 0;
void Check(bool ok, string what)
{
    Console.WriteLine($"  {(ok ? "ok  " : "FAIL")} {what}");
    if (!ok) failures++;
}

switch (args.FirstOrDefault())
{
    case "ks-plain":
        await KsPlain(new Uri(args[1]), args[2]);
        break;
    case "applib-validate":
        await AppLibValidate();
        break;
    case "applib":
        await AppLib(args[1], args[2], args.Length > 3 ? new Uri(args[3]) : null);
        break;
    default:
        Console.WriteLine("usage: ks-plain <api origin> <amqp host:port> | applib-validate | applib <https api host> <amqps host:port> [control origin]");
        return 2;
}

Console.WriteLine(failures == 0 ? "all checks passed" : $"{failures} check(s) failed");
return failures == 0 ? 0 : 1;

async Task KsPlain(Uri api, string amqp)
{
    var control = new HttpClient { BaseAddress = new Uri(api, "/fiks-io/localtest/api/") };
    (await control.DeleteAsync("")).EnsureSuccessStatusCode();
    using var loggerFactory = LoggerFactory.Create(b => b.AddSimpleConsole(o => o.SingleLine = true).SetMinimumLevel(LogLevel.Warning));
    var (amqpHost, amqpPort) = (amqp.Split(':')[0], int.Parse(amqp.Split(':')[1]));

    // As app-lib's FiksIOClient.ReplaceClient builds it (prefetch 1, its own self-signed ASiC-E signing certificate,
    // the account's private key), except SslOption.Enabled = false and the API's scheme and port, which app-lib fixes
    // to TLS and https:443 today.
    var configuration = new FiksIOConfiguration(
        amqpConfiguration: new AmqpConfiguration(amqpHost, amqpPort, sslOption: new SslOption { Enabled = false },
            applicationName: "localtest harness (ttd-harness)", prefetchCount: 1),
        apiConfiguration: new ApiConfiguration(api.Scheme, api.Host, api.Port),
        asiceSigningConfiguration: new AsiceSigningConfiguration(SigningCertificate()),
        integrasjonConfiguration: new IntegrasjonConfiguration(integrationId, integrationPassword),
        kontoConfiguration: new KontoConfiguration(appAccount, appPrivateKey));

    Console.WriteLine($"KS.Fiks.IO.Client {typeof(FiksIOClient).Assembly.GetName().Version}: API {api}, AMQP {amqp} (plain)");
    var started = DateTime.UtcNow;
    await using var client = await FiksIOClient.CreateAsync(configuration, loggerFactory, maskinportenClient: new KsMaskinporten());
    Check(await client.IsOpenAsync(), $"connected (catalog lookup of its own key, AMQP login through the auth backend) in {(DateTime.UtcNow - started).TotalMilliseconds:0} ms");

    var received = new BlockingCollection<(string Type, Guid? InReplyTo, string? Correlation, List<(string Name, string Text)> Files)>();
    await client.NewSubscriptionAsync(async args =>
    {
        var files = new List<(string, string)>();
        if (args.Melding.HasPayload)
        {
            foreach (var payload in await args.Melding.DecryptedPayloads)
            {
                // KS hands each decrypted payload's stream back at its end.
                if (payload.Payload.CanSeek) payload.Payload.Position = 0;
                using var reader = new StreamReader(payload.Payload);
                files.Add((payload.Filename, await reader.ReadToEndAsync()));
            }
        }

        received.Add((args.Melding.MeldingType, args.Melding.SvarPaMelding, args.Melding.KlientKorrelasjonsId, files));
        await args.SvarSender.AckAsync();
    });

    foreach (var (outcome, expectedFinal) in new[] { ("receipt", FiksArkivMeldingtype.ArkivmeldingOpprettKvittering), ("error", FiksArkivMeldingtype.Ugyldigforespørsel) })
    {
        Console.WriteLine($"archive outcome '{outcome}'");
        (await control.PutAsJsonAsync("archive/outcome", new { outcome, delaySeconds = 0.5 })).EnsureSuccessStatusCode();
        var correlation = Guid.NewGuid().ToString();
        var sent = await client.Send(
            new MeldingRequest(appAccount, archiveAccount, FiksArkivMeldingtype.ArkivmeldingOpprett, TimeSpan.FromDays(1),
                klientKorrelasjonsId: correlation),
            [new StringPayload(arkivmelding, "arkivmelding.xml"), new StringPayload("%PDF-1.7 fake", "skjema.pdf")]);
        Check(sent.MeldingId != Guid.Empty, $"sent {sent.MeldingType} as {sent.MeldingId}");
        var replies = new List<(string Type, Guid? InReplyTo, string? Correlation, List<(string Name, string Text)> Files)>();
        var t0 = DateTime.UtcNow;
        while (replies.Count < 2 && received.TryTake(out var reply, TimeSpan.FromSeconds(10)))
        {
            replies.Add(reply);
            Console.WriteLine($"    got {reply.Type} after {(DateTime.UtcNow - t0).TotalMilliseconds:0} ms, svar-til {reply.InReplyTo}, klientKorrelasjonsId {reply.Correlation}, files [{string.Join(", ", reply.Files.Select(f => $"{f.Name} {f.Text.Length} chars"))}]");
        }

        Check(replies.Count == 2 && replies[0].Type == FiksArkivMeldingtype.ArkivmeldingOpprettMottatt, "first reply: mottatt");
        Check(replies.Count == 2 && replies[1].Type == expectedFinal, $"second reply: {expectedFinal}");
        Check(replies.All(r => r.InReplyTo == sent.MeldingId && r.Correlation == correlation), "both answer the sent message and echo klientKorrelasjonsId");
        if (replies.Count == 2 && replies[1].Files.FirstOrDefault() is { Text: { } xml })
        {
            Console.WriteLine("    " + xml.ReplaceLineEndings(" ")[..Math.Min(400, xml.Length)]);
        }
    }

    // The test API's JSON escapes < and >; read it as JSON.
    var recorded = System.Text.Json.JsonDocument.Parse(await control.GetStringAsync("messages")).RootElement.EnumerateArray()
        .SelectMany(m => m.TryGetProperty("files", out var f) && f.ValueKind == System.Text.Json.JsonValueKind.Array ? f.EnumerateArray() : [])
        .Select(f => f.TryGetProperty("text", out var t) ? t.GetString() : null);
    Check(recorded.Any(t => t?.Contains("<tittel>Søknad fra localtest</tittel>") == true), "the fake decrypted and recorded the arkivmelding (GET /fiks-io/localtest/api/messages)");
}

async Task AppLibValidate()
{
    foreach (var apiHost in new[] { "http://local.altinn.cloud:8000", "https://local.altinn.cloud:8443", "https://local.altinn.cloud" })
    {
        using var host = AppLibHost(apiHost, "amqp://127.0.0.1:5672");
        try
        {
            _ = host.Services.GetRequiredService<IOptions<FiksIOSettings>>().Value;
            Console.WriteLine($"  ApiHost {apiHost}: accepted");
        }
        catch (OptionsValidationException e)
        {
            Console.WriteLine($"  ApiHost {apiHost}: refused: {e.Message}");
        }
    }
}

async Task AppLib(string apiHost, string amqpHost, Uri? controlOrigin)
{
    using var host = AppLibHost(apiHost, amqpHost);
    var client = host.Services.GetRequiredService<Altinn.App.Clients.Fiks.FiksIO.IFiksIOClient>();
    var replies = new BlockingCollection<FiksIOReceivedMessage>();
    var started = DateTime.UtcNow;
    await client.OnMessageReceived(async message =>
    {
        replies.Add(message);
        await message.Responder.Ack();
    });
    Check(await client.IsHealthy(), $"app-lib FiksIOClient subscribed in {(DateTime.UtcNow - started).TotalMilliseconds:0} ms");
    var correlation = Guid.NewGuid().ToString();
    var response = await client.SendMessage(new FiksIOMessageRequest(
        Recipient: archiveAccount,
        MessageType: FiksArkivMeldingtype.ArkivmeldingOpprett,
        SendersReference: Guid.NewGuid(),
        MessageLifetime: TimeSpan.FromDays(1),
        Payload: [new FiksIOMessagePayload("arkivmelding.xml", Encoding.UTF8.GetBytes(arkivmelding))],
        CorrelationId: correlation));
    Check(response.MessageId != Guid.Empty, $"app-lib sent {response.MessageType} as {response.MessageId}");
    for (var i = 0; i < 2 && replies.TryTake(out var reply, TimeSpan.FromSeconds(10)); i++)
    {
        Console.WriteLine($"    got {reply.Message.MessageType}, in reply to {reply.Message.InReplyToMessage}, correlation {reply.Message.CorrelationId}");
        Check(reply.Message.InReplyToMessage == response.MessageId && reply.Message.CorrelationId == correlation, "answers the sent message, echoes the correlation id");
    }

    await client.DisposeAsync();
}

IHost AppLibHost(string apiHost, string amqpHost)
{
    var builder = Host.CreateApplicationBuilder();
    builder.Logging.SetMinimumLevel(LogLevel.Warning);
    builder.Configuration.AddInMemoryCollection(new Dictionary<string, string?>
    {
        // What a runner would set for the app (FiksIOSettings is the default section of AddFiksIOClient).
        ["FiksIOSettings:AccountId"] = appAccount.ToString(),
        ["FiksIOSettings:IntegrationId"] = integrationId.ToString(),
        ["FiksIOSettings:IntegrationPassword"] = integrationPassword,
        ["FiksIOSettings:AccountPrivateKeyBase64"] = Convert.ToBase64String(Encoding.UTF8.GetBytes(appPrivateKey)),
        ["FiksIOSettings:ApiHost"] = apiHost,
        ["FiksIOSettings:AmqpHost"] = amqpHost,
    });
    builder.Services.AddFiksIOClient();
    builder.Services.AddHttpClient();
    builder.Services.AddSingleton<AltinnMaskinporten, AppLibMaskinporten>();
    builder.Services.AddSingleton<IAppMetadata, HarnessAppMetadata>();
    return builder.Build();
}

static X509Certificate2 SigningCertificate()
{
    using var rsa = RSA.Create(2048);
    var request = new CertificateRequest("CN=localtest harness", rsa, HashAlgorithmName.SHA256, RSASignaturePadding.Pkcs1);
    return request.CreateSelfSigned(DateTimeOffset.UtcNow.AddMinutes(-1), DateTimeOffset.UtcNow.AddDays(1));
}


static class Jwt
{
    public static string UnsignedJwt(string scope)
    {
        static string B64(string s) => Convert.ToBase64String(Encoding.UTF8.GetBytes(s)).TrimEnd('=').Replace('+', '-').Replace('/', '_');
        var exp = DateTimeOffset.UtcNow.AddMinutes(30).ToUnixTimeSeconds();
        return $"{B64("{\"alg\":\"none\"}")}.{B64($"{{\"scope\":\"{scope}\",\"exp\":{exp},\"iss\":\"harness\"}}")}.c2ln";
    }
}

/// <summary>Stands in for the stack's Maskinporten fake, as KS's client sees a token.</summary>
sealed class KsMaskinporten : FiksMaskinporten.IMaskinportenClient
{
    public Task<FiksMaskinporten.MaskinportenToken> GetAccessToken(IEnumerable<string> scopes) => GetAccessToken(string.Join(' ', scopes));
    public Task<FiksMaskinporten.MaskinportenToken> GetAccessToken(string scopes) =>
        Task.FromResult<FiksMaskinporten.MaskinportenToken>(new Token(Jwt.UnsignedJwt(scopes), 1800));
    public Task<FiksMaskinporten.MaskinportenToken> GetAccessToken(KS.Fiks.Maskinporten.Client.TokenRequest tokenRequest) => GetAccessToken(tokenRequest.Scopes);
    public Task<FiksMaskinporten.MaskinportenToken> GetDelegatedAccessToken(string consumerOrg, IEnumerable<string> scopes) => throw new NotSupportedException();
    public Task<FiksMaskinporten.MaskinportenToken> GetDelegatedAccessToken(string consumerOrg, string scopes) => throw new NotSupportedException();
    public Task<FiksMaskinporten.MaskinportenToken> GetDelegatedAccessTokenForAudience(string consumerOrg, string audience, IEnumerable<string> scopes) => throw new NotSupportedException();
    public Task<FiksMaskinporten.MaskinportenToken> GetDelegatedAccessTokenForAudience(string consumerOrg, string audience, string scopes) => throw new NotSupportedException();
    public Task<FiksMaskinporten.MaskinportenToken> GetOnBehalfOfAccessToken(string consumerOrg, IEnumerable<string> scopes) => throw new NotSupportedException();
    public Task<FiksMaskinporten.MaskinportenToken> GetOnBehalfOfAccessToken(string consumerOrg, string scopes) => throw new NotSupportedException();

    private sealed class Token(string token, int expiresIn) : FiksMaskinporten.MaskinportenToken(token, expiresIn);
}

/// <summary>Stands in for app-lib's Maskinporten client against the stack's fake.</summary>
sealed class AppLibMaskinporten : AltinnMaskinporten
{
    public Task<JwtToken> GetAccessToken(IEnumerable<string> scopes, CancellationToken cancellationToken = default) =>
        Task.FromResult(JwtToken.Parse(Jwt.UnsignedJwt(string.Join(' ', scopes))));
    public Task<JwtToken> GetAccessToken(MaskinportenTokenRequest request, CancellationToken cancellationToken = default) => throw new NotSupportedException();
    public Task<JwtToken> GetAltinnExchangedToken(IEnumerable<string> scopes, CancellationToken cancellationToken = default) => throw new NotSupportedException();
    public Task<JwtToken> GetAltinnExchangedToken(MaskinportenTokenRequest request, CancellationToken cancellationToken = default) => throw new NotSupportedException();
}

sealed class HarnessAppMetadata : IAppMetadata
{
    private static readonly ApplicationMetadata Metadata = new("ttd/fiks-harness") { Org = "ttd" };
    public ApplicationMetadata ApplicationMetadata => Metadata;
    public string XacmlPolicy => throw new NotSupportedException();
    public string ProcessDefinition => throw new NotSupportedException();
}
