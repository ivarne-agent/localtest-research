using System.Net.Http.Json;

namespace Localtest.IdPorten;

/// <summary>
/// The seeded test users, read from the register component's <c>register/api/localtest/test-users</c> by its service
/// name (<c>http://register/…</c>, resolved by service discovery), not through the front door. Cached for a few seconds, so a page render and the form post that follows see
/// the same list without hammering the register; <see cref="Invalidate"/> (the provisioning, after every write to the
/// Register's test data) drops it, so a list read before an app's test users were written is never served after. In
/// minimal mode (<c>Emulation/</c>) an <paramref name="inProcess"/> source is registered and answers instead, from the
/// emulated Register's store, uncached.
/// </summary>
public sealed class TestUsers(IHttpClientFactory httpClientFactory, ITestUserSource? inProcess = null)
{
    private static readonly TimeSpan CacheFor = TimeSpan.FromSeconds(5);
    private readonly SemaphoreSlim _lock = new(1, 1);
    private Cached? _cached;

    // Bumped by Invalidate. A list is served only while the generation it was fetched in is current, so a fetch that
    // started before a write and ends after the invalidation stores a list nobody is served.
    private long _generation;

    public Uri Endpoint { get; } = new("http://register/register/api/localtest/test-users");

    /// <summary>Drops the cached list: the next <see cref="GetAll"/> reads the Register, including one already waiting.</summary>
    public void Invalidate() => Interlocked.Increment(ref _generation);

    public async Task<TestUser[]> GetAll(CancellationToken cancellationToken)
    {
        if (inProcess is not null)
        {
            return await inProcess.GetAll(cancellationToken);
        }

        if (Current() is { } cached)
        {
            return cached;
        }

        await _lock.WaitAsync(cancellationToken);
        try
        {
            if (Current() is { } again)
            {
                return again;
            }

            var generation = Interlocked.Read(ref _generation);
            using var client = httpClientFactory.CreateClient();
            var users = await client.GetFromJsonAsync(Endpoint, LocaltestJsonContext.Default.TestUserArray, cancellationToken) ?? [];
            _cached = new Cached(users, DateTimeOffset.UtcNow, generation);
            return users;
        }
        finally
        {
            _lock.Release();
        }
    }

    private TestUser[]? Current()
        => _cached is { } cached && cached.Generation == Interlocked.Read(ref _generation) && DateTimeOffset.UtcNow - cached.At < CacheFor
            ? cached.Users
            : null;

    private sealed record Cached(TestUser[] Users, DateTimeOffset At, long Generation);
}

/// <summary>The test users from somewhere other than the Register over HTTP: the minimal mode's in-process store.</summary>
public interface ITestUserSource
{
    Task<TestUser[]> GetAll(CancellationToken cancellationToken);
}

/// <summary>
/// A seeded test user, the part of the register's <c>test-users</c> entry the picker and <c>/Home</c> need. Persons sign
/// in by <c>Ssn</c>; self-identified users have none and sign in by <c>UserId</c>. <c>Parties</c> starts with the user's
/// own party, then the parties the user holds something for directly.
/// </summary>
public sealed record TestUser(int UserId, int PartyId, Guid PartyUuid, string? Ssn, string DisplayName, TestUserParty[]? Parties)
{
    public IEnumerable<TestUserParty> OtherParties => (Parties ?? []).Where(p => p.PartyId != PartyId);

    /// <summary>The user's own party, or one of the others; null when the user cannot act for it.</summary>
    public (int PartyId, Guid PartyUuid)? FindParty(int partyId)
        => partyId == PartyId
            ? (PartyId, PartyUuid)
            : OtherParties.FirstOrDefault(p => p.PartyId == partyId) is { } party ? (party.PartyId, party.PartyUuid) : null;
}

public sealed record TestUserParty(int PartyId, Guid PartyUuid, string DisplayName);
