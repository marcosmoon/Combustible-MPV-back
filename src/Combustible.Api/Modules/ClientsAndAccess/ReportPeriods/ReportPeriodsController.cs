using Combustible.Api.Common.Auth;
using Combustible.Api.Common.Results;

using Microsoft.AspNetCore.Authorization;
using Microsoft.AspNetCore.Mvc;

namespace Combustible.Api.Modules.ClientsAndAccess.ReportPeriods;

/// <summary>Dispatchers and superadmins read the period options; only superadmins change them.</summary>
[ApiController]
[Route("api/report-periods")]
[Authorize(Policy = Policies.CompanyScoped)]
public class ReportPeriodsController(CurrentCompany currentCompany, ReportPeriodService service)
    : CompanyScopedControllerBase(currentCompany, "sus periodos de reporte")
{
    [HttpGet]
    public async Task<ActionResult<IReadOnlyList<ReportPeriodResponse>>> List(string? scope, CancellationToken cancellationToken)
    {
        var (companyId, problem) = await ResolveCompanyAsync(cancellationToken);
        if (problem is not null)
        {
            return problem;
        }

        return ToActionResult(await service.ListAsync(scope, companyId, cancellationToken));
    }

    [HttpPost]
    [Authorize(Policy = Policies.Superadmin)]
    public async Task<ActionResult<ReportPeriodResponse>> Create(CreateReportPeriodRequest request, CancellationToken cancellationToken)
    {
        var (companyId, problem) = await ResolveCompanyAsync(cancellationToken);
        if (problem is not null)
        {
            return problem;
        }

        var outcome = await service.CreateAsync(request, companyId, cancellationToken);
        return outcome.Status == OutcomeStatus.Created
            ? Created($"/api/report-periods/{outcome.Value!.Id}", outcome.Value)
            : ToActionResult(outcome);
    }

    [HttpPut("{id:guid}")]
    [Authorize(Policy = Policies.Superadmin)]
    public async Task<ActionResult<ReportPeriodResponse>> Update(Guid id, UpdateReportPeriodRequest request, CancellationToken cancellationToken)
    {
        var (_, problem) = await ResolveCompanyAsync(cancellationToken);
        if (problem is not null)
        {
            return problem;
        }

        return ToActionResult(await service.UpdateAsync(id, request, cancellationToken));
    }

    [HttpDelete("{id:guid}")]
    [Authorize(Policy = Policies.Superadmin)]
    public async Task<ActionResult> Delete(Guid id, CancellationToken cancellationToken)
    {
        var (_, problem) = await ResolveCompanyAsync(cancellationToken);
        if (problem is not null)
        {
            return problem;
        }

        var outcome = await service.DeleteAsync(id, cancellationToken);
        return outcome.Status == OutcomeStatus.Ok ? NoContent() : ToActionResult(outcome).Result!;
    }

    private ActionResult<T> ToActionResult<T>(Outcome<T> outcome) =>
        outcome.Status switch
        {
            OutcomeStatus.Ok => outcome.Value!,
            OutcomeStatus.NotFound => Problem(statusCode: StatusCodes.Status404NotFound, title: "Periodo no encontrado", detail: outcome.Message),
            OutcomeStatus.Invalid => ValidationProblem(new ValidationProblemDetails(outcome.Errors!.ToDictionary(kv => kv.Key, kv => kv.Value))
            {
                Title = "Hay datos inválidos.",
                Status = StatusCodes.Status400BadRequest,
            }),
            _ => throw new InvalidOperationException("Unknown outcome."),
        };
}