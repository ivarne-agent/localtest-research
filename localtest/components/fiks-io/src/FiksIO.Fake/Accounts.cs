using System.Security.Cryptography.X509Certificates;
using System.Text.Json;
using System.Text.Json.Serialization;

namespace Localtest.FiksIO;

/// <summary>
/// A Fiks IO account the fake knows: its id (the queue <c>fiksio.konto.&lt;id&gt;</c>), its public certificate (what the
/// catalog hands a sender to encrypt with), the integration that may use it, and for an archive account the private key
/// the fake decrypts with. Read from <c>accounts.json</c> (<c>FiksIO__AccountsFile</c>), which the manifest mounts.
/// </summary>
public sealed record Account
{
    [JsonPropertyName("accountId")] public required Guid AccountId { get; init; }
    [JsonPropertyName("name")] public required string Name { get; init; }
    /// <summary><c>client</c>: an app (the fake only routes to it); <c>archive</c>: the fake answers as a Fiks Arkiv archive.</summary>
    [JsonPropertyName("role")] public required string Role { get; init; }
    [JsonPropertyName("organizationNumber")] public string? OrganizationNumber { get; init; }
    [JsonPropertyName("integrationId")] public Guid? IntegrationId { get; init; }
    [JsonPropertyName("integrationPassword")] public string? IntegrationPassword { get; init; }
    [JsonPropertyName("certificateFile")] public required string CertificateFile { get; init; }
    [JsonPropertyName("privateKeyFile")] public string? PrivateKeyFile { get; init; }

    [JsonIgnore] public string CertificatePem { get; set; } = "";
    [JsonIgnore] public string? PrivateKeyPem { get; set; }
    [JsonIgnore] public X509Certificate2? Certificate { get; set; }

    public bool IsArchive => Role == "archive";
    public string Queue => $"fiksio.konto.{AccountId}";
}

public sealed class Accounts
{
    private readonly Dictionary<Guid, Account> _byId;

    public Accounts(string file)
    {
        var dir = Path.GetDirectoryName(Path.GetFullPath(file))!;
        var list = JsonSerializer.Deserialize<List<Account>>(File.ReadAllText(file))
            ?? throw new InvalidOperationException($"{file} holds no accounts");
        foreach (var account in list)
        {
            account.CertificatePem = File.ReadAllText(Path.Combine(dir, account.CertificateFile));
            account.Certificate = X509Certificate2.CreateFromPem(account.CertificatePem);
            if (account.PrivateKeyFile is { } key)
            {
                account.PrivateKeyPem = File.ReadAllText(Path.Combine(dir, key));
            }

            if (account.IsArchive && account.PrivateKeyPem is null)
            {
                throw new InvalidOperationException($"Archive account {account.AccountId} needs privateKeyFile: the fake decrypts what it receives.");
            }
        }

        _byId = list.ToDictionary(a => a.AccountId);
    }

    public IReadOnlyCollection<Account> All => _byId.Values;

    public Account? Get(Guid id) => _byId.GetValueOrDefault(id);

    /// <summary>The account an integration may act for, by the id and password the KS client sends (HTTP headers, AMQP login).</summary>
    public bool IsKnownIntegration(string? integrationId, string? password) =>
        Guid.TryParse(integrationId, out var id)
        && _byId.Values.Any(a => a.IntegrationId == id && (a.IntegrationPassword is null || a.IntegrationPassword == password));
}
