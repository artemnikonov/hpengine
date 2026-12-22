// WORK SHARED WITH THE THREAD POOL INSIDE ONE CORE CALL (port scheduling, no counterpart in the original).
//
// Run(chunks, body) calls body(0..chunks-1) once each, on the calling thread and on pool threads that come in time, and
// returns when all are done. The caller takes chunks itself until none is left, so a pool that is busy, slow to wake or
// absent costs nothing but the queueing. Only for bodies that read state nothing writes during the call and write only their
// own chunk's results: no script, no event, no RNG, no Core cache.
using System;
using System.Threading;

namespace HP1.UEScript
{
    public static class UEParallel
    {
        // HP1_CORE_PARALLEL=0: the caller runs every chunk itself (A/B and exactness checks).
        static readonly int Helpers = Environment.GetEnvironmentVariable("HP1_CORE_PARALLEL") == "0" ? 0
            : Math.Clamp(Environment.ProcessorCount - 2, 0, 3);

        // One object per Run: a pool item that comes late finds its own finished job.
        sealed class Job : IThreadPoolWorkItem
        {
            public Action<int> Body; public int Chunks;
            public Exception Failed;
            int _next, _done;
            public void Execute()
            {
                for (int i; (i = Interlocked.Increment(ref _next) - 1) < Chunks;)
                {
                    try { Body(i); }
                    catch (Exception e) { Interlocked.CompareExchange(ref Failed, e, null); }
                    Interlocked.Increment(ref _done);
                }
            }
            public void Join()
            {
                var spin = new SpinWait();
                while (Volatile.Read(ref _done) < Chunks) spin.SpinOnce(sleep1Threshold: -1);
            }
        }

        public static void Run(int chunks, Action<int> body)
        {
            var job = new Job { Body = body, Chunks = chunks };
            for (int h = Math.Min(Helpers, chunks - 1); h > 0; h--) ThreadPool.UnsafeQueueUserWorkItem(job, preferLocal: false);
            job.Execute();
            job.Join();
            if (job.Failed is { } e) System.Runtime.ExceptionServices.ExceptionDispatchInfo.Throw(e);
        }
    }
}
