using System;
using System.IO;
using VRage.Plugins;

namespace SEOC.Plugin
{
    public class Plugin : IPlugin
    {
        public void Dispose()
        {
            try { File.AppendAllText("C:\\Temp\\seoc_init.log", $"DISPOSE {DateTime.UtcNow:O}\n"); } catch { }
            Infrastructure.PluginLogger.Close();
        }

        public void Init(object gameInstance)
        {
            try { File.WriteAllText("C:\\Temp\\seoc_init.log", $"INIT {DateTime.UtcNow:O}\n"); } catch { }
            Infrastructure.PluginLogger.Init();
        }

        public void Update() { }
    }
}
