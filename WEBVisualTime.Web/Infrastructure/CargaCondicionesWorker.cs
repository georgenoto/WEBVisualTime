using WEBVisualTime.Entidades.CondicionesParticulares;
using WEBVisualTime.Entidades.Seguridad;

namespace WEBVisualTime.Web.Infrastructure;

public sealed class CargaCondicionesWorker(CargaCondicionesArchivos archivos, IServiceScopeFactory scopes,
    ILogger<CargaCondicionesWorker> logger) : BackgroundService
{
    protected override async Task ExecuteAsync(CancellationToken ct)
    {
        using var timer = new PeriodicTimer(TimeSpan.FromSeconds(5));
        do
        {
            try
            {
                foreach (var id in archivos.Identificadores(pendientes: true))
                {
                    ct.ThrowIfCancellationRequested();
                    try { await ProcesarAsync(id, ct); }
                    catch (Exception ex) when (!ct.IsCancellationRequested)
                    {
                        logger.LogWarning(ex, "No se pudo consultar el lote de condiciones {Lote}.", id);
                    }
                }
            }
            catch (Exception ex) when (!ct.IsCancellationRequested)
            {
                logger.LogError(ex, "No se pudo acceder al directorio de cargas de condiciones.");
            }
        } while (await timer.WaitForNextTickAsync(ct));
    }

    private async Task ProcesarAsync(Guid id, CancellationToken ct)
    {
        using var bloqueo = archivos.IntentarBloquear(id);
        if (bloqueo is null)
            return;
        var lote = await archivos.LeerAsync(id, ct);
        if (lote?.Estado is not (EstadoCargaCondiciones.EnCola or EstadoCargaCondiciones.Publicando) ||
            lote.ConfirmadoPor is not int actor)
        {
            archivos.QuitarDeCola(id);
            return;
        }
        if (lote.Estado == EstadoCargaCondiciones.Publicando && lote.Actualizado is { } intento &&
            DateTimeOffset.UtcNow - intento < TimeSpan.FromSeconds(30))
            return;

        using var scope = scopes.CreateScope();
        var seguridad = scope.ServiceProvider.GetRequiredService<ISeguridadStore>();
        var permisos = await seguridad.PermisosAsync(actor, ct);
        if (!permisos.Contains(new(SeguridadMvc.CargaCondiciones, SeguridadMvc.Ver)) ||
            !permisos.Contains(new(SeguridadMvc.CargaCondiciones, SeguridadMvc.Ejecutar)))
            return;

        lote = lote with { Estado = EstadoCargaCondiciones.Publicando, Actualizado = DateTimeOffset.UtcNow, Mensaje = null };
        await archivos.GuardarAsync(lote, ct);
        var store = scope.ServiceProvider.GetRequiredService<ICargaCondicionesStore>();
        try
        {
            await store.PublicarAsync(id, actor, lote.Revision, ct);
            await archivos.GuardarAsync(lote with { Estado = EstadoCargaCondiciones.Publicada, Actualizado = DateTimeOffset.UtcNow }, ct);
        }
        catch (CargaCondicionesRechazadaException ex) when (!ct.IsCancellationRequested)
        {
            logger.LogWarning(ex, "Publicación rechazada para el lote de condiciones {Lote}.", id);
            await archivos.GuardarAsync(lote with { Estado = EstadoCargaCondiciones.Rechazada,
                Actualizado = DateTimeOffset.UtcNow, Mensaje = ex.Message }, ct);
        }
        catch (Exception ex) when (!ct.IsCancellationRequested)
        {
            logger.LogWarning(ex, "La publicación del lote {Lote} requiere comprobar la auditoría antes de reintentar.", id);
            await archivos.GuardarAsync(lote with { Actualizado = DateTimeOffset.UtcNow,
                Mensaje = "Se comprobará en Oracle el resultado del último intento y se reintentará si corresponde." }, ct);
        }
    }
}
