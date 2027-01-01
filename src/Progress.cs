using System;
using System.Diagnostics;
using System.Threading;

namespace ProfileWizard
{
    internal static class WorkerPolicy {static int count=16;internal const int Maximum=64;internal static int Count {get{return Interlocked.CompareExchange(ref count,0,0);}set{if(value<1||value>Maximum)throw new ArgumentOutOfRangeException("value");int minimum,io;ThreadPool.GetMinThreads(out minimum,out io);ThreadPool.SetMinThreads(Math.Max(value+4,Environment.ProcessorCount),io);Interlocked.Exchange(ref count,value);}}}
    public sealed class ProgressStatus
    {
        public ProgressStatus(){WorkDivisor=1;UnitLabel="bytes";}
        public int WorkDivisor {get;set;} public string UnitLabel {get;set;}
        public long DisplayCompleted {get{return Completed/Math.Max(1,WorkDivisor);}}
        public long DisplayTotal {get{return Total<0?Total:Total/Math.Max(1,WorkDivisor);}}
        public string Stage { get; set; }
        public int PhaseNumber {get;set;}
        public int OverallPhase {get;set;} public int PhaseTotal {get;set;} public string PhaseName {get;set;}
        public string PhaseLabel {get{return PhaseTotal>0?"Phase "+OverallPhase+" of "+PhaseTotal+" · "+PhaseName:(PhaseNumber>0?"Phase "+PhaseNumber:"");}}
        public long FilesCompleted { get; set; }
        public string CurrentFile { get; set; }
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
        int phaseNumber; int overallPhase; int stageOverallPhase; string[] phasePlan;
        public void Plan(params string[] names){if(names==null||names.Length==0)throw new ArgumentException("A phase plan needs steps.");foreach(string name in names)if(String.IsNullOrWhiteSpace(name))throw new ArgumentException("A phase needs a name.");lock(gate){if(phasePlan!=null)throw new InvalidOperationException("Phase plan already set.");phasePlan=(string[])names.Clone();overallPhase=1;}}
        // Installed programs get their own phase when the backup carries them, so the program and profile captures
        // each show (and time) on their own.
        public void PlanBackup(bool encrypted,bool delivery,bool programs=false){var steps=new System.Collections.Generic.List<string>{"Preflight, snapshots and file scan"};if(programs)steps.Add("Back up installed programs");steps.Add("Back up profiles and printers");steps.Add("Verify backup");if(encrypted)steps.Add("Encrypt backup");steps.Add("Clean temporary work");if(delivery)steps.Add("Deliver backup");Plan(steps.ToArray());}
        public void AdvancePhase(string name){lock(gate){if(phasePlan==null)return;int index=Array.IndexOf(phasePlan,name);if(index<0)throw new ArgumentException("Unknown planned phase: "+name);Phase(index+1);}}
        // Moves forward to a phase when this operation planned it; otherwise (other plans, no plan) does nothing.
        public void AdvanceIfPlanned(string name){lock(gate){if(phasePlan==null)return;int index=Array.IndexOf(phasePlan,name);if(index<0||index+1<overallPhase)return;Phase(index+1);}}
        public void Phase(int number){lock(gate){if(phasePlan==null||number<overallPhase||number>phasePlan.Length)throw new ArgumentOutOfRangeException("number");overallPhase=number;}}
        public Action<string> PhaseLog;
        string currentFile = "";
        long filesCompleted;
        public void FileCompleted(string name) { lock(gate) { filesCompleted++;currentFile=name; } }
        long completed;
        long total = -1;
        int workDivisor=1;string unitLabel="bytes";
        int cancelRequested;
        int cancellationDeferred;
        public bool CancellationRequested { get { return Interlocked.CompareExchange(ref cancelRequested, 0, 0) != 0; } }
        public void RequestCancel() { Interlocked.Exchange(ref cancelRequested, 1); }
        public void CheckCancellation()
        {
            if (CancellationRequested && Interlocked.CompareExchange(ref cancellationDeferred,0,0) == 0) throw new OperationCanceledException("Cancelled by the operator. Completed files have been retained.");
        }
        public IDisposable FinishCurrentFile()
        {
            CheckCancellation(); Interlocked.Increment(ref cancellationDeferred); return new Deferral(this);
        }
        sealed class Deferral : IDisposable
        {
            ProgressTracker owner;
            public Deferral(ProgressTracker owner) { this.owner = owner; }
            public void Dispose() { if (owner != null) { Interlocked.Decrement(ref owner.cancellationDeferred); owner = null; } }
        }
        public void Stage(string name, long units = -1,int displayDivisor=1,string unitsLabel="bytes")
        {
            if(displayDivisor<1)throw new ArgumentOutOfRangeException("displayDivisor");
            CheckCancellation();
            lock (gate) { if(PhaseLog!=null && phaseNumber>0)PhaseLog((phasePlan==null?"Phase "+phaseNumber:"Phase "+stageOverallPhase+" of "+phasePlan.Length+" substep")+" completed: "+stage+" · "+ProgressStatus.Duration(stageElapsed.Elapsed));phaseNumber++;stageOverallPhase=overallPhase;stage = name; total = units;workDivisor=displayDivisor;unitLabel=unitsLabel; completed = 0; stageElapsed.Restart(); }
        }
        public void Add(long units)
        {
            CheckCancellation();
            if (units < 0) throw new ArgumentOutOfRangeException("units");
            lock (gate) { completed = total < 0 ? completed + units : completed + Math.Min(units, total - completed); }
        }
        public ProgressStatus Snapshot()
        {
            lock (gate) return new ProgressStatus { Stage = stage, Completed = completed, Total = total,WorkDivisor=workDivisor,UnitLabel=unitLabel, Elapsed = elapsed.Elapsed, StageElapsed = stageElapsed.Elapsed,FilesCompleted=filesCompleted,CurrentFile=currentFile,PhaseNumber=phaseNumber,OverallPhase=overallPhase,PhaseTotal=phasePlan==null?0:phasePlan.Length,PhaseName=phasePlan==null?null:phasePlan[overallPhase-1] };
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
