using System.Data.Common;
using Microsoft.EntityFrameworkCore;
using Oracle.ManagedDataAccess.Client;
using WEBVisualTime.Entidades.ConsultaPrimas;

namespace WEBVisualTime.Datos.ConsultaPrimas;

/// <summary>
/// Consulta de solo lectura de la configuración de primas. Los catálogos se agrupan
/// antes de unirse para que las versiones de LIFE_COVER/TAB_MODUL no dupliquen filas.
/// </summary>
public sealed class OracleConsultaPrimasStore(AppDbContext db) : IConsultaPrimasStore
{
    const string Orden = """
        THP.DEFFECDATE DESC, THP.NOFFICE, THP.NMODULEC, THP.NCOVER, THP.NROLE,
        THP.NGEOGRAPHAREA, THP.NATTENSYSTEM, THP.NCAPITAL_INIT, THP.NCAPITAL_END,
        THP.NCURRENCY, THP.NAGE_INIT, THP.NAGE_END
        """;

    const string Filtros = """
        WHERE THP.NBRANCH = :ramo
          AND THP.NPRODUCT = :producto
          AND (:regional IS NULL OR THP.NOFFICE = :regional)
          AND (:nrole IS NULL OR THP.NROLE = :nrole)
          AND (:nmodulec IS NULL OR THP.NMODULEC = :nmodulec)
          AND (:ncover IS NULL OR THP.NCOVER = :ncover)
          AND (:ngeographarea IS NULL OR THP.NGEOGRAPHAREA = :ngeographarea)
          AND (:nattensystem IS NULL OR THP.NATTENSYSTEM = :nattensystem)
          AND (:nageinit IS NULL OR THP.NAGE_INIT = :nageinit)
          AND (:nageend IS NULL OR THP.NAGE_END = :nageend)
          AND ((:tipo = 'NUEVA' AND THP.NPOLICY_YEAR_INIT = 1 AND THP.NPOLICY_YEAR_END = 1)
            OR (:tipo = 'RENOVADA' AND THP.NPOLICY_YEAR_INIT = 2 AND THP.NPOLICY_YEAR_END = 99))
        """;

    // El conteo y la página se obtienen de la misma consulta antes de unir las descripciones.
    const string TarifasPaginadas = $"""
        WITH NUMERADAS AS (
            SELECT THP.*, COUNT(*) OVER () TOTAL_FILAS,
                   ROW_NUMBER() OVER (ORDER BY {Orden}) NUM_FILA
              FROM INSUDB.TAR_HEALT_PREM THP
              {Filtros}
        ), TARIFAS AS (
            SELECT *
              FROM NUMERADAS
             WHERE CEIL(NUM_FILA / :tamano) = LEAST(:pagina, CEIL(TOTAL_FILAS / :tamano))
        )
        """;

    const string TodasLasTarifas = $"""
        WITH TARIFAS AS (
            SELECT THP.*, 0 TOTAL_FILAS
              FROM INSUDB.TAR_HEALT_PREM THP
              {Filtros}
        )
        """;

