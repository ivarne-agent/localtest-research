using System.Collections.Immutable;
using Altinn.Register.Localtest.TestData;
using Microsoft.Extensions.Logging;
using Microsoft.Extensions.Options;

namespace Altinn.Register.Localtest.Persistence;

/// <summary>
/// Holds the current <see cref="RegisterStore"/> and rebuilds it when the set of registered apps changes or a
/// refresh is requested. Readers take <see cref="Current"/> once per operation; a rebuild swaps the whole snapshot,
/// so nobody sees a half-merged register.
/// </summary>
/// <remarks>
/// Merge rule (as the old localtest): when every registered app serves a <c>testData.json</c>, only the apps'
/// users exist; when no app is registered or at least one serves none, the apps' users are added to the seed.
/// Either way, every service owner in the CDN's organisation list is an organisation too (<see cref="ServiceOwnerList"/>),
/// so an app acting as its service owner finds its own organisation; the seed's definition when it has one (Digdir).
/// </remarks>
public sealed class RegisterStoreProvider
{
    private const string SeedSource = "the seed";
    private const string ServiceOwnerSource = "the service owners";

    private readonly IOptions<LocaltestRegisterOptions> _options;
    private readonly StaticExternalRoleDefinitionPersistence _roleDefinitions;
    private readonly ServiceOwnerList _serviceOwners;
    private readonly ILogger<RegisterStore> _storeLogger;
    private readonly ILogger<RegisterStoreProvider> _logger;
    private readonly SemaphoreSlim _lock = new(1, 1);

    /// <summary>
    /// Every identifier (<see cref="TestDataValidator.Identifiers(TestPerson)"/>) this Register has served since it
    /// started, with the party it was then: Access Management keeps the parties it imported and refuses an identifier
    /// under another party (task 76).
    /// </summary>
    private readonly Dictionary<string, ServedParty> _served = new(StringComparer.Ordinal);

    private ImmutableList<RegisteredApp> _apps = [];
    private TestDataFile _seed;
    private volatile RegisterStore _current;

    public RegisterStoreProvider(
        IOptions<LocaltestRegisterOptions> options,
        StaticExternalRoleDefinitionPersistence roleDefinitions,
        ServiceOwnerList serviceOwners,
        ILogger<RegisterStore> storeLogger,
        ILogger<RegisterStoreProvider> logger)
    {
        _options = options;
        _roleDefinitions = roleDefinitions;
        _serviceOwners = serviceOwners;
        _storeLogger = storeLogger;
        _logger = logger;
        _seed = LoadSeed();
        if (TestDataValidator.ValidateSeed(_seed, serviceOwners.Known) is { Count: > 0 } errors)
        {
            throw new InvalidOperationException(
                $"The localtest register seed {options.Value.TestDataPath} has {errors.Count} error(s):{Environment.NewLine}- "
                + string.Join(Environment.NewLine + "- ", errors));
        }

        _current = Build();
        serviceOwners.Loaded += OnServiceOwnersLoaded;
    }

    public RegisterStore Current => _current;

    public RegistrationState State => new(_apps, _current.Users.Length, _current.Parties.Length);

