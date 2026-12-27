using System.Collections.Immutable;
using System.Globalization;
using System.Text;
using Altinn.Register.Localtest.TestData;
using Localtest.Provisioning;

namespace Localtest.Emulated;

/// <summary>
/// The minimal mode's test data: the seed (<c>testData.json</c>, a copy of the Register component's, embedded) plus
/// every registered app's <c>testData.json</c>, merged with the rules of <c>localtest/testdata/README.md</c> by
/// <see cref="TestDataMerger"/> (a copy of the Register fake's): when every registered app has test data only the apps'
/// data is loaded, otherwise the apps' data is added to the seed (an app's entry for a seed party replaces the seed's). Either way every service owner the front door knows
/// (<see cref="ServiceOwnerList"/>, the CDN's organisation list) is an organisation too, as in the Register fake. Readers
/// take <see cref="Current"/> once per request; a registration, or the service owners' arrival, swaps the whole snapshot.
/// </summary>
public sealed class TestDataStore
{
    private readonly TestDataFile _seed;
    private readonly ILogger<TestDataStore> _logger;
    private readonly ServiceOwnerList? _serviceOwners;
    private readonly Lock _lock = new();
    private ImmutableSortedDictionary<string, TestDataFile?> _apps = ImmutableSortedDictionary.Create<string, TestDataFile?>(StringComparer.Ordinal);
    private volatile TestDataSnapshot _current;

    public TestDataStore(ILogger<TestDataStore> logger, ServiceOwnerList? serviceOwners = null)
    {
        _logger = logger;
        _serviceOwners = serviceOwners;
        using var stream = typeof(TestDataStore).Assembly.GetManifestResourceStream(SeedResource)
            ?? throw new InvalidOperationException($"The embedded seed {SeedResource} is missing.");
        using var reader = new StreamReader(stream, Encoding.UTF8);
        _seed = TestDataFile.Parse(reader.ReadToEnd(), "seed");
        if (TestDataValidator.ValidateSeed(_seed, serviceOwners?.Known ?? []) is { Count: > 0 } errors)
        {
            throw new InvalidOperationException($"The embedded seed has {errors.Count} error(s): {string.Join("; ", errors)}");
        }

        _current = Build();
        if (serviceOwners is not null)
        {
            serviceOwners.Loaded += () =>
            {
                lock (_lock)
                {
                    _current = Build();
                }
            };
        }
    }

    /// <summary>The embedded copy of <c>components/register/testdata/testData.json</c>.</summary>
    public const string SeedResource = "Localtest.Emulation.testData.json";

    public TestDataSnapshot Current => _current;

    /// <summary>
    /// Registers an app with its <c>testData.json</c> (null or empty: none) and rebuilds; replaces an earlier registration.
    /// Test data with errors (<see cref="TestDataValidator"/>, the Register component's rules) is refused and the store
    /// keeps what it had.
    /// </summary>
    /// <exception cref="ProvisioningRejectedException">The file is not test data, or has errors; every error is listed.</exception>
    public TestDataSnapshot Register(string org, string app, ReadOnlyMemory<byte>? json)
    {
        var text = json is { Length: > 0 } body ? Encoding.UTF8.GetString(body.Span).Trim().TrimStart('\uFEFF') : string.Empty;
        TestDataFile? data;
        try
        {
            data = text.Length == 0 || text == "null" ? null : TestDataFile.Parse(text, $"app {org}/{app}");
        }
        catch (Exception e) when (e is System.Text.Json.JsonException or InvalidOperationException)
        {
            throw ProvisioningRejectedException.TestData(org, app, [$"testData.json is not a test data file: {e.Message}"]);
        }

        lock (_lock)
        {
            if (data is not null)
            {
                var others = _apps.Where(a => a.Value is not null && a.Key != Key(org, app)).Select(a => ($"app {a.Key}", a.Value!));
                if (TestDataValidator.Validate(data, _seed, others, _serviceOwners?.Known ?? []) is { Count: > 0 } errors)
                {
                    throw ProvisioningRejectedException.TestData(org, app, errors);
                }
            }

            _apps = _apps.SetItem(Key(org, app), data);
            return _current = Build();
        }
    }

    /// <summary>Removes the app's contribution and rebuilds; false when the app was not registered.</summary>
    public bool Unregister(string org, string app)
    {
        lock (_lock)
        {
            if (!_apps.ContainsKey(Key(org, app)))
            {
                return false;
            }

            _apps = _apps.Remove(Key(org, app));
            _current = Build();
            return true;
        }
    }

    private static string Key(string org, string app) => $"{org}/{app}";

