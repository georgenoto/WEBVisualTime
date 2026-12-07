using System.Data.Common;
using System.Diagnostics;
using System.Text.Json;
using Microsoft.Extensions.Configuration;
using Microsoft.Extensions.Logging;
using Oracle.ManagedDataAccess.Client;
using WEBVisualTime.Entidades.Seguridad;

namespace WEBVisualTime.Datos.Seguridad;

public sealed class OracleSeguridadStore(IConfiguration configuration, ILogger<OracleSeguridadStore> logger) : ISeguridadStore
{
    private const string Administrador = "ADMINISTRADOR";
    private const int TiempoLecturaSegundos = 8;
    private const int TiempoEscrituraSegundos = 30;
    private const string PermisosPorUsuario = """
        SELECT DISTINCT v.CODIGO, a.CODIGO
        FROM TIMETMP.NSB_SEG_USUARIO_ROL ur
        JOIN TIMETMP.NSB_SEG_ROL r ON r.ID = ur.ROL_ID AND r.ACTIVO = 1
        JOIN TIMETMP.NSB_SEG_ROL_PERMISO rp ON rp.ROL_ID = r.ID
        JOIN TIMETMP.NSB_SEG_VISTA_ACCION va ON va.ID = rp.VISTA_ACCION_ID
        JOIN TIMETMP.NSB_SEG_VISTA v ON v.ID = va.VISTA_ID AND v.ACTIVO = 1
        JOIN TIMETMP.NSB_SEG_ACCION a ON a.ID = va.ACCION_ID AND a.ACTIVO = 1
        WHERE ur.USERID = :usuario AND ur.ACTIVO = 1
        """;
    private const string PermisosRol = """
        SELECT v.CODIGO, a.CODIGO
        FROM TIMETMP.NSB_SEG_ROL_PERMISO rp
        JOIN TIMETMP.NSB_SEG_ROL r ON r.ID = rp.ROL_ID
        JOIN TIMETMP.NSB_SEG_VISTA_ACCION va ON va.ID = rp.VISTA_ACCION_ID
        JOIN TIMETMP.NSB_SEG_VISTA v ON v.ID = va.VISTA_ID
        JOIN TIMETMP.NSB_SEG_ACCION a ON a.ID = va.ACCION_ID
        WHERE r.CODIGO = :rol
        """;
    private const string MenuSql = """
        SELECT m.CODIGO, p.CODIGO, v.CODIGO, m.TITULO, m.ICONO, m.ORDEN, m.ACTIVO
        FROM TIMETMP.NSB_SEG_MENU_ITEM m
        LEFT JOIN TIMETMP.NSB_SEG_MENU_ITEM p ON p.ID = m.PADRE_ID
        LEFT JOIN TIMETMP.NSB_SEG_VISTA v ON v.ID = m.VISTA_ID
        """;
    private const string OrdenMenu = " ORDER BY m.ORDEN, m.CODIGO";
    private const string RolSql = """
        SELECT CODIGO, NOMBRE, DESCRIPCION, ACTIVO FROM TIMETMP.NSB_SEG_ROL
        """;

    public async Task<IReadOnlySet<PermisoSeguridad>> PermisosAsync(int userId, CancellationToken ct)
    {
        using var connection = await AbrirAsync(ct);
        return (await ConsultarAsync(connection, PermisosPorUsuario, LeerPermiso, ct, ("usuario", userId))).ToHashSet();
    }

    public async Task<IReadOnlyList<MenuSeguridad>> MenuAsync(CancellationToken ct)
    {
        using var connection = await AbrirAsync(ct);
        return await ConsultarAsync(connection,
            MenuSql + " WHERE m.VISTA_ID IS NULL OR v.ACTIVO = 1" + OrdenMenu, LeerMenu, ct);
    }

