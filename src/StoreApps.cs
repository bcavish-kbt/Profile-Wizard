using System;
using System.IO;
using System.Linq;
using System.Net;
using System.Text;
using System.Diagnostics;
using System.Collections.Generic;
using System.Text.RegularExpressions;
namespace ProfileWizard {
 internal sealed class StoreApp {public string Family,Name;public bool OnThisPc,Provisioned;}
 // Microsoft Store apps install per user from the Store and cannot be carried as files, but every
 // Store app a user has run keeps a data folder named after its package family in
 // AppData\Local\Packages. That folder travels with the profile, so the list is read from the backup
 // itself (older backups included), checked against this PC, and the ones still missing are written
 // to the user's desktop with a Microsoft Store link each.
 internal static class StoreApps {
  internal const string PackagesFolder=@"AppData\Local\Packages";
  internal const string DesktopFileName="Store apps to reinstall.html";
  static readonly Regex FamilyPattern=new Regex(@"\A(?<name>[A-Za-z0-9][A-Za-z0-9.\-]{1,49})_(?<publisher>[a-z0-9]{13})\z",RegexOptions.IgnoreCase);
  static readonly Regex GuidName=new Regex(@"\A[0-9a-f]{8}-[0-9a-f]{4}-",RegexOptions.IgnoreCase);
  // Parts of Windows and shared frameworks: never reinstalled by the user.
  static readonly string[] SystemPrefixes={"Microsoft.Windows.","MicrosoftWindows.","Windows.","Microsoft.UI.Xaml","Microsoft.VCLibs","Microsoft.NET.","Microsoft.WindowsAppRuntime","Microsoft.Services.Store.Engagement","Microsoft.Advertising.","Microsoft.AAD.BrokerPlugin","Microsoft.AccountsControl","Microsoft.LockApp","Microsoft.ECApp","Microsoft.CredDialogHost","Microsoft.Win32WebViewHost","Microsoft.XboxGameCallableUI","Microsoft.BioEnrollment","Microsoft.AsyncTextService","Microsoft.MicrosoftEdge","Microsoft.Edge","Microsoft.WebView2","Microsoft.Office.ActionsServer","Microsoft.WidgetsPlatformRuntime","MicrosoftCorporationII.WindowsSubsystemFor","NcsiUwpApp","InputApp","Microsoft.SecHealthUI","Microsoft.StorePurchaseApp","Microsoft.WindowsStore","Microsoft.DesktopAppInstaller","Microsoft.ApplicationCompatibilityEnhancements","Microsoft.OneDriveSync","MicrosoftCorporationII.MicrosoftFamily","Microsoft.StartExperiencesApp","Microsoft.Copilot","MicrosoftWindows.Client"};
  internal static bool IsSystem(string name){return GuidName.IsMatch(name)||SystemPrefixes.Any(p=>name.StartsWith(p,StringComparison.OrdinalIgnoreCase));}
  // Package family folder names (Name_PublisherId) → user Store apps, without Windows parts.
  internal static List<StoreApp> FromNames(IEnumerable<string> folders){
   var result=new Dictionary<string,StoreApp>(StringComparer.OrdinalIgnoreCase);
   foreach(string folder in folders??new string[0]){
    var match=FamilyPattern.Match(folder??"");if(!match.Success)continue;string name=match.Groups["name"].Value;
    if(IsSystem(name)||result.ContainsKey(folder))continue;result.Add(folder,new StoreApp {Family=folder,Name=name});
   }
   return result.Values.OrderBy(a=>Friendly(a),StringComparer.OrdinalIgnoreCase).ToList();
  }
  // Profile-relative file paths from a backup manifest → package family folder names.
  internal static IEnumerable<string> FamiliesFromPaths(IEnumerable<string> relativeFiles){
   string prefix=PackagesFolder+"\\";
   foreach(string path in relativeFiles??new string[0]){
    if(path==null)continue;string value=path.TrimStart('\\');
    if(!value.StartsWith(prefix,StringComparison.OrdinalIgnoreCase))continue;
    string rest=value.Substring(prefix.Length);int slash=rest.IndexOf('\\');if(slash>0)yield return rest.Substring(0,slash);
   }
  }
  internal static IEnumerable<string> FamiliesOnDisk(string profile){
   try{string folder=Path.Combine(profile,PackagesFolder);if(Directory.Exists(Migration.Fs(folder)))return Directory.GetDirectories(Migration.Fs(folder)).Select(Path.GetFileName).ToList();}
   catch(IOException){}catch(UnauthorizedAccessException){}
   return new string[0];
  }
  // "SpotifyAB.SpotifyMusic" → "Spotify Music"; the package name stays in the list beside it.
  internal static string Friendly(StoreApp app){
   string name=app.Name;int dot=name.IndexOf('.');if(dot>0&&dot<name.Length-1)name=name.Substring(dot+1);
   name=name.Replace('.',' ');name=Regex.Replace(name,@"(?<=[a-z])(?=[A-Z])"," ");
   return name.Trim();
  }
  internal static string StoreLink(StoreApp app){return "ms-windows-store://pdp/?PFN="+Uri.EscapeDataString(app.Family);}
  // Lines "I <family>" (installed for some account) and "P <family>" (provisioned for every new account).
  internal static string Query(){
   // PackageManager is Windows' own app-deployment class. Listing every account's apps needs administrator rights.
   var type=Type.GetType("Windows.Management.Deployment.PackageManager, Windows.Management.Deployment, ContentType=WindowsRuntime",true);
   var listing=System.Threading.Tasks.Task.Run(()=>{object manager=Activator.CreateInstance(type);return Lines("I ",List(manager,"FindPackages"))+Lines("P ",List(manager,"FindProvisionedPackages"));});
   try{if(!listing.Wait(90000))throw new IOException("the app list did not answer within 90 seconds");}catch(AggregateException ex){throw new IOException(ex.GetBaseException().Message.Trim(),ex);}
   return listing.Result;
  }
  static string Lines(string mark,IEnumerable<string> families){return String.Concat(families.Distinct(StringComparer.OrdinalIgnoreCase).Select(f=>mark+f+"\r\n"));}
  internal static List<string> List(object manager,string method,params object[] arguments){
   var families=new List<string>();var call=manager.GetType().GetMethod(method,arguments.Select(a=>a.GetType()).ToArray());
   if(call==null)throw new IOException("this version of Windows has no "+method);
   foreach(object package in (System.Collections.IEnumerable)call.Invoke(manager,arguments)){object id=package.GetType().GetProperty("Id").GetValue(package,null);families.Add((string)id.GetType().GetProperty("FamilyName").GetValue(id,null));}
   return families;
  }
  internal static bool Mark(List<StoreApp> apps,string query){
   if(String.IsNullOrWhiteSpace(query))return false;
   var installed=new HashSet<string>(StringComparer.OrdinalIgnoreCase);var provisioned=new HashSet<string>(StringComparer.OrdinalIgnoreCase);
   foreach(string raw in query.Split(new[]{'\r','\n'},StringSplitOptions.RemoveEmptyEntries)){string line=raw.Trim();if(line.Length<3)continue;if(line.StartsWith("I ",StringComparison.Ordinal))installed.Add(line.Substring(2).Trim());else if(line.StartsWith("P ",StringComparison.Ordinal))provisioned.Add(line.Substring(2).Trim());}
   if(installed.Count==0&&provisioned.Count==0)return false;
   foreach(var app in apps){app.Provisioned=provisioned.Contains(app.Family);app.OnThisPc=installed.Contains(app.Family);}
   return true;
  }
  internal static string Html(string account,IList<StoreApp> missing,IList<StoreApp> present){
   var html=new StringBuilder("<!DOCTYPE html><html><head><meta charset=\"utf-8\"><title>Store apps to reinstall</title><style>body{font-family:Segoe UI,sans-serif;margin:32px;max-width:760px;color:#1b1b1b}li{margin:6px 0}a{color:#0067c0}small{color:#666}</style></head><body>");
   html.Append("<h1>Microsoft Store apps to reinstall</h1><p>Store apps can't be copied from the old PC. Click each one to open it in the Microsoft Store, then choose <b>Get</b> or <b>Install</b>. Your settings for an app come back when the app is installed if the app keeps them on this PC.</p><ol>");
   foreach(var app in missing)html.Append("<li><a href=\""+WebUtility.HtmlEncode(StoreLink(app))+"\">"+WebUtility.HtmlEncode(Friendly(app))+"</a> <small>"+WebUtility.HtmlEncode(app.Name)+"</small></li>");
   html.Append("</ol><p><small>If an app no longer opens in the Store, it was removed from the Store or from the old PC, and can be ignored.</small></p>");
   if(present.Count>0){html.Append("<h2>Already on this PC</h2><ul>");foreach(var app in present)html.Append("<li>"+WebUtility.HtmlEncode(Friendly(app))+" <small>"+WebUtility.HtmlEncode(app.Provisioned?"installs itself at first sign-in":"installed")+"</small></li>");html.Append("</ul>");}
   html.Append("<p><small>Written by Profile Wizard for "+WebUtility.HtmlEncode(account)+" on "+DateTime.Now.ToString("yyyy-MM-dd HH:mm")+". Delete this file when you're done.</small></p></body></html>");
   return html.ToString();
  }
  internal static string Names(IEnumerable<StoreApp> apps,int max){var list=apps.ToList();string text=String.Join(", ",list.Take(max).Select(Friendly));if(list.Count>max)text+=", +"+(list.Count-max)+" more";return text;}
  // Before the restore: what the backup shows the old PC had.
  internal static void LogPlan(string account,IEnumerable<string> relativeFiles,Action<string> log){
   var apps=FromNames(FamiliesFromPaths(relativeFiles));
   if(apps.Count==0)return;
   log("STORE APPS: "+account+": the old profile used "+apps.Count+" Microsoft Store app(s). Store apps can't be copied as files; after the restore they are checked against this PC and the ones to reinstall are saved on the user's desktop with Store links: "+Names(apps,40)+".");
  }
  // After the restore. Never fails the restore: the result is a report for the operator and the user.
  internal static string Run(string account,string profile,IEnumerable<string> manifestFiles,Action<string> log,Func<string> query=null,bool newAccount=false){
   try{
    var apps=FromNames(FamiliesFromPaths(manifestFiles).Concat(FamiliesOnDisk(profile)));
    if(apps.Count==0){log("STORE APPS: "+account+": no Microsoft Store apps found in the restored profile.");return null;}
    bool known;try{known=Mark(apps,query!=null?query():Query());}catch(Exception ex){known=false;log("WARNING: STORE APPS: "+account+": this PC's installed Store apps could not be listed ("+ex.Message+"); every app is listed as to reinstall.");}
    // Windows sets up provisioned apps for every account. An app another account installed isn't set up for a new
    // account, so it goes on the list too: one click in the Store adds it.
    var present=apps.Where(a=>a.Provisioned||(a.OnThisPc&&!newAccount)).ToList();var missing=apps.Except(present).ToList();
    var text=new StringBuilder("Microsoft Store apps for "+account+": "+apps.Count+" in the old profile; "+present.Count+" already on this PC"+(known?"":" (not checked)")+"; "+missing.Count+" to reinstall from the Microsoft Store.");
    foreach(var app in missing)text.Append(Environment.NewLine+"  Reinstall: "+Friendly(app)+" ("+app.Name+")");
    if(missing.Count==0){log("STORE APPS: "+account+": all "+apps.Count+" Store app(s) from the old profile are already on this PC or install themselves at first sign-in.");return text.ToString();}
    log("WARNING: STORE APPS: "+account+": "+missing.Count+" of "+apps.Count+" Store app(s) need reinstalling from the Microsoft Store: "+Names(missing,60)+".");
    string html=Html(account,missing,present);int saved=0;string last=null;
    foreach(string desktop in DesktopFolders(profile)){
     try{string file=Path.Combine(desktop,DesktopFileName);File.WriteAllText(Migration.Fs(file),html,new UTF8Encoding(false));saved++;last=file;}
     catch(IOException){}catch(UnauthorizedAccessException){}
    }
    if(saved>0){log("STORE APPS: "+account+": the list with a Microsoft Store link for each app is on the user's desktop as \""+DesktopFileName+"\": "+last);text.Append(Environment.NewLine+"The list with Store links is on the user's desktop: "+DesktopFileName);}
    else log("WARNING: STORE APPS: "+account+": the reinstall list could not be saved on the user's desktop; it is in this log.");
    return text.ToString();
   }catch(Exception ex){log("WARNING: STORE APPS: "+account+": the check could not run: "+ex.Message);return null;}
  }
  // The profile's own Desktop, plus OneDrive desktops that exist (Known Folder Move).
  internal static List<string> DesktopFolders(string profile){
   return ShortcutCheck.Folders(profile).Where(f=>f.EndsWith("\\Desktop",StringComparison.OrdinalIgnoreCase)).Where(f=>{try{return Directory.Exists(Migration.Fs(f))&&(File.GetAttributes(Migration.Fs(f))&FileAttributes.ReparsePoint)==0;}catch(Exception){return false;}}).ToList();
  }
 }
}
