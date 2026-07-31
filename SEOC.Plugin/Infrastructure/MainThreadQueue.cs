using System.Collections.Concurrent;
using SEOC.Plugin.Commands;

namespace SEOC.Plugin.Infrastructure
{
    public class MainThreadQueue
    {
        private readonly ConcurrentQueue<MainThreadCommand> _queue = new ConcurrentQueue<MainThreadCommand>();

        public void Enqueue(MainThreadCommand command)
        {
            _queue.Enqueue(command);
        }

        public bool TryDequeue(out MainThreadCommand command)
        {
            return _queue.TryDequeue(out command);
        }
    }
}
