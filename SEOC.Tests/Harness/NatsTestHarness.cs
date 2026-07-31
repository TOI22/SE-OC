using NATS.Client.Core;
using Npgsql;


namespace SEOC.Tests.Harness
{
    public class NatsTestHarness : IDisposable
    {
        private readonly NatsConnection _nats;
        private readonly NpgsqlConnection _db;
        
        private bool _disposed;

        public NatsConnection Nats => _nats;
        public NpgsqlConnection Db => _db;

        public NatsTestHarness(string natsUrl = "nats://localhost:4222", string dbConnectionString = "Host=localhost;Database=se_telemetry;Username=postgres;Password=postgres")
        {

            
            var natsOpts = NatsOpts.Default with { Url = natsUrl };
            _nats = new NatsConnection(natsOpts);
            
            _db = new NpgsqlConnection(dbConnectionString);
        }

        public async Task ConnectAsync(CancellationToken cancellationToken = default)
        {
            
            await _db.OpenAsync(cancellationToken);
            
        }

        public void Dispose()
        {
            if (!_disposed)
            {
                _db?.Dispose();
                _nats?.DisposeAsync().AsTask().Wait();
                _disposed = true;
            }
            GC.SuppressFinalize(this);
        }
    }
}
