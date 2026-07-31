using NATS.Client;
using SEOC.Plugin.Infrastructure;
using System;
using System.Threading;
using System.Threading.Tasks;

namespace SEOC.Plugin.Nats
{
    public class NatsBackgroundPublisher
    {
        private readonly OutboundQueue _outboundQueue;
        private readonly NatsConnectionManager _connectionManager;
        private CancellationTokenSource _cts;
        private Task _publishTask;

        public NatsBackgroundPublisher(OutboundQueue outboundQueue, NatsConnectionManager connectionManager)
        {
            _outboundQueue = outboundQueue;
            _connectionManager = connectionManager;
        }

        public void Start()
        {
            _cts = new CancellationTokenSource();
            _publishTask = Task.Run(() => PublishLoop(_cts.Token));
        }

        public void Stop()
        {
            _cts?.Cancel();
            if (_publishTask != null)
            {
                try { _publishTask.Wait(2000); }
                catch (AggregateException) { /* Expected on cancellation */ }
            }
        }

        private async Task PublishLoop(CancellationToken ct)
        {
            while (!ct.IsCancellationRequested)
            {
                while (_outboundQueue.TryDequeue(out var msg))
                {
                    try
                    {
                        _connectionManager.Connection.Publish(msg.Subject, msg.Payload);
                    }
                    catch (NATSConnectionClosedException)
                    {
                        await Task.Delay(100, ct);
                        break;
                    }
                    catch
                    {
                        // Ignore other errors and drop msg or retry logic
                    }
                }
                await Task.Delay(10, ct);
            }
        }
    }
}
