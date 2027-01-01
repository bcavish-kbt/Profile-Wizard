using System;
using System.IO;
using System.Linq;
using System.Text;
using System.Collections.Generic;
using System.Web.Script.Serialization;
namespace ProfileWizard {
 // Apps and Windows features a restore could not install, kept for this Windows account so they can be tried again
 // later (Restore > Recovery > Retry failed apps), also after a restart. Names only; nothing else about the restore.
 public sealed class RetryList {
  public List<string> Apps=new List<string>(),Capabilities=new List<string>(),Features=new List<string>();
  internal static string PathOverride;   // tests
  internal static string PathName{get{return PathOverride??Path.Combine(Environment.GetFolderPath(Environment.SpecialFolder.LocalApplicationData),"Profile Wizard","failed-apps.json");}}
  internal int Count{get{return Apps.Count+Capabilities.Count+Features.Count;}}
  internal string Summary{get{return Count+(Count==1?" app or Windows feature was":" apps or Windows features were")+" not installed. To try again: Recovery \u25BE > Retry failed apps.";}}

  // Every entry is checked again on reading: only WinGet package IDs and the Windows features a backup may carry.
  internal static RetryList Load(){
   var result=new RetryList();RetryList saved=null;
   try{if(File.Exists(PathName))saved=new JavaScriptSerializer().Deserialize<RetryList>(File.ReadAllText(PathName));}catch(Exception){}
   if(saved==null)return result;
   foreach(string id in saved.Apps??new List<string>())try{ApplicationTransfer.ValidatePackage(new ReinstallPackage{Id=id,Source="winget"});if(!DesktopInstallPlan.SystemTool(id))result.Apps.Add(id);}catch(Exception){}
   foreach(string name in saved.Capabilities??new List<string>())if(name!=null&&MachineItems.WantedCapability(name)&&System.Text.RegularExpressions.Regex.IsMatch(name,@"\A[A-Za-z0-9._~-]+\z"))result.Capabilities.Add(name);
   foreach(string name in saved.Features??new List<string>())if(MachineItems.FeatureList.Contains(name,StringComparer.OrdinalIgnoreCase))result.Features.Add(name);
   result.Apps=Once(result.Apps);result.Capabilities=Once(result.Capabilities);result.Features=Once(result.Features);return result;
  }
  static List<string> Once(IEnumerable<string> names){return names.Distinct(StringComparer.OrdinalIgnoreCase).ToList();}
  internal void Save(){
   if(Count==0){if(File.Exists(PathName))File.Delete(PathName);return;}
   Directory.CreateDirectory(Path.GetDirectoryName(PathName));File.WriteAllText(PathName,new JavaScriptSerializer().Serialize(this),new UTF8Encoding(false));
  }
  // After a run: what was installed leaves the list, what wasn't joins it. Never fails the restore. Returns what is left.
  internal static RetryList Update(BackgroundInstalls installs,Action<string> log){
   var list=Load();
   try{
    var open=installs.Unfinished();Func<List<string>,List<string>,List<string>> merge=(kept,added)=>Once(kept.Where(name=>!installs.Succeeded(name)).Concat(added));
    list.Apps=merge(list.Apps,open.Apps);list.Capabilities=merge(list.Capabilities,open.Capabilities);list.Features=merge(list.Features,open.Features);list.Save();
    if(list.Count>0)log("DESKTOP APP: "+list.Count+" app(s) or Windows feature(s) still to install. Try them again with Restore > Recovery > Retry failed apps.");
   }catch(Exception ex){log("WARNING: DESKTOP APP: the list for Retry failed apps could not be saved: "+ex.Message);}
   return list;
  }
  internal List<ReinstallPackage> Packages(){return Apps.Select(id=>new ReinstallPackage{Id=id,Source="winget"}).ToList();}
  internal MachineSettings Machine(){return new MachineSettings{Capabilities=Capabilities.ToList(),Features=Features.ToList()};}
  internal string ReviewText(){
   var text=new StringBuilder();
   Action<string,IEnumerable<string>> section=(heading,names)=>{var list=names.OrderBy(n=>n,StringComparer.OrdinalIgnoreCase).ToList();if(list.Count==0)return;if(text.Length>0)text.Append("\n\n");text.Append("## "+heading+" ("+list.Count+")");foreach(string name in list)text.Append("\n- "+name);};
   section("Apps to try again",Apps);section("Windows features to try again",Capabilities.Concat(Features).Select(f=>f.Split(new[]{"~~"},StringSplitOptions.None)[0]));
   text.Append("\n\n## Good to know\n- This PC needs internet access.\n- Apps already on this PC are left as they are.\n- Programs copied from the old PC are not listed here. Install those from their own setup.");
   return text.ToString();
  }
 }
}
