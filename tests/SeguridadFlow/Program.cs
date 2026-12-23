using System.Net;
using System.Reflection;
using System.Text.Json;
using System.Text.RegularExpressions;
using Microsoft.AspNetCore.Authentication.Cookies;
using Microsoft.AspNetCore.Authorization;
using Microsoft.AspNetCore.Hosting.Server;
using Microsoft.AspNetCore.Hosting.Server.Features;
using Microsoft.AspNetCore.Mvc.ApplicationParts;
using Microsoft.AspNetCore.Mvc.Controllers;
using WEBVisualTime.Entidades.ConsultaBeneficios;
using WEBVisualTime.Entidades.ConsultaDeducibles;
using WEBVisualTime.Entidades.CondicionesParticulares;
using WEBVisualTime.Entidades.Seguridad;
using WEBVisualTime.Servicios.CondicionesParticulares;
using WEBVisualTime.Servicios.Autenticacion;
using WEBVisualTime.Servicios.Insudb.DTOs.ACTIONS;
using WEBVisualTime.Servicios.Insudb.Services;
using WEBVisualTime.Servicios.Services.Common;
using WEBVisualTime.Web.Controllers;
using WEBVisualTime.Web.Infrastructure;

var builder = WebApplication.CreateBuilder(new WebApplicationOptions
{
    Args = args,
    ContentRootPath = AppContext.BaseDirectory
});
builder.WebHost.UseUrls("http://127.0.0.1:0");
builder.Logging.ClearProviders();
builder.Services.AddAuthentication(CookieAuthenticationDefaults.AuthenticationScheme)
    .AddCookie(options => options.Events.OnRedirectToAccessDenied = context =>
    {
        context.Response.StatusCode = 403;
        return Task.CompletedTask;
    });
builder.Services.AddSeguridadMvc();
builder.Services.AddSingleton<WEBVisualTime.Entidades.Autenticacion.INombresFrontOffice, NombresFrontOfficeDePrueba>();
builder.Services.AddScoped<ConsultaUsuariosAuditoria>();
builder.Services.AddAuthorizationBuilder()
    .SetFallbackPolicy(new AuthorizationPolicyBuilder().RequireAuthenticatedUser().Build());
var store = new FakeSeguridadStore();
builder.Services.AddSingleton<ISeguridadStore>(store);
builder.Services.AddSingleton<CondicionesExcelReader>();
var lotes = new LotesCondicionesDePrueba();
builder.Services.AddSingleton<ICargaCondicionesStore>(lotes);
var deducibles = new DeduciblesDePrueba();
builder.Services.AddSingleton<IConsultaDeduciblesStore>(deducibles);
var beneficios = new BeneficiosDePrueba();
builder.Services.AddSingleton<IConsultaBeneficiosStore>(beneficios);
builder.Services.AddSingleton<IFrontOfficeAuthentication, FakeFrontOffice>();
builder.Services.AddSingleton(DispatchProxy.Create<IACTIONSService, CatalogoSinDatos>());
builder.Services.AddControllersWithViews(options => options.Filters.Add<SeguridadCatalogoFilter>())
    .AddApplicationPart(typeof(SeguridadController).Assembly)
    .ConfigureApplicationPartManager(parts => parts.FeatureProviders.Add(new SoloSeguridad()));

await using var app = builder.Build();
app.UseRouting();
app.UseAuthentication();
app.Use((context, next) =>
{
    if (int.TryParse(context.Request.Headers["X-Test-Usuario"], out var id) && id is 101 or 102)
        context.User = VisualTimeAccess.CreatePrincipal(new(id, "Cuenta de QA", null));
    return next(context);
});
app.UseAuthorization();
app.MapControllerRoute("default", "{controller=Seguridad}/{action=Index}/{id?}");
await app.StartAsync();
var address = app.Services.GetRequiredService<IServer>().Features.Get<IServerAddressesFeature>()!.Addresses.Single();
using var http = new HttpClient(new HttpClientHandler { AllowAutoRedirect = false }) { BaseAddress = new Uri(address) };

Check((await http.GetAsync("/Seguridad")).StatusCode == HttpStatusCode.Redirect, "anonymous challenge");
http.DefaultRequestHeaders.Add("X-Test-Usuario", "101");
Check((await http.GetAsync("/Seguridad")).StatusCode == HttpStatusCode.Forbidden, "direct URL without permission");

store.Permisos.Add(new("SEGURIDAD", "VER"));
var sinPermisos = Sidebar(await http.GetStringAsync("/Seguridad"));
Check(!sinPermisos.Contains("Grupo piloto") && !sinPermisos.Contains("Primas desde Oracle") &&
    !sinPermisos.Contains("Réplica desde Oracle"), "all options require permission");
