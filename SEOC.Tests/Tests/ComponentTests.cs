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
