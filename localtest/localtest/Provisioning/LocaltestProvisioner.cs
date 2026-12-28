using System.Text.Json;
using Microsoft.Extensions.Logging;

namespace Localtest.Provisioning;

/// <summary>
/// Deploys an app to the localtest platform the way Altinn Studio deploys one: the test users to the Register, the
/// application metadata and texts to Storage, the authorization policy to the PDP, the Resource Registry's subject
/// reload, the Access Management refresh, the PDP's cache refresh, and, with the optional <c>dialogporten</c> group up, Dialogporten's sync of
/// the Resource Registry. Every call is plain HTTP to a service by its name (<c>http://storage/storage/api/v1/…</c>), which
/// the client's service-discovery handler resolves from <c>services__{name}__http__0</c>; every step is idempotent:
/// running it again replaces what the previous run pushed. One instance serves one platform; calls are not meant to run
/// concurrently. Copied from studioctl's provisioning library (see <see cref="AppId"/>).
/// </summary>
public sealed class LocaltestProvisioner
{
    private readonly LocaltestProvisionerOptions _options;
    private readonly HttpClient _client;
    private readonly IProvisioningTarget _target;
    private readonly ILogger _logger;

    // Whether the last Dialogporten sync failed: logged once, then retried quietly until it answers.
    private bool _dialogportenSyncFailing;

    /// <param name="options">The host's callbacks.</param>
    /// <param name="client">Used for the platform and, through the sources the caller passes, the app; not disposed.</param>
    /// <param name="logger">Receives the step results; the caller picks the category.</param>
    /// <param name="target">Where steps 1, 3, 3b, 4 and 4b go; default: the services over HTTP through <paramref name="client"/>.</param>
    public LocaltestProvisioner(LocaltestProvisionerOptions options, HttpClient client, ILogger logger, IProvisioningTarget? target = null)
    {
        ArgumentNullException.ThrowIfNull(options);
        ArgumentNullException.ThrowIfNull(client);
        ArgumentNullException.ThrowIfNull(logger);
        _options = options;
        _client = client;
        _target = target ?? new HttpProvisioningTarget(client);
        _logger = logger;
    }

