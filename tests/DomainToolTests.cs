using System;
using System.IO;
using System.Linq;
using System.Collections.Generic;
using ProfileWizard;
static class DomainToolTests
{
    static void Check(bool ok,string text){if(!ok)throw new Exception(text);Console.WriteLine("PASS "+text);}
    static void Reject(Action action,string text){try{action();}catch(IOException){Check(true,text);return;}throw new Exception("Expected rejection: "+text);}
    static DomainRequest Request(){return new DomainRequest {Operation="join",Domain="ad.example.org",Workgroup="WORKGROUP",ExpectedComputer="TEST-PC",ExpectedDomain="WORKGROUP",ExpectedPartOfDomain=false,Username="EXAMPLE\\fixture-admin",Password="fake-not-a-real-password!"};}
    sealed class FakeApi : IDomainApi
    {
        public string PendingName {get;set;} public uint JoinCode,SetCode,UnjoinCode;public readonly List<string> Calls=new List<string>();public uint Flags,UnjoinOptions;public string Account;
        public FakeApi(){PendingName="TEST-PC";}
        public uint SetLocalName(string name){Calls.Add("set:"+name);return SetCode;}
        public uint Join(string domain,string username,string password,uint options){Calls.Add("join:"+domain);Flags=options;Account=username;return JoinCode;}
        public uint Unjoin(string username,string password,uint options){Calls.Add("unjoin");Flags=options;UnjoinOptions=options;Account=username;return UnjoinCode;}
        public uint RenameDomainMember(string name,string username,string password,uint options){Calls.Add("rename:"+name);Flags=options;Account=username;return 0;}
    }
    public static void Run(string root)
    {
        Check(DomainDefaults.ValidDomain("ad.example.org")&&DomainDefaults.ValidDomain("EXAMPLE")&&!DomainDefaults.ValidDomain("example.org; Restart-Computer")&&!DomainDefaults.ValidDomain("https://example.org"),"domain names validate as names rather than executable script text");
        Check(DomainDefaults.ValidComputerName("LAB-PC-001")&&!DomainDefaults.ValidComputerName("12345")&&!DomainDefaults.ValidComputerName("TOO-LONG-PC-NAME-001")&&!DomainDefaults.ValidComputerName("PC;whoami"),"computer names enforce the app's 15-character compatibility limit and safe characters");
        var request=Request();string password=request.Password,username=request.Username;var logs=new List<string>();
        var result=DomainMembership.Execute(request,logs.Add,delegate(DomainRequest sent){Check(sent.Password==password&&sent.Username==username,"credentials reach only the in-memory operation request");return new DomainResult {Success=true,RestartRequired=true,Message="simulated accepted operation"};});
        Check(result.RestartRequired&&request.Password==null&&request.Username==null&&!String.Join("",logs).Contains(password)&&!String.Join("",logs).Contains(username),"simulated successful domain operation clears credentials and keeps them out of logs");
        var failure=Request();string failedPassword=failure.Password;try{DomainMembership.Execute(failure,logs.Add,delegate(DomainRequest sent){throw new IOException("simulated failure "+sent.Password+" "+sent.Username);});throw new Exception("Expected fake failure");}catch(IOException ex){Check(!ex.ToString().Contains(failedPassword)&&!ex.ToString().Contains("fixture-admin")&&failure.Password==null,"domain failure reports redact credentials and clear the request");}
        var rename=Request();rename.Operation="rename";rename.NewName="LAB-NEW";rename.Username=null;rename.Password=null;DomainMembership.Validate(rename);Check(true,"workgroup computer rename does not collect unused domain credentials");rename.ExpectedPartOfDomain=true;Reject(delegate{DomainMembership.Validate(rename);},"domain computer rename requires fresh credentials");
        var invalid=Request();invalid.Domain="bad domain";Reject(delegate{DomainMembership.Execute(invalid,delegate{},delegate(DomainRequest sent){throw new Exception("Must not execute invalid operation");});},"invalid domain request is rejected before launching any process");Check(invalid.Password==null,"validation failure also clears credentials");
        string config=Path.Combine(root,"portable-domain.config");File.WriteAllText(config,"<configuration><startup><supportedRuntime version='v4.0'/></startup><runtime/></configuration>");var settings=new AppPreferences {DefaultDomain="ad.example.org",DefaultWorkgroup="LAB"};DomainDefaults.Save(settings,config);var loaded=new AppPreferences();DomainDefaults.Load(loaded,config);Check(loaded.DefaultDomain==settings.DefaultDomain&&loaded.DefaultWorkgroup=="LAB"&&File.ReadAllText(config).Contains("supportedRuntime"),"domain defaults roundtrip in the existing portable config without removing runtime settings");
        Check(!File.ReadAllText(config).Contains("Password")&&!File.ReadAllText(config).Contains("Username"),"portable domain configuration contains no credential fields");
        var state=new DomainState {Name="TEST-PC",Domain="WORKGROUP",PartOfDomain=false,Role=0};var api=new FakeApi();var join=Request();join.NewName="LAB-NEW";
        var native=NativeDomainOperations.Perform(join,state,api);Check(native.Success&&native.RestartRequired&&api.Flags==0x403&&api.Calls.SequenceEqual(new[]{"set:LAB-NEW","join:ad.example.org"}),"native join+rename stages the local name then joins using the new-name flag; no real API executed");
        api=new FakeApi {JoinCode=5};native=NativeDomainOperations.Perform(join,state,api);Check(!native.Success&&native.RestartRequired&&native.Message.Contains("earlier step"),"join failure after successful name staging reports partial change and restart requirement");
        api=new FakeApi {SetCode=5};native=NativeDomainOperations.Perform(join,state,api);Check(!native.Success&&!native.RestartRequired&&api.Calls.Count==1,"failed local name staging prevents domain join");
        var localRename=Request();localRename.Operation="rename";localRename.NewName="LAB-NEW";localRename.Username=null;localRename.Password=null;api=new FakeApi();native=NativeDomainOperations.Perform(localRename,state,api);Check(native.Success&&api.Calls.Single()=="set:LAB-NEW","workgroup rename uses local name API without domain credentials");
        var member=new DomainState {Name="TEST-PC",Domain="ad.example.org",PartOfDomain=true,Role=1};var domainRename=Request();domainRename.Operation="rename";domainRename.NewName="LAB-NEW";domainRename.ExpectedDomain=member.Domain;domainRename.ExpectedPartOfDomain=true;api=new FakeApi();native=NativeDomainOperations.Perform(domainRename,member,api);Check(native.Success&&api.Flags==2&&api.Account==domainRename.Username&&api.Calls.Single()=="rename:LAB-NEW","domain rename requests AD computer-account rename with supplied credentials");
        var leave=Request();leave.Operation="leave";leave.ExpectedDomain=member.Domain;leave.ExpectedPartOfDomain=true;api=new FakeApi();native=NativeDomainOperations.Perform(leave,member,api);Check(native.Success&&api.Calls.SequenceEqual(new[]{"unjoin","join:WORKGROUP"})&&api.UnjoinOptions==4&&api.Flags==0&&api.Account==null,"domain leave disables the AD computer account then joins the selected workgroup using local rights");
        api=new FakeApi {UnjoinCode=5};native=NativeDomainOperations.Perform(leave,member,api);Check(!native.Success&&api.Calls.Count==1,"failed unjoin does not attempt workgroup assignment");
        api=new FakeApi {JoinCode=5};native=NativeDomainOperations.Perform(leave,member,api);Check(!native.Success&&native.RestartRequired,"workgroup assignment failure after unjoin is reported as partial change");
        api=new FakeApi {PendingName="PENDING-NAME"};native=NativeDomainOperations.Perform(Request(),state,api);Check(!native.Success&&native.RestartRequired&&api.Calls.Count==0,"pending rename blocks new native operations before any mutation");
        api=new FakeApi();var changedState=new DomainState {Name="OTHER-PC",Domain="WORKGROUP",Role=0};native=NativeDomainOperations.Perform(Request(),changedState,api);Check(!native.Success&&api.Calls.Count==0,"changed computer identity blocks native operations");
        api=new FakeApi();var dc=new DomainState {Name="TEST-PC",Domain="WORKGROUP",Role=5};native=NativeDomainOperations.Perform(Request(),dc,api);Check(!native.Success&&api.Calls.Count==0,"domain controllers are rejected before any native mutation");
        var partial=Request();bool partialCaught=false;try{DomainMembership.Execute(partial,delegate{},delegate(DomainRequest value){return new DomainResult {Success=false,RestartRequired=true,Message="simulated partial change"};});}catch(DomainChangeException ex){partialCaught=ex.RestartRequired;}Check(partialCaught&&partial.Password==null,"partial changes preserve the restart-required flag through the UI worker error path and clear credentials");
        string review=DomainMembership.Review(Request());Check(review.Contains("TEST-PC")&&review.Contains("ad.example.org")&&!review.Contains(password)&&!review.Contains(username),"operation review shows concrete computer/domain targets without credentials");
        var printer=PortableTools.PrinterSettingsStartInfo();if(Environment.OSVersion.Version.Major>=10)Check(printer.FileName=="ms-settings:printers"&&printer.UseShellExecute,"printer shortcut targets Printers and scanners directly rather than the generic devices page");
        Console.WriteLine("Domain tests simulated all mutations. No real domain, name, account, printer or restart changes were executed.");
    }
}