    public async Task<bool?> EstadoVistaAsync(string vista, CancellationToken ct)
    {
        using var connection = await AbrirAsync(ct);
        var estados = await ConsultarAsync(connection, "SELECT ACTIVO FROM TIMETMP.NSB_SEG_VISTA WHERE CODIGO = :codigo",
            r => (bool?)(r.GetInt32(0) == 1), ct, ("codigo", vista));
        return estados.SingleOrDefault();
    }

    public async Task<IReadOnlySet<string>> VistasInactivasAsync(CancellationToken ct)
    {
        using var connection = await AbrirAsync(ct);
        return (await ConsultarAsync(connection, "SELECT CODIGO FROM TIMETMP.NSB_SEG_VISTA WHERE ACTIVO = 0",
            r => r.GetString(0), ct)).ToHashSet(StringComparer.Ordinal);
    }

    public async Task<CatalogoSeguridad> CatalogoAsync(string rol, CancellationToken ct, bool soloUsoModulos = false)
    {
        using var connection = await AbrirAsync(ct);
        var roles = await ConsultarAsync(connection, RolSql + " ORDER BY NOMBRE, CODIGO", LeerRol, ct);
        var vistas = await ConsultarAsync(connection, """
            SELECT CODIGO, NOMBRE, ACTIVO FROM TIMETMP.NSB_SEG_VISTA ORDER BY NOMBRE, CODIGO
            """, LeerVista, ct);
        var acciones = await ConsultarAsync(connection, """
            SELECT v.CODIGO, a.CODIGO
            FROM TIMETMP.NSB_SEG_VISTA_ACCION va
            JOIN TIMETMP.NSB_SEG_VISTA v ON v.ID = va.VISTA_ID AND v.ACTIVO = 1
            JOIN TIMETMP.NSB_SEG_ACCION a ON a.ID = va.ACCION_ID AND a.ACTIVO = 1
            ORDER BY v.NOMBRE, a.NOMBRE
            """, LeerPermiso, ct);
        var permisos = await ConsultarAsync(connection, PermisosRol, LeerPermiso, ct, ("rol", rol));
        var usuarios = await ConsultarAsync(connection, """
            SELECT ur.USERID, COALESCE(u.FULLNAME, u.REALUSERNAME, u.USERNAME, TO_CHAR(ur.USERID)), ur.ACTIVO
            FROM TIMETMP.NSB_SEG_USUARIO_ROL ur
            JOIN TIMETMP.NSB_SEG_ROL r ON r.ID = ur.ROL_ID
            LEFT JOIN FRONTOFFICE.USERMEMBER u ON u.USERID = ur.USERID
            WHERE r.CODIGO = :rol
            ORDER BY ur.ACTIVO DESC, 2, ur.USERID
            """, r => new UsuarioRolSeguridad(r.GetInt32(0), r.GetString(1), r.GetInt32(2) == 1), ct, ("rol", rol));
        var menu = await ConsultarAsync(connection, MenuSql + OrdenMenu, LeerMenu, ct);
        var filtroAuditoria = soloUsoModulos ? "EVENTO = 'USO_MODULO'" : "EVENTO <> 'USO_MODULO'";
        var eventos = await ConsultarAsync(connection, $"""
            SELECT * FROM (
                SELECT TO_CHAR(FECHA, 'YYYY-MM-DD HH24:MI:SS TZH:TZM'), ACTOR_USERID,
                       EVENTO, OBJETO, CLAVE_OBJETO, USUARIO_AFECTADO
                FROM TIMETMP.NSB_SEG_AUDITORIA WHERE {filtroAuditoria}
                ORDER BY FECHA DESC, ID DESC
            ) WHERE ROWNUM <= 50
            """, r => new EventoSeguridad(r.GetString(0), Entero(r, 1), r.GetString(2), r.GetString(3),
                r.GetString(4), Entero(r, 5)), ct);
        return new(roles, vistas, acciones, permisos.ToHashSet(), usuarios, menu, eventos);
    }

