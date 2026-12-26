#nullable enable
using System.Threading;
using System.Threading.Tasks;
using Altinn.AccessManagement.Localtest.Sync;
using Microsoft.AspNetCore.Authorization;
using Microsoft.AspNetCore.Http;
using Microsoft.AspNetCore.Mvc;

namespace Altinn.AccessManagement.Localtest.Controllers;

/// <summary>
/// The app runner's hook: after an app's test data reached the Register (<c>POST register/api/localtest/apps</c>),
/// <c>POST accessmanagement/api/localtest/refresh</c> re-imports parties and roles from the Register and reapplies
/// the seed's own roles and access packages. Idempotent. <c>200</c> with the summary; <c>409</c> with the summary and a
/// <c>detail</c> when test users, their parties or system users the Register serves are not in the import (the
/// Register import failed: production's import logs the failed batch and goes on), so the app runner's provisioning
/// fails with the reason instead of every decision for those users answering <c>NotApplicable</c>.
/// </summary>
[ApiController]
[AllowAnonymous]
[Route("accessmanagement/api/localtest")]
public sealed class LocaltestRefreshController(LocaltestRefreshService refresh) : ControllerBase
{
    [HttpPost("refresh")]
    [Produces("application/json")]
    public async Task<IActionResult> Refresh(CancellationToken cancellationToken)
    {
        var summary = await refresh.RunAsync(importFromRegister: true, cancellationToken);
        if (summary.NotImported.Count == 0)
        {
            return Ok(summary);
        }

        // The detail comes first and is short: the front door shows the first 300 characters of the answer.
        var detail = $"Not in Access Management's import of the Register, so without roles and packages: {string.Join(", ", summary.NotImported)}. "
            + "Its log has the failed import batch; a usual cause is an organisation or national identity number it already holds under another party UUID";
        return StatusCode(StatusCodes.Status409Conflict, new RefreshConflict(detail, summary));
    }

    /// <summary>The <c>409</c> answer.</summary>
    public sealed record RefreshConflict(string Detail, LocaltestRefreshService.RefreshSummary Summary);
}
