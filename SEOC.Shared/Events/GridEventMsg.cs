using System;
using System.Text.Json.Serialization;
namespace SEOC.Shared.Events {
    public class GridEventMsg {
        [JsonPropertyName("logical_id")] public string LogicalId { get; set; }
        [JsonPropertyName("entity_id")] public long EntityId { get; set; }
        [JsonPropertyName("event_type")] public string EventType { get; set; }
        [JsonPropertyName("timestamp")] public long Timestamp { get; set; }
        [JsonPropertyName("command_id")] public Guid? CommandId { get; set; }
        [JsonPropertyName("metadata")] public GridEventMetadata Metadata { get; set; }
    }
    public class GridEventMetadata {
        [JsonPropertyName("blueprint")] public string Blueprint { get; set; }
        [JsonPropertyName("display_name")] public string DisplayName { get; set; }
        [JsonPropertyName("owner_id")] public long? OwnerId { get; set; }
        [JsonPropertyName("previous_entity_id")] public long? PreviousEntityId { get; set; }
    }
}
