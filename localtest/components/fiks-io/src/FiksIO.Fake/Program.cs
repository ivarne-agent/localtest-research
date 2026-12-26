using System.Text.Json;
using KS.Fiks.IO.Send.Client.Models;
using Localtest.FiksIO;
using Newtonsoft.Json;

// The Fiks IO fake (see ../../README.md). Listens on 8080 (ASPNETCORE_HTTP_PORTS), the stack's convention:
//   POST /fiks-io/api/v1/send                                 a KS client's send: multipart metadata + encrypted data
//   GET  /fiks-io/katalog/api/v1/kontoer/{id}[/status|/offentligNokkel], GET …/lookup   the catalog
//   POST /rabbitmq/auth/{user|vhost|resource|topic}           RabbitMQ's HTTP auth backend for the integrations' logins
//   /fiks-io/localtest/api/…                                  the test API: messages, the archive's outcome, reset
//   GET  /health
var builder = WebApplication.CreateBuilder(args);
builder.Services.AddSingleton(sp => new Accounts(
    sp.GetRequiredService<IConfiguration>()["FiksIO:AccountsFile"] ?? "/etc/fiks-io/accounts.json"));
builder.Services.AddSingleton<Broker>();
builder.Services.AddHostedService<BrokerStarter>();
builder.Services.AddSingleton<MessageLog>();
builder.Services.AddSingleton<Archive>();
var app = builder.Build();

app.MapGet("/health", () => "Healthy");

// The send endpoint (KS.Fiks.IO.Send.Client's FiksIOSender): Authorization (a Maskinporten token), IntegrasjonId and
// IntegrasjonPassord headers; multipart "metadata" (MeldingSpesifikasjonApiModel) and "data" (the ASiC-E, encrypted
// for the receiver). Answers 202 with SendtMeldingApiModel and delivers to the receiver's queue.
app.MapPost("/fiks-io/api/v1/send", async (HttpRequest request, Accounts accounts, Broker broker, Archive archive,
    MessageLog log, ILogger<Program> logger) =>
{
    if (!accounts.IsKnownIntegration(request.Headers["IntegrasjonId"], request.Headers["IntegrasjonPassord"])
        || !request.Headers.Authorization.ToString().StartsWith("Bearer ", StringComparison.OrdinalIgnoreCase))
    {
        return Results.Text("Unknown integration or no bearer token (localtest fake)", statusCode: 401);
    }

    var form = await request.ReadFormAsync();
    var metadata = JsonConvert.DeserializeObject<MeldingSpesifikasjonApiModel>(form["metadata"].ToString());
    if (metadata is null)
    {
        return Results.Text("No metadata part", statusCode: 400);
    }

    if (accounts.Get(metadata.MottakerKontoId) is not { } receiver)
    {
        return Results.Text($"Unknown receiver account {metadata.MottakerKontoId} (localtest fake: see accounts.json)", statusCode: 400);
    }

    byte[] data = [];
    if (form.Files["data"] is { } file)
    {
        using var buffer = new MemoryStream();
        await file.CopyToAsync(buffer);
        data = buffer.ToArray();
    }

    var messageId = Guid.NewGuid();
    var headers = metadata.Headere ?? new Dictionary<string, string>();
    IReadOnlyList<RecordedFile>? files = null;
    string? decryptionError = null;
    if (receiver.IsArchive)
    {
        try
        {
            files = await archive.Receive(receiver, messageId, metadata.MeldingType, metadata.AvsenderKontoId, headers, data);
        }
        catch (Exception e)
        {
            decryptionError = e.Message;
        }
    }

    await broker.Deliver(receiver.AccountId, messageId, metadata.MeldingType, metadata.AvsenderKontoId,
        metadata.SvarPaMelding, metadata.Ttl, headers, data);
    log.Add(new RecordedMessage(messageId, metadata.MeldingType, metadata.AvsenderKontoId, receiver.AccountId,
        metadata.SvarPaMelding, metadata.Ttl, headers, data.Length, DateTimeOffset.UtcNow, files, decryptionError));
    logger.LogInformation("Sent {MessageType} {MessageId} from {Sender} to {Receiver}", metadata.MeldingType, messageId,
        metadata.AvsenderKontoId, receiver.AccountId);

    var sent = new SendtMeldingApiModel
    {
        MeldingId = messageId,
        MeldingType = metadata.MeldingType,
        AvsenderKontoId = metadata.AvsenderKontoId,
        MottakerKontoId = metadata.MottakerKontoId,
        Ttl = metadata.Ttl,
        SvarPaMelding = metadata.SvarPaMelding,
        Headere = headers,
    };
    // 202, as Fiks IO answers (FiksIOSender refuses anything else).
    return Results.Text(JsonConvert.SerializeObject(sent), "application/json", statusCode: 202);
});

