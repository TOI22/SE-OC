using Npgsql;
using FluentAssertions;

namespace SEOC.Tests.Assertions
{
    public static class TimescaleAssert
    {
        public static async Task TelemetryRecordExistsAsync(NpgsqlConnection db, string gridId, string metricName, TimeSpan timeout)
        {
            var startTime = DateTime.UtcNow;
            var exists = false;

            while (DateTime.UtcNow - startTime < timeout)
            {
                const string query = @"
                    SELECT EXISTS(
                        SELECT 1 FROM se_telemetry.telemetry 
                        WHERE grid_id = @gridId AND metric_name = @metricName
                    )";

                using (var cmd = new NpgsqlCommand(query, db))
                {
                    cmd.Parameters.AddWithValue("@gridId", gridId);
                    cmd.Parameters.AddWithValue("@metricName", metricName);

                    exists = (bool)(await cmd.ExecuteScalarAsync() ?? false);
                }

                if (exists) break;
                await Task.Delay(100);
            }

            exists.Should().BeTrue($"Expected telemetry record for grid {gridId} and metric {metricName} to exist within {timeout.TotalSeconds} seconds");
        }

        public static async Task<int> CountTelemetryRecordsAsync(NpgsqlConnection db, string gridId, TimeSpan timeout)
        {
            var startTime = DateTime.UtcNow;
            
            while (DateTime.UtcNow - startTime < timeout)
            {
                const string query = "SELECT COUNT(*) FROM se_telemetry.telemetry WHERE grid_id = @gridId";
                
                using (var cmd = new NpgsqlCommand(query, db))
                {
                    cmd.Parameters.AddWithValue("@gridId", gridId);
                    var count = Convert.ToInt32(await cmd.ExecuteScalarAsync());
                    if (count > 0) return count;
                }
                await Task.Delay(100);
            }
            
            return 0;
        }
    }
}