    const string Select = $"""
        SELECT THP.NBRANCH RAMO,
               TRIM(RAM.SDESCRIPT) RAMO_DESC,
               THP.NPRODUCT PRODUCTO,
               TRIM(PROD.SDESCRIPT) PRODUCTO_DESC,
               THP.DEFFECDATE EFECTO,
               THP.DNULLDATE ANULACION,
               THP.NROLE ROL,
               TRIM(ROL.SDESCRIPT) ROL_DESC,
               THP.NMODULEC MODULO,
               TRIM(MDL.SDESCRIPT) MODULO_DESC,
               THP.NCOVER COBERTURA,
               TRIM(COV.SDESCRIPT) COBERTURA_DESC,
               THP.NGEOGRAPHAREA AMBITO,
               TRIM(GEO.SDESCRIPT) AMBITO_DESC,
               THP.NATTENSYSTEM ATENCION,
               TRIM(ATE.SDESCRIPT) ATENCION_DESC,
               THP.NOFFICE REGIONAL,
               TRIM(REG.SDESCRIPT) REGIONAL_DESC,
               THP.NCAPITAL_INIT CAPITAL_INI,
               THP.NCAPITAL_END CAPITAL_FIN,
               THP.NPOLICY_YEAR_INIT ANIO_INI,
               THP.NPOLICY_YEAR_END ANIO_FIN,
               THP.NCURRENCY MONEDA,
               THP.NAGE_INIT EDAD_INI,
               THP.NAGE_END EDAD_FIN,
               THP.NAMOUNTF PRIMA_F,
               THP.NAMOUNTM PRIMA_M,
               THP.NUSERCODE USUARIO,
               THP.TOTAL_FILAS,
               CASE WHEN THP.NPOLICY_YEAR_INIT = 1 AND THP.NPOLICY_YEAR_END = 1 THEN 'NUEVA'
                    WHEN THP.NPOLICY_YEAR_INIT = 2 AND THP.NPOLICY_YEAR_END = 99 THEN 'RENOVADA'
                    ELSE 'OTRA' END TIPO
        FROM TARIFAS THP
        LEFT JOIN (SELECT NBRANCH, MAX(TRIM(SDESCRIPT)) SDESCRIPT FROM INSUDB.TABLE10 GROUP BY NBRANCH) RAM
               ON RAM.NBRANCH = THP.NBRANCH
        LEFT JOIN (SELECT NBRANCH, NPRODUCT, MAX(TRIM(SDESCRIPT)) SDESCRIPT FROM INSUDB.PRODMASTER GROUP BY NBRANCH, NPRODUCT) PROD
               ON PROD.NBRANCH = THP.NBRANCH AND PROD.NPRODUCT = THP.NPRODUCT
        LEFT JOIN (SELECT NROLE, MAX(TRIM(SDESCRIPT)) SDESCRIPT FROM INSUDB.TABLE12 GROUP BY NROLE) ROL
               ON ROL.NROLE = THP.NROLE
        LEFT JOIN (SELECT NBRANCH, NPRODUCT, NMODULEC, MAX(TRIM(SDESCRIPT)) SDESCRIPT
                     FROM INSUDB.TAB_MODUL GROUP BY NBRANCH, NPRODUCT, NMODULEC) MDL
               ON MDL.NBRANCH = THP.NBRANCH AND MDL.NPRODUCT = THP.NPRODUCT AND MDL.NMODULEC = THP.NMODULEC
        LEFT JOIN (SELECT LC.NBRANCH, LC.NPRODUCT, LC.NMODULEC, LC.NCOVER, MAX(TRIM(TL.SDESCRIPT)) SDESCRIPT
                     FROM INSUDB.LIFE_COVER LC
                     LEFT JOIN INSUDB.TAB_LIFCOV TL ON TL.NCOVERGEN = LC.NCOVERGEN
                    GROUP BY LC.NBRANCH, LC.NPRODUCT, LC.NMODULEC, LC.NCOVER) COV
               ON COV.NBRANCH = THP.NBRANCH AND COV.NPRODUCT = THP.NPRODUCT
              AND COV.NMODULEC = THP.NMODULEC AND COV.NCOVER = THP.NCOVER
        LEFT JOIN (SELECT NGEOGRAPHAREA, MAX(TRIM(SDESCRIPT)) SDESCRIPT FROM INSUDB.TABLE9214 GROUP BY NGEOGRAPHAREA) GEO
               ON GEO.NGEOGRAPHAREA = THP.NGEOGRAPHAREA
        LEFT JOIN (SELECT NATTENSYSTEM, MAX(TRIM(SDESCRIPT)) SDESCRIPT FROM INSUDB.TABLE9215 GROUP BY NATTENSYSTEM) ATE
               ON ATE.NATTENSYSTEM = THP.NATTENSYSTEM
        LEFT JOIN (SELECT NOFFICE, MAX(TRIM(SDESCRIPT)) SDESCRIPT FROM INSUDB.TABLE9 GROUP BY NOFFICE) REG
               ON REG.NOFFICE = THP.NOFFICE
        ORDER BY {Orden}
        """;

