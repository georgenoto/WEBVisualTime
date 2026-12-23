using System.Data.Common;
using Microsoft.EntityFrameworkCore;
using Oracle.ManagedDataAccess.Client;
using WEBVisualTime.Entidades.ConsultaDeducibles;

namespace WEBVisualTime.Datos.ConsultaDeducibles;

public sealed class OracleConsultaDeduciblesStore(AppDbContext db) : IConsultaDeduciblesStore
{
    private const string Origen = """
        FROM INSUDB.SPECIFIC_FIELD_PROD F
        INNER JOIN INSUDB.TABLE6786 D ON F.NDEFTYPE = D.NDEFTYPE
        INNER JOIN INSUDB.TABLE360 A ON F.NTYPEATTRIBUT = A.NTYPEATTRIBUT
        INNER JOIN INSUDB.PRODMASTER P ON F.NBRANCH = P.NBRANCH AND F.NPRODUCT = P.NPRODUCT
        LEFT JOIN INSUDB.TAB_MODUL M ON F.NBRANCH = M.NBRANCH AND F.NPRODUCT = M.NPRODUCT
            AND F.NMODULEC = M.NMODULEC AND M.DNULLDATE IS NULL
        WHERE F.NPRODUCT = :producto
        """;

    public async Task<CatalogosDeducibles> CatalogosAsync(int? producto, CancellationToken ct)
    {
        using var conexion = new OracleConnection(db.Database.GetConnectionString());
        await conexion.OpenAsync(ct);
        using var cmd = conexion.CreateCommand();
        cmd.BindByName = true;
        cmd.CommandText = $"""
            WITH CONFIG AS (
                SELECT DISTINCT F.NMODULEC, TRIM(M.SDESCRIPT) MODULO, F.NDEFTYPE, TRIM(D.SDESCRIPT) DEFINICION,
                       F.NTYPEATTRIBUT, TRIM(A.SDESCRIPT) ATRIBUTO
                {Origen}
            )
            SELECT 0 GRUPO, P.NPRODUCT CODIGO, MIN(TRIM(P.SDESCRIPT)) DESCRIPCION
            FROM INSUDB.PRODMASTER P
            WHERE EXISTS (SELECT 1 FROM INSUDB.SPECIFIC_FIELD_PROD F
                          WHERE F.NBRANCH = P.NBRANCH AND F.NPRODUCT = P.NPRODUCT)
            GROUP BY P.NPRODUCT
            UNION ALL
            SELECT 1, NMODULEC, MIN(MODULO) FROM CONFIG WHERE NMODULEC IS NOT NULL GROUP BY NMODULEC
            UNION ALL
            SELECT 2, NDEFTYPE, MIN(DEFINICION) FROM CONFIG GROUP BY NDEFTYPE
            UNION ALL
            SELECT 3, NTYPEATTRIBUT, MIN(ATRIBUTO) FROM CONFIG GROUP BY NTYPEATTRIBUT
            ORDER BY 1, 2
            """;
        cmd.Parameters.Add("producto", OracleDbType.Int32).Value = (object?)producto ?? DBNull.Value;
        List<OpcionDeducible>[] grupos = [[], [], [], []];
        using var reader = await cmd.ExecuteReaderAsync(ct);
        while (await reader.ReadAsync(ct))
            grupos[reader.GetInt32(0)].Add(new(reader.GetInt32(1), Texto(reader, 2)));
        return new(grupos[0], grupos[1], grupos[2], grupos[3]);
    }

    public async Task<PaginaDeducibles> ConsultarAsync(FiltroDeducibles filtro, int pagina, int tamano, CancellationToken ct)
    {
        using var conexion = new OracleConnection(db.Database.GetConnectionString());
        await conexion.OpenAsync(ct);
        using var cmd = conexion.CreateCommand();
        cmd.BindByName = true;
        cmd.CommandTimeout = 120;
        cmd.CommandText = $"""
            WITH DATOS AS (
                SELECT F.NBRANCH, F.NPRODUCT, TRIM(P.SDESCRIPT) PRODUCTO,
                       F.NMODULEC, TRIM(M.SDESCRIPT) MODULO, F.NCOVER, F.NDEFTYPE,
                       TRIM(D.SDESCRIPT) TIPO_DEFINICION, F.SVALUE, F.NTYPEATTRIBUT,
                       TRIM(A.SDESCRIPT) TIPO_ATRIBUTO, F.DEFFECDATE, F.DNULLDATE,
                       F.DCOMPDATE, F.NUSERCODE, F.SREQUIRE, F.SDISABLE,
                       COUNT(*) OVER () TOTAL,
                       ROW_NUMBER() OVER (ORDER BY F.NBRANCH, F.NMODULEC, F.NDEFTYPE, F.NCOVER,
                           F.NTYPEATTRIBUT, F.DEFFECDATE DESC, F.ROWID, M.ROWID) NUM_FILA
                {Origen}
                  AND (:modulo IS NULL OR F.NMODULEC = :modulo)
                  AND (:definicion IS NULL OR F.NDEFTYPE = :definicion)
                  AND (:atributo IS NULL OR F.NTYPEATTRIBUT = :atributo)
            )
            SELECT * FROM DATOS
            WHERE CEIL(NUM_FILA / :tamano) = LEAST(:pagina, CEIL(TOTAL / :tamano))
            ORDER BY NUM_FILA
            """;
        void Parametro(string nombre, int? valor) =>
            cmd.Parameters.Add(nombre, OracleDbType.Int32).Value = (object?)valor ?? DBNull.Value;
        Parametro("producto", filtro.Producto);
        Parametro("modulo", filtro.Modulo);
        Parametro("definicion", filtro.TipoDefinicion);
        Parametro("atributo", filtro.TipoAtributo);
        Parametro("pagina", pagina);
        Parametro("tamano", tamano);
        using var r = await cmd.ExecuteReaderAsync(ct);
        var filas = new List<FilaDeducible>();
        var total = 0;
        int? Numero(int i) => r.IsDBNull(i) ? null : r.GetInt32(i);
        DateTime? Fecha(int i) => r.IsDBNull(i) ? null : r.GetDateTime(i);
        while (await r.ReadAsync(ct))
        {
            total = r.GetInt32(17);
            filas.Add(new(r.GetInt32(0), new(r.GetInt32(1), Texto(r, 2)),
                Numero(3) is int modulo ? new OpcionDeducible(modulo, Texto(r, 4)) : null,
                Numero(5), new(r.GetInt32(6), Texto(r, 7)), Texto(r, 8), new(r.GetInt32(9), Texto(r, 10)),
                Fecha(11), Fecha(12), Fecha(13), Numero(14), Texto(r, 15), Texto(r, 16)));
        }
        return new(filas, total);
    }

    private static string? Texto(DbDataReader reader, int i) => reader.IsDBNull(i) ? null : reader.GetValue(i).ToString();
}
