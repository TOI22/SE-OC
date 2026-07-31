using SEOC.Shared.Telemetry;
using SEOC.Plugin.Grid;
using SEOC.Plugin.Infrastructure;
using System;
using VRage.Game.ModAPI;

namespace SEOC.Plugin.Telemetry
{
    public class TelemetryHarvester
    {
        private readonly GridTracker _gridTracker;
        private readonly LogicalIdTracker _logicalIdTracker;
        private readonly OutboundQueue _outboundQueue;

        public TelemetryHarvester(GridTracker gridTracker, LogicalIdTracker logicalIdTracker, OutboundQueue outboundQueue)
        {
            _gridTracker = gridTracker;
            _logicalIdTracker = logicalIdTracker;
            _outboundQueue = outboundQueue;
        }

        public void Harvest()
        {
            foreach (var grid in _gridTracker.ActiveGrids)
            {
                if (grid == null || grid.Closed) continue;

                var logicalId = _logicalIdTracker.GetOrCreateLogicalId(grid);
                var subject = $"se.telemetry.grid.{logicalId}";

                var bytes = TelemetrySerializer.Serialize(grid, logicalId);
                _outboundQueue.Enqueue(subject, bytes);
            }
        }
    }
}
