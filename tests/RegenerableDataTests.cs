using System;using System.IO;using System.Linq;using System.Collections.Generic;using ProfileWizard;
// Generated fixtures only. Full-profile capture may skip well-known regenerable cache folders;
// everything else (settings, cookies, bookmarks, documents) must still be captured, skipped
// folders must be recorded, survive the manifest round trip, and be recreated empty on restore.
static class RegenerableDataTests {
 static void Check(bool ok,string name){if(!ok)throw new Exception(name);Console.WriteLine("PASS "+name);}
 static void Main(){
  // 1. Exact folder matching only.
  foreach(var yes in new[]{@"AppData\Local\Temp",@"appdata\local\temp",@"AppData\Local\Google\Chrome\User Data\Default\Cache",@"AppData\Local\Google\Chrome\User Data\Profile 2\Code Cache",@"AppData\Local\Microsoft\Edge\User Data\Default\Service Worker\CacheStorage",@"AppData\Local\Mozilla\Firefox\Profiles\abcd.default-release\cache2",@"AppData\Roaming\Microsoft\Teams\Cache",@"AppData\Local\npm-cache",@"AppData\Local\Microsoft\Windows\INetCache"})
   Check(RegenerableData.IsRegenerable(yes),"regenerable: "+yes);
  foreach(var no in new[]{"",@"AppData",@"AppData\Local",@"AppData\Local\Temp\inner",@"Documents\Temp",@"AppData\Local\Google\Chrome\User Data\Default",@"AppData\Local\Google\Chrome\User Data\Default\Cookies",@"AppData\Local\Google\Chrome\User Data\Default\Local Storage",@"AppData\Local\Google\Chrome\User Data\Default\Extensions",@"AppData\Roaming\Mozilla\Firefox\Profiles\abcd.default-release",@"AppData\Local\Microsoft\Outlook",@"AppData\Roaming\Microsoft\Teams",@"AppData\Local\Microsoft\OneDrive",@"Desktop",@"AppData\Local\Google\Chrome\User Data\\Cache"})
   Check(!RegenerableData.IsRegenerable(no),"kept: "+(no==""?"<empty>":no));

  // 2. Capture walk on a generated profile.
  string root=Path.GetFullPath(Path.Combine("artifacts","regenerable-"+Guid.NewGuid().ToString("N"))),profile=Path.Combine(root,"profile");
  var keep=new[]{@"NTUSER.DAT",@"Documents\report.docx",@"Documents\Temp\notes.txt",@"AppData\Local\Google\Chrome\User Data\Default\Bookmarks",@"AppData\Local\Google\Chrome\User Data\Default\Cookies",@"AppData\Local\Google\Chrome\User Data\Default\Extensions\ext\manifest.json",@"AppData\Roaming\Microsoft\Teams\settings.json",@"AppData\Local\Microsoft\Outlook\archive.pst"};
  var skip=new[]{@"AppData\Local\Microsoft\Outlook\mail.ost",@"AppData\Local\Temp\a.tmp",@"AppData\Local\Temp\deep\b.tmp",@"AppData\Local\Google\Chrome\User Data\Default\Cache\Cache_Data\f_000001",@"AppData\Local\Google\Chrome\User Data\Default\Code Cache\js\x",@"AppData\Roaming\Microsoft\Teams\Cache\data_0",@"AppData\Local\npm-cache\_cacache\index"};
  foreach(var rel in keep.Concat(skip)){string p=Path.Combine(profile,rel);Directory.CreateDirectory(Path.GetDirectoryName(p));File.WriteAllText(p,rel);}
  string prefix=Migration.Fs(profile).TrimEnd('\\')+"\\";Func<IEnumerable<string>,List<string>> rels=files=>files.Select(f=>f.Substring(prefix.Length)).ToList();
  RegenerableData.Enabled=false;var all=rels(Migration.CaptureFiles(profile,null,s=>{}));
  Check(all.Count==keep.Length+skip.Length,"disabled: every file is captured");
  RegenerableData.Enabled=true;var skipped=new List<string>();var some=rels(Migration.CaptureFiles(profile,null,s=>{},null,null,skipped.Add));
  Check(keep.All(k=>some.Contains(k,StringComparer.OrdinalIgnoreCase))&&some.Count==keep.Length,"enabled: settings, cookies, bookmarks, extensions, mail and documents are captured");
  Check(!some.Any(s=>skip.Contains(s,StringComparer.OrdinalIgnoreCase)),"enabled: temp and cache files are not captured");
  Check(skipped.Count==5&&skipped.Distinct(StringComparer.OrdinalIgnoreCase).Count()==5&&skipped.Contains(@"AppData\Local\Temp",StringComparer.OrdinalIgnoreCase)&&skipped.Contains(@"AppData\Local\Google\Chrome\User Data\Default\Cache",StringComparer.OrdinalIgnoreCase),"enabled: each skipped folder is recorded once at its top");
  var selected=rels(Migration.CaptureFiles(profile,new List<string>{@"AppData"},s=>{},null,null,skipped.Add));
  Check(selected.Count==all.Count(a=>a.StartsWith("AppData",StringComparison.OrdinalIgnoreCase)),"selected-folder capture is unchanged by the option");
  RegenerableData.Enabled=false;

  // 3. Manifest round trip, validation, and older manifests.
  string sid="S-1-5-21-5-5-5-1001",work=Path.Combine(root,"work");Directory.CreateDirectory(work);
  var package=new Package{Version=2,Id="regen",Computer="TEST",Complete=true,Profiles=new List<ProfileRecord>{new ProfileRecord{Profile=new Profile{Sid=sid,Account="TEST\\u",Path=profile},Files=new List<Entry>(),SkippedRegenerable=new List<string>{@"AppData\Local\Temp",@"AppData\Local\npm-cache"}}},Issues=new List<string>(),Warnings=new List<string>(),Exclusions=new List<string>()};
  Migration.Save(work,package);var read=Migration.Read(work);
  Check(read.Profiles[0].SkippedRegenerable.SequenceEqual(package.Profiles[0].SkippedRegenerable)&&read.Version==2&&!read.FoldersOnly,"skipped folders survive the manifest and the backup stays a full (version 2) package");
  package.Profiles[0].SkippedRegenerable=new List<string>{@"..\escape"};Migration.Save(work,package);bool rejected=false;try{Migration.Read(work);}catch(IOException){rejected=true;}Check(rejected,"a traversing skipped-folder record is rejected");
  package.Profiles[0].SkippedRegenerable=null;Migration.Save(work,package);Check(Migration.Read(work).Profiles[0].SkippedRegenerable==null,"manifests without the field still load");

  // 4. Restore recreates the folders empty (and leaves existing content alone).
  string restored=Path.Combine(root,"restored");Directory.CreateDirectory(Path.Combine(restored,@"AppData\Local\npm-cache"));File.WriteAllText(Path.Combine(restored,@"AppData\Local\npm-cache\keep.txt"),"x");
  var log=new List<string>();Migration.RecreateSkippedFolders(restored,new ProfileRecord{SkippedRegenerable=new List<string>{@"AppData\Local\Temp",@"AppData\Local\Google\Chrome\User Data\Default\Cache",@"AppData\Local\npm-cache"}},log.Add);
  Check(Directory.Exists(Path.Combine(restored,@"AppData\Local\Temp"))&&Directory.GetFileSystemEntries(Path.Combine(restored,@"AppData\Local\Temp")).Length==0,"restore recreates %TEMP% empty");
  Check(Directory.Exists(Path.Combine(restored,@"AppData\Local\Google\Chrome\User Data\Default\Cache")),"restore recreates nested cache folders");
  Check(File.Exists(Path.Combine(restored,@"AppData\Local\npm-cache\keep.txt"))&&log.Any(m=>m.Contains("2 of 3")),"existing folders are left unchanged and the log reports what was created");
  try{Directory.Delete(root,true);}catch{}
  Console.WriteLine("Generated fixtures only; no real profile was touched.");
 }
}
