namespace Combustible.Api.Modules.StationsAndPrices.States;

public class State
{
    public Guid Id { get; init; }

    /// <summary>INEGI two-digit state key.</summary>
    public required string CveEnt { get; init; }

    public required string Name { get; init; }
}