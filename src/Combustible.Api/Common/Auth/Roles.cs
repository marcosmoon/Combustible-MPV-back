namespace Combustible.Api.Common.Auth;

/// <summary>Client roles of <c>combustible-api</c> in Keycloak.</summary>
public static class Roles
{
    public const string Superadmin = "fuel-superadmin";
    public const string Dispatcher = "fuel-dispatcher";
    public const string Driver = "fuel-driver";
}

public static class Policies
{
    /// <summary>Internal staff: clients, catalogs and external sources.</summary>
    public const string Superadmin = nameof(Superadmin);

    /// <summary>A dispatcher linked to a company, or a superadmin with a selected company.</summary>
    public const string CompanyScoped = nameof(CompanyScoped);

    /// <summary>A driver of a company using the mobile app: only their own data.</summary>
    public const string Driver = nameof(Driver);
}