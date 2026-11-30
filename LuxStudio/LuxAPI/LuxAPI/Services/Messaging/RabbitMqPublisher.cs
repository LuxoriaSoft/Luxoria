using System.Text.Json;
using RabbitMQ.Client;

namespace LuxAPI.Services.Messaging
{
    public interface IMessagePublisher
    {
        Task PublishAsync<T>(string routingKey, T message, int attempt = 0, CancellationToken ct = default);
    }

    public sealed class RabbitMqPublisher : IMessagePublisher
    {
        public const string AttemptHeader = "x-attempt";
        private readonly RabbitMqConnection _connection;

        public RabbitMqPublisher(RabbitMqConnection connection) => _connection = connection;

        public async Task PublishAsync<T>(string routingKey, T message, int attempt = 0, CancellationToken ct = default)
        {
            var conn = await _connection.GetAsync(ct);
            // Short-lived channel per publish with publisher confirms (channels are not thread-safe).
            await using var ch = await conn.CreateChannelAsync(
                new CreateChannelOptions(publisherConfirmationsEnabled: true, publisherConfirmationTrackingEnabled: true),
                ct);

            var props = new BasicProperties
            {
                Persistent = true,
                ContentType = "application/json",
                Headers = new Dictionary<string, object?> { [AttemptHeader] = attempt }
            };

            var body = JsonSerializer.SerializeToUtf8Bytes(message);
            await ch.BasicPublishAsync(Topology.Exchange, routingKey, mandatory: false, basicProperties: props, body: body, cancellationToken: ct);
        }
    }
}
