using SEOC.Shared.Telemetry;
using System.Collections.Concurrent;
using System.Collections.Generic;

namespace SEOC.Consumer
{
    public class BatchBuffer
    {
        private readonly ConcurrentQueue<GridTelemetryMsg> _queue = new ConcurrentQueue<GridTelemetryMsg>();
        
        public void Add(GridTelemetryMsg msg)
        {
            _queue.Enqueue(msg);
        }

        public List<GridTelemetryMsg> Drain(int maxCount)
        {
            var list = new List<GridTelemetryMsg>();
            while (list.Count < maxCount && _queue.TryDequeue(out var msg))
            {
                list.Add(msg);
            }
            return list;
        }
    }
}
