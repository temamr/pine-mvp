using System.Diagnostics;
using Microsoft.AspNetCore.Authentication.JwtBearer;
using Microsoft.AspNetCore.Identity;
using Microsoft.EntityFrameworkCore;
using Pine.Shared;
using Pine.WebApi;
var builder = WebApplication.CreateBuilder(args);
builder.WebHost.UseUrls(builder.Configuration["urls"] ?? "http://0.0.0.0:80");
var role = ApiRole.From(builder.Configuration["Pine:Role"]);
builder.AddPineHosting($"Pine.{role.Name}");
var controllers = builder.Services.AddControllers().AddJsonOptions(o =>
    o.JsonSerializerOptions.PropertyNamingPolicy = System.Text.Json.JsonNamingPolicy.CamelCase);
if (role == ApiRole.Gateway)
{
    builder.AddGateway();
}
else
{
    if (role != ApiRole.All)
        controllers.ConfigureApplicationPartManager(parts => parts.FeatureProviders.Add(new ApiRoleControllers(role)));
    builder.Services.AddDbContext<PineDb>(o => o.UseNpgsql(builder.Configuration.GetConnectionString("Database")
        ?? throw new InvalidOperationException("ConnectionStrings__Database is required")));
    if (role.PublishesEvents)
        builder.Services.AddMarketplaceOutbox(builder.Configuration);
    builder.Services.AddHealthChecks().AddCheck<DatabaseHealth>("postgres");
    if (role == ApiRole.Accounts || role == ApiRole.All)
    {
        builder.Services.AddSingleton<TokenService>();
        builder.Services.AddScoped<IPasswordHasher<User>, PasswordHasher<User>>();
    }
    builder.Services.AddAuthentication(JwtBearerDefaults.AuthenticationScheme).AddJwtBearer(o =>
        o.TokenValidationParameters = PineJwt.Validation(builder.Configuration));
    builder.Services.AddAuthorization();
}
builder.Services.AddOpenApi();
builder.Services.AddProblemDetails(o => o.CustomizeProblemDetails = c => c.ProblemDetails.Extensions["traceId"] = Activity.Current?.TraceId.ToString());
var origins = builder.Configuration.GetSection("Cors:Origins").Get<string[]>() ?? [];
builder.Services.AddCors(o => o.AddDefaultPolicy(p => { if (origins.Length > 0) p.WithOrigins(origins).AllowAnyHeader().AllowAnyMethod(); }));
var app = builder.Build();
app.UseExceptionHandler();
app.Use(async (context, next) =>
{
    try
    {
        await next(context);
    }
    catch (DbUpdateConcurrencyException) when (!context.Response.HasStarted)
    {
        await Results.Problem(statusCode: StatusCodes.Status409Conflict,
            title: "The resource changed during this request").ExecuteAsync(context);
    }
});
app.UsePineHosting();
app.UseCors();
if (role == ApiRole.Gateway)
{
    // Keep the existing aggregate OpenAPI document while routing every business request upstream.
    app.MapControllers().Add(endpoint => endpoint.Metadata.Add(new SuppressMatchingMetadata()));
    app.MapReverseProxy();
}
else
{
    app.UseAuthentication();
    app.UseAuthorization();
    app.MapControllers();
}
app.MapOpenApi();
if (args.Contains("--migrate"))
{
    using var scope = app.Services.CreateScope();
    await scope.ServiceProvider.GetRequiredService<PineDb>().Database.MigrateAsync();
    return;
}
app.Run();
public partial class Program { }
