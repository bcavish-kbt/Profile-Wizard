using System;
using System.IO;
using System.IO.Compression;
using System.Linq;
using System.Collections.Generic;
using System.Threading;
using System.Security.AccessControl;
using System.Security.Principal;

namespace ProfileWizard
{
    // Plain ZIP data beside the application; never an executable packer or installer.
    // Files are expanded once per bundle version into a private per-user tool cache.
    static class PortableToolBundle
    {
        internal const string FileName="ProfileWizard.pwtools";
        static readonly Dictionary<string,string> ready=new Dictionary<string,string>(StringComparer.OrdinalIgnoreCase);
        internal static string Resolve(string baseFolder,string relative,string cacheParent=null)
        {
            string group=relative.Replace('/','\\').Split('\\')[0];
            if(group!="engines"&&group!="guportable"&&group!="wiztree"&&group!="revo")throw new IOException("Unknown portable tool group.");
            string loose=Migration.Inside(baseFolder,relative);if(File.Exists(loose))return loose;
            string bundle=Path.Combine(baseFolder,FileName);if(!File.Exists(bundle))return "";
            string parent=cacheParent??Path.Combine(Environment.GetFolderPath(Environment.SpecialFolder.LocalApplicationData),"Profile Wizard","tool-cache");
            lock(ready){
                string key=Path.GetFullPath(bundle)+"|"+Path.GetFullPath(parent),root;
                if(!ready.TryGetValue(key,out root)){
                    using(var source=new FileStream(bundle,FileMode.Open,FileAccess.Read,FileShare.Read)){
                        string digest;using(var sha=System.Security.Cryptography.SHA256.Create())digest=BitConverter.ToString(sha.ComputeHash(source)).Replace("-","").ToLowerInvariant();source.Position=0;
                        Migration.EnsureNoLinks(parent,parent);
                        var acl=new DirectorySecurity();acl.SetAccessRuleProtection(true,false);acl.AddAccessRule(new FileSystemAccessRule(WindowsIdentity.GetCurrent().User,FileSystemRights.FullControl,InheritanceFlags.ContainerInherit|InheritanceFlags.ObjectInherit,PropagationFlags.None,AccessControlType.Allow));
                        Directory.CreateDirectory(parent,acl);root=Migration.Inside(parent,digest);
                        using(var gate=new Mutex(false,"Local\\ProfileWizard-tools-"+digest)){
                            bool held=false;try{
                                try{held=gate.WaitOne(TimeSpan.FromMinutes(2));}catch(AbandonedMutexException){held=true;}
                                if(!held)throw new IOException("Another Profile Wizard instance is still preparing portable tools. Retry shortly.");
                                using(var zip=new ZipArchive(source,ZipArchiveMode.Read,true)){
                                    var seen=new HashSet<string>(StringComparer.OrdinalIgnoreCase);long total=0;
                                    foreach(var entry in zip.Entries){
                                        string path=entry.FullName.Replace('/','\\');string top=path.Split('\\')[0];
                                        if(top!="engines"&&top!="guportable"&&top!="wiztree"&&top!="revo"&&top!="branding")throw new IOException("Unexpected file in portable tools bundle.");
                                        Migration.Inside(root,path);if(!seen.Add(path)||((entry.ExternalAttributes>>16)&0xF000)==0xA000)throw new IOException("Duplicate or linked portable tool entry.");
                                        total=checked(total+entry.Length);if(total>2147483648L)throw new IOException("Portable tools bundle exceeds its size limit.");
                                    }
                                    if(!File.Exists(Migration.Inside(root,"bundle.ready"))){
                                        // A unique staging directory prevents an interrupted copy becoming a usable cache.
                                        string staging=Migration.Inside(parent,digest+"-"+Guid.NewGuid().ToString("N"));Directory.CreateDirectory(staging,acl);
                                        foreach(var entry in zip.Entries){
                                            string target=Migration.Inside(staging,entry.FullName.Replace('/','\\'));
                                            Directory.CreateDirectory(Path.GetDirectoryName(target));
                                            using(var input=entry.Open())using(var output=new FileStream(target,FileMode.CreateNew,FileAccess.Write,FileShare.None)){
                                                byte[] buffer=new byte[65536];int count;long length=0;while((count=input.Read(buffer,0,buffer.Length))>0){length+=count;if(length>entry.Length)throw new IOException("Portable tool entry exceeds its recorded size.");output.Write(buffer,0,count);}if(length!=entry.Length)throw new IOException("Portable tool entry is truncated.");
                                            }
                                        }
                                        File.WriteAllText(Migration.Inside(staging,"bundle.ready"),digest);
                                        if(Directory.Exists(root))throw new IOException("Incomplete portable tool cache exists. Select a different tool cache or remove the incomplete cache before retrying.");
                                        // Scanners can hold just-written files for a moment, which makes the rename fail
                                        // with access denied (seen once in five runs here); retry for up to 15 seconds.
                                        for(int attempt=1;;attempt++){
                                            try{Directory.Move(staging,root);break;}
                                            catch(Exception ex){if(attempt>=30||!(ex is IOException||ex is UnauthorizedAccessException)||Directory.Exists(root))throw;Thread.Sleep(500);}
                                        }
                                    }
                                    // Recheck executable code on reuse; portable utility preferences may change.
                                    foreach(var entry in zip.Entries.Where(e=>new[]{".exe",".dll",".sys"}.Contains(Path.GetExtension(e.FullName).ToLowerInvariant()))){
                                        string target=Migration.Inside(root,entry.FullName.Replace('/','\\'));if(!File.Exists(target)||new FileInfo(target).Length!=entry.Length)throw new IOException("Portable tool cache is incomplete: "+entry.FullName);
                                        using(var input=entry.Open())using(var sha=System.Security.Cryptography.SHA256.Create())if(!String.Equals(BitConverter.ToString(sha.ComputeHash(input)).Replace("-",""),Migration.Hash(target),StringComparison.OrdinalIgnoreCase))throw new IOException("Portable tool cache changed: "+entry.FullName);
                                    }
                                }
                            }finally{if(held)gate.ReleaseMutex();}
                        }
                    }
                    ready[key]=root;
                }
                string resolved=Migration.Inside(root,relative);if(!File.Exists(resolved))throw new IOException("Portable tools bundle is missing "+relative);return resolved;
            }
        }
    }
}