    public async Task RegistrarUsoModuloAsync(int actor, string modulo, string accion, CancellationToken ct)
    {
        using var connection = await AbrirAsync(ct);
        using var transaction = connection.BeginTransaction();
        await EjecutarAsync(connection, """
            INSERT INTO TIMETMP.NSB_SEG_AUDITORIA (ACTOR_USERID, EJECUTOR_BD, EVENTO, OBJETO, CLAVE_OBJETO)
            VALUES (:actor, SYS_CONTEXT('USERENV','SESSION_USER'), 'USO_MODULO', :modulo, :accion)
            """, ct, ("actor", actor), ("modulo", modulo), ("accion", accion));
        transaction.Commit();
    }

    public Task GuardarRolAsync(int actor, RolSeguridad rol, CancellationToken ct) =>
        CambiarAsync(actor, "GUARDAR_ROL", "ROL", rol.Codigo, null, ct, async connection =>
        {
            if (rol.Codigo == Administrador)
                throw new ArgumentException("El rol Administrador del sistema se gestiona mediante sus asignaciones.");
            var anterior = (await ConsultarAsync(connection, RolSql + " WHERE CODIGO = :codigo",
                LeerRol, ct, ("codigo", rol.Codigo))).SingleOrDefault();
            if (anterior == rol)
                return null;

            await EjecutarAsync(connection, anterior is null
                ? "INSERT INTO TIMETMP.NSB_SEG_ROL (CODIGO, NOMBRE, DESCRIPCION, ACTIVO) VALUES (:codigo, :nombre, :descripcion, :activo)"
                : "UPDATE TIMETMP.NSB_SEG_ROL SET NOMBRE = :nombre, DESCRIPCION = :descripcion, ACTIVO = :activo WHERE CODIGO = :codigo",
                ct, ("codigo", rol.Codigo), ("nombre", rol.Nombre), ("descripcion", rol.Descripcion), ("activo", rol.Activo ? 1 : 0));
            return new(anterior, rol);
        });

    public Task GuardarVistaAsync(int actor, VistaSeguridad vista, IReadOnlyList<string> acciones, CancellationToken ct) =>
        CambiarAsync(actor, "GUARDAR_VISTA", "VISTA", vista.Codigo, null, ct, async connection =>
        {
            if (vista.Codigo == "SEGURIDAD" && !vista.Activo)
                throw new ArgumentException("La vista Seguridad debe permanecer activa.");

            var anterior = (await ConsultarAsync(connection, """
                SELECT CODIGO, NOMBRE, ACTIVO FROM TIMETMP.NSB_SEG_VISTA WHERE CODIGO = :codigo
                """, LeerVista, ct, ("codigo", vista.Codigo))).SingleOrDefault();
            if (anterior == vista)
                return null;
            if (anterior is null && acciones.Count == 0)
                throw new ArgumentException("La vista corresponde a un módulo inicial. Revise el catálogo de instalación.");

            await EjecutarAsync(connection, anterior is null
                ? "INSERT INTO TIMETMP.NSB_SEG_VISTA (CODIGO, NOMBRE, ACTIVO) VALUES (:codigo, :nombre, :activo)"
                : "UPDATE TIMETMP.NSB_SEG_VISTA SET NOMBRE = :nombre, ACTIVO = :activo WHERE CODIGO = :codigo",
                ct, ("codigo", vista.Codigo), ("nombre", vista.Nombre), ("activo", vista.Activo ? 1 : 0));

            if (anterior is null)
            {
                await EjecutarAsync(connection, """
                    INSERT INTO TIMETMP.NSB_SEG_ACCION (CODIGO, NOMBRE)
                    SELECT 'CREAR', 'Crear' FROM DUAL
                    WHERE NOT EXISTS (SELECT 1 FROM TIMETMP.NSB_SEG_ACCION WHERE CODIGO = 'CREAR')
                    """, ct);
                foreach (var accion in acciones)
                {
                    await EjecutarAsync(connection, """
                        INSERT INTO TIMETMP.NSB_SEG_VISTA_ACCION (VISTA_ID, ACCION_ID)
                        SELECT v.ID, a.ID FROM TIMETMP.NSB_SEG_VISTA v
                        CROSS JOIN TIMETMP.NSB_SEG_ACCION a
                        WHERE v.CODIGO = :vista AND a.CODIGO = :accion
                        """, ct, ("vista", vista.Codigo), ("accion", accion));
                }
            }
            return new(anterior, vista);
        });

