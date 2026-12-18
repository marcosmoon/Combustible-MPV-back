using System.Data;

using Combustible.Api.Data;

using Microsoft.Data.SqlClient;
using Microsoft.EntityFrameworkCore;

namespace Combustible.Api.Modules.FuelLoads;

/// <summary>
/// Serializes the writes to the loads of one company: a load re-evaluates its neighbours and the other loads with the
/// same ticket, so two captures at once would not see each other.
/// </summary>
public static class CompanyLoadLock
{
    public const string BusyMessage = "Se está guardando otra carga de la empresa. Intenta de nuevo.";

    private const int TimeoutMilliseconds = 10_000;

    /// <summary>Waits for the lock of the current transaction; it is released on commit or rollback.</summary>
    public static async Task<bool> TryAcquireAsync(AppDbContext db, Guid companyId, CancellationToken cancellationToken)
    {
        var resource = $"fuel-loads:{companyId}";
        var result = new SqlParameter("@result", SqlDbType.Int) { Direction = ParameterDirection.Output };
        await db.Database.ExecuteSqlAsync(
            $"EXEC {result} = sys.sp_getapplock @Resource = {resource}, @LockMode = 'Exclusive', @LockOwner = 'Transaction', @LockTimeout = {TimeoutMilliseconds}",
            cancellationToken);
        return (int)result.Value >= 0;
    }
}