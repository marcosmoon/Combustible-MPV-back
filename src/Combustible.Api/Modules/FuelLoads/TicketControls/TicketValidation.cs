using System.Globalization;

namespace Combustible.Api.Modules.FuelLoads.TicketControls;

/// <summary>Validation and normalization of the CFDI ticket data shared by the capture and by attaching a ticket later.</summary>
public static class TicketValidation
{
    private const decimal MaxTicketAmount = 99_999_999.99m;

    /// <summary>
    /// The CFDI amount only counts with a UUID; without an amount it defaults to the load amount. A blank UUID means
    /// "no ticket". Errors go to <paramref name="addError"/> by field; the UUID comes back upper case.
    /// </summary>
    public static (string? Uuid, decimal? Amount) Validate(
        string? ticketUuid,
        decimal? ticketAmount,
        decimal? loadAmount,
        Action<string, string> addError)
    {
        var text = ticketUuid?.Trim() ?? string.Empty;
        if (text.Length == 0)
        {
            return (null, null);
        }

        if (!Guid.TryParse(text, out var uuid))
        {
            addError("ticketUuid", "El UUID del CFDI no tiene un formato válido.");
            return (null, null);
        }

        var normalized = uuid.ToString("D").ToUpperInvariant();
        if (ticketAmount is not { } rawAmount)
        {
            return (normalized, loadAmount);
        }

        var amount = Math.Round(rawAmount, 2, MidpointRounding.AwayFromZero);
        if (amount <= 0)
        {
            addError("ticketAmount", "El monto del CFDI debe ser mayor que cero.");
        }
        else if (amount > MaxTicketAmount)
        {
            addError("ticketAmount", $"El monto del CFDI no puede exceder {MaxTicketAmount.ToString("N2", CultureInfo.InvariantCulture)}.");
        }

        return (normalized, amount);
    }
}