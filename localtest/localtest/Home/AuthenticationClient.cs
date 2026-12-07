using System.Globalization;
using System.Net;
using System.Net.Http.Headers;
using Localtest.IdPorten;
using Microsoft.AspNetCore.WebUtilities;

namespace Localtest.Home;

/// <summary>
/// Production Authentication, called over HTTP from <c>/Home</c>: the browser sign-in run headlessly, and the token
/// exchanges. Calls go straight to the component by its service name (<c>http://authentication/…</c>, resolved by service
/// discovery) with the public <c>Host</c>, as the front door forwards a browser's: Authentication builds its redirects
/// and cookies from it, and service discovery keeps a <c>Host</c> that is set.
/// The Authentication feature's code-flow helper (<c>Authentication/</c>) shares the upstream half of the sign-in.
/// </summary>
/// <remarks>
/// In minimal mode (<c>Emulation/</c>) an <see cref="IInProcessAuthentication"/> is registered, and <see cref="SignIn"/>
/// and <see cref="Exchange"/> go to it instead of over HTTP: the tokens are minted in process.
/// </remarks>
public sealed class AuthenticationClient(IHttpClientFactory httpClientFactory, LocaltestSettings localtest, AuthorizationCodes codes, IdPortenSettings idPorten, IInProcessAuthentication? inProcess = null)
{
    /// <summary>The named client: Authentication's redirects and cookies are read, not followed or stored.</summary>
    public const string HttpClientName = "localtest-authentication";

    public sealed record SignInResult(string[] SetCookies, string Jwt);

    /// <summary>
    /// Signs <paramref name="user"/> in at <paramref name="acr"/> as a browser would, minus the picker page: production
    /// <c>authentication?goTo=</c> redirects to the fake ID-porten's <c>authorize</c>; the code for the chosen identity is
    /// issued here; production <c>upstream/callback</c> redeems it at the fake's token endpoint, validates the tokens,
    /// creates the session and answers the cookies. The JWT carries the user's own party, as production's does.
    /// </summary>
    public async Task<(SignInResult? Result, string? Error)> SignIn(TestUser user, string acr, CancellationToken cancellationToken)
    {
        if (inProcess is not null)
        {
            return await inProcess.SignIn(user, acr, cancellationToken);
        }

        var (callback, error) = await SignInUpstream("authentication/api/v1/authentication?goTo=" + Uri.EscapeDataString(localtest.PlatformEndpoint), user, acr, cancellationToken);
        if (callback is null)
        {
            return (null, error);
        }

        var jwt = callback.SetCookies.Select(c => CookieValue(c, "AltinnStudioRuntime")).FirstOrDefault(v => !string.IsNullOrEmpty(v));
        return jwt is null
            ? (null, $"Production sign-in answered {(int)callback.Status} without the AltinnStudioRuntime cookie: {callback.Body}")
            : (new SignInResult(callback.SetCookies, jwt), null);
    }

    /// <summary>Production <c>upstream/callback</c>'s answer: its redirect (not followed), cookies and body.</summary>
    public sealed record CallbackResponse(HttpStatusCode Status, Uri? Location, string[] SetCookies, string Body);

    /// <summary>
    /// The steps every sign-in shares: <paramref name="authorizePathAndQuery"/> on production Authentication (the
    /// <c>goTo</c> sign-in, or <c>authorize</c> for a registered client) must redirect to the fake ID-porten's
    /// <c>authorize</c>; the code for <paramref name="user"/> at <paramref name="acr"/> is issued here instead of the picker;
    /// production <c>upstream/callback</c> is called with it, and its answer is returned unfollowed.
    /// </summary>
    public async Task<(CallbackResponse? Callback, string? Error)> SignInUpstream(string authorizePathAndQuery, TestUser user, string acr, CancellationToken cancellationToken)
    {
        using var client = httpClientFactory.CreateClient(HttpClientName);
        using var authorize = await client.SendAsync(Request(HttpMethod.Get, authorizePathAndQuery), cancellationToken);
        if (authorize.Headers.Location is not { } upstream || !upstream.IsAbsoluteUri)
        {
            return (null, $"Production authorize answered {(int)authorize.StatusCode} without a redirect to the identity provider: {await authorize.Content.ReadAsStringAsync(cancellationToken)}");
        }

        var query = QueryHelpers.ParseQuery(upstream.Query);
        var redirectUri = query["redirect_uri"].ToString();
        if (string.IsNullOrEmpty(redirectUri) || string.IsNullOrEmpty(query["state"]))
        {
            return (null, $"Production authorize redirected to {upstream.GetLeftPart(UriPartial.Path)} without state or redirect_uri ({upstream.Query}).");
        }

        var code = codes.Issue(new AuthorizationGrant(
            string.IsNullOrEmpty(user.Ssn) ? null : user.Ssn,
            user.UserId,
            acr,
            query["client_id"].ToString(),
            redirectUri,
            NullIfEmpty(query["nonce"]),
            NullIfEmpty(query["code_challenge"])));
        var callback = QueryHelpers.AddQueryString(
            new Uri(redirectUri).PathAndQuery.TrimStart('/'),
            new Dictionary<string, string?> { ["code"] = code, ["state"] = query["state"], ["iss"] = idPorten.Issuer });
        using var response = await client.SendAsync(Request(HttpMethod.Get, callback), cancellationToken);
        var setCookies = response.Headers.TryGetValues("Set-Cookie", out var values) ? values.ToArray() : [];
        return (new CallbackResponse(response.StatusCode, response.Headers.Location, setCookies, await response.Content.ReadAsStringAsync(cancellationToken)), null);
    }

