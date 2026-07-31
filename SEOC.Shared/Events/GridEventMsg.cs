using System;
using Newtonsoft.Json;

namespace SEOC.Shared.Events
{
    public class GridEventMsg
    {
        [JsonProperty("logical_id")]
        public string LogicalId { get; set; }

        [JsonProperty("entity_id")]
        public long EntityId { get; set; }

        [JsonProperty("event_type")]
        public string EventType { get; set; }

        [JsonProperty("timestamp")]
        public long Timestamp { get; set; }

        [JsonProperty("command_id")]
        public Guid? CommandId { get; set; }

        [JsonProperty("metadata")]
        public GridEventMetadata Metadata { get; set; }
    }

    public class GridEventMetadata
    {
        [JsonProperty("blueprint")]
        public string Blueprint { get; set; }

        [JsonProperty("display_name")]
        public string DisplayName { get; set; }

        [JsonProperty("owner_id")]
        public long? OwnerId { get; set; }

        [JsonProperty("previous_entity_id")]
        public long? PreviousEntityId { get; set; }
    }
}