var verReplica = new PermisoSeguridad(SeguridadMvc.ReplicarBeneficios, SeguridadMvc.Ver);
store.Permisos.Add(verReplica);
Check(Sidebar(await http.GetStringAsync("/Seguridad")).Contains("Réplica desde Oracle"),
    "granted replication is visible without configuration");
Check((await http.GetAsync("/ConsultarBeneficios")).StatusCode == HttpStatusCode.Forbidden,
    "replication does not grant access to the standalone benefits query");
store.Permisos.Remove(verReplica);
var verBeneficios = new PermisoSeguridad(SeguridadMvc.VerBeneficios, SeguridadMvc.Ver);
store.Permisos.Add(verBeneficios);
Check(Sidebar(await http.GetStringAsync("/Seguridad")).Contains("Beneficios desde Oracle"),
    "Security can expose the standalone benefits query");
var consultaBeneficios = WebUtility.HtmlDecode(await http.GetStringAsync(
    "/ConsultarBeneficios?ramo=5&producto=2&modulo=7&cobertura=9&edad=30&fecha=2026-12-04&historico=true&pagina=2&tamano=20"));
Check(beneficios.Filtro is { Ramo: 5, Producto: 2, Modulo: 7, Cobertura: 9, Edad: 30, Historico: true } filtroBeneficios &&
    filtroBeneficios.Fecha == new DateOnly(2026, 12, 4) && beneficios.Pagina == 2,
    "benefits query forwards dependent filters, date and page");
Check(consultaBeneficios.Contains("Configuración del beneficio 81") &&
    consultaBeneficios.Contains("Deducible de prueba") && consultaBeneficios.Contains("Página 2 de 3") &&
    consultaBeneficios.Contains("Fecha=2026-12-04"),
    "benefits query renders detail and preserves filters in paging");
Check((await http.PostAsync("/ConsultarBeneficios/Index", new FormUrlEncodedContent([]))).StatusCode == HttpStatusCode.MethodNotAllowed,
    "benefits query only accepts GET");
Check((await http.GetAsync("/ConsultarDeducibles")).StatusCode == HttpStatusCode.Forbidden,
    "benefits permission does not grant access to deductibles");
store.Permisos.Remove(verBeneficios);
var verDeducibles = new PermisoSeguridad(SeguridadMvc.VerDeducibles, SeguridadMvc.Ver);
store.Permisos.Add(verDeducibles);
Check(Sidebar(await http.GetStringAsync("/Seguridad")).Contains("Ver Tabla Deducible"), "deductibles menu");
Check((await http.GetStringAsync("/ConsultarDeducibles")).Contains("Seleccione un producto") &&
    deducibles.Filtro is null, "no search before selecting a product");
var tabla = WebUtility.HtmlDecode(await http.GetStringAsync(
    "/ConsultarDeducibles?Producto=1&Modulo=60&TipoDefinicion=302&TipoAtributo=2&Pagina=2&Tamano=20"));
Check(deducibles.Filtro == new FiltroDeducibles(1, 60, 302, 2) && tabla.Contains("Página 2 de 3") &&
    tabla.Contains("TipoDefinicion=302") && tabla.Contains("TipoAtributo=2") && tabla.Contains("70000") &&
    tabla.Contains("01/01/2024 10:15:00") && tabla.Contains("Ver ficha"), "filters, pagination and detail");
Check(new[] { "70000", "NO", "SI", "0" }.All(valor => tabla.Contains($"<td class=\"fw-semibold text-break\">{valor}</td>")) &&
    tabla.Contains("2 — Importe") && tabla.Contains("<dt>Es requerido</dt><dd>1</dd>") &&
    tabla.Contains("<dt>Es editable</dt><dd>2</dd>"), "only deductibles values 1 and 2 are translated");
Check((await http.GetStringAsync("/ConsultarDeducibles?Producto=1&Modulo=99")).Contains("Revise el producto"),
    "invalid module");
Check((await http.PostAsync("/ConsultarDeducibles/Index", new FormUrlEncodedContent([]))).StatusCode == HttpStatusCode.MethodNotAllowed,
    "read-only deductibles");
store.Permisos.Remove(verDeducibles);
Check(!sinPermisos.Contains("Condiciones desde Oracle") &&
    (await http.GetAsync("/CargaCondiciones")).StatusCode == HttpStatusCode.Forbidden, "conditions require VER");
