using System.Data.Common;

using Microsoft.EntityFrameworkCore;

namespace Combustible.Api.Modules.ClientsAndAccess.Corporate;

/// <summary>Active companies of the corporate cards database.</summary>
public sealed class TarjetasCorporateDirectory(CorporateDbContext db) : ICorporateDirectory
{
    public const string ConnectionStringName = "TarjetasDB";

    // Length of Clients.Name; the corporate column is wider.
    private const int MaxNameLength = 200;

    public Task<IReadOnlyList<CorporateCompany>> ListCompaniesAsync(CancellationToken cancellationToken) =>
        QueryAsync(async () =>
        {
            var customers = await (
                from customer in db.Customers.AsNoTracking()
                where customer.Active
                join nationality in db.Nationalities.AsNoTracking()
                    on customer.IdNationality equals (Guid?)nationality.Id into nationalities
                from nationality in nationalities.DefaultIfEmpty()
                select new { customer.Id, customer.Name, customer.Rfc, CountryCode = nationality == null ? null : nationality.CountryCode })
                .ToListAsync(cancellationToken);

            return (IReadOnlyList<CorporateCompany>)customers
                .Select(c => new CorporateCompany(c.Id.ToString(), Shorten(c.Name.Trim()), c.Rfc?.Trim(), c.CountryCode?.Trim()))
                .ToList();
        });

    public Task<IReadOnlyList<CorporateUser>> ListUsersAsync(string companyExternalId, CancellationToken cancellationToken) =>
        QueryAsync(async () =>
        {
            if (!Guid.TryParse(companyExternalId, out var customerId))
            {
                return [];
            }

            var users = await CompanyUsers(customerId).ToListAsync(cancellationToken);
            return (IReadOnlyList<CorporateUser>)users
                .Select(u => new CorporateUser(u.Id.ToString(), u.Name.Trim(), u.Email?.Trim()))
                .ToList();
        });

    public Task<IReadOnlyList<CorporateCard>> ListCardsAsync(string companyExternalId, CancellationToken cancellationToken) =>
        QueryAsync(async () =>
        {
            if (!Guid.TryParse(companyExternalId, out var customerId))
            {
                return [];
            }

            var rows = await (
                from assigned in db.AssignedCards.AsNoTracking()
                join card in db.Cards.AsNoTracking() on assigned.IdCard equals card.Id
                join user in CompanyUsers(customerId) on assigned.IdUser equals user.Id
                where assigned.Active && card.Active && card.IdCardUse == CorporateIds.CorporateCardUseId
                select new { UserId = user.Id, card.CardNumber })
                .ToListAsync(cancellationToken);

            return (IReadOnlyList<CorporateCard>)rows
                .Select(r => new CorporateCard(r.UserId.ToString(), r.CardNumber.Trim()))
                .ToList();
        });

    private IQueryable<CorporateUserRow> CompanyUsers(Guid customerId) =>
        db.Users.AsNoTracking().Where(u =>
            u.Active
            && u.IdCustomer == customerId
            && (u.IdRol == CorporateIds.AdministratorRoleId || u.IdRol == CorporateIds.UserRoleId));

    private static async Task<IReadOnlyList<T>> QueryAsync<T>(Func<Task<IReadOnlyList<T>>> query)
    {
        try
        {
            return await query();
        }
        // EF wraps transient SQL errors in an InvalidOperationException.
        catch (Exception ex) when (ex is DbException or InvalidOperationException { InnerException: DbException })
        {
            throw new CorporateDirectoryUnavailableException(ex);
        }
    }

    private static string Shorten(string name) => name.Length > MaxNameLength ? name[..MaxNameLength] : name;
}