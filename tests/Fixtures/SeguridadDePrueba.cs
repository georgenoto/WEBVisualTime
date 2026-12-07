using System.Reflection;
using WEBVisualTime.Entidades.Seguridad;

public class SeguridadDePrueba : DispatchProxy
{
    public HashSet<PermisoSeguridad> Permisos { get; } = [];
    public List<MenuSeguridad> Menu { get; } = [];

    protected override object Invoke(MethodInfo? method, object?[]? args)
    {
        if (method?.Name == nameof(ISeguridadStore.PermisosAsync))
            return Task.FromResult<IReadOnlySet<PermisoSeguridad>>(Permisos);
        if (method?.Name == nameof(ISeguridadStore.MenuAsync))
            return Task.FromResult<IReadOnlyList<MenuSeguridad>>(Menu);

        throw new NotSupportedException(method?.Name);
    }
}
