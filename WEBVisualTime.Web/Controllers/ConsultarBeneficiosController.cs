using Microsoft.AspNetCore.Mvc;
using WEBVisualTime.Entidades.ConsultaBeneficios;
using WEBVisualTime.Web.Infrastructure;
using WEBVisualTime.Web.Models;

namespace WEBVisualTime.Web.Controllers;

[SeguridadPermiso(SeguridadMvc.VerBeneficios, SeguridadMvc.Ver)]
public sealed class ConsultarBeneficiosController(
    IConsultaBeneficiosStore store,
    ILogger<ConsultarBeneficiosController> logger) : Controller
{
    [HttpGet]
    public async Task<IActionResult> Index([FromQuery] BusquedaBeneficios busqueda, CancellationToken ct)
    {
        busqueda.Fecha ??= DateOnly.FromDateTime(DateTime.Today);
        busqueda.Pagina = Math.Max(1, busqueda.Pagina);
        busqueda.Tamano = busqueda.Tamano is 20 or 50 or 100 ? busqueda.Tamano : 20;
        var model = new ConsultaBeneficiosViewModel(busqueda);

        try
        {
            var catalogos = await store.CatalogosAsync(busqueda.Ramo, busqueda.Producto, busqueda.Modulo, ct);
            model.Catalogos = catalogos;

            if (!ModelState.IsValid || busqueda.Edad is < 0 || busqueda.Fecha == DateOnly.MaxValue)
                model.Error = "Revise la fecha, la edad y los códigos ingresados.";
            else if (busqueda.Producto is int producto && busqueda.Ramo is int ramo)
            {
                if (!catalogos.Productos.Any(opcion => opcion.Codigo == producto))
                    model.Error = "Seleccione un producto del ramo elegido.";
                else
                {
                    var filtro = new FiltroBeneficios(ramo, producto, busqueda.Modulo, busqueda.Cobertura,
                        busqueda.Beneficio, busqueda.Categoria, busqueda.Rol, busqueda.Prestador,
                        busqueda.Sistema, busqueda.Edad, busqueda.Fecha.Value, busqueda.Historico);
                    model.Resultado = await store.ConsultarAsync(filtro, busqueda.Pagina, busqueda.Tamano, ct);
                    busqueda.Pagina = Math.Min(busqueda.Pagina, model.TotalPaginas);
                }
            }
        }
        catch (Exception ex) when (ex is not OperationCanceledException)
        {
            logger.LogError(ex, "Consulta de beneficios por producto: {TraceId}", HttpContext.TraceIdentifier);
            model.Error = "No se pudo completar la consulta. Referencia de soporte: " + HttpContext.TraceIdentifier;
        }

        return View(model);
    }
}
