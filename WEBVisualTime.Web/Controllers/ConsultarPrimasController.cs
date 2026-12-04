using Microsoft.AspNetCore.Mvc;
using WEBVisualTime.Entidades.ConsultaPrimas;
using WEBVisualTime.Web.Models;
using WEBVisualTime.Web.Infrastructure;

namespace WEBVisualTime.Web.Controllers;

/// <summary>Consulta de solo lectura de las primas configuradas para un producto.</summary>
[SeguridadPermiso(SeguridadMvc.VerPrimas, SeguridadMvc.Ver)]
public sealed class ConsultarPrimasController(
    IConsultaPrimasStore store,
    ILogger<ConsultarPrimasController> logger) : Controller
{
    public async Task<IActionResult> Index(
        int? ramo, int? producto, int? regional, int? nrole, int? nmodulec, int? ncover,
        int? ngeographarea, int? nattensystem, int? nageinit, int? nageend,
        string? tipo,
        int pageSize = 20,
        int pagina = 1,
        CancellationToken ct = default)
    {
        pageSize = pageSize is 20 or 50 or 100 or 0 ? pageSize : 20;
        tipo = string.Equals(tipo, "RENOVADA", StringComparison.OrdinalIgnoreCase) ? "RENOVADA" : "NUEVA";

        var model = new ConsultaPrimasViewModel
        {
            Ramo = ramo is > 0 ? ramo : null,
            Producto = producto is > 0 ? producto : null,
            Regional = regional is >= 0 ? regional : null,
            NRole = nrole is > 0 ? nrole : null,
            NModulec = nmodulec is > 0 ? nmodulec : null,
            NCover = ncover is > 0 ? ncover : null,
            NGeographarea = ngeographarea is > 0 ? ngeographarea : null,
            NAttensystem = nattensystem is > 0 ? nattensystem : null,
            NAgeInit = nageinit is > 0 ? nageinit : null,
            NAgeEnd = nageend is > 0 ? nageend : null,
            Tipo = tipo,
            PageSize = pageSize,
            Pagina = Math.Max(1, pagina)
        };

        try
        {
            model.Catalogos = await store.CatalogosAsync(model.Ramo, model.Producto, ct);

            model.Ramo = model.Catalogos.Ramo;
            model.Producto = model.Catalogos.Producto;

            if (model.Ramo is int r && model.Producto is int p)
            {
                var filtro = new ConsultaPrimasFiltro(
                    r, p, model.Regional, model.NRole, model.NModulec, model.NCover,
                    model.NGeographarea, model.NAttensystem,
                    model.NAgeInit, model.NAgeEnd, model.Tipo);

                var resultado = await store.ConsultarAsync(filtro, model.Pagina, pageSize, ct);
                model.Filas = resultado.Filas;
                model.TotalFilas = resultado.TotalFilas;
                model.TamanoPagina = pageSize == 0 ? Math.Max(1, model.TotalFilas) : pageSize;
                model.TotalPaginas = Math.Max(1, (int)Math.Ceiling((double)model.TotalFilas / model.TamanoPagina));
                model.Pagina = Math.Min(model.Pagina, model.TotalPaginas);
                model.Consultado = true;
            }
        }
        catch (Exception ex) when (ex is not OperationCanceledException)
        {
            logger.LogError(ex, "Consulta de primas por producto: {TraceId}", HttpContext.TraceIdentifier);
            model.Error = "No se pudo completar la consulta. Referencia de soporte: " + HttpContext.TraceIdentifier;
        }

        return View(model);
    }
}
