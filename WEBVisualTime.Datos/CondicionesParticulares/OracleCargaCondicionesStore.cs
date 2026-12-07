using System.Data;
using Microsoft.EntityFrameworkCore;
using Oracle.ManagedDataAccess.Client;
using WEBVisualTime.Entidades.CondicionesParticulares;

namespace WEBVisualTime.Datos.CondicionesParticulares;

public sealed class OracleCargaCondicionesStore(AppDbContext db) : ICargaCondicionesStore
{
    private const string Tabla = "INSUDB.SPECIFIC_FIELD_PROD";
    private const string Clave = "NBRANCH = 5 AND NCOVER = 0 AND NPRODUCT = :producto AND NMODULEC = :modulo AND NDEFTYPE = :condicion";
    private const string Evento = "CARGA_CONDICIONES_PARTICULARES";

    public async Task<RevisionCondiciones> RevisarAsync(IReadOnlyList<FilaCondicion> filas, CancellationToken ct)
    {
        using var connection = await AbrirAsync(ct);
        return await RevisarAsync(connection, null, filas, ct);
    }

    public async Task PublicarAsync(Guid id, int actor, RevisionCondiciones revision, CancellationToken ct)
    {
        using var connection = await AbrirAsync(ct);
        using var tx = connection.BeginTransaction(IsolationLevel.ReadCommitted);
        bool preparado;
        try
        {
            preparado = await PrepararPublicacionAsync(connection, tx, id, actor, revision, ct);
        }
        catch (OracleException ex) when (!ct.IsCancellationRequested && ex.Number is 1 or 904 or 942 or 1031 or 1400 or 1438 or 2290 or 2291 or 12899)
        {
            throw new CargaCondicionesRechazadaException(
                "La base de datos rechazó el lote. Consulte a soporte con el identificador del lote.", ex);
        }

        // Un error durante COMMIT requiere comprobar el recibo al reintentar.
        if (preparado)
            tx.Commit();
    }

    private static async Task<bool> PrepararPublicacionAsync(OracleConnection connection, OracleTransaction tx,
        Guid id, int actor, RevisionCondiciones revision, CancellationToken ct)
    {
        // Serializa escritores, incluso cuando aún no existe la combinación en destino.
        using (var bloqueo = Comando(connection, tx, $"LOCK TABLE {Tabla} IN SHARE ROW EXCLUSIVE MODE NOWAIT"))
            await bloqueo.ExecuteNonQueryAsync(ct);

        // La auditoría existente es el comprobante durable del COMMIT, incluso tras un reinicio.
        using (var comprobante = Comando(connection, tx, """
            SELECT 1 FROM TIMETMP.NSB_SEG_AUDITORIA WHERE ID = :id AND EVENTO = :evento
            """, ("id", OracleDbType.Raw, id.ToByteArray()), ("evento", OracleDbType.Varchar2, Evento)))
        {
            if (await comprobante.ExecuteScalarAsync(ct) is not null)
                return false;
        }

        var actual = await RevisarAsync(connection, tx, revision.Cambios.Select(c => c.Entrada).ToArray(), ct);
        if (actual.Efecto != revision.Efecto || actual.HayConflictos || !actual.Cambios.SequenceEqual(revision.Cambios))
            throw new CargaCondicionesRechazadaException("La fecha de Oracle o las condiciones cambiaron desde la revisión. Vuelva a cargar el archivo para revisar el estado actual.");

        foreach (var cambio in actual.Cambios)
        {
            if (cambio.Cerrar is not null)
                await EscribirUnaAsync(connection, tx, $"""
                    UPDATE {Tabla} SET DNULLDATE = :efecto
                    WHERE {Clave} AND DEFFECDATE = :anterior
                    """, cambio.Entrada, ct, Fecha("efecto", actual.Efecto), Fecha("anterior", cambio.Cerrar.Efecto));
            if (cambio.Accion == "Sin cambio")
                continue;
            var sql = cambio.DelDia is not null
                ? $"""
                    UPDATE {Tabla} SET SVALUE = :valor, NTYPEATTRIBUT = 2, DNULLDATE = NULL,
                        DCOMPDATE = SYSDATE, NUSERCODE = 1, SREQUIRE = '1', SDISABLE = '2'
                    WHERE {Clave} AND DEFFECDATE = :efecto
                    """
                : $"""
                    INSERT INTO {Tabla} (NBRANCH, NPRODUCT, NMODULEC, NCOVER, NDEFTYPE, SVALUE,
                        NTYPEATTRIBUT, DEFFECDATE, DNULLDATE, DCOMPDATE, NUSERCODE, SREQUIRE, SDISABLE)
                    VALUES (5, :producto, :modulo, 0, :condicion, :valor, 2, :efecto, NULL, SYSDATE, 1, '1', '2')
                    """;
            await EscribirUnaAsync(connection, tx, sql, cambio.Entrada, ct,
                Fecha("efecto", actual.Efecto), ("valor", OracleDbType.Varchar2, cambio.Entrada.Valor));
        }

        var conciliacion = await RevisarAsync(connection, tx, revision.Cambios.Select(c => c.Entrada).ToArray(), ct);
        if (conciliacion.Efecto != actual.Efecto || conciliacion.Cambios.Any(c => c.Accion != "Sin cambio" || c.Cerrar is not null))
            throw new CargaCondicionesRechazadaException("Oracle no confirmó el estado final de las condiciones. Se revirtió el lote.");

        using var auditoria = Comando(connection, tx, """
            INSERT INTO TIMETMP.NSB_SEG_AUDITORIA (ID, ACTOR_USERID, EJECUTOR_BD, EVENTO, OBJETO, CLAVE_OBJETO)
            VALUES (:id, :actor, SYS_CONTEXT('USERENV','SESSION_USER'), :evento, 'SPECIFIC_FIELD_PROD', :clave)
            """, ("id", OracleDbType.Raw, id.ToByteArray()), ("actor", OracleDbType.Int32, actor),
            ("evento", OracleDbType.Varchar2, Evento), ("clave", OracleDbType.Varchar2, id.ToString("N")));
        await auditoria.ExecuteNonQueryAsync(ct);
        return true;
    }

