using Combustible.Api.Common.Auth;
using Combustible.Api.Common.Paging;
using Combustible.Api.Common.Results;

using Microsoft.AspNetCore.Authorization;
using Microsoft.AspNetCore.Mvc;

namespace Combustible.Api.Modules.AuditLog;

/// <summary>Read-only: the change log has no endpoint to edit or delete entries.</summary>
[ApiController]
[Route("api/audit-log")]
[Authorize(Policy = Policies.Superadmin)]
public class AuditLogController(AuditLogService service) : ControllerBase
{
    [HttpGet]
    public async Task<ActionResult<PagedResponse<AuditEntryResponse>>> List(
        Guid? companyId,
        string? entityType,
        string? userName,
        DateOnly? from,
        DateOnly? to,
        int page = 1,
        int pageSize = 20,
        CancellationToken cancellationToken = default)
    {
        var outcome = await service.ListAsync(companyId, entityType, userName, from, to, page, pageSize, cancellationToken);
        return outcome.Status switch
        {
            OutcomeStatus.Ok => outcome.Value!,
            OutcomeStatus.Invalid => ValidationProblem(new ValidationProblemDetails(outcome.Errors!.ToDictionary(kv => kv.Key, kv => kv.Value))
            {
                Title = "Hay datos inválidos.",
                Status = StatusCodes.Status400BadRequest,
            }),
            _ => throw new InvalidOperationException("Unknown outcome."),
        };
    }
}