    async Task<OracleConnection> Open(CancellationToken ct)
    {
        var c = new OracleConnection(db.Database.GetConnectionString());
        try { await c.OpenAsync(ct); return c; } catch { await c.DisposeAsync(); throw; }
    }

    static OracleCommand Command(OracleConnection c, string sql, params (string Name, object? Value)[] args)
    {
        var cmd = c.CreateCommand();
        cmd.BindByName = true;
        cmd.CommandText = sql;
        cmd.CommandTimeout = 120;
        foreach (var (name, value) in args)
        {
            var p = cmd.Parameters.Add(name, value switch
            {
                string => OracleDbType.Varchar2,
                DateTime => OracleDbType.Date,
                decimal => OracleDbType.Decimal,
                int or long or null => OracleDbType.Int64,
                _ => OracleDbType.Varchar2
            });
            p.Value = value ?? DBNull.Value;
        }
        return cmd;
    }

    static string Text(DbDataReader r, string alias) => r[alias] as string ?? "";
    static decimal? Num(object value) => value is DBNull ? null : Convert.ToDecimal(value);
    static int? Int(object value) => value is DBNull ? null : Convert.ToInt32(value);

    public async Task<CatalogosConsulta> CatalogosAsync(int? ramo, int? producto, CancellationToken ct)
    {
        using var c = await Open(ct);

        async Task<List<OpcionConsulta>> Read(string sql, params (string, object?)[] args)
        {
            using var cmd = Command(c, sql, args);
            using var r = await cmd.ExecuteReaderAsync(ct);
            var list = new List<OpcionConsulta>();
            while (await r.ReadAsync(ct))
                list.Add(new(Convert.ToInt32(r.GetValue(0)), r.IsDBNull(1) ? "" : r.GetString(1)));
            return list;
        }

        var ramas = await Read("SELECT NBRANCH, MAX(TRIM(SDESCRIPT)) FROM INSUDB.TABLE10 GROUP BY NBRANCH ORDER BY NBRANCH");
        ramo ??= (ramas.Find(x => x.Codigo == 5) ?? ramas.FirstOrDefault())?.Codigo;
        var productos = ramo is null
            ? []
            : await Read("SELECT NPRODUCT, MAX(TRIM(SDESCRIPT)) FROM INSUDB.PRODMASTER WHERE NBRANCH=:ramo GROUP BY NPRODUCT ORDER BY NPRODUCT", ("ramo", ramo));
        producto ??= productos.FirstOrDefault()?.Codigo;
        var regionales = await Read("SELECT NOFFICE, MAX(TRIM(SDESCRIPT)) FROM INSUDB.TABLE9 GROUP BY NOFFICE ORDER BY NOFFICE");
        var roles = await Read("SELECT NROLE, MAX(TRIM(SDESCRIPT)) FROM INSUDB.TABLE12 GROUP BY NROLE ORDER BY NROLE");
        var modulos = ramo is int r && producto is int p
            ? await Read("""
                SELECT TM.NMODULEC, MAX(TRIM(TM.SDESCRIPT))
                  FROM INSUDB.TAB_MODUL TM
                 WHERE TM.NBRANCH = :ramo
                   AND TM.NPRODUCT = :producto
                   AND (TM.DNULLDATE IS NULL OR TM.DNULLDATE > SYSDATE)
                   AND (TRIM(TM.SVIGEN) IS NULL OR UPPER(TRIM(TM.SVIGEN)) NOT IN ('N', 'NO', '0'))
                 GROUP BY TM.NMODULEC
                 ORDER BY TM.NMODULEC
                """, ("ramo", r), ("producto", p))
            : [];
        var coberturas = await Read("""
            SELECT LC.NCOVER, MAX(TRIM(TL.SDESCRIPT))
              FROM INSUDB.LIFE_COVER LC
              LEFT JOIN INSUDB.TAB_LIFCOV TL ON TL.NCOVERGEN = LC.NCOVERGEN
             WHERE (:ramo IS NULL OR LC.NBRANCH = :ramo)
               AND (:producto IS NULL OR LC.NPRODUCT = :producto)
             GROUP BY LC.NCOVER ORDER BY LC.NCOVER
            """, ("ramo", ramo), ("producto", producto));
        var ambitos = await Read("SELECT NGEOGRAPHAREA, MAX(TRIM(SDESCRIPT)) FROM INSUDB.TABLE9214 GROUP BY NGEOGRAPHAREA ORDER BY NGEOGRAPHAREA");
        var sistemas = await Read("SELECT NATTENSYSTEM, MAX(TRIM(SDESCRIPT)) FROM INSUDB.TABLE9215 GROUP BY NATTENSYSTEM ORDER BY NATTENSYSTEM");

        return new(ramo, producto, ramas, productos, regionales, roles, modulos, coberturas, ambitos, sistemas);
    }

