using System.Globalization;
using System.Text.Json.Nodes;

namespace Altinn.Register.Localtest.TestData;

/// <summary>
/// Checks a <c>testData.json</c> before anything is loaded from it. The owner's decision of 2026-12-27: "Errors in
/// testData.json should make the app registration fail and the app should stop with an obvious error". An error is
/// anything that would make the stack drop, skip or change an entry, or that a service could not import, so that the
/// app's users would not work as the file says; each message names the entry (user id, party id, number), what is
/// wrong and what to do. Documented leniency that loses nothing is not an error: a missing <c>unitType</c> (defaulted),
/// <c>null</c> for an optional field or list, unknown properties, an identical duplicate entry, a seed party (same
/// identifiers and UUID) with other field values, which the app's entry then replaces.
/// </summary>
/// <remarks>
/// The rules do not depend on which other apps are registered, with or without test data: an identifier of the seed keeps
/// the seed's party (Access Management keeps unique party ids, user ids, user names and numbers per party UUID, and holds
/// the seed's), a key must name a party of the same file or a service owner, and a service owner's organisation keeps
/// the identity the stack gives it. Only an identifier another registered app
/// already uses depends on the order of registration (the first app wins; the second is refused).
/// Byte-identical copy in the localtest app (<c>localtest/localtest/Emulation/TestData/</c>, its minimal mode), like
/// <c>TestDataFile.cs</c>; a test there fails when the copies differ.
/// </remarks>
public static class TestDataValidator
{
    /// <summary>Where the format and these rules are documented.</summary>
    public const string DocsUrl = "https://github.com/ivarne-agent/localtest-research/blob/main/localtest/testdata/README.md";

    /// <summary>The seed's file in this repository, which an app's file copies entries from.</summary>
    public const string SeedPath = "localtest/components/register/testdata/testData.json";

    /// <summary>The built-in seed on its own: the same rules as an app's file, without the cross-checks.</summary>
    public static IReadOnlyList<string> ValidateSeed(TestDataFile seed, IEnumerable<ServiceOwner> serviceOwners)
        => Validate(seed, null, [], serviceOwners);

