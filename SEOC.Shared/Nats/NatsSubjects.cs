namespace SEOC.Shared.Nats {
    public static class NatsSubjects {
        public const string TelemetryGridPrefix = "se.telemetry.grid.";
        public static string TelemetryGrid(string logicalId) => $"{TelemetryGridPrefix}{logicalId}";
        public const string TelemetryGridWildcard = "se.telemetry.grid.*";

        public const string EventGridPrefix = "se.events.grid.";
        public static string EventGrid(string logicalId) => $"{EventGridPrefix}{logicalId}";
        public const string EventGridWildcard = "se.events.grid.*";

        public const string LogPbPrefix = "se.logs.pb.";
        public static string LogPb(string logicalId) => $"{LogPbPrefix}{logicalId}";
        public const string LogPbWildcard = "se.logs.pb.*";

        public const string CommandSpawn = "se.commands.spawn";
        public const string CommandDespawn = "se.commands.despawn";
        public const string CommandPbInjectPrefix = "se.commands.pb.inject.";
        public const string CommandPbRunPrefix = "se.commands.pb.run.";
        public const string CommandWildcard = "se.commands.>";

        public static string CommandPbInject(string logicalId) => $"{CommandPbInjectPrefix}{logicalId}";
        public static string CommandPbRun(string logicalId) => $"{CommandPbRunPrefix}{logicalId}";
    }
}
