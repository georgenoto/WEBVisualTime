using System.Net;
using System.Reflection;
using System.Text.RegularExpressions;
using Microsoft.AspNetCore.Authentication.Cookies;
using Microsoft.AspNetCore.Authorization;
using Microsoft.AspNetCore.Hosting.Server;
using Microsoft.AspNetCore.Hosting.Server.Features;
using Microsoft.AspNetCore.Mvc.ApplicationParts;
using Microsoft.AspNetCore.Mvc.Controllers;
using WEBVisualTime.Entidades.ImportacionPrimas;
using WEBVisualTime.Entidades.Seguridad;
using WEBVisualTime.Servicios.Autenticacion;
using WEBVisualTime.Servicios.ImportacionPrimas;
using WEBVisualTime.Web.Controllers;
using WEBVisualTime.Web.Infrastructure;

var builder=WebApplication.CreateBuilder(args);
builder.WebHost.UseUrls("http://127.0.0.1:0");builder.Logging.ClearProviders();
builder.Services.AddSeguridadMvc();
builder.Services.AddSingleton<WEBVisualTime.Entidades.Autenticacion.INombresFrontOffice, NombresFrontOfficeDePrueba>();
builder.Services.AddScoped<ConsultaUsuariosAuditoria>();
builder.Services.AddAuthentication(CookieAuthenticationDefaults.AuthenticationScheme)
    .AddCookie(options => options.Events.OnRedirectToAccessDenied = context =>
    {
        context.Response.StatusCode = 403;
        return Task.CompletedTask;
    });
var permisos = DispatchProxy.Create<ISeguridadStore, SeguridadDePrueba>();
builder.Services.AddSingleton(permisos);
var seguridad = (SeguridadDePrueba)permisos;
var concedidos = seguridad.Permisos;
foreach (var accion in SeguridadMvc.AccionesModulo(SeguridadMvc.CargarPrimas))
    concedidos.Add(new(SeguridadMvc.CargarPrimas, accion));
builder.Services.AddAuthorizationBuilder()
    .SetFallbackPolicy(new AuthorizationPolicyBuilder().RequireAuthenticatedUser().Build());
