using Sandbox.Common.ObjectBuilders;
using SEOC.Plugin.Commands;
using SEOC.Plugin.Commands.Handlers;
using SEOC.Plugin.Configuration;
using SEOC.Plugin.Infrastructure;
using SEOC.Plugin.Nats;
using System;
using System.Collections.Generic;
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
        private NatsCommandSubscriber _subscriber;

        public override void Init(MyObjectBuilder_SessionComponent sessionComponent)
        {
            base.Init(sessionComponent);
            PluginLogger.Info("=== SessionComponent.Init() START ===");

            try
            {
                _config = PluginConfig.Load();
                PluginLogger.Info($"Config loaded. NATS URL: {_config.NatsUrl}");

                _outboundQueue = new OutboundQueue(_config.OutboundQueueMaxSize);
                PluginLogger.Info("OutboundQueue created");

                _nats = new NatsConnectionManager(_config);
                PluginLogger.Info("NatsConnectionManager created");

                _publisher = new NatsBackgroundPublisher(_outboundQueue, _nats);
                PluginLogger.Info("NatsBackgroundPublisher created");

                _commandQueue = new MainThreadQueue();
                PluginLogger.Info("MainThreadQueue created");

                PluginLogger.Info("Connecting to NATS...");
                _nats.Connect();
                PluginLogger.Info("NATS connected successfully!");

                PluginLogger.Info("Starting background publisher...");
                _publisher.Start();
                PluginLogger.Info("Background publisher started");

                PluginLogger.Info("Creating command handlers...");
                var handlers = new List<ICommandHandler>
                {
                    new SpawnCommandHandler(_outboundQueue),
                    new DespawnCommandHandler(_outboundQueue),
                    new PBInjectCommandHandler(_outboundQueue),
                    new PBRunCommandHandler(_outboundQueue),
                    new PBLogInterceptor()
                };
                PluginLogger.Info($"Created {handlers.Count} handlers");

                PluginLogger.Info("Creating NatsCommandSubscriber...");
                _subscriber = new NatsCommandSubscriber(_nats.Connection, handlers, _commandQueue);
                PluginLogger.Info("NatsCommandSubscriber created");

                PluginLogger.Info("Starting subscriber...");
                _subscriber.Start();
                PluginLogger.Info("Subscriber started. Subscribing to: seoc.command.*");

                PluginLogger.Info("=== SessionComponent.Init() OK ===");
            }
            catch (Exception ex)
            {
                PluginLogger.Error("=== SessionComponent.Init() FAILED ===", ex);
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
                        cmd.Execute();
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
            PluginLogger.Info("=== SessionComponent.UnloadData() ===");
            try
            {
                _subscriber?.Dispose();
                PluginLogger.Info("Subscriber disposed");
            }
            catch (Exception ex)
            {
                PluginLogger.Error("Error disposing subscriber", ex);
            }

            try
            {
                _publisher?.Stop();
                PluginLogger.Info("Publisher stopped");
            }
            catch (Exception ex)
            {
                PluginLogger.Error("Error stopping publisher", ex);
            }

            try
            {
                _nats?.Dispose();
                PluginLogger.Info("NATS disposed");
            }
            catch (Exception ex)
            {
                PluginLogger.Error("Error disposing NATS", ex);
            }

            PluginLogger.Info("=== SessionComponent.UnloadData() DONE ===");
            base.UnloadData();
        }
    }
}
