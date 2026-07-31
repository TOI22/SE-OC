using System.Collections.Concurrent;

namespace SEOC.Plugin.Infrastructure
{
    public class NatsMessage
    {
        public string Subject { get; set; }
        public byte[] Payload { get; set; }
    }

    public class OutboundQueue
    {
        private readonly ConcurrentQueue<NatsMessage> _queue = new ConcurrentQueue<NatsMessage>();
        private readonly int _maxSize;

        public OutboundQueue(int maxSize)
        {
            _maxSize = maxSize;
        }

        public void Enqueue(string subject, byte[] payload)
        {
            if (_queue.Count < _maxSize)
            {
                _queue.Enqueue(new NatsMessage { Subject = subject, Payload = payload });
            }
        }

        public bool TryDequeue(out NatsMessage msg)
        {
            return _queue.TryDequeue(out msg);
        }
    }
}
