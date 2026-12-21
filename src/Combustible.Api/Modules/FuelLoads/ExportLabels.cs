namespace Combustible.Api.Modules.FuelLoads;

/// <summary>Spanish texts of the CSV exports (the web has its own copy for the screens).</summary>
public static class ExportLabels
{
    public static string Control(LoadControl control) => control switch
    {
        LoadControl.TankCapacity => "Capacidad del tanque",
        LoadControl.FuelPrice => "Precio por litro",
        LoadControl.ExpectedConsumption => "Consumo esperado",
        LoadControl.OdometerConsistency => "Odómetro coherente",
        LoadControl.ActualYield => "Litros vs km",
        LoadControl.Splitting => "Fraccionamiento",
        LoadControl.Schedule => "Horario permitido",
        LoadControl.Identity => "Identidad del conductor",
        LoadControl.Gps => "Presencia en la estación",
        LoadControl.OdometerPhoto => "Foto del odómetro",
        LoadControl.AmountCap => "Monto tope",
        LoadControl.TicketDuplicate => "Ticket no duplicado",
        LoadControl.TicketAmount => "Ticket coincide con el cargo",
        LoadControl.TicketDeadline => "Plazo de comprobación",
        _ => control.ToString(),
    };

    public static string Severity(LoadCheckSeverity severity) => severity switch
    {
        LoadCheckSeverity.Critical => "Crítica",
        LoadCheckSeverity.Medium => "Media",
        _ => "Baja",
    };

    public static string ReviewStatus(AlertReviewStatus status) => status == AlertReviewStatus.Reviewed ? "Revisada" : "Abierta";

    public static string ReviewReason(AlertReviewReason? reason) => reason switch
    {
        AlertReviewReason.ConfirmedDeviation => "Desvío confirmado",
        AlertReviewReason.Justified => "Justificada",
        AlertReviewReason.DataError => "Error de datos",
        _ => string.Empty,
    };

    public static string Authorization(LoadAuthorization authorization) =>
        authorization == LoadAuthorization.Authorized ? "Autorizada" : "No autorizada";

    public static string Evaluation(LoadCheckResult result) => result switch
    {
        LoadCheckResult.Alert => "Con alertas",
        LoadCheckResult.Passed => "Sin alertas",
        _ => "Sin evaluar",
    };
}