var verCondiciones = new PermisoSeguridad(SeguridadMvc.CargaCondiciones, SeguridadMvc.Ver);
var prepararCondiciones = new PermisoSeguridad(SeguridadMvc.CargaCondiciones, SeguridadMvc.Preparar);
store.Permisos.Add(verCondiciones);
Check(Sidebar(await http.GetStringAsync("/Seguridad")).Contains("Condiciones desde Oracle"),
    "the conditions menu follows VER");
Check(!(await http.GetStringAsync("/CargaCondiciones")).Contains("Revisar archivo"),
    "VER alone does not show the upload form");
Check((await http.PostAsync("/CargaCondiciones/Preparar", new FormUrlEncodedContent([]))).StatusCode == HttpStatusCode.Forbidden,
    "VER alone does not authorize a direct upload");
store.Permisos.Add(prepararCondiciones);
var condiciones = await http.GetStringAsync("/CargaCondiciones");
Check(!condiciones.Contains("name=\"fechaEfecto\"") && condiciones.Contains("Revisar archivo"), "Security grants the upload form without additional configuration");
var tokenCondiciones = WebUtility.HtmlDecode(Regex.Match(condiciones,
    "name=\"__RequestVerificationToken\"[^>]*value=\"([^\"]+)\"").Groups[1].Value);
Check(!string.IsNullOrWhiteSpace(tokenCondiciones), "conditions form generated antiforgery token");
Check((await http.PostAsync("/CargaCondiciones/Preparar", new FormUrlEncodedContent(
    new Dictionary<string, string> { ["__RequestVerificationToken"] = tokenCondiciones }))).StatusCode == HttpStatusCode.Redirect,
    "Security grants access to upload validation");
Check((await http.PostAsync("/CargaCondiciones/Confirmar", new FormUrlEncodedContent([]))).StatusCode == HttpStatusCode.Forbidden &&
    (await http.GetAsync("/CargaCondiciones/Reporte")).StatusCode == HttpStatusCode.Forbidden,
    "PREPARAR does not grant EJECUTAR or REPORTE");
var excel = ExcelCondicionesDePrueba.Crear("BASE",
    """<row r="2"><c r="A2"><v>1</v></c><c r="C2"><v>10</v></c><c r="G2"><v>301</v></c><c r="L2" t="inlineStr"><is><t>SI</t></is></c></row>""",
    relleno: 128 * 1024);
var directorioTemporal = Environment.GetEnvironmentVariable("ASPNETCORE_TEMP");
try
{
    // La carga supera el umbral predeterminado. Cualquier intento de usar disco fallaría.
    Environment.SetEnvironmentVariable("ASPNETCORE_TEMP", Path.Combine(Path.GetTempPath(), Guid.NewGuid().ToString("N")));
    using var formulario = new MultipartFormDataContent();
    formulario.Add(new StringContent(tokenCondiciones), "__RequestVerificationToken");
    formulario.Add(new ByteArrayContent(excel), "archivo", "muestra.xlsx");
    using var respuesta = await http.PostAsync("/CargaCondiciones/Preparar", formulario);
    Check(respuesta.StatusCode == HttpStatusCode.Redirect && lotes.Lote is not null,
        "an upload over the default threshold is reviewed without a disk buffer");
}
finally
{
    Environment.SetEnvironmentVariable("ASPNETCORE_TEMP", directorioTemporal);
}
var lote = lotes.Lote ?? throw new InvalidOperationException("No se guardó la revisión");
Check(lote.Revision.Efecto == new DateTime(2024, 1, 1) && lote.Autor == 101 && lote.Huella.Length == 64 && lote.Revision.Cambios.Single().Entrada.Valor == "1",
    "the repository receives the author, digest and review");
var verDetalle = $"/CargaCondiciones/Lote/{lote.Id}";
var descargar = $"/CargaCondiciones/Reporte/{lote.Id}";
var confirmar = $"/CargaCondiciones/Confirmar/{lote.Id}";
var informeCondiciones = new PermisoSeguridad(SeguridadMvc.CargaCondiciones, SeguridadMvc.Reporte);
var ejecutarCondiciones = new PermisoSeguridad(SeguridadMvc.CargaCondiciones, SeguridadMvc.Ejecutar);
store.Permisos.Add(informeCondiciones);
store.Permisos.Add(ejecutarCondiciones);
var detalleInicial = await http.GetStringAsync(verDetalle);
Check(detalleInicial.Contains("id=\"fechaEfecto\"") && detalleInicial.Contains("value=\"2024-01-01\""), "default date in detail");
FormUrlEncodedContent FormFecha(string fecha) => new(new Dictionary<string, string>
    { ["__RequestVerificationToken"] = tokenCondiciones, ["fechaEfecto"] = fecha });
