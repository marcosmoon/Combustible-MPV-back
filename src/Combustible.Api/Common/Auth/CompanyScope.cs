namespace Combustible.Api.Common.Auth;

/// <summary>Company resolved for the current request; drives the client data query filters.</summary>
public sealed class CompanyScope
{
    public Guid? CompanyId { get; private set; }

    public void Use(Guid companyId) => CompanyId = companyId;
}