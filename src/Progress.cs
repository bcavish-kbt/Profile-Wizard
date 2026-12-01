using System;
using System.Diagnostics;
using System.Threading;

namespace ProfileBridge
{
    public sealed class ProgressStatus
    {
        public string Stage { get; set; }
        public long Completed { get; set; }
        public long Total { get; set; }
        public TimeSpan Elapsed { get; set; }
        public TimeSpan StageElapsed { get; set; }
        public int? Percent { get { return Total < 0 ? (int?)null : Total == 0 ? 100 : (int)Math.Min(100, 100.0 * Completed / Total); } }
        public TimeSpan? Remaining
        {
            get { return Estimate(Completed, Total, StageElapsed); }
        }
        public static TimeSpan? Estimate(long completed, long total, TimeSpan elapsed)
        {
            if (total < 0) return null;
            if (completed >= total) return TimeSpan.Zero;
            if (completed <= 0 || elapsed.TotalSeconds < 2) return null;
            double seconds = elapsed.TotalSeconds * ((double)total - completed) / completed;
            if (Double.IsInfinity(seconds) || seconds > TimeSpan.MaxValue.TotalSeconds / 2) return null;
            return TimeSpan.FromSeconds(Math.Ceiling(seconds));
        }
        public static string Duration(TimeSpan value)
        {
            return ((long)value.TotalHours).ToString("00") + ":" + value.Minutes.ToString("00") + ":" + value.Seconds.ToString("00");
        }
    }
    // Workers update counters; the UI samples these at a fixed rate instead of queuing per-buffer UI events.
    public sealed class ProgressTracker
    {
        readonly object gate = new object();
        readonly Stopwatch elapsed = Stopwatch.StartNew();
        readonly Stopwatch stageElapsed = Stopwatch.StartNew();
        string stage = "Preparing";
        long completed;
        long total = -1;
        int cancelRequested;
        int cancellationDeferred;
        public bool CancellationRequested { get { return Interlocked.CompareExchange(ref cancelRequested, 0, 0) != 0; } }
        public void RequestCancel() { Interlocked.Exchange(ref cancelRequested, 1); }
        public void CheckCancellation()
        {
            if (CancellationRequested && cancellationDeferred == 0) throw new OperationCanceledException("Cancelled by the operator. Completed files have been retained.");
        }
        public IDisposable FinishCurrentFile()
        {
            CheckCancellation(); cancellationDeferred++; return new Deferral(this);
        }
        sealed class Deferral : IDisposable
        {
            ProgressTracker owner;
            public Deferral(ProgressTracker owner) { this.owner = owner; }
            public void Dispose() { if (owner != null) { owner.cancellationDeferred--; owner = null; } }
        }
        public void Stage(string name, long units = -1)
        {
            CheckCancellation();
            lock (gate) { stage = name; total = units; completed = 0; stageElapsed.Restart(); }
        }
        public void Add(long units)
        {
            CheckCancellation();
            if (units < 0) throw new ArgumentOutOfRangeException("units");
            lock (gate) { completed = total < 0 ? completed + units : completed + Math.Min(units, total - completed); }
        }
        public ProgressStatus Snapshot()
        {
            lock (gate) return new ProgressStatus { Stage = stage, Completed = completed, Total = total, Elapsed = elapsed.Elapsed, StageElapsed = stageElapsed.Elapsed };
        }
        public void Stop(bool success)
        {
            lock (gate)
            {
                elapsed.Stop(); stageElapsed.Stop();
                if (success) { stage = "Finished"; total = 1; completed = 1; }
                else stage = "Stopped during " + stage;
            }
        }
        public static long Weight(long length) { return Math.Max(1, length); }
    }
}