    /// <summary>
    /// Reads the app's artefacts from <paramref name="source"/> and pushes them, steps 1 to 5 in order. A failing step
    /// throws (<see cref="HttpRequestException"/> with the method, URI, status and the start of the body) and leaves the
    /// later steps undone; run it again. Test data with errors, or that Access Management cannot apply for the app's own
    /// entries, throws <see cref="ProvisioningRejectedException"/> with every error, the app's test data not loaded (step 1
    /// refused, or taken out again after step 4). Step 5's failure does not throw.
    /// </summary>
    public async Task<ProvisionResult> Provision(AppId appId, IAppSource source, CancellationToken cancellationToken)
    {
        ArgumentNullException.ThrowIfNull(source);
        var (org, app) = (appId.Org, appId.App);

        var artifacts = await source.Read(appId, cancellationToken);
        var studioToken = await GetStudioToken(cancellationToken);

        // 1. Register: the app's test users as posted (an empty body: none).
        try
        {
            await _target.PutTestData(appId, artifacts.TestData, cancellationToken);
        }
        finally
        {
            _options.TestDataChanged();
        }

        // 2. Storage: application metadata and texts through the production endpoints, created or replaced.
        await PlatformHttp.CreateOrReplace(
            _client,
            Service("storage", $"/storage/api/v1/applications?appId={org}/{app}"),
            Service("storage", $"/storage/api/v1/applications/{org}/{app}"),
            () => PlatformHttp.Json(artifacts.ApplicationMetadata),
            studioToken,
            cancellationToken
        );
        foreach (var (language, text) in artifacts.Texts)
        {
            await PlatformHttp.CreateOrReplace(
                _client,
                Service("storage", $"/storage/api/v1/applications/{org}/{app}/texts"),
                Service("storage", $"/storage/api/v1/applications/{org}/{app}/texts/{Uri.EscapeDataString(language)}"),
                () => PlatformHttp.Json(text),
                studioToken,
                cancellationToken
            );
        }

        // 3. The PDP: the policy with Designer's placeholder replacement.
        if (artifacts.Policy is { } policy && !string.IsNullOrWhiteSpace(policy))
        {
            await _target.PutPolicy(appId, PolicyPlaceholders.Replace(policy, appId), studioToken, cancellationToken);

            // 3b. The Resource Registry derives the app's subjects from the pushed policy, as Designer does on deploy.
            await _target.ReloadResourceSubjects(appId, cancellationToken);
        }

        // 4. Access Management keeps its own copy of parties, roles and resources. What it could not apply for this app's
        // own entries (users its import did not take, role codes and packages it does not know) leaves the app's users
        // without what the file gives them: the provisioning is rejected and the app's test data taken out again, so
        // nothing is half-loaded and later provisionings of other apps do not trip over it. The rest is a warning.
        var warnings = new List<string>();
        var problems = await _target.RefreshAccessManagement(cancellationToken);
        var appData = ParseTestData(artifacts.TestData);
        var errors = AccessManagementErrors(problems, appData, out var others);
        if (errors.Count > 0)
        {
            await RollBackTestData(appId, cancellationToken);
            throw new ProvisioningRejectedException(
                $"Access Management could not apply the test data of {appId} (App/wwwroot/testData.json): {errors.Count} error(s), so its users would not have "
                    + $"the roles and access packages the file gives them. The app's test data was removed from the Register again. The format and the rules: {Altinn.Register.Localtest.TestData.TestDataValidator.DocsUrl}",
                errors
            );
        }

        if (others.Count > 0)
        {
            warnings.Add(
                $"Access Management did not import {string.Join(", ", others)} from the Register (not this app's test data), so they have no roles or "
                    + "access packages; see Access Management's log (Failed to ingest and/or merge Entity batch)"
            );
            _logger.LogWarning("Provisioning {AppId}: {Warning}", appId.ToString(), warnings[^1]);
        }

        // 4b. The PDP caches what it read about users, parties, roles, packages and delegations (up to 10 minutes for a
        // party lookup), so a decision asked while the previous test data was loaded, or between steps 1 and 4, would
        // outlive this provisioning. After step 4, since the PDP reads roles and packages from Access Management. A
        // failure fails the provisioning (the platform's failure, retried on the next registration).
        await _target.RefreshAuthorization(cancellationToken);

        // 5. Dialogporten (optional group): the Janitor's two Resource Registry syncs and a cache clear, so the app's
        // resource and subjects are known at once instead of after the 20-minute resource cache. After step 4 because the
        // clear also drops the authorized-parties cache, which then reads the test users Access Management has just
        // refreshed; after 3b because the subject sync reads what the registry derived from the policy.
        var dialogporten = await SyncDialogporten(appId.ToString(), cancellationToken);

        var result = new ProvisionResult(
            artifacts.Texts.Count,
            artifacts.Policy is not null,
            artifacts.TestData is not null,
            dialogporten,
            warnings
        );
        if (_logger.IsEnabled(LogLevel.Information))
            _logger.LogInformation(
                "Provisioned {AppId} from {Source}: metadata, {TextCount} text resource(s), policy {HasPolicy}, test data {HasTestData}",
                appId.ToString(),
                source.ToString(),
                result.TextCount,
                result.HasPolicy,
                result.HasTestData
            );
        return result;
    }

    /// <summary>
    /// Removes the app's test users from the Register (none registered is fine), refreshes Access Management and then
    /// the PDP's caches, so the removed users' roles (and the seed's, back when no app has test data) apply to the next
    /// decision. Storage, the policy store and the Resource Registry keep the app, as they keep an app Designer no longer
    /// deploys.
    /// </summary>
    public async Task Deprovision(AppId appId, CancellationToken cancellationToken)
    {
        await RemoveTestData(appId, cancellationToken);
        await _target.RemovePolicy(appId, cancellationToken);
        await _target.RefreshAccessManagement(cancellationToken);
        await _target.RefreshAuthorization(cancellationToken);
        if (_logger.IsEnabled(LogLevel.Information))
            _logger.LogInformation("Removed {AppId}'s test users from the platform", appId.ToString());
    }

