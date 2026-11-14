using Pine.Shared;
var builder = WebApplication.CreateBuilder(args);
builder.WebHost.UseUrls(builder.Configuration["urls"] ?? "http://0.0.0.0:80");
builder.AddPineHosting("Pine.Realtime");
var app = builder.Build();
app.UsePineHosting();
app.Run();
