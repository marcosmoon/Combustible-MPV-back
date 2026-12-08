namespace Combustible.Api.Modules.StationsAndPrices.States;

/// <summary>An INEGI municipality; its polygon lives only in SQL Server as <c>geography</c>.</summary>
public class GeoMunicipality
{
    public Guid Id { get; init; }

    public Guid StateId { get; init; }

    /// <summary>INEGI three-digit municipality key.</summary>
    public required string CveMun { get; init; }

    public required string Name { get; init; }
}