var store=new FakeStore();builder.Services.AddSingleton<IPrimaImportacionStore>(store);builder.Services.AddSingleton<PrimaExcelReader>();
builder.Services.AddControllersWithViews().AddApplicationPart(typeof(CargarPrimasController).Assembly).ConfigureApplicationPartManager(m=>m.FeatureProviders.Add(new OnlyPrimas()));
await using var app=builder.Build();
app.UseRouting();
app.Use((context, next) =>
{
    context.User = VisualTimeAccess.CreatePrincipal(new FrontOfficeAccount(123, "Cuenta de QA", 7));
    return next(context);
});
app.UseAuthorization();
app.MapControllerRoute("default","{controller=CargarPrimas}/{action=Index}/{id?}");await app.StartAsync();
var address=app.Services.GetRequiredService<IServer>().Features.Get<IServerAddressesFeature>()!.Addresses.Single();
using var http=new HttpClient(new HttpClientHandler{CookieContainer=new CookieContainer(),AllowAutoRedirect=true}){BaseAddress=new Uri(address)};
int checks=0;
void Check(bool yes,string message){if(!yes)throw new Exception(message);checks++;}
async Task<string> Get(string url){var r=await http.GetAsync(url);Check(r.StatusCode==HttpStatusCode.OK,$"GET {url}: {r.StatusCode}");return await r.Content.ReadAsStringAsync();}
string Token(string html)=>WebUtility.HtmlDecode(Regex.Match(html,"name=\"__RequestVerificationToken\"[^>]*value=\"([^\"]+)\"").Groups[1].Value);
async Task<string> Post(string action,string token,params(string Name,string Value)[] values)
{
 var data=values.Select(v=>new KeyValuePair<string,string>(v.Name,v.Value)).Append(new("__RequestVerificationToken",token));
 var r=await http.PostAsync("/CargarPrimas/"+action,new FormUrlEncodedContent(data));Check(r.StatusCode==HttpStatusCode.OK,$"POST {action}: {r.StatusCode}");return await r.Content.ReadAsStringAsync();
}
var html=await Get("/CargarPrimas");Check(html.Contains("Cargar Primas Por Producto")&&html.Contains("/CargarPrimas")&&!html.Contains("Replicar Tabla de Beneficios"),"Only granted options appear");
Check(!string.IsNullOrEmpty(Token(html)),"Antiforgery generated");
using (var archivo = new MultipartFormDataContent())
{
    archivo.Add(new StringContent(Token(html)), "__RequestVerificationToken");
    archivo.Add(new StringContent("999"), "autor");
    archivo.Add(new ByteArrayContent(ExcelPrimasDePrueba.Book()), "archivo", "muestra.xlsx");
    using var importacion = await http.PostAsync("/CargarPrimas/Importar", archivo);
    Check(importacion.IsSuccessStatusCode && store.Autor == 123,
        "the import author is the FrontOffice USERID rather than the submitted value or Oracle code");
}
var denied=await http.PostAsync("/CargarPrimas/Ejecutar",new FormUrlEncodedContent(new Dictionary<string,string>{{"id",FakeStore.Id}}));Check(denied.StatusCode==HttpStatusCode.BadRequest,"Mutation without antiforgery denied");
html=await Get("/CargarPrimas/Seleccionar/"+FakeStore.Id);Check(html.Contains("Seleccionar roles")&&html.Contains("Seleccionar regionales")&&!html.Contains("name=\"usuario\""),"Selection uses the authenticated user");
Check(html.Contains("4. Eliminar primas actuales del producto")&&html.Contains("Todas las regionales")&&html.Contains("name=\"regionalesEliminar\""),"Optional purge step rendered after regionales");
html=await Post("Preparar",Token(html),("id",FakeStore.Id),("roles","2"),("roles","21"),("regionales","1"),("usuario","999"),("fechaEfecto","2026-01-02"),("eliminarPrimas","true"),("regionalesEliminar","1"));
Check(store.Plan?.Usuario == 7, "Oracle actor comes from the authenticated account");
Check(store.Plan?.Total==120,"Frozen expansion volume");
Check(store.Plan!.EliminarPrimasPrevias&&store.Plan.RegionalesAEliminar.SequenceEqual([1])&&!store.Plan.EliminarTodasLasRegionales,"Purge offices stored in the frozen plan");
Check(html.Contains("Se eliminarán primas existentes")&&html.Contains("las regionales 1"),"Review states the purge scope");
Check(store.Plan?.FechaEfecto==new DateTime(2026,1,2)&&html.Contains("02/01/2026")&&html.Contains("DNULLDATE"),"Effective date and renewal scope are explicit in review");
Check(html.Contains("clave primaria completa de 16 campos")&&html.Contains("aunque cambien los rangos")&&!html.Contains("mismos rangos"),"Review explains primary-key deduplication and closure across different bands");
Check(store.Plan!.Item(0).Fila.Efecto==new DateTime(2026,1,2)&&store.Doc.Filas[0].Efecto==new DateTime(2025,1,1),"New effective date overrides Excel without changing original");
Check(html.Contains("120 tarifas")&&html.Contains("Cambiar selección"),"Review and edit link");
Check(!html.Contains("<script>source</script>")&&html.Contains("&lt;script&gt;source&lt;/script&gt;"),"Spreadsheet descriptions HTML encoded");
Check(html.Contains("Página 1 de 3"),"Review paginated");
html=await Get("/CargarPrimas/Revisar/"+FakeStore.Id+"?pagina=999");Check(html.Contains("Página 3 de 3"),"Pagination bounded");
var revision=WebUtility.HtmlDecode(Regex.Match(html,"name=\"revision\" value=\"([^\"]+)\"").Groups[1].Value);
Check(revision.Length==64,"Review digest");
var eliminar = new PermisoSeguridad(SeguridadMvc.CargarPrimas, SeguridadMvc.EliminarPrimas);
concedidos.Remove(eliminar);
using (var respuesta = await http.PostAsync("/CargarPrimas/Ejecutar", new FormUrlEncodedContent(
    new Dictionary<string,string> { ["id"]=FakeStore.Id, ["revision"]=revision, ["confirmar"]="true", ["__RequestVerificationToken"]=Token(html) })))
    Check(respuesta.StatusCode==HttpStatusCode.Forbidden&&store.State=="REVISADO","Execution rechecks the deletion permission");