    public Task AsignarPermisoAsync(int actor, string rol, PermisoSeguridad permiso, bool conceder, CancellationToken ct) =>
        CambiarAsync(actor, conceder ? "CONCEDER_PERMISO" : "REVOCAR_PERMISO", "ROL_PERMISO",
            $"{rol}:{permiso.Vista}:{permiso.Accion}", null, ct, async connection =>
        {
            if (rol == Administrador)
                throw new ArgumentException("Los permisos iniciales de Administrador se conservan para la administración de seguridad.");

            var rolId = await BuscarIdAsync(connection, "SELECT ID FROM TIMETMP.NSB_SEG_ROL WHERE CODIGO = :codigo",
                ct, ("codigo", rol)) ?? throw new ArgumentException("El rol seleccionado no existe.");
            var permisoId = await BuscarIdAsync(connection, """
                SELECT va.ID FROM TIMETMP.NSB_SEG_VISTA_ACCION va
                JOIN TIMETMP.NSB_SEG_VISTA v ON v.ID = va.VISTA_ID
                JOIN TIMETMP.NSB_SEG_ACCION a ON a.ID = va.ACCION_ID
                WHERE v.CODIGO = :vista AND a.CODIGO = :accion
                """, ct, ("vista", permiso.Vista), ("accion", permiso.Accion))
                ?? throw new ArgumentException("La acción no está registrada para la vista seleccionada.");
            var argumentos = new (string, object?)[] { ("rol", rolId), ("permiso", permisoId) };
            var existe = await BuscarIdAsync(connection, """
                SELECT ID FROM TIMETMP.NSB_SEG_ROL_PERMISO WHERE ROL_ID = :rol AND VISTA_ACCION_ID = :permiso
                """, ct, argumentos) is not null;
            if (existe == conceder)
                return null;

            await EjecutarAsync(connection, conceder
                ? "INSERT INTO TIMETMP.NSB_SEG_ROL_PERMISO (ROL_ID, VISTA_ACCION_ID) VALUES (:rol, :permiso)"
                : "DELETE FROM TIMETMP.NSB_SEG_ROL_PERMISO WHERE ROL_ID = :rol AND VISTA_ACCION_ID = :permiso",
                ct, argumentos);
            return new(existe, conceder);
        });

