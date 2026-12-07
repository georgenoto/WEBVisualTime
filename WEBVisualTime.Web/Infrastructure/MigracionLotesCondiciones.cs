using System.Text.Json;
using WEBVisualTime.Entidades.CondicionesParticulares;

namespace WEBVisualTime.Web.Infrastructure;

internal static class MigracionLotesCondiciones
{
    public static async Task<int> ImportarAsync(string directorio, ICargaCondicionesStore store, CancellationToken ct)
    {
        var total = 0;
        foreach (var ruta in Directory.EnumerateFiles(directorio, "*.json"))
        {
            ct.ThrowIfCancellationRequested();
            if (!Guid.TryParseExact(Path.GetFileNameWithoutExtension(ruta), "N", out var id))
                continue;

            await using var stream = File.OpenRead(ruta);
            var lote = await JsonSerializer.DeserializeAsync<LoteCondiciones>(stream, cancellationToken: ct);
            if (lote?.Id != id || lote.Estado != EstadoCargaCondiciones.Revisada && lote.ConfirmadoPor != lote.Autor)
                throw new InvalidDataException($"Los datos históricos del lote {id:N} no son válidos.");

            if (lote.Estado == EstadoCargaCondiciones.Publicando)
                lote = lote with { Estado = EstadoCargaCondiciones.EnCola, Mensaje = null };
            await store.CrearAsync(lote, ct);
            total++;
        }
        return total;
    }
}
