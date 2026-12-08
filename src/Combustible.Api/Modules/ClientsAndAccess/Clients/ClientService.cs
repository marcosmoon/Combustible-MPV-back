using Combustible.Api.Common.Auth;
using Combustible.Api.Data;
using Combustible.Api.Modules.ClientsAndAccess.Corporate;

using Microsoft.Data.SqlClient;
using Microsoft.EntityFrameworkCore;

namespace Combustible.Api.Modules.ClientsAndAccess.Clients;

public class ClientService(
    AppDbContext db,
    ICorporateDirectory directory,
    ICurrentUser currentUser,
    TimeProvider timeProvider)
{
    public const string DuplicateMessage = "La empresa ya está activada.";
    public const string NotInDirectoryMessage = "La empresa no existe en la corporativa.";

    private const int UniqueIndexViolation = 2601;
    private const int UniqueConstraintViolation = 2627;

    public async Task<IReadOnlyList<ClientResponse>> ListAsync(CancellationToken cancellationToken) =>
        await db.Set<Client>()
            .AsNoTracking()
            .OrderBy(c => c.Name).ThenBy(c => c.Id)
            .Select(c => new ClientResponse(c.Id, c.ExternalId, c.Name, c.ActivatedAt))
            .ToListAsync(cancellationToken);

    public async Task<IReadOnlyList<AvailableCompanyResponse>> ListAvailableAsync(CancellationToken cancellationToken)
    {
        var companies = await directory.ListCompaniesAsync(cancellationToken);
        var activatedIds = (await db.Set<Client>()
                .AsNoTracking()
                .Select(c => c.ExternalId)
                .ToListAsync(cancellationToken))
            .ToHashSet(StringComparer.OrdinalIgnoreCase);

        return companies
            .Where(c => !activatedIds.Contains(c.ExternalId))
            .OrderBy(c => c.Name).ThenBy(c => c.ExternalId)
            .Select(c => new AvailableCompanyResponse(c.ExternalId, c.Name, c.Rfc))
            .ToList();
    }

    public async Task<ActivateClientOutcome> ActivateAsync(ActivateClientRequest request, CancellationToken cancellationToken)
    {
        var externalId = request.ExternalId?.Trim();
        if (string.IsNullOrEmpty(externalId))
        {
            return ActivateClientOutcome.Invalid(new Dictionary<string, string[]>
            {
                ["externalId"] = ["Selecciona una empresa de la corporativa."],
            });
        }

        var company = (await directory.ListCompaniesAsync(cancellationToken))
            .FirstOrDefault(c => string.Equals(c.ExternalId, externalId, StringComparison.OrdinalIgnoreCase));
        if (company is null)
        {
            return ActivateClientOutcome.Invalid(new Dictionary<string, string[]>
            {
                ["externalId"] = [NotInDirectoryMessage],
            });
        }

        if (await db.Set<Client>().AnyAsync(c => c.ExternalId == company.ExternalId, cancellationToken))
        {
            return ActivateClientOutcome.Conflict(DuplicateMessage);
        }

        var now = timeProvider.GetUtcNow();
        var client = new Client
        {
            Id = Guid.NewGuid(),
            ExternalId = company.ExternalId,
            Name = company.Name,
            ActivatedAt = now,
            ActivatedBy = currentUser.Name,
        };
        var settings = new ClientSettings
        {
            CompanyId = client.Id,
            PerformanceTolerancePercent = ClientSettingsDefaults.PerformanceTolerancePercent,
            PriceTolerancePercent = ClientSettingsDefaults.PriceTolerancePercent,
            DefaultKmPerDay = ClientSettingsDefaults.DefaultKmPerDay,
            CreatedAt = now,
            CreatedBy = currentUser.Name,
        };
        db.AddRange(client, settings);
        try
        {
            await db.SaveChangesAsync(cancellationToken);
        }
        catch (DbUpdateException ex) when (ex.InnerException is SqlException { Number: UniqueIndexViolation or UniqueConstraintViolation })
        {
            return ActivateClientOutcome.Conflict(DuplicateMessage);
        }

        return ActivateClientOutcome.Created(new ClientResponse(client.Id, client.ExternalId, client.Name, client.ActivatedAt));
    }
}