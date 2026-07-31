using Microsoft.Extensions.Hosting;
using Microsoft.Extensions.Logging;
using NATS.Client.Core;
using System;
using System.IO;
using System.Net.Http;
using System.Text;
using System.Text.Json;
using System.Net.Http;
using System.Threading;
using System.Threading.Tasks;

namespace SEOC.Consumer
{
    public class LokiLogForwarderWorker : BackgroundService
    {
        private readonly ILogger<LokiLogForwarderWorker> _logger;
        private readonly IHttpClientFactory _httpClientFactory;
        private readonly NatsConnection _natsConnection;
        private readonly string _lokiEndpoint;
        private const string SubjectPattern = "se.logs.pb.*";

        public LokiLogForwarderWorker(
            ILogger<LokiLogForwarderWorker> logger,
            IHttpClientFactory httpClientFactory,
            NatsConnection natsConnection,
            Microsoft.Extensions.Configuration.IConfiguration config)
        {
            _logger = logger ?? throw new ArgumentNullException(nameof(logger));
            _httpClientFactory = httpClientFactory ?? throw new ArgumentNullException(nameof(httpClientFactory));
            _natsConnection = natsConnection ?? throw new ArgumentNullException(nameof(natsConnection));
            _lokiEndpoint = config["LokiUrl"] ?? "http://localhost:3100";
        }

        protected override async Task ExecuteAsync(CancellationToken stoppingToken)
        {
            _logger.LogInformation("LokiLogForwarderWorker starting with NATS subscription to {SubjectPattern}", SubjectPattern);

            await foreach (var msg in _natsConnection.SubscribeAsync<string>(SubjectPattern, cancellationToken: stoppingToken))
            {
                try
                {
                    await ForwardToLokiAsync(msg.Subject, msg.Data, stoppingToken);
                }
                catch (Exception ex)
                {
                    _logger.LogError(ex, "Error forwarding log message from subject {Subject} to Loki", msg.Subject);
                }
            }

            _logger.LogInformation("LokiLogForwarderWorker stopped");
        }

        private async Task ForwardToLokiAsync(string subject, string message, CancellationToken cancellationToken)
        {
            var timestamp = DateTime.UtcNow;
            var labels = new Dictionary<string, string>
            {
                { "source", "pb" },
                { "subject", subject }
            };

            var stream = new MemoryStream();
            await JsonSerializer.SerializeAsync(stream, new
            {
                streams = new[]
                {
                    new
                    {
                        stream = labels,
                        values = new[]
                        {
                            new[]
                            {
                                timestamp.ToUnixEpochNanoSeconds().ToString(),
                                message
                            }
                        }
                    }
                }
            }, cancellationToken: cancellationToken);

            var content = new StringContent(
                Encoding.UTF8.GetString(stream.ToArray()),
                Encoding.UTF8,
                "application/json");

            var client = _httpClientFactory.CreateClient("LokiClient");
            var response = await client.PostAsync($"{_lokiEndpoint}/loki/api/v1/push", content, cancellationToken);

            if (!response.IsSuccessStatusCode)
            {
                var errorBody = await response.Content.ReadAsStringAsync(cancellationToken);
                _logger.LogWarning("Loki push failed with status {StatusCode}: {ErrorBody}", 
                    response.StatusCode, errorBody);
            }
        }
    }

    internal static class DateTimeExtensions
    {
        public static long ToUnixEpochNanoSeconds(this DateTime dateTime)
        {
            return new DateTimeOffset(dateTime).ToUnixTimeMilliseconds() * 1_000_000;
        }
    }
}
