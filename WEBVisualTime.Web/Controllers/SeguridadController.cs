using System.Data.Common;
using System.Text.Json;
using Microsoft.AspNetCore.Mvc;
using Oracle.ManagedDataAccess.Client;
using WEBVisualTime.Entidades.Seguridad;
using WEBVisualTime.Servicios.Autenticacion;
using WEBVisualTime.Web.Infrastructure;

namespace WEBVisualTime.Web.Controllers;

[SeguridadPermiso(SeguridadMvc.Seguridad, SeguridadMvc.Ver)]
[AutoValidateAntiforgeryToken]
[ResponseCache(NoStore = true, Location = ResponseCacheLocation.None)]
public sealed class SeguridadController(ISeguridadStore store, SeguridadAcceso acceso,
    IFrontOfficeAuthentication frontOffice, ILogger<SeguridadController> logger)
    : Controller
{
    [HttpGet]
    public async Task<IActionResult> Index(string? rol, string? menu, bool nuevo, CancellationToken ct,
        string? seccion = null, string? vista = null)
    {
        var seleccionado = nuevo ? string.Empty : Codigo(rol) ?? "ADMINISTRADOR";
        var catalogo = await store.CatalogoAsync(seleccionado, ct);
        var puedeAdministrar = await acceso.PermiteAsync(User, new(SeguridadMvc.Seguridad, SeguridadMvc.Administrar), ct);
        var tab = seccion is "permisos" or "usuarios" or "modulos" or "menu" or "auditoria" ? seccion : "roles";
        if (tab == "auditoria" && !puedeAdministrar)
            return Forbid();
        var borradorRol = tab == "roles" && puedeAdministrar && TempData["SeguridadBorradorRol"] is string borrador
            ? JsonSerializer.Deserialize<RolSeguridad>(borrador) : null;
        return View(new SeguridadViewModel(catalogo, seleccionado, Codigo(menu), puedeAdministrar, tab, Codigo(vista),
            borradorRol));
    }

    [HttpPost, SeguridadPermiso(SeguridadMvc.Seguridad, SeguridadMvc.Administrar)]
    public Task<IActionResult> GuardarRol(string? rol, string? nombre, string? descripcion, bool activo, CancellationToken ct) =>
        CambiarAsync("roles", rol, actor =>
        {
            var codigo = Codigo(rol) ?? throw new ArgumentException("Indique un código de rol válido.");
            return store.GuardarRolAsync(actor, new(codigo, Texto(nombre, 100, "nombre"), Opcional(descripcion, 255), activo), ct);
        }, borradorRol: new(Recortar(rol, 40), Recortar(nombre, 100), Recortar(descripcion, 255), activo));

    [HttpPost, SeguridadPermiso(SeguridadMvc.Seguridad, SeguridadMvc.Administrar)]
    public Task<IActionResult> GuardarVista(string? vista, string? nombre, bool activo, CancellationToken ct) =>
        CambiarAsync("modulos", null, actor =>
        {
            if (Codigo(vista) is not { } codigo || SeguridadMvc.Controlador(codigo) is null)
                throw new ArgumentException("Seleccione un módulo disponible en WEBVisualTime.");
            IReadOnlyList<string> acciones = codigo switch
            {
                SeguridadMvc.CargaCondiciones => [SeguridadMvc.Ver, SeguridadMvc.Preparar, SeguridadMvc.Ejecutar, SeguridadMvc.Reporte],
                _ when SeguridadMvc.EsCatalogo(codigo) => SeguridadMvc.AccionesCatalogo,
                _ => []
            };
            return store.GuardarVistaAsync(actor, new(codigo, Texto(nombre, 100, "nombre"), activo), acciones, ct);
        }, vista: vista);

    [HttpPost, SeguridadPermiso(SeguridadMvc.Seguridad, SeguridadMvc.Administrar)]
    public Task<IActionResult> Permiso(string? rol, string? vista, string? accion, bool? conceder, CancellationToken ct) =>
        CambiarAsync("permisos", rol, actor =>
        {
            if (Codigo(rol) is not { } codigo || Codigo(vista) is not { } v || Codigo(accion) is not { } a || conceder is null)
                throw new ArgumentException("Seleccione el rol y una acción válida.");
            return store.AsignarPermisoAsync(actor, codigo, new(v, a), conceder.Value, ct);
        });

    [HttpPost, SeguridadPermiso(SeguridadMvc.Seguridad, SeguridadMvc.Administrar)]
    public Task<IActionResult> Asignar(string? rol, int? userId, bool? activo, CancellationToken ct) =>
        CambiarAsync("usuarios", rol, async actor =>
        {
            if (Codigo(rol) is not { } codigo || userId is not (> 0 and <= 999999999) || activo is null)
                throw new ArgumentException("Indique un USERID y un rol válidos.");

            if (activo.Value && await frontOffice.GetActiveAccountAsync(userId.Value, ct) is null)
                throw new ArgumentException("La cuenta seleccionada debe estar habilitada para iniciar sesión.");
            await store.AsignarRolAsync(actor, codigo, userId.Value, activo.Value, ct);
        });

    [HttpPost, SeguridadPermiso(SeguridadMvc.Seguridad, SeguridadMvc.Administrar)]
    public Task<IActionResult> GuardarMenu(string? rol, string? menu, string? padre, string? vista, string? titulo,
        string? icono, int? orden, bool activo, CancellationToken ct) =>
        CambiarAsync("menu", rol, actor =>
        {
            var codigo = Codigo(menu) ?? throw new ArgumentException("Indique un código de menú válido.");
            var grupo = string.IsNullOrWhiteSpace(padre) ? null : Codigo(padre)
                ?? throw new ArgumentException("El código del grupo padre no es válido.");
            var destino = string.IsNullOrWhiteSpace(vista) ? null : Codigo(vista)
                ?? throw new ArgumentException("El código de vista no es válido.");
            if (destino is not null && SeguridadMvc.Controlador(destino) is null)
                throw new ArgumentException("La vista debe corresponder a una ruta registrada.");
            if (orden is not (>= 0 and <= 99999))
                throw new ArgumentException("El orden debe estar entre 0 y 99999.");

            var iconoValido = Opcional(icono, 50);
            if (iconoValido is not null && (!iconoValido.StartsWith("bi-", StringComparison.Ordinal) ||
                iconoValido.Any(c => !char.IsAsciiLetterOrDigit(c) && c != '-')))
                throw new ArgumentException("Indique una clase de icono Bootstrap válida, como bi-folder.");
            return store.GuardarMenuAsync(actor, new(codigo, grupo, destino, Texto(titulo, 100, "título"),
                iconoValido, orden.Value, activo), ct);
        }, menu: menu);

    private async Task<IActionResult> CambiarAsync(string seccion, string? rol, Func<int, Task> cambiar,
        string? menu = null, string? vista = null, RolSeguridad? borradorRol = null)
    {
        if (SeguridadMvc.UsuarioId(User) is not int actor)
            return Forbid();
        if (!ModelState.IsValid)
        {
            TempData["SeguridadError"] = "Revise los valores enviados y vuelva a guardar.";
            return Volver(fallo: true);
        }
        var fallo = true;
        try
        {
            await cambiar(actor);
            TempData["SeguridadMensaje"] = "Cambios guardados.";
            fallo = false;
        }
        catch (ArgumentException ex) { TempData["SeguridadError"] = ex.Message; }
        catch (UnauthorizedAccessException) { return Forbid(); }
        catch (FrontOfficeUnavailableException) { TempData["SeguridadError"] = "No se pudo consultar la cuenta en FrontOffice."; }
        catch (Exception ex) when (ex is DbException or TimeoutException)
        {
            logger.LogError(ex, "No se pudo guardar un cambio de seguridad en {Seccion}. Referencia {TraceId}",
                seccion, HttpContext.TraceIdentifier);
            TempData["SeguridadError"] = ex switch
            {
                OracleException { Number: 54 or 30006 } => "Otra sesión está guardando cambios de seguridad. Intente nuevamente.",
                OracleException { Number: 1031 } => "La cuenta Oracle de WEBVisualTime necesita permisos de escritura en las tablas de seguridad.",
                OracleException { Number: 1013 } or TimeoutException =>
                    $"Oracle agotó el tiempo para guardar el cambio. Referencia {HttpContext.TraceIdentifier}.",
                _ => $"Oracle no pudo guardar el cambio. Referencia {HttpContext.TraceIdentifier}."
            };
        }
        return Volver(fallo);

        IActionResult Volver(bool fallo)
        {
            if (fallo && borradorRol is not null)
                TempData["SeguridadBorradorRol"] = JsonSerializer.Serialize(borradorRol);
            return RedirectToAction(nameof(Index),
                new { seccion, rol = Codigo(rol), menu = Codigo(menu), vista = Codigo(vista) });
        }
    }

    private static string? Codigo(string? entrada)
    {
        var valor = entrada?.Trim().ToUpperInvariant();
        return valor is { Length: > 0 and <= 40 } && valor.All(c => char.IsAsciiLetterOrDigit(c) || c == '_')
            ? valor : null;
    }

    private static string Texto(string? entrada, int maximo, string campo) =>
        Opcional(entrada, maximo) ?? throw new ArgumentException($"Indique el {campo}.");

    private static string Recortar(string? entrada, int maximo) =>
        entrada is null ? string.Empty : entrada[..Math.Min(entrada.Length, maximo)];

    private static string? Opcional(string? entrada, int maximo)
    {
        var valor = entrada?.Trim();
        if (valor?.Length > maximo)
            throw new ArgumentException($"El texto admite hasta {maximo} caracteres.");
        return string.IsNullOrWhiteSpace(valor) ? null : valor;
    }
}

public sealed record SeguridadViewModel(CatalogoSeguridad Catalogo, string Rol, string? Menu,
    bool PuedeAdministrar, string Seccion, string? Vista, RolSeguridad? BorradorRol);
