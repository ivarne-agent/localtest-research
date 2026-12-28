using System.Text;

namespace Localtest.Provisioning;

/// <summary>
/// Where the provisioning steps that are not Storage's push to: the Register's test data (step 1), the PDP's policy
/// store (step 3), the Resource Registry's subject reload (step 3b), the Access Management refresh (step 4) and the
/// PDP's cache refresh (step 4b).
/// <see cref="HttpProvisioningTarget"/> calls the services over HTTP by name (the default stack). The minimal mode
/// (<c>Emulation/</c>) registers an in-process one that keeps the data in the emulated services' memory, service by
/// service; Storage's steps (metadata, texts) are HTTP in both modes. One interface rather than one per step: the step
/// list stays in one place (<see cref="LocaltestProvisioner"/>), and which services are emulated is the in-process
/// target's decision per call.
/// </summary>
public interface IProvisioningTarget
{
    /// <summary>
    /// Step 1: the app's test users as the app has them (null: the app has none). Test data with errors throws
    /// <see cref="ProvisioningRejectedException"/> with every error, and the Register keeps its previous data.
    /// </summary>
    Task PutTestData(AppId appId, ReadOnlyMemory<byte>? testData, CancellationToken cancellationToken);

    /// <summary>Step 3: the app's policy, placeholders already replaced, with Designer's token.</summary>
    Task PutPolicy(AppId appId, string policy, string studioToken, CancellationToken cancellationToken);

    /// <summary>Step 3b: the Resource Registry derives the app's subjects from the pushed policy.</summary>
    Task ReloadResourceSubjects(AppId appId, CancellationToken cancellationToken);

    /// <summary>
    /// Step 4: Access Management refreshes its copy of parties, roles and resources. Returns what it could not apply
    /// (its summary's <c>notImported</c>, <c>unknownRoleCodes</c> and <c>unknownPackages</c>; empty when none).
    /// </summary>
    Task<RefreshProblems> RefreshAccessManagement(CancellationToken cancellationToken);

    /// <summary>
    /// Step 4b, and the last step of a deprovisioning: the PDP drops what it cached about users, parties, roles, access
    /// packages and delegations (its party lookup for 10 minutes, delegation changes for 5, the rest for the one minute
    /// the localtest configuration allows), so a decision after the app's test data changed reads the new data at once.
    /// A failure is the platform's (<see cref="HttpRequestException"/> without a status code), never a rejection of the
    /// app's artefacts.
    /// </summary>
    Task RefreshAuthorization(CancellationToken cancellationToken);

    /// <summary>Deprovisioning: removes the app's test users (none registered is fine).</summary>
    Task RemoveTestData(AppId appId, CancellationToken cancellationToken);

    /// <summary>Deprovisioning: removes the app's policy where the target keeps it per registration (the PDP over HTTP keeps it).</summary>
    Task RemovePolicy(AppId appId, CancellationToken cancellationToken);
}

/// <summary>The provisioning steps over HTTP to each service by its name (what <see cref="LocaltestProvisioner"/> did inline before).</summary>
public sealed class HttpProvisioningTarget(HttpClient client) : IProvisioningTarget
{
    public async Task PutTestData(AppId appId, ReadOnlyMemory<byte>? testData, CancellationToken cancellationToken)
    {
        var uri = LocaltestProvisioner.Service("register", $"/register/api/localtest/apps/{appId.Org}/{appId.App}");
        using var request = new HttpRequestMessage(HttpMethod.Put, uri) { Content = PlatformHttp.Json(testData) };
        using var response = await PlatformHttp.SendAsync(client, request, cancellationToken);
        if (response.IsSuccessStatusCode)
            return;
        var body = await response.Content.ReadAsStringAsync(cancellationToken);
        // The Register refuses test data with errors (422; 400 for a body that is not test data) with a problem that lists them.
        if (response.StatusCode is System.Net.HttpStatusCode.BadRequest or System.Net.HttpStatusCode.UnprocessableEntity)
            throw ProvisioningRejectedException.TestData(appId.Org, appId.App, ProblemErrors(body) ?? [PlatformHttp.Truncate(body)]);
        throw new HttpRequestException($"PUT {uri} returned {(int)response.StatusCode}: {PlatformHttp.Truncate(body)}", null, response.StatusCode);
    }

    /// <summary>The <c>errors</c> of a problem document (strings), or null when it has none.</summary>
    public static IReadOnlyList<string>? ProblemErrors(string body)
    {
        try
        {
            using var json = System.Text.Json.JsonDocument.Parse(body);
            return json.RootElement.ValueKind == System.Text.Json.JsonValueKind.Object
                && json.RootElement.TryGetProperty("errors", out var errors)
                && errors.ValueKind == System.Text.Json.JsonValueKind.Array
                ? [.. errors.EnumerateArray().Select(static e => e.ValueKind == System.Text.Json.JsonValueKind.String ? e.GetString()! : e.ToString())]
                : null;
        }
        catch (System.Text.Json.JsonException)
        {
            return null;
        }
    }

