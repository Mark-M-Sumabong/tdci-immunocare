using Npgsql;
using OpenTelemetry.Metrics;
using OpenTelemetry.Trace;

namespace ImmunoCare.Infrastructure.Observability;

/// <summary>Database telemetry, kept here so the Api never references the database driver.</summary>
public static class InfrastructureTelemetry
{
    /// <summary>One span per SQL command (statement text only; parameter values are never recorded).</summary>
    public static TracerProviderBuilder AddInfrastructureInstrumentation(this TracerProviderBuilder tracing) =>
        tracing.AddNpgsql();

    /// <summary>Connection-pool and command metrics.</summary>
    public static MeterProviderBuilder AddInfrastructureInstrumentation(this MeterProviderBuilder metrics) =>
        metrics.AddNpgsqlInstrumentation();
}