var revisarFecha = $"/CargaCondiciones/RevisarFecha/{lote.Id}";
await http.PostAsync(revisarFecha, FormFecha("2024-02-29"));
Check(lotes.Lote?.Id == lote.Id && lotes.Lote.Revision.Efecto == new DateTime(2024, 2, 29) &&
    lotes.Lote.Revision.Cambios.Single().Entrada == lote.Revision.Cambios.Single().Entrada, "same batch and rows after date change");
await http.PostAsync(confirmar, FormFecha("2024-01-01"));
Check(lotes.Lote?.Estado == EstadoCargaCondiciones.Revisada, "stale date cannot publish");
using (var respuesta = await http.PostAsync(confirmar, FormFecha("2024-02-29")))
    Check(respuesta.StatusCode == HttpStatusCode.Redirect && lotes.Lote?.Estado == EstadoCargaCondiciones.EnCola,
        "the owner can confirm the reviewed batch");
var avance = $"/CargaCondiciones/Estado/{lote.Id}";
using (var progreso = JsonDocument.Parse(await http.GetStringAsync(avance)))
    Check(progreso.RootElement.GetProperty("estado").GetString() == "EnCola", "queued progress");
var detalleCarga = await http.GetStringAsync(verDetalle);
Check(detalleCarga.Contains("avance-condiciones") && detalleCarga.Contains("condiciones-progreso.js") &&
    detalleCarga.Contains("29/02/2024"), "progress and selected effective date");
using (var informe = JsonDocument.Parse(await http.GetStringAsync(descargar)))
    Check(informe.RootElement.GetProperty("Id").GetGuid() == lote.Id &&
        informe.RootElement.GetProperty("ConfirmadoPorNombre").GetString() == "Ana de Prueba",
        "the report includes the name of the confirmed batch owner");
Check((await http.GetStringAsync(verDetalle)).Contains("Ana de Prueba"), "the conditions detail displays the account name");
http.DefaultRequestHeaders.Remove("X-Test-Usuario");
http.DefaultRequestHeaders.Add("X-Test-Usuario", "102");
Check((await http.GetAsync(avance)).StatusCode == HttpStatusCode.NotFound &&
    (await http.GetAsync(verDetalle)).StatusCode == HttpStatusCode.NotFound &&
    (await http.GetAsync(descargar)).StatusCode == HttpStatusCode.NotFound, "other accounts cannot read the batch or its report");
http.DefaultRequestHeaders.Remove("X-Test-Usuario");
http.DefaultRequestHeaders.Add("X-Test-Usuario", "101");
store.Permisos.Remove(informeCondiciones);
store.Permisos.Remove(ejecutarCondiciones);
store.Permisos.Remove(verCondiciones);
Check((await http.GetAsync("/CargaCondiciones")).StatusCode == HttpStatusCode.Forbidden &&
    (await http.PostAsync("/CargaCondiciones/Preparar", new FormUrlEncodedContent([]))).StatusCode == HttpStatusCode.Forbidden,
    "revoking VER denies both viewing and preparing");
store.Permisos.Remove(prepararCondiciones);
var consulta = await http.GetStringAsync("/Seguridad");
Check(!consulta.Contains("Guardar elemento") && !consulta.Contains("Últimos cambios"), "restricted administration UI");
Check(!consulta.Contains("<summary class=\"text-white py-2\">Grupo piloto"), "empty menu group hidden");
Check((await PostAsync()).StatusCode == HttpStatusCode.Forbidden, "write denied with VER alone");
Check((await http.GetAsync("/Seguridad?seccion=auditoria")).StatusCode == HttpStatusCode.Forbidden, "audit route denied with VER alone");
Check((await http.GetAsync("/Seguridad?seccion=auditoria&usoModulos=true")).StatusCode == HttpStatusCode.Forbidden,
    "usage audit also requires administration permission");
Check(store.Usos.All(uso => uso.Actor == 101 && uso.Objeto == SeguridadMvc.CargaCondiciones) &&
    store.Usos.Any(uso => uso.Clave == "ABRIR") && store.Usos.Count(uso => uso.Clave == "CONFIRMAR") == 1 &&
    store.Usos.Count(uso => uso.Clave == "PREPARAR") == 2, "conditions audit logs authorized usage and excludes other accounts and requests");

store.Permisos.Add(new("SEGURIDAD", "ADMINISTRAR"));
store.Permisos.Add(new("VER_PRIMAS", "VER"));
var admin = await http.GetStringAsync("/Seguridad");
var versionPublicada = typeof(SeguridadController).Assembly.GetCustomAttribute<AssemblyInformationalVersionAttribute>()!
    .InformationalVersion.Split('+', 2)[0];
