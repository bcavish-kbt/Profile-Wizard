using System;
using System.Collections.Generic;
using System.ComponentModel;
using System.IO;
using System.Runtime.InteropServices;
using System.Text;
using Microsoft.Win32;
using Microsoft.Win32.SafeHandles;
namespace ProfileWizard {
 // Writes a registry key (with its subkeys) as a .reg file in the same format as "reg.exe export", without starting a
 // process: under endpoint protection each reg.exe launch took about 0.6 s, and one program (Java) has thousands of
 // COM class keys, so the backup spent five minutes exporting them.
 internal static class RegFile {
  internal const string Header="Windows Registry Editor Version 5.00";
  [DllImport("advapi32.dll",CharSet=CharSet.Unicode,EntryPoint="RegEnumValueW")]
  static extern int RegEnumValue(SafeRegistryHandle key,int index,StringBuilder name,ref int nameLength,IntPtr reserved,out int type,byte[] data,ref int dataLength);
  const int ErrorMoreData=234,ErrorNoMoreItems=259;

  // fullName is the reg.exe spelling, e.g. HKEY_LOCAL_MACHINE\SOFTWARE\Vendor. The 64-bit view, like /reg:64.
  internal static void Export(string fullName,string target){
   RegistryHive hive;string path=Split(fullName,out hive);
   using(var root=RegistryKey.OpenBaseKey(hive,RegistryView.Registry64))
   using(var key=root.OpenSubKey(path,false)){
    if(key==null)throw new IOException("registry key not found: "+fullName);
    var text=new StringBuilder();text.Append(Header).Append("\r\n\r\n");
    Write(key,fullName,text,0);
    File.WriteAllText(target,text.ToString(),Encoding.Unicode);   // UTF-16LE with BOM, as reg.exe writes
   }
  }
  static string Split(string fullName,out RegistryHive hive){
   int slash=(fullName??"").IndexOf('\\');string top=slash<0?fullName:fullName.Substring(0,slash);
   switch((top??"").ToUpperInvariant()){
    case "HKEY_LOCAL_MACHINE":hive=RegistryHive.LocalMachine;break;
    case "HKEY_CURRENT_USER":hive=RegistryHive.CurrentUser;break;
    case "HKEY_USERS":hive=RegistryHive.Users;break;
    default:throw new IOException("unsupported registry root: "+fullName);
   }
   return slash<0?"":fullName.Substring(slash+1);
  }
  static void Write(RegistryKey key,string name,StringBuilder text,int depth){
   if(depth>64)throw new IOException("registry key nested too deeply: "+name);
   if(name.IndexOfAny(new[]{'\r','\n',']'})>=0)throw new IOException("registry key name can't be written safely: "+name);
   text.Append('[').Append(name).Append("]\r\n");
   var nameBuffer=new StringBuilder(16384);byte[] data=new byte[4096];
   for(int index=0;;index++){
    int nameLength=nameBuffer.Capacity,dataLength=data.Length,type;
    int result=RegEnumValue(key.Handle,index,nameBuffer,ref nameLength,IntPtr.Zero,out type,data,ref dataLength);
    if(result==ErrorMoreData){data=new byte[Math.Max(dataLength,data.Length*2)];index--;continue;}
    if(result==ErrorNoMoreItems)break;
    if(result!=0)throw new Win32Exception(result);
    Value(nameBuffer.ToString(0,nameLength),type,data,dataLength,text);
   }
   text.Append("\r\n");
   foreach(string sub in key.GetSubKeyNames())
    using(var child=key.OpenSubKey(sub,false))if(child!=null)Write(child,name+"\\"+sub,text,depth+1);
  }
  static string Quote(string value){return "\""+value.Replace("\\","\\\\").Replace("\"","\\\"")+"\"";}
  static void Value(string name,int type,byte[] data,int length,StringBuilder text){
   if(name.IndexOfAny(new[]{'\r','\n','\0'})>=0)throw new IOException("registry value name can't be written safely");
   int start=text.Length;
   text.Append(name.Length==0?"@":Quote(name)).Append('=');
   if(type==1&&length%2==0){   // REG_SZ, written as text when it is plain text
    string value=Encoding.Unicode.GetString(data,0,length);int end=value.IndexOf('\0');
    bool plain=(end<0||value.Substring(end).TrimEnd('\0').Length==0)&&value.IndexOfAny(new[]{'\r','\n'})<0;
    if(plain){text.Append(Quote(end<0?value:value.Substring(0,end))).Append("\r\n");return;}
   }
   if(type==4&&length==4){text.Append("dword:").Append(BitConverter.ToUInt32(data,0).ToString("x8")).Append("\r\n");return;}
   text.Append(type==3?"hex:":"hex("+type.ToString("x")+"):");
   // Wrapped like reg.exe: lines of about 80 characters, continued with a trailing backslash.
   int column=text.Length-start;
   for(int i=0;i<length;i++){
    text.Append(data[i].ToString("x2"));column+=2;
    if(i<length-1){text.Append(',');column++;if(column>=77){text.Append("\\\r\n  ");column=2;}}
   }
   text.Append("\r\n");
  }

  // Joins several exported .reg files into one, so a restore imports them with one reg.exe run instead of one each.
  internal static string Combine(IEnumerable<string> texts){
   var all=new StringBuilder();all.Append(Header).Append("\r\n\r\n");
   foreach(string text in texts){
    string body=(text??"").Replace("\r\n","\n").Replace("\n","\r\n");
    if(body.StartsWith(Header,StringComparison.Ordinal))body=body.Substring(Header.Length);
    all.Append(body.Trim('\r','\n')).Append("\r\n\r\n");
   }
   return all.ToString();
  }
 }
}
