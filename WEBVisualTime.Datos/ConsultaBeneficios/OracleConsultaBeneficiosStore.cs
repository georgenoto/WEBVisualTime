using System.Data.Common;
using Microsoft.EntityFrameworkCore;
using Oracle.ManagedDataAccess.Client;
using WEBVisualTime.Entidades.ConsultaBeneficios;

namespace WEBVisualTime.Datos.ConsultaBeneficios;

public sealed class OracleConsultaBeneficiosStore(AppDbContext db) : IConsultaBeneficiosStore
{
    private const string OpcionesProducto = """
        WITH CONFIG AS (
            SELECT NMODULEC, NCOVER, NBENEFCATEG, NROLE, NPROVIDER, NATTENSYSTEM
            FROM INSUDB.MEDBENEFITS_PROD
            WHERE NBRANCH = :ramo AND NPRODUCT = :producto
        ), COBERTURAS AS (
            SELECT CV.NCOVER,
                   CASE WHEN MIN(TRIM(TL.SDESCRIPT)) = MAX(TRIM(TL.SDESCRIPT))
                        THEN MIN(TRIM(TL.SDESCRIPT)) END DESCRIPCION
            FROM INSUDB.LIFE_COVER CV
            LEFT JOIN INSUDB.TAB_LIFCOV TL ON TL.NCOVERGEN = CV.NCOVERGEN
            WHERE CV.NBRANCH = :ramo AND CV.NPRODUCT = :producto
              AND (:modulo IS NULL OR CV.NMODULEC = :modulo)
            GROUP BY CV.NCOVER
        ), MODULOS AS (
            SELECT NMODULEC, CASE WHEN MIN(TRIM(SDESCRIPT)) = MAX(TRIM(SDESCRIPT))
                                 THEN MIN(TRIM(SDESCRIPT)) END DESCRIPCION
            FROM INSUDB.TAB_MODUL
            WHERE NBRANCH = :ramo AND NPRODUCT = :producto
            GROUP BY NMODULEC
        )
        SELECT 'MODULO' TIPO, X.NMODULEC CODIGO, M.DESCRIPCION
        FROM (SELECT DISTINCT NMODULEC FROM CONFIG) X
        LEFT JOIN MODULOS M ON M.NMODULEC = X.NMODULEC
        UNION ALL
        SELECT 'COBERTURA', X.NCOVER, C.DESCRIPCION
        FROM (SELECT DISTINCT NCOVER FROM CONFIG WHERE :modulo IS NULL OR NMODULEC = :modulo) X
        LEFT JOIN COBERTURAS C ON C.NCOVER = X.NCOVER
        UNION ALL
        SELECT 'CATEGORIA', NBENEFCATEG, NULL
        FROM CONFIG WHERE NBENEFCATEG IS NOT NULL GROUP BY NBENEFCATEG
        UNION ALL
        SELECT 'ROL', X.NROLE, TRIM(R.SDESCRIPT)
        FROM (SELECT DISTINCT NROLE FROM CONFIG WHERE NROLE IS NOT NULL) X
        LEFT JOIN INSUDB.TABLE12 R ON R.NROLE = X.NROLE
        UNION ALL
        SELECT 'PRESTADOR', X.NPROVIDER,
               COALESCE(TRIM(P.SAGENCYDESC), TRIM(C.SLEGALNAME), TRIM(C.SCLIENAME))
        FROM (SELECT DISTINCT NPROVIDER FROM CONFIG WHERE NPROVIDER IS NOT NULL) X
        LEFT JOIN INSUDB.TAB_PROVIDER P ON P.NPROVIDER = X.NPROVIDER
        LEFT JOIN INSUDB.CLIENT C ON C.SCLIENT = P.SCLIENT
        UNION ALL
        SELECT 'SISTEMA', X.NATTENSYSTEM, TRIM(S.SDESCRIPT)
        FROM (SELECT DISTINCT NATTENSYSTEM FROM CONFIG WHERE NATTENSYSTEM IS NOT NULL) X
        LEFT JOIN INSUDB.TABLE9215 S ON S.NATTENSYSTEM = X.NATTENSYSTEM
        ORDER BY 1, 2
        """;

