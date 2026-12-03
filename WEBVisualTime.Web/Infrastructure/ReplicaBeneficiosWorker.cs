using WEBVisualTime.Entidades.ReplicaBeneficios;
namespace WEBVisualTime.Web.Infrastructure;

public sealed class ReplicaBeneficiosWorker(IServiceScopeFactory scopes, ILogger<ReplicaBeneficiosWorker> logger) : BackgroundService
{
    protected override async Task ExecuteAsync(CancellationToken stoppingToken)
    {
        bool? tablasDisponibles = null;
        while (!stoppingToken.IsCancellationRequested)
        {
            var worked = false;
            try
            {
                using var scope = scopes.CreateScope();
                var store = scope.ServiceProvider.GetRequiredService<IReplicaBeneficiosStore>();
                if (tablasDisponibles != true)
                {
                    var disponibles = await store.TablasDisponiblesAsync(stoppingToken);
                    if (!disponibles && tablasDisponibles is null)
                        logger.LogWarning("La cola de beneficios está en espera de las tablas de control de Oracle.");
                    tablasDisponibles = disponibles;
                }
                if (tablasDisponibles == true)
                    worked = await store.ProcesarAsync(stoppingToken);
            }
            catch (OperationCanceledException) when (stoppingToken.IsCancellationRequested) { break; }
            catch (Exception ex)
            {
                tablasDisponibles = null;
                logger.LogError(ex, "No se pudo procesar la réplica de beneficios. Se volverá a consultar el estado persistente.");
            }
            var espera = tablasDisponibles != true ? 60000 : worked ? 100 : 5000;
            try { await Task.Delay(espera, stoppingToken); } catch (OperationCanceledException) { break; }
        }
    }
}
