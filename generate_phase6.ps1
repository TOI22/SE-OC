```powershell
# Phase 6: Integration Testing SDK v2 Setup Script
$root = "d:\repos\SE.Plugins\TOI22\SE-OC"
$testProject = Join-Path $root "SEOC.Tests"
$testCsproj = Join-Path $testProject "SEOC.Tests.csproj"
$sln = Join-Path $root "SE-OC.slnx"

# Step 1: Initialize NUnit test project if it doesn't exist
if (-not (Test-Path $testCsproj)) {
    Write-Host "Creating SEOC.Tests project..."
    dotnet new nunit -n SEOC.Tests -o $testProject --framework net8.0
} else {
    Write-Host "SEOC.Tests project already exists, skipping creation."
}

# Step 2: Add project to solution if not already present
if (-not (Select-String -Path $sln -Pattern "SEOC.Tests.csproj" -Quiet)) {
    Write-Host "Adding SEOC.Tests to solution..."
    dotnet sln $sln add $testCsproj
} else {
    Write-Host "SEOC.Tests already in solution."
}

# Step 3: Add package references
Write-Host "Adding package references..."
dotnet add $testCsproj package NATS.Net
dotnet add $testCsproj package Npgsql
dotnet add $testCsproj package FluentAssertions

# Ensure directories exist
$harnessDir = Join-Path $testProject "Harness"
$assertionsDir = Join-Path $testProject "Assertions"
$testsDir = Join-Path $testProject "Tests"

New-Item -ItemType Directory -Force -Path $harnessDir, $assertionsDir, $testsDir | Out-Null

# Step 4: Generate Harness files
Write-Host "Generating Harness files..."

# NatsTestHarness.cs
$natsHarnessContent = @'
using NATS.Client.Core;
using Npgsql;
using Microsoft.Extensions.Logging;

namespace SEOC.Tests.Harness
{
    public class NatsTestHarness : IDisposable
    {
        private readonly NatsConnection _nats;
        private readonly NpgsqlConnection _db;
        private readonly ILogger _logger;
        private bool _disposed;

        public NatsConnection Nats => _nats;
        public NpgsqlConnection Db => _db;

        public NatsTestHarness(string natsUrl = "nats://localhost:4222", string dbConnectionString = "Host=localhost;Database=se_telemetry;Username=postgres;Password=postgres")
        {
            _logger = LoggerFactory.Create(builder => builder.AddConsole()).CreateLogger<NatsTestHarness>();
            
            var natsOpts = NatsOpts.Default with { Url = natsUrl };
            _nats = new NatsConnection(natsOpts);
            
            _db = new NpgsqlConnection(dbConnectionString);
        }

        public async Task ConnectAsync(CancellationToken cancellationToken = default)
        {
            await _nats.ConnectAsync(cancellationToken);
            await _db.OpenAsync(cancellationToken);
            _logger.LogInformation("Connected to NATS and database");
        }

        public void Dispose()
        {
            if (!_disposed)
            {
                _db?.Dispose();
                _nats?.Dispose();
                _disposed = true;
            }
            GC.SuppressFinalize(this);
        }
    }
}
'@
$natsHarnessContent | Out-File -FilePath (Join-Path $harnessDir "NatsTestHarness.cs") -Encoding UTF8

# NatsSpawnedGrid.cs
$natsSpawnedGridContent = @'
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
'@
$natsSpawnedGridContent | Out-File -FilePath (Join-Path $harnessDir "NatsSpawnedGrid.cs") -Encoding UTF8

# Step 5: Generate Assertions files
Write-Host "Generating Assertions files..."

# NatsAssert.cs
$natsAssertContent = @'
using NATS.Client.Core;
using FluentAssertions;

namespace SEOC.Tests.Assertions
{
    public static class NatsAssert
    {
        public static async Task ReceiveMessageAsync<T>(NatsConnection nats, string subject, T expectedMessage, TimeSpan timeout)
        {
            var cts = new CancellationTokenSource(timeout);
            var received = false;
            
            await foreach (var msg in nats.SubscribeAsync<T>(subject).WithCancellation(cts.Token))
            {
                msg.Data.Should().BeEquivalentTo(expectedMessage);
                received = true;
                break;
            }
            
            received.Should().BeTrue($"Expected to receive message on {subject} within {timeout.TotalSeconds} seconds");
        }

        public static async Task ReceiveAnyMessageAsync<T>(NatsConnection nats, string subject, TimeSpan timeout)
        {
            var cts = new CancellationTokenSource(timeout);
            var received = false;
            
            await foreach (var msg in nats.SubscribeAsync<T>(subject).WithCancellation(cts.Token))
            {
                received = true;
                break;
            }
            
            received.Should().BeTrue($"Expected to receive at least one message on {subject} within {timeout.TotalSeconds} seconds");
        }
    }
}
'@
$natsAssertContent | Out-File -FilePath (Join-Path $assertionsDir "NatsAssert.cs") -Encoding UTF8

# TimescaleAssert.cs
$timescaleAssertContent = @'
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
'@
$timescaleAssertContent | Out-File -FilePath (Join-Path $assertionsDir "TimescaleAssert.cs") -Encoding UTF8

# Step 6: Generate Test files
Write-Host "Generating Test files..."

# ComponentTests.cs
$componentTestsContent = @'
using NUnit.Framework;
using FluentAssertions;
using System.Threading.Tasks;
using SEOC.Tests.Harness;
using SEOC.Tests.Assertions;

namespace SEOC.Tests.Tests
{
    [TestFixture]
    public class ComponentTests
    {
        private NatsTestHarness _harness;

        [OneTimeSetUp]
        public async Task SetUp()
        {
            _harness = new NatsTestHarness();
            await _harness.ConnectAsync();
        }

        [OneTimeTearDown]
        public void TearDown()
        {
            _harness?.Dispose();
        }

        [Test]
        public async Task DummySpawnTest()
        {
            // Arrange
            var grid = new NatsSpawnedGrid(_harness.Nats, $"test-grid-{Guid.NewGuid():N}");
            
            // Act
            await grid.SendTelemetryAsync("cpu_usage", 42.5);
            
            // Assert
            await NatsAssert.ReceiveAnyMessageAsync<string>(_harness.Nats, $"{grid.SubjectPrefix}.#", TimeSpan.FromSeconds(5));
            await TimescaleAssert.TelemetryRecordExistsAsync(_harness.Db, grid.GridId, "cpu_usage", TimeSpan.FromSeconds(10));
            
            await grid.DisposeAsync();
        }
    }
}
'@
$componentTestsContent | Out-File -FilePath (Join-Path $testsDir "ComponentTests.cs") -Encoding UTF8

# UnitTests.cs
$unitTestsContent = @'
using NUnit.Framework;
using FluentAssertions;

namespace SEOC.Tests.Tests
{
    [TestFixture]
    public class UnitTests
    {
        [Test]
        public void SampleUnitTest()
        {
            // Arrange
            var expected = 42;
            
            // Act
            var actual = 6 * 7;
            
            // Assert
            actual.Should().Be(expected);
        }

        [Test]
        public void StringManipulationTest()
        {
            // Arrange
            var input = "SEOC";
            
            // Act
            var result = input.ToLower();
            
            // Assert
            result.Should().Be("seoc");
            result.Should().NotBeNullOrEmpty();
            result.Should().HaveLength(4);
        }
    }
}
'@
$unitTestsContent | Out-File -FilePath (Join-Path $testsDir "UnitTests.cs") -Encoding UTF8

Write-Host "Phase 6 Integration Testing SDK setup complete!"
```
