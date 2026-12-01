using System.Diagnostics;
using Microsoft.AspNetCore.Builder;
using Microsoft.AspNetCore.Http;
using Microsoft.Extensions.DependencyInjection;
using Microsoft.Extensions.Hosting;
using OpenTelemetry.Resources;
using OpenTelemetry.Trace;
using Prometheus;
using Serilog;
using Serilog.Context;
using Serilog.Formatting.Compact;
using Serilog.Events;
namespace Pine.Shared;

public static class Hosting
{
    public static void AddPineHosting(this WebApplicationBuilder builder, string service)
    {
        builder.Host.UseSerilog((_, log) => log.MinimumLevel.Override("Microsoft.AspNetCore.Hosting.Diagnostics", LogEventLevel.Warning)
            .MinimumLevel.Override("Microsoft.EntityFrameworkCore.Database.Command", LogEventLevel.Warning)
            .Enrich.FromLogContext()
            .Enrich.WithProperty("service", service).WriteTo.Console(new RenderedCompactJsonFormatter()));
        builder.Services.AddHealthChecks();
        builder.Services.AddOpenTelemetry().ConfigureResource(r => r.AddService(service))
            .WithTracing(t => t.AddAspNetCoreInstrumentation().AddHttpClientInstrumentation()
                .AddSource("Pine", "MassTransit", "Npgsql").AddOtlpExporter());
    }
    public static void UsePineHosting(this WebApplication app)
    {
        app.Use(async (context, next) =>
        {
            var supplied = context.Request.Headers["X-Correlation-ID"].ToString();
            var correlation = Guid.TryParse(supplied, out var id) ? id.ToString() : Guid.NewGuid().ToString();
            context.Response.Headers["X-Correlation-ID"] = correlation;
            using (LogContext.PushProperty("correlationId", correlation))
            using (LogContext.PushProperty("traceId", Activity.Current?.TraceId.ToString()))
                await next();
        });
        app.UseSerilogRequestLogging();
        app.UseHttpMetrics();
        app.MapMetrics();
        app.MapHealthChecks("/health/live", new() { Predicate = _ => false });
        app.MapHealthChecks("/health/ready");
    }
}
