namespace Combustible.Api.Modules.FuelLoads.TicketControls;

/// <summary>Runs the <see cref="TicketDeadlineSweeper"/> at startup and then every hour; the work lives in the sweeper so tests call it directly.</summary>
public class TicketDeadlineWorker(TicketDeadlineSweeper sweeper, ILogger<TicketDeadlineWorker> logger) : BackgroundService
{
    public static readonly TimeSpan Interval = TimeSpan.FromHours(1);

    protected override async Task ExecuteAsync(CancellationToken stoppingToken)
    {
        using var timer = new PeriodicTimer(Interval);
        do
        {
            try
            {
                var alerted = await sweeper.SweepAsync(stoppingToken);
                if (alerted > 0)
                {
                    logger.LogInformation("Ticket deadline sweep alerted {Count} loads", alerted);
                }
            }
            catch (Exception ex) when (ex is not OperationCanceledException)
            {
                logger.LogError(ex, "Ticket deadline sweep failed");
            }
        }
        while (await WaitForNextTickAsync(timer, stoppingToken));
    }

    private static async Task<bool> WaitForNextTickAsync(PeriodicTimer timer, CancellationToken stoppingToken)
    {
        try
        {
            return await timer.WaitForNextTickAsync(stoppingToken);
        }
        catch (OperationCanceledException)
        {
            return false;
        }
    }
}