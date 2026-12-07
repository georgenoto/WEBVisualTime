using WEBVisualTime.Entidades.CondicionesParticulares;
using WEBVisualTime.Entidades.Seguridad;

namespace WEBVisualTime.Web.Infrastructure;

public sealed class CargaCondicionesWorker(IServiceScopeFactory scopes, ILogger<CargaCondicionesWorker> logger) : BackgroundService
{
    protected override async Task ExecuteAsync(CancellationToken ct)
    {
        using var timer = new PeriodicTimer(TimeSpan.FromSeconds(5));
        do
        {
            try
            {
                using var scope = scopes.CreateScope();
                var seguridad = scope.ServiceProvider.GetRequiredService<ISeguridadStore>();
                if (await seguridad.EstadoVistaAsync(SeguridadMvc.CargaCondiciones, ct) is true)
                    await scope.ServiceProvider.GetRequiredService<ICargaCondicionesStore>().ProcesarPendientesAsync(ct);
            }
            catch (Exception ex) when (!ct.IsCancellationRequested)
            {
                logger.LogError(ex, "No se pudo consultar la cola de cargas de condiciones.");
            }
        } while (await timer.WaitForNextTickAsync(ct));
    }
}