concedidos.Add(eliminar);
html=await Post("Ejecutar",Token(html),("id",FakeStore.Id),("revision",revision),("confirmar","true"));
Check(store.State=="EN_COLA"&&store.ConfirmadoPor==123&&html.Contains("Carga y conciliación"),"Confirm queues import with FrontOffice USERID");
Check(html.Contains("Importó: jprueba") && html.Contains("Confirmó: jprueba"),
    "the history uses the username when only a username is available");
Check(seguridad.Usos.Count(uso => uso == (123, SeguridadMvc.CargarPrimas, "EJECUTAR")) == 1 &&
    seguridad.Usos.Contains((123, SeguridadMvc.CargarPrimas, "ABRIR")),
    "opening and authorized execution are audited with FrontOffice USERID");
html=await Post("Pausar",Token(html),("id",FakeStore.Id));Check(store.State=="PAUSADO"&&html.Contains("Reanudar carga"),"Pause");
html=await Post("CambiarConfiguracion",Token(html),("id",FakeStore.Id));Check(store.State=="BORRADOR"&&html.Contains("2026-01-02"),"Paused import can revise date retaining selection");
html=await Post("Preparar",Token(html),("id",FakeStore.Id),("roles","2"),("roles","21"),("regionales","1"),("fechaEfecto",""));Check(store.State=="BORRADOR","Missing effective date cannot produce a reviewed plan");
html=await Post("Preparar",Token(html),("id",FakeStore.Id),("roles","2"),("roles","21"),("regionales","1"),("fechaEfecto","2026-01-02"));
Check(store.Plan?.EliminarPrimasPrevias==false&&store.Plan!.RegionalesAEliminar.Length==0,"Purge is optional: omitting it keeps the usual renewal");
Check(html.Contains("No se eliminarán primas existentes"),"Review explains when nothing is deleted");
store.State="PAUSADO";
html=await Post("Reanudar",Token(html),("id",FakeStore.Id));Check(store.State=="EN_COLA"&&store.ConfirmadoPor==123,"Resume records the authorizing account");
var entradasAntesDeConsultar = seguridad.Usos.Count;
var response=await http.GetAsync("/CargarPrimas/Estado/"+FakeStore.Id);Check(response.StatusCode==HttpStatusCode.OK&&(await response.Content.ReadAsStringAsync()).Contains("EN_COLA"),"Polling JSON");
Check(seguridad.Usos.Count == entradasAntesDeConsultar, "automatic status polling does not generate audit rows");
response=await http.GetAsync("/CargarPrimas/DescargarInforme/"+FakeStore.Id);Check(response.Content.Headers.ContentType?.MediaType=="application/json"&&response.Content.Headers.ContentDisposition?.FileName?.Contains("primas-")==true,"Download report");
store.Plan=store.Plan! with{TarifasAnterioresCerradas=60};store.State="COMPLETADO";
html=await Get("/CargarPrimas/Progreso/"+FakeStore.Id);Check(html.Contains("Tarifas anteriores cerradas")&&html.Contains("02/01/2026"),"Completion displays closed versions and effective date");
response=await http.GetAsync("/CargarPrimas/DescargarInforme/"+FakeStore.Id);var report=await response.Content.ReadAsStringAsync();Check(report.Contains("TarifasAnterioresCerradas")&&report.Contains("2026-01-02"),"Audit report includes renewal result");
Check(report.Contains("\"AutorNombre\": \"jprueba\"") && report.Contains("\"ConfirmadoPorNombre\": \"jprueba\""),
    "the premiums report includes both account names");