    /// <summary>
    /// Registers an app with the test data the app runner posted (the app's <c>App/wwwroot/testData.json</c> as is),
    /// or with none. The Register fetches nothing itself. Posting again replaces the earlier data. Test data with errors
    /// (<see cref="TestDataValidator"/>, and a number this Register served under another party) is refused, and the
    /// Register keeps what it had.
    /// </summary>
    public async Task<RegistrationResult> Register(string org, string app, TestDataFile? data, CancellationToken cancellationToken)
    {
        await _lock.WaitAsync(cancellationToken);
        try
        {
            var source = Source(org, app);
            if (data is not null)
            {
                var others = _apps.Where(a => a.Data is not null && !a.Matches(org, app)).Select(a => (Source(a.Org, a.App), a.Data!));
                var errors = TestDataValidator.Validate(data, _seed, others, _serviceOwners.Known).Concat(ServedElsewhere(data, source)).ToList();
                if (errors.Count > 0)
                {
                    _logger.LogError(
                        "Refused the test data of {Source}: {Count} error(s); the register keeps its previous data:{NewLine}- {Errors}",
                        source, errors.Count, Environment.NewLine, string.Join(Environment.NewLine + "- ", errors));
                    return new RegistrationResult(State, errors);
                }
            }

            var registered = new RegisteredApp(org, app, data is null ? AppTestDataStatus.NoTestData : AppTestDataStatus.TestData, data, DateTimeOffset.UtcNow);
            var existing = _apps.FirstOrDefault(a => a.Matches(org, app));
            _apps = existing is null ? _apps.Add(registered) : _apps.Replace(existing, registered);
            return new RegistrationResult(Rebuild(), []);
        }
        finally
        {
            _lock.Release();
        }
    }

    public async Task<RegistrationState?> Unregister(string org, string app, CancellationToken cancellationToken)
    {
        await _lock.WaitAsync(cancellationToken);
        try
        {
            var existing = _apps.FirstOrDefault(a => a.Matches(org, app));
            if (existing is null)
            {
                return null;
            }

            _apps = _apps.Remove(existing);
            return Rebuild();
        }
        finally
        {
            _lock.Release();
        }
    }

    /// <summary>Re-reads the seed (edits apply) and rebuilds. A seed with errors is refused and the current one kept.</summary>
    public async Task<RegistrationResult> Refresh(CancellationToken cancellationToken)
    {
        await _lock.WaitAsync(cancellationToken);
        try
        {
            var seed = LoadSeed();
            if (TestDataValidator.ValidateSeed(seed, _serviceOwners.Known) is { Count: > 0 } errors)
            {
                _logger.LogError(
                    "Refused the edited seed {Path}: {Count} error(s); the register keeps the seed it had:{NewLine}- {Errors}",
                    _options.Value.TestDataPath, errors.Count, Environment.NewLine, string.Join(Environment.NewLine + "- ", errors));
                return new RegistrationResult(State, errors);
            }

            _seed = seed;
            return new RegistrationResult(Rebuild(), []);
        }
        finally
        {
            _lock.Release();
        }
    }

    private static string Source(string org, string app) => $"app {org}/{app}";

    private RegistrationState Rebuild()
    {
        _current = Build();
        return State;
    }

    /// <summary>
    /// An identifier of the file this Register served under another party since it started, from an app (the seed and the
    /// service owners are <see cref="TestDataValidator"/>'s): Access Management imported that party and keeps it, and
    /// its import refuses the identifier under another party, taking the app's users with it.
    /// </summary>
    private IEnumerable<string> ServedElsewhere(TestDataFile data, string source)
    {
        var entries = data.Persons.Select(p => (Entry: TestDataValidator.Describe(p), Uuid: TestDataValidator.Uuid(p.PartyUuid, p.PartyId), Keys: TestDataValidator.Identifiers(p)))
            .Concat(data.Orgs.Select(o => (Entry: TestDataValidator.Describe(o), Uuid: TestDataValidator.Uuid(o.PartyUuid, o.PartyId), Keys: TestDataValidator.Identifiers(o))));
        foreach (var (entry, uuid, keys) in entries)
        {
            foreach (var key in keys)
            {
                if (_served.TryGetValue(key, out var served) && served.Source is not SeedSource and not ServiceOwnerSource && served.Uuid != uuid)
                {
                    yield return $"{entry}: this register served {key} as party {served.PartyId} (partyUuid {served.Uuid}) for {(served.Source == source ? "this app's earlier registration" : served.Source)}, "
                        + "and Access Management keeps the party it imported then and refuses the identifier under another party, so the app's users would get no roles. "
                        + $"Give the entry partyId {served.PartyId} and partyUuid {served.Uuid} again, or reset the stack (studioctl env reset -r localtest-v2, or the Aspire dashboard's reset command) to start afresh";
                }
            }
        }
    }

