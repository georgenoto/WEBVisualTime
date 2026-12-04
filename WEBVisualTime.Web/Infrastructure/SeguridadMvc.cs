using System.Data.Common;
using System.Globalization;
using System.Security.Claims;
using Microsoft.AspNetCore.Authorization;
using Microsoft.AspNetCore.Mvc;
using Microsoft.AspNetCore.Mvc.Controllers;
using Microsoft.AspNetCore.Mvc.Filters;
using WEBVisualTime.Datos.Seguridad;
using WEBVisualTime.Entidades.Seguridad;

namespace WEBVisualTime.Web.Infrastructure;

public static class SeguridadMvc
{
    public const string Seguridad = "SEGURIDAD";
    public const string CargarPrimas = "CARGAR_PRIMAS";
    public const string VerPrimas = "VER_PRIMAS";
    public const string ReplicarBeneficios = "REPLICAR_BENEFICIOS";
    public const string CargaCondiciones = "CARGA_CONDICIONES";
    public const string TablasInsudb = "TABLAS_INSUDB";
    public const string Ver = "VER";
    public const string Preparar = "PREPARAR";
    public const string Ejecutar = "EJECUTAR";
    public const string Reporte = "REPORTE";
    public const string Administrar = "ADMINISTRAR";
    public const string EliminarPrimas = "ELIMINAR_PRIMAS_VIGENTES";
    public const string Crear = "CREAR";
    public const string Editar = "EDITAR";
    public const string Actualizar = "ACTUALIZAR";
    public const string Eliminar = "ELIMINAR";

    private const string NamespaceCatalogos = "WEBVisualTime.Web.Insudb.Controllers";

    private static readonly Dictionary<string, string> Rutas = new(StringComparer.Ordinal)
    {
        [Seguridad] = "Seguridad",
        [CargarPrimas] = "CargarPrimas",
        [VerPrimas] = "ConsultarPrimas",
        [ReplicarBeneficios] = "ReplicarBeneficios",
        [CargaCondiciones] = "CargaCondiciones"
    };

    private static readonly Dictionary<string, string> Catalogos = typeof(SeguridadMvc).Assembly.GetTypes()
        .Where(tipo => tipo.IsPublic && !tipo.IsAbstract && typeof(Controller).IsAssignableFrom(tipo) &&
            tipo.Namespace == NamespaceCatalogos && tipo.Name.EndsWith("Controller", StringComparison.Ordinal) &&
            tipo.GetMethods().Any(metodo => metodo.Name == "Index"))
        .Select(tipo => tipo.Name[..^"Controller".Length])
        .Where(nombre => nombre.Length <= 40)
        .ToDictionary(nombre => nombre.ToUpperInvariant(), StringComparer.Ordinal);

    public static IEnumerable<string> CatalogosDisponibles => Catalogos.Keys.Order(StringComparer.Ordinal);
    public static string? Controlador(string vista) => Rutas.GetValueOrDefault(vista) ?? Catalogos.GetValueOrDefault(vista);
    public static bool EsCatalogo(string vista) => Catalogos.ContainsKey(vista);

    public static string? AccionCatalogo(string nombre, string metodo) => (nombre, metodo) switch
    {
        ("Index" or "Details", "GET" or "HEAD") => Ver,
        ("Create", "GET" or "POST") => Crear,
        ("Edit", "GET" or "HEAD") => Editar,
        ("Edit", "POST") => Actualizar,
        ("Delete" or "DeleteConfirmed", "GET" or "HEAD" or "POST") => Eliminar,
        (_, "GET" or "HEAD") when nombre.StartsWith("GetBy", StringComparison.Ordinal) => Ver,
        _ => null
    };

    public static IReadOnlyList<string> AccionesCatalogo { get; } = [Ver, Crear, Editar, Actualizar, Eliminar];
    public static string Politica(string vista, string accion) => $"{vista}:{accion}";

    public static int? UsuarioId(ClaimsPrincipal principal) =>
        int.TryParse(principal.FindFirstValue(ClaimTypes.NameIdentifier), NumberStyles.None,
            CultureInfo.InvariantCulture, out var id) && id > 0 ? id : null;