    /// <summary>
    /// The errors of one app's file: its own entries, then against the <paramref name="seed"/>, the service owners the
    /// stack adds as organisations and the files of the <paramref name="others"/> registered apps. Empty when it loads
    /// as written. <paramref name="seed"/> null validates the seed itself.
    /// </summary>
    public static IReadOnlyList<string> Validate(
        TestDataFile file,
        TestDataFile? seed,
        IEnumerable<(string Source, TestDataFile Data)> others,
        IEnumerable<ServiceOwner> serviceOwners)
    {
        var errors = new List<string>();
        var reference = seed ?? file;
        var owners = serviceOwners.Where(o => IsOrganisationNumber(o.OrgNumber)).GroupBy(o => o.OrgNumber).Select(g => g.First()).ToList();

        // The parties the stack adds whatever the files say: every service owner, as the seed defines it or with its
        // organisation number as party id (ServiceOwnerList.AddTo).
        var ownerParties = new Dictionary<int, ServiceOwner>();
        foreach (var owner in owners)
        {
            var id = reference.Orgs.FirstOrDefault(o => o.OrgNumber == owner.OrgNumber)?.PartyId ?? int.Parse(owner.OrgNumber, CultureInfo.InvariantCulture);
            ownerParties.TryAdd(id, owner);
        }

        var persons = Distinct(file.Persons);
        var orgs = Distinct(file.Orgs);
        var systems = Distinct(file.Systems);

        // Identifiers unique within the file.
        var partyIds = new Dictionary<int, string>();
        var userIds = new Dictionary<int, string>();
        var ssns = new Dictionary<string, string>(StringComparer.Ordinal);
        var emails = new Dictionary<string, string>(StringComparer.Ordinal);
        var userNames = new Dictionary<string, string>(StringComparer.Ordinal);
        var orgNumbers = new Dictionary<string, string>(StringComparer.Ordinal);
        var uuids = new Dictionary<Guid, string>();

        void Unique<TKey>(Dictionary<TKey, string> index, TKey key, string what, string entry)
            where TKey : notnull
        {
            if (index.TryGetValue(key, out var first))
            {
                errors.Add($"{entry}: {what} {key} is also {first}'s. Each {what} may be used once; give one of them another {what}, or remove the duplicate");
            }
            else
            {
                index[key] = entry;
            }
        }

        foreach (var person in persons)
        {
            var entry = Describe(person);
            if (person.UserId < 1)
            {
                errors.Add($"{entry}: userId must be 1 or more");
            }
            else
            {
                Unique(userIds, person.UserId, "userId", entry);
            }

            if (person.PartyId < 1)
            {
                errors.Add($"{entry}: partyId must be 1 or more");
            }
            else
            {
                Unique(partyIds, person.PartyId, "partyId", entry);
            }

            if (person.PartyUuid == Guid.Empty)
            {
                errors.Add($"{entry}: partyUuid is the empty UUID; leave it out to have it derived from the party id, or give a UUID of its own");
            }
            else if (person.PartyId >= 1)
            {
                Unique(uuids, Uuid(person.PartyUuid, person.PartyId), "partyUuid", entry);
            }

            if (!string.IsNullOrWhiteSpace(person.UserName))
            {
                Unique(userNames, person.UserName.Trim().ToLowerInvariant(), "userName", entry);
            }

            if (string.IsNullOrEmpty(person.Ssn))
            {
                if (string.IsNullOrWhiteSpace(person.Email))
                {
                    errors.Add($"{entry}: a person without ssn is a self-identified user, identified by e-mail, and has no email. Give it an email, or give the person an ssn");
                }
                else
                {
                    Unique(emails, person.Email.Trim().ToLowerInvariant(), "self-identified e-mail", entry);
                }
            }
            else if (!IsPersonIdentifier(person.Ssn))
            {
                errors.Add($"{entry}: ssn '{person.Ssn}' is not a valid national identity number (11 digits whose two mod-11 control digits match; the platform's services refuse any other). "
                    + "Use a valid synthetic number: one from Tenor, or a seed person's (components/register/testdata/README.md, \"Identifier mapping\")");
            }
            else
            {
                Unique(ssns, person.Ssn, "ssn", entry);
            }
        }

        foreach (var org in orgs)
        {
            var entry = Describe(org);
            if (org.PartyId < 1)
            {
                errors.Add($"{entry}: partyId must be 1 or more (the old localtest's -1 for an organisation without a party is not supported)");
            }
            else
            {
                Unique(partyIds, org.PartyId, "partyId", entry);
            }

            if (org.PartyUuid == Guid.Empty)
            {
                errors.Add($"{entry}: partyUuid is the empty UUID; leave it out to have it derived from the party id, or give a UUID of its own");
            }
            else if (org.PartyId >= 1)
            {
                Unique(uuids, Uuid(org.PartyUuid, org.PartyId), "partyUuid", entry);
            }

            if (!IsOrganisationNumber(org.OrgNumber))
            {
                errors.Add($"{entry}: orgNumber '{org.OrgNumber}' is not a valid organisation number (9 digits whose mod-11 control digit matches; the platform's services refuse any other). "
                    + "Use a valid synthetic number: one from Tenor, or a seed organisation's (components/register/testdata/README.md, \"Identifier mapping\")");
            }
            else
            {
                Unique(orgNumbers, org.OrgNumber, "orgNumber", entry);
            }
        }

        // References: a key names a party of this file or a service owner; anything else is skipped by the Register.
        var orgPartyIds = orgs.Select(o => o.PartyId).ToHashSet();
        string? Unresolved(string key, bool orgOnly)
        {
            if (!int.TryParse(key, NumberStyles.None, CultureInfo.InvariantCulture, out var id) || id < 1)
            {
                return $"'{key}' is not a party id";
            }

            if ((orgOnly ? orgPartyIds.Contains(id) : partyIds.ContainsKey(id)) || ownerParties.ContainsKey(id))
            {
                return null;
            }

            var seedEntry = seed is null ? null
                : seed.Orgs.Where(o => o.PartyId == id).Select(Describe).Concat(seed.Persons.Where(p => p.PartyId == id).Select(Describe)).FirstOrDefault();
            return seedEntry is not null
                ? $"party {id} is not in this file: it is the seed's {seedEntry}, which is not loaded when every registered app has test data; copy its entry from the seed ({SeedPath}) into this file"
                : $"party {id} is not {(orgOnly ? "an organisation" : "a party")} in this file; add it, or correct the party id";
        }

        foreach (var person in persons)
        {
            var entry = Describe(person);
            foreach (var (key, roles) in person.PartyRoles)
            {
                if (Unresolved(key, orgOnly: false) is { } problem)
                {
                    errors.Add($"{entry}: partyRoles: {problem}");
                }

                if ((roles ?? []).Any(r => r is null || string.IsNullOrWhiteSpace(r.Value)))
                {
                    errors.Add($"{entry}: partyRoles for '{key}' has a role without a value; give each role a value (a role code such as DAGL or PRIV), or remove it");
                }
            }

            foreach (var (key, packages) in person.AccessPackages)
            {
                if (Unresolved(key, orgOnly: false) is { } problem)
                {
                    errors.Add($"{entry}: accessPackages: {problem}");
                }

                if ((packages ?? []).Any(string.IsNullOrWhiteSpace))
                {
                    errors.Add($"{entry}: accessPackages for '{key}' has an empty package; give each a package identifier (such as lonn), or remove it");
                }
            }

            if (person.PreSelectedPartyId is int preselected && preselected != 0
                && Unresolved(preselected.ToString(CultureInfo.InvariantCulture), orgOnly: false) is { } preselectedProblem)
            {
                errors.Add($"{entry}: preSelectedPartyId: {preselectedProblem}");
            }
        }

        foreach (var org in orgs)
        {
            if (org.ParentPartyId is int parent)
            {
                if (parent == org.PartyId)
                {
                    errors.Add($"{Describe(org)}: parentPartyId is the organisation itself; a sub-unit names its main unit");
                }
                else if (Unresolved(parent.ToString(CultureInfo.InvariantCulture), orgOnly: true) is { } problem)
                {
                    errors.Add($"{Describe(org)}: parentPartyId: {problem}");
                }
            }
        }

        var ownerNumbers = owners.Select(o => o.OrgNumber).ToHashSet(StringComparer.Ordinal);
        var systemIds = new Dictionary<string, string>(StringComparer.Ordinal);
        foreach (var system in systems)
        {
            var systemEntry = $"system '{system.Id}'";
            if (string.IsNullOrWhiteSpace(system.Id))
            {
                errors.Add("a system has no id; give it one (conventionally <organisation number>_<name>)");
            }
            else
            {
                Unique(systemIds, system.Id, "system id", systemEntry);
            }

            foreach (var systemUser in system.SystemUsers.Where(static u => u is not null))
            {
                var entry = $"system user {systemUser.Id} of {systemEntry}";
                if (systemUser.Id == Guid.Empty)
                {
                    errors.Add($"{entry}: id is the empty UUID; give each system user a UUID of its own");
                }
                else
                {
                    Unique(uuids, systemUser.Id, "partyUuid", entry);
                }

                if (!orgNumbers.ContainsKey(systemUser.OrgNumber) && !ownerNumbers.Contains(systemUser.OrgNumber))
                {
                    var seedOrg = seed?.Orgs.FirstOrDefault(o => o.OrgNumber == systemUser.OrgNumber);
                    errors.Add(seedOrg is not null
                        ? $"{entry}: orgNumber {systemUser.OrgNumber} is not an organisation in this file: it is the seed's {Describe(seedOrg)}, which is not loaded when every registered app has test data; copy its entry from the seed ({SeedPath}) into this file"
                        : $"{entry}: orgNumber '{systemUser.OrgNumber}' is not an organisation in this file; add the organisation, or correct the number");
                }
            }
        }

        if (seed is null)
        {
            return errors;
        }

        // The seed: Access Management imported its parties at start and keeps them, so an identifier of the seed keeps the
        // seed's party. The app's entry may differ in other fields; it is then served in place of the seed's.
        CompareIdentities(errors, persons, orgs, seed, "Access Management imported the seed's parties at start and keeps them; it refuses an identifier of one under another party, "
            + $"and the app's users would get no roles. Give the entry the seed's partyId and partyUuid (copy it from {SeedPath}), or identifiers the seed does not use");

        // The service owners the stack adds as organisations, with the identity it gives them.
        var seedNumbers = seed.Orgs.Select(o => o.OrgNumber).ToHashSet(StringComparer.Ordinal);
        foreach (var owner in owners.Where(o => !seedNumbers.Contains(o.OrgNumber)))
        {
            var id = int.Parse(owner.OrgNumber, CultureInfo.InvariantCulture);
            var uuid = Uuid(null, id);
            foreach (var org in orgs.Where(o => o.OrgNumber == owner.OrgNumber && (o.PartyId != id || Uuid(o.PartyUuid, o.PartyId) != uuid)))
            {
                errors.Add($"{Describe(org)}: {owner.OrgNumber} is the service owner {owner.Org}'s organisation number, which the stack serves as party {id} (partyUuid {uuid}) whenever no test data has it, "
                    + $"and Access Management keeps that party and refuses the number under another. Give the entry partyId {id} and no partyUuid, and change the keys that name party {org.PartyId}; or leave the entry out, the stack adds it");
            }

            foreach (var entry in persons.Where(p => p.PartyId == id).Select(Describe).Concat(orgs.Where(o => o.PartyId == id && o.OrgNumber != owner.OrgNumber).Select(Describe)))
            {
                errors.Add($"{entry}: partyId {id} is the party id the stack gives the service owner {owner.Org} ({owner.OrgNumber}); use another party id");
            }
        }

        // The other registered apps: the first app that registered an identifier keeps it.
        foreach (var (source, data) in others)
        {
            CompareWith(errors, persons, orgs, data, $"{source}'s", $"That app is registered with its entry, and two apps may share an entry only when it is the same in both: copy that entry, or give this one other identifiers");
        }

        return errors;
    }

