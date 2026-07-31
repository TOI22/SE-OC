using System;
using System.Text.Json.Serialization;
namespace SEOC.Shared.Commands {
    public class PBRunCommandDto {
        [JsonPropertyName("command_id")] public Guid CommandId { get; set; } = Guid.NewGuid();
        [JsonPropertyName("logical_id")] public string LogicalId { get; set; }
        [JsonPropertyName("pb_block_name")] public string PBBlockName { get; set; }
        [JsonPropertyName("argument")] public string Argument { get; set; } = "";
    }
}
