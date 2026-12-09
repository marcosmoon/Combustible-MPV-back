using Combustible.Api.Common.Auth;
using Combustible.Api.Modules.ClientsAndAccess.Clients;

using Microsoft.AspNetCore.Authorization;
using Microsoft.AspNetCore.Mvc;

namespace Combustible.Api.Modules.ClientsAndAccess.MySettings;

[ApiController]
[Route("api/my/settings")]
[Authorize(Policy = Policies.CompanyScoped)]
public class MySettingsController(CurrentCompany currentCompany, ClientService service) : ControllerBase
{
    [HttpGet]
    public async Task<ActionResult<ClientSettingsResponse>> Get(CancellationToken cancellationToken)
    {
        var company = await currentCompany.ResolveAsync(cancellationToken);
        switch (company.Status)
        {
            case CurrentCompanyStatus.Resolved:
                var settings = await service.GetSettingsAsync(company.CompanyId, cancellationToken);
                return settings is null
                    ? SettingsNotFound(company.CompanyId)
                    : Ok(settings);
            case CurrentCompanyStatus.Missing:
                return Problem(
                    statusCode: StatusCodes.Status403Forbidden,
                    title: "Empresa no seleccionada",
                    detail: "Selecciona una empresa para consultar sus parámetros.");
            case CurrentCompanyStatus.Malformed:
                return Problem(
                    statusCode: StatusCodes.Status400BadRequest,
                    title: "Empresa inválida",
                    detail: $"El encabezado {CurrentCompany.HeaderName} no es un identificador válido.");
            case CurrentCompanyStatus.NotLinked:
                return Problem(
                    statusCode: StatusCodes.Status403Forbidden,
                    title: "Usuario sin empresa",
                    detail: "Tu usuario no está ligado a una empresa activada.");
            case CurrentCompanyStatus.NotFound:
                return Problem(
                    statusCode: StatusCodes.Status404NotFound,
                    title: "Cliente no encontrado",
                    detail: "La empresa seleccionada no está activada.");
            default:
                throw new InvalidOperationException("Unknown company resolution.");
        }
    }

    private ObjectResult SettingsNotFound(Guid companyId) => Problem(
        statusCode: StatusCodes.Status404NotFound,
        title: "Parámetros no encontrados",
        detail: $"La empresa '{companyId}' no tiene parámetros configurados.");
}