using NATS.Client.Core;

namespace SEOC.Tests.Harness
{
    public class NatsSpawnedGrid : IAsyncDisposable
    {
        private readonly NatsConnection _nats;
        private readonly string _gridId;
        private readonly string _subjectPrefix;

        public string GridId => _gridId;
        public string SubjectPrefix => _subjectPrefix;

        public NatsSpawnedGrid(NatsConnection nats, string gridId)
        {
            _nats = nats;
            _gridId = gridId;
            _subjectPrefix = $"grid.{gridId}";
        }

        public async ValueTask DisposeAsync()
        {
            // Send shutdown command or cleanup
            await _nats.PublishAsync($"{_subjectPrefix}.shutdown");
        }

        public async Task SendTelemetryAsync(string metricName, double value)
        {
            await _nats.PublishAsync($"{_subjectPrefix}.telemetry.{metricName}", value.ToString());
        }
    }
}
