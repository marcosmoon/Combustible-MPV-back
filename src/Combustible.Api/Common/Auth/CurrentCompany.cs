using System.Security.Claims;

using Combustible.Api.Data;
using Combustible.Api.Modules.ClientsAndAccess.CompanyUsers;
using Combustible.Api.Modules.Fleet.Drivers;

using Microsoft.EntityFrameworkCore;

namespace Combustible.Api.Common.Auth;

public enum CurrentCompanyStatus
{
    Resolved,
    Missing,
    Malformed,
    NotFound,

    /// <summary>The user is not a superadmin and is not linked to an activated client.</summary>
    NotLinked,
}

public sealed record CurrentCompanyResolution(CurrentCompanyStatus Status, Guid CompanyId = default)
{
    public static CurrentCompanyResolution Resolved(Guid companyId) => new(CurrentCompanyStatus.Resolved, companyId);

    public static CurrentCompanyResolution Missing() => new(CurrentCompanyStatus.Missing);

    public static CurrentCompanyResolution Malformed() => new(CurrentCompanyStatus.Malformed);

    public static CurrentCompanyResolution NotFound() => new(CurrentCompanyStatus.NotFound);

    public static CurrentCompanyResolution NotLinked() => new(CurrentCompanyStatus.NotLinked);
}

/// <summary>
/// Resolves the company of the current request. A superadmin uses the activated client in X-Company-Id;
/// a dispatcher uses the company linked to their token <c>sub</c> in CompanyUsers and a driver the one of their
/// driver record; for both the header is ignored.
/// </summary>
public class CurrentCompany(AppDbContext db, IHttpContextAccessor httpContextAccessor)
{
    public const string HeaderName = "X-Company-Id";

    private CurrentCompanyResolution? resolution;

    public async Task<CurrentCompanyResolution> ResolveAsync(CancellationToken cancellationToken)
    {
        resolution ??= await ResolveCoreAsync(cancellationToken);
        return resolution;
    }

    private async Task<CurrentCompanyResolution> ResolveCoreAsync(CancellationToken cancellationToken)
    {
        var httpContext = httpContextAccessor.HttpContext;
        var user = httpContext?.User;
        if (user is null)
        {
            return CurrentCompanyResolution.NotLinked();
        }

        if (user.IsInRole(Roles.Superadmin))
        {
            return await ResolveSelectedCompanyAsync(httpContext!.Request.Headers[HeaderName].ToString(), cancellationToken);
        }

        if (user.IsInRole(Roles.Dispatcher))
        {
            return await ResolveLinkedCompanyAsync(user.FindFirstValue("sub"), cancellationToken);
        }

        if (user.IsInRole(Roles.Driver))
        {
            return await ResolveDriverCompanyAsync(user.FindFirstValue("sub"), cancellationToken);
        }

        return CurrentCompanyResolution.NotLinked();
    }

    private async Task<CurrentCompanyResolution> ResolveDriverCompanyAsync(string? subject, CancellationToken cancellationToken)
    {
        if (string.IsNullOrWhiteSpace(subject))
        {
            return CurrentCompanyResolution.NotLinked();
        }

        // The company is not known yet, so the company filter of Driver cannot apply.
        var companyId = await db.Set<Driver>()
            .IgnoreQueryFilters()
            .Where(driver => driver.AppUserId == subject)
            .Where(driver => db.Clients.Any(client => client.Id == driver.CompanyId))
            .Select(driver => (Guid?)driver.CompanyId)
            .SingleOrDefaultAsync(cancellationToken);

        return companyId is Guid id
            ? CurrentCompanyResolution.Resolved(id)
            : CurrentCompanyResolution.NotLinked();
    }

    private async Task<CurrentCompanyResolution> ResolveSelectedCompanyAsync(string? value, CancellationToken cancellationToken)
    {
        if (string.IsNullOrWhiteSpace(value))
        {
            return CurrentCompanyResolution.Missing();
        }

        if (!Guid.TryParse(value, out var companyId))
        {
            return CurrentCompanyResolution.Malformed();
        }

        var exists = await db.Clients.AnyAsync(client => client.Id == companyId, cancellationToken);
        return exists
            ? CurrentCompanyResolution.Resolved(companyId)
            : CurrentCompanyResolution.NotFound();
    }

    private async Task<CurrentCompanyResolution> ResolveLinkedCompanyAsync(string? subject, CancellationToken cancellationToken)
    {
        if (string.IsNullOrWhiteSpace(subject))
        {
            return CurrentCompanyResolution.NotLinked();
        }

        var companyId = await db.Set<CompanyUser>()
            .Where(user => user.ExternalUserId == subject)
            .Where(user => db.Clients.Any(client => client.Id == user.CompanyId))
            .Select(user => (Guid?)user.CompanyId)
            .SingleOrDefaultAsync(cancellationToken);

        return companyId is Guid id
            ? CurrentCompanyResolution.Resolved(id)
            : CurrentCompanyResolution.NotLinked();
    }
}