    /// <summary>
    /// Whether two entries mean the same: their JSON is equal once the party UUID is the effective one (written, or derived
    /// from the party id) and a missing <c>unitType</c> is the default the Register gives it.
    /// </summary>
    public static bool Equivalent<T>(T a, T b)
        => JsonNode.DeepEquals(Normalized(a), Normalized(b));

    /// <summary>The national identity number's two mod-11 control digits, as the Register's <c>PersonIdentifier</c> checks them.</summary>
    public static bool IsPersonIdentifier(string value)
    {
        if (value.Length != 11 || !value.All(char.IsAsciiDigit))
        {
            return false;
        }

        int[] k1Weights = [3, 7, 6, 1, 8, 9, 4, 5, 2];
        int[] k2Weights = [5, 4, 3, 2, 7, 6, 5, 4, 3, 2];
        var digits = value.Select(c => c - '0').ToArray();
        var k1Base = k1Weights.Select((w, i) => w * digits[i]).Sum() % 11;
        // The 2032 rule: the first control digit may be one of four values.
        var k1Valid = Enumerable.Range(11, 4).Any(n => (n - k1Base) % 11 == digits[9]);
        var k2 = (11 - (k2Weights.Select((w, i) => w * digits[i]).Sum() % 11)) % 11;
        return k1Valid && k2 == digits[10];
    }

