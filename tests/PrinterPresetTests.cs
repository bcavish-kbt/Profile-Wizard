using System;
using System.IO;
using System.Linq;
using System.Net;
using System.Collections.Generic;
using ProfileWizard;
static class PrinterPresetTests
{
    static int count;static void Check(bool value,string name){if(!value)throw new Exception(name);count++;Console.WriteLine("PASS "+name);}
    public static void Run(string root)
    {
        string path=Path.Combine(root,"tech-cache.json");var p=new TransferPreset {Name="My school documents",FoldersOnly=true,Speed=1,Compress=true,Folders=new List<string>{"Documents"}};
        TechnicianPresets.Write(path,new PresetCache {Selected=p.Name,Presets=new List<TransferPreset>{p}});var cache=TechnicianPresets.Read(path);Check(cache.Selected==p.Name&&cache.Presets.Single().Folders.Single()=="Documents","per-technician preset cache preserves the selected custom preset");
        p.Exclusions="AppData\\Local\\Temp";TechnicianPresets.Write(path,new PresetCache {Selected=p.Name,Presets=new List<TransferPreset>{p}});Check(TechnicianPresets.Read(path).Presets.Single().Exclusions==p.Exclusions,"cached preset edits replace the saved configuration atomically");Check(!File.ReadAllText(path).Contains("Password"),"cached presets store no password");
        Check(PrinterDriverLibrary.Describe("SUPD-6.03.1.4143-V4-ARM64.zip","hash").Architecture=="ARM64"&&PrinterDriverLibrary.Describe("SUPD-6.03.1.4143-V4-Win11-x64.zip","hash").Architecture=="x64","HP packages retain distinct native architecture labels");
        Check(!DriverTrust.Compatible("ARM64","x64")&&DriverTrust.Compatible("x64","x64"),"known installer architecture mismatch is blocked");
        Check(PrinterDriverLibrary.Describe("DriverPackaging_Ut_for_UPD_v3.zip","hash").Kind=="Package builder","Konica packaging utility is not labelled as a driver installer");
        var package=new DriverPackage {Name="Vendor package",Sha256="source-hash"};var before=new List<PrinterEntry>{new PrinterEntry {Name="Existing",Port="IP_1",Driver="Old",Host="192.0.2.4"}};
        var after=new List<PrinterEntry>{new PrinterEntry {Name="Existing",Port="IP_1",Driver="Old",Host="192.0.2.4"},new PrinterEntry {Name="New printer",Port="IP_2",Driver="New",Host="192.0.2.8"}};var changes=PrinterInventory.Changes(before,after,package);
        Check(changes.Count==1&&changes[0].Name=="New printer"&&changes[0].InstallerHash=="source-hash","printer deltas retain the exact source package hash without attributing unchanged queues");after[0].Driver="Updated";Check(PrinterInventory.Changes(before,after,package).Count==2,"changed existing printer drivers are recorded alongside new queues");
        Check(PrinterInventory.SameSubnet(IPAddress.Parse("192.0.2.8"),IPAddress.Parse("192.0.2.4"),IPAddress.Parse("255.255.255.0"))&&!PrinterInventory.SameSubnet(IPAddress.Parse("198.51.100.4"),IPAddress.Parse("192.0.2.4"),IPAddress.Parse("255.255.255.0")),"MAC queries distinguish local subnet addresses from routed printers");
        string csv=PrinterInventory.Csv(new[]{new PrinterEntry {Name="  =unsafe",Host="printer,example",MAC="Not queried"}});Check(csv.Contains("\"'  =unsafe\"")&&csv.Contains("\"printer,example\"")&&csv.Contains("Not queried"),"spreadsheet export quotes fields, blocks leading formulas and preserves unknown MAC status");
        Console.WriteLine(count+" printer/preset checks passed.");
    }
}