    private TestDataSnapshot Build()
    {
        var withData = _apps.Where(a => a.Value is not null).ToList();
        var appsOnly = _apps.Count > 0 && withData.Count == _apps.Count;
        IEnumerable<(string Source, TestDataFile Data)> sources = withData.Select(a => ($"app {a.Key}", a.Value!));
        if (!appsOnly)
        {
            // The seed last: an app's entry for a seed party (same identifiers and UUID, validated) replaces the seed's.
            sources = sources.Append(("seed", _seed));
        }

        var conflicts = new List<string>();
        var merged = TestDataMerger.Merge(sources, conflicts);
        ServiceOwnerList.AddTo(merged, _seed, _serviceOwners?.Known ?? []);
        foreach (var conflict in conflicts.Where(c => !c.StartsWith("seed:", StringComparison.Ordinal)))
        {
            // The files were validated against each other and the seed; a conflict here is a bug in the validation.
            _logger.LogError("Test data conflict after validation: {Conflict}", conflict);
        }

        return new TestDataSnapshot(merged, appsOnly ? "apps" : "seed+apps");
    }
}

/// <summary>A party of the test data: a person, a self-identified user, an organisation or a system user.</summary>
public sealed record TestParty(
    int PartyId,
    Guid PartyUuid,
    PartyKind Kind,
    string Name,
    string? Ssn,
    string? OrgNumber,
    string? UnitType,
    int? ParentPartyId,
    TestPerson? Person,
    TestOrg? Org)
{
    /// <summary>The old Register's <c>PartyType</c> numbers: 1 person, 2 organisation, 3 self-identified, 5 system user.</summary>
    public int PartyTypeNumber => Kind switch
    {
        PartyKind.Person => 1,
        PartyKind.Organisation => 2,
        PartyKind.SelfIdentified => 3,
        _ => 5,
    };
}

public enum PartyKind
{
    Person,
    Organisation,
    SelfIdentified,
    SystemUser,
}

/// <summary>What a user holds for another party: Altinn role codes (verbatim) and access packages.</summary>
public sealed record TestGrant(TestParty Party, IReadOnlyList<string> RoleCodes, IReadOnlyList<string> AccessPackages);

/// <summary>A loaded person or self-identified user, with the role codes on the own party and the grants for others.</summary>
public sealed record TestDataUser(TestPerson Person, TestParty Party, IReadOnlyList<string> SelfRoleCodes, IReadOnlyList<TestGrant> Grants)
{
    public int UserId => Person.UserId;
}

/// <summary>
/// One immutable view of the merged test data, indexed the ways the emulated services look things up. Persons and
/// The data was checked by <see cref="TestDataValidator"/> before it was merged, as the Register component checks it.
/// </summary>
public sealed class TestDataSnapshot
{
    private const int SystemUserPartyIdBase = 900_000_000;

    public TestDataSnapshot(TestDataFile data, string source)
    {
        Data = data;
        Source = source;
        var parties = new List<TestParty>();

        foreach (var org in data.Orgs.OrderBy(o => o.PartyId))
        {
            var unitType = string.IsNullOrWhiteSpace(org.UnitType) ? TestDataValidator.DefaultUnitType(org) : org.UnitType;
            parties.Add(new TestParty(org.PartyId, org.PartyUuid ?? UuidFromPartyId(org.PartyId), PartyKind.Organisation, org.Name ?? org.OrgNumber, null, org.OrgNumber, unitType, org.ParentPartyId, null, org));
        }

        var persons = new List<(TestPerson Person, TestParty Party)>();
        foreach (var person in data.Persons.OrderBy(p => p.PartyId))
        {
            var uuid = person.PartyUuid ?? UuidFromPartyId(person.PartyId);
            TestParty party;
            if (string.IsNullOrEmpty(person.Ssn))
            {
                party = new TestParty(person.PartyId, uuid, PartyKind.SelfIdentified, person.Email!.Trim().ToLowerInvariant(), null, null, null, null, person, null);
            }
            else
            {
                var name = string.Join(' ', new[] { person.FirstName, person.MiddleName, person.LastName }.Where(static s => !string.IsNullOrWhiteSpace(s)));
                party = new TestParty(person.PartyId, uuid, PartyKind.Person, name, person.Ssn, null, null, null, person, null);
            }

            parties.Add(party);
            persons.Add((person, party));
        }

        var systemUserPartyId = SystemUserPartyIdBase;
        foreach (var system in data.Systems)
        {
            foreach (var systemUser in system.SystemUsers)
            {
                parties.Add(new TestParty(systemUserPartyId++, systemUser.Id, PartyKind.SystemUser, system.Name, null, null, null, null, null, null));
            }
        }

        ByPartyId = parties.ToDictionary(p => p.PartyId);
        ByUuid = parties.GroupBy(p => p.PartyUuid).ToDictionary(g => g.Key, g => g.First());
        BySsn = parties.Where(p => p.Ssn is not null).ToDictionary(p => p.Ssn!, StringComparer.Ordinal);
        ByOrgNumber = parties.Where(p => p.OrgNumber is not null).ToDictionary(p => p.OrgNumber!, StringComparer.Ordinal);
        var users = new List<TestDataUser>();
        foreach (var (person, party) in persons)
        {
            var self = new List<string>();
            var grants = new SortedDictionary<int, (List<string> Roles, List<string> Packages)>();
            foreach (var (forPartyId, roles) in person.PartyRoles)
            {
                if (forPartyId == person.PartyId.ToString(CultureInfo.InvariantCulture))
                {
                    self.AddRange(roles.Select(r => r.Value).Where(v => !self.Contains(v)));
                }
                else if (Grant(forPartyId, "roles") is { } grant)
                {
                    grant.Roles.AddRange(roles.Select(r => r.Value).Where(v => v.Length > 0 && !grant.Roles.Contains(v)));
                }
            }

            foreach (var (forPartyId, packages) in person.AccessPackages)
            {
                // Packages on the own party are not a grant for another party (the own party is listed once).
                if (forPartyId == person.PartyId.ToString(CultureInfo.InvariantCulture))
                {
                    continue;
                }

                if (Grant(forPartyId, "access packages") is { } grant)
                {
                    grant.Packages.AddRange(packages.Where(p => !grant.Packages.Contains(p)));
                }
            }

            users.Add(new TestDataUser(person, party, self, [.. grants.Select(g => new TestGrant(ByPartyId[g.Key], g.Value.Roles, g.Value.Packages))]));

            (List<string> Roles, List<string> Packages)? Grant(string forPartyId, string what)
            {
                if (!int.TryParse(forPartyId, NumberStyles.Integer, CultureInfo.InvariantCulture, out var id) || !ByPartyId.ContainsKey(id))
                {
                    throw new InvalidOperationException($"Test data that TestDataValidator should have refused: person {person.PartyId} has {what} for unknown party '{forPartyId}'");
                }

                if (!grants.TryGetValue(id, out var grant))
                {
                    grants[id] = grant = ([], []);
                }

                return grant;
            }
        }

        Users = users;
        UsersByUserId = users.ToDictionary(u => u.UserId);
        UsersByPartyId = users.ToDictionary(u => u.Party.PartyId);
    }

