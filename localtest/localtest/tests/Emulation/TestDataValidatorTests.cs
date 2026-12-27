using System.Text;
using Altinn.Register.Localtest.TestData;
using Localtest.Emulated;
using Localtest.Provisioning;
using Microsoft.Extensions.Logging.Abstractions;

namespace Localtest.Tests.Emulation;

/// <summary>
/// <see cref="TestDataValidator"/>, the Register component's file (a byte-identical copy here, so these tests hold for
/// both): what refuses an app's test data (the owner, 2026-12-27: "Errors in testData.json should make the app
/// registration fail and the app should stop with an obvious error") and what is a tolerance.
/// </summary>
public sealed class TestDataValidatorTests
{
    private static readonly ServiceOwner[] Owners =
    [
        new("digdir", "991825827", "Digitaliseringsdirektoratet"),
        new("brg", "974760673", "Brønnøysundregistrene"),
    ];

    private static TestDataFile Seed()
        => TestDataFile.Load(Path.Combine(TestDataTests.LocaltestFolder(), "components/register/testdata/testData.json"));

    private static IReadOnlyList<string> Validate(string json, params (string Source, string Json)[] others)
        => TestDataValidator.Validate(TestDataFile.Parse(json, "app"), Seed(), others.Select(o => (o.Source, TestDataFile.Parse(o.Json, o.Source))), Owners);

    [Fact]
    public void TheSeedPassesTheSameRules()
    {
        Assert.Empty(TestDataValidator.ValidateSeed(Seed(), Owners));
        // And the seed's entries copied into an app's file as they are.
        var seed = File.ReadAllText(Path.Combine(TestDataTests.LocaltestFolder(), "components/register/testdata/testData.json"));
        Assert.Empty(Validate(seed));
    }

    [Fact]
    public void ValidDataOfItsOwnPassesWithItsTolerances()
    {
        // No unitType (defaulted), null lists, an unknown property, an identical duplicate, a key naming a service owner.
        Assert.Empty(Validate("""
            {"persons":[
              {"ssn":"01859070058","userId":7001,"partyId":570001,"firstName":"Ola","partyRoles":{"570100":[{"type":"altinn","value":"DAGL"}],"500006":[]},"accessPackages":null,"customClaims":null,"favouriteColour":"blue"},
              {"ssn":"01859070058","userId":7001,"partyId":570001,"firstName":"Ola","partyRoles":{"570100":[{"type":"altinn","value":"DAGL"}],"500006":[]},"accessPackages":null,"customClaims":null,"favouriteColour":"blue"}],
             "orgs":[{"partyId":570100,"orgNumber":"310000000","name":"Eksempel AS"},{"partyId":570101,"orgNumber":"310000019","parentPartyId":570100}],
             "systems":null}
            """));
    }

    [Fact]
    public void InvalidNumbersAreErrorsThatNameTheEntry()
    {
        var errors = Validate("""{"persons":[{"ssn":"01039012345","userId":7001,"partyId":570001,"firstName":"Ola","partyRoles":{}}],"orgs":[{"partyId":570100,"orgNumber":"910123456","name":"Feil AS"}]}""");

        Assert.Equal(2, errors.Count);
        Assert.StartsWith("person userId 7001 (partyId 570001, ssn 01039012345) Ola: ssn '01039012345' is not a valid national identity number", errors[0], StringComparison.Ordinal);
        Assert.StartsWith("organisation partyId 570100 (orgNumber 910123456) Feil AS: orgNumber '910123456' is not a valid organisation number", errors[1], StringComparison.Ordinal);
    }

    [Fact]
    public void ASeedNumberUnderAnotherPartyIsAnErrorThatGivesTheSeedsIdentity()
    {
        // Task 76: Digdir under another party id and UUID; Access Management keeps the seed's and refuses the batch.
        var errors = Validate("""{"persons":[],"orgs":[{"partyId":4100,"partyUuid":"5c0656db-c6a5-4b3e-b49e-dba7f423b144","orgNumber":"991825827","name":"Digitaliseringsdirektoratet","unitType":"STAT"}]}""");

        var error = Assert.Single(errors);
        Assert.Equal(
            "organisation partyId 4100 (orgNumber 991825827) Digitaliseringsdirektoratet: orgNumber 991825827 is the seed's organisation partyId 500006 (orgNumber 991825827) Digitaliseringsdirektoratet, "
                + "which is party 500006 with partyUuid 00000000-0000-0000-0000-000000500006; here it is party 4100 with partyUuid 5c0656db-c6a5-4b3e-b49e-dba7f423b144. "
                + "Access Management imported the seed's parties at start and keeps them; it refuses an identifier of one under another party, and the app's users would get no roles. "
                + "Give the entry the seed's partyId and partyUuid (copy it from localtest/components/register/testdata/testData.json), or identifiers the seed does not use",
            error);
    }

    [Fact]
    public void ASeedIdentifierForAnotherPersonIsAnError()
    {
        // The old localtest's user ids: userId 1337 is the seed's Sophie Salt (party 501337).
        var error = Assert.Single(Validate("""{"persons":[{"ssn":"01859070058","userId":1337,"partyId":570001,"firstName":"Ola","partyRoles":{}}],"orgs":[]}"""));
        Assert.StartsWith("person userId 1337 (partyId 570001, ssn 01859070058) Ola: userId 1337 is the seed's person userId 1337 (partyId 501337", error, StringComparison.Ordinal);
    }

