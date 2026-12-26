// Drives the eFormidling fake with app-lib 9's own EFormidlingClient, resolved from the DI registration an app makes
// (AddEFormidling().WithMetadata<T>()), in the order DefaultEFormidlingService calls it, and classifies the statuses
// with app-lib's own EFormidlingStatusReader. Internal app-lib members are reached by reflection: this is a test
// harness, not app code. Usage: dotnet run -- <base URL of the fake's /eformidling/api/>
using System.Net.Http.Json;
using System.Reflection;
using System.Text;
using Altinn.App.Core.EFormidling.Extensions;
using Altinn.App.Core.EFormidling.Interface;
using Altinn.App.Core.EFormidling.Models;
using Altinn.App.Core.EFormidling.Models.SBD;
using Altinn.App.Core.Features;
using Altinn.App.Core.Features.Auth;
using Altinn.App.Core.Features.Maskinporten;
using Altinn.App.Core.Features.Maskinporten.Models;
using Altinn.App.Core.Helpers;
using Altinn.App.Core.Models;
using Microsoft.Extensions.Configuration;
using Microsoft.Extensions.DependencyInjection;
using Microsoft.Extensions.Hosting;
using Microsoft.Extensions.Logging;

string baseUrl = args.Length > 0 ? args[0] : "http://127.0.0.1:5000/eformidling/api/";
var origin = new Uri(baseUrl).GetLeftPart(UriPartial.Authority);
var control = new HttpClient { BaseAddress = new Uri(origin + "/localtest/api/eformidling/") };

var builder = Host.CreateApplicationBuilder();
builder.Logging.SetMinimumLevel(LogLevel.Warning);
builder.Configuration.AddInMemoryCollection(new Dictionary<string, string?>
{
    // What the runner would write into the app's runtime-config (studioctl) or environment (Aspire).
    ["EFormidlingClientSettings:BaseUrl"] = baseUrl,
});
builder.Services.AddEFormidling().WithMetadata<NoMetadata>();
builder.Services.AddSingleton<IMaskinportenClient, FakeMaskinporten>();
builder.Services.AddSingleton<IAuthenticationContext, NoAuthenticationContext>();
var core = typeof(IEFormidlingClient).Assembly;
builder.Services.AddSingleton(
    core.GetType("Altinn.App.Core.Internal.Auth.IAuthenticationTokenResolver", throwOnError: true)!,
    core.GetType("Altinn.App.Core.Internal.Auth.AuthenticationTokenResolver", throwOnError: true)!);
using var host = builder.Build();
var client = host.Services.GetRequiredService<IEFormidlingClient>();
Console.WriteLine($"app-lib {core.GetName().Version} ({core.GetCustomAttribute<AssemblyInformationalVersionAttribute>()?.InformationalVersion}), client {client.GetType().FullName}");
Console.WriteLine($"fake at {baseUrl}");

var classify = core.GetType("Altinn.App.Core.EFormidling.Implementation.EFormidlingStatusReader", true)!
    .GetMethod("Classify", BindingFlags.NonPublic | BindingFlags.Static)!;
var service = core.GetType("Altinn.App.Core.EFormidling.Implementation.DefaultEFormidlingService", true)!;
var isAlreadyExists = service.GetMethod("IsMessageAlreadyExistsError", BindingFlags.NonPublic | BindingFlags.Static)!;
var isDuplicateFile = service.GetMethod("IsDuplicateFilenameError", BindingFlags.NonPublic | BindingFlags.Static)!;

int failures = 0;
void Check(bool ok, string what)
{
    Console.WriteLine($"  {(ok ? "ok  " : "FAIL")} {what}");
    if (!ok) failures++;
}

(await control.DeleteAsync("")).EnsureSuccessStatusCode();
await SetOutcome("*", "delivered", 2);
await SetOutcome("974760673", "failed", 0, "Mottaker finnes ikke i adresseregisteret");
await SetOutcome("889640782", "rejected", 0, "Mottaker støtter ikke prosessen");
await SetOutcome("983887457", "pending", 0);

