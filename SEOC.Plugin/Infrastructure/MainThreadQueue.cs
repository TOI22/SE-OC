using System;
using System.Collections.Concurrent;

namespace SEOC.Plugin.Infrastructure
{
    public class MainThreadQueue
    {
        private readonly ConcurrentQueue<Action> _queue = new ConcurrentQueue<Action>();

        public void Enqueue(Action action)
        {
            _queue.Enqueue(action);
        }

        public bool TryDequeue(out Action action)
        {
            return _queue.TryDequeue(out action);
        }
    }
}
