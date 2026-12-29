using Combustible.Api.Modules.ClientsAndAccess.Clients;

namespace Combustible.Api.Modules.FuelLoads;

public record LoadCheckResponse(
    Guid Id,
    LoadControl Control,
    LoadCheckResult Result,
    LoadCheckSeverity? Severity,
    string? Reason,
    string? Formula,
    IReadOnlyList<LoadCheckValue> Values,
    AlertReviewStatus ReviewStatus,
    AlertReviewReason? ReviewReason,
    string? ReviewNote,
    DateTimeOffset? ReviewedAt,
    string? ReviewedBy,
    bool Reviewable);

public static class LoadCheckRules
{
    /// <summary>Evaluated before reconciliation; none of them needs the neighbours of the load.</summary>
    public static readonly IReadOnlyList<LoadControl> PreAuthorizationControls =
        [LoadControl.Identity, LoadControl.Gps, LoadControl.OdometerPhoto, LoadControl.AmountCap];

    public const string UnauthorizedReason = "Carga no autorizada.";

    public static readonly IReadOnlyList<LoadControl> ReconciliationControls =
        [
            LoadControl.TankCapacity,
            LoadControl.FuelPrice,
            LoadControl.ExpectedConsumption,
            LoadControl.OdometerConsistency,
            LoadControl.ActualYield,
            LoadControl.Splitting,
            LoadControl.Schedule,
            LoadControl.TicketDuplicate,
            LoadControl.TicketAmount,
            LoadControl.TicketDeadline,
        ];

    /// <summary>Ticket controls need no vehicle sequence: they are evaluated directly at capture and when a ticket is attached.</summary>
    public static readonly IReadOnlyList<LoadControl> TicketControls =
        [LoadControl.TicketDuplicate, LoadControl.TicketAmount, LoadControl.TicketDeadline];

    public static readonly IReadOnlyList<LoadControl> Controls = [.. PreAuthorizationControls, .. ReconciliationControls];

    /// <summary>
    /// A load is unauthorized when any pre-authorization control alerted and the company set its mode to Blocking;
    /// an informative alert only raises the alert.
    /// </summary>
    public static LoadAuthorization Authorize(
        IReadOnlyDictionary<LoadControl, ControlOutcome> outcomes,
        CompanySettings settings) =>
        outcomes.Any(o => o.Value.Result == LoadCheckResult.Alert && ModeOf(o.Key, settings) == ControlMode.Blocking)
            ? LoadAuthorization.Unauthorized
            : LoadAuthorization.Authorized;

    private static ControlMode? ModeOf(LoadControl control, CompanySettings settings) => control switch
    {
        LoadControl.Identity => settings.IdentityMode,
        LoadControl.Gps => settings.GpsMode,
        LoadControl.OdometerPhoto => settings.OdometerPhotoMode,
        LoadControl.AmountCap => settings.AmountCapMode,
        _ => null,
    };

    /// <summary>Overall result of a load: any alert wins, then any unevaluated control, otherwise passed.</summary>
    public static LoadCheckResult Evaluation(IEnumerable<LoadCheckResult> results)
    {
        var all = results.ToList();
        return all.Contains(LoadCheckResult.Alert) ? LoadCheckResult.Alert
            : all.Contains(LoadCheckResult.NotEvaluated) ? LoadCheckResult.NotEvaluated
            : LoadCheckResult.Passed;
    }

    /// <param name="checks">The checks of one load.</param>
    /// <param name="alertIds">The checks that are alerts of their own (<see cref="AlertChecks.Listed"/>): only those can be reviewed.</param>
    public static List<LoadCheckResponse> ToResponses(IEnumerable<LoadCheck> checks, IReadOnlySet<Guid> alertIds) =>
        checks
            .OrderBy(c => c.Control)
            .Select(c => new LoadCheckResponse(
                c.Id,
                c.Control,
                c.Result,
                c.Severity,
                c.Reason,
                c.Formula,
                c.Values ?? [],
                c.ReviewStatus,
                c.ReviewReason,
                c.ReviewNote,
                c.ReviewedAt,
                c.ReviewedBy,
                alertIds.Contains(c.Id)))
            .ToList();

    /// <summary>The amount cap the load was evaluated against, saved in the values of its amount cap check; <c>null</c> when that check was not evaluated.</summary>
    public static decimal? AmountCapOf(IEnumerable<LoadCheck> checks) =>
        checks
            .Where(c => c.Control == LoadControl.AmountCap)
            .SelectMany(c => c.Values ?? [])
            .Where(v => v.Name == FuelControls.AmountCapValueName)
            .Select(v => (decimal?)v.Value)
            .FirstOrDefault();
}