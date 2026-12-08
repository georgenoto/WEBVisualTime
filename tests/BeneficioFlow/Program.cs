using System.Net;
using System.Reflection;
using System.Text.RegularExpressions;
using Microsoft.AspNetCore.Authentication.Cookies;
using Microsoft.AspNetCore.Authorization;
using Microsoft.AspNetCore.Hosting.Server;
using Microsoft.AspNetCore.Hosting.Server.Features;
using Microsoft.AspNetCore.Mvc.ApplicationParts;
using Microsoft.AspNetCore.Mvc.Controllers;
using WEBVisualTime.Entidades.ReplicaBeneficios;
using WEBVisualTime.Entidades.Seguridad;
using WEBVisualTime.Servicios.Autenticacion;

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
var concesiones = seguridad.Permisos;
seguridad.Menu.Add(new("MENU_REPL_BENEFICIOS", null, SeguridadMvc.ReplicarBeneficios,
    "Replicar Tabla de Beneficios", null, 10, true));
builder.Services.AddAuthorizationBuilder()
    .SetFallbackPolicy(new AuthorizationPolicyBuilder().RequireAuthenticatedUser().Build());
var store=new FakeStore();builder.Services.AddSingleton<IReplicaBeneficiosStore>(store);
builder.Services.AddHostedService<ReplicaBeneficiosWorker>();
builder.Services.AddControllersWithViews().AddApplicationPart(typeof(ReplicarBeneficiosController).Assembly).ConfigureApplicationPartManager(m=>m.FeatureProviders.Add(new OnlyBeneficios()));
await using var app=builder.Build();
app.UseRouting();
app.UseAuthentication();
app.Use((context, next) =>
{
    context.User = VisualTimeAccess.CreatePrincipal(new FrontOfficeAccount(123, "Cuenta de QA", 7));
    return next(context);
});
app.UseAuthorization();
app.MapControllerRoute("default","{controller=ReplicarBeneficios}/{action=Index}/{id?}");await app.StartAsync();
var address=app.Services.GetRequiredService<IServer>().Features.Get<IServerAddressesFeature>()!.Addresses.Single();
using var http=new HttpClient(new HttpClientHandler{CookieContainer=new CookieContainer(),AllowAutoRedirect=true}){BaseAddress=new Uri(address)};
int checks=0;
void Check(bool yes,string message){if(!yes)throw new Exception(message);checks++;}
async Task<string> Get(string url){var r=await http.GetAsync(url);Check(r.StatusCode==HttpStatusCode.OK,$"GET {url}: {r.StatusCode}");return await r.Content.ReadAsStringAsync();}
string Token(string html)=>WebUtility.HtmlDecode(Regex.Match(html,"name=\"__RequestVerificationToken\"[^>]*value=\"([^\"]+)\"").Groups[1].Value);
async Task<string> Post(string action,string token,params(string Name,string Value)[] values)
{
 var data=values.Select(v=>new KeyValuePair<string,string>(v.Name,v.Value)).Append(new("__RequestVerificationToken",token));
 var r=await http.PostAsync("/ReplicarBeneficios/"+action,new FormUrlEncodedContent(data));Check(r.StatusCode==HttpStatusCode.OK,$"POST {action}: {r.StatusCode}");return await r.Content.ReadAsStringAsync();
}

