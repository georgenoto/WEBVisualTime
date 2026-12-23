using WEBVisualTime.Entidades.ConsultaDeducibles;

namespace WEBVisualTime.Web.Models;

public sealed class BusquedaDeducibles
{
    public int? Producto { get; set; }
    public int? Modulo { get; set; }
    public int? TipoDefinicion { get; set; }
    public int? TipoAtributo { get; set; }
    public int Pagina { get; set; } = 1;
    public int Tamano { get; set; } = 20;
}

public sealed class ConsultaDeduciblesViewModel(BusquedaDeducibles busqueda)
{
    public BusquedaDeducibles Busqueda { get; } = busqueda;
    public CatalogosDeducibles? Catalogos { get; set; }
    public PaginaDeducibles? Resultado { get; set; }
    public string? Error { get; set; }
    public int TotalPaginas => Math.Max(1, (int)Math.Ceiling((Resultado?.Total ?? 0) / (double)Busqueda.Tamano));
}
