using System;
using System.ComponentModel;
using System.IO;
using System.Runtime.InteropServices;
using System.Security.Principal;
using System.Threading;
using Microsoft.Win32;

namespace ProfileWizard
{
    internal interface IDomainApi
    {
        string PendingName {get;}
        uint SetLocalName(string name);
        uint Join(string domain,string username,string password,uint options);
        uint Unjoin(string username,string password,uint options);
        uint RenameDomainMember(string name,string username,string password,uint options);
    }
    internal sealed class WindowsDomainApi : IDomainApi
    {
        [DllImport("netapi32.dll",CharSet=CharSet.Unicode,ExactSpelling=true)]static extern uint NetJoinDomain(string server,string domain,string ou,string account,string password,uint options);
        [DllImport("netapi32.dll",CharSet=CharSet.Unicode,ExactSpelling=true)]static extern uint NetUnjoinDomain(string server,string account,string password,uint options);
        [DllImport("netapi32.dll",CharSet=CharSet.Unicode,ExactSpelling=true)]static extern uint NetRenameMachineInDomain(string server,string newName,string account,string password,uint options);
        [DllImport("kernel32.dll",CharSet=CharSet.Unicode,ExactSpelling=true,SetLastError=true)][return:MarshalAs(UnmanagedType.Bool)]static extern bool SetComputerNameExW(int format,string name);
        internal WindowsDomainApi(){using(var identity=WindowsIdentity.GetCurrent())if(!new WindowsPrincipal(identity).IsInRole(WindowsBuiltInRole.Administrator))throw new IOException("Run Profile Wizard as a local administrator.");}
        public string PendingName {get{using(var key=Registry.LocalMachine.OpenSubKey(@"SYSTEM\CurrentControlSet\Control\ComputerName\ComputerName")){string name=key==null?null:key.GetValue("ComputerName") as string;if(String.IsNullOrEmpty(name))throw new IOException("Windows did not return the configured computer name.");return name;}}}
        public uint SetLocalName(string name){return SetComputerNameExW(5,name)?0u:(uint)Marshal.GetLastWin32Error();}
        // NULL server always targets this PC. No remote, unsecured or force-rejoin flags.
        public uint Join(string domain,string username,string password,uint options){return NetJoinDomain(null,domain,null,username,password,options);}
        public uint Unjoin(string username,string password,uint options){return NetUnjoinDomain(null,username,password,options);}
        public uint RenameDomainMember(string name,string username,string password,uint options){return NetRenameMachineInDomain(null,name,username,password,options);}
    }
    internal sealed class DomainChangeException : IOException
    {
        internal readonly bool RestartRequired;
        internal DomainChangeException(string message,bool restart):base(message){RestartRequired=restart;}
    }
    internal static class NativeDomainOperations
    {
        static DomainResult Result(bool success,bool restart,string message){return new DomainResult {Success=success,RestartRequired=restart,Message=message};}
        static DomainResult Failure(uint code,bool changed,string action){return Result(false,changed,action+" failed (Windows error "+code+"): "+new Win32Exception((int)code).Message+(changed?" An earlier step already changed this PC. Restart and inspect membership before retrying; no rollback was attempted.":" No successful change was reported. Refresh membership before retrying."));}
        internal static DomainResult Perform(DomainRequest request,DomainState state,IDomainApi api)
        {
            DomainMembership.Validate(request);
            if(state.Role>=4)return Result(false,false,"This tool does not rename, join or unjoin domain controllers.");
            if(!String.Equals(state.Name,request.ExpectedComputer,StringComparison.OrdinalIgnoreCase)||state.PartOfDomain!=request.ExpectedPartOfDomain||!String.Equals(state.Domain,request.ExpectedDomain,StringComparison.OrdinalIgnoreCase))return Result(false,false,"Computer membership changed after review. Refresh and review again.");
            if(!String.Equals(api.PendingName,state.Name,StringComparison.OrdinalIgnoreCase))return Result(false,true,"A computer rename is already pending. Restart before another name/domain change.");
            bool changed=false;
            try{
                uint code;
                if(request.Operation=="join"){
                    if(state.PartOfDomain){if(String.Equals(state.Domain,request.Domain,StringComparison.OrdinalIgnoreCase)&&String.IsNullOrEmpty(request.NewName))return Result(true,false,"Already joined to the selected domain. No change made; this does not verify or repair domain trust.");return Result(false,false,"Already domain joined. Use Rename computer or explicitly leave the existing domain first.");}
                    uint flags=3; // NETSETUP_JOIN_DOMAIN | NETSETUP_ACCT_CREATE
                    if(!String.IsNullOrEmpty(request.NewName)&&!String.Equals(request.NewName,state.Name,StringComparison.OrdinalIgnoreCase)){
                        code=api.SetLocalName(request.NewName);if(code!=0)return Failure(code,false,"Setting the new local name");changed=true;flags|=0x400; // NETSETUP_JOIN_WITH_NEW_NAME
                    }
                    code=api.Join(request.Domain,request.Username,request.Password,flags);if(code!=0)return Failure(code,changed,"Domain join");changed=true;
                }else if(request.Operation=="leave"){
                    if(!state.PartOfDomain)return Result(true,false,"Already in a workgroup. No change made.");
                    code=api.Unjoin(request.Username,request.Password,4);if(code!=0)return Failure(code,false,"Domain leave");changed=true; // disable, do not delete, the AD computer account
                    code=api.Join(request.Workgroup,null,null,0);if(code!=0)return Failure(code,true,"Joining the workgroup");
                }else{
                    if(String.Equals(state.Name,request.NewName,StringComparison.OrdinalIgnoreCase))return Result(true,false,"The computer already has the requested name. No change made.");
                    code=state.PartOfDomain?api.RenameDomainMember(request.NewName,request.Username,request.Password,2):api.SetLocalName(request.NewName);if(code!=0)return Failure(code,false,"Computer rename");changed=true;
                }
                return Result(true,true,"Windows accepted the "+request.Operation+" operation. Restart this PC to complete it. No automatic restart was requested.");
            }catch(Exception ex){return Result(false,changed,ex.Message+(changed?" An earlier step already changed this PC. Restart and inspect membership before retrying.":""));}
        }
        internal static DomainResult Execute(DomainRequest request)
        {
            using(var gate=new Mutex(false,@"Global\ProfileWizard-ComputerMembership")){
                bool held=false;try{try{held=gate.WaitOne(0);}catch(AbandonedMutexException){held=true;}if(!held)throw new IOException("Another Profile Wizard instance is changing computer membership. Wait for it to finish.");var api=new WindowsDomainApi();return Perform(request,DomainMembership.Inspect(),api);}finally{if(held)gate.ReleaseMutex();}
            }
        }
    }
}