    /// <summary>The organisation number's mod-11 control digit, as the Register's <c>OrganizationIdentifier</c> checks it.</summary>
    public static bool IsOrganisationNumber(string value)
    {
        if (value.Length != 9 || !value.All(char.IsAsciiDigit))
        {
            return false;
        }

        int[] weights = [3, 2, 7, 6, 5, 4, 3, 2];
        var sum = weights.Select((w, i) => w * (value[i] - '0')).Sum();
        var control = (11 - (sum % 11)) % 11;
        return control != 10 && control == value[8] - '0';
    }

    /// <summary>The unit type the Register gives an organisation without one: <c>AS</c>, or <c>BEDR</c> for a sub-unit.</summary>
    public static string DefaultUnitType(TestOrg org) => org.ParentPartyId is null ? "AS" : "BEDR";

    /// <summary>The party UUID used when the test data has none: the party id, zero-padded into a GUID.</summary>
    public static Guid Uuid(Guid? partyUuid, int partyId)
        => partyUuid ?? (partyId >= 0 ? Guid.ParseExact(partyId.ToString("D32", CultureInfo.InvariantCulture), "N") : Guid.Empty);

    public static string Describe(TestPerson person)
    {
        var name = string.Join(' ', new[] { person.FirstName, person.MiddleName, person.LastName }.Where(static s => !string.IsNullOrWhiteSpace(s)));
        var identity = string.IsNullOrEmpty(person.Ssn)
            ? $"self-identified user userId {person.UserId} (partyId {person.PartyId}, e-mail {person.Email ?? "none"})"
            : $"person userId {person.UserId} (partyId {person.PartyId}, ssn {person.Ssn})";
        return name.Length == 0 ? identity : $"{identity} {name}";
    }