    private TestDataFile LoadSeed()
    {
        var path = _options.Value.TestDataPath;
        _logger.LogInformation("Loading localtest register seed from {Path}", path);
        return TestDataFile.Load(path);
    }

    private async void OnServiceOwnersLoaded()
    {
        try
        {
            await _lock.WaitAsync(CancellationToken.None);
            try
            {
                Rebuild();
            }
            finally
            {
                _lock.Release();
            }
        }
        catch (Exception ex)
        {
            _logger.LogError(ex, "Could not rebuild the register with the service owners");
        }
    }

    /// <summary>
    /// The store from the seed and the registered apps' data (validated when they registered), plus the service owners;
    /// records the numbers it serves.
    /// </summary>
    private RegisterStore Build()
    {
        var withData = _apps.Where(a => a.Data is not null).ToList();
        var appsOnly = _apps.Count > 0 && withData.Count == _apps.Count;
        var sources = withData.Select(a => (Source(a.Org, a.App), a.Data!)).ToList();
        if (!appsOnly)
        {
            // The seed last: an app's entry for a seed party (same identifiers and UUID, validated) replaces the seed's.
            sources.Add((SeedSource, _seed));
        }

        var conflicts = new List<string>();
        var merged = TestDataMerger.Merge(sources, conflicts);
        foreach (var conflict in conflicts.Where(c => !c.StartsWith(SeedSource + ":", StringComparison.Ordinal)))
        {
            // The files were validated against each other and the seed; a conflict here is a bug in the validation.
            _logger.LogError("Test data conflict after validation: {Conflict}", conflict);
        }

        ServiceOwnerList.AddTo(merged, _seed, _serviceOwners.Known);
        foreach (var (source, data) in sources)
        {
            Serve(data, source);
        }

        Serve(merged, ServiceOwnerSource);
        var store = new RegisterStore(merged, _roleDefinitions, _storeLogger);
        _logger.LogInformation(
            "Localtest register rebuilt from {Sources} and the service owners: {Users} users, {Parties} parties",
            appsOnly ? "registered apps only" : "seed and registered apps",
            store.Users.Length,
            store.Parties.Length);
        return store;
    }

    /// <summary>Records the identifiers of <paramref name="data"/> not recorded yet, with their party and where they came from.</summary>
    private void Serve(TestDataFile data, string source)
    {
        foreach (var person in data.Persons)
        {
            foreach (var key in TestDataValidator.Identifiers(person))
            {
                _served.TryAdd(key, new ServedParty(person.PartyId, TestDataValidator.Uuid(person.PartyUuid, person.PartyId), source));
            }
        }

        foreach (var org in data.Orgs)
        {
            foreach (var key in TestDataValidator.Identifiers(org))
            {
                _served.TryAdd(key, new ServedParty(org.PartyId, TestDataValidator.Uuid(org.PartyUuid, org.PartyId), source));
            }
        }
    }

    private sealed record ServedParty(int PartyId, Guid Uuid, string Source);
}

public enum AppTestDataStatus
{
    /// <summary>The runner posted a testData.json for the app.</summary>
    TestData,

    /// <summary>The app was registered without test data.</summary>
    NoTestData,
}

public sealed record RegisteredApp(string Org, string App, AppTestDataStatus Status, TestDataFile? Data, DateTimeOffset ReceivedAt)
{
    public bool Matches(string org, string app)
        => string.Equals(Org, org, StringComparison.OrdinalIgnoreCase) && string.Equals(App, app, StringComparison.OrdinalIgnoreCase);
}

public sealed record RegistrationState(IReadOnlyList<RegisteredApp> Apps, int Users, int Parties);

/// <summary>The outcome of a registration or refresh: the state afterwards, and the errors that refused it (empty: done).</summary>
public sealed record RegistrationResult(RegistrationState State, IReadOnlyList<string> Errors);
