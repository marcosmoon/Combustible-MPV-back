namespace Combustible.Api.Modules.SourceMonitoring.ExternalSources;

public class ExternalDataSource
{
    public static readonly Guid ConueeId = new("c0a0e000-0000-0000-0000-000000000001");

    public Guid Id { get; init; }

    public required string Code { get; init; }

    public required string Name { get; init; }
}