using Microsoft.AspNetCore.Authentication.JwtBearer;
using Microsoft.AspNetCore.Authorization;
using Microsoft.EntityFrameworkCore;
using WEBVisualTime.Datos;
using WEBVisualTime.Datos.Repositories;
using WEBVisualTime.Servicios;

var builder = WebApplication.CreateBuilder(args);

// 1. Add DbContext
var connectionString = builder.Configuration.GetConnectionString("DefaultConnection")
    ?? throw new InvalidOperationException("ConnectionString 'DefaultConnection' not found.");

builder.Services.AddDbContext<AppDbContext>(options =>
    options.UseOracle(connectionString));

// 2. Register Repositories
builder.Services.AddScoped(typeof(IRepository<>), typeof(Repository<>));

// 3. Register Application Services
builder.Services.AddVisualTimeServices();

// 4. Add Controllers & Swagger
builder.Services.AddControllers();
var authority = builder.Configuration["ApiAuth:Authority"];
var audience = builder.Configuration["ApiAuth:Audience"];
var apiEnabled = !string.IsNullOrWhiteSpace(authority) || !string.IsNullOrWhiteSpace(audience);
if (apiEnabled)
{
    if (!Uri.TryCreate(authority, UriKind.Absolute, out var issuer) || issuer.Scheme != Uri.UriSchemeHttps ||
        string.IsNullOrWhiteSpace(audience))
        throw new InvalidOperationException("Configure una autoridad HTTPS y la audiencia de la API.");

    builder.Services.AddAuthentication(JwtBearerDefaults.AuthenticationScheme).AddJwtBearer(options =>
    {
        options.Authority = authority;
        options.Audience = audience;
        options.MapInboundClaims = false;
    });
    builder.Services.AddAuthorization(options =>
    {
        options.DefaultPolicy = options.FallbackPolicy = new AuthorizationPolicyBuilder()
            .RequireAuthenticatedUser()
            .RequireAssertion(context =>
            {
                var requiredScope = context.Resource is HttpContext http &&
                    (HttpMethods.IsGet(http.Request.Method) || HttpMethods.IsHead(http.Request.Method))
                    ? "visualtime.api.read" : "visualtime.api.write";
                return context.User.Claims.Any(claim => claim.Type is "scope" or "scp" &&
                    claim.Value.Split(' ', StringSplitOptions.RemoveEmptyEntries).Contains(requiredScope, StringComparer.Ordinal));
            }).Build();
    });
}
builder.Services.AddProblemDetails();
builder.Services.AddExceptionHandler<WEBVisualTime.WebApi.Infrastructure.ApiExceptionHandler>();
builder.Services.AddEndpointsApiExplorer();
builder.Services.AddSwaggerGen(c =>
{
});

var app = builder.Build();

// Configure HTTP Request Pipeline
if (apiEnabled && app.Environment.IsDevelopment())
{
    app.UseSwagger();
    app.UseSwaggerUI();
}

app.UseExceptionHandler();
app.UseHttpsRedirection();
if (apiEnabled)
{
    app.UseAuthentication();
    app.UseAuthorization();
    app.MapControllers();
}

app.Run();
