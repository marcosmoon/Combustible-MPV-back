using System.Globalization;
using System.Text;

using Combustible.Api.Modules.VehicleReference.FuelTypes;

namespace Combustible.Api.Modules.VehicleReference.VehicleModels;

/// <summary>Maps the CONUEE <c>tipo_combustible</c> text to the fuel types a vehicle model may use.</summary>
public static class FuelCompatibility
{
    public static IReadOnlyList<Guid> AllFuelTypeIds { get; } = [FuelType.MagnaId, FuelType.PremiumId, FuelType.DieselId];

    public static IReadOnlyList<Guid> AllowedFuelTypeIds(string? conueeFuelText)
    {
        var text = Normalize(conueeFuelText);
        if (text == "diesel")
        {
            return [FuelType.DieselId];
        }

        return text.StartsWith("gasolina", StringComparison.Ordinal) || text.StartsWith("hibrido", StringComparison.Ordinal)
            ? [FuelType.MagnaId, FuelType.PremiumId]
            : [];
    }

    private static string Normalize(string? text)
    {
        var decomposed = (text ?? string.Empty).Trim().ToLowerInvariant().Normalize(NormalizationForm.FormD);
        var builder = new StringBuilder(decomposed.Length);
        foreach (var c in decomposed.Where(c => CharUnicodeInfo.GetUnicodeCategory(c) != UnicodeCategory.NonSpacingMark))
        {
            builder.Append(c);
        }

        return builder.ToString();
    }
}