    public async Task<PaginaPrimasConsulta> ConsultarAsync(
        ConsultaPrimasFiltro filtro, int pagina, int tamanoPagina, CancellationToken ct)
    {
        var paginado = tamanoPagina > 0;
        var sql = (paginado ? TarifasPaginadas : TodasLasTarifas) + "\n" + Select;
        using var c = await Open(ct);
        using var cmd = Command(c, sql,
            ("ramo", filtro.Ramo), ("producto", filtro.Producto),
            ("regional", filtro.Regional),
            ("nrole", filtro.NRole), ("nmodulec", filtro.NModulec),
            ("ncover", filtro.NCover), ("ngeographarea", filtro.NGeographarea),
            ("nattensystem", filtro.NAttensystem),
            ("nageinit", filtro.NAgeInit), ("nageend", filtro.NAgeEnd),
            ("tipo", filtro.Tipo));
        if (paginado)
        {
            cmd.Parameters.Add("pagina", OracleDbType.Int32).Value = pagina;
            cmd.Parameters.Add("tamano", OracleDbType.Int32).Value = tamanoPagina;
        }
        using var r = await cmd.ExecuteReaderAsync(ct);
        var filas = new List<FilaPrimaConsulta>();
        var total = 0;
        while (await r.ReadAsync(ct))
        {
            if (paginado && filas.Count == 0)
                total = Convert.ToInt32(r["TOTAL_FILAS"]);

            filas.Add(new(
                Convert.ToInt32(r["RAMO"]), Text(r, "RAMO_DESC"),
                Convert.ToInt32(r["PRODUCTO"]), Text(r, "PRODUCTO_DESC"),
                Convert.ToDateTime(r["EFECTO"]), r["ANULACION"] is DateTime anulacion ? anulacion : null,
                Convert.ToInt32(r["ROL"]), Text(r, "ROL_DESC"),
                Convert.ToInt32(r["MODULO"]), Text(r, "MODULO_DESC"),
                Convert.ToInt32(r["COBERTURA"]), Text(r, "COBERTURA_DESC"),
                Convert.ToInt32(r["AMBITO"]), Text(r, "AMBITO_DESC"),
                Convert.ToInt32(r["ATENCION"]), Text(r, "ATENCION_DESC"),
                Convert.ToInt32(r["REGIONAL"]), Text(r, "REGIONAL_DESC"),
                Convert.ToDecimal(r["CAPITAL_INI"]), Convert.ToDecimal(r["CAPITAL_FIN"]),
                Convert.ToInt32(r["ANIO_INI"]), Convert.ToInt32(r["ANIO_FIN"]),
                Convert.ToInt32(r["MONEDA"]), Convert.ToInt32(r["EDAD_INI"]), Convert.ToInt32(r["EDAD_FIN"]),
                Num(r["PRIMA_F"]), Num(r["PRIMA_M"]), Int(r["USUARIO"]),
                r["TIPO"] as string ?? "OTRA"));
        }
        return new(filas, paginado ? total : filas.Count);
    }
}
