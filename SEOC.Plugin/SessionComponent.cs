using Sandbox.Common.ObjectBuilders;
using SEOC.Plugin.Configuration;
using SEOC.Plugin.Infrastructure;
using SEOC.Plugin.Nats;
using System;
using VRage.Game;
using VRage.Game.Components;

namespace SEOC.Plugin
{
    [MySessionComponentDescriptor(MyUpdateOrder.AfterSimulation)]
    public class SessionComponent : MySessionComponentBase
    {
        private PluginConfig _config;
        private NatsConnectionManager _nats;
        private OutboundQueue _outboundQueue;
        private NatsBackgroundPublisher _publisher;
        private MainThreadQueue _commandQueue;

        public override void Init(MyObjectBuilder_SessionComponent sessionComponent)
        {
            base.Init(sessionComponent);
            
            _config = PluginConfig.Load();
            _outboundQueue = new OutboundQueue(_config.OutboundQueueMaxSize);
            _nats = new NatsConnectionManager(_config);
            _publisher = new NatsBackgroundPublisher(_outboundQueue, _nats);
            _commandQueue = new MainThreadQueue();

            try
            {
                _nats.Connect();
                _publisher.Start();
                PluginLogger.Info("SessionComponent initialized and NATS connected.");
            }
            catch (Exception ex)
            {
                PluginLogger.Error("Failed to initialize NATS", ex);
            }
        }

        public override void UpdateAfterSimulation()
        {
            base.UpdateAfterSimulation();

            using (var budget = new TimeBudgetGuard(_config.CommandQueueMaxDrainMs))
            {
                while (!budget.Exceeded && _commandQueue.TryDequeue(out var cmd))
                {
                    try
                    {
                        cmd();
                    }
                    catch (Exception ex)
                    {
                        PluginLogger.Error("Error executing command on main thread", ex);
                    }
                }
            }
        }

        protected override void UnloadData()
        {
            _publisher?.Stop();
            _nats?.Dispose();
            PluginLogger.Info("SessionComponent unloaded.");
            base.UnloadData();
        }
    }
}
