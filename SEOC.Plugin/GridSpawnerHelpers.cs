using System;
using System.Collections.Generic;
using System.Linq;
using System.Reflection;
using Sandbox.Game.Entities;
using Sandbox.Game.GameSystems;
using VRage.Game.Entity;
using VRage.ModAPI;

namespace TOI22.GridSpawner.Helpers
{
    /// <summary>
    /// GS-01: Reflection helper targets for GridSpawner Plugin v2.
    /// </summary>
    public static class GridSpawnerReflection
    {
        private static MethodInfo _getEntityByIdMethod;
        private static MethodInfo _showNotificationMethod;

        static GridSpawnerReflection()
        {
            // MyEntities.GetEntityById(long entityId)
            _getEntityByIdMethod = typeof(MyEntities).GetMethod("GetEntityById",
                BindingFlags.Public | BindingFlags.Static,
                null,
                new[] { typeof(long) },
                null);

            // MyVisualScriptLogicProvider.ShowNotification(string message, int disappearTimeMs, string font)
            _showNotificationMethod = typeof(MyVisualScriptLogicProvider).GetMethod("ShowNotification",
                BindingFlags.Public | BindingFlags.Static);
        }

        /// <summary>
        /// Retrieves entity by EntityId using MyEntities reflection target.
        /// </summary>
        public static MyEntity GetEntityById(long entityId)
        {
            if (_getEntityByIdMethod != null)
            {
                return _getEntityByIdMethod.Invoke(null, new object[] { entityId }) as MyEntity;
            }
            return null;
        }

        /// <summary>
        /// Sets grid DisplayName directly (Property on MyEntity, public setter).
        /// </summary>
        public static void SetGridDisplayName(MyCubeGrid grid, string newName)
        {
            if (grid != null)
            {
                grid.DisplayName = newName;
            }
        }

        /// <summary>
        /// Shows in-game notification via MyVisualScriptLogicProvider reflection target.
        /// </summary>
        public static void ShowNotification(string message, int durationMs = 2000, string font = "White")
        {
            if (_showNotificationMethod != null)
            {
                _showNotificationMethod.Invoke(null, new object[] { message, durationMs, font });
            }
        }
    }

    /// <summary>
    /// GS-02: Logical ID tracking for EntityId stability across world reloads.
    /// Uses CustomData or DisplayName as persistent unique identifier.
    /// </summary>
    public class LogicalIdTracker
    {
        private readonly Dictionary<string, long> _logicalToEntityMap = new Dictionary<string, long>();

        /// <summary>
        /// Rebuilds mapping by scanning all current grids in the world.
        /// Call on world load or grid spawn.
        /// </summary>
        public void RefreshMapping()
        {
            _logicalToEntityMap.Clear();

            var entities = MyEntities.GetEntities();
            foreach (var entity in entities)
            {
                if (entity is MyCubeGrid grid)
                {
                    string logicalId = ExtractLogicalId(grid);
                    if (!string.IsNullOrEmpty(logicalId))
                    {
                        _logicalToEntityMap[logicalId] = grid.EntityId;
                    }
                }
            }
        }

        /// <summary>
        /// Extracts logical ID from grid CustomData or DisplayName.
        /// </summary>
        public string ExtractLogicalId(MyCubeGrid grid)
        {
            if (grid == null) return null;

            // Priority 1: Check CustomData header "[LogicalId=...]"
            if (!string.IsNullOrWhiteSpace(grid.CustomData))
            {
                foreach (var line in grid.CustomData.Split('\n'))
                {
                    var trimmed = line.Trim();
                    if (trimmed.StartsWith("LogicalId=", StringComparison.OrdinalIgnoreCase))
                    {
                        return trimmed.Substring("LogicalId=".Length).Trim();
                    }
                }
            }

            // Priority 2: Fallback to DisplayName
            return grid.DisplayName;
        }

        /// <summary>
        /// Sets logical ID in grid CustomData.
        /// </summary>
        public void TagGridWithLogicalId(MyCubeGrid grid, string logicalId)
        {
            if (grid == null || string.IsNullOrEmpty(logicalId)) return;

            string tag = $"LogicalId={logicalId}";
            if (string.IsNullOrWhiteSpace(grid.CustomData))
            {
                grid.CustomData = tag;
            }
            else if (!grid.CustomData.Contains("LogicalId="))
            {
                grid.CustomData = tag + "\n" + grid.CustomData;
            }
        }

        /// <summary>
        /// Resolves EntityId by LogicalId. Returns null if not found.
        /// </summary>
        public long? FindEntityId(string logicalId)
        {
            if (string.IsNullOrEmpty(logicalId)) return null;

            if (_logicalToEntityMap.TryGetValue(logicalId, out var entityId))
            {
                // Verify entity still exists
                var entity = GridSpawnerReflection.GetEntityById(entityId);
                if (entity != null && !entity.Closed)
                    return entityId;
            }

            // Fallback: rescale & find
            RefreshMapping();
            return _logicalToEntityMap.TryGetValue(logicalId, out var refreshedId) ? refreshedId : (long?)null;
        }
    }
}
