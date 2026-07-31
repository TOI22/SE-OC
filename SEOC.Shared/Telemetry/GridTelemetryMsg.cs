using MessagePack;
namespace SEOC.Shared.Telemetry {
    [MessagePackObject]
    public class GridTelemetryMsg {
        [Key(0)] public string LogicalId { get; set; }
        [Key(1)] public long EntityId { get; set; }
        [Key(2)] public long TimestampMs { get; set; }
        [Key(3)] public double PosX { get; set; }
        [Key(4)] public double PosY { get; set; }
        [Key(5)] public double PosZ { get; set; }
        [Key(6)] public double VelX { get; set; }
        [Key(7)] public double VelY { get; set; }
        [Key(8)] public double VelZ { get; set; }
        [Key(9)] public double AngVelX { get; set; }
        [Key(10)] public double AngVelY { get; set; }
        [Key(11)] public double AngVelZ { get; set; }
        [Key(12)] public float PowerPct { get; set; }
        [Key(13)] public int BlockCount { get; set; }
        [Key(14)] public bool IsStatic { get; set; }
    }
}
