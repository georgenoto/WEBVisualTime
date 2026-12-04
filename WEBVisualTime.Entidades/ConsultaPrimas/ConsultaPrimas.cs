namespace WEBVisualTime.Entidades.ConsultaPrimas;

/// <summary>Filtros de la consulta de configuración de primas por producto.</summary>
public sealed record ConsultaPrimasFiltro(
    int Ramo,
    int Producto,
    int? Regional,
    int? NRole,
    int? NModulec,
    int? NCover,
    int? NGeographarea,
    int? NAttensystem,
    int? NAgeInit,
    int? NAgeEnd,
    string Tipo);

public sealed record OpcionConsulta(int Codigo, string Nombre);

public sealed record CatalogosConsulta(
    int? Ramo,
    int? Producto,
    List<OpcionConsulta> Ramas,
    List<OpcionConsulta> Productos,
    List<OpcionConsulta> Regionales,
    List<OpcionConsulta> Roles,
    List<OpcionConsulta> Modulos,
    List<OpcionConsulta> Coberturas,
    List<OpcionConsulta> Ambitos,
    List<OpcionConsulta> Sistemas);

/// <summary>Una fila de TAR_HEALT_PREM con las descripciones ya resueltas.</summary>
public sealed record FilaPrimaConsulta(
    int Ramo,
    string RamoDescripcion,
    int Producto,
    string ProductoDescripcion,
    DateTime Efecto,
    DateTime? Anulacion,
    int Rol,
    string RolDescripcion,
    int Modulo,
    string ModuloDescripcion,
    int Cobertura,
    string CoberturaDescripcion,
    int Ambito,
    string AmbitoDescripcion,
    int Atencion,
    string AtencionDescripcion,
    int Regional,
    string RegionalDescripcion,
    decimal CapitalInicio,
    decimal CapitalFinal,
    int AnioInicio,
    int AnioFinal,
    int Moneda,
    int EdadInicio,
    int EdadFinal,
    decimal? PrimaFemenina,
    decimal? PrimaMasculina,
    int? Usuario,
    string Tipo)
{
    public bool Vigente => Anulacion is null;
}

public interface IConsultaPrimasStore
{
    Task<CatalogosConsulta> CatalogosAsync(int? ramo, int? producto, CancellationToken ct);
    Task<PaginaPrimasConsulta> ConsultarAsync(ConsultaPrimasFiltro filtro, int pagina, int tamanoPagina, CancellationToken ct);
}

public sealed record PaginaPrimasConsulta(List<FilaPrimaConsulta> Filas, int TotalFilas);