var leer = new PermisoSeguridad(SeguridadMvc.ReplicarBeneficios, SeguridadMvc.Ver);
var preparar = new PermisoSeguridad(SeguridadMvc.ReplicarBeneficios, SeguridadMvc.Preparar);
var ejecutar = new PermisoSeguridad(SeguridadMvc.ReplicarBeneficios, SeguridadMvc.Ejecutar);
var reporte = new PermisoSeguridad(SeguridadMvc.ReplicarBeneficios, SeguridadMvc.Reporte);
const string ruta = "/ReplicarBeneficios";
var detalle = ruta + "/Operacion/" + FakeStore.Id;
var estado = ruta + "/Estado/" + FakeStore.Id;
var informe = ruta + "/Informe/" + FakeStore.Id;
await store.ColaConsultada.Task.WaitAsync(TimeSpan.FromSeconds(10));
Check(store.ColaConsultada.Task.IsCompletedSuccessfully, "Worker checks persistent queue without a feature flag");
Check((await http.GetAsync(ruta)).StatusCode == HttpStatusCode.Forbidden, "Index requires VER");
Check((await http.GetAsync(detalle)).StatusCode == HttpStatusCode.Forbidden, "Detail requires VER");
Check((await http.GetAsync(estado)).StatusCode == HttpStatusCode.Forbidden, "Progress requires VER");
Check(seguridad.Usos.Count == 0, "unauthorized requests do not generate usage events");
concesiones.Add(leer);
var consulta = await Get(ruta + "?producto=2");
Check(consulta.Contains("Replicar Tabla de Beneficios") && consulta.Contains("Operaciones recientes") &&
    !consulta.Contains("Consultar módulos") && !consulta.Contains("Preparar revisión"), "VER grants menu and history");
Check(seguridad.Usos.SequenceEqual([(123, SeguridadMvc.ReplicarBeneficios, "ABRIR")]),
    "opens are audited with FrontOffice USERID");
var consultaDetalle = await Get(detalle);
Check(!consultaDetalle.Contains("Ejecutar réplica") && !consultaDetalle.Contains("Volver y modificar selección") &&
    !consultaDetalle.Contains("Descargar informe"), "VER hides protected actions");
Check(consultaDetalle.Contains("<td>jprueba</td>") && consultaDetalle.Contains("<td>Usuario no disponible</td>"),
    "the replica audit identifies known users and handles historical orphaned accounts");
await Get(estado);
Check((await http.PostAsync(ruta + "/Preparar", new FormUrlEncodedContent([]))).StatusCode == HttpStatusCode.Forbidden,
    "Preparation POST requires PREPARAR");
Check((await http.PostAsync(ruta + "/Accion", new FormUrlEncodedContent([]))).StatusCode == HttpStatusCode.Forbidden,
    "Execution POST requires EJECUTAR");
Check((await http.GetAsync(informe)).StatusCode == HttpStatusCode.Forbidden, "Report requires REPORTE");
concesiones.UnionWith([preparar, ejecutar, reporte]);
store.TablasDisponibles = false;
var indisponible = await http.GetAsync(ruta);
Check(indisponible.StatusCode == HttpStatusCode.ServiceUnavailable &&
    WebUtility.HtmlDecode(await indisponible.Content.ReadAsStringAsync()).Contains("tablas de control"),
    "Missing tables are reported separately from authorization");
store.TablasDisponibles = true;
var html=await Get("/ReplicarBeneficios?producto=2");
Check(!html.Contains("name=\"usuario\""),"Preparation uses the authenticated user");
Check(html.Contains("Salud &lt;especial&gt;")&&html.Contains("11/11/2026 09:20:00")&&html.Contains("11/11/2026 09:25:00"),"History displays encoded product and creation/execution dates");
Check(html.Contains("Ver detalle")&&html.Contains("Destinos")&&html.Contains("Estado"),"Descriptive history");
var denied=await http.PostAsync("/ReplicarBeneficios/Preparar",new FormUrlEncodedContent(new Dictionary<string,string>()));
Check(denied.StatusCode==HttpStatusCode.BadRequest,"CSRF blocks preparation without token");
html=await Post("Preparar",Token(html),("producto","2"),("moduloBase","5"),("destinos","10"));
Check(seguridad.Usos.Contains((123, SeguridadMvc.ReplicarBeneficios, "PREPARAR")),
    "creating a new review records the preparation request");