    public static IServiceCollection AddSeguridadMvc(this IServiceCollection services)
    {
        services.AddScoped<ISeguridadStore, OracleSeguridadStore>();
        services.AddScoped<SeguridadAcceso>();
        services.AddScoped<IAuthorizationHandler, SeguridadPermisoHandler>();
        return services.AddAuthorization(options =>
        {
            Registrar(Seguridad, Ver, Administrar);
            Registrar(CargarPrimas, Ver, Preparar, Ejecutar, Reporte, EliminarPrimas);
            Registrar(VerPrimas, Ver);
            Registrar(ReplicarBeneficios, Ver, Preparar, Ejecutar, Reporte);
            Registrar(CargaCondiciones, Ver, Preparar, Ejecutar, Reporte);

            void Registrar(string vista, params string[] acciones)
            {
                foreach (var accion in acciones)
                    options.AddPolicy(Politica(vista, accion), policy => policy.RequireAuthenticatedUser()
                        .AddRequirements(new SeguridadPermisoRequisito(new(vista, accion))));
            }
        });
    }
}

public sealed class SeguridadPermisoAttribute(string vista, string accion)
    : AuthorizeAttribute(SeguridadMvc.Politica(vista, accion));

public sealed record SeguridadPermisoRequisito(PermisoSeguridad Permiso) : IAuthorizationRequirement;

public sealed class SeguridadPermisoHandler(SeguridadAcceso acceso)
    : AuthorizationHandler<SeguridadPermisoRequisito>
{
    protected override async Task HandleRequirementAsync(AuthorizationHandlerContext context, SeguridadPermisoRequisito requirement)
    {
        var ct = (context.Resource as HttpContext)?.RequestAborted ?? CancellationToken.None;
        if (await acceso.PermiteAsync(context.User, requirement.Permiso, ct))
            context.Succeed(requirement);
    }
}

public sealed class SeguridadAcceso(IConfiguration configuration, ISeguridadStore store, ILogger<SeguridadAcceso> logger)
{
    public bool AdministracionHabilitada => configuration.GetValue<bool>("Seguridad:Habilitada");
    public bool PilotoHabilitado => configuration.GetValue<bool>("Seguridad:PilotoHabilitado");
    public bool MenuDinamico => AdministracionHabilitada || PilotoHabilitado;

    private Task<IReadOnlySet<PermisoSeguridad>>? permisos;
    private int? usuarioConsultado;
    private Task<bool?>? estadoInsudb;

    public async Task<bool> PermiteAsync(ClaimsPrincipal usuario, PermisoSeguridad permiso, CancellationToken ct)
    {
        if (usuario.Identity?.IsAuthenticated != true)
            return false;
        if (permiso.Vista == SeguridadMvc.Seguridad && !AdministracionHabilitada)
            return false;
        if (permiso.Vista == SeguridadMvc.CargaCondiciones && !configuration.GetValue<bool>("CargaCondiciones:Habilitada"))
            return false;
        if (permiso.Vista is not (SeguridadMvc.Seguridad or SeguridadMvc.ReplicarBeneficios or SeguridadMvc.CargaCondiciones) && !PilotoHabilitado)
            return true;

        return SeguridadMvc.UsuarioId(usuario) is int id &&
            (await PermisosAsync(id, ct)).Contains(permiso);
    }

    public async Task<IReadOnlyList<NodoSeguridad>> MenuAsync(ClaimsPrincipal usuario, CancellationToken ct)
    {
        if (!MenuDinamico || usuario.Identity?.IsAuthenticated != true ||
            SeguridadMvc.UsuarioId(usuario) is not int id)
            return [];

        var concedidos = await PermisosAsync(id, ct);
        if (PilotoHabilitado && concedidos.Count == 0)
            return [];

        try
        {
            var menu = await store.MenuAsync(ct);
            var porPadre = menu.Where(item => item.Activo).ToLookup(item => item.Padre);
            var visitados = new HashSet<string>(StringComparer.Ordinal);
            return ArmarMenu(null);

            List<NodoSeguridad> ArmarMenu(string? padre)
            {
                var resultado = new List<NodoSeguridad>();
                foreach (var item in porPadre[padre].OrderBy(x => x.Orden).ThenBy(x => x.Codigo, StringComparer.Ordinal))
                {
                    if (!visitados.Add(item.Codigo))
                        continue;
                    if (item.Vista is { } vista)
                    {
                        var habilitada = (vista != SeguridadMvc.Seguridad || AdministracionHabilitada) &&
                            (vista != SeguridadMvc.CargaCondiciones || configuration.GetValue<bool>("CargaCondiciones:Habilitada"));
                        var requierePermiso = vista is SeguridadMvc.Seguridad or SeguridadMvc.ReplicarBeneficios or SeguridadMvc.CargaCondiciones || PilotoHabilitado;
                        if (habilitada && SeguridadMvc.Controlador(vista) is { } controlador &&
                            (!requierePermiso || PuedeVer(concedidos, vista)))
                            resultado.Add(new(item, controlador, []));
                    }
                    else if (ArmarMenu(item.Codigo) is { Count: > 0 } hijos)
                    {
                        resultado.Add(new(item, null, hijos));
                    }
                }
                return resultado;
            }
        }
        catch (Exception ex) when (!ct.IsCancellationRequested && ex is DbException or TimeoutException)
        {
            logger.LogWarning(ex, "No fue posible construir el menú de seguridad.");
            return [];
        }
    }

