using System;
using ProfileWizard;
static class PhasePlanTests {
 static int count;static void Check(bool value,string label){if(!value)throw new Exception(label);Console.WriteLine("PASS "+label);count++;}
 static void Main(){
  foreach(bool encrypted in new[]{false,true})foreach(bool delivery in new[]{false,true}){
   var tracker=new ProgressTracker();tracker.PlanBackup(encrypted,delivery);var value=tracker.Snapshot();Check(value.PhaseTotal==4+(encrypted?1:0)+(delivery?1:0)&&value.OverallPhase==1,"backup count includes only selected encryption/delivery phases");
   tracker.AdvancePhase("Back up profiles and printers");tracker.Stage("Scanning user one");tracker.Stage("Scanning user two");Check(tracker.Snapshot().PhaseLabel.StartsWith("Phase 2 of "),"per-profile substeps keep a stable total and phase");
   tracker.AdvancePhase("Verify backup");tracker.Stage("Decoding ZSTD backup");tracker.Stage("Verifying backup contents");Check(tracker.Snapshot().OverallPhase==3,"decode and archive verification share the planned backup verification phase");
   if(encrypted)tracker.AdvancePhase("Encrypt backup");tracker.AdvancePhase("Clean temporary work");if(delivery)tracker.AdvancePhase("Deliver backup");tracker.Stop(true);value=tracker.Snapshot();Check(value.OverallPhase==value.PhaseTotal&&value.Stage=="Finished","successful backup reaches its selected final phase");
  }
  var restore=new ProgressTracker();restore.Plan("Open, decode and unpack backup","Prepare destination accounts","Restore profiles and permissions","Check profile registration","Clean temporary work");restore.Stage("Decoding ZSTD backup");restore.Stage("Verifying and unpacking backup");Check(restore.Snapshot().PhaseLabel.StartsWith("Phase 1 of 5"),"restore preparation has a stable overall phase despite decode/unpack substeps");restore.Phase(2);restore.Phase(3);restore.Stage("Restoring user one");restore.Stage("Applying permissions");restore.Stage("Restoring user two");Check(restore.Snapshot().OverallPhase==3,"multiple profiles and permissions stay in restore phase 3");restore.Phase(4);restore.Phase(5);restore.Stage("Cleaning temporary restore work");Check(restore.Snapshot().Stage.Contains("Cleaning")&&restore.Snapshot().PhaseLabel.StartsWith("Phase 5 of 5"),"cleanup remains a visible final phase");
  var failed=new ProgressTracker();failed.PlanBackup(false,false);failed.Stage("Preflight");failed.Stop(false);Check(failed.Snapshot().OverallPhase==1&&failed.Snapshot().Stage.StartsWith("Stopped"),"failure does not claim remaining phases completed");
  var programs=new ProgressTracker();programs.PlanBackup(false,false,true);Check(programs.Snapshot().PhaseTotal==5,"a backup with installed programs plans them as their own phase");
  programs.Stage("Scanning snapshot files to calculate size");Check(programs.Snapshot().OverallPhase==1,"snapshots and the file scan stay in the first phase");
  programs.AdvanceIfPlanned("Back up installed programs");programs.Stage("Collecting installed programs for the backup");programs.Stage("Storing installed programs and app installers in the backup");Check(programs.Snapshot().PhaseLabel.StartsWith("Phase 2 of 5 · Back up installed programs"),"program collection and storing show as phase 2, installed programs");
  programs.AdvanceIfPlanned("Back up profiles and printers");programs.Stage("Compressing and backing up profiles");programs.Stage("Exporting printers");Check(programs.Snapshot().PhaseLabel.StartsWith("Phase 3 of 5 · Back up profiles and printers"),"profile capture and printer export show as phase 3, profiles and printers");
  programs.AdvanceIfPlanned("Back up installed programs");programs.AdvanceIfPlanned("Not planned");Check(programs.Snapshot().OverallPhase==3,"advancing to an earlier or unplanned phase does nothing");
  var plain=new ProgressTracker();plain.PlanBackup(false,false);plain.AdvanceIfPlanned("Back up installed programs");Check(plain.Snapshot().OverallPhase==1&&plain.Snapshot().PhaseTotal==4,"a backup without programs has no programs phase");
  bool rejected=false;try{restore.Phase(2);}catch(ArgumentOutOfRangeException){rejected=true;}Check(rejected,"phase plan cannot move backwards");
  var ordinary=new ProgressTracker();ordinary.Stage("Read-only check");Check(ordinary.Snapshot().PhaseLabel=="Phase 1","unplanned short operations retain their existing phase display");
  Console.WriteLine(count+" phase checks passed.");
 }
}
