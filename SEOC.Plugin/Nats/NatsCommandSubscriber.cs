using System;
using System.Collections.Generic;
using NATS.Client;
using SEOC.Plugin.Commands;
using SEOC.Plugin.Infrastructure;

namespace SEOC.Plugin.Nats
{
    public class NatsCommandSubscriber : IDisposable
    {
        private readonly IConnection _natsConnection;
        private readonly IEnumerable<ICommandHandler> _handlers;
        private readonly MainThreadQueue _mainThreadQueue;
        private readonly List<IAsyncSubscription> _subscriptions = new List<IAsyncSubscription>();

        public NatsCommandSubscriber(
            IConnection natsConnection,
            IEnumerable<ICommandHandler> handlers,
            MainThreadQueue mainThreadQueue)
        {
            _natsConnection = natsConnection ?? throw new ArgumentNullException(nameof(natsConnection));
            _handlers = handlers ?? throw new ArgumentNullException(nameof(handlers));
            _mainThreadQueue = mainThreadQueue ?? throw new ArgumentNullException(nameof(mainThreadQueue));
        }

        public void Start()
        {
            foreach (var handler in _handlers)
            {
                if (string.IsNullOrWhiteSpace(handler.SubjectPattern))
                {
                    PluginLogger.Warn($"Handler {handler.GetType().Name} has empty SubjectPattern, skipping");
                    continue;
                }

                PluginLogger.Info($"Subscribing to: {handler.SubjectPattern} (handler: {handler.GetType().Name})");

                try
                {
                    var sub = _natsConnection.SubscribeAsync(handler.SubjectPattern);
                    sub.MessageHandler += (sender, args) => HandleMessage(handler, args.Message);
                    sub.Start();

                    _subscriptions.Add(sub);
                    PluginLogger.Info($"  Subscribed OK to {handler.SubjectPattern}");
                }
                catch (Exception ex)
                {
                    PluginLogger.Error($"  Subscribe FAILED for {handler.SubjectPattern}", ex);
                }
            }

            PluginLogger.Info($"NatsCommandSubscriber started with {_subscriptions.Count} subscriptions");
        }

        private void HandleMessage(ICommandHandler handler, Msg msg)
        {
            try
            {
                PluginLogger.Info($"NATS message received: {msg.Subject} -> {handler.GetType().Name}");
                var command = handler.Deserialize(msg);
                if (command != null)
                {
                    _mainThreadQueue.Enqueue(command);
                    PluginLogger.Info($"  Command queued: {command.GetType().Name}");
                }
            }
            catch (Exception ex)
            {
                PluginLogger.Error($"Error handling NATS message on {msg.Subject}", ex);
            }
        }

        public void Dispose()
        {
            PluginLogger.Info($"NatsCommandSubscriber disposing {_subscriptions.Count} subscriptions...");
            foreach (var subscription in _subscriptions)
            {
                try { subscription?.Unsubscribe(); }
                catch (Exception ex) { PluginLogger.Error("Error unsubscribing", ex); }
            }
            _subscriptions.Clear();
            PluginLogger.Info("NatsCommandSubscriber disposed");
        }
    }
}
