using Combustible.Api.Common.Results;
using Combustible.Api.Data;
using Combustible.Api.Modules.ClientsAndAccess.Clients;
using Combustible.Api.Modules.FuelLoads.CaptureLoad;
using Combustible.Api.Modules.FuelLoads.ListLoads;

using Microsoft.EntityFrameworkCore;

namespace Combustible.Api.Modules.FuelLoads.TicketControls;

/// <summary>
/// Attaches the CFDI ticket to a load captured without one. The ticket fields and the re-evaluation of the ticket checks
/// (this load's amount and deadline, and the duplicate check of every load with the same UUID) commit together.
/// </summary>
public class AttachTicketService(
    AppDbContext db,
    TicketControlsEvaluator ticketControls,
    CompanySettingsService companySettings,
    FuelLoadListService loadList)
{
    public async Task<Outcome<FuelLoadResponse>> AttachAsync(Guid loadId, AttachTicketRequest request, CancellationToken cancellationToken)
    {
        await using var transaction = await db.Database.BeginTransactionAsync(cancellationToken);

        // The company query filter hides the loads of other companies, so they are a 404.
        var load = await db.Set<FuelLoad>().SingleOrDefaultAsync(l => l.Id == loadId, cancellationToken);
        if (load is null)
        {
            return Outcome<FuelLoadResponse>.NotFound($"No existe la carga '{loadId}'.");
        }

        if (!await CompanyLoadLock.TryAcquireAsync(db, load.CompanyId, cancellationToken))
        {
            return Outcome<FuelLoadResponse>.Conflict(CompanyLoadLock.BusyMessage);
        }

        // Read again under the lock: another request may have attached a ticket meanwhile.
        await db.Entry(load).ReloadAsync(cancellationToken);

        var errors = new Dictionary<string, string[]>();
        var (uuid, amount) = Validate(request, load.Amount, errors);
        if (errors.Count == 0 && load.TicketUuid is not null)
        {
            errors["ticketUuid"] = ["La carga ya tiene ticket."];
        }

        if (errors.Count > 0 || uuid is null)
        {
            return Outcome<FuelLoadResponse>.Invalid(errors);
        }

        load.TicketUuid = uuid;
        load.TicketAmount = amount;

        // An unauthorized load keeps its "Carga no autorizada." checks: it is outside every reconciliation control.
        if (load.Authorization == LoadAuthorization.Authorized)
        {
            var settings = load.Snapshot?.Settings ?? await companySettings.GetAsync(load.CompanyId, cancellationToken);
            await db.SaveChangesAsync(cancellationToken);
            await ticketControls.ReevaluateAmountAndDeadlineAsync(load, settings, cancellationToken);
            await ticketControls.ReevaluateDuplicatesAsync(uuid, cancellationToken);
        }

        await db.SaveChangesAsync(cancellationToken);
        await transaction.CommitAsync(cancellationToken);
        db.ChangeTracker.Clear();
        return Outcome<FuelLoadResponse>.Ok((await loadList.GetAsync(loadId, cancellationToken))!);
    }

    private static (string? Uuid, decimal? Amount) Validate(AttachTicketRequest request, decimal loadAmount, Dictionary<string, string[]> errors)
    {
        if (string.IsNullOrWhiteSpace(request.TicketUuid))
        {
            errors["ticketUuid"] = ["El UUID del CFDI es obligatorio."];
            return (null, null);
        }

        var found = new Dictionary<string, List<string>>();
        var result = TicketValidation.Validate(
            request.TicketUuid,
            request.TicketAmount,
            loadAmount,
            (field, message) =>
            {
                if (!found.TryGetValue(field, out var list))
                {
                    found[field] = list = [];
                }

                list.Add(message);
            });
        foreach (var (field, messages) in found)
        {
            errors[field] = [.. messages];
        }

        return result;
    }
}