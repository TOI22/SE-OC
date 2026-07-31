using Serilog;
using System;

namespace SEOC.Plugin.Infrastructure
{
    public static class PluginLogger
    {
        private static ILogger _logger;

        public static void Init()
        {
            _logger = new LoggerConfiguration()
                .MinimumLevel.Debug()
                .WriteTo.File("GridSpawner_v2.log", rollingInterval: RollingInterval.Day)
                .CreateLogger();
        }

        public static void Info(string message) => _logger?.Information(message);
        public static void Warn(string message) => _logger?.Warning(message);
        public static void Error(string message, Exception ex = null) => _logger?.Error(ex, message);
        public static void Close() => Log.CloseAndFlush();
    }
}
