using System;
using Newtonsoft.Json;
using SEOC.Shared.Common;
namespace SEOC.Shared.Commands {
    public class SpawnCommandDto {
        [JsonProperty("command_id")] public Guid CommandId { get; set; } = Guid.NewGuid();
        [JsonProperty("blueprint")] public string Blueprint { get; set; }
        [JsonProperty("blueprint_data")] public string BlueprintData { get; set; }
        [JsonProperty("display_name")] public string DisplayName { get; set; }
        [JsonProperty("position")] public Vector3Dto Position { get; set; } = new Vector3Dto();
        [JsonProperty("orientation")] public OrientationDto Orientation { get; set; }
        [JsonProperty("owner_id")] public long OwnerId { get; set; } = 0;
        [JsonProperty("requested_at")] public long RequestedAt { get; set; } = DateTimeOffset.UtcNow.ToUnixTimeMilliseconds();
    }
    public class OrientationDto {
        [JsonProperty("forward")] public Vector3Dto Forward { get; set; } = new Vector3Dto { X = 0, Y = 0, Z = -1 };
        [JsonProperty("up")] public Vector3Dto Up { get; set; } = new Vector3Dto { X = 0, Y = 1, Z = 0 };
    }
}