// The catalog: the public key a sender encrypts with (unauthenticated in Fiks IO), and the account lookups.
var catalog = app.MapGroup("/fiks-io/katalog/api/v1");
catalog.MapGet("/kontoer/{id:guid}/offentligNokkel", (Guid id, Accounts accounts) =>
    accounts.Get(id) is { } account
        ? Results.Text(JsonConvert.SerializeObject(new KontoOffentligNokkel
        {
            Nokkel = account.CertificatePem,
            ValidFrom = account.Certificate!.NotBefore.ToUniversalTime(),
            ValidTo = account.Certificate.NotAfter.ToUniversalTime(),
            Serial = account.Certificate.SerialNumber,
            SubjectDN = account.Certificate.Subject,
            IssuerDN = account.Certificate.Issuer,
        }), "application/json")
        : Results.NotFound());
catalog.MapGet("/kontoer/{id:guid}", (Guid id, Accounts accounts) =>
    accounts.Get(id) is { } account ? Results.Text(JsonConvert.SerializeObject(Konto(account)), "application/json") : Results.NotFound());
catalog.MapGet("/kontoer/{id:guid}/status", (Guid id, Accounts accounts) =>
    accounts.Get(id) is { } account ? Results.Text(JsonConvert.SerializeObject(Konto(account).Status), "application/json") : Results.NotFound());
// Lookup by identifier (ORG_NO.<orgnr>) and message type: the archive account with that organisation number.
catalog.MapGet("/lookup", (HttpRequest request, Accounts accounts) =>
{
    var identifier = request.Query["identifikator"].ToString();
    var orgNumber = identifier.Contains('.') ? identifier[(identifier.IndexOf('.') + 1)..] : identifier;
    return accounts.All.FirstOrDefault(a => a.OrganizationNumber == orgNumber) is { } account
        ? Results.Text(JsonConvert.SerializeObject(Konto(account)), "application/json")
        : Results.NotFound();
});

// RabbitMQ's HTTP auth backend (rabbitmq_auth_backend_http): an integration logs in with its id as the user name and
// "<integration password> <Maskinporten token>" as the password (KS's MaskinportenCredentialsProvider). The token is not
// checked: the stack's Maskinporten fake issued it. Its own internal user (the fake's) is the internal backend's.
var auth = app.MapGroup("/rabbitmq/auth");
auth.MapPost("/user", async (HttpRequest request, Accounts accounts) =>
{
    var form = await request.ReadFormAsync();
    var password = form["password"].ToString();
    var integrationPassword = password.Contains(' ') ? password[..password.IndexOf(' ')] : password;
    return Results.Text(accounts.IsKnownIntegration(form["username"], integrationPassword) ? "allow" : "deny");
});
auth.MapPost("/vhost", () => Results.Text("allow"));
auth.MapPost("/resource", () => Results.Text("allow"));
auth.MapPost("/topic", () => Results.Text("allow"));

// The test API.
var control = app.MapGroup("/fiks-io/localtest/api");
control.MapGet("/messages", (MessageLog log) => Results.Json(log.All, JsonOptions()));
control.MapGet("/accounts", (Accounts accounts) => Results.Json(
    accounts.All.Select(a => new { a.AccountId, a.Name, a.Role, a.OrganizationNumber, a.IntegrationId }), JsonOptions()));
control.MapGet("/archive/outcome", (Archive archive) => Results.Json(archive.Outcome, JsonOptions()));
control.MapPut("/archive/outcome", (ArchiveOutcome outcome, Archive archive) =>
{
    if (!ArchiveOutcome.Known.Contains(outcome.Outcome) || outcome.DelaySeconds < 0)
    {
        return Results.Text($"outcome must be one of {string.Join(", ", ArchiveOutcome.Known)}, delaySeconds 0 or more", statusCode: 400);
    }

    archive.Outcome = outcome;
    return Results.NoContent();
});
control.MapDelete("", (MessageLog log, Archive archive) =>
{
    log.Clear();
    archive.Outcome = new ArchiveOutcome();
    return Results.NoContent();
});

app.Run();

static KatalogKonto Konto(Account account) => new()
{
    KontoId = account.AccountId,
    KontoNavn = account.Name,
    FiksOrgId = account.AccountId,
    FiksOrgNavn = account.Name,
    Organisasjonsnummer = account.OrganizationNumber,
    Status = new KontoSvarStatus { GyldigAvsender = true, GyldigMottaker = true, AntallKonsumenter = 1 },
};

static JsonSerializerOptions JsonOptions() => new(JsonSerializerDefaults.Web) { WriteIndented = true };
