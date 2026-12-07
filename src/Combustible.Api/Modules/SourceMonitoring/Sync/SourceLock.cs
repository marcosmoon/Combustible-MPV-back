using Combustible.Api.Data;

using Microsoft.EntityFrameworkCore;

namespace Combustible.Api.Modules.SourceMonitoring.Sync;

/// <summary>Keeps two runs of the same source from writing at once, even across API instances.</summary>
public static class SourceLock
{
    public const string BusyMessage = "Ya hay una sincronización en curso";

    /// <summary>Takes the lock for the current transaction without waiting.</summary>
    public static async Task<bool> TryAcquireAsync(AppDbContext db, string resource, CancellationToken cancellationToken)
    {
        var results = await db.Database
            .SqlQuery<int>($"""
                DECLARE @result int;
                EXEC @result = sp_getapplock @Resource = {resource}, @LockMode = 'Exclusive', @LockOwner = 'Transaction', @LockTimeout = 0;
                SELECT @result AS Value
                """)
            .ToListAsync(cancellationToken);
        return results.Single() >= 0;
    }
}