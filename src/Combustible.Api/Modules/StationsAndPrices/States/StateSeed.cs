namespace Combustible.Api.Modules.StationsAndPrices.States;

public static class StateSeed
{
    public static IReadOnlyList<State> All { get; } =
    [
        Create("01", "Aguascalientes"),
        Create("02", "Baja California"),
        Create("03", "Baja California Sur"),
        Create("04", "Campeche"),
        Create("05", "Coahuila de Zaragoza"),
        Create("06", "Colima"),
        Create("07", "Chiapas"),
        Create("08", "Chihuahua"),
        Create("09", "Ciudad de México"),
        Create("10", "Durango"),
        Create("11", "Guanajuato"),
        Create("12", "Guerrero"),
        Create("13", "Hidalgo"),
        Create("14", "Jalisco"),
        Create("15", "México"),
        Create("16", "Michoacán de Ocampo"),
        Create("17", "Morelos"),
        Create("18", "Nayarit"),
        Create("19", "Nuevo León"),
        Create("20", "Oaxaca"),
        Create("21", "Puebla"),
        Create("22", "Querétaro"),
        Create("23", "Quintana Roo"),
        Create("24", "San Luis Potosí"),
        Create("25", "Sinaloa"),
        Create("26", "Sonora"),
        Create("27", "Tabasco"),
        Create("28", "Tamaulipas"),
        Create("29", "Tlaxcala"),
        Create("30", "Veracruz de Ignacio de la Llave"),
        Create("31", "Yucatán"),
        Create("32", "Zacatecas"),
    ];

    private static State Create(string cveEnt, string name) => new()
    {
        Id = new Guid($"5a7e0000-0000-0000-0000-0000000000{cveEnt}"),
        CveEnt = cveEnt,
        Name = name,
    };
}