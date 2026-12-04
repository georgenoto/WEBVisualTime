using WEBVisualTime.Entidades.ConsultaPrimas;

namespace WEBVisualTime.Web.Models;

public sealed class ConsultaPrimasViewModel
{
    public int? Ramo { get; set; }
    public int? Producto { get; set; }
    public int? Regional { get; set; }
    public int? NRole { get; set; }
    public int? NModulec { get; set; }
    public int? NCover { get; set; }
    public int? NGeographarea { get; set; }
    public int? NAttensystem { get; set; }
    public int? NAgeInit { get; set; }
    public int? NAgeEnd { get; set; }

    /// <summary>NUEVA o RENOVADA. NUEVA es el valor por defecto.</summary>
    public string Tipo { get; set; } = "NUEVA";

    /// <summary>Filas por página. 0 significa "todos".</summary>
    public int PageSize { get; set; } = 20;
    public int Pagina { get; set; } = 1;

    public int TotalFilas { get; set; }
    public int TotalPaginas { get; set; } = 1;
    public int TamanoPagina { get; set; } = 20;

    public List<FilaPrimaConsulta> Filas { get; set; } = [];

    public Func<int, string>? UrlPagina { get; set; }
    public Func<int, string>? UrlTamanoPagina { get; set; }

    public CatalogosConsulta? Catalogos { get; set; }
    public bool Consultado { get; set; }
    public string? Error { get; set; }
}
