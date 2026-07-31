using System;
using System.Text.Json.Serialization;
namespace SEOC.Shared.Commands {
    public class PBInjectCommandDto {
        [JsonPropertyName("command_id")] public Guid CommandId { get; set; } = Guid.NewGuid();
        [JsonPropertyName("logical_id")] public string LogicalId { get; set; }
        [JsonPropertyName("pb_block_name")] public string PBBlockName { get; set; }
        [JsonPropertyName("code")] public string Code { get; set; }
        [JsonPropertyName("auto_run")] public bool AutoRun { get; set; } = false;
        [JsonPropertyName("run_argument")] public string RunArgument { get; set; } = "";
    }
}
