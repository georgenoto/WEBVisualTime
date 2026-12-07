using System.Reflection;
using WEBVisualTime.Entidades.Seguridad;

public class SeguridadDePrueba : DispatchProxy
{
    public HashSet<PermisoSeguridad> Permisos { get; } = [];
    public List<MenuSeguridad> Menu { get; } = [];
    public List<(int Usuario, string Modulo, string Accion)> Usos { get; } = [];

    protected override object Invoke(MethodInfo? method, object?[]? args)
    {
        if (method?.Name == nameof(ISeguridadStore.PermisosAsync))
            return Task.FromResult<IReadOnlySet<PermisoSeguridad>>(Permisos);
        if (method?.Name == nameof(ISeguridadStore.MenuAsync))
            return Task.FromResult<IReadOnlyList<MenuSeguridad>>(Menu);
        if (method?.Name == nameof(ISeguridadStore.RegistrarUsoModuloAsync) && args is [int id, string modulo, string accion, _])
        {
            Usos.Add((id, modulo, accion));
            return Task.CompletedTask;
        }

        throw new NotSupportedException(method?.Name);
    }
}
