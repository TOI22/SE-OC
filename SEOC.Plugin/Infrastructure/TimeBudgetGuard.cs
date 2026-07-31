using System.Diagnostics;
using System;

namespace SEOC.Plugin.Infrastructure
{
    public struct TimeBudgetGuard : IDisposable
    {
        private readonly long _deadline;

        public TimeBudgetGuard(int maxMs)
        {
            _deadline = Stopwatch.GetTimestamp() + (long)(maxMs * Stopwatch.Frequency / 1000.0);
        }

        public bool Exceeded => Stopwatch.GetTimestamp() >= _deadline;

        public void Dispose() { }
    }
}
