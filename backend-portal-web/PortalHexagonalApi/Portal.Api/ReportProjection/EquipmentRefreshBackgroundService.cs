using Portal.Application.ReportProjection;
using Portal.Application.ReportProjection.Ports.Inbound;

namespace Portal.Api.ReportProjection;

public sealed class EquipmentRefreshBackgroundService : BackgroundService
{
    private readonly IServiceScopeFactory _scopes;
    private readonly EquipmentRefreshQueue _queue;
    private readonly ILogger<EquipmentRefreshBackgroundService> _logger;

    public EquipmentRefreshBackgroundService(
        IServiceScopeFactory scopes,
        EquipmentRefreshQueue queue,
        ILogger<EquipmentRefreshBackgroundService> logger)
    {
        _scopes = scopes;
        _queue = queue;
        _logger = logger;
    }

    protected override async Task ExecuteAsync(CancellationToken stoppingToken)
    {
        while (!stoppingToken.IsCancellationRequested)
        {
            try
            {
                await _queue.WaitForWorkAsync(stoppingToken);

                bool served = true;

                while (served) served = await ServeNextAsync(stoppingToken);
            }
            catch (OperationCanceledException)
            {
                return;
            }
            catch (Exception failure)
            {
                _logger.LogError(failure, "Fila de atualizacao: erro inesperado ao atender o proximo da fila.");
            }
        }
    }

    private async Task<bool> ServeNextAsync(CancellationToken cancellationToken)
    {
        await using AsyncServiceScope scope = _scopes.CreateAsyncScope();

        ServedWork? served = await scope.ServiceProvider
            .GetRequiredService<IReportLoad>()
            .ServeNextAsync(cancellationToken);

        if (served is null) return false;

        if (!served.Daily && !served.Result.Success)
        {
            _logger.LogWarning(
                "Fila de atualizacao: equipamento concluido com {Count} problema(s): {Problems}.",
                served.Result.Problems.Count, string.Join(" | ", served.Result.Problems));
        }

        return true;
    }
}