    public Task AsignarRolAsync(int actor, string rol, int userId, bool activo, CancellationToken ct) =>
        CambiarAsync(actor, activo ? "ASIGNAR_ROL" : "REVOCAR_ROL", "USUARIO_ROL", $"{userId}:{rol}", userId,
            ct, async connection =>
        {
            var rolId = await BuscarIdAsync(connection, "SELECT ID FROM TIMETMP.NSB_SEG_ROL WHERE CODIGO = :codigo",
                ct, ("codigo", rol)) ?? throw new ArgumentException("El rol seleccionado no existe.");
            var anterior = (await ConsultarAsync(connection, """
                SELECT ACTIVO FROM TIMETMP.NSB_SEG_USUARIO_ROL WHERE USERID = :usuario AND ROL_ID = :rol
                """, r => r.GetInt32(0) == 1, ct, ("usuario", userId), ("rol", rolId))).SingleOrDefault();
            if (anterior == activo)
                return null;

            if (!activo && rol == Administrador)
            {
                var restantes = await ConsultarAsync(connection, """
                    SELECT ur.USERID, NVL(u.ISEMPLOYEE, 0) FROM TIMETMP.NSB_SEG_USUARIO_ROL ur
                    JOIN FRONTOFFICE.USERMEMBER u ON u.USERID = ur.USERID
                    WHERE ur.ROL_ID = :rol AND ur.ACTIVO = 1 AND ur.USERID <> :usuario
                      AND u.ISAPPROVED = 1 AND u.ISLOCKEDOUT = 0
                      AND NVL(u.ISINACTIVE, 0) = 0 AND NVL(u.ISANONYMOUS, 0) = 0
                      AND u.USERPWD IS NOT NULL AND u.EMAILLOW = LOWER(u.EMAIL)
                      AND (SELECT COUNT(*) FROM FRONTOFFICE.USERMEMBER m WHERE m.EMAILLOW = u.EMAILLOW) = 1
                    """, r => (Id: r.GetInt32(0), Empleado: r.GetInt32(1) == 1), ct, ("rol", rolId), ("usuario", userId));
                if (!restantes.Any(usuario =>
                    {
                        var acceso = configuration[$"FrontOfficeAuth:Accounts:{usuario.Id}:Access"];
                        return acceso is null ? usuario.Empleado : bool.TryParse(acceso, out var habilitado) && habilitado;
                    }))
                    throw new ArgumentException("Conserve al menos un administrador activo que pueda iniciar sesión.");
            }

            await EjecutarAsync(connection, """
                MERGE INTO TIMETMP.NSB_SEG_USUARIO_ROL ur
                USING (SELECT :usuario USERID, :rol ROL_ID, :activo ACTIVO FROM DUAL) s
                ON (ur.USERID = s.USERID AND ur.ROL_ID = s.ROL_ID)
                WHEN MATCHED THEN UPDATE SET ur.ACTIVO = s.ACTIVO,
                    ur.FECHA_ASIGNACION = CASE WHEN s.ACTIVO = 1 THEN SYSTIMESTAMP ELSE ur.FECHA_ASIGNACION END
                WHEN NOT MATCHED THEN INSERT (USERID, ROL_ID, ACTIVO) VALUES (s.USERID, s.ROL_ID, s.ACTIVO)
                """, ct, ("usuario", userId), ("rol", rolId), ("activo", activo ? 1 : 0));
            return new(anterior, activo);
        });

    public Task GuardarMenuAsync(int actor, MenuSeguridad item, CancellationToken ct) =>
        CambiarAsync(actor, "GUARDAR_MENU", "MENU_ITEM", item.Codigo, null, ct, async connection =>
        {
            var menu = (await ConsultarAsync(connection, MenuSql, LeerMenu, ct)).ToDictionary(x => x.Codigo);
            var anterior = menu.GetValueOrDefault(item.Codigo);
            if (anterior == item)
                return null;
            if (item.Vista is not null && menu.Values.Any(x => x.Padre == item.Codigo))
                throw new ArgumentException("Mueva los elementos hijos antes de convertir este grupo en un enlace.");

            var visitados = new HashSet<string>(StringComparer.Ordinal) { item.Codigo };
            var padre = item.Padre;
            while (padre is not null)
            {
                if (!visitados.Add(padre) || !menu.TryGetValue(padre, out var grupo) || grupo.Vista is not null)
                    throw new ArgumentException("El elemento padre debe ser un grupo y su jerarquía debe ser válida.");
                padre = grupo.Padre;
            }

            var vistaId = item.Vista is null ? null : await BuscarIdAsync(connection,
                "SELECT ID FROM TIMETMP.NSB_SEG_VISTA WHERE CODIGO = :codigo AND ACTIVO = 1", ct, ("codigo", item.Vista))
                ?? throw new ArgumentException("La vista seleccionada no está activa.");
            var padreId = item.Padre is null ? null : await BuscarIdAsync(connection,
                "SELECT ID FROM TIMETMP.NSB_SEG_MENU_ITEM WHERE CODIGO = :codigo", ct, ("codigo", item.Padre));

            await EjecutarAsync(connection, """
                MERGE INTO TIMETMP.NSB_SEG_MENU_ITEM m
                USING (SELECT :codigo CODIGO, :padre PADRE_ID, :vista VISTA_ID, :titulo TITULO,
                              :icono ICONO, :orden ORDEN, :activo ACTIVO FROM DUAL) s
                ON (m.CODIGO = s.CODIGO)
                WHEN MATCHED THEN UPDATE SET m.PADRE_ID = s.PADRE_ID, m.VISTA_ID = s.VISTA_ID,
                    m.TITULO = s.TITULO, m.ICONO = s.ICONO, m.ORDEN = s.ORDEN, m.ACTIVO = s.ACTIVO
                WHEN NOT MATCHED THEN INSERT (CODIGO, PADRE_ID, VISTA_ID, TITULO, ICONO, ORDEN, ACTIVO)
                VALUES (s.CODIGO, s.PADRE_ID, s.VISTA_ID, s.TITULO, s.ICONO, s.ORDEN, s.ACTIVO)
                """, ct, ("codigo", item.Codigo), ("padre", (object?)padreId ?? RawNulo),
                ("vista", (object?)vistaId ?? RawNulo), ("titulo", item.Titulo), ("icono", item.Icono),
                ("orden", item.Orden), ("activo", item.Activo ? 1 : 0));
            return new(anterior, item);
        });

