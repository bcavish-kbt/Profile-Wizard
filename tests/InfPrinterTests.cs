using System;
using System.IO;
using System.IO.Compression;
using System.Text;
using System.Linq;
using ProfileWizard;
sealed class FakePrinters : IPrintSystem
{
    public string Steps="";public bool FailQueue,WrongDriver;
    public System.Collections.Generic.Dictionary<string,PrintPortInfo> Ports=new System.Collections.Generic.Dictionary<string,PrintPortInfo>();
    readonly System.Collections.Generic.List<PrintQueueInfo> queues=new System.Collections.Generic.List<PrintQueueInfo>();
    public PrintQueueInfo FindQueue(string name){return queues.FirstOrDefault(q=>q.Name==name);}
    public PrintPortInfo FindPort(string name){PrintPortInfo port;return Ports.TryGetValue(name,out port)?port:null;}
    public bool PortInUse(string port){return queues.Any(q=>q.Port==port);}
    public void AddDriver(string model,string inf){Steps+="driver:"+model+"|"+inf+";";}
    public void AddPort(string name,string address,int number){Steps+="port:"+name+"|"+address+"|"+number+";";Ports[name]=new PrintPortInfo {Name=name,Address=address,Number=number};}
    public void AddQueue(string name,string driver,string port){if(FailQueue)throw new IOException("queue failed");Steps+="queue:"+name+"|"+driver+"|"+port+";";queues.Add(new PrintQueueInfo {Name=name,Driver=WrongDriver?"Other":driver,Port=port});}
    public void RemovePort(string name){Steps+="remove:"+name+";";Ports.Remove(name);}
}
static class InfPrinterTests
{
    static int count;static void Check(bool value,string name){if(!value)throw new Exception(name);count++;Console.WriteLine("PASS "+name);}
    static void Reject(Action action,string name){try{action();}catch(IOException){Check(true,name);return;}throw new Exception("Expected rejection: "+name);}
    public static void Run(string root)
    {
        string folder=Path.Combine(root,"inf-tests");Directory.CreateDirectory(folder);string inf=Path.Combine(folder,"example.inf");string text="[Version]\r\nSignature=\"$Windows NT$\"\r\nClass=Printer\r\nClassGUID={4D36E979-E325-11CE-BFC1-08002BE10318}\r\nProvider=Example\r\n[Manufacturer]\r\nExample=Models,NTamd64,NTarm64,NTx86\r\n[Models.NTamd64]\r\n%Name%=Install,Example\\Printer\r\n[Models.NTarm64]\r\n%Name%=Install,Example\\Printer\r\n[Models.NTx86]\r\n%Name%=Install,Example\\Printer\r\n[Install]\r\n[Strings]\r\nName=\"Example Printer Model\"\r\n";File.WriteAllText(inf,text,Encoding.Unicode);
        Check(InfPrinterSetup.Models(inf).Contains("Example Printer Model"),"Windows SetupAPI resolves architecture-decorated INF model names and string tokens without installing");
        string other=Path.Combine(folder,"not-printer.inf");File.WriteAllText(other,text.Replace("Class=Printer","Class=Net"),Encoding.Unicode);Reject(delegate{InfPrinterSetup.Models(other);},"non-printer INF is rejected before installation");
        var plan=new InfPrinterPlan {Inf=inf,Model="Example Printer Model",Queue="Office'; Get-Date; #",Address="192.0.2.18",Port=9100,InfHash=Migration.Hash(inf)};InfPrinterSetup.Validate(plan);
        // Queue, model and path text goes to Windows as plain values; nothing builds or runs a script.
        var fake=new FakePrinters();var lines=new System.Collections.Generic.List<string>();InfPrinterSetup.Install(plan,"C:\\Driver's\\model.inf",fake,lines.Add);
        Check(fake.Steps=="driver:Example Printer Model|C:\\Driver's\\model.inf;port:IP_192.0.2.18_9100|192.0.2.18|9100;queue:Office'; Get-Date; #|Example Printer Model|IP_192.0.2.18_9100;"&&lines.Contains("Printer queue added and verified."),"printer setup passes queue/model/path text unchanged and adds driver, port and queue in order");
        string before=fake.Steps;Reject(delegate{InfPrinterSetup.Install(plan,"x.inf",fake,lines.Add);},"an existing queue is never replaced");Check(fake.Steps==before,"an existing queue stops setup before anything changes");
        fake=new FakePrinters();fake.Ports["IP_192.0.2.18_9100"]=new PrintPortInfo {Name="IP_192.0.2.18_9100",Address="192.0.2.99",Number=9100};Reject(delegate{InfPrinterSetup.Install(plan,"x.inf",fake,lines.Add);},"a port of the same name that points elsewhere stops setup");Check(fake.Steps=="","an incompatible port stops setup before anything changes");
        fake=new FakePrinters {FailQueue=true};Reject(delegate{InfPrinterSetup.Install(plan,"x.inf",fake,lines.Add);},"a failed queue is reported");Check(fake.Ports.Count==0&&fake.Steps.EndsWith("remove:IP_192.0.2.18_9100;"),"a port made by a failed setup is removed");
        fake=new FakePrinters {FailQueue=true};fake.Ports["IP_192.0.2.18_9100"]=new PrintPortInfo {Name="IP_192.0.2.18_9100",Address="192.0.2.18",Number=9100};Reject(delegate{InfPrinterSetup.Install(plan,"x.inf",fake,lines.Add);},"a failed queue on an existing port is reported");Check(fake.Ports.Count==1&&!fake.Steps.Contains("port:")&&!fake.Steps.Contains("remove:"),"a port that was already there is reused and kept");
        fake=new FakePrinters {WrongDriver=true};Reject(delegate{InfPrinterSetup.Install(plan,"x.inf",fake,lines.Add);},"a queue that came out with another driver fails verification");Check(fake.Ports.Count==1&&!fake.Steps.Contains("remove:"),"a port in use by a queue is kept");
        // Read-only look at this PC's real printers through the Windows classes.
        var real=new WindowsPrintSystem();string none="ProfileWizard-none-"+Guid.NewGuid().ToString("N");Check(real.FindQueue(none)==null&&real.FindPort(none)==null&&!real.PortInUse(none),"Windows' printer classes answer on this PC (read-only)");
        foreach(var row in PrinterPorts.ReadPorts().Take(1)){var port=real.FindPort(row.Name);Check(port!=null&&port.Address==row.Address&&port.Number==row.Number,"an existing TCP/IP port is read with its address and number");}
        plan.Address="224.0.0.1";Reject(delegate{InfPrinterSetup.Validate(plan);},"multicast address is not accepted as printer IPv4");plan.Address="192.0.2.18";plan.Queue="Printer*";Reject(delegate{InfPrinterSetup.Validate(plan);},"queue wildcard names cannot broaden existing-printer checks");
        string zip=Path.Combine(folder,"valid.zip");using(var file=File.Create(zip))using(var archive=new ZipArchive(file,ZipArchiveMode.Create)){using(var writer=new StreamWriter(archive.CreateEntry("driver/example.inf").Open(),Encoding.Unicode))writer.Write(text);using(var writer=new StreamWriter(archive.CreateEntry("driver/support.dat").Open()))writer.Write("companion file");}string extracted=InfPrinterSetup.PrepareZip(zip,Path.Combine(folder,"extracted"));Check(File.Exists(Path.Combine(extracted,"driver","support.dat"))&&InfPrinterSetup.Models(Path.Combine(extracted,"driver","example.inf")).Count==1,"complete driver ZIP extraction retains companion files and selectable INF");
        string malicious=Path.Combine(folder,"escape.zip");using(var file=File.Create(malicious))using(var archive=new ZipArchive(file,ZipArchiveMode.Create))using(var writer=new StreamWriter(archive.CreateEntry("../outside.inf").Open()))writer.Write(text);Reject(delegate{InfPrinterSetup.PrepareZip(malicious,Path.Combine(folder,"rejected"));},"driver ZIP traversal is rejected without staging any driver");Check(!File.Exists(Path.Combine(folder,"outside.inf")),"malicious driver archive cannot write outside its preparation folder");
        string hp=Path.GetFullPath(Path.Combine(AppDomain.CurrentDomain.BaseDirectory,"..","..","tools","printer-library","packages","SUPD-6.03.1.4143-V4-Win11-x64.zip"));if(File.Exists(hp)&&DriverTrust.Architecture=="x64"){string prepared=InfPrinterSetup.PrepareZip(hp,Path.Combine(folder,"hp"));string primary=Directory.GetFiles(prepared,"HPOneDriver_V4_x64.inf",SearchOption.AllDirectories).Single();Check(InfPrinterSetup.Models(primary).Any(n=>n.IndexOf("HP",StringComparison.OrdinalIgnoreCase)>=0),"supplied HP x64 INF exposes compatible driver models without executing vendor code");}
        Console.WriteLine(count+" INF setup checks passed. No driver or printer installation was executed.");
    }
}
