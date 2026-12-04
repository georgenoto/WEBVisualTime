using System.Security.Cryptography;
using System.Text.Json;
using System.Xml;
using Microsoft.AspNetCore.Mvc;
using WEBVisualTime.Entidades.CondicionesParticulares;
using WEBVisualTime.Servicios.CondicionesParticulares;
using WEBVisualTime.Web.Infrastructure;

namespace WEBVisualTime.Web.Controllers;

[SeguridadPermiso(SeguridadMvc.CargaCondiciones, SeguridadMvc.Ver)]
[AutoValidateAntiforgeryToken]
public sealed class CargaCondicionesController(CargaCondicionesArchivos archivos, CondicionesExcelReader lector,
    ICargaCondicionesStore store, SeguridadAcceso seguridad) : Controller
{
    [HttpGet]
    public async Task<IActionResult> Index(CancellationToken ct)
    {
        if (!archivos.Habilitada || SeguridadMvc.UsuarioId(User) is not int usuario)
            return NotFound();

        var lotes = new List<LoteCondiciones>();
        foreach (var id in archivos.Identificadores())
        {
            var lote = await archivos.LeerAsync(id, ct);
            if (lote?.Autor == usuario)
                lotes.Add(lote);
            if (lotes.Count == 30)
                break;
        }
        ViewData["PuedePreparar"] = await PermiteAsync(SeguridadMvc.Preparar, ct);
        return View(lotes);
    }

    [HttpPost]
    [RequestSizeLimit(CondicionesExcelReader.MaxBytes + 64 * 1024)]
    [RequestFormLimits(MultipartBodyLengthLimit = CondicionesExcelReader.MaxBytes)]
    [SeguridadPermiso(SeguridadMvc.CargaCondiciones, SeguridadMvc.Preparar)]
    public async Task<IActionResult> Preparar(IFormFile? archivo, CancellationToken ct)
    {
        if (!archivos.Habilitada || SeguridadMvc.UsuarioId(User) is not int usuario)
            return NotFound();
        if (archivo is null || archivo.Length is 0 or > CondicionesExcelReader.MaxBytes)
        {
            TempData["ErrorCargaCondiciones"] = "Seleccione un archivo .xlsx de hasta 10 MB.";
            return RedirectToAction(nameof(Index));
        }
        using var buffer = new MemoryStream((int)archivo.Length);
        await archivo.CopyToAsync(buffer, ct);
        var bytes = buffer.ToArray();
        var nombre = Path.GetFileName(archivo.FileName.Replace('\\', '/'));
        FilaCondicion[] filas;
        try { filas = lector.Leer(bytes, nombre); }
        catch (Exception ex) when (ex is ArgumentException or InvalidDataException or XmlException or FormatException)
        {
            TempData["ErrorCargaCondiciones"] = ex is ArgumentException ? ex.Message : "El archivo no es un libro .xlsx válido.";
            return RedirectToAction(nameof(Index));
        }
        RevisionCondiciones revision;
        try { revision = await store.RevisarAsync(filas, ct); }
        catch (CargaCondicionesRechazadaException ex)
        {
            TempData["ErrorCargaCondiciones"] = ex.Message;
            return RedirectToAction(nameof(Index));
        }
        var lote = new LoteCondiciones(Guid.NewGuid(), usuario, nombre, Convert.ToHexString(SHA256.HashData(bytes)),
            DateTimeOffset.UtcNow, revision);
        await archivos.CrearAsync(lote, bytes, ct);
        return RedirectToAction(nameof(Lote), new { id = lote.Id });
    }

    [HttpGet]
    public async Task<IActionResult> Lote(Guid id, CancellationToken ct)
    {
        var lote = await LotePropioAsync(id, ct);
        if (lote is null)
            return NotFound();
        ViewData["PuedeEjecutar"] = await PermiteAsync(SeguridadMvc.Ejecutar, ct);
        ViewData["PuedeDescargar"] = await PermiteAsync(SeguridadMvc.Reporte, ct);
        return View(lote);
    }

    [HttpPost]
    [SeguridadPermiso(SeguridadMvc.CargaCondiciones, SeguridadMvc.Ejecutar)]
    public async Task<IActionResult> Confirmar(Guid id, CancellationToken ct)
    {
        var lote = await LotePropioAsync(id, ct);
        if (lote is null)
            return NotFound();
        using var bloqueo = archivos.IntentarBloquear(id);
        if (bloqueo is not null)
        {
            lote = await LotePropioAsync(id, ct);
            if (lote is { Estado: EstadoCargaCondiciones.Revisada } && !lote.Revision.HayConflictos)
                await archivos.EncolarAsync(lote with { Estado = EstadoCargaCondiciones.EnCola,
                    ConfirmadoPor = lote.Autor, Actualizado = DateTimeOffset.UtcNow }, ct);
        }
        return RedirectToAction(nameof(Lote), new { id });
    }

    [HttpGet]
    [SeguridadPermiso(SeguridadMvc.CargaCondiciones, SeguridadMvc.Reporte)]
    public async Task<IActionResult> Reporte(Guid id, CancellationToken ct)
    {
        var lote = await LotePropioAsync(id, ct);
        if (lote is null)
            return NotFound();
        return File(JsonSerializer.SerializeToUtf8Bytes(lote, new JsonSerializerOptions { WriteIndented = true }),
            "application/json", $"condiciones-{lote.Id:N}.json");
    }

    private async Task<LoteCondiciones?> LotePropioAsync(Guid id, CancellationToken ct)
    {
        if (!archivos.Habilitada || id == Guid.Empty || SeguridadMvc.UsuarioId(User) is not int usuario)
            return null;
        var lote = await archivos.LeerAsync(id, ct);
        return lote?.Autor == usuario ? lote : null;
    }

    private Task<bool> PermiteAsync(string accion, CancellationToken ct) =>
        seguridad.PermiteAsync(User, new(SeguridadMvc.CargaCondiciones, accion), ct);
}
