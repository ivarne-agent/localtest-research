using System.Text.Json;
using Microsoft.Extensions.Logging;

namespace Altinn.Register.Localtest.TestData;

/// <summary>A service owner from the CDN's organisation list (<c>altinn-orgs.json</c>): its org code, number and name.</summary>
public sealed record ServiceOwner(string Org, string OrgNumber, string? Name);

/// <summary>
/// The service owners from the CDN's organisation list, which production Authentication also reads to name a
/// Maskinporten token's org. Every service owner is a party in localtest, whatever test data the apps bring: an app's
/// own code acts as its service owner (service tasks, the PDF generator), and the platform looks that organisation up.
/// </summary>
/// <remarks>
/// The list is downloaded once and kept; a failed download is retried after <see cref="RetryAfter"/>, not sooner, so a
/// caller without internet access waits for the CDN at most once a minute. <c>ttd</c>, the test service owner, has no
/// number in the list: it uses Digdir's, <see cref="TestOrgNumber"/>, which is always known, also offline. An empty
/// URL turns the download off (Digdir alone), as in tests. A
/// byte-identical copy is in the localtest app (<c>localtest/localtest/ServiceOwners/</c>), for its org tokens and its minimal mode.
/// </remarks>
public sealed class ServiceOwnerList(HttpClient client, string url, ILogger logger)
{
    /// <summary>Digdir's organisation number, which <c>ttd</c> uses: production Authentication turns it into <c>ttd</c> with <c>test=true</c>.</summary>
    public const string TestOrgNumber = "991825827";

    /// <summary>The CDN's list.</summary>
    public const string DefaultUrl = "https://altinncdn.no/orgs/altinn-orgs.json";

    public static readonly TimeSpan RetryAfter = TimeSpan.FromMinutes(1);

    // Tokens and test data wait for the list, and an app gives up on a token after 30 seconds.
    private static readonly TimeSpan DownloadTimeout = TimeSpan.FromSeconds(10);

    private static readonly ServiceOwner Digdir = new("digdir", TestOrgNumber, "Digitaliseringsdirektoratet");

    private readonly SemaphoreSlim _download = new(1, 1);
    private IReadOnlyList<ServiceOwner>? _owners;
    private DateTimeOffset _failedAt = DateTimeOffset.MinValue;

    /// <summary>Raised once, when the list has been downloaded.</summary>
    public event Action? Loaded;

    /// <summary>The downloaded list, or Digdir alone until it is downloaded.</summary>
    public IReadOnlyList<ServiceOwner> Known => _owners ?? [Digdir];

    /// <summary>Downloads the list now and then every minute until it has it: a host's background service runs this at start.</summary>
    public async Task LoadUntilDone(CancellationToken cancellationToken)
    {
        while (_owners is null && !string.IsNullOrEmpty(url))
        {
            if ((await Get(cancellationToken)).Count > 1 || _owners is not null)
            {
                return;
            }

            await Task.Delay(RetryAfter, cancellationToken);
        }
    }

    /// <summary>The list, downloaded on the first call. Digdir alone when it cannot be downloaded (or failed within the last minute).</summary>
    public async Task<IReadOnlyList<ServiceOwner>> Get(CancellationToken cancellationToken)
    {
        if (_owners is { } owners)
        {
            return owners;
        }

        if (string.IsNullOrEmpty(url))
        {
            return Known;
        }

        await _download.WaitAsync(cancellationToken);
        try
        {
            if (_owners is null && DateTimeOffset.UtcNow - _failedAt >= RetryAfter && await Download(cancellationToken) is { } downloaded)
            {
                _owners = downloaded;
                logger.LogInformation("Loaded {Count} service owners from {Url}", downloaded.Count, url);
                Loaded?.Invoke();
            }
        }
        finally
        {
            _download.Release();
        }

        return Known;
    }

    /// <summary>
    /// The organisation number of the service owner <paramref name="org"/>: <see cref="TestOrgNumber"/> for <c>ttd</c>
    /// (without the CDN), the list's number for any other, and null for an org the list does not have.
    /// </summary>
    public async Task<string?> OrgNumberFor(string org, CancellationToken cancellationToken)
    {
        if (string.Equals(org, "ttd", StringComparison.OrdinalIgnoreCase))
        {
            return TestOrgNumber;
        }

        return (await Get(cancellationToken)).FirstOrDefault(o => string.Equals(o.Org, org, StringComparison.OrdinalIgnoreCase))?.OrgNumber;
    }

