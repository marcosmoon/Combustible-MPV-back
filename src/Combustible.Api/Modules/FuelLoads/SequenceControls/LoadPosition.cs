namespace Combustible.Api.Modules.FuelLoads.SequenceControls;

/// <summary>
/// Where a load sits in the sequence of its vehicle: date, time, creation instant and id, in that order.
/// A removed or moved load keeps its position so the loads it influenced can still be found.
/// </summary>
public readonly record struct LoadPosition(DateOnly Date, TimeOnly Time, DateTimeOffset CreatedAt, Guid Id);