Console.WriteLine("1. delivered after 2 s (receiver 910075918)");
string id = Guid.NewGuid().ToString();
var created = await client.CreateMessage(Sbd(id, "910075918"));
Check(created.StandardBusinessDocumentHeader?.DocumentIdentification?.InstanceIdentifier == id, "create answers the SBD with the message id");
await client.UploadAttachment(new MemoryStream(Encoding.UTF8.GetBytes("<arkivmelding/>")), id, "arkivmelding.xml");
await client.UploadAttachment(new MemoryStream(new byte[2048]), id, "skjema.pdf");
await client.SendMessage(id);
var first = await Classify(id);
Check(first.State == EFormidlingDeliveryState.Pending, $"right after the send: {first.State} ({first.Status})");
var start = DateTime.UtcNow;
EFormidlingShipmentStatus last = first;
while (last.State == EFormidlingDeliveryState.Pending && DateTime.UtcNow - start < TimeSpan.FromSeconds(10))
{
    await Task.Delay(500);
    last = await Classify(id);
}
Check(last.State == EFormidlingDeliveryState.Delivered, $"after {(DateTime.UtcNow - start).TotalSeconds:0.0} s: {last.State} ({last.Status})");

Console.WriteLine("2. the retry paths DefaultEFormidlingService takes");
try
{
    await client.CreateMessage(Sbd(id, "910075918"));
    Check(false, "a second create of the same id is refused");
}
catch (PlatformHttpException e)
{
    Check((bool)isAlreadyExists.Invoke(null, [e])!, $"second create: {(int)e.StatusCode}, IsMessageAlreadyExistsError = true");
}
string id2 = Guid.NewGuid().ToString();
await client.CreateMessage(Sbd(id2, "910075918"));
await client.UploadAttachment(new MemoryStream([1, 2, 3]), id2, "arkivmelding.xml");
try
{
    await client.UploadAttachment(new MemoryStream([1, 2, 3]), id2, "arkivmelding.xml");
    Check(false, "a second upload of the same file name is refused");
}
catch (PlatformHttpException e)
{
    Check((bool)isDuplicateFile.Invoke(null, [e])!, $"second upload: {(int)e.StatusCode}, IsDuplicateFilenameError = true");
}

Console.WriteLine("3. failed (receiver 974760673)");
string id3 = Guid.NewGuid().ToString();
await client.CreateMessage(Sbd(id3, "974760673"));
await client.UploadAttachment(new MemoryStream([1]), id3, "arkivmelding.xml");
await client.SendMessage(id3);
var failed = await Classify(id3);
Check(failed.State == EFormidlingDeliveryState.Failed, $"{failed.State} ({failed.Status}: {failed.Description})");

Console.WriteLine("4. rejected at create (receiver 889640782)");
try
{
    await client.CreateMessage(Sbd(Guid.NewGuid().ToString(), "889640782"));
    Check(false, "create is refused");
}
catch (PlatformHttpException e)
{
    Check((int)e.StatusCode == 400, $"create: {(int)e.StatusCode}, body {Truncate(e.Response.Content)}");
}

Console.WriteLine("5. pending (receiver 983887457)");
string id5 = Guid.NewGuid().ToString();
await client.CreateMessage(Sbd(id5, "983887457"));
await client.SendMessage(id5);
await Task.Delay(1000);
var pending = await Classify(id5);
Check(pending.State == EFormidlingDeliveryState.Pending, $"{pending.State} ({pending.Status})");

Console.WriteLine("6. what a test reads back (GET /localtest/api/eformidling/messages/{id})");
Console.WriteLine(Truncate(await control.GetStringAsync($"messages/{id}"), 1600));

Console.WriteLine(failures == 0 ? "all checks passed" : $"{failures} check(s) failed");
return failures == 0 ? 0 : 1;

