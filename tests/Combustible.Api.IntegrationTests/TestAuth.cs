using System.Security.Claims;
using System.Text.Encodings.Web;

using Combustible.Api.Modules.ClientsAndAccess.CompanyUsers;

using Microsoft.AspNetCore.Authentication;
using Microsoft.Extensions.Logging;
using Microsoft.Extensions.Options;

namespace Combustible.Api.IntegrationTests;

/// <summary>Signs the request in from test headers instead of a Keycloak token. No headers → anonymous.</summary>
public sealed class TestAuthHandler(
    IOptionsMonitor<AuthenticationSchemeOptions> options,
    ILoggerFactory logger,
    UrlEncoder encoder) : AuthenticationHandler<AuthenticationSchemeOptions>(options, logger, encoder)
{
    public const string SchemeName = "Test";
    public const string RolesHeader = "X-Test-Roles";
    public const string SubjectHeader = "X-Test-Sub";

    protected override Task<AuthenticateResult> HandleAuthenticateAsync()
    {
        if (!Request.Headers.TryGetValue(RolesHeader, out var roles))
        {
            return Task.FromResult(AuthenticateResult.NoResult());
        }

        var subject = Request.Headers[SubjectHeader].ToString();
        var claims = new List<Claim> { new("sub", subject), new("preferred_username", subject) };
        claims.AddRange(roles.ToString()
            .Split(',', StringSplitOptions.RemoveEmptyEntries | StringSplitOptions.TrimEntries)
            .Select(role => new Claim(ClaimTypes.Role, role)));
        var identity = new ClaimsIdentity(claims, SchemeName, "preferred_username", ClaimTypes.Role);
        return Task.FromResult(AuthenticateResult.Success(new AuthenticationTicket(new ClaimsPrincipal(identity), SchemeName)));
    }
}

public sealed class FakeIdentityProviderAdmin : IIdentityProviderAdmin
{
    private readonly object gate = new();

    public List<NewIdentityUser> Created { get; } = [];

    public List<string> Disabled { get; } = [];

    public List<NewIdentityUser> CreatedDrivers { get; } = [];

    public List<string> Deleted { get; } = [];

    public HashSet<string> TakenEmails { get; } = new(StringComparer.OrdinalIgnoreCase);

    public bool Unavailable { get; set; }

    public Task<IdentityUserCreation> CreateDispatcherAsync(NewIdentityUser user, CancellationToken cancellationToken)
    {
        lock (gate)
        {
            if (Unavailable)
            {
                throw new IdentityProviderUnavailableException("Keycloak caído (prueba).");
            }

            if (!TakenEmails.Add(user.Email))
            {
                return Task.FromResult(IdentityUserCreation.EmailTaken());
            }

            Created.Add(user);
            return Task.FromResult(IdentityUserCreation.Created($"kc-{user.Email}"));
        }
    }

    public Task<IdentityUserCreation> CreateDriverAsync(NewIdentityUser user, CancellationToken cancellationToken)
    {
        lock (gate)
        {
            if (Unavailable)
            {
                throw new IdentityProviderUnavailableException("Keycloak caído (prueba).");
            }

            if (!TakenEmails.Add(user.Email))
            {
                return Task.FromResult(IdentityUserCreation.EmailTaken());
            }

            CreatedDrivers.Add(user);
            return Task.FromResult(IdentityUserCreation.Created($"kc-{user.Email}"));
        }
    }

    public Task DeleteUserAsync(string externalUserId, CancellationToken cancellationToken)
    {
        lock (gate)
        {
            if (Unavailable)
            {
                throw new IdentityProviderUnavailableException("Keycloak caído (prueba).");
            }

            Deleted.Add(externalUserId);
            TakenEmails.Remove(externalUserId.StartsWith("kc-", StringComparison.Ordinal) ? externalUserId[3..] : externalUserId);
            return Task.CompletedTask;
        }
    }

    public Task DisableUserAsync(string externalUserId, CancellationToken cancellationToken)
    {
        lock (gate)
        {
            if (Unavailable)
            {
                throw new IdentityProviderUnavailableException("Keycloak caído (prueba).");
            }

            Disabled.Add(externalUserId);
            return Task.CompletedTask;
        }
    }

    public void Reset()
    {
        lock (gate)
        {
            Created.Clear();
            Disabled.Clear();
            CreatedDrivers.Clear();
            Deleted.Clear();
            TakenEmails.Clear();
            Unavailable = false;
        }
    }
}