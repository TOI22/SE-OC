using System;
using System.Text.Json.Serialization;
namespace SEOC.Shared.Commands {
    public class DespawnCommandDto {
        [JsonPropertyName("command_id")] public Guid CommandId { get; set; } = Guid.NewGuid();
        [JsonPropertyName("logical_id")] public string LogicalId { get; set; }
        [JsonPropertyName("entity_id")] public long? EntityId { get; set; }
        [JsonPropertyName("reason")] public string Reason { get; set; } = "unspecified";
    }
}