async Task<EFormidlingShipmentStatus> Classify(string messageId) =>
    (EFormidlingShipmentStatus)classify.Invoke(null, [await client.GetMessageStatusById(messageId)])!;

async Task SetOutcome(string receiver, string outcome, double delaySeconds, string? description = null) =>
    (await control.PutAsJsonAsync($"outcomes/{receiver}", new { outcome, delaySeconds, description })).EnsureSuccessStatusCode();

static string Truncate(string s, int max = 300) => s.Length <= max ? s : s[..max] + "…";

// The SBD DefaultEFormidlingService builds (ConstructStandardBusinessDocument), with a tt02-like sender.
static StandardBusinessDocument Sbd(string instanceGuid, string receiver) => new()
{
    StandardBusinessDocumentHeader = new StandardBusinessDocumentHeader
    {
        HeaderVersion = "1.0",
        Sender = [new Sender { Identifier = new Identifier { Value = "0192:991825827", Authority = "iso6523-actorid-upis" } }],
        Receiver = [new Receiver { Identifier = new Identifier { Value = $"0192:{receiver}", Authority = "iso6523-actorid-upis" } }],
        DocumentIdentification = new DocumentIdentification
        {
            InstanceIdentifier = instanceGuid,
            Standard = "urn:no:difi:arkivmelding:xsd::arkivmelding",
            TypeVersion = "2.0",
            Type = "arkivmelding",
            CreationDateAndTime = DateTime.UtcNow,
        },
        BusinessScope = new BusinessScope
        {
            Scope =
            [
                new Scope
                {
                    Identifier = "urn:no:difi:profile:arkivmelding:administrasjon:ver1.0",
                    InstanceIdentifier = Guid.NewGuid().ToString(),
                    Type = "ConversationId",
                    ScopeInformation = [new ScopeInformation { ExpectedResponseDateTime = DateTime.UtcNow.AddHours(2) }],
                },
            ],
        },
    },
    Arkivmelding = new ArkivmeldingMetadata { Sikkerhetsnivaa = 3 },
};

sealed class NoMetadata : IEFormidlingMetadata
{
    public Task<(string MetadataFilename, Stream Metadata)> GenerateEFormidlingMetadata(IInstanceDataAccessor dataAccessor) =>
        throw new NotSupportedException();
}

sealed class NoAuthenticationContext : IAuthenticationContext
{
    public Authenticated Current => throw new NotSupportedException("The eFormidling client asks for a service owner token only.");
}

/// <summary>Stands in for the stack's Maskinporten fake: an unsigned token naming the scopes app-lib asked for.</summary>
sealed class FakeMaskinporten : IMaskinportenClient
{
    public Task<JwtToken> GetAccessToken(IEnumerable<string> scopes, CancellationToken cancellationToken = default) => Token(scopes, "maskinporten");
    public Task<JwtToken> GetAccessToken(MaskinportenTokenRequest request, CancellationToken cancellationToken = default) => throw new NotSupportedException();
    public Task<JwtToken> GetAltinnExchangedToken(IEnumerable<string> scopes, CancellationToken cancellationToken = default) => Token(scopes, "altinn-exchanged");
    public Task<JwtToken> GetAltinnExchangedToken(MaskinportenTokenRequest request, CancellationToken cancellationToken = default) => throw new NotSupportedException();

    private static Task<JwtToken> Token(IEnumerable<string> scopes, string kind)
    {
        static string B64(string s) => Convert.ToBase64String(Encoding.UTF8.GetBytes(s)).TrimEnd('=').Replace('+', '-').Replace('/', '_');
        var exp = DateTimeOffset.UtcNow.AddMinutes(5).ToUnixTimeSeconds();
        var payload = $"{{\"scope\":\"{string.Join(' ', scopes)}\",\"token_kind\":\"{kind}\",\"exp\":{exp},\"iss\":\"harness\"}}";
        return Task.FromResult(JwtToken.Parse($"{B64("{\"alg\":\"none\"}")}.{B64(payload)}.c2ln"));
    }
}
