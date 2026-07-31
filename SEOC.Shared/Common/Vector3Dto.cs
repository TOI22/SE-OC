using Newtonsoft.Json;
namespace SEOC.Shared.Common {
    public class Vector3Dto {
        [JsonProperty("x")] public double X { get; set; }
        [JsonProperty("y")] public double Y { get; set; }
        [JsonProperty("z")] public double Z { get; set; }
    }
}

