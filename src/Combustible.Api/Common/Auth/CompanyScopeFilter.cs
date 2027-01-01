using Microsoft.AspNetCore.Authorization;
using Microsoft.AspNetCore.Mvc.Filters;

namespace Combustible.Api.Common.Auth;

/// <summary>Resolves the request company before the action runs so the EF query filters can see it.</summary>
public sealed class CompanyScopeFilter(CurrentCompany currentCompany, CompanyScope scope) : IAsyncActionFilter
{
    public async Task OnActionExecutionAsync(ActionExecutingContext context, ActionExecutionDelegate next)
    {
        if (RequiresCompany(context))
        {
            var resolution = await currentCompany.ResolveAsync(context.HttpContext.RequestAborted);
            if (resolution.Status == CurrentCompanyStatus.Resolved)
            {
                scope.Use(resolution.CompanyId);
            }
        }

        await next();
    }

    private static bool RequiresCompany(ActionExecutingContext context) =>
        context.ActionDescriptor.EndpointMetadata
            .OfType<IAuthorizeData>()
            .Any(authorize => authorize.Policy is Policies.CompanyScoped or Policies.Driver);
}