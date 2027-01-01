using System;
using System.Collections;
using System.Collections.Generic;
using System.IO;
using System.Linq;
using System.Net;
using System.Text;
using System.Text.RegularExpressions;
using System.Web.Script.Serialization;
namespace ProfileWizard {
 // Settings > Updates > Check for updates. Runs only when the button is clicked. It asks GitHub for the newest version
 // number and sends nothing about this PC or its users. It never downloads or installs anything: the button it offers
 // opens the download page in the browser.
 internal static class UpdateCheck {
  internal const string Page="https://github.com/bcavish-kbt/Profile-Wizard/releases";
  const string Address="https://api.github.com/repos/bcavish-kbt/Profile-Wizard/releases/latest";
  internal sealed class Result {internal string Text,Url;internal bool Newer;}
  internal static Func<string> Fetch=Download;   // tests replace it
  internal static Version Current{get{return Short(typeof(UpdateCheck).Assembly.GetName().Version);}}
  static Version Short(Version v){return new Version(v.Major,v.Minor,Math.Max(0,v.Build));}
  internal static string Name(Version v){return v.Build>0?v.ToString(3):v.ToString(2);}

  static string Download(){
   // .NET Framework may still default to older TLS versions, which GitHub refuses.
   ServicePointManager.SecurityProtocol|=SecurityProtocolType.Tls12;
   var request=(HttpWebRequest)WebRequest.Create(Address);request.UserAgent="ProfileWizard";request.Accept="application/vnd.github+json";request.Timeout=15000;request.ReadWriteTimeout=15000;
   using(var response=request.GetResponse())using(var reader=new StreamReader(response.GetResponseStream(),Encoding.UTF8)){
    var text=new StringBuilder();var buffer=new char[8192];int read;
    while((read=reader.Read(buffer,0,buffer.Length))>0){text.Append(buffer,0,read);if(text.Length>2000000)throw new IOException("GitHub's answer was too long.");}
    return text.ToString();
   }
  }
  // Only this project's own release pages are ever opened.
  internal static bool Safe(string url){return url!=null&&Regex.IsMatch(url,@"\Ahttps://github\.com/bcavish-kbt/Profile-Wizard/releases(/[A-Za-z0-9._/-]*)?\z");}
  internal static Result Check(Version current){
   try{return Read(Fetch(),current);}
   catch(Exception ex){return new Result{Url=Page,Text="GitHub could not be reached: "+ex.Message+" Check the internet connection, or open the download page."};}
  }
  internal static Result Read(string json,Version current){
   var release=new JavaScriptSerializer{MaxJsonLength=2000000}.DeserializeObject(json) as Dictionary<string,object>;object value;
   string tag=release!=null&&release.TryGetValue("tag_name",out value)?value as string:null;Version latest;
   if(tag==null||!Regex.IsMatch(tag,@"\Av?\d+\.\d+(\.\d+)?\z",RegexOptions.IgnoreCase)||!Version.TryParse(tag.TrimStart('v','V'),out latest))throw new IOException("GitHub's answer had no version number.");
   latest=Short(latest);current=Short(current);
   if(latest<=current)return new Result{Text="You have the newest version, "+Name(current)+"."};
   // A release whose download was taken down is not an update.
   var assets=release.TryGetValue("assets",out value)?value as IEnumerable:null;
   bool download=assets!=null&&assets.OfType<Dictionary<string,object>>().Any(a=>{object name;return a.TryGetValue("name",out name)&&(name as string??"").EndsWith(".zip",StringComparison.OrdinalIgnoreCase);});
   if(!download)return new Result{Text="You have version "+Name(current)+". Version "+Name(latest)+" is listed on GitHub, but it has no download at the moment."};
   string url=release.TryGetValue("html_url",out value)?value as string:null;
   return new Result{Newer=true,Url=Safe(url)?url:Page,Text="Version "+Name(latest)+" is available. You have version "+Name(current)+"."};
  }
 }
}