    public static string Describe(TestOrg org)
        => $"organisation partyId {org.PartyId} (orgNumber {org.OrgNumber}){(string.IsNullOrWhiteSpace(org.Name) ? "" : " " + org.Name)}";

    /// <summary>
    /// The identifiers Access Management keeps unique across its parties (its entity table's unique indexes: party id,
    /// user id, user name, organisation number, national identity number, e-mail of a self-identified user), as
    /// <c>key value</c> strings. An identifier it holds under one party UUID cannot come back under another: its Register
    /// import refuses the whole batch (task 76).
    /// </summary>
    public static IEnumerable<string> Identifiers(TestPerson person)
    {
        yield return $"partyId {person.PartyId}";
        yield return $"userId {person.UserId}";
        if (!string.IsNullOrWhiteSpace(person.UserName))
        {
            yield return $"userName {person.UserName.Trim().ToLowerInvariant()}";
        }

        if (!string.IsNullOrEmpty(person.Ssn))
        {
            yield return $"ssn {person.Ssn}";
        }
        else if (!string.IsNullOrWhiteSpace(person.Email))
        {
            yield return $"e-mail {person.Email.Trim().ToLowerInvariant()}";
        }
    }

    /// <inheritdoc cref="Identifiers(TestPerson)"/>
    public static IEnumerable<string> Identifiers(TestOrg org)
    {
        yield return $"partyId {org.PartyId}";
        yield return $"orgNumber {org.OrgNumber}";
    }

