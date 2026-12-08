using WEBVisualTime.Entidades.ConsultaBeneficios;

namespace WEBVisualTime.Web.Models;

public sealed class BusquedaBeneficios
{
    public int? Ramo { get; set; }
    public int? Producto { get; set; }
    public int? Modulo { get; set; }
    public int? Cobertura { get; set; }
    public int? Beneficio { get; set; }
    public int? Categoria { get; set; }
    public int? Rol { get; set; }
    public int? Prestador { get; set; }
    public int? Sistema { get; set; }
    public int? Edad { get; set; }
    public DateOnly? Fecha { get; set; }
    public bool Historico { get; set; }
    public int Tamano { get; set; } = 20;
    public int Pagina { get; set; } = 1;
}

public sealed class ConsultaBeneficiosViewModel(BusquedaBeneficios busqueda)
{
    public BusquedaBeneficios Busqueda { get; } = busqueda;
    public CatalogosBeneficios? Catalogos { get; set; }
    public PaginaBeneficios? Resultado { get; set; }
    public string? Error { get; set; }
    public int TotalPaginas => Math.Max(1, (int)Math.Ceiling((Resultado?.Total ?? 0) / (double)Busqueda.Tamano));
}
