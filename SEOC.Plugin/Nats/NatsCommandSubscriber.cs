using System;
using System.Collections.Concurrent;
using System.Collections.Generic;
using System.Linq;
using System.Text;
using NATS.Client;
using SEOC.Plugin.Commands;

namespace SEOC.Plugin.Nats
{
    /// <summary>
    /// Subscribes to NATS subjects, maps incoming messages to handlers,
    /// and queues MainThreadCommands for execution on the game main thread.
    /// </summary>
    public class NatsCommandSubscriber : IDisposable
    {
        private readonly IConnection _natsConnection;
        private readonly IEnumerable<ICommandHandler> _handlers;
        private readonly ConcurrentQueue<MainThreadCommand> _mainThreadQueue;
        private readonly List<IAsyncSubscription> _subscriptions = new List<IAsyncSubscription>();

        public NatsCommandSubscriber(
            IConnection natsConnection,
            IEnumerable<ICommandHandler> handlers,
            ConcurrentQueue<MainThreadCommand> mainThreadQueue)
        {
            _natsConnection = natsConnection ?? throw new ArgumentNullException(nameof(natsConnection));
            _handlers = handlers ?? throw new ArgumentNullException(nameof(handlers));
            _mainThreadQueue = mainThreadQueue ?? throw new ArgumentNullException(nameof(mainThreadQueue));
        }

        /// <summary>
        /// Starts subscribing to all handler subject patterns.
        /// </summary>
        public void Start()
        {
            foreach (var handler in _handlers)
            {
                if (string.IsNullOrWhiteSpace(handler.SubjectPattern))
                {
                    continue;
                }

                var subscription = _natsConnection.SubscribeAsync(
                    handler.SubjectPattern,
                    (sender, args) => HandleMessage(handler, args.Message));

                _subscriptions.Add(subscription);
            }
        }

        private void HandleMessage(ICommandHandler handler, Msg msg)
        {
            try
            {
                var command = handler.Deserialize(msg);
                if (command != null)
                {
                    _mainThreadQueue.Enqueue(command);
                }
            }
            catch (Exception ex)
            {
                // Log or handle deserialization errors appropriately
                System.Diagnostics.Debug.WriteLine($"Error handling NATS message: {ex.Message}");
            }
        }

        public void Dispose()
        {
            foreach (var subscription in _subscriptions)
            {
                subscription?.Unsubscribe();
            }
            _subscriptions.Clear();
        }
    }
}