    private const string Beneficios = """
        WITH CONFIG AS (
            SELECT B.*,
                   CASE WHEN B.DEFFECDATE >= :finDia THEN 'Futura'
                        WHEN B.DNULLDATE < :finDia THEN 'Anulada'
                        ELSE 'Vigente' END ESTADO
            FROM INSUDB.MEDBENEFITS_PROD B
            WHERE B.NBRANCH = :ramo AND B.NPRODUCT = :producto
              AND (:modulo IS NULL OR B.NMODULEC = :modulo)
              AND (:cobertura IS NULL OR B.NCOVER = :cobertura)
              AND (:beneficio IS NULL OR B.NIDMEDBENEF = :beneficio)
              AND (:categoria IS NULL OR B.NBENEFCATEG = :categoria)
              AND (:rol IS NULL OR B.NROLE = :rol)
              AND (:prestador IS NULL OR B.NPROVIDER = :prestador)
              AND (:sistema IS NULL OR B.NATTENSYSTEM = :sistema)
              AND (:edad IS NULL OR ((B.NAGESTART IS NULL OR B.NAGESTART <= :edad)
                                 AND (B.NAGEEND IS NULL OR B.NAGEEND >= :edad)))
        ), NUMERADAS AS (
            SELECT C.*, COUNT(*) OVER () TOTAL,
                   ROW_NUMBER() OVER (ORDER BY C.NMODULEC, C.NCOVER, C.NIDMEDBENEF, C.DEFFECDATE DESC) NUM_FILA
            FROM CONFIG C
            WHERE :historico = 1 OR C.ESTADO = 'Vigente'
        )
        SELECT B.*,
               TRIM(RAM.SDESCRIPT) RAMO_DESC, TRIM(PR.SDESCRIPT) PRODUCTO_DESC,
               (SELECT MAX(TRIM(M.SDESCRIPT)) KEEP (DENSE_RANK LAST ORDER BY M.DEFFECDATE)
                FROM INSUDB.TAB_MODUL M
                WHERE M.NBRANCH = B.NBRANCH AND M.NPRODUCT = B.NPRODUCT AND M.NMODULEC = B.NMODULEC
                  AND M.DEFFECDATE <= B.DEFFECDATE
                  AND (M.DNULLDATE IS NULL OR M.DNULLDATE > B.DEFFECDATE)) MODULO_DESC,
               (SELECT MAX(TRIM(TL.SDESCRIPT)) KEEP (DENSE_RANK LAST ORDER BY CV.DEFFECDATE)
                FROM INSUDB.LIFE_COVER CV
                LEFT JOIN INSUDB.TAB_LIFCOV TL ON TL.NCOVERGEN = CV.NCOVERGEN
                WHERE CV.NBRANCH = B.NBRANCH AND CV.NPRODUCT = B.NPRODUCT
                  AND CV.NMODULEC = B.NMODULEC AND CV.NCOVER = B.NCOVER
                  AND CV.DEFFECDATE <= B.DEFFECDATE
                  AND (CV.DNULLDATE IS NULL OR CV.DNULLDATE > B.DEFFECDATE)) COBERTURA_DESC,
               TRIM(R.SDESCRIPT) ROL_DESC, TRIM(D.SDESCRIPT) DEDUCIBLE_DESC,
               COALESCE(TRIM(CU.SCLIENAME), TRIM(CU.SLEGALNAME),
                        TRIM(CU.SFIRSTNAME || ' ' || CU.SLASTNAME || ' ' || CU.SLASTNAME2),
                        TRIM(U.SINITIALS)) USUARIO_DESC,
               TRIM(TA.SDESCRIPT) TIPO_ATENCION_DESC, TRIM(O.SDESCRIPT) OFICINA_DESC,
               TRIM(SX.SDESCRIPT) SEXO_DESC,
               COALESCE(TRIM(P.SAGENCYDESC), TRIM(CP.SLEGALNAME), TRIM(CP.SCLIENAME)) PRESTADOR_DESC,
               TRIM(SA.SDESCRIPT) SISTEMA_DESC, TRIM(AG.SDESCRIPT) AGOTAMIENTO_DESC,
               TRIM(E.SDESCRIPT) ENFERMEDAD_DESC, TRIM(I.SDESCRIPT) IMPRESION_DESC
        FROM NUMERADAS B
        LEFT JOIN INSUDB.TABLE10 RAM ON RAM.NBRANCH = B.NBRANCH
        LEFT JOIN INSUDB.PRODMASTER PR ON PR.NBRANCH = B.NBRANCH AND PR.NPRODUCT = B.NPRODUCT
        LEFT JOIN INSUDB.TABLE12 R ON R.NROLE = B.NROLE
        LEFT JOIN INSUDB.TABLE269 D ON D.NDED_TYPE = B.NDED_TYPE
        LEFT JOIN INSUDB.USERS U ON U.NUSERCODE = B.NUSERCODE
        LEFT JOIN INSUDB.CLIENT CU ON CU.SCLIENT = U.SCLIENT
        LEFT JOIN INSUDB.TABLE52 TA ON TA.SCAREN_TYPE = B.SCAREN_TYPE
        LEFT JOIN INSUDB.TABLE9 O ON O.NOFFICE = B.NOFFICE_PROD
        LEFT JOIN INSUDB.TABLE18 SX ON SX.SSEXCLIEN = B.SSEXCLIEN
        LEFT JOIN INSUDB.TAB_PROVIDER P ON P.NPROVIDER = B.NPROVIDER
        LEFT JOIN INSUDB.CLIENT CP ON CP.SCLIENT = P.SCLIENT
        LEFT JOIN INSUDB.TABLE9215 SA ON SA.NATTENSYSTEM = B.NATTENSYSTEM
        LEFT JOIN INSUDB.TABLE9221 AG ON AG.NTYPEEXHAUS = B.NTYPEEXHAUS
        LEFT JOIN INSUDB.TAB_AM_ILL E ON E.SILLNESS = B.SILLNESS
        LEFT JOIN INSUDB.TABLE9220 I ON I.NINDPRINT = B.NINDPRINT
        WHERE CEIL(B.NUM_FILA / :tamano) = LEAST(:pagina, CEIL(B.TOTAL / :tamano))
        ORDER BY B.NUM_FILA
        """;

