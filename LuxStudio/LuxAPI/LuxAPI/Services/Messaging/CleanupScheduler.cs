using LuxAPI.Models.Messaging;

namespace LuxAPI.Services.Messaging
{
    /// <summary>Replaces the old polling cleanup: just enqueues a cleanup job every 5 minutes.</summary>
    public sealed class CleanupScheduler : BackgroundService
    {
        private readonly IMessagePublisher _publisher;
        private readonly ILogger<CleanupScheduler> _logger;

        public CleanupScheduler(IMessagePublisher publisher, ILogger<CleanupScheduler> logger)
        {
            _publisher = publisher;
            _logger = logger;
        }

        protected override async Task ExecuteAsync(CancellationToken stoppingToken)
        {
            using var timer = new PeriodicTimer(TimeSpan.FromMinutes(5));
            try
            {
                do
                {
                    try { await _publisher.PublishAsync(Topology.CleanupKey, new CleanupMessage(DateTime.UtcNow), ct: stoppingToken); }
                    catch (Exception ex) when (ex is not OperationCanceledException)
                    {
                        _logger.LogWarning(ex, "Could not enqueue cleanup job");
                    }
                }
                while (await timer.WaitForNextTickAsync(stoppingToken));
            }
            catch (OperationCanceledException) { /* shutting down */ }
        }
    }
}
