using System;
using System.Collections.Concurrent;
using System.Linq;
using VRage.Game.ModAPI;

namespace SEOC.Plugin.Grid
{
    public class GridTracker
    {
        private readonly ConcurrentDictionary<long, IMyCubeGrid> _activeGrids = new ConcurrentDictionary<long, IMyCubeGrid>();

        public IMyCubeGrid[] ActiveGrids => _activeGrids.Values.ToArray();

        public void Track(IMyCubeGrid grid)
        {
            _activeGrids[grid.EntityId] = grid;
        }

        public void CleanupDead()
        {
            foreach (var kvp in _activeGrids)
            {
                if (kvp.Value == null || kvp.Value.Closed)
                {
                    _activeGrids.TryRemove(kvp.Key, out _);
                }
            }
        }
    }
}