    public TestDataFile Data { get; }

    /// <summary><c>apps</c> (every registered app has test data) or <c>seed+apps</c>.</summary>
    public string Source { get; }

    public IReadOnlyDictionary<int, TestParty> ByPartyId { get; }

    public IReadOnlyDictionary<Guid, TestParty> ByUuid { get; }

    public IReadOnlyDictionary<string, TestParty> BySsn { get; }

    public IReadOnlyDictionary<string, TestParty> ByOrgNumber { get; }

    public IReadOnlyList<TestDataUser> Users { get; }

    public IReadOnlyDictionary<int, TestDataUser> UsersByUserId { get; }

    public IReadOnlyDictionary<int, TestDataUser> UsersByPartyId { get; }

    public TestDataUser? UserBySsn(string ssn) => BySsn.TryGetValue(ssn, out var party) ? UsersByPartyId.GetValueOrDefault(party.PartyId) : null;

    /// <summary>The direct sub-units of an organisation, by party id.</summary>
    public IEnumerable<TestParty> SubUnitsOf(int partyId) => ByPartyId.Values.Where(p => p.ParentPartyId == partyId).OrderBy(p => p.PartyId);

    /// <summary>
    /// Everything the user may act for, as the old <c>authorization/partylist</c> and the Register fake's <c>actingFor</c>
    /// define it: the own party, the parties the user holds a role or package for, then the sub-units of those.
    /// </summary>
    public IReadOnlyList<TestParty> ActingFor(TestDataUser user)
    {
        var parties = new List<TestParty> { user.Party };
        parties.AddRange(user.Grants.Select(g => g.Party).Where(p => p.PartyId != user.Party.PartyId));
        foreach (var grant in user.Grants)
        {
            parties.AddRange(SubUnitsOf(grant.Party.PartyId).Where(s => parties.All(p => p.PartyId != s.PartyId)).ToList());
        }

        return parties;
    }

    /// <summary>The role codes the user holds for the party: on the own party, given directly, or through the main unit.</summary>
    public IReadOnlyList<string> RoleCodes(TestDataUser user, TestParty party)
        => party.PartyId == user.Party.PartyId
            ? user.SelfRoleCodes
            : user.Grants.FirstOrDefault(g => g.Party.PartyId == party.PartyId)?.RoleCodes
                ?? user.Grants.FirstOrDefault(g => g.Party.PartyId == party.ParentPartyId)?.RoleCodes
                ?? [];

    /// <summary>The party UUID used when the test data has none: the party id, zero-padded into a GUID (as the Register).</summary>
    public static Guid UuidFromPartyId(int partyId) => Guid.ParseExact(partyId.ToString("D32", CultureInfo.InvariantCulture), "N");
}
