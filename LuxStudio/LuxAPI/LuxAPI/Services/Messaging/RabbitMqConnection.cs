using Microsoft.Extensions.Options;
using RabbitMQ.Client;

namespace LuxAPI.Services.Messaging
{
    /// <summary>Lazily creates one shared, auto-recovering connection and declares the topology once.</summary>
    public sealed class RabbitMqConnection : IAsyncDisposable
    {
        private readonly RabbitMqOptions _opt;
        private readonly ILogger<RabbitMqConnection> _logger;
        private readonly SemaphoreSlim _lock = new(1, 1);
        private IConnection? _connection;

        public RabbitMqConnection(IOptions<RabbitMqOptions> opt, ILogger<RabbitMqConnection> logger)
        {
            _opt = opt.Value;
            _logger = logger;
        }

        public bool IsOpen => _connection?.IsOpen == true;

        public async Task<IConnection> GetAsync(CancellationToken ct = default)
        {
            if (_connection?.IsOpen == true) return _connection;

            await _lock.WaitAsync(ct);
            try
            {
                if (_connection?.IsOpen == true) return _connection;

                var factory = new ConnectionFactory
                {
                    HostName = _opt.Host,
                    Port = _opt.Port,
                    UserName = _opt.Username,
                    Password = _opt.Password,
                    VirtualHost = _opt.VHost,
                    AutomaticRecoveryEnabled = true,
                    TopologyRecoveryEnabled = true
                };

                _connection = await factory.CreateConnectionAsync("luxapi", ct);
                await DeclareTopologyAsync(_connection, ct);
                _logger.LogInformation("Connected to RabbitMQ at {Host}:{Port}", _opt.Host, _opt.Port);
                return _connection;
            }
            finally
            {
                _lock.Release();
            }
        }

        private static async Task DeclareTopologyAsync(IConnection connection, CancellationToken ct)
        {
            await using var ch = await connection.CreateChannelAsync(cancellationToken: ct);

            await ch.ExchangeDeclareAsync(Topology.Exchange, ExchangeType.Topic, durable: true, cancellationToken: ct);
            await ch.ExchangeDeclareAsync(Topology.DeadLetterExchange, ExchangeType.Direct, durable: true, cancellationToken: ct);

            foreach (var (queue, key) in Topology.Bindings)
            {
                var dlq = queue + ".dlq";
                await ch.QueueDeclareAsync(dlq, durable: true, exclusive: false, autoDelete: false, cancellationToken: ct);
                await ch.QueueBindAsync(dlq, Topology.DeadLetterExchange, queue, cancellationToken: ct);

                await ch.QueueDeclareAsync(queue, durable: true, exclusive: false, autoDelete: false,
                    arguments: new Dictionary<string, object?>
                    {
                        ["x-dead-letter-exchange"] = Topology.DeadLetterExchange,
                        ["x-dead-letter-routing-key"] = queue
                    }, cancellationToken: ct);
                await ch.QueueBindAsync(queue, Topology.Exchange, key, cancellationToken: ct);
            }
        }

        public async ValueTask DisposeAsync()
        {
            if (_connection != null)
            {
                try { await _connection.CloseAsync(); } catch { /* shutting down */ }
                _connection.Dispose();
            }
            _lock.Dispose();
        }
    }
}