Check(store.Responsables.SequenceEqual([("CREAR",123)]), "the replica repository receives the FrontOffice USERID");
html=await Get("/ReplicarBeneficios/Operacion/"+FakeStore.Id);
Check(html.Contains("Volver y modificar selección"),"Review has back link");
Check(html.Contains("Ejecutar réplica") && html.Contains("Descargar informe"), "Granted actions are visible in detail");
Check((await http.GetAsync(informe)).Content.Headers.ContentType?.MediaType == "application/json", "Permission grants report download");
Check((await http.GetStringAsync(informe)).Contains("\"Nombre\": \"jprueba\""), "the replica report includes the event username");
concesiones.Remove(reporte);
Check((await http.GetAsync(informe)).StatusCode == HttpStatusCode.Forbidden, "Revocation applies in the same session");
concesiones.Add(reporte);
var restaurar = new FormUrlEncodedContent(new Dictionary<string,string>
{
    ["__RequestVerificationToken"] = Token(html), ["id"] = FakeStore.Id, ["accion"] = "restaurar", ["confirmar"] = "true"
});
Check((await http.PostAsync(ruta + "/Accion", restaurar)).StatusCode == HttpStatusCode.Forbidden,
    "Execution permission does not authorize restoration");
html=await Get("/ReplicarBeneficios?id="+FakeStore.Id);
Check(Regex.IsMatch(html,"value=\"10\"[^>]*checked"),"Selected destination preserved when returning");
Check(Regex.IsMatch(html,"value=\"5\"[^>]*selected"),"Base preserved when returning");
var stale=store.Revision;
html=await Post("Preparar",Token(html),("id",FakeStore.Id),("revision",stale),("producto","2"),("moduloBase","5"),("destinos","10"),("destinos","15"),("usuario","999"));
Check(store.Plan.Usuario == 7,"Oracle actor comes from the authenticated account");
Check(store.Plan.Destinos.SequenceEqual(new[]{10,15})&&store.Revision!=stale,"Add destination and invalidate prior revision");
html=await Get("/ReplicarBeneficios?id="+FakeStore.Id);
html=await Post("Preparar",Token(html),("id",FakeStore.Id),("revision",store.Revision),("producto","2"),("moduloBase","5"),("destinos","15"));
Check(store.Plan.Destinos.SequenceEqual(new[]{15}),"Remove destination before execution");
var current=store.Revision; var validToken=Token(html);
html=await Post("Accion",Token(html),("id",FakeStore.Id),("accion","ejecutar"),("revision",stale),("confirmar","true"));
Check(store.State=="REVISADO","Stale review cannot execute");
html=await Post("Accion",Token(html),("id",FakeStore.Id),("accion","ejecutar"),("revision",current),("confirmar","true"));
Check(seguridad.Usos.Contains((123, SeguridadMvc.ReplicarBeneficios, "CAMBIAR_CONFIGURACION")) &&
    seguridad.Usos.Contains((123, SeguridadMvc.ReplicarBeneficios, "EJECUTAR")),
    "changes to configuration and execution requests are audited");
Check(store.State=="EN_COLA","Current review queues operation");
Check(store.Responsables.SequenceEqual([("CREAR",123),("EDITAR",123),("EDITAR",123),("ejecutar",123)]),
    "only successful replica actions record the FrontOffice USERID in the process");
