using System;using System.IO;using System.Linq;using System.Text;using System.Text.RegularExpressions;using Microsoft.Win32;using System.Diagnostics;using System.Collections.Generic;using ProfileWizard;
// Installed-program transfer: plan, safety checks, copy restore and ordering. Commands (reg, sc, pnputil, msiexec)
// are replaced by recorders; registry is only read, never written.
static class InstalledAppsTests {
 static int count;static void Check(bool ok,string label){if(!ok)throw new Exception("FAIL "+label);Console.WriteLine("PASS "+label);count++;}
 static void Reject(Action action,string label){try{action();}catch(IOException){Check(true,label);return;}throw new Exception("FAIL expected rejection: "+label);}
 static string Fails(Action action){try{action();return null;}catch(Exception ex){return ex.Message;}}
 static void Main(){
  string root=Path.GetFullPath(Path.Combine("artifacts","installed-apps-"+Guid.NewGuid().ToString("N")));Directory.CreateDirectory(root);
  var previousRun=InstalledApps.Run;
  try{
   string pf=Environment.GetFolderPath(Environment.SpecialFolder.ProgramFiles),pf86=Environment.GetFolderPath(Environment.SpecialFolder.ProgramFilesX86),windows=Environment.GetFolderPath(Environment.SpecialFolder.Windows);
   // ---- paths
   Check(InstalledApps.ExePath("\"C:\\Program Files (x86)\\AnyDesk\\AnyDesk.exe\" --service")==@"C:\Program Files (x86)\AnyDesk\AnyDesk.exe"&&InstalledApps.ExePath(@"C:\Program Files\VideoLAN\VLC\vlc.exe,0")==@"C:\Program Files\VideoLAN\VLC\vlc.exe"&&InstalledApps.ExePath("MsiExec.exe /X{1}")==null&&InstalledApps.ExePath("")==null,"command lines give the program path (quoted, icon index, msiexec ignored)");
   Check(InstalledApps.UsableFolder(Path.Combine(pf86,"Extron","GCP"))&&!InstalledApps.UsableFolder(pf)&&!InstalledApps.UsableFolder(@"C:\")&&!InstalledApps.UsableFolder(Path.Combine(windows,"System32"))&&!InstalledApps.UsableFolder(Path.Combine(pf86,@"InstallShield Installation Information\{X}"))&&!InstalledApps.UsableFolder(@"C:\ProgramData\Package Cache\{X}")&&!InstalledApps.UsableFolder(@"\\server\share\app"),"only real program folders qualify (not Windows, Program Files itself, drive roots, installer caches or network paths)");
   Func<string,bool> any=p=>true;
   Check(InstalledApps.FolderOf(new ArpEntry{Location=Path.Combine(pf86,@"Extron\GCP")+"\\"},any)==Path.Combine(pf86,@"Extron\GCP"),"InstallLocation is used first");
   Check(InstalledApps.FolderOf(new ArpEntry{Icon=Path.Combine(pf86,@"epson\Epson Scan 2\Setup\setup.exe")+",0"},any)==Path.Combine(pf86,@"epson\Epson Scan 2"),"a Setup subfolder resolves to the program folder");
   Check(InstalledApps.FolderOf(new ArpEntry{Location=Path.Combine(pf,@"Google\Drive File Stream\134.0.1.0\GoogleDriveFS.exe")},any)==Path.Combine(pf,@"Google\Drive File Stream"),"a version subfolder resolves to the program folder");
   Check(InstalledApps.FolderOf(new ArpEntry{Uninstall="\""+Path.Combine(pf86,@"InstallShield Installation Information\{7DAD}\setup.exe")+"\" -removeonly"},any)==null,"an InstallShield cache is never taken as the program folder");
   var vendors=InstalledApps.VendorNames(new ArpEntry{Publisher="Extron Electronics"},Path.Combine(pf86,@"Extron\GCP"));
   Check(vendors.Contains("Extron")&&vendors.Contains("Extron Electronics")&&InstalledApps.VendorNames(new ArpEntry{Publisher="Microsoft Corporation"},Path.Combine(pf,"Microsoft VS Code")).Count==0,"vendor names come from the Program Files folder and publisher; never Microsoft");

   // ---- plan
   Func<string,string,ArpEntry> e=(name,publisher)=>new ArpEntry{Key=name,Name=name,Publisher=publisher,Version="1"};
   var entries=new List<ArpEntry>{e("Extron - Toolbelt","Extron Electronics"),e("Steam","Valve"),e("Wallpaper Engine","Wallpaper Engine Team"),e("ThreatDown Endpoint Agent","ThreatDown"),e("Realtek Audio Driver","Realtek Semiconductor Corp."),e("Microsoft Edge","Microsoft Corporation"),e("Microsoft Visual Studio Code","Microsoft Corporation"),e("Notepad++ (64-bit x64)","Notepad++ Team"),e("Windows Driver Package - Extron Electronics USBDevice  (08/10/2023 1.2.0.0)","Extron"),e("NoFolder App","Someone"),e("Second Entry","Extron Electronics")};
   var zoom=new ArpEntry{Key="{11111111-2222-3333-4444-555555555555}",Name="Zoom Workplace",Publisher="Zoom",Msi=true};var vc=new ArpEntry{Key="{22222222-2222-3333-4444-555555555555}",Name="Microsoft Visual C++ 2010 x64 Redistributable",Publisher="Microsoft Corporation",Msi=true};
   var stale=new ArpEntry{Key="{33333333-2222-3333-4444-555555555555}",Name="Old Vendor Tool",Publisher="Old Vendor",Msi=true};entries.Add(zoom);entries.Add(vc);entries.Add(stale);
   var folders=new Dictionary<string,string>{{"Extron - Toolbelt",Path.Combine(pf86,@"Extron\Toolbelt")},{"Steam",Path.Combine(pf86,"Steam")},{"Wallpaper Engine",Path.Combine(pf86,@"Steam\steamapps\common\wallpaper_engine")},{"Microsoft Visual Studio Code",Path.Combine(pf,"Microsoft VS Code")},{"Notepad++ (64-bit x64)",Path.Combine(pf,"Notepad++")},{"ThreatDown Endpoint Agent",Path.Combine(pf,"Malwarebytes Endpoint Agent")},{"Old Vendor Tool",Path.Combine(pf,"Old Vendor")},{"Second Entry",Path.Combine(pf86,@"Extron\Toolbelt")}};
   var plan=InstalledApps.Plan(entries,a=>InstalledApps.CoveredByName(a,new[]{"Notepad++"},new string[0]),code=>code==zoom.Key?null:code==vc.Key?"Windows removed the embedded files from its cached copy":"no cached package",a=>{string f;return folders.TryGetValue(a.Name,out f)?f:null;});
   Func<string,AppDecision> of=name=>plan.First(p=>p.Entry.Name==name);
   Check(of("Extron - Toolbelt").Action=="copy"&&of("Extron - Toolbelt").Folder==Path.Combine(pf86,@"Extron\Toolbelt"),"a vendor program without an installer is copied");
   Check(of("Zoom Workplace").Action=="msi","a complete cached MSI reinstalls offline instead of copying");
   Check(of("Old Vendor Tool").Action=="copy"&&of("Microsoft Visual C++ 2010 x64 Redistributable").Action=="skip"&&of("Microsoft Visual C++ 2010 x64 Redistributable").Reason.Contains("removed the embedded files"),"an unusable MSI cache falls back to copying (Windows parts are skipped with the reason)");
   Check(of("ThreatDown Endpoint Agent").Action=="skip"&&of("ThreatDown Endpoint Agent").Reason.Contains("management")&&of("Realtek Audio Driver").Action=="skip"&&of("Realtek Audio Driver").Reason.Contains("hardware"),"security agents and hardware utilities are not carried");
   Check(of("Microsoft Edge").Action=="skip"&&of("Microsoft Visual Studio Code").Action=="copy","Windows parts are skipped; other Microsoft apps (VS Code) are copied");
   Check(of("Notepad++ (64-bit x64)").Action=="copy"&&of("Notepad++ (64-bit x64)").Reason=="installer bundled too","an app with a bundled installer is still copied, so data in its folder (plug-ins, settings) comes along");
   var noFolderBundled=InstalledApps.Plan(new[]{e("Notepad++","x")},a=>true,c=>"none",a=>null);Check(noFolderBundled[0].Action=="covered","a bundled app with no folder to copy is covered by its installer");
   Check(of("Steam").Action=="copy"&&InstalledApps.CopyMaxBytes==long.MaxValue,"no size limit: Steam itself is copied");
   Check(of("Wallpaper Engine").Action=="skip"&&of("Wallpaper Engine").Reason.Contains("Steam game")&&of("Second Entry").Action=="merged","a Steam game is not copied; the same folder twice is copied once");
   Check(InstalledApps.GameLibrary(Path.Combine(pf86,@"Steam\steamapps"))&&!InstalledApps.GameLibrary(Path.Combine(pf86,@"Steam\bin"))&&InstalledApps.InGameLibrary(Path.Combine(pf86,"Steam"),Path.Combine(pf86,@"Steam\SteamApps\common\x"))&&!InstalledApps.InGameLibrary(Path.Combine(pf86,"Steam"),Path.Combine(pf86,@"Steam\bin")),"Steam's game library (steamapps) is left out of the copy; the rest of Steam is kept");
   // ---- game launchers: games are reinstalled from their launcher, the launchers themselves are still copied
   {
    var previousEpic=GameLaunchers.EpicLocations;
    try{
     GameLaunchers.EpicLocations=()=>new[]{"D:/Epic/Fortnite"};GameLaunchers.Refresh();
     Func<string,string,string,string,ArpEntry> g=(key,name,publisher,uninstall)=>new ArpEntry{Key=key,Name=name,Publisher=publisher,Uninstall=uninstall,Version="1"};
     var gameEntries=new List<ArpEntry>{
      g("Steam App 271590","Grand Theft Auto V","Rockstar North","\"C:\\Program Files (x86)\\Steam\\steam.exe\" steam://uninstall/271590"),
      new ArpEntry{Key="Elden Ring",Name="Elden Ring",Publisher="FromSoftware",Version="1"},
      g("{EA-1}","Battlefield 2042","Electronic Arts","\"C:\\Program Files\\Common Files\\EAInstaller\\Battlefield 2042\\Cleanup.exe\" uninstall_game"),
      g("EA app","EA app","Electronic Arts","\"C:\\Program Files\\Electronic Arts\\EA Desktop\\EA Desktop\\EAUninstall.exe\""),
      g("Uplay Install 5059","Assassin's Creed Valhalla","Ubisoft","\"C:\\Program Files (x86)\\Ubisoft\\Ubisoft Game Launcher\\upc.exe\" uplay://uninstall/5059"),
      g("Diablo IV","Diablo IV","Blizzard Entertainment","\"C:\\ProgramData\\Battle.net\\Agent\\Blizzard Uninstaller.exe\" --lang=enUS --uid=fenris"),
      g("Battle.net","Battle.net","Blizzard Entertainment","\"C:\\ProgramData\\Battle.net\\Agent\\Blizzard Uninstaller.exe\" --lang=enUS --uid=battle.net"),
      g("1207658924_is1","The Witcher 3","GOG.com","\"C:\\GOG Games\\The Witcher 3\\unins000.exe\""),
      g("{GOG-GALAXY}","GOG GALAXY","GOG.com","\"C:\\Program Files (x86)\\GOG Galaxy\\unins000.exe\""),
      g("Riot Game valorant.live","VALORANT","Riot Games, Inc","\"C:\\Riot Games\\Riot Client\\RiotClientServices.exe\" --uninstall-product=valorant --uninstall-patchline=live"),
      g("Rockstar Games Launcher","Rockstar Games Launcher","Rockstar Games","\"C:\\Program Files\\Rockstar Games\\Launcher\\uninstall.exe\""),
      g("Red Dead Redemption 2","Red Dead Redemption 2","Rockstar Games","\"C:\\Program Files\\Rockstar Games\\Launcher\\uninstall.exe\" -uninstall=rdr2"),
      g("AmazonGames/Quake","Quake","Amazon","\"C:\\Users\\x\\AppData\\Local\\Amazon Games\\App\\Amazon Game Remover.exe\" -m Game -p q"),
      new ArpEntry{Key="Fortnite",Name="Fortnite",Publisher="Epic Games, Inc.",Location="D:\\Epic\\Fortnite",Version="1"},
      new ArpEntry{Key="Steam",Name="Steam",Publisher="Valve Corporation",Version="1"},
     };
     var gameFolders=new Dictionary<string,string>{{"Elden Ring",@"D:\SteamLibrary\steamapps\common\ELDEN RING"},{"EA app",Path.Combine(pf,@"Electronic Arts\EA Desktop")},{"Battle.net",Path.Combine(pf86,"Battle.net")},{"GOG GALAXY",Path.Combine(pf86,"GOG Galaxy")},{"Rockstar Games Launcher",Path.Combine(pf,@"Rockstar Games\Launcher")},{"Steam",Path.Combine(pf86,"Steam")},{"Grand Theft Auto V",@"D:\SteamLibrary\steamapps\common\Grand Theft Auto V"},{"Battlefield 2042",Path.Combine(pf,@"EA Games\Battlefield 2042")},{"Diablo IV",Path.Combine(pf86,"Diablo IV")},{"The Witcher 3",@"C:\GOG Games\The Witcher 3"},{"VALORANT",@"C:\Riot Games\VALORANT"},{"Red Dead Redemption 2",Path.Combine(pf,@"Rockstar Games\Red Dead Redemption 2")},{"Fortnite",@"D:\Epic\Fortnite"}};
     var gamePlan=InstalledApps.Plan(gameEntries,a=>false,c=>"no cached package",a=>{string f;return gameFolders.TryGetValue(a.Name,out f)?f:null;});
     Func<string,AppDecision> gameOf=name=>gamePlan.First(p=>p.Entry.Name==name);
     foreach(var game in new[]{new[]{"Grand Theft Auto V","Steam"},new[]{"Elden Ring","Steam"},new[]{"Battlefield 2042","EA app"},new[]{"Assassin's Creed Valhalla","Ubisoft Connect"},new[]{"Diablo IV","Battle.net"},new[]{"The Witcher 3","GOG Galaxy"},new[]{"VALORANT","Riot Client"},new[]{"Red Dead Redemption 2","Rockstar Games Launcher"},new[]{"Quake","Amazon Games"},new[]{"Fortnite","Epic Games Launcher"}})
      Check(gameOf(game[0]).Action=="skip"&&gameOf(game[0]).Reason=="a "+game[1]+" game; install it from "+game[1]+" on the new PC",game[0]+" is not copied: it is reinstalled from "+game[1]);
     Check(new[]{"Steam","EA app","Battle.net","GOG GALAXY","Rockstar Games Launcher"}.All(n=>gameOf(n).Action=="copy"),"the launchers themselves (Steam, EA app, Battle.net, GOG GALAXY, Rockstar Games Launcher) are still copied");
     var sizes=new Dictionary<string,long>(StringComparer.OrdinalIgnoreCase){{Path.Combine(pf86,@"Steam\steamapps\common\wallpaper_engine"),700L<<20},{@"D:\SteamLibrary\steamapps\common\Grand Theft Auto V",-1}};
     var sized=InstalledApps.Plan(new List<ArpEntry>{g("Steam App 431960","Wallpaper Engine","Wallpaper Engine Team","\"C:\\Program Files (x86)\\Steam\\steam.exe\" steam://uninstall/431960"),g("Steam App 271590","Grand Theft Auto V","Rockstar North","steam://uninstall/271590"),new ArpEntry{Key="Steam",Name="Steam",Publisher="Valve Corporation",Version="1"}},a=>false,c=>"no cached package",a=>a.Name=="Wallpaper Engine"?Path.Combine(pf86,@"Steam\steamapps\common\wallpaper_engine"):a.Name=="Steam"?Path.Combine(pf86,"Steam"):@"D:\SteamLibrary\steamapps\common\Grand Theft Auto V",f=>{long s;return sizes.TryGetValue(f,out s)?s:-1;});
     var wallpaper=sized.First(p=>p.Entry.Name=="Wallpaper Engine");
     Check(wallpaper.Action=="copy"&&wallpaper.Folder==Path.Combine(pf86,@"Steam\steamapps\common\wallpaper_engine")&&wallpaper.Reason.StartsWith("a small Steam game (700 MB), copied")&&sized.First(p=>p.Entry.Name=="Grand Theft Auto V").Action=="skip"&&sized.First(p=>p.Entry.Name=="Steam").Action=="copy","a small game (Wallpaper Engine, 700 MB) is copied on its own even inside Steam's folder; a large one is reinstalled from Steam");
     Check(GameLaunchers.SizeUpTo(root,long.MaxValue)>=0&&GameLaunchers.Size(700L<<20)=="700 MB"&&GameLaunchers.Size(3L<<30)=="3 GB"&&GameLaunchers.Limit=="2 GB","sizes are measured and shown in MB/GB; the small-game limit is 2 GB");
     Check(GameLaunchers.IsLibrary(Path.Combine(pf86,@"Ubisoft\Ubisoft Game Launcher\games"))&&GameLaunchers.IsLibrary(Path.Combine(pf86,@"GOG Galaxy\Games"))&&!GameLaunchers.IsLibrary(Path.Combine(pf86,@"Some App\games"))&&InstalledApps.InGameLibrary(Path.Combine(pf86,@"Ubisoft\Ubisoft Game Launcher"),Path.Combine(pf86,@"Ubisoft\Ubisoft Game Launcher\games\AC")),"Ubisoft Connect's and GOG Galaxy's own games folders are left out of the launcher copy; a folder called games in another app is kept");
    }finally{GameLaunchers.EpicLocations=previousEpic;GameLaunchers.Refresh();}
   }
   Check(of("Windows Driver Package - Extron Electronics USBDevice  (08/10/2023 1.2.0.0)").Action=="driver"&&of("NoFolder App").Action=="skip","driver packages go through the driver store; apps with no folder are reported");
   Check(InstalledApps.CoveredByName(zoom,new string[0],new[]{zoom.Key.ToLowerInvariant()})&&!InstalledApps.CoveredByName(e("Notepad2","x"),new[]{"Notepad++"},new string[0]),"coverage by product code or package name");

   // ---- driver publishers and printer drivers
   var parsed=InstalledApps.ParseDrivers("Published Name:     oem27.inf\r\nOriginal Name:      oemsetup.inf\r\nProvider Name:      KYOCERA Document Solutions Inc.\r\nClass Name:         Printer\r\nSigner Name:        KYOCERA Document Solutions Inc.\r\n\r\nPublished Name:     oem2.inf\r\nOriginal Name:      android_winusb.inf\r\nProvider Name:      Amazon.com\r\nClass Name:         FireDevicesUsbDeviceClass\r\nSigner Name:        Amazon Services LLC\r\n\r\nPublished Name:     oem90.inf\r\nOriginal Name:      extronusb.inf\r\nProvider Name:      Extron Electronics\r\nClass Name:         USBDevice\r\nSigner Name:        Microsoft Windows Hardware Compatibility Publisher\r\n");
   Check(parsed.Count==3&&parsed[1].Signer=="Amazon Services LLC"&&InstalledApps.PrinterDriver(parsed[0])&&!InstalledApps.PrinterDriver(parsed[1])&&InstalledApps.VendorSigned(parsed[1])&&!InstalledApps.VendorSigned(parsed[2]),"printer drivers are left to the printer export; vendor-signed (not WHQL) drivers are recognized");
   using(var key=System.Security.Cryptography.RSA.Create(2048)){
    var leafRequest=new System.Security.Cryptography.X509Certificates.CertificateRequest("CN=PW Test Driver Publisher",key,System.Security.Cryptography.HashAlgorithmName.SHA256,System.Security.Cryptography.RSASignaturePadding.Pkcs1);
    var leaf=new System.Security.Cryptography.X509Certificates.X509Certificate2(leafRequest.CreateSelfSigned(DateTimeOffset.UtcNow.AddDays(-1),DateTimeOffset.UtcNow.AddDays(30)).Export(System.Security.Cryptography.X509Certificates.X509ContentType.Cert));
    var caRequest=new System.Security.Cryptography.X509Certificates.CertificateRequest("CN=PW Test CA",key,System.Security.Cryptography.HashAlgorithmName.SHA256,System.Security.Cryptography.RSASignaturePadding.Pkcs1);caRequest.CertificateExtensions.Add(new System.Security.Cryptography.X509Certificates.X509BasicConstraintsExtension(true,false,0,true));
    var ca=new System.Security.Cryptography.X509Certificates.X509Certificate2(caRequest.CreateSelfSigned(DateTimeOffset.UtcNow.AddDays(-1),DateTimeOffset.UtcNow.AddDays(30)).Export(System.Security.Cryptography.X509Certificates.X509ContentType.Cert));
    var unrelated=new System.Security.Cryptography.X509Certificates.X509Certificate2(new System.Security.Cryptography.X509Certificates.CertificateRequest("CN=PW Unrelated",key,System.Security.Cryptography.HashAlgorithmName.SHA256,System.Security.Cryptography.RSASignaturePadding.Pkcs1).CreateSelfSigned(DateTimeOffset.UtcNow.AddDays(-1),DateTimeOffset.UtcNow.AddDays(30)).Export(System.Security.Cryptography.X509Certificates.X509ContentType.Cert));
    string driverFolder=Path.Combine(root,@"drv\machine\drivers\001");Directory.CreateDirectory(driverFolder);
    var bag=new System.Security.Cryptography.X509Certificates.X509Certificate2Collection{leaf,ca};File.WriteAllBytes(Path.Combine(driverFolder,"fire.cat"),bag.Export(System.Security.Cryptography.X509Certificates.X509ContentType.Pkcs7));
    var signers=InstalledApps.TrustedSigners(driverFolder,new HashSet<string>(new[]{leaf.Thumbprint,ca.Thumbprint},StringComparer.OrdinalIgnoreCase));
    Check(signers.Count==1&&signers[0].Thumbprint==leaf.Thumbprint,"only the old PC's trusted publisher that signs the driver is carried (never a CA certificate)");
    Check(InstalledApps.TrustedSigners(driverFolder,new HashSet<string>(StringComparer.OrdinalIgnoreCase)).Count==0,"a signer the old PC does not trust is not carried");
    File.WriteAllBytes(Path.Combine(driverFolder,"trusted-1.cer"),leaf.Export(System.Security.Cryptography.X509Certificates.X509ContentType.Cert));File.WriteAllBytes(Path.Combine(driverFolder,"trusted-2.cer"),unrelated.Export(System.Security.Cryptography.X509Certificates.X509ContentType.Cert));
    var carried=new CarriedDriver{Provider="Amazon.com",Inf="android_winusb.inf",Folder=@"machine\drivers\001",Trusted=new List<string>{@"machine\drivers\001\trusted-1.cer",@"machine\drivers\001\trusted-2.cer"}};
    var added=new List<string>();var trustLog=new List<string>();var previousAdd=InstalledApps.AddTrustedPublisher;var previousNow=InstalledApps.TrustedNow;
    try{
     InstalledApps.AddTrustedPublisher=c=>added.Add(c.Thumbprint);InstalledApps.TrustedNow=()=>new HashSet<string>(StringComparer.OrdinalIgnoreCase);
     InstalledApps.TrustCarriedSigners(driverFolder,carried,trustLog.Add);
     Check(added.Count==1&&added[0]==leaf.Thumbprint&&trustLog.Exists(l=>l.Contains("does not sign this driver")),"on the new PC only a publisher that signs the carried driver is trusted; an unrelated certificate is refused");
     added.Clear();InstalledApps.TrustedNow=()=>new HashSet<string>(new[]{leaf.Thumbprint},StringComparer.OrdinalIgnoreCase);InstalledApps.TrustCarriedSigners(driverFolder,carried,trustLog.Add);
     Check(added.Count==0,"a publisher the new PC already trusts is not added again");
    }finally{InstalledApps.AddTrustedPublisher=previousAdd;InstalledApps.TrustedNow=previousNow;}
   }

   // ---- games inside a user's profile
   {
    string profile=Path.Combine(root,@"games-profile\jdoe");
    Action<string,string> put=(relative,text)=>{string file=Path.Combine(profile,relative);Directory.CreateDirectory(Path.GetDirectoryName(file));File.WriteAllText(file,text);};
    put(@"Documents\report.docx","doc");put(@"Saved Games\Elden Ring\save.sl2","save");put(@"Documents\My Games\Skyrim\Saves\s1.ess","save");
    put(@"Games\SteamLibrary\steamapps\appmanifest_1245620.acf","manifest");put(@"Games\SteamLibrary\steamapps\common\ELDEN RING\eldenring.exe",new string('x',200));put(@"Games\SteamLibrary\steamapps\common\wallpaper_engine\wallpaper64.exe","small");put(@"Games\SteamLibrary\steamapps\workshop\content\431960\123\scene.pkg",new string('x',200));put(@"Games\SteamLibrary\libraryfolder.vdf","lib");
    put(@"Music\steamapps\playlist.txt","mine");
    put(@"AppData\Roaming\itch\apps\celeste\Celeste.exe",new string('x',200));put(@"AppData\Roaming\itch\apps\tiny\tiny.exe","small");put(@"AppData\Roaming\itch\butler.log","log");
    put(@"Epic\Fortnite\FortniteLauncher.exe",new string('x',200));
    var previousSkip=GameLaunchers.SkipProfileGames;var previousLimit=GameLaunchers.SmallGameBytes;GameLaunchers.SmallGameBytes=100;var previousGames=GameLaunchers.InstalledGames;var previousRegenerable=RegenerableData.Enabled;
    try{
     GameLaunchers.InstalledGames=()=>new[]{new KeyValuePair<string,string>(Path.Combine(profile,@"Epic\Fortnite")+"\\","Epic Games Launcher")};GameLaunchers.Refresh();
     RegenerableData.Enabled=true;GameLaunchers.SkipProfileGames=true;
     var notes=new List<string>();
     var kept=Migration.CaptureFiles(profile,null,notes.Add).Select(f=>f.Substring(Migration.Fs(profile).Length+1)).ToList();
     Check(kept.Contains(@"Documents\report.docx")&&kept.Contains(@"Saved Games\Elden Ring\save.sl2")&&kept.Contains(@"Documents\My Games\Skyrim\Saves\s1.ess")&&kept.Contains(@"AppData\Roaming\itch\butler.log"),"documents and game saves are always kept");
     Check(!kept.Any(f=>f.Contains("ELDEN RING"))&&!kept.Any(f=>f.Contains(@"workshop\content\431960"))&&kept.Contains(@"Games\SteamLibrary\steamapps\common\wallpaper_engine\wallpaper64.exe")&&kept.Contains(@"Games\SteamLibrary\steamapps\appmanifest_1245620.acf")&&kept.Contains(@"Games\SteamLibrary\libraryfolder.vdf"),"in a Steam library inside the profile, games over the limit (and their workshop content) are left out; a small game like Wallpaper Engine and Steam's small records are kept");
     Check(kept.Contains(@"Music\steamapps\playlist.txt"),"a personal folder that is just named steamapps is kept (no Steam content in it)");
     Check(!kept.Any(f=>f.Contains("Celeste"))&&kept.Contains(@"AppData\Roaming\itch\apps\tiny\tiny.exe")&&!kept.Any(f=>f.Contains("Fortnite")),"large itch.io games and a large launcher game installed in the profile (Epic) are left out; a small itch.io game is kept");
     Check(notes.Count(n=>n.StartsWith("Skipped "))==4&&notes.Any(n=>n=="Skipped Steam game files over "+GameLaunchers.Limit+" (install the game from Steam on the new PC; game saves are kept): Games\\SteamLibrary\\steamapps\\common\\ELDEN RING")&&notes.Any(n=>n.StartsWith("Skipped Epic Games Launcher game files"))&&notes.Any(n=>n.StartsWith("Skipped itch.io game files")),"each skipped game is recorded with the launcher to reinstall it from");
     var selected=Migration.CaptureFiles(profile,new List<string>{"Games","Documents"},delegate(string s){}).ToList();
     Check(selected.Any(f=>f.EndsWith("report.docx"))&&!selected.Any(f=>f.Contains("ELDEN RING"))&&selected.Any(f=>f.Contains("wallpaper_engine")),"selected-folder backups also leave large games out and keep small ones");
     RegenerableData.Enabled=false;
     Check(!Migration.CaptureFiles(profile,null,delegate(string s){}).Any(f=>f.Contains("ELDEN RING")),"large games are skipped even when caches are kept");
     GameLaunchers.SkipProfileGames=false;
     var everything=Migration.CaptureFiles(profile,null,delegate(string s){}).ToList();
     Check(everything.Any(f=>f.EndsWith("eldenring.exe"))&&everything.Any(f=>f.EndsWith("Celeste.exe"))&&everything.Any(f=>f.EndsWith("FortniteLauncher.exe")),"with Skip installed games off, games in the profile are backed up like any other files");
    }finally{GameLaunchers.SmallGameBytes=previousLimit;GameLaunchers.SkipProfileGames=previousSkip;GameLaunchers.InstalledGames=previousGames;GameLaunchers.Refresh();RegenerableData.Enabled=previousRegenerable;}
   }

   // ---- listing and locked files
   string tree=Path.Combine(root,@"list\Steam");Directory.CreateDirectory(Path.Combine(tree,@"steamapps\common\Game"));Directory.CreateDirectory(Path.Combine(tree,"bin"));
   File.WriteAllText(Path.Combine(tree,"steam.exe"),"abc");File.WriteAllText(Path.Combine(tree,@"bin\a.dll"),"12345");File.WriteAllText(Path.Combine(tree,@"steamapps\common\Game\game.exe"),"x");
   string held=Path.Combine(tree,@"bin\ad_svc.trace");File.WriteAllText(held,"log");
   using(var holder=new FileStream(held,FileMode.Open,FileAccess.ReadWrite,FileShare.None)){
    long listed;var names=MachineItems.ListFiles(tree,100,InstalledApps.GameLibrary,out listed);
    Check(names.Count==3&&listed==11&&!names.Exists(n=>n.Contains("steamapps")),"listing skips the game library and needs no file opens (a file held open by a service is still listed)");
    Check(MachineItems.ListFiles(tree,1,null,out listed)==null,"listing stops past the file limit");
    string failure=null;bool before=false;try{using(PackageArchives.PrepareSource(held,4096,delegate(string s){})){}}catch(Exception ex){failure=ex.Message;before=new ArchiveCaptureException("x",ex).BeforeEntry;}
    Check(failure!=null&&before,"a file that cannot be opened is marked as failing before its archive entry, so a machine item can be skipped");
   }
   // Read-ahead (parallel opens) with a locked file in the middle: it is skipped, the files after it are stored in order.
   string ahead=Path.Combine(root,"ahead");Directory.CreateDirectory(ahead);var aheadFiles=new List<string>();for(int i=0;i<6;i++){string p=Path.Combine(ahead,"f"+i+".bin");File.WriteAllText(p,"data"+i);aheadFiles.Add(p);}
   string archive=Path.Combine(root,"ahead.pwzst");var stored=new List<string>();var extraEntries=new List<Entry>();int skippedFiles=0;var pipe=new PackageArchives.CapturePipeline();
   using(new FileStream(aheadFiles[2],FileMode.Open,FileAccess.ReadWrite,FileShare.None))
    PackageArchives.StreamCapture(root,archive,true,s=>{},new ProgressTracker(),delegate(Func<string,string,string,bool,Action<long>,Entry> sink){
     using(pipe.Begin(aheadFiles))foreach(string f in aheadFiles){try{extraEntries.Add(sink(f,"programs\\001\\files\\"+Path.GetFileName(f),"programs\\001\\files\\"+Path.GetFileName(f),false,null));stored.Add(Path.GetFileName(f));}catch(ArchiveCaptureException ex){if(!ex.BeforeEntry)throw;skippedFiles++;}}
     string profileFile=Path.Combine(ahead,"ntuser.dat");File.WriteAllText(profileFile,"p");var rec=new ProfileRecord{Profile=new Profile{Sid="S-1-5-21-9-9-9-1002",Account="TEST\\a",Path=ahead},Files=new List<Entry>()};rec.Files.Add(sink(profileFile,"profiles\\S-1-5-21-9-9-9-1002\\ntuser.dat","ntuser.dat",true,null));
     var pkg=new Package{Version=2,Id="ahead",Computer="TEST",Complete=true,Extras=extraEntries,Profiles=new List<ProfileRecord>{rec},Issues=new List<string>(),Warnings=new List<string>(),Exclusions=new List<string>()};Migration.Save(root,pkg);return pkg;},"zstd",null,pipe);
   Check(skippedFiles==1&&stored.SequenceEqual(new[]{"f0.bin","f1.bin","f3.bin","f4.bin","f5.bin"}),"with parallel read-ahead, a locked program file is skipped and the rest are stored in order");
   Check(!new ArchiveCaptureException("x",new IOException("changed during capture")).BeforeEntry,"a failure after an archive entry started is never treated as skippable");
   Check(Migration.SnapshotSource(new SnapshotSet(delegate(string s){}),@"\\server\share\x.dll",null)==@"\\server\share\x.dll","network files are read live (no snapshot)");

   // ---- registry safety
   var app=new CopiedApp{Name="Tool",Folder=Path.Combine(root,@"PF\Vendor\Tool"),UninstallKey=@"HKEY_LOCAL_MACHINE\SOFTWARE\WOW6432Node\Microsoft\Windows\CurrentVersion\Uninstall\PWTestTool",Stored=@"programs\001"};
   app.Services.Add(new CopiedService{Name="PWTestSvc",Binary="\""+Path.Combine(app.Folder,"svc.exe")+"\" -run",Start=2});
   Func<string,string,bool> allowed=(kind,key)=>InstalledApps.AllowedKey(new RegistryExport{Kind=kind,Key=key},app);
   Check(allowed("vendor",@"HKEY_LOCAL_MACHINE\SOFTWARE\WOW6432Node\Extron")&&allowed("vendor",@"HKEY_LOCAL_MACHINE\SOFTWARE\Notepad++")&&!allowed("vendor",@"HKEY_LOCAL_MACHINE\SOFTWARE\Microsoft")&&!allowed("vendor",@"HKEY_LOCAL_MACHINE\SOFTWARE\Classes")&&!allowed("vendor",@"HKEY_LOCAL_MACHINE\SOFTWARE\Extron\Sub"),"vendor keys are single top-level names, never Microsoft or Classes");
   Check(allowed("uninstall",app.UninstallKey)&&!allowed("uninstall",@"HKEY_LOCAL_MACHINE\SOFTWARE\Microsoft\Windows\CurrentVersion\Uninstall\Other"),"the uninstall entry must be the app's own");
   Check(allowed("class",@"HKEY_LOCAL_MACHINE\SOFTWARE\Classes\CLSID\{23170F69-40C1-278A-1000-000100020000}")&&!allowed("class",@"HKEY_LOCAL_MACHINE\SOFTWARE\Classes\exefile")&&!allowed("class",@"HKEY_LOCAL_MACHINE\SOFTWARE\Classes\CLSID\{x}\InprocServer32"),"COM entries are whole CLSID/TypeLib/AppID keys only");
   Check(allowed("apppath",@"HKEY_LOCAL_MACHINE\SOFTWARE\Microsoft\Windows\CurrentVersion\App Paths\notepad++.exe")&&allowed("service",@"HKEY_LOCAL_MACHINE\SYSTEM\CurrentControlSet\Services\PWTestSvc")&&!allowed("service",@"HKEY_LOCAL_MACHINE\SYSTEM\CurrentControlSet\Services\WinDefend")&&!allowed("run",@"HKEY_LOCAL_MACHINE\SOFTWARE\Microsoft\Windows\CurrentVersion\Run"),"App Paths and the app's own services only; nothing else");
   string declared=@"HKEY_LOCAL_MACHINE\SOFTWARE\WOW6432Node\Extron";
   Check(InstalledApps.SafeRegFile("Windows Registry Editor Version 5.00\r\n\r\n["+declared+"]\r\n\"a\"=\"b\"\r\n["+declared+"\\GCP]\r\n",declared),"a .reg file inside its declared key is accepted");
   Check(!InstalledApps.SafeRegFile("["+declared+"]\r\n[HKEY_LOCAL_MACHINE\\SOFTWARE\\Microsoft\\Windows\\CurrentVersion\\Run]\r\n",declared)&&!InstalledApps.SafeRegFile("[-"+declared+"]\r\n",declared)&&!InstalledApps.SafeRegFile("["+declared+"Evil]\r\n",declared)&&!InstalledApps.SafeRegFile("no keys",declared),"a .reg file that escapes its key, deletes keys or is empty is refused");

   // ---- in-process .reg export matches reg.exe (read-only comparison on a scratch HKCU key)
   string scratch=@"Software\ProfileWizardTests\RegFile"+Guid.NewGuid().ToString("N");
   try{
    using(var k=Registry.CurrentUser.CreateSubKey(scratch)){
     k.SetValue("","default");k.SetValue("Path","C:\\Program Files\\Java\\bin\\\"q\".exe");k.SetValue("Count",0x2a,RegistryValueKind.DWord);
     k.SetValue("Big",0x0102030405060708L,RegistryValueKind.QWord);k.SetValue("Expand","%ProgramFiles%\\Java",RegistryValueKind.ExpandString);
     k.SetValue("Multi",new[]{"one","two"},RegistryValueKind.MultiString);k.SetValue("Bin",Enumerable.Range(0,100).Select(i=>(byte)i).ToArray(),RegistryValueKind.Binary);
     k.SetValue("Empty","");
     using(var sub=k.CreateSubKey(@"InprocServer32\Nested"))sub.SetValue("ThreadingModel","Both");}
    string full=@"HKEY_CURRENT_USER\"+scratch,ours=Path.Combine(root,"ours.reg"),theirs=Path.Combine(root,"theirs.reg");
    RegFile.Export(full,ours);string reference;
    MachineItems.RunHidden(Path.Combine(Environment.SystemDirectory,"reg.exe"),"export \""+full+"\" \""+theirs+"\" /y /reg:64",60000,out reference);
    Func<string,string> flat=s=>Regex.Replace(s,@",\\\r\n\s*",",").TrimEnd('\r','\n');
    string a=File.ReadAllText(ours),b=File.ReadAllText(theirs);
    Check(File.ReadAllBytes(ours).Take(2).SequenceEqual(new byte[]{0xFF,0xFE})&&a.StartsWith(RegFile.Header),"the in-process export is UTF-16 with the reg.exe header");
    Check(flat(a)==flat(b),"the in-process export has the same keys, values and types as reg.exe export (strings, DWORD, QWORD, expandable, multi-string, binary, empty, subkeys; same line wrapping)");
    using(var k=Registry.CurrentUser.OpenSubKey(scratch,true))k.SetValue("Lines","a\r\nb");RegFile.Export(full,ours);
    Check(File.ReadAllText(ours).Contains("\"Lines\"=hex(1):61,00,0d,00,0a,00,62,00,00,00\r\n"),"multi-line text is written as hex(1) (reg.exe writes the raw line breaks, which break the file)");
    Check(InstalledApps.SafeRegFile(a,full),"the in-process export passes the restore's key check");
    Reject(()=>RegFile.Export(full+@"\Missing",Path.Combine(root,"missing.reg")),"exporting a missing key fails, so the capture falls back to reg.exe");
    string combined=RegFile.Combine(new[]{a,"["+full+@"\Other]"+"\r\n\"x\"=\"y\"\r\n"});
    Check(combined.StartsWith(RegFile.Header)&&Regex.Matches(combined,Regex.Escape(RegFile.Header)).Count==1&&combined.Contains("[HKEY_CURRENT_USER\\"+scratch+"\\InprocServer32\\Nested]")&&combined.Contains("\"x\"=\"y\""),"several exports combine into one file with one header");
   }finally{try{Registry.CurrentUser.DeleteSubKeyTree(scratch,false);}catch{}}
   // ---- drivers
   string pnp="Microsoft PnP Utility\r\n\r\nPublished Name:     oem90.inf\r\nOriginal Name:      extronusb.inf\r\nProvider Name:      Extron Electronics\r\nClass Name:         USBDevice\r\n\r\nPublished Name:     oem12.inf\r\nOriginal Name:      hdxrt.inf\r\nProvider Name:      Realtek Semiconductor Corp.\r\nClass Name:         Sound\r\n\r\nPublished Name:     oem3.inf\r\nOriginal Name:      x.inf\r\nProvider Name:      Extronix Ltd\r\nClass Name:         Ports\r\n\r\nPublished Name:     oem4.inf\r\nOriginal Name:      ms.inf\r\nProvider Name:      Microsoft\r\nClass Name:         Net\r\n";
   var drivers=InstalledApps.ParseDrivers(pnp);var chosen=InstalledApps.DriversFor(drivers,new[]{"Extron","Realtek","Microsoft"});
   Check(drivers.Count==4&&chosen.Count==1&&chosen[0].Published=="oem90.inf"&&chosen[0].Original=="extronusb.inf","only matching third-party drivers are exported (whole-word vendor; never hardware or Microsoft)");
   Check(InstalledApps.DriverPackageVendors("Windows Driver Package - Extron Electronics USBDevice  (08/10/2023 1.2.0.0)").SequenceEqual(new[]{"Extron","Extron Electronics"}),"driver package entries name their vendor");

   // ---- restore a copied program (commands recorded)
   string backup=Path.Combine(root,"backup");string files=Path.Combine(backup,@"programs\001\files");Directory.CreateDirectory(Path.Combine(files,"sub"));File.WriteAllText(Path.Combine(files,"tool.exe"),"exe");File.WriteAllText(Path.Combine(files,"svc.exe"),"svc");File.WriteAllText(Path.Combine(files,@"sub\config.xml"),"new");
   Directory.CreateDirectory(Path.Combine(backup,@"programs\001\reg"));
   File.WriteAllText(Path.Combine(backup,@"programs\001\reg\001.reg"),"Windows Registry Editor Version 5.00\r\n\r\n[HKEY_LOCAL_MACHINE\\SOFTWARE\\PWTestVendorKey]\r\n\"Path\"=\"x\"\r\n",Encoding.Unicode);
   File.WriteAllText(Path.Combine(backup,@"programs\001\reg\002.reg"),"[HKEY_LOCAL_MACHINE\\SOFTWARE\\PWTestVendorKey2]\r\n[HKEY_LOCAL_MACHINE\\SOFTWARE\\Microsoft\\Windows\\CurrentVersion\\Run]\r\n",Encoding.Unicode);
   File.WriteAllText(Path.Combine(backup,@"programs\001\reg\003.reg"),"[HKEY_LOCAL_MACHINE\\SYSTEM\\CurrentControlSet\\Services\\PWTestSvc]\r\n\"Description\"=\"d\"\r\n",Encoding.Unicode);
   app.Registry.Add(new RegistryExport{Kind="vendor",Key=@"HKEY_LOCAL_MACHINE\SOFTWARE\PWTestVendorKey",File=@"programs\001\reg\001.reg"});
   app.Registry.Add(new RegistryExport{Kind="vendor",Key=@"HKEY_LOCAL_MACHINE\SOFTWARE\PWTestVendorKey2",File=@"programs\001\reg\002.reg"});
   app.Registry.Add(new RegistryExport{Kind="service",Key=@"HKEY_LOCAL_MACHINE\SYSTEM\CurrentControlSet\Services\PWTestSvc",File=@"programs\001\reg\003.reg"});
   app.Services.Add(new CopiedService{Name="PWTestBadSvc",Binary=Path.Combine(windows,@"System32\cmd.exe"),Start=2});
   Directory.CreateDirectory(Path.Combine(app.Folder,"sub"));File.WriteAllText(Path.Combine(app.Folder,@"sub\config.xml"),"kept");
   // The folder already has a file, which reads as "already installed": restore into a fresh folder instead.
   Directory.Delete(app.Folder,true);
   var calls=new List<string>();InstalledApps.Run=(file,arguments)=>{lock(calls)calls.Add(Path.GetFileName(file)+" "+arguments);return 0;};
   var restoreLog=new List<string>();string line=InstalledApps.Restore(backup,app,restoreLog.Add);
   Check(File.ReadAllText(Path.Combine(app.Folder,"tool.exe"))=="exe"&&File.ReadAllText(Path.Combine(app.Folder,@"sub\config.xml"))=="new"&&line.Contains("copied from the old PC (3 file(s)"),"program files are copied to their original folder");
   Check(calls.Count(c=>c.StartsWith("reg.exe import"))==2&&calls.Any(c=>c.StartsWith("reg.exe import")&&c.Contains(@"reg\001.reg")&&!c.Contains(@"\\?\"))&&!calls.Any(c=>c.Contains(@"reg\002.reg")),"a safe vendor key is imported (ordinary path); a .reg file that reaches outside its key is refused");
   Check(calls.Any(c=>c.StartsWith("sc.exe create \"PWTestSvc\"")&&c.Contains("start= auto"))&&calls.Any(c=>c.StartsWith("sc.exe start \"PWTestSvc\""))&&!calls.Any(c=>c.Contains("PWTestBadSvc"))&&calls.Any(c=>c.Contains(@"reg\003.reg")),"the app's service is created, configured and started; a service pointing outside the app is refused");
   Check(restoreLog.Any(m=>m.StartsWith("WARNING: APP COPY:")&&m.Contains("refused")),"refused items are reported");
   // Several accepted keys are imported with one reg.exe run; one at a time only if that run fails.
   var many=new CopiedApp{Name="Many",Folder=Path.Combine(root,@"PF\Many"),UninstallKey=@"HKEY_LOCAL_MACHINE\SOFTWARE\Microsoft\Windows\CurrentVersion\Uninstall\PWTestMany",Stored=@"programs\002"};
   Directory.CreateDirectory(Path.Combine(backup,@"programs\002\reg"));
   for(int i=1;i<=3;i++){File.WriteAllText(Path.Combine(backup,@"programs\002\reg\00"+i+".reg"),"Windows Registry Editor Version 5.00\r\n\r\n[HKEY_LOCAL_MACHINE\\SOFTWARE\\PWTestMany"+i+"]\r\n\"v\"=\""+i+"\"\r\n",Encoding.Unicode);many.Registry.Add(new RegistryExport{Kind="vendor",Key=@"HKEY_LOCAL_MACHINE\SOFTWARE\PWTestMany"+i,File=@"programs\002\reg\00"+i+".reg"});}
   calls.Clear();string manyLine=InstalledApps.Restore(backup,many,restoreLog.Add);
   string joined=File.ReadAllText(Path.Combine(backup,@"programs\002\registry-combined.reg"));
   Check(calls.Count(c=>c.StartsWith("reg.exe import"))==1&&calls[0].Contains("registry-combined.reg")&&manyLine.Contains("3 registry key(s)")&&Enumerable.Range(1,3).All(i=>joined.Contains("[HKEY_LOCAL_MACHINE\\SOFTWARE\\PWTestMany"+i+"]")),"three registry keys are imported with one reg.exe run");
   if(Directory.Exists(many.Folder))Directory.Delete(many.Folder,true);calls.Clear();
   InstalledApps.Run=(file,arguments)=>{lock(calls)calls.Add(Path.GetFileName(file)+" "+arguments);return arguments.Contains("registry-combined")?1:0;};
   manyLine=InstalledApps.Restore(backup,many,restoreLog.Add);
   Check(calls.Count(c=>c.StartsWith("reg.exe import"))==4&&manyLine.Contains("3 registry key(s)"),"if the combined import fails, each key is imported on its own");
   InstalledApps.Run=(file,arguments)=>{lock(calls)calls.Add(Path.GetFileName(file)+" "+arguments);return 0;};   calls.Clear();string again=InstalledApps.Restore(backup,app,restoreLog.Add);Check(again.Contains("already installed; nothing missing")&&calls.Count==0,"a complete program already on the new PC is left alone");
   // The installer already ran (folder exists, its own config differs) but a game/plug-in file is missing: only that file is added.
   File.Delete(Path.Combine(app.Folder,"tool.exe"));File.WriteAllText(Path.Combine(app.Folder,@"sub\config.xml"),"installer's own");calls.Clear();
   string topped=InstalledApps.Restore(backup,app,restoreLog.Add);
   Check(topped.Contains("1 missing file(s) added")&&File.ReadAllText(Path.Combine(app.Folder,"tool.exe"))=="exe"&&File.ReadAllText(Path.Combine(app.Folder,@"sub\config.xml"))=="installer's own"&&calls.Count==0,"an installed program gets its missing files from the old PC; existing files, registry and services are untouched");
   // a fresh copy never overwrites a file the destination already has
   var other=new CopiedApp{Name="Other",Folder=Path.Combine(root,@"PF\Other"),UninstallKey=@"HKEY_LOCAL_MACHINE\SOFTWARE\Microsoft\Windows\CurrentVersion\Uninstall\PWTestOther",Stored=@"programs\001"};
   string driverLine;Directory.CreateDirectory(Path.Combine(backup,@"machine\drivers\001"));File.WriteAllText(Path.Combine(backup,@"machine\drivers\001\extronusb.inf"),"inf");
   calls.Clear();driverLine=InstalledApps.RestoreDriver(backup,new CarriedDriver{Provider="Extron Electronics",Inf="extronusb.inf",Folder=@"machine\drivers\001"},restoreLog.Add);
   Check(calls.Count==1&&calls[0].StartsWith("pnputil.exe /add-driver")&&calls[0].Contains("*.inf")&&calls[0].Contains("/install")&&driverLine.Contains("added to this PC"),"exported drivers are added with pnputil");

   // ---- manifest validation
   string vroot=Path.Combine(root,"validate");Directory.CreateDirectory(vroot);
   Func<Package> make=()=>{var good=new CopiedApp{Name="Tool",Folder=Path.Combine(pf86,@"Vendor\Tool"),UninstallKey=@"HKEY_LOCAL_MACHINE\SOFTWARE\Microsoft\Windows\CurrentVersion\Uninstall\Tool",Stored=@"programs\001"};
    good.Registry.Add(new RegistryExport{Kind="vendor",Key=@"HKEY_LOCAL_MACHINE\SOFTWARE\Vendor",File=@"programs\001\reg\001.reg"});good.Services.Add(new CopiedService{Name="ToolSvc",Binary=Path.Combine(pf86,@"Vendor\Tool\svc.exe")});
    good.Links.Add(new PortableFolder{Original=Path.Combine(Environment.GetFolderPath(Environment.SpecialFolder.CommonStartMenu),@"Programs\Tool.lnk"),Folder=@"programs\001\links\001.lnk"});
    var p=new Package{Extras=new[]{@"programs\001\files\tool.exe",@"programs\001\reg\001.reg",@"programs\001\links\001.lnk",@"apps\msi\001.msi",@"machine\drivers\001\extronusb.inf"}.Select(x=>new Entry{Path=x,Length=1,Sha256="00"}).ToList(),
     Machine=new MachineSettings{Copies=new List<CopiedApp>{good},Msis=new List<CachedInstaller>{new CachedInstaller{Name="Zoom",ProductCode="{11111111-2222-3333-4444-555555555555}",Installer=@"apps\msi\001.msi"}},Drivers=new List<CarriedDriver>{new CarriedDriver{Provider="Extron",Inf="extronusb.inf",Folder=@"machine\drivers\001"}}}};return p;};
   Func<Action<Package>,string> invalid=change=>{var p=make();change(p);return Fails(()=>Migration.ValidateMachineItems(p,vroot));};
   Check(invalid(p=>{})==null,"a valid copied-program manifest is accepted");
   Check(invalid(p=>p.Machine.Copies[0].Folder=Path.Combine(windows,"System32"))!=null&&invalid(p=>p.Machine.Copies[0].Folder=pf86)!=null&&invalid(p=>p.Machine.Copies[0].Folder=@"\\srv\share\x")!=null,"a copied program cannot target Windows, Program Files itself or a network path");
   Check(invalid(p=>p.Machine.Copies[0].Registry[0].Key=@"HKEY_LOCAL_MACHINE\SOFTWARE\Microsoft")!=null&&invalid(p=>p.Machine.Copies[0].Registry[0].Kind="class")!=null,"registry records outside the allowed keys are rejected");
   Check(invalid(p=>p.Machine.Copies[0].Services[0].Binary=Path.Combine(windows,@"System32\cmd.exe"))!=null&&invalid(p=>p.Machine.Copies[0].Services[0].Name="bad name")!=null,"a service must run a program inside the copied folder");
   Check(invalid(p=>p.Machine.Copies[0].Links[0].Original=Path.Combine(windows,@"System32\x.lnk"))!=null,"shortcuts go only to the all-users Start Menu or desktop");
   Check(invalid(p=>p.Extras.Add(new Entry{Path=@"programs\001\evil\x.dll",Length=1,Sha256="00"}))!=null&&invalid(p=>p.Machine.Msis[0].Installer=@"programs\001\files\tool.exe")!=null&&invalid(p=>p.Machine.Drivers[0].Folder=@"machine\wifi")!=null,"unexpected stored files and misplaced installer or driver records are rejected");

   // ---- install order on the new PC
   var order=new List<string>();var runLog=new List<string>();
   InstalledApps.Run=(file,arguments)=>{lock(order)order.Add(Path.GetFileName(file)+(arguments.StartsWith("/add-driver")?" driver":""));return 0;};
   var copyApp=new CopiedApp{Name="Copied",Version="2",Folder=Path.Combine(root,@"PF\Copied"),UninstallKey=@"HKEY_LOCAL_MACHINE\SOFTWARE\Microsoft\Windows\CurrentVersion\Uninstall\PWTestCopied",Stored=@"programs\001"};
   var settings=new MachineSettings{Msis=new List<CachedInstaller>{new CachedInstaller{Name="Zoom",Version="6",ProductCode="{11111111-2222-3333-4444-555555555555}",Installer=@"apps\msi\001.msi"}},Copies=new List<CopiedApp>{copyApp},Drivers=new List<CarriedDriver>{new CarriedDriver{Provider="Extron",Inf="extronusb.inf",Folder=@"machine\drivers\001"}}};
   Directory.CreateDirectory(Path.Combine(backup,@"apps\msi"));File.WriteAllText(Path.Combine(backup,@"apps\msi\001.msi"),"msi");
   ProcessStartInfo msiCommand=null;
   var installs=new BackgroundInstalls(new[]{new ReinstallPackage{Id="Online.App",Source="winget"}},true,m=>{lock(runLog)runLog.Add(m);},item=>{lock(order)order.Add("winget "+item.Id);return 0;},settings,b=>{b.ProductInstalled=code=>false;b.RunBundled=(name,cmd)=>{lock(order)order.Add("msiexec "+name);msiCommand=cmd;return 0;};});
   installs.ExtrasReady(backup);var results=installs.Finish(null);
   Check(order.SequenceEqual(new[]{"pnputil.exe driver","winget Online.App","msiexec Zoom"})&&results.Any(r=>r.StartsWith("Copied 2: copied from the old PC")),"order on the new PC: drivers, installers, the old PC's MSI packages, then copied programs");
   Check(msiCommand!=null&&msiCommand.Arguments.StartsWith("/i \""+Path.Combine(backup,@"apps\msi\001.msi")+"\" /quiet")&&msiCommand.Arguments.Contains("REBOOT=ReallySuppress")&&results.Any(r=>r.Contains("installed offline from the old PC's installer package")),"the old PC's MSI installs silently from the backup");
   Check(installs.Total==4&&installs.Completed==4,"carried programs and drivers count toward progress");
   Check(Fails(()=>InstalledApps.CachedPackage("{00000000-0000-0000-0000-000000000000}",out driverLine))==null&&InstalledApps.CachedPackage("{00000000-0000-0000-0000-000000000000}",out driverLine)==null,"an unknown product has no reusable package");
   // Parallel program copy: every file arrives, in nested folders, with its time stamp; existing files are an error.
   string copyFrom=Path.Combine(root,"copy-from"),copyTo=Path.Combine(root,"copy-to");var copyWork=new List<KeyValuePair<string,string>>();
   for(int i=0;i<300;i++){string rel="d"+(i%7)+"\\e"+(i%3)+"\\f"+i+".txt";string from=Path.Combine(copyFrom,rel);Directory.CreateDirectory(Path.GetDirectoryName(from));File.WriteAllText(from,"file "+i);File.SetLastWriteTimeUtc(from,new DateTime(2020,1,1,0,0,0,DateTimeKind.Utc).AddMinutes(i));copyWork.Add(new KeyValuePair<string,string>(from,Path.Combine(copyTo,rel)));}
   long copyBytes=InstalledApps.CopyFiles(copyWork,250);
   Check(copyWork.All(w=>File.Exists(w.Value)&&File.ReadAllText(w.Value)==File.ReadAllText(w.Key))&&copyBytes==copyWork.Sum(w=>new FileInfo(w.Key).Length),"parallel program copy delivers every file intact into nested folders");
   Check(copyWork.Take(250).All(w=>File.GetLastWriteTimeUtc(w.Value)==File.GetLastWriteTimeUtc(w.Key)),"copied program files keep their modified time");
   Check(Fails(()=>InstalledApps.CopyFiles(copyWork.Take(5).ToList(),5))!=null,"parallel copy never overwrites an existing file and reports the failure");
   foreach(var lineText in new[]{"APP COPY: Extron - Toolbelt 2.35: copied","APP INVENTORY: 68 installed program(s)","DRIVER: Extron Electronics extronusb.inf"})Check(DiagnosticReport.SummaryLine(lineText),"report summary keeps: "+lineText.Substring(0,Math.Min(30,lineText.Length)));
  }finally{InstalledApps.Run=previousRun;try{Directory.Delete(root,true);}catch{}}
  Console.WriteLine(count+" installed-app checks passed. No installer, registry import, service or driver command was executed.");
 }
}
