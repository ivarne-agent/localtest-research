#nullable enable
using System;
using System.Collections.Generic;
using System.Linq;
using System.Net.Http;
using System.Net.Http.Json;
using System.Text.Json.Serialization;
using System.Threading;
using System.Threading.Tasks;
using Altinn.AccessMgmt.Core.HostedServices;
using Altinn.AccessMgmt.Core.HostedServices.Contracts;
using Altinn.Authorization.Host.Lease;
using Altinn.AccessMgmt.Core.Services.Contracts;
using Altinn.AccessMgmt.PersistenceEF.Audit;
using Altinn.AccessMgmt.PersistenceEF.Extensions;
using Altinn.AccessMgmt.PersistenceEF.Constants;
using Altinn.AccessMgmt.PersistenceEF.Contexts;
using Altinn.AccessMgmt.PersistenceEF.Models;
using Microsoft.EntityFrameworkCore;
using Microsoft.Extensions.DependencyInjection;
using Microsoft.Extensions.Logging;
using Microsoft.Extensions.Options;

namespace Altinn.AccessManagement.Localtest.Sync;

/// <summary>
/// The push side of the app runner contract for Access Management: <c>POST accessmanagement/api/localtest/refresh</c>
/// (and the same at start). It reruns production's Register import from version 0 (the vendored Register's streams
/// are a snapshot, so a full re-poll is the correct refresh), then writes what the streams cannot carry from the
/// same seed: roles on the user's own party, Altinn 2 role codes and access packages, read from the Register's
/// <c>test-users</c> endpoint, and the standard system users' access packages, read from its <c>system-users</c>
/// endpoint. Finally it prunes role and package assignments to test users that the seed no longer grants, and packages
/// the seed no longer gives a system user. Everything is written with Access Management's own services under the
/// Register import system audit.
/// </summary>
/// <remarks>
/// A standard system user's packages are stored as production stores what Authentication delegates to one (its
/// <c>internal/connections</c> and <c>internal/connections/accesspackages</c> calls, <c>ConnectionService.AddRightholder</c>
/// and <c>AddPackage</c>): a <c>rettighetshaver</c> assignment from the owning organisation to the system user's entity
/// (imported from the Register's system-user party, type <c>SystemUser</c>, variant <c>StandardSystem</c>) with the
/// packages on it. <see cref="ImportAssignmentPackages"/> writes that shape; the PIP's <c>roles-and-accesspackages</c>
/// returns them to the PDP for <c>urn:altinn:systemuser:uuid</c>.
/// </remarks>
public sealed class LocaltestRefreshService(
    IServiceProvider services,
    IHttpClientFactory httpClientFactory,
    IOptions<LocaltestAccessManagementOptions> options,
    ILogger<LocaltestRefreshService> logger)
{
    private static readonly string[] StructuralRoleCodes = ["privatperson", "selvregistrert", "hovedenhet", "rettighetshaver"];

    /// <summary>
    /// One refresh at a time in the process: two app runners refreshing together would run the import, the resource
    /// sync and the prune in parallel, and the localtest leases (no-ops) do not serialise them as production's do.
    /// </summary>
    private static readonly SemaphoreSlim Gate = new(1, 1);

    public static async Task RunAtStartup(IServiceProvider services)
    {
        using var scope = services.CreateScope();
        await scope.ServiceProvider.GetRequiredService<LocaltestRefreshService>().RunAsync(importFromRegister: false, CancellationToken.None);
    }

    public async Task<RefreshSummary> RunAsync(bool importFromRegister, CancellationToken cancellationToken)
    {
        await Gate.WaitAsync(cancellationToken);
        try
        {
            return await RunExclusiveAsync(importFromRegister, cancellationToken);
        }
        finally
        {
            Gate.Release();
        }
    }

    private async Task<RefreshSummary> RunExclusiveAsync(bool importFromRegister, CancellationToken cancellationToken)
    {
        if (importFromRegister)
        {
            using var importScope = services.CreateScope();
            await importScope.ServiceProvider.GetRequiredService<RegisterHostedService>().EnsureDbIsIngestWithRegisterData(cancellationToken);
        }

        // Production's resource sync (service owners as providers, app resources, their role and package subjects)
        // against the Resource Registry stand-in. A no-op lease: the stand-in's stream is a snapshot, re-applied each run.
        using (var resourceScope = services.CreateScope())
        {
            var resourceSync = resourceScope.ServiceProvider.GetRequiredService<IResourceSyncService>();
            await resourceSync.SyncResourceOwners(cancellationToken);
            await using var lease = await resourceScope.ServiceProvider.GetRequiredService<ILeaseService>().TryAcquireNonBlocking("localtest_resource_sync", cancellationToken);
            await resourceSync.SyncResources(lease!, cancellationToken);
        }

        var register = options.Value.RegisterEndpoint.TrimEnd('/');
        var http = httpClientFactory.CreateClient();
        var users = await http.GetFromJsonAsync<List<TestUser>>(register + "/localtest/test-users", cancellationToken) ?? [];
        var systemUsers = await http.GetFromJsonAsync<List<TestSystemUser>>(register + "/localtest/system-users", cancellationToken) ?? [];

        var audit = new AuditValues(SystemEntityConstants.RegisterImportSystem);
        using var scope = services.CreateEFScope(audit);
        var db = scope.ServiceProvider.GetRequiredService<AppDbContext>();
        var assignments = scope.ServiceProvider.GetRequiredService<IAssignmentService>();

        var entityIds = (await db.Entities.AsNoTracking().Select(e => e.Id).ToListAsync(cancellationToken)).ToHashSet();
        var expectedRoles = new HashSet<(Guid From, Guid To, Guid Role)>();
        var expectedPackages = new Dictionary<(Guid From, Guid To), HashSet<string>>();
        var summary = new RefreshSummary();

        foreach (var user in users)
        {
            if (!entityIds.Contains(user.PartyUuid))
            {
                logger.LogWarning("Localtest refresh: user {UserId} (party {Party}) is not in the register import, skipped", user.UserId, user.PartyUuid);
                summary.NotImported.Add($"user {user.UserId}");
                continue;
            }

            foreach (var party in user.Parties ?? [])
            {
                if (!entityIds.Contains(party.PartyUuid))
                {
                    logger.LogWarning("Localtest refresh: party {Party} of user {UserId} is not in the register import, skipped", party.PartyUuid, user.UserId);
                    summary.NotImported.Add($"party {party.PartyUuid} of user {user.UserId}");
                    continue;
                }

                foreach (var code in party.RoleCodes ?? [])
                {
                    if (!RoleConstants.TryGetByCode(code.ToLowerInvariant(), out var role))
                    {
                        summary.UnknownRoleCodes.Add(code);
                        continue;
                    }

                    if (expectedRoles.Add((party.PartyUuid, user.PartyUuid, role.Id)))
                    {
                        await assignments.GetOrCreateAssignment(party.PartyUuid, user.PartyUuid, role.Id, cancellationToken: cancellationToken);
                        summary.RoleAssignments++;
                    }
                }

                await ImportPackages(party.PartyUuid, user.PartyUuid, party.AccessPackages);
            }
        }

        // Standard system users: the packages they hold for their own organisation, from the organisation to the system user.
        foreach (var systemUser in systemUsers)
        {
            if (!entityIds.Contains(systemUser.Id) || !entityIds.Contains(systemUser.OwnerPartyUuid))
            {
                logger.LogWarning("Localtest refresh: system user {SystemUser} (owner {Owner}) is not in the register import, skipped", systemUser.Id, systemUser.OwnerPartyUuid);
                summary.NotImported.Add($"system user {systemUser.Id}");
                continue;
            }

            await ImportPackages(systemUser.OwnerPartyUuid, systemUser.Id, systemUser.AccessPackages);
        }

        async Task ImportPackages(Guid from, Guid to, List<string>? packages)
        {
            var urns = (packages ?? []).Select(PackageUrn).Distinct().ToList();
            if (urns.Count > 0)
            {
                var known = await db.Packages.AsNoTracking().Where(p => urns.Contains(p.Urn)).Select(p => p.Urn).ToListAsync(cancellationToken);
                summary.UnknownPackages.AddRange(urns.Except(known, StringComparer.OrdinalIgnoreCase));
                summary.PackageAssignments += await ImportAssignmentPackages(db, from, to, known, audit, cancellationToken);

                expectedPackages[(from, to)] = urns.ToHashSet(StringComparer.OrdinalIgnoreCase);
            }
        }

        // Prune: role assignments to test users (entities with a user id) that neither the seed nor the structural
        // sync roles account for, and imported packages the seed no longer lists, for test users and system users (only
        // the packages: a system user's rightholder assignment is what production gives it). Access Management's own runtime
        // assignments stay: the rightholder carrying imported packages (pruned per package below) and the
        // app-controlled rightholder every instance delegation hangs on.
        var structural = StructuralRoleCodes.Select(c => RoleConstants.TryGetByCode(c, out var r) ? r.Id : Guid.Empty).Where(id => id != Guid.Empty).ToHashSet();
        structural.Add(RoleConstants.Rightholder.Id);
        structural.Add(RoleConstants.AppControlledRightholder.Id);
        var testUserIds = users.Select(u => u.PartyUuid).ToHashSet();
        var candidates = await db.Assignments.AsNoTracking()
            .Where(a => testUserIds.Contains(a.ToId) && !structural.Contains(a.RoleId))
            .Select(a => new { a.Id, a.FromId, a.ToId, a.RoleId })
            .ToListAsync(cancellationToken);
        foreach (var stale in candidates.Where(a => !expectedRoles.Contains((a.FromId, a.ToId, a.RoleId))))
        {
            if (await assignments.DeleteAssignment(stale.Id, cascade: true, audit, cancellationToken) is not null)
            {
                // DeleteAssignment refuses roles that are not assignable (CCR roles such as daglig-leder). Production
                // removes those only in the Register's role sync, as rows (RoleSyncService.RemoveAssignments); the
                // seed's codes stand in for that import here, so the prune removes them the same way.
                var row = await db.Assignments.AsTracking().SingleOrDefaultAsync(a => a.Id == stale.Id, cancellationToken);
                if (row is null)
                {
                    continue;
                }

                db.Assignments.Remove(row);
                await db.SaveChangesAsync(audit, cancellationToken);
            }

            summary.PrunedRoleAssignments++;
        }

        var rightholder = RoleConstants.Rightholder.Id;
        var systemUserType = EntityTypeConstants.SystemUser.Id;
        var systemUserIds = await db.Entities.AsNoTracking().Where(e => e.TypeId == systemUserType).Select(e => e.Id).ToListAsync(cancellationToken);
        var packageHolderIds = testUserIds.Concat(systemUserIds).ToHashSet();
        var packageRows = await db.AssignmentPackages.AsNoTracking()
            .Where(ap => ap.Assignment!.RoleId == rightholder && packageHolderIds.Contains(ap.Assignment.ToId))
            .Select(ap => new { ap.Assignment!.FromId, ap.Assignment.ToId, ap.Package!.Urn })
            .ToListAsync(cancellationToken);
        foreach (var group in packageRows.GroupBy(p => (p.FromId, p.ToId)))
        {
            expectedPackages.TryGetValue(group.Key, out var keep);
            var stale = group.Select(p => p.Urn).Where(u => keep is null || !keep.Contains(u)).ToList();
            if (stale.Count > 0)
            {
                summary.PrunedPackageAssignments += await RevokeAssignmentPackages(db, assignments, group.Key.FromId, group.Key.ToId, stale, audit, cancellationToken);
            }
        }

        logger.LogInformation("Localtest refresh: {Users} users, {SystemUsers} system users, {Roles} role assignments, {Packages} package assignments, pruned {PrunedRoles} roles and {PrunedPackages} packages; unknown role codes: {UnknownRoles}; unknown packages: {UnknownPackages}",
            users.Count, systemUsers.Count, summary.RoleAssignments, summary.PackageAssignments, summary.PrunedRoleAssignments, summary.PrunedPackageAssignments, string.Join(",", summary.UnknownRoleCodes.Distinct()), string.Join(",", summary.UnknownPackages.Distinct()));
        summary.Users = users.Count;
        summary.SystemUsers = systemUsers.Count;
        return summary;
    }

    /// <summary>
    /// Puts the packages on the <c>rettighetshaver</c> assignment from <paramref name="fromId"/> to <paramref name="toId"/>,
    /// creating the assignment when it is missing; packages already there are left alone. What
    /// <c>IAssignmentService.ImportAssignmentPackages</c> did before altinn-auth#5023 removed it as unused.
    /// </summary>
    /// <returns>The number of packages the assignment holds of those asked for.</returns>
    private static async Task<int> ImportAssignmentPackages(AppDbContext db, Guid fromId, Guid toId, List<string> packageUrns, AuditValues audit, CancellationToken cancellationToken)
    {
        var packageIds = await db.Packages.AsNoTracking().Where(p => packageUrns.Contains(p.Urn)).Select(p => p.Id).ToListAsync(cancellationToken);
        var assignment = await db.Assignments.AsNoTracking()
            .FirstOrDefaultAsync(a => a.FromId == fromId && a.ToId == toId && a.RoleId == RoleConstants.Rightholder.Id, cancellationToken);
        if (assignment is null)
        {
            assignment = new Assignment { FromId = fromId, ToId = toId, RoleId = RoleConstants.Rightholder.Id, Audit_ValidFrom = audit.ValidFrom };
            await db.Assignments.AddAsync(assignment, cancellationToken);
            await db.SaveChangesAsync(audit, cancellationToken);
        }

        var existing = await db.AssignmentPackages.AsNoTracking()
            .Where(ap => ap.AssignmentId == assignment.Id && packageIds.Contains(ap.PackageId))
            .Select(ap => ap.PackageId)
            .ToListAsync(cancellationToken);
        var missing = packageIds.Except(existing).ToList();
        foreach (var packageId in missing)
        {
            await db.AssignmentPackages.AddAsync(new AssignmentPackage { AssignmentId = assignment.Id, PackageId = packageId, Audit_ValidFrom = audit.ValidFrom }, cancellationToken);
        }

        if (missing.Count > 0)
        {
            await db.SaveChangesAsync(audit, cancellationToken);
        }

        return packageIds.Count;
    }

    /// <summary>
    /// Removes the packages from the <c>rettighetshaver</c> assignment from <paramref name="fromId"/> to
    /// <paramref name="toId"/>, then the assignment itself when nothing else hangs on it (Access Management's own
    /// <c>DeleteAssignment</c> without cascade refuses otherwise). What
    /// <c>IAssignmentService.RevokeImportedAssignmentPackages(..., onlyRemoveA2Packages: false)</c> did before
    /// altinn-auth#5023 removed it as unused.
    /// </summary>
    /// <returns>The number of rows the package removal saved.</returns>
    private static async Task<int> RevokeAssignmentPackages(AppDbContext db, IAssignmentService assignments, Guid fromId, Guid toId, List<string> packageUrns, AuditValues audit, CancellationToken cancellationToken)
    {
        var packageIds = await db.Packages.AsNoTracking().Where(p => packageUrns.Contains(p.Urn)).Select(p => p.Id).ToListAsync(cancellationToken);
        var assignment = await db.Assignments.AsNoTracking()
            .FirstOrDefaultAsync(a => a.FromId == fromId && a.ToId == toId && a.RoleId == RoleConstants.Rightholder.Id, cancellationToken);
        if (assignment is null)
        {
            return 0;
        }

        var rows = await db.AssignmentPackages.AsTracking()
            .Where(ap => ap.AssignmentId == assignment.Id && packageIds.Contains(ap.PackageId))
            .ToListAsync(cancellationToken);
        var removed = 0;
        if (rows.Count > 0)
        {
            db.AssignmentPackages.RemoveRange(rows);
            removed = await db.SaveChangesAsync(audit, cancellationToken);
        }

        // A problem here means the assignment still carries other packages, resources or delegations: it stays.
        await assignments.DeleteAssignment(assignment.Id, cascade: false, audit, cancellationToken);
        return removed;
    }

    private static string PackageUrn(string value)
        => value.StartsWith("urn:", StringComparison.OrdinalIgnoreCase) ? value.ToLowerInvariant() : $"urn:altinn:accesspackage:{value.ToLowerInvariant()}";

    public sealed class RefreshSummary
    {
        public int Users { get; set; }

        public int SystemUsers { get; set; }

        public int RoleAssignments { get; set; }

        public int PackageAssignments { get; set; }

        public int PrunedRoleAssignments { get; set; }

        public int PrunedPackageAssignments { get; set; }

        public List<string> UnknownRoleCodes { get; } = [];

        public List<string> UnknownPackages { get; } = [];

        /// <summary>
        /// The test users, their parties and the system users the Register serves but Access Management's import does
        /// not hold, so none of their roles or packages were written. Empty unless the import failed: production's
        /// import logs a failed batch and goes on, so this is where the failure becomes visible to the app runner.
        /// </summary>
        public List<string> NotImported { get; } = [];
    }

    /// <summary>The part of the Register's <c>test-users</c> payload this refresh reads.</summary>
    public sealed class TestUser
    {
        [JsonPropertyName("userId")]
        public int UserId { get; set; }

        [JsonPropertyName("partyUuid")]
        public Guid PartyUuid { get; set; }

        [JsonPropertyName("parties")]
        public List<TestUserParty>? Parties { get; set; }
    }

    /// <summary>The part of the Register's <c>system-users</c> payload this refresh reads.</summary>
    public sealed class TestSystemUser
    {
        [JsonPropertyName("id")]
        public Guid Id { get; set; }

        [JsonPropertyName("ownerPartyUuid")]
        public Guid OwnerPartyUuid { get; set; }

        [JsonPropertyName("accessPackages")]
        public List<string>? AccessPackages { get; set; }
    }

    public sealed class TestUserParty
    {
        [JsonPropertyName("partyUuid")]
        public Guid PartyUuid { get; set; }

        [JsonPropertyName("roleCodes")]
        public List<string>? RoleCodes { get; set; }

        [JsonPropertyName("accessPackages")]
        public List<string>? AccessPackages { get; set; }
    }
}
