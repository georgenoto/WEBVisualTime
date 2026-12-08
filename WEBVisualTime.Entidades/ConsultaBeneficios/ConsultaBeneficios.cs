namespace WEBVisualTime.Entidades.ConsultaBeneficios;

public sealed record FiltroBeneficios(
    int Ramo, int Producto, int? Modulo, int? Cobertura, int? Beneficio, int? Categoria,
    int? Rol, int? Prestador, int? Sistema, int? Edad, DateOnly Fecha, bool Historico);

public sealed record OpcionBeneficio(int Codigo, string? Descripcion)
{
    public string Etiqueta => Describir(Codigo, Descripcion)!;

    public static string? Describir(object? codigo, string? descripcion) =>
        string.IsNullOrWhiteSpace(descripcion) ? codigo?.ToString() : $"{codigo} — {descripcion}";
}

public sealed record CatalogosBeneficios(
    IReadOnlyList<OpcionBeneficio> Ramos, IReadOnlyList<OpcionBeneficio> Productos,
    IReadOnlyList<OpcionBeneficio> Modulos, IReadOnlyList<OpcionBeneficio> Coberturas,
    IReadOnlyList<OpcionBeneficio> Categorias, IReadOnlyList<OpcionBeneficio> Roles,
    IReadOnlyList<OpcionBeneficio> Prestadores, IReadOnlyList<OpcionBeneficio> Sistemas);

public sealed record CampoBeneficio(string Nombre, object? Valor);

public sealed record FilaBeneficio(
    string Modulo, string Cobertura, int Beneficio, string? Descripcion, DateTime Efecto,
    DateTime? Anulacion, string Estado, decimal? Monto, decimal? Copago,
    IReadOnlyList<CampoBeneficio> Detalle);

public sealed record PaginaBeneficios(IReadOnlyList<FilaBeneficio> Filas, int Total);

public interface IConsultaBeneficiosStore
{
    Task<CatalogosBeneficios> CatalogosAsync(int? ramo, int? producto, int? modulo, CancellationToken ct);
    Task<PaginaBeneficios> ConsultarAsync(FiltroBeneficios filtro, int pagina, int tamano, CancellationToken ct);
}
