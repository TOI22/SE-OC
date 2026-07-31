using SEOC.Shared.Telemetry;
using MessagePack;
using System;
using VRage.Game.ModAPI;

namespace SEOC.Plugin.Telemetry
{
    public static class TelemetrySerializer
    {
        public static byte[] Serialize(IMyCubeGrid grid, string logicalId)
        {
            var msg = new GridTelemetryMsg
            {
                LogicalId = logicalId,
                EntityId = grid.EntityId,
                TimestampMs = DateTimeOffset.UtcNow.ToUnixTimeMilliseconds(),
                PosX = grid.PositionComp.GetPosition().X,
                PosY = grid.PositionComp.GetPosition().Y,
                PosZ = grid.PositionComp.GetPosition().Z,
                VelX = grid.Physics?.LinearVelocity.X ?? 0,
                VelY = grid.Physics?.LinearVelocity.Y ?? 0,
                VelZ = grid.Physics?.LinearVelocity.Z ?? 0,
                AngVelX = grid.Physics?.AngularVelocity.X ?? 0,
                AngVelY = grid.Physics?.AngularVelocity.Y ?? 0,
                AngVelZ = grid.Physics?.AngularVelocity.Z ?? 0,
                PowerPct = 1.0f,
                BlockCount = 0,
                IsStatic = grid.IsStatic
            };
            return MessagePackSerializer.Serialize(msg);
        }
    }
}