Check(!html.Contains("Pausar entre segmentos")&&!html.Contains("Actualizar progreso")&&html.Contains("beneficios-progreso"),"Active operation has automatic progress without extra buttons");
html=await Get("/ReplicarBeneficios?id="+FakeStore.Id);
Check(!html.Contains("Guardar cambios y revisar"),"Running operation cannot return to edit");
html=await Post("Preparar",validToken,("id",FakeStore.Id),("revision",current),("producto","2"),("moduloBase","5"),("destinos","10"));
Check(store.Plan.Destinos.SequenceEqual(new[]{15})&&store.State=="EN_COLA","Direct edit after execution rejected");
store.State="ERROR";html=await Get("/ReplicarBeneficios/Operacion/"+FakeStore.Id);
Check(html.Contains("Reintentar desde el avance confirmado"),"Error recovery retained");
store.State="COMPLETADO";html=await Get("/ReplicarBeneficios/Operacion/"+FakeStore.Id);
Check(!html.Contains("Restaurar respaldo")&&!html.Contains("name=\"accion\" value=\"restaurar\"")&&html.Contains("Réplica confirmada"),"Completion has result without restoration form");
Console.WriteLine($"BeneficioFlow: {checks} comprobaciones HTTP correctas (sin Oracle).");await app.StopAsync();
public sealed class OnlyBeneficios:IApplicationFeatureProvider<ControllerFeature>
{
 public void PopulateFeature(IEnumerable<ApplicationPart> parts,ControllerFeature feature)
 {foreach(var c in feature.Controllers.Where(t=>t.AsType()!=typeof(ReplicarBeneficiosController)).ToArray())feature.Controllers.Remove(c);}
}
public sealed class FakeStore:IReplicaBeneficiosStore
{
 public const string Id="11111111111111111111111111111111";
 public bool TablasDisponibles = true;
 public TaskCompletionSource ColaConsultada { get; } = new(TaskCreationOptions.RunContinuationsAsynchronously);
 public Task<bool> TablasDisponiblesAsync(CancellationToken ct) => Task.FromResult(TablasDisponibles);
 public string State="REVISADO",Revision="revision1"; public BeneficioPlan Plan=new(5,2,5,[10],1);
 public Task<List<BeneficioOpcion>> ProductosAsync(CancellationToken ct)=>Task.FromResult(new List<BeneficioOpcion>{new(2,"Salud <especial>")});
 public Task<List<BeneficioOpcion>> ModulosAsync(int p,CancellationToken ct)=>Task.FromResult(new List<BeneficioOpcion>{new(5,"Base"),new(10,"A"),new(15,"B")});
 public Task<List<BeneficioResumen>> RecientesAsync(CancellationToken ct)=>Task.FromResult(new List<BeneficioResumen>{new(Id,"COMPLETADO",Plan,new(2026,11,11,9,20,0),new(2026,11,11,9,25,0))});
 public List<(string Accion,int Actor)> Responsables { get; } = [];
 public Task<string> CrearAsync(BeneficioPlan p,int actor,CancellationToken ct)
 {p.Validar();Plan=p;Responsables.Add(("CREAR",actor));return Task.FromResult(Id);}
 public Task EditarAsync(string id,string rev,BeneficioPlan p,int actor,CancellationToken ct)
 {if(State!="REVISADO"||rev!=Revision)throw new ArgumentException("Revisión inválida");p.Validar();Plan=p;Revision=Guid.NewGuid().ToString();Responsables.Add(("EDITAR",actor));return Task.CompletedTask;}
 public Task<BeneficioEstado> EstadoAsync(string id,CancellationToken ct)=>Task.FromResult(new BeneficioEstado(Id,State,Plan,10,Plan.Destinos.Length*10,0,0,null,Revision,Plan.Destinos.Select(d=>new BeneficioDestino(d,2)).ToList()));
 public Task<IReadOnlyList<EventoReplicaBeneficios>> EventosAsync(string id,CancellationToken ct) =>
     Task.FromResult<IReadOnlyList<EventoReplicaBeneficios>>(
         [new(DateTime.Today, "REVISADO", "Revisión", 123), new(DateTime.Today, "SEGMENTO", null, 999)]);
 public Task AccionAsync(string id,string accion,string? rev,int actor,CancellationToken ct)
 {if(accion=="ejecutar"&&State=="REVISADO"&&rev==Revision)State="EN_COLA";else throw new ArgumentException("Revisión inválida");Responsables.Add((accion,actor));return Task.CompletedTask;}
 public Task<bool> ProcesarAsync(CancellationToken ct)
 {
  ColaConsultada.TrySetResult();
  return Task.FromResult(false);
 }
}
