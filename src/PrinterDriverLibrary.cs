using System;
using System.IO;
using System.Linq;
using System.Text;
using System.Collections.Generic;
using System.ComponentModel;
using System.Management;
using System.Net;
using System.Net.Sockets;
using System.Net.NetworkInformation;
using System.Runtime.InteropServices;
using System.Windows.Forms;
using System.Drawing;
using System.Web.Script.Serialization;
namespace ProfileWizard
{
    public sealed class DriverPackage
    {
        public string Vendor {get;set;} public string Name {get;set;} public string Architecture {get;set;} public string Kind {get;set;} public string File {get;set;} public string Sha256 {get;set;}
    }
    public sealed class PrinterEntry
    {
        public string Name {get;set;} public string Driver {get;set;} public string Port {get;set;} public string Host {get;set;} public string IP {get;set;} public string DnsName {get;set;} public string MAC {get;set;} public string InstallerHash {get;set;} public string Installer {get;set;} public string Notes {get;set;}
        public string InfFile {get;set;}
    }
    public sealed class PrinterList
    {
        public string Name {get;set;} public string SavedUtc {get;set;} public List<PrinterEntry> Printers {get;set;}
    }
    public sealed class PrinterInstallRecord
    {
        public string Name {get;set;}
        public string Status {get;set;} public string OutputFile {get;set;}
        public string Id {get;set;} public string Computer {get;set;} public string StartedUtc {get;set;} public string FinishedUtc {get;set;} public DriverPackage Package {get;set;} public List<PrinterEntry> Before {get;set;} public List<PrinterEntry> Changes {get;set;}
        internal string InstalledText(){DateTime started;return DateTime.TryParse(StartedUtc,null,System.Globalization.DateTimeStyles.RoundtripKind,out started)?started.ToLocalTime().ToString("MMM d, yyyy  h:mm tt"):(StartedUtc??"");}
        public override string ToString(){return (String.IsNullOrWhiteSpace(Name)?Package.Name:Name)+"   ("+InstalledText()+")";}
    }
    internal static class PrinterInventory
    {
        [DllImport("iphlpapi.dll",ExactSpelling=true)]static extern int SendARP(uint destination,uint source,byte[] mac,ref uint length);
        public static List<PrinterEntry> Capture()
        {
            var ports=new Dictionary<string,string>(StringComparer.OrdinalIgnoreCase);var options=new EnumerationOptions {Timeout=TimeSpan.FromSeconds(20)};
            using(var query=new ManagementObjectSearcher("root\\cimv2","SELECT Name,HostAddress FROM Win32_TCPIPPrinterPort",options))foreach(ManagementObject port in query.Get())ports[Convert.ToString(port["Name"])]=Convert.ToString(port["HostAddress"]);
            var result=new List<PrinterEntry>();using(var query=new ManagementObjectSearcher("root\\cimv2","SELECT Name,DriverName,PortName FROM Win32_Printer",options))foreach(ManagementObject printer in query.Get()){
                string port=Convert.ToString(printer["PortName"]),host;ports.TryGetValue(port,out host);IPAddress ip;result.Add(new PrinterEntry {Name=Convert.ToString(printer["Name"]),Driver=Convert.ToString(printer["DriverName"]),Port=port,Host=host,IP=IPAddress.TryParse(host,out ip)?ip.ToString():"",MAC="Not queried",DnsName="Not queried"});
            }return result;
        }
        public static List<PrinterEntry> Changes(List<PrinterEntry> before,List<PrinterEntry> after,DriverPackage package)
        {
            var result=after.Where(p=>!before.Any(b=>b.Name==p.Name&&b.Port==p.Port&&b.Driver==p.Driver&&b.Host==p.Host)).ToList();foreach(var p in result){p.Installer=package.Name;p.InstallerHash=package.Sha256;p.Notes="Observed after installer session; verify printer and settings.";}return result;
        }
        public static void Query(PrinterEntry printer)
        {
            if(String.IsNullOrWhiteSpace(printer.Host)&&String.IsNullOrWhiteSpace(printer.IP)){printer.MAC="Unavailable: no TCP/IP host";return;}
            string host=String.IsNullOrWhiteSpace(printer.IP)?printer.Host:printer.IP;
            try{var pending=Dns.GetHostEntryAsync(host);if(pending.Wait(1500)){var resolved=pending.Result;printer.DnsName=resolved.HostName;var ip=resolved.AddressList.FirstOrDefault(a=>a.AddressFamily==AddressFamily.InterNetwork);IPAddress direct;if(!IPAddress.TryParse(host,out direct)&&ip!=null)printer.IP=ip.ToString();}else printer.DnsName="DNS lookup timed out";}catch(Exception ex){printer.DnsName="Unavailable: "+ex.GetBaseException().Message;}
            IPAddress address;if(!IPAddress.TryParse(printer.IP,out address)||address.AddressFamily!=AddressFamily.InterNetwork){printer.MAC="Unavailable: IPv4 required for ARP";return;}
            bool local=NetworkInterface.GetAllNetworkInterfaces().Where(n=>n.OperationalStatus==OperationalStatus.Up).SelectMany(n=>n.GetIPProperties().UnicastAddresses).Any(a=>a.Address.AddressFamily==AddressFamily.InterNetwork&&a.IPv4Mask!=null&&SameSubnet(address,a.Address,a.IPv4Mask));if(!local){printer.MAC="Unavailable: different subnet";return;}
            var mac=new byte[8];uint size=(uint)mac.Length;int status=SendARP(BitConverter.ToUInt32(address.GetAddressBytes(),0),0,mac,ref size);
            printer.MAC=status==0&&size==6?String.Join(":",mac.Take(6).Select(b=>b.ToString("X2"))):"Unavailable: offline / routed subnet";
            if(status==0)printer.Notes=(printer.Notes??"")+" ARP result: verify against printer/configuration before reserving a DHCP lease.";
        }
        internal static bool SameSubnet(IPAddress destination,IPAddress local,IPAddress mask){var d=destination.GetAddressBytes();var l=local.GetAddressBytes();var m=mask.GetAddressBytes();return d.Length==4&&l.Length==4&&m.Length==4&&Enumerable.Range(0,4).All(i=>(d[i]&m[i])==(l[i]&m[i]));}
        public static string Csv(IEnumerable<PrinterEntry> rows)
        {
            Func<string,string> cell=delegate(string s){s=s??"";string trimmed=s.TrimStart();if(trimmed.Length>0&&"=+-@".IndexOf(trimmed[0])>=0)s="'"+s;return "\""+s.Replace("\"","\"\"")+"\"";};var text=new StringBuilder("Queue name,Driver,Port,Configured host,IP,DNS name,MAC,Installer,Installer SHA256,Notes\r\n");foreach(var p in rows)text.AppendLine(String.Join(",",new[]{p.Name,p.Driver,p.Port,p.Host,p.IP,p.DnsName,p.MAC,p.Installer,p.InstallerHash,p.Notes}.Select(cell)));return text.ToString();
        }
    }
    internal static class DriverTrust
    {
        [StructLayout(LayoutKind.Sequential,CharSet=CharSet.Unicode)]struct FileInfo {public uint Size;public string Path;public IntPtr File,KnownSubject;}
        [StructLayout(LayoutKind.Sequential,CharSet=CharSet.Unicode)]struct TrustData {public uint Size;public IntPtr Policy,Sip;public uint UI,Revocation,Choice;public IntPtr File;public uint State;public IntPtr StateData;public string Url;public uint Flags,Context;}
        [DllImport("wintrust.dll",ExactSpelling=true,CharSet=CharSet.Unicode)]static extern int WinVerifyTrust(IntPtr hwnd,ref Guid action,ref TrustData data);
        [StructLayout(LayoutKind.Sequential)]struct SystemInfo {public ushort Architecture,Reserved;public uint Page;public IntPtr Minimum,Maximum;public UIntPtr Mask;public uint Processors,Type,Granularity;public ushort Level,Revision;}
        [DllImport("kernel32.dll")]static extern void GetNativeSystemInfo(out SystemInfo info);
        public static string Architecture {get{SystemInfo info;GetNativeSystemInfo(out info);return info.Architecture==12?"ARM64":info.Architecture==9?"x64":info.Architecture==0?"x86":"Unknown";}}
        public static bool Compatible(string required,string actual){return String.IsNullOrEmpty(required)||required=="Vendor selection"||required=="Unknown"||required.Equals(actual,StringComparison.OrdinalIgnoreCase);}
        public static bool Signed(string path)
        {
            var file=new FileInfo {Size=(uint)Marshal.SizeOf(typeof(FileInfo)),Path=path};IntPtr ptr=Marshal.AllocHGlobal(Marshal.SizeOf(typeof(FileInfo)));try{Marshal.StructureToPtr(file,ptr,false);var data=new TrustData {Size=(uint)Marshal.SizeOf(typeof(TrustData)),UI=2,Choice=1,File=ptr,Flags=0x1000};var action=new Guid("00AAC56B-CD44-11D0-8CC2-00C04FC295EE");return WinVerifyTrust(IntPtr.Zero,ref action,ref data)==0;}finally{Marshal.DestroyStructure(ptr,typeof(FileInfo));Marshal.FreeHGlobal(ptr);}
        }
    }
    internal sealed class PrinterDriverLibrary : Form
    {
        bool uiAudit;
        internal void BeginUiAudit(){uiAudit=true;ShowInTaskbar=false;StartPosition=FormStartPosition.Manual;Location=new Point(-32000,-32000);base.Show();}
        protected override void OnShown(EventArgs e){if(!uiAudit)base.OnShown(e);}
        string root=Path.Combine(AppDomain.CurrentDomain.BaseDirectory,"printer-library");
        static string SettingsPath {get{return Path.Combine(Environment.GetFolderPath(Environment.SpecialFolder.LocalApplicationData),"Profile Wizard","printer-library.path");}}
        readonly object writeGate=new object();
        readonly List<DriverPackage> packages=new List<DriverPackage>();
        readonly DataGridView drivers=Grid(),printers=Grid();readonly DataGridView sessions=RecordGrid();readonly ComboBox recordPicker=new DarkComboBox {DropDownStyle=ComboBoxStyle.DropDownList,Dock=DockStyle.Fill};readonly Label recordInfo=new Label {AutoSize=true,Margin=new Padding(0,10,0,10)};readonly TextBox listName=new TextBox {Width=240,Text="My printer list"};readonly TextBox sessionName=new TextBox {Width=240,MaxLength=120};readonly Label status=new Label {Dock=DockStyle.Top,Height=42};bool busy;
        // Installation records: pick a record, see when and on which computer it was installed,
        // then the printers it added or changed in the same columns as Printer lists.
        static DataGridView RecordGrid(){var grid=Grid();grid.ReadOnly=true;foreach(string c in new[]{"Queue name","Driver","Port","Host","IP","DNS name","MAC","Installer","Notes"})grid.Columns.Add(c,c);return grid;}
        PrinterInstallRecord SelectedRecord{get{return recordPicker.SelectedItem as PrinterInstallRecord;}}
        Control RecordsBody()
        {
            var body=new TableLayoutPanel {Dock=DockStyle.Fill,ColumnCount=2,RowCount=3};body.ColumnStyles.Add(new ColumnStyle(SizeType.AutoSize));body.ColumnStyles.Add(new ColumnStyle(SizeType.Percent,100));
            body.RowStyles.Add(new RowStyle(SizeType.AutoSize));body.RowStyles.Add(new RowStyle(SizeType.AutoSize));body.RowStyles.Add(new RowStyle(SizeType.Percent,100));
            body.Controls.Add(new Label {Text="Record",AutoSize=true,Anchor=AnchorStyles.Left,Margin=new Padding(0,0,10,0)},0,0);body.Controls.Add(recordPicker,1,0);
            recordInfo.Font=new Font(UiTypography.Family,11,FontStyle.Bold);body.Controls.Add(recordInfo,0,1);body.SetColumnSpan(recordInfo,2);
            body.Controls.Add(sessions,0,2);body.SetColumnSpan(sessions,2);
            recordPicker.SelectedIndexChanged+=delegate{ShowRecord(SelectedRecord);};
            return body;
        }
        void ShowRecord(PrinterInstallRecord job)
        {
            sessions.Rows.Clear();
            if(job==null){recordInfo.Text="No installation records yet. They are made when you add a printer or run a vendor installer from the library.";sessionName.Text="";return;}
            sessionName.Text=job.Name??job.StartedUtc;
            int count=job.Changes==null?0:job.Changes.Count;
            recordInfo.Text="Installed "+job.InstalledText()+"   on "+(String.IsNullOrWhiteSpace(job.Computer)?"an unknown computer":job.Computer)+"\nDriver package: "+job.Package.Name+"   ·   "+(job.FinishedUtc==null?"Waiting for results":count==0?"No printer changes found":count+(count==1?" printer added or changed":" printers added or changed"));
            if(job.Changes!=null)foreach(var p in job.Changes){int row=sessions.Rows.Add(p.Name,p.Driver,p.Port,p.Host,p.IP,p.DnsName,p.MAC,p.Installer,p.Notes);sessions.Rows[row].Tag=p;}
        }
        static DataGridView Grid(){return new DataGridView {Dock=DockStyle.Fill,AllowUserToAddRows=false,AllowUserToDeleteRows=false,AutoSizeColumnsMode=DataGridViewAutoSizeColumnsMode.Fill,SelectionMode=DataGridViewSelectionMode.FullRowSelect,MultiSelect=false,RowHeadersVisible=false};}
        public static void Show(Form owner){using(var form=new PrinterDriverLibrary())form.ShowDialog(owner);}
        T Read<T>(string path){if(new FileInfo(path).Length>16*1024*1024)throw new IOException("Library document is too large.");return new JavaScriptSerializer {MaxJsonLength=16*1024*1024}.Deserialize<T>(System.IO.File.ReadAllText(path));}
        void Write(string path,object value){lock(writeGate){Directory.CreateDirectory(Path.GetDirectoryName(path));string temporary=path+"."+Guid.NewGuid().ToString("N")+".tmp";try{System.IO.File.WriteAllText(temporary,new JavaScriptSerializer {MaxJsonLength=16*1024*1024}.Serialize(value));if(System.IO.File.Exists(path))System.IO.File.Replace(temporary,path,null);else System.IO.File.Move(temporary,path);}finally{if(System.IO.File.Exists(temporary))System.IO.File.Delete(temporary);}}}
        Button Button(string title,Action action){var b=new DarkButton {Text=title,AutoSize=false,Width=165,Height=32,Padding=new Padding(10,5,10,5)};b.Click+=delegate{if(busy)return;try{action();}catch(Exception ex){MessageBox.Show(this,ex.Message,"Printer library");}};return b;}
        Panel Page(Control body,params Control[] buttons){var panel=new Panel {Dock=DockStyle.Fill,Padding=new Padding(14)};var bar=new FlowLayoutPanel {Dock=DockStyle.Bottom,Height=100,AutoScroll=true};bar.Controls.AddRange(buttons);panel.Controls.Add(body);panel.Controls.Add(bar);return panel;}
        PrinterDriverLibrary()
        {
            try{if(System.IO.File.Exists(SettingsPath)){string configured=Path.GetFullPath(Path.Combine(AppDomain.CurrentDomain.BaseDirectory,System.IO.File.ReadAllText(SettingsPath)));if(Directory.Exists(configured))root=configured;}}catch{}
            Text="Printer driver library and installation records";Size=new Size(1120,760);MinimumSize=new Size(850,600);StartPosition=FormStartPosition.CenterParent;Font=new Font(UiTypography.Family,10);AutoScaleMode=AutoScaleMode.Dpi;
            var pages=new PageSwitcher {Dock=DockStyle.Fill};foreach(string c in new[]{"Vendor","Package","Architecture","Purpose","File"})drivers.Columns.Add(c,c);drivers.ReadOnly=true;drivers.ColumnHeadersHeight=36;drivers.RowTemplate.Height=32;printers.ColumnHeadersHeight=36;printers.RowTemplate.Height=32;
            foreach(string c in new[]{"Queue name","Driver","Port","Host","IP","DNS name","MAC","Installer","Notes"})printers.Columns.Add(c,c);
            pages.AddPage("Driver packages",Page(drivers,Button("Add printer from INF",delegate{var selected=Selected();InfPrinterWizard.Open(this,selected!=null&&Path.GetExtension(selected.File).Equals(".zip",StringComparison.OrdinalIgnoreCase)&&selected.Kind.IndexOf("builder",StringComparison.OrdinalIgnoreCase)<0?selected:null);}),Button("Add packages…",AddPackages),Button("Use selected package",Launch),Button("Use existing library…",ChooseLibrary),Button("Open library folder",delegate{Directory.CreateDirectory(root);System.Diagnostics.Process.Start("explorer.exe",Migration.Quote(root));}),Button("Konica UPD downloads",delegate{System.Diagnostics.Process.Start("https://www.konicaminolta.eu/eu-en/digital-workplace/software-services/universal-print-driver");}),Button("Printer settings",PortableTools.OpenPrinterSettings)));
            pages.AddPage("Printer lists",Page(printers,new Label {Text="List name",AutoSize=true},listName,Button("Scan this PC",delegate{Run(delegate{return PrinterInventory.Capture();},ShowPrinters);}),Button("Query IP / DNS / MAC",delegate{var rows=Entries();Run(delegate{foreach(var p in rows)PrinterInventory.Query(p);return rows;},ShowPrinters);}),Button("Save named list",SaveList),Button("Load list…",LoadList),Button("Export JSON…",ExportList),Button("Export CSV…",ExportCsv),Button("Use recorded installer",ReuseInstaller),Button("Copy DHCP details",CopyDhcp)));
            pages.AddPage("Installation records",Page(RecordsBody(),new Label {Text="Record name",AutoSize=true},sessionName,Button("Save record name",RenameRecord),Button("Refresh records",LoadSessions),Button("Open setup output",OpenSetupOutput),Button("Record results",RecordResults),Button("View recorded changes",delegate{var job=SelectedRecord;if(job==null)return;ShowPrinters(job.Changes??new List<PrinterEntry>());listName.Text=job.Name??(job.Package.Vendor+" printers "+DateTime.Now.ToString("yyyy-MM-dd"));pages.SelectedIndex=1;}),Button("Open records folder",delegate{string folder=Path.Combine(root,"sessions");Directory.CreateDirectory(folder);System.Diagnostics.Process.Start("explorer.exe",Migration.Quote(folder));})));
            Controls.Add(pages);pages.Navigation.Dock=DockStyle.Top;pages.Navigation.Height=48;Controls.Add(pages.Navigation);Controls.Add(status);status.Text="This PC: "+DriverTrust.Architecture+". Vendor tools run interactively. Record results after they finish; no drivers are installed automatically.";
            DarkTheme.Apply(this);UiTypography.SizeDialog(this,1120,760,850,580);sessionName.BackColor=Color.FromArgb(42,48,58);sessionName.ForeColor=Color.White;sessionName.BorderStyle=BorderStyle.FixedSingle;listName.BackColor=Color.FromArgb(42,48,58);listName.ForeColor=Color.White;listName.BorderStyle=BorderStyle.FixedSingle;Shown+=delegate{try{LoadPackages();LoadSessions();}catch(Exception ex){status.Text="Library could not be loaded: "+ex.Message;MessageBox.Show(this,ex.Message,"Printer library");}};FormClosing+=delegate(object sender,FormClosingEventArgs e){if(busy){e.Cancel=true;MessageBox.Show(this,"Wait for the printer query to finish before closing.");}};
        }
        void ChooseLibrary(){using(var folder=new FolderBrowserDialog {Description="Choose an existing portable printer-library folder. Its packages, lists and installation records are reused in place.",SelectedPath=Directory.Exists(root)?root:AppDomain.CurrentDomain.BaseDirectory})if(folder.ShowDialog(this)==DialogResult.OK){string catalog=Path.Combine(folder.SelectedPath,"catalog.json");if(!System.IO.File.Exists(catalog))throw new IOException("Choose the printer-library folder containing catalog.json.");Read<List<DriverPackage>>(catalog);root=folder.SelectedPath;Directory.CreateDirectory(Path.GetDirectoryName(SettingsPath));System.IO.File.WriteAllText(SettingsPath,PortableTools.RememberPath(AppDomain.CurrentDomain.BaseDirectory,root));LoadPackages();LoadSessions();printers.Rows.Clear();status.Text="Using shared portable library: "+root;}}
        void Run(Func<List<PrinterEntry>> work,Action<List<PrinterEntry>> complete){if(busy)return;busy=true;status.Text="Reading printer information… controls will resume when complete.";var worker=new BackgroundWorker();worker.DoWork+=delegate(object sender,DoWorkEventArgs e){e.Result=work();};worker.RunWorkerCompleted+=delegate(object sender,RunWorkerCompletedEventArgs e){busy=false;worker.Dispose();if(e.Error!=null){MessageBox.Show(this,e.Error.Message,"Printer query failed");status.Text="Printer query failed.";}else{try{complete((List<PrinterEntry>)e.Result);}catch(Exception ex){MessageBox.Show(this,ex.Message,"Printer library action failed");status.Text="Printer library action failed.";return;}status.Text="Printer information updated. MAC lookup requires reachable IPv4 on the local network; review before making DHCP changes.";}};worker.RunWorkerAsync();}
        void LoadPackages(){packages.Clear();string path=Path.Combine(root,"catalog.json");if(System.IO.File.Exists(path))packages.AddRange(Read<List<DriverPackage>>(path));drivers.Rows.Clear();foreach(var p in packages){string file=Migration.Inside(root,p.File);int row=drivers.Rows.Add(p.Vendor,p.Name,p.Architecture,p.Kind,System.IO.File.Exists(file)?Path.GetFileName(file):"Missing: "+p.File);drivers.Rows[row].Tag=p;}}
        internal static DriverPackage Describe(string file,string hash){string name=Path.GetFileName(file),lower=name.ToLowerInvariant();return new DriverPackage {File="packages\\"+name,Sha256=hash,Name=Path.GetFileNameWithoutExtension(file),Vendor=lower.Contains("supd")?"HP":lower.Contains("eupd")?"Epson":lower.Contains("kx driver")?"Kyocera":lower.Contains("xerox")?"Xerox":(lower.Contains("driverpackaging")||lower.Contains("konica")||lower.StartsWith("km_"))?"Konica Minolta":lower.Contains("brother")?"Brother":"Custom",Architecture=lower.Contains("arm64")?"ARM64":lower.Contains("x64")?"x64":"Vendor selection",Kind=lower.Contains("driverpackaging")?"Package builder":Path.GetExtension(file).Equals(".zip",StringComparison.OrdinalIgnoreCase)?"Driver ZIP / manual setup":"Vendor installer"};}
        void AddPackages(){using(var file=new OpenFileDialog {Filter="Driver packages (*.exe;*.zip)|*.exe;*.zip",Multiselect=true})if(file.ShowDialog(this)==DialogResult.OK){foreach(string source in file.FileNames){string hash=Migration.Hash(source);if(packages.Any(existing=>existing.Sha256==hash))continue;string folder=Path.Combine(root,"packages");Directory.CreateDirectory(folder);string target=PackageArchives.Available(folder,Path.GetFileName(source));Migration.CopyVerified(source,target,Path.GetFileName(target));var p=Describe(target,hash);p.File="packages\\"+Path.GetFileName(target);packages.Add(p);}Write(Path.Combine(root,"catalog.json"),packages);LoadPackages();}}
        DriverPackage Selected(){return drivers.CurrentRow==null?null:drivers.CurrentRow.Tag as DriverPackage;}
        void Launch(){var p=Selected();if(p!=null)Launch(p);}
        void Launch(DriverPackage p)
        {
            string file=Migration.Inside(root,p.File);if(!System.IO.File.Exists(file))throw new IOException("Package file is missing. Copy the printer-library folder alongside the new EXE.");
            if(Path.GetExtension(file).Equals(".zip",StringComparison.OrdinalIgnoreCase)&&p.Kind.IndexOf("builder",StringComparison.OrdinalIgnoreCase)<0){InfPrinterWizard.Open(this,p);return;} if(Path.GetExtension(file).Equals(".zip",StringComparison.OrdinalIgnoreCase)){if(MessageBox.Show(this,"Open this archive and begin an installation record? Extract the complete package and use its vendor instructions. This does not automatically install drivers. Return to Installation records and select Record results after manual setup.","Open driver archive",MessageBoxButtons.YesNo)==DialogResult.Yes)BeginSession(p,delegate{return System.Diagnostics.Process.Start("explorer.exe",Migration.Quote(file));});return;}
            if(!Path.GetExtension(file).Equals(".exe",StringComparison.OrdinalIgnoreCase))throw new IOException("Only vendor EXE packages can be launched.");if(!DriverTrust.Compatible(p.Architecture,DriverTrust.Architecture))throw new IOException("This package is labelled "+p.Architecture+" but this PC is "+DriverTrust.Architecture+". Choose the correct driver package.");
            if(MessageBox.Show(this,"Run "+p.Name+"?\n\nThe vendor tool may install drivers or add printers. Use its UI to select printers and settings. After it finishes, use Installation records → Record results to capture added or changed queues. No printer credentials are recorded by Profile Wizard.","Launch vendor installer",MessageBoxButtons.YesNo)!=DialogResult.Yes)return;
            BeginSession(p,delegate{return System.Diagnostics.Process.Start(new System.Diagnostics.ProcessStartInfo(file){UseShellExecute=true,WorkingDirectory=Path.GetDirectoryName(file)});});
        }
        void BeginSession(DriverPackage p,Func<System.Diagnostics.Process> launch)
        {
            Run(delegate{string source=Migration.Inside(root,p.File);if(Migration.Hash(source)!=p.Sha256)throw new IOException("Package hash changed. Re-add the package after verifying its source.");if(Path.GetExtension(source).Equals(".exe",StringComparison.OrdinalIgnoreCase)&&!DriverTrust.Signed(source))throw new IOException("Windows could not validate this vendor installer signature. Check its official source before use.");return PrinterInventory.Capture();},delegate(List<PrinterEntry> before){try{var job=new PrinterInstallRecord {Name=p.Vendor+"-"+Environment.MachineName+"-"+DateTime.Now.ToString("yyyyMMdd-HHmmss"),Id=Guid.NewGuid().ToString("N"),Computer=Environment.MachineName,StartedUtc=DateTime.UtcNow.ToString("o"),Package=p,Before=before,Changes=new List<PrinterEntry>()};Write(SessionPath(job),job);var process=launch();if(process!=null&&Path.GetExtension(p.File).Equals(".exe",StringComparison.OrdinalIgnoreCase))WatchInstaller(process,job);LoadSessions();}catch(Exception ex){MessageBox.Show(this,ex.Message,"Installer could not start");}});
        }
        void WatchInstaller(System.Diagnostics.Process process,PrinterInstallRecord job)
        {
            process.Exited+=delegate{try{job.Changes=PrinterInventory.Changes(job.Before,PrinterInventory.Capture(),job.Package);job.FinishedUtc=DateTime.UtcNow.ToString("o");job.Status="Results refreshed — "+job.Changes.Count+" observed changes";lock(writeGate){var latest=Read<PrinterInstallRecord>(SessionPath(job));job.Name=latest.Name;Write(SessionPath(job),job);}if(!IsDisposed&&IsHandleCreated)BeginInvoke((Action)delegate{if(!busy)LoadSessions();});}catch(Exception ex){try{System.IO.File.WriteAllText(SessionPath(job)+".error.txt","Automatic result capture failed: "+ex.Message+". Use Record results after the installer finishes.");}catch{}}finally{process.Dispose();}};
            try{process.EnableRaisingEvents=true;}catch{process.Dispose();}
        }
        string ExportName(string extension){string name=new String(listName.Text.Select(c=>Path.GetInvalidFileNameChars().Contains(c)?'_':c).ToArray()).Trim('.', ' ');if(name.Length>100)name=name.Substring(0,100);return (String.IsNullOrEmpty(name)?"printer-list":name)+extension;}
        void CopyDhcp(){Entries();var p=printers.CurrentRow==null?null:printers.CurrentRow.Tag as PrinterEntry;if(p==null)return;Clipboard.SetText("Queue: "+p.Name+"\r\nConfigured host: "+p.Host+"\r\nDNS: "+p.DnsName+"\r\nIP: "+p.IP+"\r\nMAC: "+p.MAC+"\r\nVerify MAC against the device before configuring DHCP.");status.Text="Selected printer details copied. List edits do not modify Windows printers.";}
        string SessionPath(PrinterInstallRecord job){Guid id;if(!Guid.TryParseExact(job.Id,"N",out id))throw new IOException("Invalid installer record ID.");return Migration.Inside(root,"sessions\\"+job.Id+".json");}
        void LoadSessions(){var keep=SelectedRecord==null?null:SelectedRecord.Id;recordPicker.Items.Clear();string folder=Path.Combine(root,"sessions");if(!Directory.Exists(folder)){ShowRecord(null);return;}foreach(string file in Directory.GetFiles(folder,"*.json").OrderByDescending(f=>System.IO.File.GetLastWriteTimeUtc(f)))try{var job=Read<PrinterInstallRecord>(file);if(job==null||job.Package==null||job.Before==null)continue;SessionPath(job);recordPicker.Items.Add(job);}catch{}if(recordPicker.Items.Count==0){ShowRecord(null);return;}int index=0;for(int i=0;i<recordPicker.Items.Count;i++)if(((PrinterInstallRecord)recordPicker.Items[i]).Id==keep)index=i;recordPicker.SelectedIndex=index;ShowRecord(SelectedRecord);}
        void OpenSetupOutput(){var job=SelectedRecord;if(job==null||String.IsNullOrEmpty(job.OutputFile)){MessageBox.Show(this,"No Profile Wizard setup output is attached. Vendor installers may keep their own logs.");return;}string path=Migration.Inside(root,job.OutputFile);if(!System.IO.File.Exists(path))throw new IOException("Setup output file is missing.");System.Diagnostics.Process.Start("notepad.exe",Migration.Quote(path));}
        void RenameRecord(){var job=SelectedRecord;if(job==null)return;if(String.IsNullOrWhiteSpace(sessionName.Text))throw new IOException("Enter a record name.");lock(writeGate){var latest=Read<PrinterInstallRecord>(SessionPath(job));latest.Name=sessionName.Text.Trim();Write(SessionPath(latest),latest);}LoadSessions();}
        void RecordResults(){var job=SelectedRecord;if(job==null)return;if(job.Computer!=Environment.MachineName)throw new IOException("Record results on the computer where this installer session began.");Run(PrinterInventory.Capture,delegate(List<PrinterEntry> after){job.Changes=PrinterInventory.Changes(job.Before,after,job.Package);job.FinishedUtc=DateTime.UtcNow.ToString("o");job.Status="Results refreshed — "+job.Changes.Count+" observed changes";lock(writeGate){var latest=Read<PrinterInstallRecord>(SessionPath(job));job.Name=latest.Name;Write(SessionPath(job),job);}LoadSessions();ShowPrinters(job.Changes);MessageBox.Show(this,job.Changes.Count+" added or changed printer queues recorded. Open Printer lists to name, query and export them. Changes are observed between snapshots; concurrent installations may also appear.");});}
        void ShowPrinters(List<PrinterEntry> rows){printers.Rows.Clear();foreach(var p in rows){int row=printers.Rows.Add(p.Name,p.Driver,p.Port,p.Host,p.IP,p.DnsName,p.MAC,p.Installer,p.Notes);printers.Rows[row].Tag=p;}foreach(DataGridViewColumn col in printers.Columns)col.SortMode=DataGridViewColumnSortMode.Automatic;}
        List<PrinterEntry> Entries(){printers.EndEdit();var rows=new List<PrinterEntry>();foreach(DataGridViewRow row in printers.Rows){var p=row.Tag as PrinterEntry;if(p==null)continue;string[] v=row.Cells.Cast<DataGridViewCell>().Select(c=>Convert.ToString(c.Value)).ToArray();p.Name=v[0];p.Driver=v[1];p.Port=v[2];p.Host=v[3];p.IP=v[4];p.DnsName=v[5];p.MAC=v[6];p.Installer=v[7];p.Notes=v[8];rows.Add(p);}return rows;}
        PrinterList List(){return new PrinterList {Name=listName.Text.Trim(),SavedUtc=DateTime.UtcNow.ToString("o"),Printers=Entries()};}
        void SaveList(){var list=List();if(String.IsNullOrWhiteSpace(list.Name))throw new IOException("Enter a list name.");string name=new String(list.Name.Select(c=>Path.GetInvalidFileNameChars().Contains(c)?'_':c).ToArray());if(name.Length>100)name=name.Substring(0,100);string folder=Path.Combine(root,"lists");Directory.CreateDirectory(folder);string file=PackageArchives.Available(folder,name+".json");Write(file,list);status.Text="Saved: "+file;}
        void LoadList(){using(var file=new OpenFileDialog {Filter="Printer list (*.json)|*.json",InitialDirectory=Directory.Exists(Path.Combine(root,"lists"))?Path.Combine(root,"lists"):root})if(file.ShowDialog(this)==DialogResult.OK){var list=Read<PrinterList>(file.FileName);if(list==null||list.Printers==null)throw new IOException("This is not a printer-list file.");ShowPrinters(list.Printers);listName.Text=list.Name;}}
        void ExportList(){using(var file=new SaveFileDialog {Filter="Portable printer list (*.json)|*.json",FileName=ExportName(".json"),InitialDirectory=AppDomain.CurrentDomain.BaseDirectory})if(file.ShowDialog(this)==DialogResult.OK)Write(file.FileName,List());}
        void ExportCsv(){using(var file=new SaveFileDialog {Filter="Spreadsheet CSV (*.csv)|*.csv",FileName=ExportName(".csv"),InitialDirectory=AppDomain.CurrentDomain.BaseDirectory})if(file.ShowDialog(this)==DialogResult.OK)System.IO.File.WriteAllText(file.FileName,PrinterInventory.Csv(Entries()),new UTF8Encoding(true));}
        void ReuseInstaller(){Entries();var p=printers.CurrentRow==null?null:printers.CurrentRow.Tag as PrinterEntry;if(p==null)return;var package=packages.FirstOrDefault(x=>x.Sha256==p.InstallerHash);if(package==null){if(!String.IsNullOrEmpty(p.InfFile)){InfPrinterWizard.Open(this,null,p);return;}throw new IOException("This printer's recorded installer is not in the local library. Add the original package with the same SHA256.");}if(Path.GetExtension(package.File).Equals(".zip",StringComparison.OrdinalIgnoreCase)&&package.Kind.IndexOf("builder",StringComparison.OrdinalIgnoreCase)<0)InfPrinterWizard.Open(this,package,p);else Launch(package);}
    }
}
