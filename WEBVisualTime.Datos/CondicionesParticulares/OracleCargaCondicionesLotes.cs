using System.Data;
using System.Data.Common;
using System.Text.Json;
using Microsoft.Extensions.Logging;
using Oracle.ManagedDataAccess.Client;
using WEBVisualTime.Entidades.CondicionesParticulares;

namespace WEBVisualTime.Datos.CondicionesParticulares;

public sealed partial class OracleCargaCondicionesStore
{
    private const string Lotes = "TIMETMP.NSB_TEMP_CONDICIONES_LOTE";
    private const string ColumnasLote = "ID, AUTOR, ARCHIVO, HUELLA, CREADO, REVISION_JSON, ESTADO, CONFIRMADO_POR, ACTUALIZADO, MENSAJE";

    public async Task CrearAsync(LoteCondiciones lote, CancellationToken ct)
    {
        using var connection = await AbrirAsync(ct);
        using var cmd = Comando(connection, null, $"""
            MERGE INTO {Lotes} destino USING (SELECT :id ID FROM DUAL) origen ON (destino.ID = origen.ID)
            WHEN NOT MATCHED THEN INSERT
                (ID, AUTOR, ARCHIVO, HUELLA, CREADO, REVISION_JSON, EFECTO, FILAS, HAY_CONFLICTOS,
                 ESTADO, CONFIRMADO_POR, ACTUALIZADO, MENSAJE)
            VALUES (origen.ID, :autor, :archivo, :huella, :creado, :revision, :efecto, :filas, :conflictos,
                    :estado, :confirmado, :actualizado, :mensaje)
            """, Id(lote.Id), ("autor", OracleDbType.Int32, lote.Autor),
            ("archivo", OracleDbType.NVarchar2, lote.Archivo), ("huella", OracleDbType.Varchar2, lote.Huella),
            ("creado", OracleDbType.TimeStamp, lote.Creado.UtcDateTime),
            ("revision", OracleDbType.Clob, JsonSerializer.Serialize(lote.Revision)),
            Fecha("efecto", lote.Revision.Efecto), ("filas", OracleDbType.Int32, lote.Revision.Cambios.Length),
            ("conflictos", OracleDbType.Int32, lote.Revision.HayConflictos ? 1 : 0),
            ("estado", OracleDbType.Varchar2, lote.Estado.ToString()),
            ("confirmado", OracleDbType.Int32, (object?)lote.ConfirmadoPor ?? DBNull.Value),
            ("actualizado", OracleDbType.TimeStamp, (object?)lote.Actualizado?.UtcDateTime ?? DBNull.Value),
            ("mensaje", OracleDbType.NVarchar2, (object?)lote.Mensaje ?? DBNull.Value));
        await cmd.ExecuteNonQueryAsync(ct);
    }

    public async Task<IReadOnlyList<ResumenLoteCondiciones>> RecientesAsync(int usuario, CancellationToken ct)
    {
        using var connection = await AbrirAsync(ct);
        using var cmd = Comando(connection, null, $"""
            SELECT ID, ARCHIVO, EFECTO, FILAS, ESTADO, CONFIRMADO_POR FROM {Lotes}
            WHERE AUTOR = :usuario ORDER BY NVL(ACTUALIZADO, CREADO) DESC, ID DESC FETCH FIRST 30 ROWS ONLY
            """, ("usuario", OracleDbType.Int32, usuario));
        using var reader = await cmd.ExecuteReaderAsync(ct);
        var lotes = new List<ResumenLoteCondiciones>();
        while (await reader.ReadAsync(ct))
            lotes.Add(new(LeerId(reader), reader.GetString(1), reader.GetDateTime(2), reader.GetInt32(3), LeerEstado(reader, 4),
                reader.IsDBNull(5) ? null : reader.GetInt32(5)));
        return lotes;
    }

    public async Task<LoteCondiciones?> LeerAsync(Guid id, int usuario, CancellationToken ct)
    {
        using var connection = await AbrirAsync(ct);
        using var cmd = Comando(connection, null, $"""
            SELECT {ColumnasLote} FROM {Lotes} WHERE ID = :id AND AUTOR = :usuario
            """, Id(id), ("usuario", OracleDbType.Int32, usuario));
        using var reader = await cmd.ExecuteReaderAsync(ct);
        return await reader.ReadAsync(ct) ? LeerLote(reader) : null;
    }

    public async Task<bool> ActualizarRevisionAsync(Guid id, int usuario, DateTime anterior, RevisionCondiciones revision, CancellationToken ct)
    {
        using var connection = await AbrirAsync(ct);
        using var cmd = Comando(connection, null, $"""
            UPDATE {Lotes}
            SET EFECTO = :efecto, REVISION_JSON = :revision, HAY_CONFLICTOS = :conflictos,
                ACTUALIZADO = SYS_EXTRACT_UTC(SYSTIMESTAMP)
            WHERE ID = :id AND AUTOR = :usuario AND ESTADO = 'Revisada' AND EFECTO = :anterior
            """, Id(id), ("usuario", OracleDbType.Int32, usuario), Fecha("anterior", anterior),
            Fecha("efecto", revision.Efecto), ("revision", OracleDbType.Clob, JsonSerializer.Serialize(revision)),
            ("conflictos", OracleDbType.Int32, revision.HayConflictos ? 1 : 0));
        return await cmd.ExecuteNonQueryAsync(ct) == 1;
    }

