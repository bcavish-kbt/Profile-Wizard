using System;
using System.IO;
using System.IO.Compression;
using System.Text;
using System.Linq;
using ProfileWizard;
static class InfPrinterTests
{
    static int count;static void Check(bool value,string name){if(!value)throw new Exception(name);count++;Console.WriteLine("PASS "+name);}
    static void Reject(Action action,string name){try{action();}catch(IOException){Check(true,name);return;}throw new Exception("Expected rejection: "+name);}
    public static void Run(string root)
    {
        string folder=Path.Combine(root,"inf-tests");Directory.CreateDirectory(folder);string inf=Path.Combine(folder,"example.inf");string text="[Version]\r\nSignature=\"$Windows NT$\"\r\nClass=Printer\r\nClassGUID={4D36E979-E325-11CE-BFC1-08002BE10318}\r\nProvider=Example\r\n[Manufacturer]\r\nExample=Models,NTamd64,NTarm64,NTx86\r\n[Models.NTamd64]\r\n%Name%=Install,Example\\Printer\r\n[Models.NTarm64]\r\n%Name%=Install,Example\\Printer\r\n[Models.NTx86]\r\n%Name%=Install,Example\\Printer\r\n[Install]\r\n[Strings]\r\nName=\"Example Printer Model\"\r\n";File.WriteAllText(inf,text,Encoding.Unicode);
        Check(InfPrinterSetup.Models(inf).Contains("Example Printer Model"),"Windows SetupAPI resolves architecture-decorated INF model names and string tokens without installing");
        string other=Path.Combine(folder,"not-printer.inf");File.WriteAllText(other,text.Replace("Class=Printer","Class=Net"),Encoding.Unicode);Reject(delegate{InfPrinterSetup.Models(other);},"non-printer INF is rejected before installation");
        var plan=new InfPrinterPlan {Inf=inf,Model="Example Printer Model",Queue="Office'; Get-Date; #",Address="192.0.2.18",Port=9100,InfHash=Migration.Hash(inf)};InfPrinterSetup.Validate(plan);string script=InfPrinterSetup.InstallScript(plan,"C:\\Driver's\\model.inf");File.WriteAllText(Path.Combine(AppDomain.CurrentDomain.BaseDirectory,"inf-install-script.ps1"),script);File.WriteAllText(Path.Combine(AppDomain.CurrentDomain.BaseDirectory,"inf-expected-queue.txt"),plan.Queue);Check(script.Contains("Office''; Get-Date; #")&&script.Contains("Driver''s"),"printer setup treats queue/model/path data as quoted literals");
        plan.Address="224.0.0.1";Reject(delegate{InfPrinterSetup.Validate(plan);},"multicast address is not accepted as printer IPv4");plan.Address="192.0.2.18";plan.Queue="Printer*";Reject(delegate{InfPrinterSetup.Validate(plan);},"queue wildcard names cannot broaden existing-printer checks");
        string zip=Path.Combine(folder,"valid.zip");using(var file=File.Create(zip))using(var archive=new ZipArchive(file,ZipArchiveMode.Create)){using(var writer=new StreamWriter(archive.CreateEntry("driver/example.inf").Open(),Encoding.Unicode))writer.Write(text);using(var writer=new StreamWriter(archive.CreateEntry("driver/support.dat").Open()))writer.Write("companion file");}string extracted=InfPrinterSetup.PrepareZip(zip,Path.Combine(folder,"extracted"));Check(File.Exists(Path.Combine(extracted,"driver","support.dat"))&&InfPrinterSetup.Models(Path.Combine(extracted,"driver","example.inf")).Count==1,"complete driver ZIP extraction retains companion files and selectable INF");
        string malicious=Path.Combine(folder,"escape.zip");using(var file=File.Create(malicious))using(var archive=new ZipArchive(file,ZipArchiveMode.Create))using(var writer=new StreamWriter(archive.CreateEntry("../outside.inf").Open()))writer.Write(text);Reject(delegate{InfPrinterSetup.PrepareZip(malicious,Path.Combine(folder,"rejected"));},"driver ZIP traversal is rejected without staging any driver");Check(!File.Exists(Path.Combine(folder,"outside.inf")),"malicious driver archive cannot write outside its preparation folder");
        string hp=Path.GetFullPath(Path.Combine(AppDomain.CurrentDomain.BaseDirectory,"..","..","tools","printer-library","packages","SUPD-6.03.1.4143-V4-Win11-x64.zip"));if(File.Exists(hp)&&DriverTrust.Architecture=="x64"){string prepared=InfPrinterSetup.PrepareZip(hp,Path.Combine(folder,"hp"));string primary=Directory.GetFiles(prepared,"HPOneDriver_V4_x64.inf",SearchOption.AllDirectories).Single();Check(InfPrinterSetup.Models(primary).Any(n=>n.IndexOf("HP",StringComparison.OrdinalIgnoreCase)>=0),"supplied HP x64 INF exposes compatible driver models without executing vendor code");}
        Console.WriteLine(count+" INF setup checks passed. No driver or printer installation was executed.");
    }
}
