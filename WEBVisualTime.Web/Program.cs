using System.Threading.RateLimiting;
using Microsoft.AspNetCore.Authentication.Cookies;
using Microsoft.AspNetCore.Authorization;
using Microsoft.EntityFrameworkCore;
using WEBVisualTime.Datos;
using WEBVisualTime.Datos.Autenticacion;
using WEBVisualTime.Datos.Repositories;
using WEBVisualTime.Entidades.Autenticacion;
using WEBVisualTime.Entidades.CondicionesParticulares;
using WEBVisualTime.Servicios;
using WEBVisualTime.Servicios.Autenticacion;
using WEBVisualTime.Web.Infrastructure;

var importarCondiciones = args is ["--importar-lotes-condiciones", _];
var builder = WebApplication.CreateBuilder(importarCondiciones ? [] : args);

// 1. Add DbContext
var connectionString = builder.Configuration.GetConnectionString("DefaultConnection")
    ?? throw new InvalidOperationException("ConnectionString 'DefaultConnection' not found.");

builder.Services.AddDbContext<AppDbContext>(options =>
    options.UseOracle(connectionString));

// 2. Register Repositories
builder.Services.AddScoped(typeof(IRepository<>), typeof(Repository<>));

// 3. Register Application Services
builder.Services.AddVisualTimeServices();
builder.Services.AddScoped<WEBVisualTime.Entidades.ImportacionPrimas.IPrimaImportacionStore, WEBVisualTime.Datos.ImportacionPrimas.OraclePrimaImportacionStore>();
builder.Services.AddScoped<WEBVisualTime.Entidades.ConsultaPrimas.IConsultaPrimasStore, WEBVisualTime.Datos.ConsultaPrimas.OracleConsultaPrimasStore>();
builder.Services.AddScoped<WEBVisualTime.Entidades.ConsultaDeducibles.IConsultaDeduciblesStore, WEBVisualTime.Datos.ConsultaDeducibles.OracleConsultaDeduciblesStore>();
builder.Services.AddScoped<WEBVisualTime.Entidades.ConsultaBeneficios.IConsultaBeneficiosStore, WEBVisualTime.Datos.ConsultaBeneficios.OracleConsultaBeneficiosStore>();
builder.Services.AddSingleton<WEBVisualTime.Servicios.ImportacionPrimas.PrimaExcelReader>();
builder.Services.AddHostedService<WEBVisualTime.Web.Infrastructure.PrimaImportacionWorker>();
builder.Services.AddScoped<WEBVisualTime.Entidades.ReplicaBeneficios.IReplicaBeneficiosStore, WEBVisualTime.Datos.ReplicaBeneficios.OracleReplicaBeneficiosStore>();
builder.Services.AddHostedService<WEBVisualTime.Web.Infrastructure.ReplicaBeneficiosWorker>();
builder.Services.AddSingleton<WEBVisualTime.Servicios.CondicionesParticulares.CondicionesExcelReader>();
builder.Services.AddScoped<ICargaCondicionesStore,
    WEBVisualTime.Datos.CondicionesParticulares.OracleCargaCondicionesStore>();
builder.Services.AddHostedService<CargaCondicionesWorker>();

builder.Services.AddScoped<IFrontOfficeAccounts, OracleFrontOfficeAccounts>();
builder.Services.AddScoped<INombresFrontOffice, OracleFrontOfficeAccounts>();
builder.Services.AddScoped<ConsultaUsuariosAuditoria>();
builder.Services.AddScoped<IFrontOfficeAuthentication, FrontOfficeAuthentication>();
builder.Services.AddSingleton(new MembershipPasswordVerifier(builder.Configuration["FrontOfficeAuth:DecryptionKey"]));
builder.Services.AddSingleton<FrontOfficeLoginAttempts>();

builder.Services.AddAuthentication(CookieAuthenticationDefaults.AuthenticationScheme).AddCookie(options =>
{
    options.LoginPath = "/Cuenta/Login";
    options.Cookie.Name = "__Host-VisualTime";
    options.Cookie.Path = "/";
    options.Cookie.HttpOnly = true;
    options.Cookie.SecurePolicy = CookieSecurePolicy.Always;
    options.Cookie.SameSite = SameSiteMode.Lax;
    options.ExpireTimeSpan = VisualTimeAccess.SessionLifetime;
    options.SlidingExpiration = false;
    options.Events.OnValidatePrincipal = VisualTimeAccess.ValidateSessionAsync;
    options.Events.OnRedirectToAccessDenied = context =>
    {
        context.Response.StatusCode = StatusCodes.Status403Forbidden;
        context.Response.ContentType = "text/plain; charset=utf-8";
        return context.Response.WriteAsync("Su cuenta no tiene permiso para realizar esta acción.");
    };
});

builder.Services.AddAuthorizationBuilder()
    .SetFallbackPolicy(new AuthorizationPolicyBuilder().RequireAuthenticatedUser().Build());
builder.Services.AddSeguridadMvc();

builder.Services.AddRateLimiter(options =>
{
    options.RejectionStatusCode = StatusCodes.Status429TooManyRequests;
    options.AddPolicy("login", httpContext => RateLimitPartition.GetFixedWindowLimiter(
        httpContext.Connection.RemoteIpAddress?.ToString() ?? "unknown",
        _ => new FixedWindowRateLimiterOptions { PermitLimit = 10, Window = TimeSpan.FromMinutes(1), QueueLimit = 0 }));
});

builder.Services.AddAntiforgery(options => options.Cookie.SecurePolicy = CookieSecurePolicy.Always);

builder.Services.AddControllersWithViews(options =>
{
    options.Filters.Add<WEBVisualTime.Web.Controllers.Common.OperationExceptionFilter>();
    options.Filters.Add<SeguridadCatalogoFilter>();
});

await using var app = builder.Build();

if (importarCondiciones)
{
    using var scope = app.Services.CreateScope();
    var store = scope.ServiceProvider.GetRequiredService<ICargaCondicionesStore>();
    var total = await MigracionLotesCondiciones.ImportarAsync(args[1], store, CancellationToken.None);
    Console.WriteLine($"Lotes históricos procesados: {total}.");
    return;
}

// Configure HTTP Request Pipeline
if (!app.Environment.IsDevelopment())
{
    app.UseExceptionHandler("/Home/Error");
    app.UseHsts();
}

app.UseHttpsRedirection();
app.UseStaticFiles();

app.UseRouting();
app.UseRateLimiter();
app.UseAuthentication();
app.UseAuthorization();

app.MapControllerRoute(
    name: "default",
    pattern: "{controller=Home}/{action=Index}/{id?}");

await app.RunAsync();
