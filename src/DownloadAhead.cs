using System;
using System.IO;
using System.Linq;
using System.Threading;
using System.Collections.Generic;
using System.Security.AccessControl;
using System.Security.Principal;
namespace ProfileWizard {
 // Apps whose installer isn't in the backup come from the internet. WinGet downloads and installs them one after the
 // other; this downloads the next few while earlier apps install, so their installs can start at once. WinGet still
 // checks every download against its catalog. Whatever can't be downloaded this way is left to WinGet, as before.
 internal sealed class DownloadAhead {
  internal const int Parallel=3,Ahead=6;
  internal const long MinimumFree=10L*1024*1024*1024;   // the profile is unpacking to the same drive
  internal delegate BundledApp Downloader(string id,string folder,string relative,Func<bool> stopped,out string reason);
  enum State {Waiting,Downloading,Ready,Failed,Done}
  sealed class Item {internal string Id,Relative;internal State State;internal BundledApp App;internal readonly ManualResetEvent Finished=new ManualResetEvent(false);}
  readonly object gate=new object();readonly List<Item> items;readonly HashSet<string> present=new HashSet<string>(StringComparer.OrdinalIgnoreCase);
  readonly Action<string> log;readonly Func<IEnumerable<string>> installed;readonly Func<string,long> free;readonly Thread coordinator;
  Downloader download;volatile bool stop;
  internal readonly string Root=Path.Combine(Path.GetTempPath(),"ProfileWizard-downloads-"+Guid.NewGuid().ToString("N"));

