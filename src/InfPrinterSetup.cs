using System;
using System.IO;
using System.IO.Compression;
using System.Text;
using System.Linq;
using System.Collections.Generic;
using System.ComponentModel;
using System.Net;
using System.Net.Sockets;
using System.Runtime.InteropServices;
using System.Diagnostics;
using System.Windows.Forms;
using System.Drawing;
using System.Web.Script.Serialization;
namespace ProfileWizard
{
    internal static class PrinterLibraryPaths
    {
        public static string Settings {get{return Path.Combine(Environment.GetFolderPath(Environment.SpecialFolder.LocalApplicationData),"Profile Wizard","printer-library.path");}}
        public static string Root {get{string root=Path.Combine(AppDomain.CurrentDomain.BaseDirectory,"printer-library");try{if(File.Exists(Settings)){string saved=Path.GetFullPath(Path.Combine(AppDomain.CurrentDomain.BaseDirectory,File.ReadAllText(Settings)));if(Directory.Exists(saved))root=saved;}}catch{}return root;}}
    }
    public sealed class InfPrinterPlan
    {
        public string Inf {get;set;} public string Model {get;set;} public string Address {get;set;} public string Queue {get;set;} public int Port {get;set;} public string InfHash {get;set;}
    }
    internal static class InfPrinterSetup
    {
        public static string NativePath(string path){path=path??"";if(path.StartsWith("\\\\?\\UNC\\",StringComparison.OrdinalIgnoreCase))return "\\\\"+path.Substring(8);return path.StartsWith("\\\\?\\",StringComparison.Ordinal)?path.Substring(4):path;}
        [StructLayout(LayoutKind.Sequential)]struct Context {public IntPtr Inf,Current;public uint Section,Line;}
        [DllImport("setupapi.dll",CharSet=CharSet.Unicode,SetLastError=true)]static extern IntPtr SetupOpenInfFile(string file,string infClass,uint style,out uint errorLine);
        [DllImport("setupapi.dll")]static extern void SetupCloseInfFile(IntPtr inf);
        [DllImport("setupapi.dll",CharSet=CharSet.Unicode,SetLastError=true)]static extern bool SetupFindFirstLine(IntPtr inf,string section,string key,out Context context);
        [DllImport("setupapi.dll",SetLastError=true)]static extern bool SetupFindNextLine(ref Context context,out Context next);
        [DllImport("setupapi.dll",CharSet=CharSet.Unicode,SetLastError=true)]static extern bool SetupGetStringField(ref Context context,uint field,StringBuilder buffer,uint length,out uint needed);
        [DllImport("setupapi.dll",CharSet=CharSet.Unicode,SetLastError=true)]static extern bool SetupDiGetActualModelsSection(ref Context context,IntPtr platform,StringBuilder section,uint size,out uint needed,IntPtr reserved);
        [DllImport("setupapi.dll",CharSet=CharSet.Unicode,SetLastError=true)]static extern bool SetupCopyOEMInf(string inf,string media,uint mediaType,uint style,StringBuilder destination,uint size,out uint needed,IntPtr component);
        [DllImport("setupapi.dll",CharSet=CharSet.Unicode,SetLastError=true)]static extern bool SetupGetInfDriverStoreLocation(string inf,IntPtr platform,string locale,StringBuilder destination,uint size,out uint needed);
        static string Field(ref Context context,uint index){var text=new StringBuilder(4096);uint needed;if(!SetupGetStringField(ref context,index,text,(uint)text.Capacity,out needed))throw new IOException("Cannot read INF field: "+new Win32Exception(Marshal.GetLastWin32Error()).Message);return text.ToString();}
        public static List<string> Models(string path)
        {
            path=NativePath(path);
            if(!File.Exists(path)||!Path.GetExtension(path).Equals(".inf",StringComparison.OrdinalIgnoreCase))throw new IOException("Choose a printer INF from a fully extracted driver package.");if(path.Length>=250)throw new IOException("Use a shorter driver package path for Windows SetupAPI.");
            uint line;IntPtr inf=SetupOpenInfFile(path,null,2,out line);if(inf==new IntPtr(-1))throw new IOException("Windows could not open this INF (line "+line+"): "+new Win32Exception(Marshal.GetLastWin32Error()).Message);
            try{Context version;if(!SetupFindFirstLine(inf,"Version","Class",out version)||!Field(ref version,1).Equals("Printer",StringComparison.OrdinalIgnoreCase))throw new IOException("This INF is not a printer-class driver.");
                if(!SetupFindFirstLine(inf,"Version","ClassGUID",out version)||!Field(ref version,1).Equals("{4D36E979-E325-11CE-BFC1-08002BE10318}",StringComparison.OrdinalIgnoreCase))throw new IOException("This INF does not identify the Windows printer device class.");
                var result=new HashSet<string>(StringComparer.OrdinalIgnoreCase);Context manufacturer;if(!SetupFindFirstLine(inf,"Manufacturer",null,out manufacturer))throw new IOException("This INF has no selectable printer models.");
                do{var section=new StringBuilder(4096);uint needed;if(!SetupDiGetActualModelsSection(ref manufacturer,IntPtr.Zero,section,(uint)section.Capacity,out needed,IntPtr.Zero))continue;
                    string models=section.ToString();if(DriverTrust.Architecture=="ARM64"&&models.IndexOf("NTamd64",StringComparison.OrdinalIgnoreCase)>=0)continue;if(DriverTrust.Architecture=="x64"&&models.IndexOf("NTarm64",StringComparison.OrdinalIgnoreCase)>=0)continue;
                    Context model;if(!SetupFindFirstLine(inf,models,null,out model))continue;do{string name=Field(ref model,0);if(!String.IsNullOrWhiteSpace(name))result.Add(name);}while(SetupFindNextLine(ref model,out model));
                }while(SetupFindNextLine(ref manufacturer,out manufacturer));if(result.Count==0)throw new IOException("No printer models in this INF match this Windows version/architecture. Choose the correct vendor package.");return result.OrderBy(x=>x).ToList();
            }finally{SetupCloseInfFile(inf);}
        }
        public static string PrepareZip(string zipPath,string destination)
        {
            if(Directory.Exists(destination)||File.Exists(destination))throw new IOException("Choose a new extraction folder.");Migration.EnsureNoLinks(destination,destination);Directory.CreateDirectory(destination);var names=new HashSet<string>(StringComparer.OrdinalIgnoreCase);long total=0;
            using(var file=File.OpenRead(zipPath))using(var zip=new ZipArchive(file,ZipArchiveMode.Read)){
                if(zip.Entries.Count>50000)throw new IOException("Driver archive has too many entries.");foreach(var entry in zip.Entries){string name=entry.FullName.Replace('/','\\').TrimEnd('\\');if(name.Length==0)continue;string target=Migration.Inside(destination,name);if(!names.Add(name))throw new IOException("Driver archive contains duplicate paths.");if(((entry.ExternalAttributes>>16)&0xF000)==0xA000)throw new IOException("Links are not supported in driver archives.");total=checked(total+entry.Length);if(total>2L*1024*1024*1024)throw new IOException("Driver archive expands beyond 2 GiB.");if(entry.FullName.EndsWith("/")||entry.FullName.EndsWith("\\")){Directory.CreateDirectory(target);continue;}Directory.CreateDirectory(Path.GetDirectoryName(target));using(var source=entry.Open())using(var output=new FileStream(target,FileMode.CreateNew,FileAccess.Write,FileShare.None)){byte[] buffer=new byte[65536];long count=0;int read;while((read=source.Read(buffer,0,buffer.Length))>0){count+=read;if(count>entry.Length)throw new IOException("Driver archive length mismatch.");output.Write(buffer,0,read);}if(count!=entry.Length)throw new IOException("Driver archive is truncated.");}}
            }return destination;
        }
        public static void Validate(InfPrinterPlan p)
        {
            IPAddress address;if(p==null||p.Address==null||p.Address.Split('.').Length!=4||p.Address.Split('.').Any(part=>part.Length==0||part.Any(c=>c<'0'||c>'9')||(part.Length>1&&part[0]=='0'))||!IPAddress.TryParse(p.Address,out address)||address.AddressFamily!=AddressFamily.InterNetwork||address.Equals(IPAddress.Any)||address.Equals(IPAddress.Broadcast)||address.GetAddressBytes()[0]>=224)throw new IOException("Enter the printer's IPv4 address as four decimal numbers, without leading zeroes.");
            if(String.IsNullOrWhiteSpace(p.Queue)||p.Queue.Length>120||p.Queue.Any(c=>Char.IsControl(c)||"\\/[]*?".Contains(c)))throw new IOException("Enter a queue name without slashes, control characters or wildcard characters (120 characters maximum).");if(String.IsNullOrWhiteSpace(p.Model)||p.Model.Length>300)throw new IOException("Choose a driver model from the INF.");if(p.Port<1||p.Port>65535)throw new IOException("TCP port must be between 1 and 65535.");
        }
        internal static string Literal(string value){return "'"+(value??"").Replace("'","''")+"'";}
        public static string PreflightScript(InfPrinterPlan p)
        {
            Validate(p);string port="IP_"+IPAddress.Parse(p.Address)+"_"+p.Port;
            string module=Path.Combine(Environment.GetFolderPath(Environment.SpecialFolder.Windows),"System32\\WindowsPowerShell\\v1.0\\Modules\\PrintManagement\\PrintManagement.psd1");return "$ErrorActionPreference='Stop'; Import-Module -Name "+Literal(module)+" -ErrorAction Stop; $queue="+Literal(p.Queue)+"; $port="+Literal(port)+"; $ip="+Literal(p.Address)+"; if(Get-Printer | Where-Object {$_.Name -eq $queue}){throw 'A queue with this name already exists. Choose a different name; existing queues will not be replaced.'}; $existing=Get-PrinterPort | Where-Object {$_.Name -eq $port}; if($existing -and ($existing.PrinterHostAddress -ne $ip -or $existing.PortNumber -ne "+p.Port+")){throw 'An incompatible port already uses the selected name.'}; 'Printer setup preflight passed.'";
        }
        public static string InstallScript(InfPrinterPlan p,string store)
        {
            Validate(p);string script=PreflightScript(p)+"; $driver="+Literal(p.Model)+"; $store="+Literal(store)+"; $created=$false; try { Add-PrinterDriver -Name $driver -InfPath $store -ErrorAction Stop; if(!(Get-PrinterPort | Where-Object {$_.Name -eq $port})){Add-PrinterPort -Name $port -PrinterHostAddress $ip -PortNumber "+p.Port+" -ErrorAction Stop; $created=$true}; Add-Printer -Name $queue -DriverName $driver -PortName $port -ErrorAction Stop; $result=Get-Printer | Where-Object {$_.Name -eq $queue}; if(!$result -or $result.DriverName -ne $driver -or $result.PortName -ne $port){throw 'Queue verification failed.'}; 'Printer queue added and verified.' } catch {if($created -and !(Get-Printer | Where-Object {$_.PortName -eq $port})){Remove-PrinterPort -Name $port -ErrorAction SilentlyContinue}; throw }";return script;
        }
        static void Run(string executable,string args,Action<string> log)
        {
            using(var process=new Process {StartInfo=new ProcessStartInfo(executable,args){UseShellExecute=false,CreateNoWindow=true,RedirectStandardOutput=true,RedirectStandardError=true}}){process.OutputDataReceived+=delegate(object sender,DataReceivedEventArgs e){if(e.Data!=null)log(e.Data);};process.ErrorDataReceived+=delegate(object sender,DataReceivedEventArgs e){if(e.Data!=null)log(e.Data);};process.Start();process.BeginOutputReadLine();process.BeginErrorReadLine();process.WaitForExit();if(process.ExitCode!=0&&process.ExitCode!=3010)throw new IOException("Windows printer setup returned exit code "+process.ExitCode+". See the saved output.");if(process.ExitCode==3010)log("Windows reports a restart is required.");}
        }
        public static void Execute(InfPrinterPlan p,Action<string> log)
        {
            Validate(p);if(Migration.Hash(p.Inf)!=p.InfHash)throw new IOException("The selected INF changed. Select it again.");if(!Models(p.Inf).Contains(p.Model))throw new IOException("The selected model no longer matches this INF.");
            string system=Path.Combine(Environment.GetFolderPath(Environment.SpecialFolder.Windows),Environment.Is64BitOperatingSystem&&!Environment.Is64BitProcess?"sysnative":"System32"),powershell=Path.Combine(system,"WindowsPowerShell\\v1.0\\powershell.exe");
            Action<string> ps=delegate(string script){Run(powershell,"-NoProfile -NonInteractive -EncodedCommand "+Convert.ToBase64String(Encoding.Unicode.GetBytes(script)),log);};
            ps(PreflightScript(p));log("Staging the selected driver package through Windows. Driver signature policy is unchanged.");Run(Path.Combine(system,"pnputil.exe"),"/add-driver "+Migration.Quote(p.Inf),log);
            var published=new StringBuilder(512);uint needed;if(!SetupCopyOEMInf(p.Inf,Path.GetDirectoryName(p.Inf),1,0,published,(uint)published.Capacity,out needed,IntPtr.Zero))throw new IOException("Driver was staged, but Windows could not locate its published INF: "+new Win32Exception(Marshal.GetLastWin32Error()).Message);
            var store=new StringBuilder(512);if(!SetupGetInfDriverStoreLocation(published.ToString(),IntPtr.Zero,null,store,(uint)store.Capacity,out needed))throw new IOException("Driver was staged, but its driver-store path could not be resolved: "+new Win32Exception(Marshal.GetLastWin32Error()).Message);
            log("Registering driver model, TCP/IP port and queue. Existing printer queues will not be overwritten.");ps(InstallScript(p,store.ToString()));
        }
    }
}
