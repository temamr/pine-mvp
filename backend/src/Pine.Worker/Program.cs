using MassTransit;
using Npgsql;
using Pine.Shared;
using Pine.Worker;

var builder = WebApplication.CreateBuilder(args);
builder.WebHost.UseUrls(builder.Configuration["urls"] ?? "http://0.0.0.0:80");
builder.AddPineHosting("Pine.Worker");

var database = builder.Configuration.GetConnectionString("Database")
    ?? throw new InvalidOperationException("ConnectionStrings__Database is required");
builder.Services.AddSingleton(_ => NpgsqlDataSource.Create(database));
builder.Services.AddSingleton<NotificationJobs>();
builder.Services.AddHostedService<NotificationJobRunner>();
builder.Services.AddHealthChecks().AddCheck<WorkerDatabaseHealth>("postgres");

var host = builder.Configuration["RabbitMq:Host"]
    ?? throw new InvalidOperationException("RabbitMq__Host is required");
var username = builder.Configuration["RabbitMq:Username"]
    ?? throw new InvalidOperationException("RabbitMq__Username is required");
var password = builder.Configuration["RabbitMq:Password"]
    ?? throw new InvalidOperationException("RabbitMq__Password is required");
var port = builder.Configuration.GetValue<ushort?>("RabbitMq:Port") ?? 5672;
var virtualHost = builder.Configuration["RabbitMq:VirtualHost"] ?? "/";
builder.Services.AddMassTransit(bus =>
{
    bus.AddConsumer<MarketplaceEventConsumer>();
    bus.UsingRabbitMq((context, rabbit) =>
    {
        rabbit.Host(host, port, virtualHost, connection =>
        {
            connection.Username(username);
            connection.Password(password);
        });
        rabbit.ReceiveEndpoint(MarketplaceEvent.QueueName, endpoint =>
        {
            endpoint.ConfigureConsumeTopology = false;
            endpoint.UseMessageRetry(retry =>
            {
                retry.Ignore<InvalidDataException>();
                retry.Intervals(TimeSpan.FromSeconds(1), TimeSpan.FromSeconds(3), TimeSpan.FromSeconds(10));
            });
            endpoint.ConfigureConsumer<MarketplaceEventConsumer>(context);
        });
    });
});

var app = builder.Build();
app.UsePineHosting();
app.Run();