Check(WebUtility.HtmlDecode(admin).Contains($"Versión {versionPublicada}"), "the footer shows the version embedded in the published assembly");
Check(admin.Contains("Guardar rol") && !admin.Contains("Últimos cambios") && !admin.Contains("Guardar elemento"),
    "role creation is available by default with separate sections");
var historial = WebUtility.HtmlDecode(await http.GetStringAsync("/Seguridad?seccion=auditoria"));
Check(historial.Contains("Últimos cambios") && !historial.Contains("<td>CONFIRMAR</td>"), "administrative events remain separate");
var bitacora = WebUtility.HtmlDecode(await http.GetStringAsync("/Seguridad?seccion=auditoria&usoModulos=true"));
Check(bitacora.Contains("Últimos accesos y solicitudes") && bitacora.Contains("<td>Ana de Prueba</td>") &&
    !bitacora.Contains("<td>101</td>") &&
    bitacora.Contains("<td>CARGA_CONDICIONES</td>") && bitacora.Contains("<td>CONFIRMAR</td>") &&
    bitacora.Contains(store.Usos[0].Fecha),
    "the usage audit displays the FrontOffice account, timestamp, module and action");
var sidebar = Sidebar(admin);
Check(sidebar.Contains("Grupo piloto") && sidebar.Contains("Primas desde Oracle") && !sidebar.Contains("Réplica desde Oracle"),
    "dynamic menu exposes only granted views");
Check((await PostAsync()).StatusCode == HttpStatusCode.BadRequest, "antiforgery token required");
var token = WebUtility.HtmlDecode(Regex.Match(admin, "name=\"__RequestVerificationToken\"[^>]*value=\"([^\"]+)\"").Groups[1].Value);
Check(!string.IsNullOrWhiteSpace(token), "admin form generated antiforgery token");
Check((await PostAsync(token)).StatusCode == HttpStatusCode.Redirect && store.Actor == 101,
    "admin write uses authenticated actor");
store.SimularTimeout = true;
using (var error = await PostAsync(token))
{
    Check(error.StatusCode == HttpStatusCode.Redirect, "timeout returns to the form");
    var recuperado = WebUtility.HtmlDecode(await http.GetStringAsync(error.Headers.Location));
    Check(recuperado.Contains("Oracle agotó el tiempo") && recuperado.Contains("Referencia") &&
        recuperado.Contains("value=\"DISENADOR\"") && recuperado.Contains("value=\"Diseñador\"") &&
        recuperado.Contains("value=\"Descripción de prueba\""),
        "timeout preserves role fields and provides reference");
}
store.SimularTimeout = false;

var modulos = await http.GetStringAsync("/Seguridad?seccion=modulos");
Check(modulos.Contains("value=\"CARGAR_PRIMAS\"") && modulos.Contains("value=\"VER_PRIMAS\"") &&
    modulos.Contains("value=\"TABLAS_INSUDB\""), "legacy modules are available in Security");
Check(modulos.Contains("Guardar módulo") && modulos.Contains("value=\"ACTIONS\"") && !modulos.Contains("Guardar rol"),
    "module registration uses known catalog screens");
var guardado = await http.PostAsync("/Seguridad/GuardarVista", new FormUrlEncodedContent(new Dictionary<string, string>
{
    ["vista"] = "ACTIONS", ["nombre"] = "Acciones", ["activo"] = "true", ["__RequestVerificationToken"] = token
}));
Check(guardado.StatusCode == HttpStatusCode.Redirect && store.Vista?.Codigo == "ACTIONS" &&
    store.AccionesVista.Contains("CREAR"), "module registration seeds supported catalog actions");
Check(modulos.Contains("value=\"CARGA_CONDICIONES\""), "conditions module can be registered from the UI");
using var condicionesGuardadas = await http.PostAsync("/Seguridad/GuardarVista", new FormUrlEncodedContent(new Dictionary<string, string>
{
    ["vista"] = "CARGA_CONDICIONES", ["nombre"] = "Carga Condiciones Particulares", ["activo"] = "true", ["__RequestVerificationToken"] = token
}));
Check(condicionesGuardadas.StatusCode == HttpStatusCode.Redirect && store.Vista?.Codigo == "CARGA_CONDICIONES" &&
    store.AccionesVista.ToHashSet().SetEquals(["VER", "PREPARAR", "EJECUTAR", "REPORTE"]), "conditions module seeds all required actions");
