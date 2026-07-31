using Microsoft.Extensions.Configuration;
using Microsoft.Extensions.Hosting;
using Microsoft.Extensions.Logging;
using NATS.Client.Core;
using SEOC.Shared.Nats;
using SEOC.Shared.Telemetry;
using System;
using System.Threading;
using System.Threading.Tasks;
using MessagePack;

namespace SEOC.Consumer
{
    public class TelemetryConsumerWorker : BackgroundService
    {
        private readonly BatchBuffer _buffer;
        private readonly TimescaleWriter _writer;
        private readonly ILogger<TelemetryConsumerWorker> _logger;
        private readonly string _natsUrl;

        public TelemetryConsumerWorker(BatchBuffer buffer, TimescaleWriter writer, IConfiguration config, ILogger<TelemetryConsumerWorker> logger)
        {
            _buffer = buffer;
            _writer = writer;
            _logger = logger;
            _natsUrl = config.GetConnectionString("Nats") ?? "nats://localhost:4222";
        }

        protected override async Task ExecuteAsync(CancellationToken stoppingToken)
        {
            var opts = NatsOpts.Default with { Url = _natsUrl };
            await using var nats = new NatsConnection(opts);

            _ = Task.Run(async () =>
            {
                await foreach (var msg in nats.SubscribeAsync<byte[]>(NatsSubjects.TelemetryGridWildcard, cancellationToken: stoppingToken))
                {
                    if (msg.Data != null)
                    {
                        try
                        {
                            var telemetry = MessagePackSerializer.Deserialize<GridTelemetryMsg>(msg.Data);
                            _buffer.Add(telemetry);
                        }
                        catch (Exception ex)
                        {
                            _logger.LogWarning(ex, "Failed to deserialize telemetry message");
                        }
                    }
                }
            }, stoppingToken);

            while (!stoppingToken.IsCancellationRequested)
            {
                await Task.Delay(2000, stoppingToken); // 2s flush interval
                var batch = _buffer.Drain(500);
                if (batch.Count > 0)
                {
                    _logger.LogInformation("Flushing batch of {Count} records", batch.Count);
                    await _writer.WriteBatchAsync(batch);
                }
            }
        }
    }
}