    public async Task<bool> MostrarInsudbAsync(ClaimsPrincipal usuario, CancellationToken ct)
    {
        if (usuario.Identity?.IsAuthenticated != true)
            return false;
        if (!PilotoHabilitado)
            return true;

        try
        {
            var registro = await EstadoInsudbAsync(ct);
            return registro is null || registro.Value &&
                await PermiteAsync(usuario, new(SeguridadMvc.TablasInsudb, SeguridadMvc.Ver), ct);
        }
        catch (Exception ex) when (!ct.IsCancellationRequested && ex is DbException or TimeoutException)
        {
            logger.LogWarning(ex, "No se pudo verificar el acceso al menú del catálogo INSUDB.");
            return false;
        }
    }

    public async Task<bool> PermiteCatalogoAsync(ClaimsPrincipal usuario, string vista, string? accion, CancellationToken ct)
    {
        if (usuario.Identity?.IsAuthenticated != true || SeguridadMvc.UsuarioId(usuario) is not int id)
            return false;
        if (!PilotoHabilitado)
            return true;

        try
        {
            var general = await EstadoInsudbAsync(ct);
            var particular = await store.EstadoVistaAsync(vista, ct);
            if (general is null && particular is null)
                return true;
            if (particular == false || accion is null)
                return false;

            var concedidos = await PermisosAsync(id, ct);
            return PuedeVer(concedidos, vista) &&
                (accion == SeguridadMvc.Ver || concedidos.Contains(new(vista, accion)));
        }
        catch (Exception ex) when (!ct.IsCancellationRequested && ex is DbException or TimeoutException)
        {
            logger.LogWarning(ex, "No se pudo comprobar el acceso al catálogo {Vista}.", vista);
            return false;
        }
    }

    private Task<bool?> EstadoInsudbAsync(CancellationToken ct) =>
        estadoInsudb ??= store.EstadoVistaAsync(SeguridadMvc.TablasInsudb, ct);

    private static bool PuedeVer(IReadOnlySet<PermisoSeguridad> concedidos, string vista) =>
        concedidos.Contains(new(vista, SeguridadMvc.Ver)) ||
        (SeguridadMvc.EsCatalogo(vista) && concedidos.Contains(new(SeguridadMvc.TablasInsudb, SeguridadMvc.Ver)));

    private Task<IReadOnlySet<PermisoSeguridad>> PermisosAsync(int id, CancellationToken ct)
    {
        if (usuarioConsultado != id)
        {
            usuarioConsultado = id;
            permisos = CargarPermisosAsync(id, ct);
        }
        return permisos!;
    }

    private async Task<IReadOnlySet<PermisoSeguridad>> CargarPermisosAsync(int id, CancellationToken ct)
    {
        try { return await store.PermisosAsync(id, ct); }
        catch (Exception ex) when (!ct.IsCancellationRequested && ex is DbException or TimeoutException)
        {
            logger.LogWarning(ex, "No se pudieron comprobar los permisos de la cuenta {UserId}.", id);
            return new HashSet<PermisoSeguridad>();
        }
    }
}

public sealed class SeguridadCatalogoFilter(SeguridadAcceso acceso)
    : IAsyncAuthorizationFilter
{
    public async Task OnAuthorizationAsync(AuthorizationFilterContext context)
    {
        if (!acceso.PilotoHabilitado || context.ActionDescriptor is not ControllerActionDescriptor action ||
            action.ControllerTypeInfo.Namespace != "WEBVisualTime.Web.Insudb.Controllers")
            return;

        var http = context.HttpContext;
        var vista = action.ControllerName.ToUpperInvariant();
        if (!SeguridadMvc.EsCatalogo(vista))
            return;

        var ct = http.RequestAborted;
        var permiso = SeguridadMvc.AccionCatalogo(action.ActionName, http.Request.Method);
        if (!await acceso.PermiteCatalogoAsync(http.User, vista, permiso, ct))
            context.Result = new ForbidResult();
    }
}

public sealed record NodoSeguridad(MenuSeguridad Item, string? Controlador, IReadOnlyList<NodoSeguridad> Hijos);
