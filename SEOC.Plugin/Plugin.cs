using System;
using VRage.Plugins;

namespace SEOC.Plugin
{
    public class Plugin : IPlugin
    {
        public void Dispose()
        {
            Infrastructure.PluginLogger.Close();
        }

        public void Init(object gameInstance)
        {
            Infrastructure.PluginLogger.Init();
            Infrastructure.PluginLogger.Info("GridSpawnerV2 Plugin Init");
        }

        public void Update()
        {
        }
    }
}
