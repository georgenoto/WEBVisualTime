using Microsoft.AspNetCore.Mvc;
using WEBVisualTime.Entidades.ConsultaDeducibles;
using WEBVisualTime.Web.Infrastructure;
using WEBVisualTime.Web.Models;

namespace WEBVisualTime.Web.Controllers;

[SeguridadPermiso(SeguridadMvc.VerDeducibles, SeguridadMvc.Ver)]
public sealed class ConsultarDeduciblesController(IConsultaDeduciblesStore store,
    ILogger<ConsultarDeduciblesController> logger) : Controller
{
    [HttpGet]
    public async Task<IActionResult> Index([FromQuery] BusquedaDeducibles busqueda, CancellationToken ct)
    {
        busqueda.Pagina = Math.Max(1, busqueda.Pagina);
        busqueda.Tamano = busqueda.Tamano is 20 or 50 or 100 ? busqueda.Tamano : 20;
        var model = new ConsultaDeduciblesViewModel(busqueda);
        try
        {
            var opciones = await store.CatalogosAsync(busqueda.Producto, ct);
            model.Catalogos = opciones;
            static bool Valido(int? codigo, IReadOnlyList<OpcionDeducible> lista) =>
                codigo is null || lista.Any(x => x.Codigo == codigo);
            if (!ModelState.IsValid || !Valido(busqueda.Producto, opciones.Productos) ||
                !Valido(busqueda.Modulo, opciones.Modulos) || !Valido(busqueda.TipoDefinicion, opciones.Definiciones) ||
                !Valido(busqueda.TipoAtributo, opciones.Atributos))
                model.Error = "Revise el producto y seleccione filtros disponibles para ese producto.";
            else if (busqueda.Producto is int producto)
            {
                var filtro = new FiltroDeducibles(producto, busqueda.Modulo, busqueda.TipoDefinicion, busqueda.TipoAtributo);
                model.Resultado = await store.ConsultarAsync(filtro, busqueda.Pagina, busqueda.Tamano, ct);
                busqueda.Pagina = Math.Min(busqueda.Pagina, model.TotalPaginas);
            }
        }
        catch (Exception ex) when (ex is not OperationCanceledException)
        {
            logger.LogError(ex, "Consulta de deducibles por producto: {TraceId}", HttpContext.TraceIdentifier);
            model.Error = "No se pudo completar la consulta. Referencia de soporte: " + HttpContext.TraceIdentifier;
        }
        return View(model);
    }
}
