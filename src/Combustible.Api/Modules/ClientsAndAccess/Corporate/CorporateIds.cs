namespace Combustible.Api.Modules.ClientsAndAccess.Corporate;

/// <summary>Fixed identifiers of the corporate cards database (Roles and CatCardUses rows).</summary>
public static class CorporateIds
{
    public static readonly Guid AdministratorRoleId = Guid.Parse("A7C1420F-C98F-41FB-9F4F-D2246427DAA0");

    public static readonly Guid UserRoleId = Guid.Parse("ADE2EFE1-6874-467A-81A2-EB27DAB1CA9A");

    public static readonly Guid CorporateCardUseId = Guid.Parse("FF6C9A04-AEB6-4F4E-BF03-9E81139F29FD");
}