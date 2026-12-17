using System;
using System.IO;
using System.Linq;
using System.Text;
using System.Security.Cryptography;
using System.Security.AccessControl;
using System.Security.Principal;
using System.Text.RegularExpressions;
namespace ProfileWizard {
 // Metadata only. Cache hits never authorize profile writes: streamed payloads and
 // the archive's own manifest must still match before a verified lease is returned.
 internal static class ArchiveContentsCache {
  internal static string RootOverride;
  const int Maximum=256*1024*1024;static readonly byte[] Magic=Encoding.ASCII.GetBytes("PWMC0001");
  static string Root {get{return RootOverride??Path.Combine(Environment.GetFolderPath(Environment.SpecialFolder.LocalApplicationData),"Profile Wizard","contents-cache");}}
  internal static string EntryPath(string archive){using(var sha=SHA256.Create()){string name=BitConverter.ToString(sha.ComputeHash(Encoding.UTF8.GetBytes(Path.GetFullPath(archive).ToUpperInvariant()))).Replace("-","").ToLowerInvariant();return Migration.Inside(Root,name+".pwcontents");}}
  internal static byte[] Read(string archive,Action<string> log=null){try{if(PackageSecurity.IsEncrypted(archive))return null;
   string path=EntryPath(archive);if(!File.Exists(path))return null;Migration.EnsureNoLinks(Root,path);var source=new FileInfo(Migration.Fs(archive));
   using(var file=new FileStream(path,FileMode.Open,FileAccess.Read,FileShare.Read))using(var reader=new BinaryReader(file)){
    if(file.Length<60||file.Length>Maximum+60L||!reader.ReadBytes(8).SequenceEqual(Magic)||reader.ReadInt64()!=source.Length||reader.ReadInt64()!=source.LastWriteTimeUtc.Ticks)return null;
    int length=reader.ReadInt32();if(length<0||length>Maximum||file.Length!=length+60L)return null;byte[] expected=reader.ReadBytes(32),manifest=reader.ReadBytes(length);using(var sha=SHA256.Create())if(manifest.Length!=length||!sha.ComputeHash(manifest).SequenceEqual(expected))return null;
    if(log!=null)log("Contents index cache hit: profiles can be listed without decoding this older backup. Payload verification still runs at restore.");return manifest;
   }
  }catch(Exception ex){if(log!=null)log("Contents index cache unavailable; using the archive: "+ex.Message);return null;}}
  internal static bool Store(string archive,byte[] manifest,Action<string> log=null){string temporary=null;try{
   if(manifest==null||manifest.Length>Maximum||PackageSecurity.IsEncrypted(archive))return false;Migration.EnsureNoLinks(Root,Root);var user=WindowsIdentity.GetCurrent().User;var security=new DirectorySecurity();security.SetAccessRuleProtection(true,false);security.AddAccessRule(new FileSystemAccessRule(user,FileSystemRights.FullControl,InheritanceFlags.ContainerInherit|InheritanceFlags.ObjectInherit,PropagationFlags.None,AccessControlType.Allow));Directory.CreateDirectory(Migration.Fs(Root),security);
   var actual=Directory.GetAccessControl(Migration.Fs(Root));if(!actual.AreAccessRulesProtected||actual.GetAccessRules(true,true,typeof(SecurityIdentifier)).Cast<FileSystemAccessRule>().Any(r=>r.AccessControlType==AccessControlType.Allow&&r.IdentityReference.Value!=user.Value&&r.IdentityReference.Value!="S-1-5-18"&&r.IdentityReference.Value!="S-1-5-32-544"))throw new IOException("Contents cache is not private to this technician.");
   string target=EntryPath(archive);Migration.EnsureNoLinks(Root,target);temporary=Migration.Inside(Root,".index-"+Guid.NewGuid().ToString("N")+".tmp");var source=new FileInfo(Migration.Fs(archive));
   using(var output=new FileStream(temporary,FileMode.CreateNew,FileAccess.Write,FileShare.None))using(var writer=new BinaryWriter(output)){writer.Write(Magic);writer.Write(source.Length);writer.Write(source.LastWriteTimeUtc.Ticks);writer.Write(manifest.Length);using(var sha=SHA256.Create())writer.Write(sha.ComputeHash(manifest));writer.Write(manifest);writer.Flush();output.Flush(true);}
   if(File.Exists(target))File.Replace(temporary,target,null);else File.Move(temporary,target);temporary=null;Prune(target);if(log!=null)log("Contents index cache saved for repeat restores. The original archive was not modified.");return true;
  }catch(Exception ex){if(log!=null)log("Contents index cache not retained: "+ex.Message);return false;}finally{if(temporary!=null)try{File.Delete(temporary);}catch{}}}
  static void Prune(string keep){try{var files=Directory.GetFiles(Migration.Fs(Root),"*.pwcontents").Where(p=>Regex.IsMatch(Path.GetFileName(p),@"\A[0-9a-f]{64}\.pwcontents\z")).Select(p=>{Migration.EnsureNoLinks(Root,p);return new FileInfo(p);}).OrderBy(f=>f.LastWriteTimeUtc).ToList();long bytes=files.Sum(f=>f.Length);foreach(var file in files){if(bytes<=512L*1024*1024)break;if(String.Equals(file.FullName,keep,StringComparison.OrdinalIgnoreCase))continue;try{long length=file.Length;File.Delete(file.FullName);bytes-=length;}catch(IOException){}}}catch{}}
 }
}