    private static async Task<RevisionCondiciones> RevisarAsync(OracleConnection connection, OracleTransaction? tx,
        IReadOnlyList<FilaCondicion> filas, CancellationToken ct)
    {
        using var fecha = Comando(connection, tx, "SELECT TRUNC(SYSDATE) FROM DUAL");
        var efecto = (DateTime)(await fecha.ExecuteScalarAsync(ct))!;
        using var definicion = Comando(connection, tx, """
            SELECT CHAR_USED, CHAR_LENGTH, DATA_LENGTH FROM ALL_TAB_COLUMNS
            WHERE OWNER = 'INSUDB' AND TABLE_NAME = 'SPECIFIC_FIELD_PROD' AND COLUMN_NAME = 'SVALUE'
            """);
        string? unidad;
        int limiteCaracteres;
        int limiteBytes;
        using (var dato = await definicion.ExecuteReaderAsync(ct))
        {
            if (!await dato.ReadAsync(ct))
                throw new CargaCondicionesRechazadaException("Oracle no expone la definición de SPECIFIC_FIELD_PROD.SVALUE a la cuenta de la aplicación.");
            unidad = dato.IsDBNull(0) ? null : dato.GetString(0);
            limiteCaracteres = dato.GetInt32(1);
            limiteBytes = dato.GetInt32(2);
        }
        var cambios = new List<CambioCondicion>(filas.Count);
        foreach (var fila in filas)
        {
            using var longitud = Comando(connection, tx, "SELECT LENGTH(:valor), LENGTHB(:valor) FROM DUAL",
                ("valor", OracleDbType.Varchar2, fila.Valor));
            bool excede;
            using (var tamano = await longitud.ExecuteReaderAsync(ct))
            {
                await tamano.ReadAsync(ct);
                excede = tamano.IsDBNull(0) || tamano.GetInt32(1) > limiteBytes ||
                    unidad == "C" && tamano.GetInt32(0) > limiteCaracteres;
            }
            if (excede)
            {
                cambios.Add(new(fila, null, null, null, "Conflicto", "El valor excede el tamaño admitido por SVALUE en Oracle."));
                continue;
            }

            var vigencias = new List<VigenciaCondicion>();
            using var consulta = Comando(connection, tx, $"""
                SELECT DEFFECDATE, DNULLDATE, SVALUE, NTYPEATTRIBUT, SREQUIRE, SDISABLE, NUSERCODE, DCOMPDATE
                FROM {Tabla}
                WHERE {Clave} AND (DEFFECDATE >= :efecto OR DNULLDATE IS NULL OR DNULLDATE > :efecto)
                ORDER BY DEFFECDATE
                """, [.. ParametrosClave(fila), Fecha("efecto", efecto)]);
            using var reader = await consulta.ExecuteReaderAsync(ct);
            while (await reader.ReadAsync(ct))
                vigencias.Add(new(reader.GetDateTime(0), reader.IsDBNull(1) ? null : reader.GetDateTime(1),
                    reader.IsDBNull(2) ? null : reader.GetString(2), reader.IsDBNull(3) ? null : reader.GetInt32(3),
                    reader.IsDBNull(4) ? null : reader.GetString(4), reader.IsDBNull(5) ? null : reader.GetString(5),
                    reader.IsDBNull(6) ? null : reader.GetInt32(6), reader.IsDBNull(7) ? null : reader.GetDateTime(7)));
            cambios.Add(VigenciasCondiciones.Revisar(fila, efecto, vigencias));
        }
        return new(efecto, cambios.ToArray());
    }

    private async Task<OracleConnection> AbrirAsync(CancellationToken ct)
    {
        var connection = new OracleConnection(db.Database.GetConnectionString());
        try
        {
            await connection.OpenAsync(ct);
            return connection;
        }
        catch
        {
            connection.Dispose();
            throw;
        }
    }

    private static (string, OracleDbType, object)[] ParametrosClave(FilaCondicion fila) =>
        [("producto", OracleDbType.Int32, fila.Producto), ("modulo", OracleDbType.Int32, fila.Modulo),
         ("condicion", OracleDbType.Int32, fila.Condicion)];

    private static (string, OracleDbType, object) Fecha(string nombre, DateTime valor) =>
        (nombre, OracleDbType.Date, valor);

    private static async Task EscribirUnaAsync(OracleConnection connection, OracleTransaction tx, string sql,
        FilaCondicion fila, CancellationToken ct, params (string, OracleDbType, object)[] parametros)
    {
        using var cmd = Comando(connection, tx, sql, [.. ParametrosClave(fila), .. parametros]);
        if (await cmd.ExecuteNonQueryAsync(ct) != 1)
            throw new CargaCondicionesRechazadaException($"Fila {fila.Fila}: Oracle no modificó exactamente una fila.");
    }

    private static OracleCommand Comando(OracleConnection connection, OracleTransaction? tx, string sql,
        params (string Nombre, OracleDbType Tipo, object Valor)[] parametros)
    {
        var cmd = connection.CreateCommand();
        cmd.Transaction = tx;
        cmd.BindByName = true;
        cmd.CommandText = sql;
        cmd.CommandTimeout = 30;
        foreach (var (nombre, tipo, valor) in parametros)
            cmd.Parameters.Add(nombre, tipo).Value = valor;
        return cmd;
    }
}