    public Task PutPolicy(AppId appId, string policy, string studioToken, CancellationToken cancellationToken)
        => PlatformHttp.Send(
            client,
            HttpMethod.Post,
            LocaltestProvisioner.Service("authorization", $"/authorization/api/v1/policies?org={Uri.EscapeDataString(appId.Org)}&app={Uri.EscapeDataString(appId.App)}"),
            new StringContent(policy, Encoding.UTF8, "application/xml"),
            studioToken,
            cancellationToken
        );

    // Anonymous endpoint; the app's own resource is computed from Storage's application list.
    public Task ReloadResourceSubjects(AppId appId, CancellationToken cancellationToken)
        => PlatformHttp.Send(
            client,
            HttpMethod.Get,
            LocaltestProvisioner.Service("resource-registry", $"/resourceregistry/api/v1/resource/app_{Uri.EscapeDataString(appId.Org)}_{Uri.EscapeDataString(appId.App)}/policy/subjects?reloadFromXacml=true"),
            null,
            null,
            cancellationToken
        );

    public async Task<RefreshProblems> RefreshAccessManagement(CancellationToken cancellationToken)
    {
        var uri = LocaltestProvisioner.Service("access-management", "/accessmanagement/api/localtest/refresh");
        using var request = new HttpRequestMessage(HttpMethod.Post, uri);
        using var response = await PlatformHttp.SendAsync(client, request, cancellationToken);
        var body = await response.Content.ReadAsStringAsync(cancellationToken);
        if (!response.IsSuccessStatusCode)
            throw new HttpRequestException($"POST {uri} returned {(int)response.StatusCode}: {PlatformHttp.Truncate(body)}", null, response.StatusCode);
        return RefreshProblems.Parse(body);
    }

    public async Task RefreshAuthorization(CancellationToken cancellationToken)
    {
        // Anonymous localtest endpoint of the Authorization component (components/authorization/fakes): compacts the
        // PDP's whole memory cache. Not PlatformHttp.Send: its HttpRequestException carries the status code, and a 400
        // or 422 would read as a rejection of the app's artefacts; whatever this answers, it is the platform's failure.
        var uri = LocaltestProvisioner.Service("authorization", "/authorization/api/localtest/refresh");
        using var request = new HttpRequestMessage(HttpMethod.Post, uri);
        using var response = await PlatformHttp.SendAsync(client, request, cancellationToken);
        if (!response.IsSuccessStatusCode)
        {
            var body = await response.Content.ReadAsStringAsync(cancellationToken);
            throw new HttpRequestException($"POST {uri} returned {(int)response.StatusCode}: {PlatformHttp.Truncate(body)}");
        }
    }

    public Task RemoveTestData(AppId appId, CancellationToken cancellationToken)
        => PlatformHttp.Send(
            client,
            HttpMethod.Delete,
            LocaltestProvisioner.Service("register", $"/register/api/localtest/apps/{appId.Org}/{appId.App}"),
            null,
            null,
            cancellationToken,
            // The Register answers 404 for an app it has no test data for: nothing to remove, so a repeated or
            // never-provisioned removal succeeds (the front door's DELETE is idempotent).
            notFoundIsSuccess: true
        );

    // The PDP keeps the policy, as it keeps an app Designer no longer deploys.
    public Task RemovePolicy(AppId appId, CancellationToken cancellationToken) => Task.CompletedTask;
}

/// <summary>
/// What Access Management's refresh could not apply, from its summary: <c>notImported</c> (<c>user 1234</c>, <c>party
/// {uuid} of user 1234</c>, <c>system user {uuid}</c>: the Register serves them, its import does not hold them),
/// <c>unknownRoleCodes</c> and <c>unknownPackages</c> (codes and package URNs it does not know). An older image without a
/// list: empty.
/// </summary>
public sealed record RefreshProblems(IReadOnlyList<string> NotImported, IReadOnlyList<string> UnknownRoleCodes, IReadOnlyList<string> UnknownPackages)
{
    public static RefreshProblems None { get; } = new([], [], []);

    public static RefreshProblems Parse(string body)
    {
        try
        {
            using var json = System.Text.Json.JsonDocument.Parse(body);
            if (json.RootElement.ValueKind != System.Text.Json.JsonValueKind.Object)
                return None;
            return new(List(json.RootElement, "notImported"), List(json.RootElement, "unknownRoleCodes"), List(json.RootElement, "unknownPackages"));
        }
        catch (System.Text.Json.JsonException)
        {
            return None;
        }

        static IReadOnlyList<string> List(System.Text.Json.JsonElement root, string name)
            => root.TryGetProperty(name, out var list) && list.ValueKind == System.Text.Json.JsonValueKind.Array
                ? [.. list.EnumerateArray().Select(static e => e.ToString()).Distinct(StringComparer.Ordinal)]
                : [];
    }
}