    /// <summary>
    /// Against the seed: every identifier the entry shares with a seed entry keeps the seed's party (its UUID), and a
    /// seed party's UUID keeps its party id. Other fields may differ: the app's entry is then the one the stack serves
    /// while the app is registered, in place of the seed's.
    /// </summary>
    private static void CompareIdentities(List<string> errors, IReadOnlyList<TestPerson> persons, IReadOnlyList<TestOrg> orgs, TestDataFile seed, string advice)
    {
        var known = new Dictionary<string, (Guid Uuid, int PartyId, string Entry)>(StringComparer.Ordinal);
        var knownUuids = new Dictionary<Guid, (int PartyId, bool Person, string Entry)>();
        foreach (var person in seed.Persons)
        {
            var uuid = Uuid(person.PartyUuid, person.PartyId);
            foreach (var key in Identifiers(person))
            {
                known.TryAdd(key, (uuid, person.PartyId, Describe(person)));
            }

            knownUuids.TryAdd(uuid, (person.PartyId, true, Describe(person)));
        }

        foreach (var org in seed.Orgs)
        {
            var uuid = Uuid(org.PartyUuid, org.PartyId);
            foreach (var key in Identifiers(org))
            {
                known.TryAdd(key, (uuid, org.PartyId, Describe(org)));
            }

            knownUuids.TryAdd(uuid, (org.PartyId, false, Describe(org)));
        }

        void Check(string entry, Guid uuid, int partyId, bool isPerson, IEnumerable<string> keys)
        {
            var clashes = keys.Where(key => known.TryGetValue(key, out var k) && k.Uuid != uuid).GroupBy(key => known[key].Entry).ToList();
            foreach (var clash in clashes)
            {
                var k = known[clash.First()];
                errors.Add($"{entry}: {string.Join(" and ", clash)} {(clash.Count() == 1 ? "is" : "are")} the seed's {k.Entry}, which is party {k.PartyId} with partyUuid {k.Uuid}; "
                    + $"here it is party {partyId} with partyUuid {uuid}. {advice}");
            }

            if (knownUuids.TryGetValue(uuid, out var same) && (same.PartyId != partyId || same.Person != isPerson) && clashes.Count == 0)
            {
                errors.Add($"{entry}: partyUuid {uuid} is the seed's {same.Entry}. {advice}");
            }
        }

        foreach (var person in persons)
        {
            Check(Describe(person), Uuid(person.PartyUuid, person.PartyId), person.PartyId, true, Identifiers(person));
        }

        foreach (var org in orgs)
        {
            Check(Describe(org), Uuid(org.PartyUuid, org.PartyId), org.PartyId, false, Identifiers(org));
        }
    }

    private static void CompareWith(List<string> errors, IReadOnlyList<TestPerson> persons, IReadOnlyList<TestOrg> orgs, TestDataFile other, string owner, string advice)
    {
        foreach (var person in persons)
        {
            var uuid = Uuid(person.PartyUuid, person.PartyId);
            var email = string.IsNullOrEmpty(person.Ssn) ? person.Email?.Trim().ToLowerInvariant() : null;
            foreach (var known in other.Persons.Where(k => k.UserId == person.UserId || k.PartyId == person.PartyId || Uuid(k.PartyUuid, k.PartyId) == uuid
                || (!string.IsNullOrEmpty(person.Ssn) && k.Ssn == person.Ssn)
                || (email is not null && string.IsNullOrEmpty(k.Ssn) && k.Email?.Trim().ToLowerInvariant() == email)))
            {
                if (!Equivalent(person, known))
                {
                    var shared = Shared(
                        ("userId", known.UserId == person.UserId),
                        ("partyId", known.PartyId == person.PartyId),
                        ("partyUuid", Uuid(known.PartyUuid, known.PartyId) == uuid),
                        ("ssn", !string.IsNullOrEmpty(person.Ssn) && known.Ssn == person.Ssn),
                        ("e-mail", email is not null && string.IsNullOrEmpty(known.Ssn) && known.Email?.Trim().ToLowerInvariant() == email));
                    errors.Add($"{Describe(person)}: shares {shared} with {owner} {Describe(known)} (partyUuid {Uuid(known.PartyUuid, known.PartyId)}), but differs in {Differences(person, known)}. {advice}");
                }
            }

            foreach (var known in other.Orgs.Where(k => k.PartyId == person.PartyId || Uuid(k.PartyUuid, k.PartyId) == uuid))
            {
                errors.Add($"{Describe(person)}: shares {Shared(("partyId", known.PartyId == person.PartyId), ("partyUuid", Uuid(known.PartyUuid, known.PartyId) == uuid))} with {owner} {Describe(known)}. {advice}");
            }
        }

        foreach (var org in orgs)
        {
            var uuid = Uuid(org.PartyUuid, org.PartyId);
            foreach (var known in other.Orgs.Where(k => k.PartyId == org.PartyId || k.OrgNumber == org.OrgNumber || Uuid(k.PartyUuid, k.PartyId) == uuid))
            {
                if (!Equivalent(org, known))
                {
                    var shared = Shared(("partyId", known.PartyId == org.PartyId), ("orgNumber", known.OrgNumber == org.OrgNumber), ("partyUuid", Uuid(known.PartyUuid, known.PartyId) == uuid));
                    errors.Add($"{Describe(org)}: shares {shared} with {owner} {Describe(known)} (partyUuid {Uuid(known.PartyUuid, known.PartyId)}), but differs in {Differences(org, known)}. {advice}");
                }
            }

            foreach (var known in other.Persons.Where(k => k.PartyId == org.PartyId || Uuid(k.PartyUuid, k.PartyId) == uuid))
            {
                errors.Add($"{Describe(org)}: shares {Shared(("partyId", known.PartyId == org.PartyId), ("partyUuid", Uuid(known.PartyUuid, known.PartyId) == uuid))} with {owner} {Describe(known)}. {advice}");
            }
        }
    }

