using System.Reflection;
using WEBVisualTime.Entidades.Seguridad;

public class SeguridadDePrueba : DispatchProxy
{
    public HashSet<PermisoSeguridad> Permisos { get; } = [];

    protected override object Invoke(MethodInfo? method, object?[]? args)
    {
        if (method?.Name == nameof(ISeguridadStore.PermisosAsync))
            return Task.FromResult<IReadOnlySet<PermisoSeguridad>>(Permisos);

        throw new NotSupportedException(method?.Name);
    }
}