    private async Task CambiarAsync(int actor, string evento, string objeto, string clave, int? afectado,
        CancellationToken ct, Func<OracleConnection, Task<Cambio?>> cambiar)
    {
        var etapa = "abrir la transacción";
        var duracion = Stopwatch.StartNew();
        try
        {
            using var connection = await AbrirAsync(ct);
            using var transaction = connection.BeginTransaction();
            etapa = "obtener el bloqueo de seguridad";
            if (await BuscarIdAsync(connection, """
                SELECT ID FROM TIMETMP.NSB_SEG_ROL WHERE CODIGO = 'ADMINISTRADOR' FOR UPDATE WAIT 3
                """, ct) is null)
                throw new ArgumentException("Ejecute el alta inicial de seguridad antes de administrar el catálogo.");

            etapa = "comprobar los permisos vigentes";
            var vigentes = await ConsultarAsync(connection, PermisosPorUsuario, LeerPermiso, ct, ("usuario", actor));
            if (!vigentes.Contains(new("SEGURIDAD", "ADMINISTRAR")) || !vigentes.Contains(new("SEGURIDAD", "VER")))
                throw new UnauthorizedAccessException("La autorización de seguridad ya no está vigente.");

            etapa = "guardar el cambio";
            var cambio = await cambiar(connection);
            if (cambio is not null)
            {
                etapa = "registrar la auditoría";
                await EjecutarAsync(connection, """
                    INSERT INTO TIMETMP.NSB_SEG_AUDITORIA
                        (ACTOR_USERID, EJECUTOR_BD, EVENTO, OBJETO, CLAVE_OBJETO, USUARIO_AFECTADO, VALOR_ANTERIOR, VALOR_NUEVO)
                    VALUES (:actor, SYS_CONTEXT('USERENV','SESSION_USER'), :evento, :objeto, :clave, :afectado, :anterior, :nuevo)
                    """, ct, ("actor", actor), ("evento", evento), ("objeto", objeto), ("clave", clave),
                    ("afectado", (object?)afectado ?? EnteroNulo), ("anterior", JsonSerializer.Serialize(cambio.Anterior)),
                    ("nuevo", JsonSerializer.Serialize(cambio.Nuevo)));
            }

            etapa = "confirmar la transacción";
            transaction.Commit();
        }
        catch (Exception ex) when (!ct.IsCancellationRequested && ex is DbException or TimeoutException)
        {
            logger.LogWarning(ex, "Oracle interrumpió {Evento} al {Etapa}. Duración de la transacción: {Milisegundos} ms.",
                evento, etapa, duracion.ElapsedMilliseconds);
            throw new CambioSeguridadException(ex switch
            {
                OracleException { Number: 54 or 30006 } => FalloCambioSeguridad.Ocupado,
                OracleException { Number: 1031 } => FalloCambioSeguridad.SinPermisoDeEscritura,
                OracleException { Number: 1013 } or TimeoutException => FalloCambioSeguridad.TiempoAgotado,
                _ => FalloCambioSeguridad.Almacenamiento
            }, ex);
        }
    }