html=await Post("Preparar",Token(html),("id",FakeStore.Id),("roles","2"),("roles","21"),("regionales","1"),("fechaEfecto","2026-01-02"),("eliminarPrimas","true"),("todasRegionales","true"));
Check(store.Plan?.EliminarTodasLasRegionales==true&&store.Plan!.EliminarPrimasPrevias&&store.Plan.RegionalesAEliminar.Length==0,"All-regionales purge stored without an explicit list");
Check(html.Contains("todas las regionales"),"Review states the all-regionales purge");
response=await http.GetAsync("/CargarPrimas/DescargarInforme/"+FakeStore.Id);report=await response.Content.ReadAsStringAsync();
Check(report.Contains("Eliminacion")&&report.Contains("TODAS")&&report.Contains("Activa"),"Audit report includes purge configuration");
concedidos.Remove(new(SeguridadMvc.CargarPrimas, SeguridadMvc.Preparar));
html=await Get("/CargarPrimas");Check(!html.Contains("enctype=\"multipart/form-data\""),"Without PREPARAR the form is hidden");
response=await http.PostAsync("/CargarPrimas/Importar", new FormUrlEncodedContent([]));
Check(response.StatusCode==HttpStatusCode.Forbidden,"Direct upload requires PREPARAR");
concedidos.Remove(new(SeguridadMvc.CargarPrimas, SeguridadMvc.Ver));
Check((await http.GetAsync("/CargarPrimas")).StatusCode==HttpStatusCode.Forbidden,"Revoking VER blocks direct access");
Console.WriteLine($"PrimaFlow: {checks} comprobaciones HTTP correctas.");await app.StopAsync();

public sealed class OnlyPrimas:IApplicationFeatureProvider<ControllerFeature>
{
 public void PopulateFeature(IEnumerable<ApplicationPart> parts,ControllerFeature feature)
 {foreach(var c in feature.Controllers.Where(t=>t.AsType()!=typeof(CargarPrimasController)).ToArray())feature.Controllers.Remove(c);}
}
public sealed class FakeStore:IPrimaImportacionStore
{
 public const string Id="11111111111111111111111111111111";
 public string State="BORRADOR";public PrimaPlan? Plan;
 public int? ConfirmadoPor { get; private set; }
 public PrimaDocumento Doc=new("test.xlsx",new string('A',64),Enumerable.Range(0,60).Select(i=>new PrimaFila(i+3,"<script>source</script>",5,1,new(2025,1,1),10,5,2,2,1,2,0,1,i,i,100.1234m,200.4321m,1,1)).ToList());
 public int? Autor { get; private set; }
 public Task<string> CrearAsync(PrimaDocumento d,byte[] b,int autor,CancellationToken ct)
 { Autor=autor; return Task.FromResult(Id); }
 public Task<PrimaDocumento> DocumentoAsync(string id,CancellationToken ct)=>Task.FromResult(Doc);
 public Task<PrimaPlan?> PlanAsync(string id,CancellationToken ct)=>Task.FromResult(Plan);
 public Task<PrimaEstado> EstadoAsync(string id,CancellationToken ct)=>Task.FromResult(new PrimaEstado(Id,Doc.Archivo,State,Plan?.Total??0,0,0,0,null,DateTime.Today,Autor,ConfirmadoPor));
 public async Task<List<PrimaEstado>> RecientesAsync(CancellationToken ct)=>[await EstadoAsync(Id,ct)];
 public Task<PrimaCatalogos> CatalogosAsync(CancellationToken ct)=>Task.FromResult(new PrimaCatalogos([new(2,"Titular"),new(21,"Padres")],[new(1,"Santa Cruz")]));
 public Task ConfigurarAsync(string id,PrimaPlan plan,CancellationToken ct){Plan=plan;State="REVISADO";return Task.CompletedTask;}
 public Task EncolarAsync(string id,string revision,int confirmadoPor,CancellationToken ct){State="EN_COLA";ConfirmadoPor=confirmadoPor;return Task.CompletedTask;}
 public Task ReanudarAsync(string id,string revision,int confirmadoPor,CancellationToken ct){State="EN_COLA";ConfirmadoPor=confirmadoPor;return Task.CompletedTask;}
 public Task PausarAsync(string id,CancellationToken ct){State="PAUSADO";return Task.CompletedTask;}
 public Task EditarAsync(string id,CancellationToken ct){State="BORRADOR";return Task.CompletedTask;}
 public Task<bool> ProcesarSiguienteAsync(CancellationToken ct)=>Task.FromResult(false);
}