    public async Task ConfirmarAsync(Guid id, int usuario, DateTime efecto, CancellationToken ct)
    {
        using var connection = await AbrirAsync(ct);
        using var cmd = Comando(connection, null, $"""
            UPDATE {Lotes} SET ESTADO = 'EnCola', CONFIRMADO_POR = :usuario, ACTUALIZADO = SYS_EXTRACT_UTC(SYSTIMESTAMP)
            WHERE ID = :id AND AUTOR = :usuario AND ESTADO = 'Revisada' AND HAY_CONFLICTOS = 0 AND EFECTO = :efecto
            """, Id(id), ("usuario", OracleDbType.Int32, usuario), Fecha("efecto", efecto));
        await cmd.ExecuteNonQueryAsync(ct);
    }

    public async Task ProcesarPendientesAsync(CancellationToken ct)
    {
        using var connection = await AbrirAsync(ct);
        var ids = new List<Guid>();
        using (var cmd = Comando(connection, null, $"""
            SELECT ID FROM {Lotes} WHERE ESTADO = 'EnCola' ORDER BY ACTUALIZADO, ID
            """))
        using (var reader = await cmd.ExecuteReaderAsync(ct))
            while (await reader.ReadAsync(ct))
                ids.Add(LeerId(reader));

        foreach (var id in ids)
        {
            ct.ThrowIfCancellationRequested();
            try { await ProcesarAsync(connection, id, ct); }
            catch (Exception ex) when (!ct.IsCancellationRequested)
            {
                logger.LogWarning(ex, "Se reintentará la publicación del lote de condiciones {Lote}.", id);
                if (connection.State != ConnectionState.Open)
                    break;
            }
        }
    }

    private async Task ProcesarAsync(OracleConnection connection, Guid id, CancellationToken ct)
    {
        using var tx = connection.BeginTransaction(IsolationLevel.ReadCommitted);
        LoteCondiciones lote;
        using (var cmd = Comando(connection, tx, $"""
            SELECT {ColumnasLote} FROM {Lotes} WHERE ID = :id AND ESTADO = 'EnCola' FOR UPDATE SKIP LOCKED
            """, Id(id)))
        using (var reader = await cmd.ExecuteReaderAsync(ct))
        {
            if (!await reader.ReadAsync(ct))
                return;
            lote = LeerLote(reader);
        }

        try { await PublicarLoteAsync(connection, tx, lote, ct); }
        finally { Avance.TryRemove(id, out _); }
    }

    private async Task PublicarLoteAsync(OracleConnection connection, OracleTransaction tx, LoteCondiciones lote, CancellationToken ct)
    {
        var id = lote.Id;
        var estado = EstadoCargaCondiciones.Publicada;
        string? mensaje = null;
        if (!await ExisteComprobanteAsync(connection, tx, id, ct))
        {
            if (lote.ConfirmadoPor is not int actor)
                return;
            var permisos = await seguridad.PermisosAsync(actor, ct);
            if (!permisos.Contains(new("CARGA_CONDICIONES", "VER")) ||
                !permisos.Contains(new("CARGA_CONDICIONES", "EJECUTAR")))
                return;

            using (var guardar = Comando(connection, tx, "SAVEPOINT CONDICIONES_PUBLICACION"))
                await guardar.ExecuteNonQueryAsync(ct);
            try { await PrepararPublicacionAsync(connection, tx, id, actor, lote.Revision, ct); }
            catch (Exception ex) when (!ct.IsCancellationRequested && ex is CargaCondicionesRechazadaException or
                OracleException { Number: 1 or 904 or 942 or 1031 or 1400 or 1438 or 2290 or 2291 or 12899 })
            {
                using var revertir = Comando(connection, tx, "ROLLBACK TO CONDICIONES_PUBLICACION");
                await revertir.ExecuteNonQueryAsync(ct);
                logger.LogWarning(ex, "Publicación rechazada para el lote de condiciones {Lote}.", id);
                estado = EstadoCargaCondiciones.Rechazada;
                mensaje = ex is CargaCondicionesRechazadaException ? ex.Message
                    : "La base de datos rechazó el lote. Consulte a soporte con el identificador del lote.";
            }
        }

        using var terminar = Comando(connection, tx, $"""
            UPDATE {Lotes} SET ESTADO = :estado, MENSAJE = :mensaje, ACTUALIZADO = SYS_EXTRACT_UTC(SYSTIMESTAMP)
            WHERE ID = :id
            """, Id(id), ("estado", OracleDbType.Varchar2, estado.ToString()),
            ("mensaje", OracleDbType.NVarchar2, (object?)mensaje ?? DBNull.Value));
        await terminar.ExecuteNonQueryAsync(ct);
        tx.Commit();
    }

    private static (string, OracleDbType, object) Id(Guid id) => ("id", OracleDbType.Raw, id.ToByteArray());
    private static Guid LeerId(DbDataReader reader) => new((byte[])reader.GetValue(0));
    private static EstadoCargaCondiciones LeerEstado(DbDataReader reader, int columna) =>
        Enum.Parse<EstadoCargaCondiciones>(reader.GetString(columna));

    private static DateTimeOffset LeerUtc(DbDataReader reader, int columna) =>
        new(DateTime.SpecifyKind(reader.GetDateTime(columna), DateTimeKind.Utc));

    private static LoteCondiciones LeerLote(DbDataReader reader) => new(
        LeerId(reader), reader.GetInt32(1), reader.GetString(2), reader.GetString(3), LeerUtc(reader, 4),
        JsonSerializer.Deserialize<RevisionCondiciones>(reader.GetString(5))
            ?? throw new InvalidDataException("El lote no contiene una revisión válida."),
        LeerEstado(reader, 6), reader.IsDBNull(7) ? null : reader.GetInt32(7),
        reader.IsDBNull(8) ? null : LeerUtc(reader, 8), reader.IsDBNull(9) ? null : reader.GetString(9));
}
