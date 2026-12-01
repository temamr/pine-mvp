using Microsoft.AspNetCore.Authentication.JwtBearer;
using Microsoft.AspNetCore.Http.Connections;
using Npgsql;
using Pine.Realtime;
using Pine.Shared;

var builder = WebApplication.CreateBuilder(args);
builder.WebHost.UseUrls(builder.Configuration["urls"] ?? "http://0.0.0.0:80");
builder.AddPineHosting("Pine.Realtime");
var connection = builder.Configuration.GetConnectionString("Database")
    ?? throw new InvalidOperationException("ConnectionStrings__Database is required");
builder.Services.AddSingleton(_ => NpgsqlDataSource.Create(connection));
builder.Services.AddSingleton<NotificationListener>();
builder.Services.AddHostedService(services => services.GetRequiredService<NotificationListener>());
builder.Services.AddHealthChecks().AddCheck<NotificationListener>("notifications-listener");
builder.Services.AddAuthentication(JwtBearerDefaults.AuthenticationScheme).AddJwtBearer(options =>
    options.TokenValidationParameters = PineJwt.Validation(builder.Configuration));
builder.Services.AddAuthorization();
builder.Services.AddSignalR();

var app = builder.Build();
app.UsePineHosting();
app.UseAuthentication();
app.UseAuthorization();
app.MapHub<NotificationHub>("/hubs/notifications", options =>
{
    options.Transports = HttpTransportType.LongPolling;
    options.LongPolling.PollTimeout = TimeSpan.FromSeconds(10);
    options.CloseOnAuthenticationExpiration = true;
}).RequireAuthorization();
app.Run();