store.Vista = new("ACTIONS", "Acciones");
store.Permisos.Add(new("ACTIONS", "VER"));
Check((await http.GetAsync("/ACTIONS/Create")).StatusCode == HttpStatusCode.Forbidden, "registered catalog blocks writes without permission");
store.Permisos.Add(new("ACTIONS", "CREAR"));
Check((await http.GetAsync("/ACTIONS/Create")).StatusCode == HttpStatusCode.OK, "registered catalog permits authorized creation form");

store.Vista = null;
store.Permisos.Remove(new("ACTIONS", "VER"));
store.Permisos.Remove(new("ACTIONS", "CREAR"));
Check((await http.GetAsync("/ACTIONS")).StatusCode == HttpStatusCode.Forbidden, "an unregistered catalog does not grant access by default");
store.CatalogoInsudb = true;
Check((await http.GetAsync("/ACTIONS")).StatusCode == HttpStatusCode.Forbidden, "global scope protects a catalog without an individual registration");
Check(!Sidebar(await http.GetStringAsync("/Seguridad")).Contains("id=\"collapseInsudb\""), "legacy INSUDB group hidden without global read");
store.Permisos.Add(new(SeguridadMvc.TablasInsudb, SeguridadMvc.Ver));
Check((await http.GetAsync("/ACTIONS")).StatusCode == HttpStatusCode.OK, "global read reaches catalogs without individual registrations");
Check(Sidebar(await http.GetStringAsync("/Seguridad")).Contains("id=\"collapseInsudb\""), "legacy INSUDB group visible with global read");
Check((await http.GetAsync("/ACTIONS/Create")).StatusCode == HttpStatusCode.Forbidden, "global read does not allow opening the creation form");
Check((await http.PostAsync("/ACTIONS/Create", new FormUrlEncodedContent([]))).StatusCode == HttpStatusCode.Forbidden,
    "global read does not authorize a direct write");
store.Vista = new("ACTIONS", "Acciones", false);
Check((await http.GetAsync("/ACTIONS")).StatusCode == HttpStatusCode.Forbidden, "deactivated catalog denies global read");
Check(!Sidebar(await http.GetStringAsync("/Seguridad")).Contains("href=\"/ACTIONS\""), "deactivated catalog is hidden from the global menu");
store.Vista = new("ACTIONS", "Acciones");
store.Permisos.Add(new("ACTIONS", "CREAR"));
Check((await http.GetAsync("/ACTIONS/Create")).StatusCode == HttpStatusCode.OK, "catalog-specific write combines with global read");
store.Permisos.Remove(new(SeguridadMvc.TablasInsudb, SeguridadMvc.Ver));
Check((await http.GetAsync("/ACTIONS")).StatusCode == HttpStatusCode.Forbidden, "global catalog access revoked on next request");

store.Permisos.Remove(new("SEGURIDAD", "ADMINISTRAR"));
Check((await PostAsync(token)).StatusCode == HttpStatusCode.Forbidden, "revocation takes effect on the next request");

Console.WriteLine("SeguridadFlow: políticas, menú, auditoría del actor y revocación verificados.");
await app.StopAsync();

Task<HttpResponseMessage> PostAsync(string? token = null) =>
    http.PostAsync("/Seguridad/GuardarRol", new FormUrlEncodedContent(new Dictionary<string, string>
    {
        ["rol"] = "DISENADOR",
        ["nombre"] = "Diseñador",
        ["descripcion"] = "Descripción de prueba",
        ["activo"] = "true",
        ["__RequestVerificationToken"] = token ?? ""
    }));

static void Check(bool passed, string scenario)
{
    if (!passed)
        throw new InvalidOperationException(scenario);
}

static string Sidebar(string html) =>
    WebUtility.HtmlDecode(html[..html.IndexOf("<h1>Seguridad</h1>", StringComparison.Ordinal)]);

sealed class SoloSeguridad : IApplicationFeatureProvider<ControllerFeature>
{
    public void PopulateFeature(IEnumerable<ApplicationPart> parts, ControllerFeature feature)
    {
        foreach (var controller in feature.Controllers.Where(t => t.AsType() != typeof(SeguridadController) &&
            t.AsType() != typeof(CargaCondicionesController) &&
            t.AsType() != typeof(ConsultarDeduciblesController) &&
            t.AsType() != typeof(ConsultarBeneficiosController) &&
            t.AsType() != typeof(WEBVisualTime.Web.Insudb.Controllers.ACTIONSController)).ToArray())
            feature.Controllers.Remove(controller);
    }
}