    private static string Shared(params (string Name, bool Shared)[] keys)
        => string.Join(" and ", keys.Where(k => k.Shared).Select(k => k.Name));

    /// <summary>
    /// The top-level fields whose values differ, after <see cref="Normalized{T}"/>: the identifiers first, then at most
    /// three others and how many more.
    /// </summary>
    private static string Differences<T>(T a, T b)
    {
        string[] identifiers = ["userId", "partyId", "partyUuid", "ssn", "orgNumber", "email"];
        var left = Normalized(a);
        var right = Normalized(b);
        var names = left.Select(p => p.Key).Union(right.Select(p => p.Key)).Where(name => !JsonNode.DeepEquals(left[name], right[name]))
            .OrderBy(name => Array.IndexOf(identifiers, name) is var i and >= 0 ? i : identifiers.Length).ToList();
        if (names.Count == 0)
        {
            return "nothing visible";
        }

        var shown = names.Where(identifiers.Contains).Concat(names.Where(n => !identifiers.Contains(n)).Take(3)).ToList();
        var listed = string.Join(", ", shown.Select(name => $"{name} ({Show(left[name])} here, {Show(right[name])} there)"));
        return names.Count > shown.Count ? $"{listed} and {names.Count - shown.Count} more field(s)" : listed;

        static string Show(JsonNode? value)
        {
            if (value is null)
            {
                return "none";
            }

            using var buffer = new MemoryStream();
            using (var writer = new System.Text.Json.Utf8JsonWriter(buffer, new System.Text.Json.JsonWriterOptions { Encoder = System.Text.Encodings.Web.JavaScriptEncoder.UnsafeRelaxedJsonEscaping }))
            {
                value.WriteTo(writer);
            }

            var text = System.Text.Encoding.UTF8.GetString(buffer.ToArray());
            return text.Length <= 60 ? text : text[..57] + "...";
        }
    }

    private static JsonObject Normalized<T>(T value)
    {
        var json = JsonNode.Parse(TestDataFile.Canonical(value))!.AsObject();
        switch (value)
        {
            case TestPerson person:
                json["partyUuid"] = Uuid(person.PartyUuid, person.PartyId).ToString();
                break;
            case TestOrg org:
                json["partyUuid"] = Uuid(org.PartyUuid, org.PartyId).ToString();
                json["unitType"] = string.IsNullOrWhiteSpace(org.UnitType) ? DefaultUnitType(org) : org.UnitType;
                break;
        }

        return json;
    }

    /// <summary>The entries with identical duplicates left out (an identical duplicate loses nothing).</summary>
    private static List<T> Distinct<T>(IEnumerable<T> entries)
    {
        var seen = new HashSet<string>(StringComparer.Ordinal);
        return [.. entries.Where(e => e is not null && seen.Add(TestDataFile.Canonical(e)))];
    }
}
