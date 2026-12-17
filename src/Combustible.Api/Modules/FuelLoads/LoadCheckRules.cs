namespace Combustible.Api.Modules.FuelLoads;

public record LoadCheckResponse(
    LoadControl Control,
    LoadCheckResult Result,
    LoadCheckSeverity? Severity,
    string? Reason,
    string? Formula,
    IReadOnlyList<LoadCheckValue> Values);

public static class LoadCheckRules
{
    public static readonly IReadOnlyList<LoadControl> Controls =
        [
            LoadControl.TankCapacity,
            LoadControl.FuelPrice,
            LoadControl.ExpectedConsumption,
            LoadControl.OdometerConsistency,
            LoadControl.ActualYield,
            LoadControl.Splitting,
            LoadControl.Schedule,
        ];

    /// <summary>Overall result of a load: any alert wins, then any unevaluated control, otherwise passed.</summary>
    public static LoadCheckResult Evaluation(IEnumerable<LoadCheckResult> results)
    {
        var all = results.ToList();
        return all.Contains(LoadCheckResult.Alert) ? LoadCheckResult.Alert
            : all.Contains(LoadCheckResult.NotEvaluated) ? LoadCheckResult.NotEvaluated
            : LoadCheckResult.Passed;
    }

    public static List<LoadCheckResponse> ToResponses(IEnumerable<LoadCheck> checks) =>
        checks
            .OrderBy(c => c.Control)
            .Select(c => new LoadCheckResponse(c.Control, c.Result, c.Severity, c.Reason, c.Formula, c.Values ?? []))
            .ToList();
}