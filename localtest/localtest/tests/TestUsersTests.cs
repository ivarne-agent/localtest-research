using System.Net;
using System.Text;
using Localtest.IdPorten;

namespace Localtest.Tests;

/// <summary>
/// The front door's cached copy of the Register's test users: served for a few seconds, dropped by
/// <see cref="TestUsers.Invalidate"/>, and never stored from a read that started before the invalidation.
/// </summary>
public sealed class TestUsersTests
{
    private static CancellationToken Ct => TestContext.Current.CancellationToken;

    private static string Users(params int[] userIds)
        => "[" + string.Join(",", userIds.Select(id => $$"""{"userId":{{id}},"partyId":{{50000 + id}},"partyUuid":"{{Guid.Empty}}","ssn":null,"displayName":"User {{id}}","parties":[]}""")) + "]";

    [Fact]
    public async Task TheListIsReadOnceForAFewSeconds()
    {
        var register = new Register(Users(1));
        var testUsers = new TestUsers(register);

        await testUsers.GetAll(Ct);
        register.Answer = Users(1, 2);
        var users = await testUsers.GetAll(Ct);

        Assert.Equal(1, register.Requests);
        Assert.Equal([1], users.Select(u => u.UserId));
    }

    [Fact]
    public async Task InvalidateMakesTheNextReadAskTheRegister()
    {
        var register = new Register(Users(1));
        var testUsers = new TestUsers(register);
        await testUsers.GetAll(Ct);

        register.Answer = Users(1, 2);
        testUsers.Invalidate();
        var users = await testUsers.GetAll(Ct);

        Assert.Equal(2, register.Requests);
        Assert.Equal([1, 2], users.Select(u => u.UserId));
        // And the new list is cached again.
        await testUsers.GetAll(Ct);
        Assert.Equal(2, register.Requests);
    }

    [Fact]
    public async Task AReadThatStartedBeforeTheInvalidationDoesNotStoreTheOldList()
    {
        // The race behind task 84's 401: a sign-in reads the list, the provisioning writes the app's users and
        // invalidates while that read is on its way, and the read then answers with the list from before the write.
        var register = new Register(Users(1));
        var testUsers = new TestUsers(register);
        var release = new TaskCompletionSource();
        register.Hold = release.Task;

        var before = testUsers.GetAll(Ct);
        await register.Entered.Task.WaitAsync(TimeSpan.FromSeconds(10), Ct);
        register.Hold = null;
        register.Answer = Users(1, 2);
        testUsers.Invalidate();
        // A read after the invalidation waits for the one on its way and must not take its list.
        var after = testUsers.GetAll(Ct);
        release.SetResult();

        Assert.Equal([1], (await before).Select(u => u.UserId));
        Assert.Equal([1, 2], (await after).Select(u => u.UserId));
        Assert.Equal([1, 2], (await testUsers.GetAll(Ct)).Select(u => u.UserId));
        Assert.Equal(2, register.Requests);
    }

    /// <summary>The Register's <c>test-users</c> endpoint: answers <see cref="Answer"/>, after <see cref="Hold"/> when set.</summary>
    private sealed class Register(string answer) : HttpMessageHandler, IHttpClientFactory
    {
        private int _requests;

        public string Answer { get; set; } = answer;

        public Task? Hold { get; set; }

        public TaskCompletionSource Entered { get; } = new(TaskCreationOptions.RunContinuationsAsynchronously);

        public int Requests => _requests;

        public HttpClient CreateClient(string name) => new(this, disposeHandler: false);

        protected override async Task<HttpResponseMessage> SendAsync(HttpRequestMessage request, CancellationToken cancellationToken)
        {
            Assert.Equal("http://register/register/api/localtest/test-users", request.RequestUri?.ToString());
            Interlocked.Increment(ref _requests);
            var answer = Answer;
            var hold = Hold;
            Entered.TrySetResult();
            if (hold is not null)
                await hold;
            return new HttpResponseMessage(HttpStatusCode.OK) { Content = new StringContent(answer, Encoding.UTF8, "application/json") };
        }
    }
}