sealed class DeduciblesDePrueba : IConsultaDeduciblesStore
{
    public FiltroDeducibles? Filtro { get; private set; }
    public Task<CatalogosDeducibles> CatalogosAsync(int? producto, CancellationToken ct) =>
        Task.FromResult(new CatalogosDeducibles([new(1, "Producto de prueba")],
            [new(60, null)], [new(302, "Deducible")], [new(2, "Importe")]));

    public Task<PaginaDeducibles> ConsultarAsync(FiltroDeducibles filtro, int pagina, int tamano, CancellationToken ct)
    {
        Filtro = filtro;
        var fila = new FilaDeducible(5, new(1, "Producto de prueba"), new(60, null), 0, new(302, "Deducible"), "70000",
                new(2, "Importe"), new DateTime(2024, 1, 1, 10, 15, 0), null, null, 1, "1", "2");
        return Task.FromResult(new PaginaDeducibles(
            [fila, fila with { Valor = "2" }, fila with { Valor = "1" }, fila with { Valor = "0" }], 42));
    }
}

sealed class BeneficiosDePrueba : IConsultaBeneficiosStore
{
    public FiltroBeneficios? Filtro { get; private set; }
    public int Pagina { get; private set; }

    public Task<CatalogosBeneficios> CatalogosAsync(int? ramo, int? producto, int? modulo, CancellationToken ct) =>
        Task.FromResult(new CatalogosBeneficios([new(5, "Salud")], [new(2, "Producto de prueba")],
            [new(7, "Plan de prueba")], [new(9, "Cobertura de prueba")], [], [], [], []));

    public Task<PaginaBeneficios> ConsultarAsync(FiltroBeneficios filtro, int pagina, int tamano, CancellationToken ct)
    {
        Filtro = filtro;
        Pagina = pagina;
        return Task.FromResult(new PaginaBeneficios(
            [new("Plan de prueba", "Cobertura de prueba", 81, "Consulta médica",
                new DateTime(2026, 12, 1), null, "Vigente", 250.50m, 10m,
                [new("Tipo de deducible", "Deducible de prueba")])], 45));
    }
}

public class CatalogoSinDatos : DispatchProxy
{
    protected override object? Invoke(MethodInfo? targetMethod, object?[]? args) =>
        targetMethod?.Name == nameof(IACTIONSService.GetListPageAsync)
            ? Task.FromResult(new PagedResult<ACTIONSDto>([], 0, 1, 20))
            : throw new NotSupportedException();
}

sealed class LotesCondicionesDePrueba : ICargaCondicionesStore
{
    public LoteCondiciones? Lote { get; private set; }

    public Task<RevisionCondiciones> RevisarAsync(IReadOnlyList<FilaCondicion> filas, DateTime fecha, CancellationToken ct)
    {
        return Task.FromResult(new RevisionCondiciones(fecha,
            filas.Select(fila => VigenciasCondiciones.Revisar(fila, fecha, [])).ToArray()));
    }

    public Task CrearAsync(LoteCondiciones lote, CancellationToken ct)
    {
        Lote = lote;
        return Task.CompletedTask;
    }

    public Task<IReadOnlyList<ResumenLoteCondiciones>> RecientesAsync(int usuario, CancellationToken ct) =>
        Task.FromResult<IReadOnlyList<ResumenLoteCondiciones>>(Lote is { } lote && lote.Autor == usuario
            ? [new(lote.Id, lote.Archivo, lote.Revision.Efecto, lote.Revision.Cambios.Length, lote.Estado, lote.ConfirmadoPor)]
            : []);

    public Task<LoteCondiciones?> LeerAsync(Guid id, int usuario, CancellationToken ct) =>
        Task.FromResult(Lote is { } lote && lote.Id == id && lote.Autor == usuario ? lote : null);

    public Task<bool> ActualizarRevisionAsync(Guid id, int usuario, DateTime anterior, RevisionCondiciones revision, CancellationToken ct)
    {
        if (Lote is not { } lote || lote.Id != id || lote.Autor != usuario ||
            lote.Estado != EstadoCargaCondiciones.Revisada || lote.Revision.Efecto != anterior)
            return Task.FromResult(false);
        Lote = lote with { Revision = revision };
        return Task.FromResult(true);
    }

    public Task ConfirmarAsync(Guid id, int usuario, DateTime efecto, CancellationToken ct)
    {
        if (Lote is { } lote && lote.Id == id && lote.Autor == usuario && lote.Revision.Efecto == efecto && lote.Estado == EstadoCargaCondiciones.Revisada)
            Lote = lote with { Estado = EstadoCargaCondiciones.EnCola, ConfirmadoPor = usuario };
        return Task.CompletedTask;
    }

