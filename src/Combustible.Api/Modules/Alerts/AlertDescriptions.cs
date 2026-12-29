using Combustible.Api.Modules.FuelLoads;

namespace Combustible.Api.Modules.Alerts;

/// <summary>What happened, in plain words, for the control that raised an alert.</summary>
public static class AlertDescriptions
{
    public static string Of(LoadControl control) => control switch
    {
        LoadControl.TankCapacity => "Se cargaron más litros de los que caben en el tanque.",
        LoadControl.FuelPrice => "El precio por litro supera la referencia.",
        LoadControl.ExpectedConsumption => "Los litros del día superan el consumo esperado.",
        LoadControl.OdometerConsistency => "El odómetro no avanzó respecto de la carga anterior.",
        LoadControl.ActualYield => "Los kilómetros recorridos no justifican los litros.",
        LoadControl.Splitting => "Hay otra carga del vehículo muy cercana en el tiempo.",
        LoadControl.Schedule => "La carga se hizo en horario restringido.",
        LoadControl.Identity => "La selfie no coincide con la del conductor.",
        LoadControl.Gps => "La ubicación no estaba en la estación.",
        LoadControl.OdometerPhoto => "La foto del odómetro no se tomó con la cámara.",
        LoadControl.AmountCap => "El importe supera el monto tope.",
        LoadControl.TicketDuplicate => "El ticket ya se usó en otra carga.",
        LoadControl.TicketAmount => "El monto del ticket no coincide con la carga.",
        LoadControl.TicketDeadline => "Venció el plazo para adjuntar el ticket.",
        _ => control.ToString(),
    };
}