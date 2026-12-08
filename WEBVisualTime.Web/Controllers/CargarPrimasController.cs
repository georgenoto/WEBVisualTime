using System.Security.Cryptography;
using System.Text;
using System.Text.Json;
using System.Globalization;
using System.Security.Claims;
using Microsoft.AspNetCore.Mvc;
using WEBVisualTime.Entidades.ImportacionPrimas;
using WEBVisualTime.Servicios.ImportacionPrimas;
using WEBVisualTime.Web.Models;
using WEBVisualTime.Web.Infrastructure;

namespace WEBVisualTime.Web.Controllers;

[SeguridadPermiso(SeguridadMvc.CargarPrimas, SeguridadMvc.Ver)]
public sealed class CargarPrimasController(IPrimaImportacionStore store, PrimaExcelReader reader,
    ILogger<CargarPrimasController> logger, SeguridadAcceso seguridad, ConsultaUsuariosAuditoria usuarios) : Controller
{
    void Error(Exception ex)
    {
        logger.LogError(ex,"Carga de primas: {TraceId}",HttpContext.TraceIdentifier);
        TempData["PrimasError"] = ex is ArgumentException ? ex.Message : "No se pudo completar la operación. Referencia de soporte: " + HttpContext.TraceIdentifier;
    }
    public async Task<IActionResult> Index(CancellationToken ct)
    {
        await RegistrarUsoAsync("ABRIR", ct);
        var model = new PrimaImportacionViewModel
        {
            PuedePreparar = await seguridad.PermiteAsync(User, new(SeguridadMvc.CargarPrimas, SeguridadMvc.Preparar), ct)
        };
        try { model.Recientes=await store.RecientesAsync(ct); }
        catch(Exception ex) when (ex is not OperationCanceledException) { Error(ex); }
        ViewData["UsuariosAuditoria"] = await usuarios.ResolverAsync(
            model.Recientes.SelectMany(lote => new[] { lote.Autor, lote.ConfirmadoPor }), ct);
        return View(model);
    }
    [HttpPost, ValidateAntiForgeryToken, RequestSizeLimit(22 * 1024 * 1024)]
    [RequestFormLimits(MultipartBodyLengthLimit=22 * 1024 * 1024)]
    [SeguridadPermiso(SeguridadMvc.CargarPrimas, SeguridadMvc.Preparar)]
    public async Task<IActionResult> Importar(IFormFile? archivo,CancellationToken ct)
    {
        if (SeguridadMvc.UsuarioId(User) is not int autor)
            return Forbid();
        try
        {
            if(archivo is null || archivo.Length>PrimaExcelReader.MaxBytes) throw new ArgumentException("Seleccione un Excel de hasta 20 MB.");
            using var ms=new MemoryStream(); await archivo.CopyToAsync(ms,ct);
            var original=ms.ToArray();var documento=reader.Leer(original,archivo.FileName);
            await RegistrarUsoAsync("IMPORTAR", ct);
            var id=await store.CrearAsync(documento,original,autor,ct);
            return RedirectToAction(nameof(Seleccionar),new{id});
        }
        catch(Exception ex) when(ex is not OperationCanceledException) { Error(ex); return RedirectToAction(nameof(Index)); }
    }
    [SeguridadPermiso(SeguridadMvc.CargarPrimas, SeguridadMvc.Preparar)]
    public async Task<IActionResult> Seleccionar(string id,CancellationToken ct)
    {
        try
        {
            var status=await store.EstadoAsync(id,ct);
            if(status.Estado is not ("BORRADOR" or "REVISADO")) return RedirectToAction(nameof(Progreso),new{id});
            return View(new PrimaImportacionViewModel{Id=id,Documento=await store.DocumentoAsync(id,ct),Catalogos=await store.CatalogosAsync(ct),Plan=await store.PlanAsync(id,ct)});
        }
        catch(Exception ex) when(ex is not OperationCanceledException) { Error(ex); return RedirectToAction(nameof(Index)); }
    }
    [HttpPost,ValidateAntiForgeryToken]
    [SeguridadPermiso(SeguridadMvc.CargarPrimas, SeguridadMvc.Preparar)]
    public async Task<IActionResult> Preparar(string id,int[] roles,int[] regionales,string? fechaEfecto,bool eliminarPrimas,bool todasRegionales,int[]? regionalesEliminar,CancellationToken ct)
    {
        try
        {
            if (eliminarPrimas && !await PuedeEliminarAsync(ct))
                return Forbid();
            if (VisualTimeAccess.OracleUserCode(User) is not int usuario)
                throw new ArgumentException("Falta el código Oracle (USERCODE) de la cuenta de FrontOffice.");
            if (!DateTime.TryParseExact(fechaEfecto,"yyyy-MM-dd",CultureInfo.InvariantCulture,DateTimeStyles.None,out var efecto))
                throw new ArgumentException("Seleccione la fecha de efecto de las nuevas tarifas.");
            // Optional purge: without the checkbox the plan keeps the usual renewal only.
            var eliminarTodas=false;var aEliminar=Array.Empty<int>();
            if(eliminarPrimas)
            {
                eliminarTodas=todasRegionales;
                if(!eliminarTodas)
                {
                    aEliminar=(regionalesEliminar??Array.Empty<int>()).Distinct().Order().ToArray();
                    if(aEliminar.Length==0) throw new ArgumentException("Seleccione las regionales de las que eliminar las primas actuales o marque «Todas las regionales». Para no eliminar nada, desmarque la eliminación.");
                }
            }
            var plan=new PrimaPlan(await store.DocumentoAsync(id,ct),roles.Distinct().Order().ToArray(),regionales.Distinct().Order().ToArray(),usuario,efecto){RegionalesAEliminar=aEliminar,EliminarTodasLasRegionales=eliminarTodas};
            PrimaExcelReader.ValidarPlan(plan);
            await RegistrarUsoAsync("PREPARAR", ct);
            await store.ConfigurarAsync(id,plan,ct);
            return RedirectToAction(nameof(Revisar),new{id});
        }
        catch(Exception ex) when(ex is not OperationCanceledException) { Error(ex); return RedirectToAction(nameof(Seleccionar),new{id}); }
    }
    public async Task<IActionResult> Revisar(string id,int pagina=1,CancellationToken ct=default)
    {
        try
        {
            var plan=await store.PlanAsync(id,ct)??throw new ArgumentException("Primero seleccione roles y regionales.");
            var state=await store.EstadoAsync(id,ct);
            if(state.Estado!="REVISADO") return RedirectToAction(nameof(Progreso),new{id});
            var hash=Huella(plan);
            return View(new PrimaImportacionViewModel{Id=id,Plan=plan,Revision=hash,Pagina=Math.Clamp(pagina,1,Math.Max(1,(int)((plan.Total+49)/50)))});
        }
        catch(Exception ex) when(ex is not OperationCanceledException) { Error(ex); return RedirectToAction(nameof(Index)); }
    }
    [HttpPost,ValidateAntiForgeryToken]
    [SeguridadPermiso(SeguridadMvc.CargarPrimas, SeguridadMvc.Ejecutar)]
    public async Task<IActionResult> Ejecutar(string id,string revision,bool confirmar,CancellationToken ct)
    {
        try
        {
            if (SeguridadMvc.UsuarioId(User) is not int actor)
                return Forbid();
            if (!confirmar) throw new ArgumentException("Confirme la revisión antes de ejecutar.");
            var plan = await store.PlanAsync(id, ct) ?? throw new ArgumentException("No existe un plan para ejecutar.");
            if (plan.EliminarPrimasPrevias && !await PuedeEliminarAsync(ct))
                return Forbid();
            if (!string.Equals(revision, Huella(plan), StringComparison.Ordinal))
                throw new ArgumentException("La revisión cambió. Vuelva a revisar antes de confirmar.");
            await RegistrarUsoAsync("EJECUTAR", ct);
            await store.EncolarAsync(id, revision, actor, ct);
            logger.LogInformation("Publicación de primas {Id} solicitada por la cuenta {UserId}.",
                id, User.FindFirstValue(ClaimTypes.NameIdentifier));
        }
        catch(Exception ex) when(ex is not OperationCanceledException) { Error(ex); }
        return RedirectToAction(nameof(Progreso),new{id});
    }
    public async Task<IActionResult> Progreso(string id,CancellationToken ct)
    {
        try
        {
            var estado = await store.EstadoAsync(id, ct);
            ViewData["UsuariosAuditoria"] = await usuarios.ResolverAsync([estado.Autor, estado.ConfirmadoPor], ct);
            return View(new PrimaImportacionViewModel
            {
                Id = id, Estado = estado, Plan = estado.Estado == "COMPLETADO" ? await store.PlanAsync(id, ct) : null
            });
        }
        catch(Exception ex) when(ex is not OperationCanceledException) { Error(ex); return RedirectToAction(nameof(Index)); }
    }
    public async Task<IActionResult> Estado(string id,CancellationToken ct)
    {
        try{return Json(await store.EstadoAsync(id,ct));}catch(Exception ex) when(ex is not OperationCanceledException){logger.LogError(ex,"Estado de importación {Id}",id);return StatusCode(503,new{error="No se pudo consultar el progreso. Puede recargar esta página."});}
    }
    [HttpPost,ValidateAntiForgeryToken]
    [SeguridadPermiso(SeguridadMvc.CargarPrimas, SeguridadMvc.Ejecutar)]
    public async Task<IActionResult> Pausar(string id,CancellationToken ct)
    {
        try
        {
            await RegistrarUsoAsync("PAUSAR", ct);
            await store.PausarAsync(id, ct);
        }
        catch(Exception ex) when(ex is not OperationCanceledException){Error(ex);}
        return RedirectToAction(nameof(Progreso),new{id});
    }
    [HttpPost,ValidateAntiForgeryToken]
    [SeguridadPermiso(SeguridadMvc.CargarPrimas, SeguridadMvc.Preparar)]
    public async Task<IActionResult> CambiarConfiguracion(string id,CancellationToken ct)
    {
        try
        {
            await RegistrarUsoAsync("CAMBIAR_CONFIGURACION", ct);
            await store.EditarAsync(id, ct);
            return RedirectToAction(nameof(Seleccionar), new { id });
        }
        catch(Exception ex) when(ex is not OperationCanceledException){Error(ex);return RedirectToAction(nameof(Progreso),new{id});}
    }
    [HttpPost,ValidateAntiForgeryToken]
    [SeguridadPermiso(SeguridadMvc.CargarPrimas, SeguridadMvc.Ejecutar)]
    public async Task<IActionResult> Reanudar(string id,CancellationToken ct)
    {
        try
        {
            if (SeguridadMvc.UsuarioId(User) is not int actor)
                return Forbid();
            var plan = await store.PlanAsync(id, ct) ?? throw new ArgumentException("No existe un plan para reanudar.");
            if (plan.EliminarPrimasPrevias && !await PuedeEliminarAsync(ct))
                return Forbid();
            await RegistrarUsoAsync("REANUDAR", ct);
            await store.ReanudarAsync(id, Huella(plan), actor, ct);
        }
        catch(Exception ex) when(ex is not OperationCanceledException){Error(ex);}
        return RedirectToAction(nameof(Progreso),new{id});
    }
    [SeguridadPermiso(SeguridadMvc.CargarPrimas, SeguridadMvc.Reporte)]
    public async Task<IActionResult> DescargarInforme(string id,CancellationToken ct)
    {
        var status=await store.EstadoAsync(id,ct);var plan=await store.PlanAsync(id,ct);
        var nombres = await usuarios.ResolverAsync([status.Autor, status.ConfirmadoPor], ct);
        var informe = new
        {
            Estado = status,
            status.Autor,
            status.ConfirmadoPor,
            AutorNombre = nombres.Encontrado(status.Autor),
            ConfirmadoPorNombre = nombres.Encontrado(status.ConfirmadoPor),
            TarifasAnterioresCerradas = plan?.TarifasAnterioresCerradas,
            Revision = plan is null ? null : new
            {
                plan.Roles, plan.Regionales, UsuarioDeclarado = plan.Usuario, plan.FechaEfecto,
                CierreAnteriores = plan.FechaEfecto.HasValue, plan.Documento.Huella, Filas = plan.Documento.Filas.Count
            },
            Eliminacion = plan is null ? null : new
            {
                Activa = plan.EliminarPrimasPrevias, Regionales = plan.EliminarTodasLasRegionales ? (object)"TODAS" : plan.RegionalesAEliminar,
                plan.PrimasEliminadas
            }
        };
        return File(JsonSerializer.SerializeToUtf8Bytes(informe, new JsonSerializerOptions { WriteIndented = true }),
            "application/json", $"primas-{id}.json");
    }

    private Task<bool> PuedeEliminarAsync(CancellationToken ct) =>
        seguridad.PermiteAsync(User, new(SeguridadMvc.CargarPrimas, SeguridadMvc.EliminarPrimas), ct);

    private Task RegistrarUsoAsync(string accion, CancellationToken ct) =>
        seguridad.RegistrarUsoModuloAsync(User, SeguridadMvc.CargarPrimas, accion, ct);

    private static string Huella(PrimaPlan plan) =>
        Convert.ToHexString(SHA256.HashData(Encoding.UTF8.GetBytes(JsonSerializer.Serialize(plan))));
}
