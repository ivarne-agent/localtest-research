using Altinn.Register.Localtest.Persistence;
using Altinn.Register.Localtest.TestData;
using Asp.Versioning;
using Microsoft.AspNetCore.Authorization;
using Microsoft.AspNetCore.Http;
using Microsoft.AspNetCore.Mvc;

namespace Altinn.Register.Localtest.Controllers;

/// <summary>
/// The app runner's hook on the Register: <c>PUT register/api/localtest/apps/{org}/{app}</c> with the app's
/// <c>App/wwwroot/testData.json</c> as the body (or an empty body for an app without test data) registers the app
/// and rebuilds the store. The Register never fetches anything from an app. Test data with errors is refused with a
/// problem that lists every error (<c>errors</c>), and the Register keeps what it had (the owner, 2026-12-27: "Errors in
/// testData.json should make the app registration fail and the app should stop with an obvious error").
/// </summary>
[ApiController]
[ApiVersionNeutral]
[AllowAnonymous]
[Route("register/api/localtest/apps")]
public sealed class LocaltestAppsController(RegisterStoreProvider provider)
    : ControllerBase
{
    [HttpGet]
    public ActionResult<AppsResponse> Get()
        => Ok(AppsResponse.From(provider.State));

    [HttpPut("{org}/{app}")]
    public async Task<ActionResult<AppsResponse>> Put(string org, string app, CancellationToken cancellationToken)
    {
        if (!IsName(org) || !IsName(app))
        {
            return Problem(title: "org and app are required: lower-case letters, digits, dashes and underscores", statusCode: 400);
        }

        using var reader = new StreamReader(Request.Body);
        var json = await reader.ReadToEndAsync(cancellationToken);
        TestDataFile? data = null;
        if (!string.IsNullOrWhiteSpace(json) && json.Trim() != "null")
        {
            try
            {
                data = TestDataFile.Parse(json, $"app {org}/{app}");
            }
            catch (Exception e) when (e is System.Text.Json.JsonException or InvalidOperationException)
            {
                return Refused(org, app, StatusCodes.Status400BadRequest, "testData.json could not be read", [$"testData.json is not a test data file: {e.Message}"]);
            }
        }

        var result = await provider.Register(org, app, data, cancellationToken);
        return result.Errors.Count == 0
            ? Ok(AppsResponse.From(result.State))
            : Refused(org, app, StatusCodes.Status422UnprocessableEntity, "testData.json has errors", result.Errors);
    }

    [HttpDelete("{org}/{app}")]
    public async Task<ActionResult<AppsResponse>> Unregister(string org, string app, CancellationToken cancellationToken)
        => await provider.Unregister(org, app, cancellationToken) is { } state
            ? Ok(AppsResponse.From(state))
            : NotFound();

    /// <summary>Re-reads the built-in seed and rebuilds the store with the posted app data.</summary>
    [HttpPost("refresh")]
    public async Task<ActionResult<AppsResponse>> Refresh(CancellationToken cancellationToken)
    {
        var result = await provider.Refresh(cancellationToken);
        if (result.Errors.Count == 0)
        {
            return Ok(AppsResponse.From(result.State));
        }

        var problem = new ProblemDetails
        {
            Title = "The seed has errors",
            Detail = $"The edited seed has {result.Errors.Count} error(s); the register keeps the seed it had. The format and the rules: {TestDataValidator.DocsUrl}",
            Status = StatusCodes.Status422UnprocessableEntity,
        };
        problem.Extensions["errors"] = result.Errors;
        return UnprocessableEntity(problem);
    }

    /// <summary>
    /// The refusal of an app's test data: RFC 9457 problem details with <c>app</c>, <c>errors</c> (one line per error:
    /// the entry, what is wrong, what to do) and <c>docs</c>, which the front door passes on to the runners.
    /// </summary>
    private ObjectResult Refused(string org, string app, int status, string title, IReadOnlyList<string> errors)
    {
        var problem = new ProblemDetails
        {
            Title = title,
            Detail = $"The test data of {org}/{app} has {errors.Count} error(s), so the app is not registered; the register keeps its previous data. "
                + $"The format and the rules: {TestDataValidator.DocsUrl}",
            Status = status,
        };
        problem.Extensions["app"] = $"{org}/{app}";
        problem.Extensions["errors"] = errors;
        problem.Extensions["docs"] = TestDataValidator.DocsUrl;
        return new ObjectResult(problem) { StatusCode = status, ContentTypes = { "application/problem+json" } };
    }

    private static bool IsName(string? value)
        => !string.IsNullOrEmpty(value) && value.All(c => char.IsAsciiLetterOrDigit(c) || c is '-' or '_');

    public sealed record AppsResponse(string Source, IReadOnlyList<AppDto> Apps, int Users, int Parties)
    {
        public static AppsResponse From(RegistrationState state)
            => new(
                state.Apps.Count > 0 && state.Apps.All(a => a.Data is not null) ? "apps" : "seed+apps",
                [.. state.Apps.Select(a => new AppDto(a.Org, a.App, a.Status.ToString(), a.Data?.Persons.Count ?? 0, a.Data?.Orgs.Count ?? 0, a.ReceivedAt))],
                state.Users,
                state.Parties);
    }

    public sealed record AppDto(string Org, string App, string Status, int Persons, int Orgs, DateTimeOffset ReceivedAt);
}
