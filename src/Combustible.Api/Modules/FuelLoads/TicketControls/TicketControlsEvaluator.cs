using Combustible.Api.Common.Time;
using Combustible.Api.Data;
using Combustible.Api.Modules.ClientsAndAccess.Clients;

using Microsoft.EntityFrameworkCore;

namespace Combustible.Api.Modules.FuelLoads.TicketControls;

/// <summary>
/// Evaluates the ticket controls (duplicate, amount, deadline) of a load. A ticket UUID shared by several loads flags all
/// of them, so <see cref="ReevaluateDuplicatesAsync"/> rewrites the duplicate check of every authorized load with that UUID.
/// It writes <c>LoadChecks</c> rows (creating or updating them) but never saves; the caller saves in its own transaction.
/// Unauthorized loads are outside the duplicate lookup, like they are outside every reconciliation control.
/// </summary>
public class TicketControlsEvaluator(AppDbContext db, TimeProvider timeProvider)
{
    /// <summary>How many other authorized loads of the company (any vehicle) already carry <paramref name="ticketUuid"/>.</summary>
    public Task<int> CountOtherLoadsAsync(string ticketUuid, Guid loadId, CancellationToken cancellationToken) =>
        db.Set<FuelLoad>()
            .AsNoTracking()
            .CountAsync(l => l.TicketUuid == ticketUuid && l.Id != loadId && l.Authorization == LoadAuthorization.Authorized, cancellationToken);

    /// <summary>Input of the three ticket controls for <paramref name="load"/>; <paramref name="otherTicketLoads"/> comes from <see cref="CountOtherLoadsAsync"/>.</summary>
    public ControlInput InputFor(FuelLoad load, CompanySettings settings, int otherTicketLoads) => new(
        load.DriverId,
        load.VehicleId,
        LoadDate: load.LoadDate,
        Amount: load.Amount,
        TicketUuid: load.TicketUuid,
        TicketAmount: load.TicketAmount,
        OtherTicketLoads: otherTicketLoads,
        TicketAmountTolerancePercent: settings.TicketAmountTolerancePercent,
        TicketDeadlineDays: settings.TicketDeadlineDays,
        Today: MexicoTime.Today(timeProvider));

    /// <summary>Rewrites the amount and deadline checks of a load whose ticket was just attached (the duplicate check is rewritten for the whole UUID group).</summary>
    public async Task ReevaluateAmountAndDeadlineAsync(FuelLoad load, CompanySettings settings, CancellationToken cancellationToken)
    {
        var input = InputFor(load, settings, otherTicketLoads: 0);
        var existing = await ExistingChecksAsync([load.Id], cancellationToken);
        foreach (var control in new[] { LoadControl.TicketAmount, LoadControl.TicketDeadline })
        {
            Upsert(existing, load, control, FuelControls.Check(control, input));
        }
    }

    /// <summary>Rewrites the duplicate check of every authorized load that carries <paramref name="ticketUuid"/>; the loads must already be persisted.</summary>
    public async Task ReevaluateDuplicatesAsync(string ticketUuid, CancellationToken cancellationToken)
    {
        var loads = await db.Set<FuelLoad>()
            .AsNoTracking()
            .Where(l => l.TicketUuid == ticketUuid && l.Authorization == LoadAuthorization.Authorized)
            .ToListAsync(cancellationToken);
        var existing = await ExistingChecksAsync(loads.Select(l => l.Id).ToList(), cancellationToken);
        var input = new ControlInput(null, null, TicketUuid: ticketUuid, OtherTicketLoads: loads.Count - 1);
        foreach (var load in loads)
        {
            Upsert(existing, load, LoadControl.TicketDuplicate, FuelControls.CheckTicketDuplicate(input));
        }
    }

    private async Task<Dictionary<(Guid LoadId, LoadControl Control), LoadCheck>> ExistingChecksAsync(
        List<Guid> loadIds,
        CancellationToken cancellationToken) =>
        await db.Set<LoadCheck>()
            .Where(c => loadIds.Contains(c.FuelLoadId) && LoadCheckRules.TicketControls.Contains(c.Control))
            .ToDictionaryAsync(c => (c.FuelLoadId, c.Control), cancellationToken);

    private void Upsert(
        Dictionary<(Guid LoadId, LoadControl Control), LoadCheck> existing,
        FuelLoad load,
        LoadControl control,
        ControlOutcome outcome)
    {
        if (!existing.TryGetValue((load.Id, control), out var check))
        {
            db.Add(new LoadCheck
            {
                Id = Guid.NewGuid(),
                CompanyId = load.CompanyId,
                FuelLoadId = load.Id,
                Control = control,
                Result = outcome.Result,
                Severity = outcome.Severity,
                Reason = outcome.Reason,
                Formula = outcome.Formula,
                Values = outcome.Values,
                CreatedAt = timeProvider.GetUtcNow(),
            });
            return;
        }

        check.Result = outcome.Result;
        check.Severity = outcome.Severity;
        check.Reason = outcome.Reason;
        check.Formula = outcome.Formula;
        check.Values = outcome.Values;
    }
}