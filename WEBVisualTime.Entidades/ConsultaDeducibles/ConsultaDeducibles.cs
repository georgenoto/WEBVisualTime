namespace WEBVisualTime.Entidades.ConsultaDeducibles;

public sealed record OpcionDeducible(int Codigo, string? Descripcion)
{
    public string Etiqueta => string.IsNullOrWhiteSpace(Descripcion) ? Codigo.ToString() : $"{Codigo} — {Descripcion}";
}

public sealed record CatalogosDeducibles(IReadOnlyList<OpcionDeducible> Productos,
    IReadOnlyList<OpcionDeducible> Modulos, IReadOnlyList<OpcionDeducible> Definiciones,
    IReadOnlyList<OpcionDeducible> Atributos);

public sealed record FiltroDeducibles(int Producto, int? Modulo, int? TipoDefinicion, int? TipoAtributo);

public sealed record FilaDeducible(int Ramo, OpcionDeducible Producto, OpcionDeducible? Modulo,
    int? Cobertura, OpcionDeducible Definicion, string? Valor, OpcionDeducible Atributo,
    DateTime? Efecto, DateTime? Anulacion, DateTime? Actualizacion, int? Usuario, string? Requerido, string? Editable);

public sealed record PaginaDeducibles(IReadOnlyList<FilaDeducible> Filas, int Total);

public interface IConsultaDeduciblesStore
{
    Task<CatalogosDeducibles> CatalogosAsync(int? producto, CancellationToken ct);
    Task<PaginaDeducibles> ConsultarAsync(FiltroDeducibles filtro, int pagina, int tamano, CancellationToken ct);
}
