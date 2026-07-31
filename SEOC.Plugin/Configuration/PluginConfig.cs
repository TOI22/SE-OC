using System.IO;
using System.Xml.Serialization;

namespace SEOC.Plugin.Configuration
{
    public class PluginConfig
    {
        public string NatsUrl { get; set; } = "nats://localhost:4222";
        public string NatsUser { get; set; } = "se_plugin";
        public string NatsPassword { get; set; } = "";
        public int TelemetryThrottleTicks { get; set; } = 30;
        public int CommandQueueMaxDrainMs { get; set; } = 5;
        public int OutboundQueueMaxSize { get; set; } = 10000;
        public string BlueprintsFolder { get; set; } = "";
        public string LogLevel { get; set; } = "Information";
        public string LogFilePath { get; set; } = "GridSpawner_v2.log";

        public static PluginConfig Load()
        {
            return new PluginConfig();
        }
    }
}
