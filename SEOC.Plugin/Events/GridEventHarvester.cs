using Sandbox.ModAPI;
using SEOC.Plugin.Grid;
using SEOC.Plugin.Infrastructure;
using System;
using VRage.Game.ModAPI;

namespace SEOC.Plugin.Events
{
    public class GridEventHarvester
    {
        private readonly OutboundQueue _outboundQueue;
        private readonly LogicalIdTracker _logicalIdTracker;

        public GridEventHarvester(OutboundQueue outboundQueue, LogicalIdTracker logicalIdTracker)
        {
            _outboundQueue = outboundQueue;
            _logicalIdTracker = logicalIdTracker;
        }

        public void RegisterEvents()
        {
            // Attach to engine events if necessary. Phase 2 stub.
        }
    }
}
