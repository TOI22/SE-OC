using System;
using System.IO;

namespace SEOC.Plugin.Infrastructure
{
    public static class PluginLogger
    {
        private static readonly object _lock = new object();
        private static string _logPath;

        public static void Init()
        {
            try
            {
                _logPath = Path.Combine(
                    Environment.GetFolderPath(Environment.SpecialFolder.ApplicationData),
                    "SpaceEngineers", "seoc_plugin.log");

                // Also ensure directory exists
                Directory.CreateDirectory(Path.GetDirectoryName(_logPath));

                Raw("=== PluginLogger initialized ===");
                Raw("Log path: " + _logPath);
            }
            catch (Exception ex)
            {
                try
                {
                    _logPath = Path.Combine(Path.GetTempPath(), "seoc_plugin.log");
                    Raw("=== PluginLogger FALLBACK initialized ===");
                    Raw("Error: " + ex);
                }
                catch { }
            }
        }

        public static void Info(string message) => Raw("INFO", message);
        public static void Warn(string message) => Raw("WARN", message);
        public static void Error(string message, Exception ex = null)
        {
            Raw("ERROR", message);
            if (ex != null) Raw("ERROR", ex.ToString());
        }

        public static void Close()
        {
            Raw("=== PluginLogger closed ===");
        }

        private static void Raw(string level, string msg)
        {
            Raw($"{level}  {msg}");
        }

        private static void Raw(string msg)
        {
            try
            {
                var line = $"[{DateTime.UtcNow:O}] {msg}\n";
                lock (_lock)
                {
                    File.AppendAllText(_logPath, line);
                }
            }
            catch { }
        }
    }
}
