using System.Text.Json;
using Microsoft.AspNetCore.Mvc;
using WEBVisualTime.Entidades.ReplicaBeneficios;
using WEBVisualTime.Web.Models;
using WEBVisualTime.Web.Infrastructure;
namespace WEBVisualTime.Web.Controllers;

[SeguridadPermiso(SeguridadMvc.ReplicarBeneficios, SeguridadMvc.Ver)]
public sealed class ReplicarBeneficiosController(IReplicaBeneficiosStore store, SeguridadAcceso acceso,
    ILogger<ReplicarBeneficiosController> logger, ConsultaUsuariosAuditoria usuarios) : Controller
{
    const string TablasNoDisponibles = "Las tablas de control de réplica de beneficios no están disponibles en Oracle.";

    Task<bool> PuedeAsync(string accion, CancellationToken ct) =>
        acceso.PermiteAsync(User, new(SeguridadMvc.ReplicarBeneficios, accion), ct);

    void Error(Exception ex)
    {
        logger.LogError(ex, "Réplica de beneficios {Referencia}", HttpContext.TraceIdentifier);
        TempData["BeneficiosError"] = ex is ArgumentException ? ex.Message : "No se pudo completar la operación. Referencia: " + HttpContext.TraceIdentifier;
    }
    public async Task<IActionResult> Index(int producto = 0, string? id = null, CancellationToken ct = default)
    {
        await RegistrarUsoAsync("ABRIR", ct);
        var m = new ReplicaBeneficiosViewModel { Producto = producto, PuedePreparar = await PuedeAsync(SeguridadMvc.Preparar, ct) };
        try
        {
            m.TablasDisponibles = await store.TablasDisponiblesAsync(ct);
            if (!m.TablasDisponibles)
            {
                Response.StatusCode = StatusCodes.Status503ServiceUnavailable;
                return View(m);
            }
            if (id is not null)
            {
                if (!m.PuedePreparar) return RedirectToAction(nameof(Operacion), new { id });
                m.Operacion = await store.EstadoAsync(id, ct);
                if (m.Operacion.Estado != "REVISADO") return RedirectToAction(nameof(Operacion), new { id });
                m.Producto = m.Operacion.Plan.Producto;
            }
            m.Productos = await store.ProductosAsync(ct); m.Recientes = await store.RecientesAsync(ct);
            ViewData["UsuariosAuditoria"] = await usuarios.ResolverAsync(m.Recientes.Select(item => item.ConfirmadoPor), ct);
            if (m.PuedePreparar && m.Producto > 0) m.Modulos = await store.ModulosAsync(m.Producto, ct);
        }
            catch (Exception ex) when (ex is not OperationCanceledException) { Error(ex); }
        return View(m);
    }
    [HttpPost, ValidateAntiForgeryToken]
    [SeguridadPermiso(SeguridadMvc.ReplicarBeneficios, SeguridadMvc.Preparar)]
    public async Task<IActionResult> Preparar(int producto, int moduloBase, int[] destinos, string? id, string? revision, CancellationToken ct)
    {
        if (SeguridadMvc.UsuarioId(User) is not int actor)
            return Forbid();
        try
        {
            if (!ModelState.IsValid) throw new ArgumentException("Revise los códigos seleccionados.");
            if (!await store.TablasDisponiblesAsync(ct)) return StatusCode(StatusCodes.Status503ServiceUnavailable, TablasNoDisponibles);
            if (VisualTimeAccess.OracleUserCode(User) is not int usuario)
                throw new ArgumentException("Falta el código Oracle (USERCODE) de la cuenta de FrontOffice.");
            var plan = new BeneficioPlan(5, producto, moduloBase, destinos, usuario);
            await RegistrarUsoAsync(id is null ? "PREPARAR" : "CAMBIAR_CONFIGURACION", ct);
            if (id is null) id = await store.CrearAsync(plan, actor, ct);
            else await store.EditarAsync(id, revision ?? "", plan, actor, ct);
            return RedirectToAction(nameof(Operacion), new { id });
        }
        catch (Exception ex) when (ex is not OperationCanceledException) { Error(ex); return RedirectToAction(nameof(Index), new { producto, id }); }
    }
    public async Task<IActionResult> Operacion(string id, CancellationToken ct)
    {
        try
        {
            var operacion = await store.EstadoAsync(id, ct);
            var eventos = await store.EventosAsync(id, ct);
            ViewData["UsuariosAuditoria"] = await usuarios.ResolverAsync(eventos.Select(evento => evento.Actor).Append(operacion.ConfirmadoPor), ct);
            return View(new ReplicaBeneficiosViewModel
            {
                Operacion = operacion,
                Eventos = eventos,
                PuedePreparar = await PuedeAsync(SeguridadMvc.Preparar, ct),
                PuedeEjecutar = await PuedeAsync(SeguridadMvc.Ejecutar, ct),
                PuedeGenerarReporte = await PuedeAsync(SeguridadMvc.Reporte, ct)
            });
        }
        catch (Exception ex) when (ex is not OperationCanceledException) { Error(ex); return RedirectToAction(nameof(Index)); }
    }
    [HttpPost, ValidateAntiForgeryToken]
    [SeguridadPermiso(SeguridadMvc.ReplicarBeneficios, SeguridadMvc.Ejecutar)]
    public async Task<IActionResult> Accion(string id, string accion, string? revision, bool confirmar, CancellationToken ct)
    {
        if (SeguridadMvc.UsuarioId(User) is not int actor)
            return Forbid();
        try
        {
            if (accion is not ("ejecutar" or "pausar" or "reanudar")) return Forbid();
            if (accion == "ejecutar" && !confirmar) throw new ArgumentException("Confirme el alcance antes de continuar.");
            if (!await store.TablasDisponiblesAsync(ct)) return StatusCode(StatusCodes.Status503ServiceUnavailable, TablasNoDisponibles);
            await RegistrarUsoAsync(accion.ToUpperInvariant(), ct);
            await store.AccionAsync(id, accion, revision, actor, ct);
            logger.LogInformation("Acción {Action} sobre la réplica {Id} solicitada por la cuenta {UserId}.",
                accion, id, actor);
        }
        catch (Exception ex) when (ex is not OperationCanceledException) { Error(ex); }
        return RedirectToAction(nameof(Operacion), new { id });
    }
    [ResponseCache(NoStore = true, Location = ResponseCacheLocation.None)]
    public async Task<IActionResult> Estado(string id, CancellationToken ct)
    {
        try { var s = await store.EstadoAsync(id, ct); return Json(new { s.Estado, s.Preparados }); }
        catch (Exception ex) when (ex is not OperationCanceledException)
        { logger.LogError(ex, "Consulta de progreso de beneficios {Id}", id); return StatusCode(503); }
    }
    [SeguridadPermiso(SeguridadMvc.ReplicarBeneficios, SeguridadMvc.Reporte)]
    public async Task<IActionResult> Informe(string id, CancellationToken ct)
    {
        var s = await store.EstadoAsync(id, ct);
        var eventos = await store.EventosAsync(id, ct);
        var nombres = await usuarios.ResolverAsync(eventos.Select(evento => evento.Actor).Append(s.ConfirmadoPor), ct);
        var informe = new
        {
            s.Id, s.Estado, s.Plan, s.BaseFilas, s.Total, s.Preparados, s.Eliminados, s.Error, s.Revision, s.Destinos, s.ConfirmadoPor,
            ConfirmadoPorNombre = nombres.Encontrado(s.ConfirmadoPor),
            Eventos = eventos.Select(e => new { e.Fecha, e.Accion, e.Detalle, e.Actor, Nombre = nombres.Encontrado(e.Actor) })
        };
        return File(JsonSerializer.SerializeToUtf8Bytes(informe, new JsonSerializerOptions { WriteIndented = true }),
            "application/json", $"beneficios-{s.Id}.json");
    }

    private Task RegistrarUsoAsync(string accion, CancellationToken ct) =>
        acceso.RegistrarUsoModuloAsync(User, SeguridadMvc.ReplicarBeneficios, accion, ct);
}
