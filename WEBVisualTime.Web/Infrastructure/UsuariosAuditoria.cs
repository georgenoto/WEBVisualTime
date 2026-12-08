using System.Data.Common;
using WEBVisualTime.Entidades.Autenticacion;

namespace WEBVisualTime.Web.Infrastructure;

public sealed class UsuariosAuditoria(IReadOnlyDictionary<int, string> nombres)
{
    public static UsuariosAuditoria Vacio { get; } = new(new Dictionary<int, string>());

    public string? Encontrado(int? usuario) => usuario is int id && nombres.TryGetValue(id, out var nombre) ? nombre : null;

    public string Mostrar(int? usuario, string sinRegistro = "Sin registro") =>
        usuario is null ? sinRegistro : Encontrado(usuario) ?? "Usuario no disponible";
}

public sealed class ConsultaUsuariosAuditoria(INombresFrontOffice directorio, ILogger<ConsultaUsuariosAuditoria> logger)
{
    public async Task<UsuariosAuditoria> ResolverAsync(IEnumerable<int?> usuarios, CancellationToken ct)
    {
        var ids = usuarios.OfType<int>().Where(id => id > 0).Distinct().ToArray();
        if (ids.Length == 0)
            return UsuariosAuditoria.Vacio;
        try { return new(await directorio.ConsultarAsync(ids, ct)); }
        catch (Exception ex) when (!ct.IsCancellationRequested && ex is DbException or TimeoutException)
        {
            logger.LogWarning(ex, "No se pudieron consultar los nombres de usuario para la auditoría.");
            return UsuariosAuditoria.Vacio;
        }
    }
}
