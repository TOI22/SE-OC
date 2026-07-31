using System;
using Newtonsoft.Json;
namespace SEOC.Shared.Commands {
    public class PBRunCommandDto {
        [JsonProperty("command_id")] public Guid CommandId { get; set; } = Guid.NewGuid();
        [JsonProperty("logical_id")] public string LogicalId { get; set; }
        [JsonProperty("pb_block_name")] public string PBBlockName { get; set; }
        [JsonProperty("argument")] public string Argument { get; set; } = "";
    }
}

