using Microsoft.Extensions.Configuration;
using Microsoft.Extensions.Logging;
using Npgsql;
using SEOC.Shared.Telemetry;
using System;
using System.Collections.Generic;
using System.Threading.Tasks;

namespace SEOC.Consumer
{
    public class TimescaleWriter
    {
        private readonly string _connectionString;
        private readonly ILogger<TimescaleWriter> _logger;

        public TimescaleWriter(IConfiguration config, ILogger<TimescaleWriter> logger)
        {
            _connectionString = config.GetConnectionString("Timescale") ?? "Host=localhost;Port=5432;Database=se_telemetry;Username=se;Password=se_pass";
            _logger = logger;
        }

        public async Task WriteBatchAsync(List<GridTelemetryMsg> batch)
        {
            if (batch.Count == 0) return;

            try
            {
                using var conn = new NpgsqlConnection(_connectionString);
                await conn.OpenAsync();

                using var writer = await conn.BeginBinaryImportAsync(
                    "COPY telemetry (time, logical_id, entity_id, pos_x, pos_y, pos_z, vel_x, vel_y, vel_z, ang_vel_x, ang_vel_y, ang_vel_z, power_pct, block_count, is_static) FROM STDIN (FORMAT BINARY)");

                foreach (var msg in batch)
                {
                    await writer.StartRowAsync();
                    await writer.WriteAsync(DateTimeOffset.FromUnixTimeMilliseconds(msg.TimestampMs).UtcDateTime, NpgsqlTypes.NpgsqlDbType.TimestampTz);
                    await writer.WriteAsync(msg.LogicalId, NpgsqlTypes.NpgsqlDbType.Text);
                    await writer.WriteAsync(msg.EntityId, NpgsqlTypes.NpgsqlDbType.Bigint);
                    await writer.WriteAsync(msg.PosX, NpgsqlTypes.NpgsqlDbType.Double);
                    await writer.WriteAsync(msg.PosY, NpgsqlTypes.NpgsqlDbType.Double);
                    await writer.WriteAsync(msg.PosZ, NpgsqlTypes.NpgsqlDbType.Double);
                    await writer.WriteAsync(msg.VelX, NpgsqlTypes.NpgsqlDbType.Double);
                    await writer.WriteAsync(msg.VelY, NpgsqlTypes.NpgsqlDbType.Double);
                    await writer.WriteAsync(msg.VelZ, NpgsqlTypes.NpgsqlDbType.Double);
                    await writer.WriteAsync(msg.AngVelX, NpgsqlTypes.NpgsqlDbType.Double);
                    await writer.WriteAsync(msg.AngVelY, NpgsqlTypes.NpgsqlDbType.Double);
                    await writer.WriteAsync(msg.AngVelZ, NpgsqlTypes.NpgsqlDbType.Double);
                    await writer.WriteAsync(msg.PowerPct, NpgsqlTypes.NpgsqlDbType.Real);
                    await writer.WriteAsync(msg.BlockCount, NpgsqlTypes.NpgsqlDbType.Integer);
                    await writer.WriteAsync(msg.IsStatic, NpgsqlTypes.NpgsqlDbType.Boolean);
                }
                
                await writer.CompleteAsync();
            }
            catch (Exception ex)
            {
                _logger.LogError(ex, "Error writing batch to TimescaleDB");
            }
        }
    }
}
