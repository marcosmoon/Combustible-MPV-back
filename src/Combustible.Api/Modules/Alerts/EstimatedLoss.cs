using Combustible.Api.Modules.FuelLoads;

namespace Combustible.Api.Modules.Alerts;

/// <summary>Estimated loss in pesos: liters above what was expected and price above the limit, apart and added.</summary>
public record EstimatedLoss(decimal ExcessLitersAmount, decimal OverpriceAmount)
{
    public decimal Total => ExcessLitersAmount + OverpriceAmount;
}

/// <summary>What one load adds to the estimated loss, already rounded to cents.</summary>
public record LoadLoss(Guid LoadId, decimal ExcessLiters, decimal ExcessLitersAmount, decimal OverpriceAmount)
{
    public decimal Total => ExcessLitersAmount + OverpriceAmount;
}

/// <summary>One alert that may count as loss, with the load it belongs to.</summary>
public record LossRow(
    LoadControl Control,
    IReadOnlyList<LoadCheckValue>? Values,
    Guid LoadId,
    Guid? VehicleId,
    DateOnly LoadDate,
    TimeOnly LoadTime,
    decimal Liters,
    decimal PricePerLiter);

/// <summary>
/// Rule D4. Per authorized load with a tank, price or expected-consumption alert that was not closed as justified or data
/// error: excess liters = the larger of (liters − tank) and (liters of the day − limit of the day), times the price paid;
/// overprice = (price − limit) × liters. The consumption alert covers the whole vehicle-day, so it counts once per day, and
/// the liters already counted over the tank on other loads of that day are taken out of it.
/// </summary>
public static class EstimatedLossCalculator
{
    public static EstimatedLoss Compute(IEnumerable<LossRow> rows)
    {
        var loads = ByLoad(rows);
        return new EstimatedLoss(loads.Sum(l => l.ExcessLitersAmount), loads.Sum(l => l.OverpriceAmount));
    }

    /// <summary>The same rule load by load, leaving out the loads that add nothing.</summary>
    public static IReadOnlyList<LoadLoss> ByLoad(IEnumerable<LossRow> rows)
    {
        var excessLiters = new Dictionary<Guid, (decimal Liters, decimal Price)>();
        var overprice = new Dictionary<Guid, decimal>();
        var rowList = rows.ToList();

        foreach (var row in rowList.Where(r => r.Control == LoadControl.TankCapacity))
        {
            if (Value(row, FuelControls.LitersName) is { } liters && Value(row, FuelControls.TankName) is { } tank && liters > tank)
            {
                Keep(excessLiters, row, liters - tank);
            }
        }

        var days = rowList.Where(r => r.Control == LoadControl.ExpectedConsumption).GroupBy(r => (r.VehicleId, r.LoadDate));
        foreach (var day in days)
        {
            var last = day.OrderByDescending(r => r.LoadTime).First();
            if (Value(last, FuelControls.DayLitersName) is { } dayLiters && Value(last, FuelControls.LimitName) is { } limit && dayLiters > limit)
            {
                var countedOnOtherLoads = rowList
                    .Where(r => r.VehicleId == last.VehicleId && r.LoadDate == last.LoadDate && r.LoadId != last.LoadId)
                    .Select(r => r.LoadId)
                    .Distinct()
                    .Sum(loadId => excessLiters.GetValueOrDefault(loadId).Liters);
                var remaining = dayLiters - limit - countedOnOtherLoads;
                if (remaining > 0)
                {
                    Keep(excessLiters, last, remaining);
                }
            }
        }

        foreach (var row in rowList.Where(r => r.Control == LoadControl.FuelPrice))
        {
            if (Value(row, FuelControls.TicketPriceName) is { } price && Value(row, FuelControls.LimitName) is { } limit && price > limit)
            {
                overprice[row.LoadId] = (price - limit) * row.Liters;
            }
        }

        return excessLiters.Keys.Union(overprice.Keys)
            .Select(loadId =>
            {
                var excess = excessLiters.GetValueOrDefault(loadId);
                return new LoadLoss(loadId, excess.Liters, Cents(excess.Liters * excess.Price), Cents(overprice.GetValueOrDefault(loadId)));
            })
            .ToList();
    }

    private static decimal Cents(decimal amount) => Math.Round(amount, 2, MidpointRounding.AwayFromZero);

    private static void Keep(Dictionary<Guid, (decimal Liters, decimal Price)> excess, LossRow row, decimal liters)
    {
        if (!excess.TryGetValue(row.LoadId, out var current) || liters > current.Liters)
        {
            excess[row.LoadId] = (liters, row.PricePerLiter);
        }
    }

    private static decimal? Value(LossRow row, string name) => row.Values?.FirstOrDefault(v => v.Name == name)?.Value;
}