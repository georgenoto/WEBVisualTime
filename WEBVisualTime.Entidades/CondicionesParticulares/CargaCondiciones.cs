namespace WEBVisualTime.Entidades.CondicionesParticulares;

public sealed record FilaCondicion(int Fila, int Producto, int Modulo, int Condicion, string ValorOriginal, string Valor);
public sealed record VigenciaCondicion(DateTime Efecto, DateTime? Cierre, string? Valor, int? Atributo,
    string? Requerida, string? Deshabilitada, int? Usuario, DateTime? Modificacion);
public sealed record CambioCondicion(FilaCondicion Entrada, VigenciaCondicion? Actual, VigenciaCondicion? Cerrar,
    VigenciaCondicion? DelDia, string Accion, string? Conflicto);
public sealed record RevisionCondiciones(DateTime Efecto, CambioCondicion[] Cambios)
{
    public bool HayConflictos => Cambios.Any(cambio => cambio.Conflicto is not null);
}

public static class VigenciasCondiciones
{
    public static CambioCondicion Revisar(FilaCondicion fila, DateTime fecha, IReadOnlyList<VigenciaCondicion> vigencias)
    {
        var futuras = vigencias.Any(v => v.Efecto > fecha);
        var delDia = vigencias.Where(v => v.Efecto == fecha).ToArray();
        var anteriores = vigencias.Where(v => v.Efecto < fecha && (v.Cierre is null || v.Cierre > fecha)).ToArray();
        var vigenteHoy = delDia.FirstOrDefault(v => v.Cierre is null || v.Cierre > fecha);
        var vigente = vigenteHoy ?? anteriores.FirstOrDefault();
        var conflicto = futuras ? "Existe una vigencia futura o con hora en la fecha de efecto."
            : delDia.Length > 1 || anteriores.Length > 1 || (vigenteHoy is not null && anteriores.Length != 0) ? "Hay más de una vigencia aplicable."
            : null;
        if (conflicto is not null)
            return new(fila, vigente, null, delDia.FirstOrDefault(), "Conflicto", conflicto);

        var hoy = delDia.SingleOrDefault();
        var cerrar = anteriores.SingleOrDefault();
        var accion = hoy is null ? "Insertar"
            : hoy.Cierre is null && hoy.Valor == fila.Valor && hoy.Atributo == 2 &&
                hoy.Requerida == "1" && hoy.Deshabilitada == "2" ? "Sin cambio"
            : "Actualizar";
        return new(fila, vigente, cerrar, hoy, accion, null);
    }
}

public sealed class CargaCondicionesRechazadaException(string mensaje, Exception? causa = null) : Exception(mensaje, causa);

public interface ICargaCondicionesStore
{
    Task<RevisionCondiciones> RevisarAsync(IReadOnlyList<FilaCondicion> filas, CancellationToken ct);
    Task PublicarAsync(Guid id, int actor, RevisionCondiciones revision, CancellationToken ct);
}