    [Fact]
    public void ASeedPartyWithOtherFieldsPassesAndReplacesTheSeedsEntry()
    {
        // Same identifiers and UUID (here derived), another name: the app's entry is served in place of the seed's.
        const string App = """{"persons":[],"orgs":[{"partyId":500006,"orgNumber":"991825827","name":"Digdir","unitType":"STAT"}]}""";
        Assert.Empty(Validate(App));

        var store = new TestDataStore(NullLogger<TestDataStore>.Instance);
        store.Register("ttd", "renames", Encoding.UTF8.GetBytes(App));
        var mixed = store.Register("ttd", "without-data", null);
        Assert.Equal("seed+apps", mixed.Source);
        Assert.Equal("Digdir", mixed.ByOrgNumber["991825827"].Name);
        Assert.Equal(8, mixed.Users.Count);
    }

    [Fact]
    public void AKeyThatNamesNoPartyOfTheFileIsAnError()
    {
        var errors = Validate("""{"persons":[{"ssn":"01859070058","userId":7001,"partyId":570001,"partyRoles":{"500000":[{"type":"altinn","value":"DAGL"}],"x":[],"570001":[{"type":"altinn","value":""}]},"accessPackages":{"999":["lonn"]}}],"orgs":[{"partyId":570100,"orgNumber":"310000000","parentPartyId":570200}]}""");

        Assert.Equal(5, errors.Count);
        Assert.Contains("partyRoles: party 500000 is not in this file: it is the seed's organisation partyId 500000 (orgNumber 897069644) DDG Fitness", errors[0], StringComparison.Ordinal);
        Assert.Contains("partyRoles: 'x' is not a party id", errors[1], StringComparison.Ordinal);
        Assert.Contains("partyRoles for '570001' has a role without a value", errors[2], StringComparison.Ordinal);
        Assert.Contains("accessPackages: party 999 is not a party in this file", errors[3], StringComparison.Ordinal);
        Assert.Contains("parentPartyId: party 570200 is not an organisation in this file", errors[4], StringComparison.Ordinal);
    }

    [Fact]
    public void IdentifiersAreUniqueAndASelfIdentifiedUserHasAnEmail()
    {
        var errors = Validate("""{"persons":[{"ssn":"","userId":7001,"partyId":570001,"partyRoles":{}},{"ssn":"01859070058","userId":7001,"partyId":570002,"partyRoles":{}},{"ssn":"01859070058","userId":7003,"partyId":-1,"partyRoles":{}}],"orgs":[]}""");

        Assert.Contains(errors, e => e.Contains("has no email", StringComparison.Ordinal));
        Assert.Contains(errors, e => e.Contains("userId 7001 is also", StringComparison.Ordinal));
        Assert.Contains(errors, e => e.Contains("ssn 01859070058 is also", StringComparison.Ordinal));
        Assert.Contains(errors, e => e.Contains("partyId must be 1 or more", StringComparison.Ordinal));
    }

    [Fact]
    public void ASystemUserBelongsToAnOrganisationOfTheFile()
    {
        var error = Assert.Single(Validate("""{"persons":[],"orgs":[],"systems":[{"id":"x","name":"X","systemUsers":[{"id":"8a5f3a1e-0000-4000-8000-000000000001","orgNumber":"950474084"}]}]}"""));
        Assert.Contains("orgNumber 950474084 is not an organisation in this file: it is the seed's organisation partyId 500700", error, StringComparison.Ordinal);
    }

    [Fact]
    public void AServiceOwnersOrganisationKeepsTheIdentityTheStackGivesIt()
    {
        var error = Assert.Single(Validate("""{"persons":[],"orgs":[{"partyId":50001,"orgNumber":"974760673","name":"Brønnøysundregistrene"}]}"""));
        Assert.Contains("is the service owner brg's organisation number, which the stack serves as party 974760673", error, StringComparison.Ordinal);

        Assert.Empty(Validate("""{"persons":[],"orgs":[{"partyId":974760673,"orgNumber":"974760673","name":"Brønnøysundregistrene"}]}"""));
    }

    [Fact]
    public void AnotherRegisteredAppKeepsItsIdentifiers()
    {
        const string Other = """{"persons":[],"orgs":[{"partyId":570100,"orgNumber":"310000000","name":"Eksempel AS"}]}""";

        Assert.Empty(Validate(Other, ("app ttd/other", Other)));
        var error = Assert.Single(Validate("""{"persons":[],"orgs":[{"partyId":570200,"orgNumber":"310000000","name":"Eksempel AS"}]}""", ("app ttd/other", Other)));
        Assert.StartsWith("organisation partyId 570200 (orgNumber 310000000) Eksempel AS: shares orgNumber with app ttd/other's organisation partyId 570100", error, StringComparison.Ordinal);
    }

    [Fact]
    public void TheMinimalModesStoreRefusesTestDataWithErrorsAndKeepsWhatItHad()
    {
        var store = new TestDataStore(NullLogger<TestDataStore>.Instance);
        var before = store.Current;

        var refused = Assert.Throws<ProvisioningRejectedException>(() => store.Register("ttd", "bad", Encoding.UTF8.GetBytes("""{"persons":[{"ssn":"01039012345","userId":7001,"partyId":570001,"partyRoles":{}}],"orgs":[]}""")));

        Assert.Contains("the Register refused it", refused.Message, StringComparison.Ordinal);
        Assert.Single(refused.Errors);
        Assert.Same(before, store.Current);
        Assert.Throws<ProvisioningRejectedException>(() => store.Register("ttd", "bad", Encoding.UTF8.GetBytes("[1]")));
        // A byte order mark (an editor on Windows) is not an error.
        Assert.Equal("apps", store.Register("ttd", "bom", Encoding.UTF8.GetBytes("\uFEFF{\"persons\":[],\"orgs\":[]}")).Source);
        Assert.False(store.Unregister("ttd", "bad"));
    }
}