    /// <summary>The org code of a service owner's organisation number in the list as known now, as production Authentication looks it up.</summary>
    public string? OrgFor(string orgNumber) => Known.FirstOrDefault(o => o.OrgNumber == orgNumber)?.Org;

    /// <summary>
    /// Adds each service owner in <paramref name="owners"/> that <paramref name="merged"/> has no organisation for: the
    /// seed's definition when the seed has the organisation number and its party id is free (Digdir is 500006 there),
    /// otherwise an organisation whose party id is its organisation number. A party id already taken is left alone.
    /// </summary>
    public static void AddTo(TestDataFile merged, TestDataFile seed, IEnumerable<ServiceOwner> owners)
    {
        var orgNumbers = merged.Orgs.Select(o => o.OrgNumber).ToHashSet(StringComparer.Ordinal);
        var partyIds = merged.Orgs.Select(o => o.PartyId).Concat(merged.Persons.Select(p => p.PartyId)).ToHashSet();
        foreach (var owner in owners)
        {
            if (orgNumbers.Contains(owner.OrgNumber) || !IsOrganisationNumber(owner.OrgNumber))
            {
                continue;
            }

            var org = seed.Orgs.FirstOrDefault(o => o.OrgNumber == owner.OrgNumber && !partyIds.Contains(o.PartyId))
                ?? new TestOrg { PartyId = int.Parse(owner.OrgNumber, System.Globalization.CultureInfo.InvariantCulture), OrgNumber = owner.OrgNumber, Name = owner.Name ?? owner.Org, UnitType = "ORGL" };
            if (partyIds.Add(org.PartyId))
            {
                orgNumbers.Add(org.OrgNumber);
                merged.Orgs.Add(org);
            }
        }
    }

    /// <summary>Reads the CDN's <c>altinn-orgs.json</c>: the orgs with an organisation number, Digdir always among them.</summary>
    public static IReadOnlyList<ServiceOwner> Parse(string json)
    {
        using var document = JsonDocument.Parse(json);
        var owners = new List<ServiceOwner>();
        if (document.RootElement.TryGetProperty("orgs", out var orgs) && orgs.ValueKind == JsonValueKind.Object)
        {
            foreach (var org in orgs.EnumerateObject())
            {
                if (org.Value.ValueKind != JsonValueKind.Object
                    || !org.Value.TryGetProperty("orgnr", out var orgnr) || orgnr.ValueKind != JsonValueKind.String || orgnr.GetString() is not { Length: > 0 } number)
                {
                    continue;
                }

                string? name = null;
                if (org.Value.TryGetProperty("name", out var names) && names.ValueKind == JsonValueKind.Object)
                {
                    name = new[] { "nb", "nn", "en" }
                        .Select(language => names.TryGetProperty(language, out var value) && value.ValueKind == JsonValueKind.String ? value.GetString() : null)
                        .FirstOrDefault(static value => !string.IsNullOrWhiteSpace(value));
                }

                owners.Add(new ServiceOwner(org.Name.ToLowerInvariant(), number, name));
            }
        }

        if (!owners.Any(o => o.OrgNumber == TestOrgNumber))
        {
            owners.Add(Digdir);
        }

        return owners;
    }

    private async Task<IReadOnlyList<ServiceOwner>?> Download(CancellationToken cancellationToken)
    {
        try
        {
            using var timeout = CancellationTokenSource.CreateLinkedTokenSource(cancellationToken);
            timeout.CancelAfter(DownloadTimeout);
            return Parse(await client.GetStringAsync(url, timeout.Token));
        }
        catch (Exception ex) when (ex is HttpRequestException or JsonException or InvalidOperationException
            || (ex is OperationCanceledException && !cancellationToken.IsCancellationRequested))
        {
            _failedAt = DateTimeOffset.UtcNow;
            logger.LogWarning(ex, "Could not download the service owners from {Url}; only Digdir ({OrgNumber}) is a service owner until it can. Retrying in a minute", url, TestOrgNumber);
            return null;
        }
    }

    private static bool IsOrganisationNumber(string value)
    {
        if (value.Length != 9 || !value.All(char.IsAsciiDigit))
        {
            return false;
        }

        int[] weights = [3, 2, 7, 6, 5, 4, 3, 2];
        var sum = weights.Select((w, i) => w * (value[i] - '0')).Sum();
        return (11 - (sum % 11)) % 11 == value[8] - '0';
    }
}