    /// <summary>
    /// Step 5 on its own: Dialogporten's localtest sync when <see cref="LocaltestProvisionerOptions.DialogportenRunning"/>
    /// says the group is up (logged as skipped otherwise). A runner calls it again when the group comes up after the
    /// apps were provisioned, or after a <see cref="DialogportenSync.Failed"/>. Never throws for a failed sync, since
    /// Dialogporten is optional; the first failure in a row is logged as a warning.
    /// </summary>
    /// <param name="reason">What the sync is for, in the log: an app id or a description.</param>
    /// <param name="cancellationToken">Cancels the sync; cancellation is thrown, not reported.</param>
    public async Task<DialogportenSync> SyncDialogporten(string reason, CancellationToken cancellationToken)
    {
        if (!_options.DialogportenRunning())
        {
            if (_logger.IsEnabled(LogLevel.Information))
                _logger.LogInformation(
                    "Dialogporten sync for {Reason} skipped: the dialogporten group is not running",
                    reason
                );
            return DialogportenSync.Skipped;
        }

        var uri = Service("dialogporten-webapi", "/dialogporten/api/v1/localtest/sync");
        try
        {
            using var request = new HttpRequestMessage(HttpMethod.Post, uri);
            using var response = await PlatformHttp.SendAsync(_client, request, cancellationToken);
            var body = await response.Content.ReadAsStringAsync(cancellationToken);
            if (!response.IsSuccessStatusCode)
                throw new HttpRequestException(
                    $"POST {uri} returned {(int)response.StatusCode}: {PlatformHttp.Truncate(body)}"
                );
            _dialogportenSyncFailing = false;
            if (_logger.IsEnabled(LogLevel.Information))
                _logger.LogInformation(
                    "Dialogporten synced the Resource Registry for {Reason}: {Summary}",
                    reason,
                    DialogportenSyncSummary(body)
                );
            return DialogportenSync.Synced;
        }
        catch (OperationCanceledException) when (cancellationToken.IsCancellationRequested)
        {
            throw;
        }
#pragma warning disable CA1031 // Dialogporten is optional: any failure is reported and retried, never thrown.
        catch (Exception ex)
#pragma warning restore CA1031
        {
            if (!_dialogportenSyncFailing)
                _logger.LogWarning(
                    ex,
                    "Dialogporten sync for {Reason} failed; retrying on the next refresh (by hand: POST {Uri})",
                    reason,
                    uri
                );
            _dialogportenSyncFailing = true;
            return DialogportenSync.Failed;
        }
    }

    /// <summary>
    /// The refresh's problems that concern the app's own file, one message per entry; <paramref name="others"/> gets the
    /// parties of other data it did not import (unknown codes and packages of other data are not this app's concern).
    /// </summary>
    internal static IReadOnlyList<string> AccessManagementErrors(RefreshProblems problems, Altinn.Register.Localtest.TestData.TestDataFile? data, out IReadOnlyList<string> others)
    {
        var errors = new List<string>();
        var rest = new List<string>();
        var persons = (data?.Persons ?? []).GroupBy(p => p.UserId).ToDictionary(g => g.Key, g => g.First());
        var systemUsers = (data?.Systems ?? []).SelectMany(s => s.SystemUsers).Select(u => u.Id).ToHashSet();
        var reported = new HashSet<int>();
        foreach (var missing in problems.NotImported)
        {
            if (UserIdOf(missing) is int userId && persons.TryGetValue(userId, out var person))
            {
                if (reported.Add(userId))
                {
                    errors.Add(
                        $"{Altinn.Register.Localtest.TestData.TestDataValidator.Describe(person)}: Access Management did not import {(missing.StartsWith("user ", StringComparison.Ordinal) ? "this user" : missing)} from the Register "
                            + "(its import refused the batch; its log says why: Failed to ingest and/or merge Entity batch), so the user has no roles or access packages and the app answers 403. "
                            + "The usual cause is a person or organisation number Access Management already holds under another party: give each number the partyId and partyUuid it had before, "
                            + "or reset the stack (studioctl env reset -r localtest-v2, or the Aspire dashboard's reset command)"
                    );
                }
            }
            else if (missing.StartsWith("system user ", StringComparison.Ordinal) && Guid.TryParse(missing["system user ".Length..], out var id) && systemUsers.Contains(id))
            {
                errors.Add($"system user {id}: Access Management did not import it or its organisation from the Register, so it gets no access packages; see Access Management's log (Failed to ingest and/or merge Entity batch)");
            }
            else
            {
                rest.Add(missing);
            }
        }

        foreach (var code in problems.UnknownRoleCodes)
        {
            foreach (var person in persons.Values.Where(p => p.PartyRoles.Values.Any(roles => (roles ?? []).Any(r => string.Equals(r?.Value, code, StringComparison.OrdinalIgnoreCase)))))
            {
                errors.Add($"{Altinn.Register.Localtest.TestData.TestDataValidator.Describe(person)}: partyRoles: '{code}' is not a role code Access Management knows, so the user does not get it. Use an Altinn role code (DAGL, PRIV, REGNA, A0239, ...) or a CCR role (daglig-leder, ...)");
            }
        }

        foreach (var package in problems.UnknownPackages)
        {
            foreach (var person in persons.Values.Where(p => p.AccessPackages.Values.Any(list => (list ?? []).Any(v => PackageUrn(v) == package))))
            {
                errors.Add($"{Altinn.Register.Localtest.TestData.TestDataValidator.Describe(person)}: accessPackages: '{package}' is not an access package Access Management knows, so the user does not get it. Use a package identifier from Access Management's list (such as lonn or regnskapsforer-med-signeringsrettighet)");
            }

            foreach (var system in (data?.Systems ?? []).Where(s => s.SystemUsers.Any(u => u.AccessPackages.Any(v => PackageUrn(v) == package))))
            {
                errors.Add($"system '{system.Id}': accessPackages: '{package}' is not an access package Access Management knows, so the system user does not get it. Use a package identifier from Access Management's list (such as lonn)");
            }
        }

        others = rest;
        return errors;

        static int? UserIdOf(string missing)
        {
            var at = missing.LastIndexOf("user ", StringComparison.Ordinal);
            return at >= 0 && !missing.StartsWith("system user ", StringComparison.Ordinal)
                && int.TryParse(missing[(at + 5)..], System.Globalization.NumberStyles.None, System.Globalization.CultureInfo.InvariantCulture, out var id)
                    ? id
                    : null;
        }

        // As Access Management's refresh writes them.
        static string PackageUrn(string value)
            => value.StartsWith("urn:", StringComparison.OrdinalIgnoreCase) ? value.ToLowerInvariant() : $"urn:altinn:accesspackage:{value.ToLowerInvariant()}";
    }