    public async Task<CatalogosBeneficios> CatalogosAsync(int? ramo, int? producto, int? modulo, CancellationToken ct)
    {
        using var connection = new OracleConnection(db.Database.GetConnectionString());
        await connection.OpenAsync(ct);

        async Task<List<OpcionBeneficio>> LeerOpciones(string sql, params (string Nombre, object? Valor)[] parametros)
        {
            using var cmd = Comando(connection, sql, parametros);
            using var reader = await cmd.ExecuteReaderAsync(ct);
            var opciones = new List<OpcionBeneficio>();
            while (await reader.ReadAsync(ct))
                opciones.Add(new(reader.GetInt32(0), reader.IsDBNull(1) ? null : reader.GetString(1)));
            return opciones;
        }

        var ramos = await LeerOpciones("""
            SELECT X.NBRANCH, TRIM(R.SDESCRIPT)
            FROM (SELECT DISTINCT NBRANCH FROM INSUDB.MEDBENEFITS_PROD) X
            LEFT JOIN INSUDB.TABLE10 R ON R.NBRANCH = X.NBRANCH
            ORDER BY X.NBRANCH
            """);

        var productos = ramo is int ? await LeerOpciones("""
            SELECT X.NPRODUCT, TRIM(P.SDESCRIPT)
            FROM (SELECT DISTINCT NPRODUCT FROM INSUDB.MEDBENEFITS_PROD WHERE NBRANCH = :ramo) X
            LEFT JOIN INSUDB.PRODMASTER P ON P.NBRANCH = :ramo AND P.NPRODUCT = X.NPRODUCT
            ORDER BY X.NPRODUCT
            """, ("ramo", ramo)) : [];

        if (producto is not int codigo || !productos.Exists(x => x.Codigo == codigo))
            return new(ramos, productos, [], [], [], [], [], []);

        using var comando = Comando(connection, OpcionesProducto, ("ramo", ramo), ("producto", producto), ("modulo", modulo));
        using var resultado = await comando.ExecuteReaderAsync(ct);
        var opcionesPorTipo = new Dictionary<string, List<OpcionBeneficio>>(StringComparer.Ordinal);
        while (await resultado.ReadAsync(ct))
        {
            var tipo = resultado.GetString(0);
            if (!opcionesPorTipo.TryGetValue(tipo, out var opciones))
                opcionesPorTipo.Add(tipo, opciones = []);
            opciones.Add(new(resultado.GetInt32(1), resultado.IsDBNull(2) ? null : resultado.GetString(2)));
        }

        IReadOnlyList<OpcionBeneficio> Opciones(string tipo) => opcionesPorTipo.GetValueOrDefault(tipo) ?? [];
        return new(ramos, productos, Opciones("MODULO"), Opciones("COBERTURA"), Opciones("CATEGORIA"),
            Opciones("ROL"), Opciones("PRESTADOR"), Opciones("SISTEMA"));
    }

