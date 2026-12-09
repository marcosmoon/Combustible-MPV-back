using Microsoft.AspNetCore.Mvc;

namespace Combustible.Api.Common.Auth;

/// <summary>Base of controllers with client data: resolves the request company or answers with the matching problem.</summary>
public abstract class CompanyScopedControllerBase(CurrentCompany currentCompany, string resourceDescription) : ControllerBase
{
    protected async Task<(Guid CompanyId, ObjectResult? Problem)> ResolveCompanyAsync(CancellationToken cancellationToken)
    {
        var resolution = await currentCompany.ResolveAsync(cancellationToken);
        if (resolution.Status == CurrentCompanyStatus.Resolved)
        {
            return (resolution.CompanyId, null);
        }

        var problem = resolution.Status switch
        {
            CurrentCompanyStatus.Missing => Problem(
                statusCode: StatusCodes.Status403Forbidden,
                title: "Empresa no seleccionada",
                detail: $"Selecciona una empresa para administrar {resourceDescription}."),
            CurrentCompanyStatus.Malformed => Problem(
                statusCode: StatusCodes.Status400BadRequest,
                title: "Empresa inválida",
                detail: $"El encabezado {CurrentCompany.HeaderName} no es un identificador válido."),
            CurrentCompanyStatus.NotFound => Problem(
                statusCode: StatusCodes.Status404NotFound,
                title: "Cliente no encontrado",
                detail: "La empresa seleccionada no está activada."),
            CurrentCompanyStatus.NotLinked => Problem(
                statusCode: StatusCodes.Status403Forbidden,
                title: "Usuario sin empresa",
                detail: "Tu usuario no está ligado a una empresa activada."),
            _ => throw new InvalidOperationException("Unknown company resolution."),
        };
        return (default, problem);
    }
}