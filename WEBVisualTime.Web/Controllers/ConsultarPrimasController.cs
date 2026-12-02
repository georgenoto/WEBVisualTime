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
        int? ramo, int? producto, int? nrole, int? nmodulec, int? ncover,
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

            // Primera carga: ramo habitual (5) si existe, en otro caso el primero; primer producto.
            if (model.Ramo is null)
            {
                var inicial = model.Catalogos.Ramas.FirstOrDefault(x => x.Codigo == 5)
                              ?? model.Catalogos.Ramas.FirstOrDefault();
                if (inicial is not null)
                {
                    model.Ramo = inicial.Codigo;
                    model.Catalogos = await store.CatalogosAsync(model.Ramo, model.Producto, ct);
                }
            }
            if (model.Producto is null && model.Catalogos.Productos.Count > 0)
            {
                model.Producto = model.Catalogos.Productos[0].Codigo;
                model.Catalogos = await store.CatalogosAsync(model.Ramo, model.Producto, ct);
            }

            if (model.Ramo is int r && model.Producto is int p)
            {
                var filtro = new ConsultaPrimasFiltro(
                    r, p, model.NRole, model.NModulec, model.NCover,
                    model.NGeographarea, model.NAttensystem,
                    model.NAgeInit, model.NAgeEnd, model.Tipo);

                var filas = await store.ConsultarAsync(filtro, ct);
                var paginaResultado = Paginar(filas, model.Pagina, pageSize);

                model.Filas = paginaResultado.Filas;
                model.Pagina = paginaResultado.Pagina;
                model.TotalPaginas = paginaResultado.TotalPaginas;
                model.TotalFilas = paginaResultado.TotalFilas;
                model.TamanoPagina = paginaResultado.TamanoPagina;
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

    static (List<FilaPrimaConsulta> Filas, int Pagina, int TotalPaginas, int TotalFilas, int TamanoPagina) Paginar(
        List<FilaPrimaConsulta> filas, int paginaSolicitada, int pageSize)
    {
        var total = filas.Count;
        var todos = pageSize <= 0;
        var tamano = todos ? Math.Max(1, total) : pageSize;
        var totalPaginas = todos ? 1 : Math.Max(1, (total + tamano - 1) / tamano);
        var pagina = Math.Clamp(paginaSolicitada < 1 ? 1 : paginaSolicitada, 1, totalPaginas);
        var items = todos ? filas : filas.Skip((pagina - 1) * tamano).Take(tamano).ToList();
        return (items, pagina, totalPaginas, total, tamano);
    }
}