    public async Task<PaginaBeneficios> ConsultarAsync(FiltroBeneficios filtro, int pagina, int tamano, CancellationToken ct)
    {
        using var connection = new OracleConnection(db.Database.GetConnectionString());
        await connection.OpenAsync(ct);
        using var cmd = Comando(connection, Beneficios,
            ("ramo", filtro.Ramo), ("producto", filtro.Producto),
            ("modulo", filtro.Modulo), ("cobertura", filtro.Cobertura), ("beneficio", filtro.Beneficio),
            ("categoria", filtro.Categoria), ("rol", filtro.Rol), ("prestador", filtro.Prestador),
            ("sistema", filtro.Sistema), ("edad", filtro.Edad), ("historico", filtro.Historico ? 1 : 0),
            ("finDia", filtro.Fecha.AddDays(1).ToDateTime(TimeOnly.MinValue)), ("pagina", pagina), ("tamano", tamano));
        using var reader = await cmd.ExecuteReaderAsync(ct);
        var filas = new List<FilaBeneficio>();
        var total = 0;
        while (await reader.ReadAsync(ct))
        {
            if (filas.Count == 0)
                total = Convert.ToInt32(reader["TOTAL"]);
            filas.Add(LeerBeneficio(reader));
        }
        return new(filas, total);
    }

    private static FilaBeneficio LeerBeneficio(DbDataReader r)
    {
        object? Valor(string columna) => r[columna] is DBNull ? null : r[columna];
        string? Texto(string columna) => (Valor(columna) as string)?.Trim();
        string? Catalogo(string codigo, string descripcion) => OpcionBeneficio.Describir(Valor(codigo), Texto(descripcion));
        decimal? Importe(string columna) => Valor(columna) is { } valor ? Convert.ToDecimal(valor) : null;

        return new(
            Catalogo("NMODULEC", "MODULO_DESC")!, Catalogo("NCOVER", "COBERTURA_DESC")!,
            Convert.ToInt32(r["NIDMEDBENEF"]), Texto("SPRINT_DES"),
            (DateTime)r["DEFFECDATE"], Valor("DNULLDATE") as DateTime?, Texto("ESTADO")!,
            Importe("NAMOUNT_BENE"), Importe("NAMOUNT_COPAY"),
            [
                new("Ramo", Catalogo("NBRANCH", "RAMO_DESC")),
                new("Producto", Catalogo("NPRODUCT", "PRODUCTO_DESC")),
                new("Fecha y hora de efecto", Valor("DEFFECDATE")),
                new("Fecha y hora de anulación", Valor("DNULLDATE")),
                new("Categoría", Valor("NBENEFCATEG")),
                new("Código de categoría", Texto("SBENEFCATEG_CODE")),
                new("Rol del asegurado", Catalogo("NROLE", "ROL_DESC")),
                new("Tipo de deducible", Catalogo("NDED_TYPE", "DEDUCIBLE_DESC")),
                new("Cantidad del beneficio", Valor("NQUANTITY")),
                new("Porcentaje hospitalario", Valor("NPERCEN_HOSPITAL")),
                new("Porcentaje ambulatorio", Valor("NPERCEN_AMBULATORY")),
                new("Franquicia fija", Valor("NFRANCFIX")),
                new("Tipo de atención", Catalogo("SCAREN_TYPE", "TIPO_ATENCION_DESC")),
                new("Cantidad de atenciones", Valor("NCAREN_QUANT")),
                new("Prestador", Catalogo("NPROVIDER", "PRESTADOR_DESC")),
                new("Sistema de atención", Catalogo("NATTENSYSTEM", "SISTEMA_DESC")),
                new("Tipo de agotamiento", Catalogo("NTYPEEXHAUS", "AGOTAMIENTO_DESC")),
                new("Enfermedad", Catalogo("SILLNESS", "ENFERMEDAD_DESC")),
                new("Oficina del producto", Catalogo("NOFFICE_PROD", "OFICINA_DESC")),
                new("Edad inicial", Valor("NAGESTART")),
                new("Edad final", Valor("NAGEEND")),
                new("Sexo", Catalogo("SSEXCLIEN", "SEXO_DESC")),
                new("Cambio permitido (SCHANALLO)", Texto("SCHANALLO")),
                new("Aclaración", Texto("SCLARIFICACT")),
                new("Indicador de impresión", Catalogo("NINDPRINT", "IMPRESION_DESC")),
                new("Orden", Valor("NORDER")),
                new("Fecha de registro", Valor("DCOMPDATE")),
                new("Usuario de configuración", Catalogo("NUSERCODE", "USUARIO_DESC"))
            ]);
    }

    private static OracleCommand Comando(OracleConnection connection, string sql, params (string Nombre, object? Valor)[] parametros)
    {
        var cmd = connection.CreateCommand();
        cmd.BindByName = true;
        cmd.CommandText = sql;
        cmd.CommandTimeout = 120;
        foreach (var (nombre, valor) in parametros)
        {
            var tipo = valor is DateTime ? OracleDbType.Date : OracleDbType.Int32;
            cmd.Parameters.Add(nombre, tipo).Value = valor ?? DBNull.Value;
        }
        return cmd;
    }
}
