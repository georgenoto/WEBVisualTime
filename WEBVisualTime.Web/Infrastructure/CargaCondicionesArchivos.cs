using System.Text.Json;
using WEBVisualTime.Entidades.CondicionesParticulares;

namespace WEBVisualTime.Web.Infrastructure;

public enum EstadoCargaCondiciones { Revisada, EnCola, Publicando, Publicada, Rechazada }

public sealed record LoteCondiciones(Guid Id, int Autor, string Archivo, string Huella, DateTimeOffset Creado,
    RevisionCondiciones Revision, EstadoCargaCondiciones Estado = EstadoCargaCondiciones.Revisada,
    int? ConfirmadoPor = null, DateTimeOffset? Actualizado = null, string? Mensaje = null);

public sealed class CargaCondicionesArchivos(IConfiguration config, IWebHostEnvironment env)
{
    private string Raiz
    {
        get
        {
            var configurada = config["CargaCondiciones:Directorio"];
            if (string.IsNullOrWhiteSpace(configurada))
                configurada = Path.Combine(env.ContentRootPath, "App_Data", "CargaCondiciones");
            if (!Path.IsPathFullyQualified(configurada))
                throw new InvalidOperationException("Configure un directorio persistente absoluto para la carga de condiciones.");
            var raiz = Path.GetFullPath(configurada);
            var web = Path.GetFullPath(env.WebRootPath ?? Path.Combine(env.ContentRootPath, "wwwroot"));
            var relativa = Path.GetRelativePath(web, raiz);
            if (relativa == "." || (!Path.IsPathRooted(relativa) && relativa != ".." &&
                !relativa.StartsWith(".." + Path.DirectorySeparatorChar, StringComparison.Ordinal)))
                throw new InvalidOperationException("El directorio de carga debe estar fuera del contenido público.");
            return Directory.CreateDirectory(raiz).FullName;
        }
    }

    private string Ruta(Guid id, string extension) => Path.Combine(Raiz, id.ToString("N") + extension);

    public async Task CrearAsync(LoteCondiciones lote, byte[] original, CancellationToken ct)
    {
        await using (var stream = new FileStream(Ruta(lote.Id, ".xlsx"), FileMode.CreateNew, FileAccess.Write, FileShare.None))
        {
            await stream.WriteAsync(original, ct);
            stream.Flush(flushToDisk: true);
        }
        await GuardarAsync(lote, ct);
    }

    public async Task<LoteCondiciones?> LeerAsync(Guid id, CancellationToken ct)
    {
        try
        {
            await using var stream = new FileStream(Ruta(id, ".json"), FileMode.Open, FileAccess.Read, FileShare.Read | FileShare.Delete);
            return await JsonSerializer.DeserializeAsync<LoteCondiciones>(stream, cancellationToken: ct);
        }
        catch (FileNotFoundException) { return null; }
    }

    public IEnumerable<Guid> Identificadores(bool pendientes = false)
    {
        var archivos = Directory.EnumerateFiles(Raiz, pendientes ? "*.pendiente" : "*.json");
        if (!pendientes)
            archivos = archivos.OrderByDescending(File.GetLastWriteTimeUtc);
        return archivos.Select(Path.GetFileNameWithoutExtension)
            .Select(nombre => Guid.TryParseExact(nombre, "N", out var id) ? id : Guid.Empty)
            .Where(id => id != Guid.Empty);
    }

    public async Task EncolarAsync(LoteCondiciones lote, CancellationToken ct)
    {
        using (var marcador = new FileStream(Ruta(lote.Id, ".pendiente"), FileMode.OpenOrCreate, FileAccess.Write, FileShare.None))
            marcador.Flush(flushToDisk: true);
        await GuardarAsync(lote, ct);
    }

    public void QuitarDeCola(Guid id) => File.Delete(Ruta(id, ".pendiente"));

    public FileStream? IntentarBloquear(Guid id)
    {
        try { return new FileStream(Ruta(id, ".lock"), FileMode.OpenOrCreate, FileAccess.Write, FileShare.None); }
        catch (IOException ex) when ((ex.HResult & 0xffff) is 11 or 32 or 33) { return null; }
    }

    public async Task GuardarAsync(LoteCondiciones lote, CancellationToken ct)
    {
        var ruta = Ruta(lote.Id, ".json");
        var temporal = ruta + "." + Guid.NewGuid().ToString("N") + ".tmp";
        try
        {
            await using (var stream = new FileStream(temporal, FileMode.CreateNew, FileAccess.Write, FileShare.None))
            {
                await JsonSerializer.SerializeAsync(stream, lote, cancellationToken: ct);
                stream.Flush(flushToDisk: true);
            }
            File.Move(temporal, ruta, overwrite: true);
        }
        finally { File.Delete(temporal); }
    }
}
