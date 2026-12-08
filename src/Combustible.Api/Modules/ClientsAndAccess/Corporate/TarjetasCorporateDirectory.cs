using System.Data.Common;

using Microsoft.EntityFrameworkCore;

namespace Combustible.Api.Modules.ClientsAndAccess.Corporate;

/// <summary>Active companies of the corporate cards database.</summary>
public sealed class TarjetasCorporateDirectory(CorporateDbContext db) : ICorporateDirectory
{
    public const string ConnectionStringName = "TarjetasDB";

    // Length of Clients.Name; the corporate column is wider.
    private const int MaxNameLength = 200;

    public async Task<IReadOnlyList<CorporateCompany>> ListCompaniesAsync(CancellationToken cancellationToken)
    {
        try
        {
            var customers = await db.Customers
                .AsNoTracking()
                .Where(c => c.Active)
                .ToListAsync(cancellationToken);

            return customers
                .Select(c => new CorporateCompany(c.Id.ToString(), Shorten(c.Name.Trim()), c.Rfc?.Trim()))
                .ToList();
        }
        // EF wraps transient SQL errors in an InvalidOperationException.
        catch (Exception ex) when (ex is DbException or InvalidOperationException { InnerException: DbException })
        {
            throw new CorporateDirectoryUnavailableException(ex);
        }
    }

    private static string Shorten(string name) => name.Length > MaxNameLength ? name[..MaxNameLength] : name;
}