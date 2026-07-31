using System;
using Newtonsoft.Json;
namespace SEOC.Shared.Commands {
    public class DespawnCommandDto {
        [JsonProperty("command_id")] public Guid CommandId { get; set; } = Guid.NewGuid();
        [JsonProperty("logical_id")] public string LogicalId { get; set; }
        [JsonProperty("entity_id")] public long? EntityId { get; set; }
        [JsonProperty("reason")] public string Reason { get; set; } = "unspecified";
    }
}

