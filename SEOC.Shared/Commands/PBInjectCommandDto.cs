using System;
using Newtonsoft.Json;
namespace SEOC.Shared.Commands {
    public class PBInjectCommandDto {
        [JsonProperty("command_id")] public Guid CommandId { get; set; } = Guid.NewGuid();
        [JsonProperty("logical_id")] public string LogicalId { get; set; }
        [JsonProperty("pb_block_name")] public string PBBlockName { get; set; }
        [JsonProperty("code")] public string Code { get; set; }
        [JsonProperty("auto_run")] public bool AutoRun { get; set; } = false;
        [JsonProperty("run_argument")] public string RunArgument { get; set; } = "";
    }
}

