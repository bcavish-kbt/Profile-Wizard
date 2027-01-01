using System;
using System.Collections.Generic;
using System.ComponentModel;
using System.Diagnostics;
using System.Drawing;
using System.IO;
using System.Linq;
using System.Management;
using System.Text;
using System.Web.Script.Serialization;
using System.Windows.Forms;
namespace ProfileWizard
{
    internal sealed class PrinterPortRow
    {
        public string Name {get;set;} public string Address {get;set;} public int Number {get;set;} public int Protocol {get;set;} public string Queues {get;set;}
    }
    internal sealed class PrinterPorts : Form
    {
        readonly DataGridView grid=new DataGridView {Dock=DockStyle.Fill,ReadOnly=true,AllowUserToAddRows=false,AllowUserToDeleteRows=false,MultiSelect=false,SelectionMode=DataGridViewSelectionMode.FullRowSelect,AutoSizeColumnsMode=DataGridViewAutoSizeColumnsMode.Fill,RowHeadersVisible=false};
        readonly Label status=new Label {Dock=DockStyle.Fill,AutoEllipsis=true,Text="Standard TCP/IP ports on this PC. Select a RAW port to edit its address and TCP number."};
        readonly FlowLayoutPanel actions=new FlowLayoutPanel {Dock=DockStyle.Fill};
        bool working;
        public PrinterPorts()
        {
            SuspendLayout();Text="Printer ports";Size=new Size(980,650);MinimumSize=new Size(760,540);Font=new Font(UiTypography.Family,11);StartPosition=FormStartPosition.CenterParent;
            var layout=new TableLayoutPanel {Dock=DockStyle.Fill,Padding=new Padding(20),ColumnCount=1,RowCount=3};layout.ColumnStyles.Add(new ColumnStyle(SizeType.Percent,100));layout.RowStyles.Add(new RowStyle(SizeType.Percent,100));layout.RowStyles.Add(new RowStyle(SizeType.Absolute,45));layout.RowStyles.Add(new RowStyle(SizeType.Absolute,50));
            foreach(string title in new[]{"Printer","Port name","Address","TCP number","Protocol"})grid.Columns.Add(title,title);
            AddButton("Refresh",RefreshPorts);AddButton("Add TCP/IP port",delegate{Edit(null);});AddButton("Edit selected port",delegate{var row=grid.CurrentRow==null?null:grid.CurrentRow.Tag as PrinterPortRow;if(row!=null)Edit(row);});AddButton("Windows ports…",delegate{Process.Start(new ProcessStartInfo("rundll32.exe","printui.dll,PrintUIEntry /s /t1"){UseShellExecute=true});});
            layout.Controls.Add(grid,0,0);layout.Controls.Add(actions,0,1);layout.Controls.Add(status,0,2);Controls.Add(layout);DarkTheme.Apply(this);ResumeLayout(true);UiTypography.SizeDialog(this,980,650,760,500);Shown+=delegate{RefreshPorts();};FormClosing+=delegate(object sender,FormClosingEventArgs e){if(working)e.Cancel=true;};
        }
        void AddButton(string title,Action action){var button=new DarkButton {Text=title,Width=150,Height=30,Margin=new Padding(0,4,8,0)};button.Click+=delegate{try{action();}catch(Exception ex){MessageBox.Show(this,ex.Message,"Printer ports");}};actions.Controls.Add(button);}
        internal static List<PrinterPortRow> ReadPorts()
        {
            var result=new List<PrinterPortRow>();var queues=new Dictionary<string,List<string>>(StringComparer.OrdinalIgnoreCase);
            using(var search=new ManagementObjectSearcher("SELECT Name,PortName FROM Win32_Printer"))using(var items=search.Get())foreach(ManagementObject item in items)using(item){string port=Convert.ToString(item["PortName"]);if(!queues.ContainsKey(port))queues[port]=new List<string>();queues[port].Add(Convert.ToString(item["Name"]));}
            using(var search=new ManagementObjectSearcher("SELECT Name,HostAddress,PortNumber,Protocol FROM Win32_TCPIPPrinterPort"))using(var items=search.Get())foreach(ManagementObject item in items)using(item){string name=Convert.ToString(item["Name"]);result.Add(new PrinterPortRow {Name=name,Address=Convert.ToString(item["HostAddress"]),Number=Convert.ToInt32(item["PortNumber"]),Protocol=Convert.ToInt32(item["Protocol"]),Queues=queues.ContainsKey(name)?String.Join(", ",queues[name]):"(no printer)"});}return result.OrderBy(p=>p.Queues=="(no printer)").ThenBy(p=>p.Queues,StringComparer.OrdinalIgnoreCase).ToList();
        }
        void RefreshPorts(){Run(delegate{return ReadPorts();},delegate(object value){grid.Rows.Clear();foreach(var row in (List<PrinterPortRow>)value){int i=grid.Rows.Add(row.Queues,row.Name,row.Address,row.Number,row.Protocol==1?"RAW":"LPR");grid.Rows[i].Tag=row;}status.Text=grid.Rows.Count+" TCP/IP ports. WSD, USB and local ports are managed through Windows ports.";});}
        void Run(Func<object> action,Action<object> complete)
        {
            if(working)return;working=true;actions.Enabled=false;grid.Enabled=false;status.Text="Working…";var worker=new BackgroundWorker();worker.DoWork+=delegate(object s,DoWorkEventArgs e){using(var awake=new AwakeLease(delegate(string message){}))e.Result=action();};worker.RunWorkerCompleted+=delegate(object s,RunWorkerCompletedEventArgs e){working=false;actions.Enabled=true;grid.Enabled=true;worker.Dispose();if(e.Error!=null){status.Text="Failed: "+e.Error.Message;MessageBox.Show(this,e.Error.Message,"Printer ports");return;}complete(e.Result);};worker.RunWorkerAsync();
        }
        internal static string Arguments(string script,PrinterPortRow row,bool edit)
        {
            if(String.IsNullOrWhiteSpace(row.Name)||row.Name.Length>200||row.Name.Any(c=>Char.IsControl(c)||c=='"'))throw new IOException("Enter a port name without quotes or control characters (200 characters maximum).");
            InfPrinterSetup.Validate(new InfPrinterPlan {Address=row.Address,Port=row.Number,Queue="Port validation",Model="RAW"});
            return "//NoLogo "+Migration.Quote(script)+(edit?" -t":" -a")+" -r "+Migration.Quote(row.Name)+" -h "+Migration.Quote(row.Address)+" -o raw -n "+row.Number;
        }
        internal void Edit(PrinterPortRow original,Action<Form> preview=null)
        {
            if(original!=null&&original.Protocol!=1){MessageBox.Show(this,"Use Windows ports to configure LPR ports. This editor handles RAW TCP/IP ports.");return;}
            Func<int,int> px=n=>n*DeviceDpi/96;using(var dialog=new Form {Text=original==null?"Add TCP/IP port":"Edit TCP/IP port",Size=new Size(px(640),px(350)),Font=Font,AutoScaleMode=AutoScaleMode.None,BackColor=DarkTheme.Background,ForeColor=DarkTheme.Text,StartPosition=FormStartPosition.CenterParent,FormBorderStyle=FormBorderStyle.FixedDialog,MaximizeBox=false,MinimizeBox=false}){
                var layout=new TableLayoutPanel {Dock=DockStyle.Fill,Padding=new Padding(px(16)),ColumnCount=2,RowCount=5};layout.ColumnStyles.Add(new ColumnStyle(SizeType.Absolute,px(140)));layout.ColumnStyles.Add(new ColumnStyle(SizeType.Percent,100));foreach(int height in new[]{40,40,40,72,40})layout.RowStyles.Add(new RowStyle(SizeType.Absolute,px(height)));
                var name=new TextBox {Dock=DockStyle.Fill,Text=original==null?"":original.Name,ReadOnly=original!=null};var address=new TextBox {Dock=DockStyle.Fill,Text=original==null?"":original.Address};var number=new NumericUpDown {Dock=DockStyle.Fill,Minimum=1,Maximum=65535,Value=original==null?9100:original.Number};
                layout.Controls.Add(new Label {Text="Port name",AutoSize=true},0,0);layout.Controls.Add(name,1,0);layout.Controls.Add(new Label {Text="Printer IPv4",AutoSize=true},0,1);layout.Controls.Add(address,1,1);layout.Controls.Add(new Label {Text="RAW TCP number",AutoSize=true},0,2);layout.Controls.Add(number,1,2);
                var note=new Label {Text=original==null?"Creates a port only. No printer queue or driver is installed.":"All queues using this port will use the new destination. Existing SNMP settings are retained.",Dock=DockStyle.Fill};layout.Controls.Add(note,0,3);layout.SetColumnSpan(note,2);
                var save=new DarkButton {Text=original==null?"Add port":"Save changes",Width=px(140),Height=px(30),Anchor=AnchorStyles.Right};layout.Controls.Add(save,1,4);dialog.Controls.Add(layout);DarkTheme.Apply(layout);foreach(var input in new[]{name,address}){input.BorderStyle=BorderStyle.FixedSingle;input.BackColor=Color.FromArgb(42,48,58);}save.Click+=delegate{try{var row=new PrinterPortRow {Name=name.Text.Trim(),Address=address.Text.Trim(),Number=(int)number.Value,Protocol=1};Arguments("prnport.vbs",row,original!=null);if(MessageBox.Show(dialog,(original==null?"Add ":"Update ")+row.Name+" → "+row.Address+":"+row.Number+(original==null?"?":"?\nAffected queues: "+original.Queues),"Review port change",MessageBoxButtons.OKCancel)!=DialogResult.OK)return;dialog.DialogResult=DialogResult.OK;Run(delegate{Save(row,original);return null;},delegate{RefreshPorts();});}catch(Exception ex){MessageBox.Show(dialog,ex.Message,"Printer ports");}};UiTypography.SizeDialog(dialog,640,400,560,350);if(preview!=null)preview(dialog);else dialog.ShowDialog(this);
            }
        }
        internal static void Save(PrinterPortRow row,PrinterPortRow original)
        {
            string system=Path.Combine(Environment.GetFolderPath(Environment.SpecialFolder.Windows),Environment.Is64BitOperatingSystem&&!Environment.Is64BitProcess?"sysnative":"System32"),folder=Path.Combine(system,"Printing_Admin_Scripts");string script=Directory.Exists(folder)?Directory.GetFiles(folder,"prnport.vbs",SearchOption.AllDirectories).FirstOrDefault():null;if(script==null)throw new IOException("Windows prnport.vbs is unavailable. Use Windows ports instead.");
            var before=ReadPorts().FirstOrDefault(p=>p.Name.Equals(row.Name,StringComparison.OrdinalIgnoreCase));if(original==null&&before!=null)throw new IOException("That port already exists. Select it and choose Edit.");if(original!=null&&(before==null||before.Protocol!=1||before.Address!=original.Address||before.Number!=original.Number))throw new IOException("Port configuration changed. Refresh before editing.");
            string logs=Path.Combine(PrinterLibraryPaths.Root,"sessions");Directory.CreateDirectory(logs);string path=Path.Combine(logs,"port-"+DateTime.UtcNow.ToString("yyyyMMdd-HHmmss")+"-"+Guid.NewGuid().ToString("N")+".log");var serializer=new JavaScriptSerializer();File.WriteAllText(path,"Computer: "+Environment.MachineName+"\r\nBefore: "+serializer.Serialize(before)+"\r\nRequested: "+serializer.Serialize(row)+"\r\n",Encoding.UTF8);
            try{using(var process=new Process {StartInfo=new ProcessStartInfo(Path.Combine(system,"cscript.exe"),Arguments(script,row,original!=null)){UseShellExecute=false,CreateNoWindow=true,RedirectStandardOutput=true,RedirectStandardError=true}}){var output=new StringBuilder();object gate=new object();DataReceivedEventHandler received=delegate(object s,DataReceivedEventArgs e){if(e.Data!=null)lock(gate)output.AppendLine(e.Data);};process.OutputDataReceived+=received;process.ErrorDataReceived+=received;process.Start();process.BeginOutputReadLine();process.BeginErrorReadLine();if(!process.WaitForExit(120000)){process.Kill();throw new IOException("Windows port configuration timed out. Refresh to check the port before retrying.");}process.WaitForExit();File.AppendAllText(path,output.ToString());if(process.ExitCode!=0)throw new IOException("Windows returned "+process.ExitCode+". Output: "+path);}
                var after=ReadPorts().FirstOrDefault(p=>p.Name.Equals(row.Name,StringComparison.OrdinalIgnoreCase));if(after==null||after.Address!=row.Address||after.Number!=row.Number||after.Protocol!=1)throw new IOException("Port verification failed. Review "+path);File.AppendAllText(path,"Verified: "+serializer.Serialize(after));
            }catch(Exception ex){File.AppendAllText(path,"\r\nFAILED: "+ex.Message);throw new IOException(ex.Message+"\r\nPort log: "+path,ex);}
        }
    }
}
