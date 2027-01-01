using System;using System.IO;using System.Linq;using System.Collections.Generic;using System.Security.Principal;using System.Windows.Forms;using Microsoft.Win32;using ProfileWizard;
// Entra accounts, what the next-steps page reads from the old settings, and the update check. No network, no account or
// profile changes; registry values are written only to a temporary key under HKEY_CURRENT_USER.
static class AccountAndUpdateTests {
 static int count;static void Check(bool ok,string label){if(!ok)throw new Exception("FAIL "+label);Console.WriteLine("PASS "+label);count++;}
 static string Error(Action action){try{action();return null;}catch(Exception ex){return ex.Message;}}
 [STAThread]static void Main(){Entra();Dialog();Setup();NextPage();Updates();Console.WriteLine(count+" account, next-steps and update checks passed.");}

 const string Id="73d664e4-0886-4a73-b745-c694da45ddb4",Sid="S-1-12-1-1943430372-1249052806-2496021943-3034400218",OtherSid="S-1-12-1-1-2-3-4";
 static void Entra(){
  Check(RestoreAccounts.EntraSid(Id)==Sid&&RestoreAccounts.EntraSid(" {"+Id.ToUpperInvariant()+"} ")==Sid,"an Entra object ID gives the account's Windows SID");
  Check(RestoreAccounts.EntraObjectId(Sid)==Id&&RestoreAccounts.EntraObjectId("S-1-5-21-1-2-3-1001")==null&&RestoreAccounts.EntraObjectId(null)==null,"the SID gives the object ID back; other accounts have none");
  Check(Error(()=>RestoreAccounts.EntraSid("jsmith"))!=null&&Error(()=>RestoreAccounts.EntraSid(Guid.Empty.ToString()))!=null,"a mistyped or empty object ID is refused");
  Check(!RestoreAccounts.EntraSidFormat("S-1-12-1-1-2-3")&&!RestoreAccounts.EntraSidFormat("S-1-12-1-1-2-3-4-5"),"only complete Entra user SIDs count as one");
  var translate=RestoreAccounts.TranslateName;var lookup=RestoreAccounts.LookupSid;var joined=RestoreAccounts.EntraJoined;
  try{
   RestoreAccounts.TranslateName=delegate(string name){throw new IdentityNotMappedException("unknown");};
   RestoreAccounts.LookupSid=delegate(byte[] sid,out int use){use=0;return false;};
   RestoreAccounts.EntraJoined=()=>false;
   Check((Error(()=>RestoreAccounts.UseEntra("jsmith@example.com",Id))??"").Contains("isn't joined"),"an Entra account is refused on a PC that isn't Entra-joined");
   Check(Error(()=>RestoreAccounts.Resolve(Sid))!=null,"an unknown Entra SID is refused");
   RestoreAccounts.Remember(new[]{new Profile{Account=@"AzureAD\PatDoe",Sid=OtherSid,Path=@"C:\Users\PatDoe"}});
   Check((Error(()=>RestoreAccounts.Resolve(@"AzureAD\PatDoe"))??"").Contains("isn't joined"),"a backup's own Entra account is refused too, with the reason, when the PC isn't joined");
   RestoreAccounts.EntraJoined=()=>true;
   Check(RestoreAccounts.Resolve(@"AzureAD\PatDoe")==OtherSid,"on a joined PC the backup's own Entra account keeps its identity");
   Check(Error(()=>RestoreAccounts.Resolve("S-1-12-1-9-9-9-9"))!=null,"on a joined PC an Entra SID that nobody chose is still refused");
   Check((Error(()=>RestoreAccounts.UseEntra("jsmith@example.com",""))??"").Contains("Type the object ID"),"someone who hasn't signed in here needs an object ID");
   Check(Error(()=>RestoreAccounts.UseEntra("jsmith",Id))!=null&&Error(()=>RestoreAccounts.UseEntra("j smith@example.com",Id))!=null&&Error(()=>RestoreAccounts.UseEntra(@"EXAMPLE\jsmith",Id))!=null&&Error(()=>RestoreAccounts.UseEntra("",Id))!=null,"incomplete or malformed sign-in addresses are refused");
   Check(RestoreAccounts.UseEntra(@"azuread\jsmith@example.com",Id)==@"AzureAD\jsmith@example.com"&&RestoreAccounts.Resolve(@"AzureAD\jsmith@example.com")==Sid,"a sign-in address and object ID give the account to restore into");
   RestoreAccounts.Remember(null);Check(RestoreAccounts.Resolve(@"AzureAD\jsmith@example.com")==Sid,"the chosen Entra account survives opening the next profile's page");
   RestoreAccounts.TranslateName=delegate(string name){return new SecurityIdentifier(OtherSid);};
   Check((Error(()=>RestoreAccounts.UseEntra("jsmith@example.com",Id))??"").Contains("different person"),"an object ID that doesn't match the account Windows knows is refused");
   Check(RestoreAccounts.UseEntra("PatDoe","")==@"AzureAD\PatDoe","someone who has signed in here needs no object ID");
   RestoreAccounts.TranslateName=delegate(string name){return new SecurityIdentifier("S-1-5-21-1-2-3-1001");};
   Check((Error(()=>RestoreAccounts.UseEntra("PatDoe",""))??"").Contains("not a Microsoft Entra account"),"a name Windows knows as another kind of account is refused");
  }finally{RestoreAccounts.TranslateName=translate;RestoreAccounts.LookupSid=lookup;RestoreAccounts.EntraJoined=joined;RestoreAccounts.Remember(null);}
  string folder=null;RestoreAccounts.InitializeProfile(Sid,@"AzureAD\jsmith@example.com",false,delegate(string sid,string name,System.Text.StringBuilder path,uint length){folder=name;path.Append(@"C:\Users\jsmith");return 0;});
  Check(folder=="jsmith","a new Entra profile folder is named without the address");
 }
 static void Dialog(){
  Application.EnableVisualStyles();
  var source=new Profile{Sid="S-1-5-21-1-2-3-1001",Account=@"EXAMPLE\jsmith",Path=@"C:\Users\jsmith"};var record=new ProfileRecord{Profile=source,Files=new List<Entry>{new Entry{Path="NTUSER.DAT",Length=100}}};var package=new Package{Computer="OLDPC",Profiles=new List<ProfileRecord>{record}};
  var translate=RestoreAccounts.TranslateName;var lookup=RestoreAccounts.LookupSid;var joined=RestoreAccounts.EntraJoined;
  try{
   RestoreAccounts.TranslateName=delegate(string name){throw new IdentityNotMappedException("unknown");};RestoreAccounts.LookupSid=delegate(byte[] sid,out int use){use=0;return false;};RestoreAccounts.EntraJoined=()=>true;
   using(var owner=new Form()){
    var plan=GuidedRestore.Plan(owner,package,record,new List<Profile>(),dialog=>{
     dialog.Show();Application.DoEvents();var section=dialog.Controls.Find("RestoreEntraSection",true).Single();var mode=(Button)dialog.Controls.Find("RestoreEntraAccountMode",true).Single();var account=(TextBox)dialog.Controls.Find("RestoreDestinationAccount",true).Single();
     Check(!section.Visible&&account.Text==@"EXAMPLE\jsmith","the Entra boxes stay hidden until that choice is made");
     mode.PerformClick();Application.DoEvents();Check(section.Visible&&account.Text==""&&!dialog.Controls.Find("RestorePasswordSection",true).Single().Visible,"the Entra choice asks for a sign-in address and object ID, and no password");
     Check(mode.Parent.ClientRectangle.Contains(mode.Bounds),"the Entra choice fits beside the other two");
     ((Button)dialog.Controls.Find("RestoreExistingAccountMode",true).Single()).PerformClick();Check(account.Text==@"EXAMPLE\jsmith"&&!section.Visible,"going back keeps the domain account that was typed");mode.PerformClick();
     account.Text="jsmith@example.com";((Button)dialog.AcceptButton).PerformClick();Application.DoEvents();var error=dialog.Controls.Find("RestorePlanError",true).Single();Check(error.Visible&&error.Text.Contains("object ID"),"a missing object ID is explained on the page");
     dialog.Controls.Find("RestoreEntraObjectId",true).Single().Text=Id;((Button)dialog.AcceptButton).PerformClick();dialog.Close();
    });
    Check(plan!=null&&plan.Account==@"AzureAD\jsmith@example.com"&&plan.ResolvedSid==Sid&&plan.CreateProfile&&!plan.CreateLocal&&plan.Password==null&&plan.Action=="Replace","the plan restores into the Entra account and creates no account");
    string review=GuidedRestore.ReviewText(new List<RestoreAccountPlan>{plan},package,null);
    Check(review.Contains("Entra object ID: "+Id)&&review.Contains("has not been tested on an Entra-joined PC"),"the review shows the object ID and says Entra is a preview");
    plan.ResolvedSid="S-1-5-21-1-2-3-1001";plan.Account=@"EXAMPLE\jsmith";review=GuidedRestore.ReviewText(new List<RestoreAccountPlan>{plan},package,null);Check(!review.Contains("preview")&&!review.Contains("object ID"),"other restores don't mention Entra object IDs");
   }
  }finally{RestoreAccounts.TranslateName=translate;RestoreAccounts.LookupSid=lookup;RestoreAccounts.EntraJoined=joined;RestoreAccounts.Remember(null);}
 }
 static void Setup(){
  string name=@"Software\ProfileWizard-test-"+Guid.NewGuid().ToString("N");
  try{using(var key=Registry.CurrentUser.CreateSubKey(name)){
   var empty=UserSetup.From(key);Check(empty.Drives.Count==0&&empty.DefaultPrinter==null,"a profile without mapped drives or a printer gives nothing");
   using(var h=key.CreateSubKey(@"Network\h"))h.SetValue("RemotePath",@"\\files\home");using(var s=key.CreateSubKey(@"Network\S"))s.SetValue("RemotePath",@"\\files\shared docs");using(key.CreateSubKey(@"Network\T")){}using(var bad=key.CreateSubKey(@"Network\printers"))bad.SetValue("RemotePath",@"\\x\y");
   using(var windows=key.CreateSubKey(@"Software\Microsoft\Windows NT\CurrentVersion\Windows")){
    windows.SetValue("Device","HP LaserJet M404,winspool,Ne01:");var setup=UserSetup.From(key);
    Check(setup.Drives.Count==2&&setup.Drives[0].Key=="H:"&&setup.Drives[0].Value==@"\\files\home"&&setup.Drives[1].Value==@"\\files\shared docs","mapped drives are read with their letter and address; incomplete entries are left out");
    Check(setup.DefaultPrinter=="HP LaserJet M404","the default printer's name is read");
    windows.SetValue("Device","Front Desk, 2nd floor,winspool,Ne02:");Check(UserSetup.From(key).DefaultPrinter=="Front Desk, 2nd floor","a comma in the printer's name is kept");
    foreach(string builtIn in new[]{"Microsoft Print to PDF,winspool,Ne03:","Microsoft XPS Document Writer,winspool,Ne04:","Fax,winspool,Ne05:","OneNote (Desktop),winspool,nul:"}){windows.SetValue("Device",builtIn);Check(UserSetup.From(key).DefaultPrinter==null,"not listed as a printer: "+builtIn.Split(',')[0]);}
   }
  }}finally{Registry.CurrentUser.DeleteSubKeyTree(name,false);}
  string folder=Path.Combine(Path.GetTempPath(),"pw-setup-"+Guid.NewGuid().ToString("N"));Directory.CreateDirectory(folder);
  try{
   var log=new List<string>();Check(UserSetup.Read("EXAMPLE\\jsmith",new[]{folder},log.Add)==null&&log.Count==0,"no registry file: the page just leaves these lines out");
   File.WriteAllText(Path.Combine(folder,"NTUSER.DAT"),"not a registry file");Check(UserSetup.Read("EXAMPLE\\jsmith",new[]{folder},log.Add)==null&&log.Count==1&&log[0].Contains("could not be read"),"an unreadable registry file is logged and never stops the restore");
   Check(File.ReadAllText(Path.Combine(folder,"NTUSER.DAT"))=="not a registry file"&&Directory.GetFiles(folder).Length==1,"the profile's own file is not touched");
   bool elevated;using(var identity=WindowsIdentity.GetCurrent())elevated=new WindowsPrincipal(identity).IsInRole(WindowsBuiltInRole.Administrator);
   string template=Path.Combine(Path.GetPathRoot(Environment.SystemDirectory),@"Users\Default\NTUSER.DAT");
   if(elevated&&File.Exists(template)){log.Clear();var real=UserSetup.Read("EXAMPLE\\jsmith",new[]{Path.GetDirectoryName(template)},log.Add);Check(real!=null&&real.Drives.Count==0,"a real registry file is read through a copy");}
   else Console.WriteLine("SKIP reading a real registry file needs an administrator");
  }finally{Directory.Delete(folder,true);}
 }
 static void NextPage(){
  string profile=Path.Combine(Path.GetTempPath(),"pw-page-"+Guid.NewGuid().ToString("N"));Directory.CreateDirectory(Path.Combine(profile,"Desktop"));
  try{
   var setup=new UserSetup{DefaultPrinter="HP <LaserJet>"};setup.Drives.Add(new KeyValuePair<string,string>("H:",@"\\files\home"));
   var users=new[]{new KeyValuePair<string,string>(@"AzureAD\jsmith@example.com",profile)};
   var info=NextSteps.Gather(new Package{Computer="OLD-PC"},users,new[]{"Zoom.Zoom: not installed: boom","Good.App: installer command completed","Per.User: no machine-wide installer is available"},null,null,new Dictionary<string,UserSetup>{{@"AzureAD\jsmith@example.com",setup}});
   string html=NextSteps.Html(info);
   Check(html.Contains(@"H: (\\files\home)")&&html.Contains("Map network drive"),"the page lists each mapped drive and how to add it again");
   Check(html.Contains("On the old PC it was <b>HP &lt;LaserJet&gt;</b>"),"the page names the old default printer, safely encoded");
   Check(html.Contains("Hi jsmith.")&&html.Contains("Sign in to Windows as <b>jsmith@example.com</b>"),"an Entra user is told to sign in with their address");
   Check(!html.Contains("Per.User"),"per-user apps that came with the profile aren't listed as installed or missing");
   string without=NextSteps.Html(NextSteps.Gather(new Package{Computer="OLD-PC"},users,null,null,null));Check(!without.Contains("Network drives")&&!without.Contains("On the old PC it was"),"without that information the page leaves the lines out");
   Check(info.NotInstalled.SequenceEqual(new[]{"Zoom.Zoom"}),"the failed app is on the page's list");
   NextSteps.Save(info,delegate{});string file=Path.Combine(profile,"Desktop",NextSteps.FileName);Check(File.Exists(file),"the page is saved on the desktop");
   NextSteps.Retried(info,app=>app=="Zoom.Zoom",new[]{"Zoom.Zoom: installed; restart the PC to finish"});Check(info.NotInstalled.Count==0&&info.Installed.Contains("Zoom.Zoom")&&info.Restart,"after a successful retry the app moves to the installed list");
   NextSteps.Save(info,delegate{},true);Check(!File.ReadAllText(file).Contains("Still to install"),"the saved page is updated after a retry");
   File.Delete(file);var log=new List<string>();NextSteps.Save(info,log.Add,true);Check(!File.Exists(file)&&log.Count==0,"a page the user deleted is not put back");
  }finally{Directory.Delete(profile,true);}
 }
 static void Updates(){
  Func<string,string,string,string> release=(tag,asset,url)=>"{\"tag_name\":\""+tag+"\",\"html_url\":\""+url+"\",\"assets\":["+(asset==null?"":"{\"name\":\""+asset+"\"}")+"]}";var now=new Version(1,4,0,0);string page=UpdateCheck.Page+"/tag/v1.5";
  var newer=UpdateCheck.Read(release("v1.5","ProfileWizard-1.5.zip",page),now);Check(newer.Newer&&newer.Url==page&&newer.Text.Contains("1.5")&&newer.Text.Contains("1.4"),"a newer release is offered with its page");
  Check(!UpdateCheck.Read(release("v1.4","a.zip",page),now).Newer&&UpdateCheck.Read(release("v1.4","a.zip",page),now).Text.Contains("newest"),"the same version is the newest");
  Check(!UpdateCheck.Read(release("v1.3","a.zip",page),now).Newer,"an older release is not an update");Check(UpdateCheck.Read(release("v1.10","a.zip",page),now).Newer&&UpdateCheck.Read(release("v1.4.1","a.zip",page),now).Newer,"versions compare as numbers, patch releases included");
  var withdrawn=UpdateCheck.Read(release("v1.5",null,page),now);Check(!withdrawn.Newer&&withdrawn.Url==null&&withdrawn.Text.Contains("no download"),"a release without a download is not offered");
  foreach(string url in new[]{"https://evil.example/x","https://github.com/someone/Profile-Wizard/releases/tag/v1.5","https://github.com/bcavish-kbt/Profile-Wizard/releases.evil.example","https://github.com/bcavish-kbt/Profile-Wizard/releases/tag/v1.5 calc.exe","file:///c:/x.exe"})Check(UpdateCheck.Read(release("v1.5","a.zip",url),now).Url==UpdateCheck.Page,"any other address is replaced by the project's page: "+url);
  foreach(string bad in new[]{"{}","[]","{\"tag_name\":\"latest\"}","{\"tag_name\":5}","not json"})Check(Error(()=>UpdateCheck.Read(bad,now))!=null,"an unexpected answer is an error, not an update: "+bad);
  var fetch=UpdateCheck.Fetch;try{UpdateCheck.Fetch=()=>{throw new System.Net.WebException("no connection");};var failed=UpdateCheck.Check(now);Check(!failed.Newer&&failed.Text.Contains("no connection")&&failed.Url==UpdateCheck.Page,"being offline is explained, with the page to open instead");}finally{UpdateCheck.Fetch=fetch;}
 }
}