    /// <summary>The app's test data as the Register read it (it accepted it in step 1); null without any.</summary>
    private static Altinn.Register.Localtest.TestData.TestDataFile? ParseTestData(ReadOnlyMemory<byte>? testData)
    {
        if (testData is not { Length: > 0 } bytes)
            return null;
        try
        {
            var text = System.Text.Encoding.UTF8.GetString(bytes.Span).Trim().TrimStart('\uFEFF');
            return text.Length == 0 || text == "null" ? null : Altinn.Register.Localtest.TestData.TestDataFile.Parse(text, "app");
        }
        catch (Exception ex) when (ex is JsonException or InvalidOperationException)
        {
            return null;
        }
    }

    /// <summary>Takes the app's test data out of the Register again and refreshes Access Management and the PDP without it; best effort.</summary>
    private async Task RollBackTestData(AppId appId, CancellationToken cancellationToken)
    {
        try
        {
            await RemoveTestData(appId, cancellationToken);
            await _target.RefreshAccessManagement(cancellationToken);
            await _target.RefreshAuthorization(cancellationToken);
        }
        catch (Exception ex) when (ex is not OperationCanceledException || !cancellationToken.IsCancellationRequested)
        {
            _logger.LogWarning(ex, "Provisioning {AppId}: taking its test data out of the Register again failed", appId.ToString());
        }
    }

    private async Task RemoveTestData(AppId appId, CancellationToken cancellationToken)
    {
        try
        {
            await _target.RemoveTestData(appId, cancellationToken);
        }
        finally
        {
            _options.TestDataChanged();
        }
    }

    private Task<string> GetStudioToken(CancellationToken cancellationToken) => _options.StudioToken(cancellationToken);

    /// <summary>A platform service's URI by name, for the client's service-discovery handler to resolve.</summary>
    internal static Uri Service(string service, string pathAndQuery) => new($"http://{service}{pathAndQuery}");

    private static string DialogportenSyncSummary(string body)
    {
        try
        {
            using var json = JsonDocument.Parse(body);
            var root = json.RootElement;
            return $"{root.GetProperty("subjectResources").GetInt32()} subject-resource pair(s), "
                + $"{root.GetProperty("resourcePolicyInformation").GetInt32()} resource policies, caches cleared";
        }
        catch (Exception ex) when (ex is JsonException or KeyNotFoundException or InvalidOperationException)
        {
            return PlatformHttp.Truncate(body);
        }
    }
}
