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
        fecha = fecha.Date;
        var futura = vigencias.Where(v => v.Efecto.Date > fecha).Min(v => (DateTime?)v.Efecto);
        var delDia = vigencias.Where(v => v.Efecto.Date == fecha).ToArray();
        var anteriores = vigencias.Where(v => v.Efecto.Date < fecha && (v.Cierre is null || v.Cierre?.Date > fecha)).ToArray();
        var vigenteHoy = delDia.FirstOrDefault(v => v.Cierre is null || v.Cierre?.Date > fecha);
        var vigente = vigenteHoy ?? anteriores.FirstOrDefault();
        var conflicto = futura.HasValue ? $"Existe una vigencia posterior del {futura:dd/MM/yyyy}."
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

public enum EstadoCargaCondiciones { Revisada, EnCola, Publicando, Publicada, Rechazada }

public sealed record LoteCondiciones(Guid Id, int Autor, string Archivo, string Huella, DateTimeOffset Creado,
    RevisionCondiciones Revision, EstadoCargaCondiciones Estado = EstadoCargaCondiciones.Revisada,
    int? ConfirmadoPor = null, DateTimeOffset? Actualizado = null, string? Mensaje = null);

public sealed record ResumenLoteCondiciones(Guid Id, string Archivo, DateTime Efecto, int Filas, EstadoCargaCondiciones Estado,
    int? ConfirmadoPor = null);

public interface ICargaCondicionesStore
{
    int? PasosCompletados(Guid id) => null;
    Task<RevisionCondiciones> RevisarAsync(IReadOnlyList<FilaCondicion> filas, DateTime fecha, CancellationToken ct);
    Task CrearAsync(LoteCondiciones lote, CancellationToken ct);
    Task<IReadOnlyList<ResumenLoteCondiciones>> RecientesAsync(int usuario, CancellationToken ct);
    Task<LoteCondiciones?> LeerAsync(Guid id, int usuario, CancellationToken ct);
    Task<bool> ActualizarRevisionAsync(Guid id, int usuario, DateTime anterior, RevisionCondiciones revision, CancellationToken ct);
    Task ConfirmarAsync(Guid id, int usuario, DateTime efecto, CancellationToken ct);
    Task ProcesarPendientesAsync(CancellationToken ct);
}
