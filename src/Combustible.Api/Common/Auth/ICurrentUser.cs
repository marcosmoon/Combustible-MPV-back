namespace Combustible.Api.Common.Auth;

/// <summary>The user behind the current request, used for audit columns.</summary>
public interface ICurrentUser
{
    string Name { get; }
}

/// <summary>Placeholder until Keycloak authentication is wired in.</summary>
public class UnauthenticatedUser : ICurrentUser
{
    public string Name => "sin-autenticar";
}