using System;
using System.Collections.Generic;
using System.IO;
using System.IO.Compression;
using System.Linq;
using System.Text;
namespace ProfileWizard {
 // Lists the backups near Profile Wizard (see Scan), so the Restore tab
 // is ready when it opens: pick one and its profiles load. Only file names and the contents index are read; nothing
 // is decoded or unpacked here.
 internal static class BackupFinder {
  internal sealed class Found {
   public string Path,Name,Profiles;public long Bytes;public DateTime Modified;public bool Protected;
  }
  internal const int MaxFiles=50;
  internal static readonly string[] Extensions={".pwzst",".pwbackup",".zip"};
  // The app's folder, its parent and the drive root, each with the folders directly inside them: a portable copy
  // usually sits in its own version folder beside the folder the backups were saved to.
  internal static List<Found> Scan(string folder){
   if(String.IsNullOrEmpty(folder)||!Directory.Exists(folder))return new List<Found>();return Scan(Roots(folder));
  }
  internal static List<string> Roots(string folder){
   string full=System.IO.Path.GetFullPath(folder).TrimEnd('\\');var roots=new List<string>{full};
   try{var parent=Directory.GetParent(full);if(parent!=null)roots.Add(parent.FullName.TrimEnd('\\'));roots.Add(System.IO.Path.GetPathRoot(full).TrimEnd('\\'));}catch(Exception){}
   return roots.Distinct(StringComparer.OrdinalIgnoreCase).ToList();
  }
  // Each root and the folders directly inside it.
  internal static List<Found> Scan(IEnumerable<string> roots){
   var found=new List<Found>();
   var folders=new List<string>();var seen=new HashSet<string>(StringComparer.OrdinalIgnoreCase);
   foreach(string root in roots.Select(r=>r.TrimEnd('\\')).Distinct(StringComparer.OrdinalIgnoreCase)){
    string top=root.EndsWith(":")?root+"\\":root;if(seen.Add(top))folders.Add(top);
    try{foreach(string d in Directory.GetDirectories(top).Take(300))if((new DirectoryInfo(d).Attributes&(FileAttributes.ReparsePoint|FileAttributes.Hidden|FileAttributes.System))==0&&seen.Add(d))folders.Add(d);}catch(Exception){}
   }
   var files=new HashSet<string>(StringComparer.OrdinalIgnoreCase);
   foreach(string dir in folders){
    string[] list;try{list=Directory.GetFiles(dir);}catch(Exception){continue;}
    foreach(string file in list){
     if(!Extensions.Contains(System.IO.Path.GetExtension(file),StringComparer.OrdinalIgnoreCase)||!files.Add(file))continue;
     var item=Describe(file);if(item!=null)found.Add(item);
    }
   }
   return found.OrderByDescending(f=>f.Modified).Take(MaxFiles).ToList();
  }
  // Account names only, without parsing the whole manifest (tens of MB listing every file): each profile's record
  // starts with "Profile":{"Sid":..,"Account":..}. That text can't occur inside a file path, where quotes are escaped.
  static readonly System.Text.RegularExpressions.Regex ProfileRecord=new System.Text.RegularExpressions.Regex("\"Profile\":\\{\"Sid\":\"S-[0-9-]+\",\"Account\":(\"(?:[^\"\\\\]|\\\\.)*\")");
  internal static List<string> Accounts(byte[] manifest){
   string text=new UTF8Encoding(false,true).GetString(manifest);var serializer=new System.Web.Script.Serialization.JavaScriptSerializer();
   return ProfileRecord.Matches(text).Cast<System.Text.RegularExpressions.Match>().Select(m=>serializer.Deserialize<string>(m.Groups[1].Value)).Where(a=>!String.IsNullOrWhiteSpace(a)).Distinct(StringComparer.OrdinalIgnoreCase).ToList();
  }
  // Reads only the central directory and the manifest.json entry. ZipArchive would build an entry table for the whole
  // archive, which takes seconds of CPU for another tool's ZIP with hundreds of thousands of files.
  internal static byte[] ZipManifest(string file){
   using(var stream=new FileStream(file,FileMode.Open,FileAccess.Read,FileShare.Read,65536))using(var reader=new BinaryReader(stream)){
    long length=stream.Length;if(length<22)return null;int tail=(int)Math.Min(length,65557);stream.Position=length-tail;byte[] end=reader.ReadBytes(tail);
    int at=-1;for(int i=end.Length-22;i>=0;i--)if(BitConverter.ToUInt32(end,i)==0x06054b50u){at=i;break;}if(at<0)return null;
    long size=BitConverter.ToUInt32(end,at+12),offset=BitConverter.ToUInt32(end,at+16);
    if((size==0xFFFFFFFFL||offset==0xFFFFFFFFL)&&at>=20&&BitConverter.ToUInt32(end,at-20)==0x07064b50u){
     stream.Position=(long)BitConverter.ToUInt64(end,at-12);if(reader.ReadUInt32()!=0x06064b50u)return null;stream.Position+=36;size=(long)reader.ReadUInt64();offset=(long)reader.ReadUInt64();
    }
    if(size<=0||size>512L*1024*1024||offset<0||offset+size>length)return null;
    stream.Position=offset;byte[] directory=reader.ReadBytes((int)size);byte[] wanted=Encoding.ASCII.GetBytes("manifest.json");
    for(int i=0;i+46<=directory.Length&&BitConverter.ToUInt32(directory,i)==0x02014b50u;){
     int method=BitConverter.ToUInt16(directory,i+10),nameLength=BitConverter.ToUInt16(directory,i+28),extraLength=BitConverter.ToUInt16(directory,i+30),commentLength=BitConverter.ToUInt16(directory,i+32);
     if(nameLength==wanted.Length&&i+46+nameLength<=directory.Length&&Enumerable.Range(0,nameLength).All(k=>directory[i+46+k]==wanted[k])){
      long compressed=BitConverter.ToUInt32(directory,i+20),expanded=BitConverter.ToUInt32(directory,i+24),local=BitConverter.ToUInt32(directory,i+42);
      // ZIP64: sizes and offset that don't fit 32 bits are in extra field 0x0001, in that order.
      for(int e=i+46+nameLength;e+4<=i+46+nameLength+extraLength&&e+4<=directory.Length;){int id=BitConverter.ToUInt16(directory,e),len=BitConverter.ToUInt16(directory,e+2),v=e+4;
       if(id==1){if(expanded==0xFFFFFFFFL){expanded=(long)BitConverter.ToUInt64(directory,v);v+=8;}if(compressed==0xFFFFFFFFL){compressed=(long)BitConverter.ToUInt64(directory,v);v+=8;}if(local==0xFFFFFFFFL)local=(long)BitConverter.ToUInt64(directory,v);}
       e+=4+len;}
      if(expanded>256L*1024*1024||compressed>256L*1024*1024||local+30>length||(method!=0&&method!=8))return null;
      stream.Position=local;if(reader.ReadUInt32()!=0x04034b50u)return null;stream.Position=local+26;int skip=reader.ReadUInt16()+reader.ReadUInt16();stream.Position=local+30+skip;
      byte[] data=reader.ReadBytes((int)compressed);if(method==0)return data;
      using(var inflate=new DeflateStream(new MemoryStream(data),CompressionMode.Decompress))using(var copy=new MemoryStream()){inflate.CopyTo(copy);return copy.ToArray();}
     }
     i+=46+nameLength+extraLength+commentLength;
    }
    return null;
   }
  }  internal static Found Describe(string file){
   try{
    var info=new FileInfo(file);if(info.Length<64)return null;
    var item=new Found{Path=info.FullName,Name=info.Name,Bytes=info.Length,Modified=info.LastWriteTime};
    if(PackageSecurity.IsEncrypted(file)){item.Protected=true;item.Profiles="Protected: unlock to see profiles";return item;}
    string kind=NativeCodec.Kind(file);byte[] manifest=null;
    if(kind!=null){manifest=PackageArchives.Catalog(file);if(manifest==null){item.Profiles="Profiles are listed when opened (older backup)";return item;}}
    else{
     // An ordinary ZIP counts only if it is a Profile Wizard backup (it has the manifest).
     manifest=ZipManifest(file);if(manifest==null)return null;
    }
    var names=Accounts(manifest);
    item.Profiles=names.Count==0?"No user profiles":String.Join(", ",names);
    return item;
   }catch(Exception){return null;}   // not a readable backup: not listed
  }
 }
}
