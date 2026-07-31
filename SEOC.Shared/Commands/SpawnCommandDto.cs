using System;
using System.Text.Json.Serialization;
using SEOC.Shared.Common;
namespace SEOC.Shared.Commands {
    public class SpawnCommandDto {
        [JsonPropertyName("command_id")] public Guid CommandId { get; set; } = Guid.NewGuid();
        [JsonPropertyName("blueprint")] public string Blueprint { get; set; }
        [JsonPropertyName("display_name")] public string DisplayName { get; set; }
        [JsonPropertyName("position")] public Vector3Dto Position { get; set; } = new Vector3Dto();
        [JsonPropertyName("orientation")] public OrientationDto Orientation { get; set; }
        [JsonPropertyName("owner_id")] public long OwnerId { get; set; } = 0;
        [JsonPropertyName("requested_at")] public long RequestedAt { get; set; } = DateTimeOffset.UtcNow.ToUnixTimeMilliseconds();
    }
    public class OrientationDto {
        [JsonPropertyName("forward")] public Vector3Dto Forward { get; set; } = new Vector3Dto { X = 0, Y = 0, Z = -1 };
        [JsonPropertyName("up")] public Vector3Dto Up { get; set; } = new Vector3Dto { X = 0, Y = 1, Z = 0 };
    }
}
