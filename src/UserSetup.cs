using System;
using System.IO;
using System.Linq;
using System.Collections.Generic;
using System.Text.RegularExpressions;
using Microsoft.Win32;
namespace ProfileWizard {
 // What the user had set up on the old PC that the next-steps page names: mapped network drives and the default
 // printer. Both are read from the profile's own registry file, so backups made by older versions have them too.
 internal sealed class UserSetup {
  internal readonly List<KeyValuePair<string,string>> Drives=new List<KeyValuePair<string,string>>();   // "H:" → \\server\share
  internal string DefaultPrinter;
  // Windows' own document writers: no point telling the user to choose these again.
  static readonly Regex BuiltIn=new Regex(@"\A(Microsoft (Print to PDF|XPS Document Writer)|Fax|(Send To )?OneNote.*)\z",RegexOptions.IgnoreCase);

  // user: the top of the user's registry (HKEY_CURRENT_USER when they are signed in).
  internal static UserSetup From(RegistryKey user){
   var result=new UserSetup();
   using(var network=user.OpenSubKey("Network"))if(network!=null)foreach(string letter in network.GetSubKeyNames().OrderBy(n=>n,StringComparer.OrdinalIgnoreCase)){
    if(!Regex.IsMatch(letter,@"\A[A-Za-z]\z"))continue;
    using(var drive=network.OpenSubKey(letter)){string path=drive==null?null:drive.GetValue("RemotePath") as string;if(!String.IsNullOrWhiteSpace(path))result.Drives.Add(new KeyValuePair<string,string>(letter.ToUpperInvariant()+":",path.Trim()));}
   }
   // "HP LaserJet M404,winspool,Ne01:"
   using(var windows=user.OpenSubKey(@"Software\Microsoft\Windows NT\CurrentVersion\Windows")){
    string device=windows==null?null:windows.GetValue("Device") as string;
    if(!String.IsNullOrWhiteSpace(device)){var parts=device.Split(',');string name=(parts.Length>2?String.Join(",",parts.Take(parts.Length-2)):parts[0]).Trim();if(name.Length>0&&!BuiltIn.IsMatch(name))result.DefaultPrinter=name;}
   }
   return result;
  }
  // The first folder that has a NTUSER.DAT is used. Null when it can't be read; the page then leaves these lines out.
  internal static UserSetup Read(string account,IEnumerable<string> folders,Action<string> log){
   try{
    string file=folders.Select(f=>Path.Combine(f,"NTUSER.DAT")).FirstOrDefault(f=>File.Exists(Migration.Fs(f)));if(file==null)return null;
    UserSetup result=null;ProfileRetarget.ReadCopy(file,key=>result=From(key));
    log("NEXT STEPS: "+account+": "+result.Drives.Count+" mapped network drive(s) and "+(result.DefaultPrinter==null?"no":"a")+" default printer found in the old settings.");
    return result;
   }catch(Exception ex){log("NEXT STEPS: "+account+": mapped drives and the default printer could not be read ("+ex.Message+"); the page leaves them out.");return null;}
  }
 }
}
