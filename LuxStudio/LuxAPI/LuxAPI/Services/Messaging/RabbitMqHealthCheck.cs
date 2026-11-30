using Microsoft.Extensions.Diagnostics.HealthChecks;

namespace LuxAPI.Services.Messaging
{
    public sealed class RabbitMqHealthCheck : IHealthCheck
    {
        private readonly RabbitMqConnection _connection;
        public RabbitMqHealthCheck(RabbitMqConnection connection) => _connection = connection;

        public async Task<HealthCheckResult> CheckHealthAsync(HealthCheckContext context, CancellationToken ct = default)
        {
            try
            {
                await _connection.GetAsync(ct);
                return HealthCheckResult.Healthy();
            }
            catch (Exception ex)
            {
                return HealthCheckResult.Unhealthy("RabbitMQ unreachable", ex);
            }
        }
    }
}
