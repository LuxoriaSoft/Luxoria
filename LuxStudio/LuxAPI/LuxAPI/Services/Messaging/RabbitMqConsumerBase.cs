using System.Text.Json;
using Microsoft.Extensions.Options;
using RabbitMQ.Client;
using RabbitMQ.Client.Events;

namespace LuxAPI.Services.Messaging
{
    /// <summary>
    /// Consumes one queue with manual acks. On failure the message is re-published with an incremented
    /// attempt counter; after MaxAttempts it is rejected to the dead-letter queue.
    /// </summary>
    public abstract class RabbitMqConsumerBase<T> : BackgroundService
    {
        private readonly RabbitMqConnection _connection;
        private readonly IMessagePublisher _publisher;
        private readonly RabbitMqOptions _opt;
        protected readonly IServiceScopeFactory ScopeFactory;
        protected readonly ILogger Logger;

        protected abstract string Queue { get; }
        protected abstract string RoutingKey { get; }
        protected abstract Task HandleAsync(T message, IServiceProvider services, CancellationToken ct);

        protected RabbitMqConsumerBase(RabbitMqConnection connection, IMessagePublisher publisher,
            IOptions<RabbitMqOptions> opt, IServiceScopeFactory scopeFactory, ILogger logger)
        {
            _connection = connection;
            _publisher = publisher;
            _opt = opt.Value;
            ScopeFactory = scopeFactory;
            Logger = logger;
        }

        protected override async Task ExecuteAsync(CancellationToken stoppingToken)
        {
            // Broker may not be up yet at startup: retry until connected.
            while (!stoppingToken.IsCancellationRequested)
            {
                try
                {
                    var conn = await _connection.GetAsync(stoppingToken);
                    var ch = await conn.CreateChannelAsync(cancellationToken: stoppingToken);
                    await ch.BasicQosAsync(0, 10, false, stoppingToken);

                    var consumer = new AsyncEventingBasicConsumer(ch);
                    consumer.ReceivedAsync += (_, ea) => OnReceivedAsync(ch, ea, stoppingToken);
                    await ch.BasicConsumeAsync(Queue, autoAck: false, consumer: consumer, cancellationToken: stoppingToken);

                    Logger.LogInformation("Consuming {Queue}", Queue);
                    await Task.Delay(Timeout.Infinite, stoppingToken);
                }
                catch (OperationCanceledException) { break; }
                catch (Exception ex)
                {
                    Logger.LogWarning(ex, "RabbitMQ unavailable for {Queue}, retrying in 5s", Queue);
                    await Task.Delay(TimeSpan.FromSeconds(5), stoppingToken).ContinueWith(_ => { });
                }
            }
        }

        private async Task OnReceivedAsync(IChannel ch, BasicDeliverEventArgs ea, CancellationToken ct)
        {
            var attempt = ReadAttempt(ea.BasicProperties);
            try
            {
                var msg = JsonSerializer.Deserialize<T>(ea.Body.Span)
                    ?? throw new InvalidOperationException("Empty message body");

                using var scope = ScopeFactory.CreateScope();
                await HandleAsync(msg, scope.ServiceProvider, ct);
                await ch.BasicAckAsync(ea.DeliveryTag, false, ct);
            }
            catch (Exception ex) when (ex is not OperationCanceledException)
            {
                if (attempt + 1 >= _opt.MaxAttempts)
                {
                    Logger.LogError(ex, "{Queue}: giving up after {Attempts} attempts, dead-lettering", Queue, attempt + 1);
                    await ch.BasicNackAsync(ea.DeliveryTag, false, requeue: false, ct);
                    return;
                }

                Logger.LogWarning(ex, "{Queue}: attempt {Attempt} failed, retrying", Queue, attempt + 1);
                try
                {
                    var raw = JsonSerializer.Deserialize<JsonElement>(ea.Body.Span);
                    await Task.Delay(TimeSpan.FromSeconds(Math.Min(30, 2 << attempt)), ct);
                    await _publisher.PublishAsync(RoutingKey, raw, attempt + 1, ct);
                    await ch.BasicAckAsync(ea.DeliveryTag, false, ct);
                }
                catch
                {
                    // Could not re-publish: let the broker redeliver.
                    await ch.BasicNackAsync(ea.DeliveryTag, false, requeue: true, ct);
                }
            }
        }

        private static int ReadAttempt(IReadOnlyBasicProperties props) =>
            props.Headers?.TryGetValue(RabbitMqPublisher.AttemptHeader, out var v) == true && v is int i ? i : 0;
    }
}