    public Task ProcesarPendientesAsync(CancellationToken ct) => throw new NotSupportedException();
}

sealed class FakeFrontOffice : IFrontOfficeAuthentication
{
    public Task<FrontOfficeAccount?> ValidateAsync(string email, string password, CancellationToken ct) =>
        throw new NotSupportedException();
    public Task<FrontOfficeAccount?> GetActiveAccountAsync(int userId, CancellationToken ct) =>
        Task.FromResult<FrontOfficeAccount?>(new(userId, "Cuenta de QA", null));
}

sealed class FakeSeguridadStore : ISeguridadStore
{
    public HashSet<PermisoSeguridad> Permisos { get; } = [];
    public int? Actor { get; private set; }
    public bool SimularTimeout { get; set; }
    public VistaSeguridad? Vista { get; set; }
    public bool? CatalogoInsudb { get; set; }
    public IReadOnlyList<string> AccionesVista { get; private set; } = [];
    public List<EventoSeguridad> Usos { get; } = [];
    private readonly MenuSeguridad[] menu =
    [
        new("GRUPO", null, null, "Grupo piloto", null, 10, true),
        new("VER_PRIMAS", "GRUPO", "VER_PRIMAS", "Primas desde Oracle", null, 10, true),
        new("REPLICAR", "GRUPO", "REPLICAR_BENEFICIOS", "Réplica desde Oracle", null, 20, true),
        new("VER_DEDUCIBLES", "GRUPO", "VER_DEDUCIBLES", "Ver Tabla Deducible", null, 50, true),
        new("VER_BENEFICIOS", "GRUPO", "VER_BENEFICIOS", "Beneficios desde Oracle", null, 40, true),
        new("CONDICIONES", "GRUPO", "CARGA_CONDICIONES", "Condiciones desde Oracle", null, 30, true)
    ];

    public Task<IReadOnlySet<PermisoSeguridad>> PermisosAsync(int userId, CancellationToken ct) =>
        Task.FromResult<IReadOnlySet<PermisoSeguridad>>(Permisos.ToHashSet());
    public Task<IReadOnlyList<MenuSeguridad>> MenuAsync(CancellationToken ct) =>
        Task.FromResult<IReadOnlyList<MenuSeguridad>>(menu);
    public Task<CatalogoSeguridad> CatalogoAsync(string rol, CancellationToken ct, bool soloUsoModulos = false) =>
        Task.FromResult(new CatalogoSeguridad(
            [new("ADMINISTRADOR", "Administrador", null, true)], Vista is null ? [] : [Vista],
            [], new HashSet<PermisoSeguridad>(), [], menu, soloUsoModulos ? Usos.ToArray() : []));
    public Task RegistrarUsoModuloAsync(int actor, string modulo, string accion, CancellationToken ct)
    {
        Usos.Add(new(DateTimeOffset.UtcNow.ToString("yyyy-MM-dd HH:mm:ss zzz"), actor, "USO_MODULO", modulo, accion, null));
        return Task.CompletedTask;
    }
    public Task<bool?> EstadoVistaAsync(string vista, CancellationToken ct) =>
        Task.FromResult(vista == SeguridadMvc.TablasInsudb ? CatalogoInsudb : Vista?.Codigo == vista ? Vista.Activo : null);
    public Task<IReadOnlySet<string>> VistasInactivasAsync(CancellationToken ct) =>
        Task.FromResult<IReadOnlySet<string>>(Vista is { Activo: false } inactiva ? new HashSet<string> { inactiva.Codigo } : new HashSet<string>());
    public Task GuardarVistaAsync(int actor, VistaSeguridad vista, IReadOnlyList<string> acciones, CancellationToken ct)
    {
        Actor = actor;
        Vista = vista;
        AccionesVista = acciones;
        return Task.CompletedTask;
    }
    public Task GuardarRolAsync(int actor, RolSeguridad rol, CancellationToken ct)
    {
        if (SimularTimeout)
            throw new CambioSeguridadException(FalloCambioSeguridad.TiempoAgotado, new TimeoutException());
        Actor = actor;
        return Task.CompletedTask;
    }
    public Task AsignarPermisoAsync(int actor, string rol, PermisoSeguridad permiso, bool conceder, CancellationToken ct) =>
        throw new NotSupportedException();
    public Task AsignarRolAsync(int actor, string rol, int userId, bool activo, CancellationToken ct) =>
        throw new NotSupportedException();
    public Task GuardarMenuAsync(int actor, MenuSeguridad item, CancellationToken ct) =>
        throw new NotSupportedException();
}
