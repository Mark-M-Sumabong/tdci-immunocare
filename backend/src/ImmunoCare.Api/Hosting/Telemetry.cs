using ImmunoCare.Application.Notifications;
using ImmunoCare.Infrastructure.Observability;
using OpenTelemetry;
using OpenTelemetry.Metrics;
using OpenTelemetry.Resources;
using OpenTelemetry.Trace;

namespace ImmunoCare.Api.Hosting;

/// <summary>
/// Vendor-neutral observability (OpenTelemetry): traces, metrics and logs.
/// Nothing is sent anywhere unless the standard OTEL_EXPORTER_OTLP_ENDPOINT setting is present;
/// in the cloud it points to a collector that forwards to AWS CloudWatch/X-Ray or Azure Monitor.
/// </summary>
internal static class Telemetry
{
    public const string ServiceName = "immunocare-api";

    public static void AddImmunoCareTelemetry(this WebApplicationBuilder builder)
    {
        var otel = builder.Services.AddOpenTelemetry()
            .ConfigureResource(resource => resource.AddService(ServiceName))
            .WithTracing(tracing => tracing
                // Health probes run every few seconds; tracing them would only add noise and cost.
                .AddAspNetCoreInstrumentation(o => o.Filter = context => !context.Request.Path.StartsWithSegments("/health"))
                .AddHttpClientInstrumentation()
                .AddInfrastructureInstrumentation())
            .WithMetrics(metrics => metrics
                .AddAspNetCoreInstrumentation()
                .AddHttpClientInstrumentation()
                .AddMeter(OutboxMetrics.MeterName)
                .AddInfrastructureInstrumentation())
            .WithLogging();

        if (!string.IsNullOrWhiteSpace(builder.Configuration["OTEL_EXPORTER_OTLP_ENDPOINT"]))
        {
            otel.UseOtlpExporter();
        }
    }
}
