namespace WEBVisualTime.Entidades.Seguridad;

public interface ISeguridadStore
{
    Task<IReadOnlySet<PermisoSeguridad>> PermisosAsync(int userId, CancellationToken ct);
    Task<IReadOnlyList<MenuSeguridad>> MenuAsync(CancellationToken ct);
    Task<CatalogoSeguridad> CatalogoAsync(string rol, CancellationToken ct, bool soloUsoModulos = false);
    Task<bool?> EstadoVistaAsync(string vista, CancellationToken ct);
    Task<IReadOnlySet<string>> VistasInactivasAsync(CancellationToken ct);
    Task RegistrarUsoModuloAsync(int actor, string modulo, string accion, CancellationToken ct);
    Task GuardarRolAsync(int actor, RolSeguridad rol, CancellationToken ct);
    Task GuardarVistaAsync(int actor, VistaSeguridad vista, IReadOnlyList<string> acciones, CancellationToken ct);
    Task AsignarPermisoAsync(int actor, string rol, PermisoSeguridad permiso, bool conceder, CancellationToken ct);
    Task AsignarRolAsync(int actor, string rol, int userId, bool activo, CancellationToken ct);
    Task GuardarMenuAsync(int actor, MenuSeguridad item, CancellationToken ct);
}

public enum FalloCambioSeguridad { Ocupado, SinPermisoDeEscritura, TiempoAgotado, Almacenamiento }

public sealed class CambioSeguridadException(FalloCambioSeguridad motivo, Exception causa)
    : Exception("No se pudo guardar el cambio de seguridad.", causa)
{
    public FalloCambioSeguridad Motivo { get; } = motivo;
}

public readonly record struct PermisoSeguridad(string Vista, string Accion);
public sealed record RolSeguridad(string Codigo, string Nombre, string? Descripcion, bool Activo);
public sealed record VistaSeguridad(string Codigo, string Nombre, bool Activo = true);
public sealed record UsuarioRolSeguridad(int UserId, string Nombre, bool Activo);
public sealed record MenuSeguridad(string Codigo, string? Padre, string? Vista, string Titulo, string? Icono, int Orden, bool Activo);
public sealed record EventoSeguridad(string Fecha, int? Actor, string Evento, string Objeto, string Clave, int? UsuarioAfectado);

public sealed record CatalogoSeguridad(
    IReadOnlyList<RolSeguridad> Roles,
    IReadOnlyList<VistaSeguridad> Vistas,
    IReadOnlyList<PermisoSeguridad> Acciones,
    IReadOnlySet<PermisoSeguridad> Permisos,
    IReadOnlyList<UsuarioRolSeguridad> Usuarios,
    IReadOnlyList<MenuSeguridad> Menu,
    IReadOnlyList<EventoSeguridad> Auditoria);
