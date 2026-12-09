using System.Security.Claims;

namespace Combustible.Api.Common.Auth;

/// <summary>The user behind the current request, used for audit columns.</summary>
public interface ICurrentUser
{
    string Name { get; }
}

/// <summary>Reads the user from the validated token. A superadmin using the company selector is still audited as themself.</summary>
public class HttpCurrentUser(IHttpContextAccessor httpContextAccessor) : ICurrentUser
{
    public const string Anonymous = "sin-autenticar";

    public string Name
    {
        get
        {
            var user = httpContextAccessor.HttpContext?.User;
            return user?.FindFirstValue("preferred_username")
                ?? user?.FindFirstValue("email")
                ?? user?.FindFirstValue("sub")
                ?? Anonymous;
        }
    }
}