  internal DownloadAhead(IEnumerable<string> ids,Action<string> log,Downloader download=null,Func<IEnumerable<string>> installed=null,Func<string,long> free=null){
   items=ids.Distinct(StringComparer.OrdinalIgnoreCase).Select((id,n)=>new Item{Id=id,Relative=(n+1).ToString("000")}).ToList();
   this.log=log;this.download=download;this.installed=installed??InstalledIds;this.free=free??(path=>new DriveInfo(Path.GetPathRoot(path)).AvailableFreeSpace);
   coordinator=new Thread(Coordinate){IsBackground=true,Name="App downloads"};coordinator.Start();
  }
  // What WinGet already finds on this PC. Those apps are left to the normal install, which skips them.
  IEnumerable<string> InstalledIds(){
   string file=Path.Combine(Path.GetTempPath(),"ProfileWizard-installed-"+Guid.NewGuid().ToString("N")+".json"),output;
   try{
    int code=MachineItems.RunHidden(ApplicationTransfer.Winget(),"export --source winget --output "+Migration.Quote(file)+" --accept-source-agreements --disable-interactivity",2*60000,out output,()=>stop);
    if(code!=0)throw new IOException(MachineItems.WingetReason(unchecked((uint)code)));
    return ApplicationTransfer.ReadWinget(file,new List<string>()).Select(p=>p.Id).ToList();
   }finally{try{File.Delete(file);}catch(IOException){}catch(UnauthorizedAccessException){}}
  }
  void Coordinate(){
   try{
    var found=installed().ToList();
    lock(gate){present.UnionWith(found);foreach(var item in items)if(item.State==State.Waiting&&present.Contains(item.Id))End(item,State.Done);}
    if(stop||!items.Any(i=>i.State==State.Waiting))return;
    if(download==null){string winget=ApplicationTransfer.Winget();download=delegate(string id,string folder,string relative,Func<bool> stopped,out string reason){return MachineItems.Download(winget,id,folder,relative,out reason,stopped);};}
    CreateRoot();
    var others=Enumerable.Range(1,Parallel-1).Select(n=>new Thread(Work){IsBackground=true,Name="App download "+n}).ToList();
    foreach(var thread in others)thread.Start();Work();foreach(var thread in others)thread.Join();
   }catch(Exception ex){GiveUp(ex.Message);}
  }
  // Only administrators and Windows can change a downloaded installer before it runs (plus this account when the app
  // isn't running as administrator, as in tests).
  void CreateRoot(){
   var access=new DirectorySecurity();access.SetAccessRuleProtection(true,false);
   var allowed=new List<SecurityIdentifier>{new SecurityIdentifier(WellKnownSidType.BuiltinAdministratorsSid,null),new SecurityIdentifier(WellKnownSidType.LocalSystemSid,null)};
   using(var identity=WindowsIdentity.GetCurrent())if(!new WindowsPrincipal(identity).IsInRole(WindowsBuiltInRole.Administrator))allowed.Add(identity.User);
   foreach(var who in allowed)
    access.AddAccessRule(new FileSystemAccessRule(who,FileSystemRights.FullControl,InheritanceFlags.ContainerInherit|InheritanceFlags.ObjectInherit,PropagationFlags.None,AccessControlType.Allow));
   Directory.CreateDirectory(Root,access);
  }
  void Work(){
   while(true){
    Item item;
    lock(gate){
     while(true){
      if(stop)return;item=items.FirstOrDefault(i=>i.State==State.Waiting);if(item==null)return;
      // A ready installer counts until it has been installed and deleted, so downloads never pile up on the disk.
      if(items.Count(i=>i.State==State.Downloading||i.State==State.Ready)<Ahead)break;
      Monitor.Wait(gate,1000);
     }
     item.State=State.Downloading;
    }
    BundledApp app=null;string reason=null;
    try{
     if(free(Root)<MinimumFree){lock(gate)End(item,State.Failed);GiveUp("less than 10 GB is free on the Windows drive");return;}
     app=download(item.Id,Path.Combine(Root,item.Relative),item.Relative,()=>stop,out reason);
    }catch(OperationCanceledException){reason="the restore stopped";}catch(Exception ex){reason=ex.Message;}
    lock(gate){item.App=app;End(item,app==null?State.Failed:State.Ready);}
    if(stop)return;
    if(app==null){
     Delete(Path.Combine(Root,item.Relative));
     if(reason==MachineItems.WingetReason(0x8A15000Fu)){GiveUp(reason);return;}
     log("DESKTOP APP: "+item.Id+": not downloaded ahead ("+reason+"); WinGet installs it when its turn comes.");
    }
   }
  }
  void End(Item item,State state){item.State=state;item.Finished.Set();Monitor.PulseAll(gate);}
  void GiveUp(string reason){
   bool any=false;lock(gate)foreach(var item in items)if(item.State==State.Waiting){End(item,State.Failed);any=true;}
   if(any&&!stop)log("DESKTOP APP: apps are not downloaded ahead ("+reason+"); WinGet installs each one when its turn comes.");
  }
  // The app's downloaded installer, or null when WinGet should install it. Waits for a download that is under way; one that
  // hasn't started is handed back at once.
  internal BundledApp Take(string id,Func<bool> stopped){
   Item item;
   lock(gate){item=items.FirstOrDefault(i=>String.Equals(i.Id,id,StringComparison.OrdinalIgnoreCase));if(item==null)return null;if(item.State==State.Waiting){End(item,State.Done);return null;}}
   while(!item.Finished.WaitOne(250))if(stopped())return null;
   lock(gate)return item.State==State.Ready?item.App:null;
  }
  // The app's turn is over: its installer is deleted and the next download may start.
  internal void Release(string id){
   Item item;lock(gate)item=items.FirstOrDefault(i=>String.Equals(i.Id,id,StringComparison.OrdinalIgnoreCase));if(item==null)return;
   if(item.State==State.Ready||item.State==State.Failed)Delete(Path.Combine(Root,item.Relative));
   lock(gate)End(item,State.Done);
  }
  internal bool Present(string id){lock(gate)return present.Contains(id);}
  internal void Installed(string id){lock(gate)present.Add(id);}
  internal void Stop(){stop=true;lock(gate)Monitor.PulseAll(gate);coordinator.Join();Delete(Root);}
  static void Delete(string folder){
   for(int attempt=0;attempt<5;attempt++){
    try{if(Directory.Exists(folder))Directory.Delete(folder,true);return;}catch(IOException){}catch(UnauthorizedAccessException){}
    Thread.Sleep(200);
   }
  }
 }
}
