using Combustible.Api.Data;

using Microsoft.EntityFrameworkCore;

namespace Combustible.Api.Common.Auth;

public enum CurrentCompanyStatus
{
    Resolved,
    Missing,
    Malformed,
    NotFound,
}

public sealed record CurrentCompanyResolution(CurrentCompanyStatus Status, Guid CompanyId = default)
{
    public static CurrentCompanyResolution Resolved(Guid companyId) => new(CurrentCompanyStatus.Resolved, companyId);

    public static CurrentCompanyResolution Missing() => new(CurrentCompanyStatus.Missing);

    public static CurrentCompanyResolution Malformed() => new(CurrentCompanyStatus.Malformed);

    public static CurrentCompanyResolution NotFound() => new(CurrentCompanyStatus.NotFound);
}

/// <summary>
/// Resolves the company of the current request. The dispatcher path (token <c>sub</c> in CompanyUsers)
/// is added with Keycloak authentication; until then the activated client in X-Company-Id is used.
/// </summary>
public class CurrentCompany(AppDbContext db, IHttpContextAccessor httpContextAccessor)
{
    public const string HeaderName = "X-Company-Id";

    public async Task<CurrentCompanyResolution> ResolveAsync(CancellationToken cancellationToken)
    {
        var value = httpContextAccessor.HttpContext?.Request.Headers[HeaderName].ToString();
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
}