    private async Task<OracleConnection> AbrirAsync(CancellationToken ct)
    {
        var connection = new OracleConnection(configuration.GetConnectionString("Seguridad")
            ?? configuration.GetConnectionString("DefaultConnection"));
        try { await connection.OpenAsync(ct); return connection; }
        catch { connection.Dispose(); throw; }
    }

    private static async Task<List<T>> ConsultarAsync<T>(OracleConnection connection, string sql,
        Func<DbDataReader, T> mapear, CancellationToken ct, params (string, object?)[] args)
    {
        using var command = Comando(connection, sql, args);
        using var reader = await command.ExecuteReaderAsync(ct);
        var resultado = new List<T>();
        while (await reader.ReadAsync(ct))
            resultado.Add(mapear(reader));
        return resultado;
    }

    private static async Task<byte[]?> BuscarIdAsync(OracleConnection connection, string sql, CancellationToken ct,
        params (string, object?)[] args)
    {
        using var command = Comando(connection, sql, args);
        using var reader = await command.ExecuteReaderAsync(ct);
        return await reader.ReadAsync(ct) ? reader.GetFieldValue<byte[]>(0) : null;
    }

    private static async Task EjecutarAsync(OracleConnection connection, string sql, CancellationToken ct,
        params (string, object?)[] args)
    {
        using var command = Comando(connection, sql, args);
        command.CommandTimeout = TiempoEscrituraSegundos;
        await command.ExecuteNonQueryAsync(ct);
    }

    private static readonly object RawNulo = new();
    private static readonly object EnteroNulo = new();

    private static OracleCommand Comando(OracleConnection connection, string sql, (string, object?)[] args)
    {
        var command = connection.CreateCommand();
        command.BindByName = true;
        command.CommandTimeout = TiempoLecturaSegundos;
        command.CommandText = sql;
        foreach (var (nombre, valor) in args)
        {
            var tipo = valor switch
            {
                int => OracleDbType.Int32,
                byte[] => OracleDbType.Raw,
                _ when valor == RawNulo => OracleDbType.Raw,
                _ when valor == EnteroNulo => OracleDbType.Int32,
                _ => OracleDbType.Varchar2
            };
            command.Parameters.Add(nombre, tipo).Value =
                valor is null || valor == RawNulo || valor == EnteroNulo ? DBNull.Value : valor;
        }
        return command;
    }

    private static string? Texto(DbDataReader r, int i) => r.IsDBNull(i) ? null : r.GetString(i);
    private static int? Entero(DbDataReader r, int i) => r.IsDBNull(i) ? null : r.GetInt32(i);
    private static PermisoSeguridad LeerPermiso(DbDataReader r) => new(r.GetString(0), r.GetString(1));
    private static RolSeguridad LeerRol(DbDataReader r) => new(r.GetString(0), r.GetString(1), Texto(r, 2), r.GetInt32(3) == 1);
    private static VistaSeguridad LeerVista(DbDataReader r) => new(r.GetString(0), r.GetString(1), r.GetInt32(2) == 1);
    private static MenuSeguridad LeerMenu(DbDataReader r) => new(r.GetString(0), Texto(r, 1), Texto(r, 2),
        r.GetString(3), Texto(r, 4), r.GetInt32(5), r.GetInt32(6) == 1);

    private sealed record Cambio(object? Anterior, object? Nuevo);
}
