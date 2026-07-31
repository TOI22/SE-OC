using Sandbox.ModAPI;
using System;
using System.Collections.Concurrent;
using System.Collections.Generic;
using System.Text.RegularExpressions;
using VRage.Game.ModAPI;

namespace SEOC.Plugin.Grid
{
    public class LogicalIdTracker
    {
        private readonly ConcurrentDictionary<long, string> _entityToLogical = new ConcurrentDictionary<long, string>();
        private readonly ConcurrentDictionary<string, long> _logicalToEntity = new ConcurrentDictionary<string, long>();

        public void RegisterGridEvents()
        {
            if (MyAPIGateway.GridGroups != null)
            {
                MyAPIGateway.GridGroups.OnGridGroupCreated += OnGridGroupCreated;
                MyAPIGateway.GridGroups.OnGridGroupDestroyed += OnGridGroupDestroyed;
            }
        }

        private void OnGridGroupCreated(IMyGridGroupData group) { }
        private void OnGridGroupDestroyed(IMyGridGroupData group) { }

        public string GetLogicalId(long entityId)
        {
            if (_entityToLogical.TryGetValue(entityId, out var existing))
                return existing;
            return $"entity-{entityId}";
        }

        public string GetOrCreateLogicalId(IMyCubeGrid grid)
        {
            if (_entityToLogical.TryGetValue(grid.EntityId, out var existing))
                return existing;

            var logicalId = ResolveLogicalId(grid);
            _entityToLogical[grid.EntityId] = logicalId;
            _logicalToEntity[logicalId] = grid.EntityId;
            return logicalId;
        }

        private string ResolveLogicalId(IMyCubeGrid grid)
        {
            var cockpit = FindMainCockpit(grid);
            if (cockpit != null)
            {
                var customData = cockpit.CustomData;
                var match = Regex.Match(customData, @"LogicalId=([A-Za-z0-9_\-]+)");
                if (match.Success) return match.Groups[1].Value;

                if (!string.IsNullOrWhiteSpace(cockpit.CustomName))
                    return Sanitize(cockpit.CustomName);
            }

            if (!string.IsNullOrWhiteSpace(grid.DisplayName))
                return Sanitize(grid.DisplayName);

            return $"entity-{grid.EntityId}";
        }

        private Sandbox.ModAPI.Ingame.IMyCockpit FindMainCockpit(IMyCubeGrid grid)
        {
            return null; // simplified
        }

        private static string Sanitize(string raw)
        {
            var res = Regex.Replace(raw, @"[^A-Za-z0-9_\-]", "_").TrimEnd('_');
            return res.Length > 64 ? res.Substring(0, 64) : res;
        }
    }
}