    /// <summary>
    /// Production <c>exchange/{provider}</c> with <paramref name="externalToken"/>; the Altinn token, or null when the
    /// exchange refused it. <paramref name="test"/> (<c>test=true</c>) lets a Digdir consumer with a service-owner scope
    /// come out as <c>ttd</c>; without it Digdir stays <c>digdir</c>.
    /// </summary>
    public async Task<(string? Token, string? Error)> Exchange(string provider, string externalToken, CancellationToken cancellationToken, bool test = true)
    {
        if (inProcess is not null)
        {
            return await inProcess.Exchange(provider, externalToken, test, cancellationToken);
        }

        using var client = httpClientFactory.CreateClient(HttpClientName);
        using var request = Request(HttpMethod.Get, $"authentication/api/v1/exchange/{provider}?test={(test ? "true" : "false")}");
        request.Headers.Authorization = new AuthenticationHeaderValue("Bearer", externalToken);
        using var response = await client.SendAsync(request, cancellationToken);
        var body = await response.Content.ReadAsStringAsync(cancellationToken);
        return response.IsSuccessStatusCode
            ? (body.Trim().Trim('"'), null)
            : (null, $"exchange/{provider} answered {(int)response.StatusCode}: {body}");
    }

    /// <summary>
    /// The production cookies for the browser: the party cookies set to the selected party (the old localtest's
    /// <c>UserSelect=userId.partyId</c>; the JWT keeps the user's own party). Their other attributes are Authentication's:
    /// it sets no <c>Secure</c> over the stack's plain http (localtest/reviews/cookies.md).
    /// </summary>
    public static IEnumerable<string> ForBrowser(IEnumerable<string> setCookies, int partyId, Guid partyUuid)
    {
        foreach (var setCookie in setCookies)
        {
            var parts = setCookie.Split(';').Select(p => p.Trim()).ToList();
            var name = parts[0].Split('=', 2)[0];
            parts[0] = name switch
            {
                "AltinnPartyId" => name + "=" + partyId.ToString(CultureInfo.InvariantCulture),
                "AltinnPartyUuid" => name + "=" + partyUuid.ToString(),
                _ => parts[0],
            };
            yield return string.Join("; ", parts);
        }
    }

    /// <summary>A request to production Authentication by its service name with the public <c>Host</c>, as the front door forwards a browser's.</summary>
    public HttpRequestMessage Request(HttpMethod method, string pathAndQuery)
    {
        var request = new HttpRequestMessage(method, "http://authentication/" + pathAndQuery);
        request.Headers.Host = localtest.PublicHost;
        return request;
    }

    private static string? CookieValue(string setCookie, string name)
    {
        var pair = setCookie.Split(';', 2)[0].Split('=', 2);
        return pair.Length == 2 && pair[0].Trim() == name ? WebUtility.UrlDecode(pair[1].Trim()) : null;
    }

    private static string? NullIfEmpty(string? value) => string.IsNullOrEmpty(value) ? null : value;
}

/// <summary>
/// Authentication's sign-in and token exchanges in process instead of production Authentication over HTTP: the minimal
/// mode's (<c>Emulation/</c>), which <see cref="AuthenticationClient"/> uses when one is registered.
/// </summary>
public interface IInProcessAuthentication
{
    /// <summary>As <see cref="AuthenticationClient.SignIn"/>: the user's token and the cookies of a browser sign-in.</summary>
    Task<(AuthenticationClient.SignInResult? Result, string? Error)> SignIn(TestUser user, string acr, CancellationToken cancellationToken);

    /// <summary>As <see cref="AuthenticationClient.Exchange"/>.</summary>
    Task<(string? Token, string? Error)> Exchange(string provider, string externalToken, bool test, CancellationToken cancellationToken);
}
