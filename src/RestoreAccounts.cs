using System;
using System.Collections.Generic;
using System.ComponentModel;
using System.IO;
using System.Linq;
using System.Management;
using System.Runtime.InteropServices;
using System.Security.Principal;
using System.Text;
namespace ProfileWizard
{
    internal sealed class RestoreAccountPlan
    {
        public string SourceSid,Account,Action,Password;public bool CreateLocal,CreateProfile,Suggest,FreshProfile;public string ResolvedSid;
    }
    internal static class RestoreAccounts
    {
        [StructLayout(LayoutKind.Sequential,CharSet=CharSet.Unicode)]struct UserInfo {public string Name,Password;public uint Age,Privilege;public string Home,Comment;public uint Flags;public string Script;}
        [StructLayout(LayoutKind.Sequential,CharSet=CharSet.Unicode)]struct GroupMember {public string Name;}
        [DllImport("netapi32.dll",CharSet=CharSet.Unicode)]static extern uint NetUserAdd(string server,uint level,ref UserInfo info,out uint parameter);
        [DllImport("netapi32.dll",CharSet=CharSet.Unicode)]static extern uint NetLocalGroupAddMembers(string server,string group,uint level,ref GroupMember member,uint count);
        [DllImport("userenv.dll",EntryPoint="CreateProfile",ExactSpelling=true,CharSet=CharSet.Unicode)]static extern int CreateProfile(string sid,string name,[Out] StringBuilder path,uint length);
        internal delegate int ProfileCreator(string sid,string name,StringBuilder path,uint length);
        internal static string InitializeProfile(string sid,string account,bool createdLocal,ProfileCreator create=null)
        {
            // This API's RPC path buffer must stay within MAX_PATH, even when file I/O
            // elsewhere in the application supports extended-length paths.
            var path=new StringBuilder(260);int error=(create??CreateProfile)(sid,UserName(account),path,(uint)path.Capacity);
            if(error!=0){var nativeError=Marshal.GetExceptionForHR(error);string detail=nativeError==null?"Windows returned an unexpected status.":nativeError.Message;throw new IOException("Windows could not initialize profile "+account+" (0x"+unchecked((uint)error).ToString("X8")+"): "+detail+". No profile files have been restored by this operation."+(createdLocal?" The newly created local account is retained.":""));}
            if(String.IsNullOrWhiteSpace(path.ToString()))throw new IOException("Windows returned an empty profile path for "+account+". Restore stopped before copying profile data.");
            return path.ToString();
        }
        [DllImport("advapi32.dll",CharSet=CharSet.Unicode,SetLastError=true)]static extern bool LookupAccountSid(string system,byte[] sid,StringBuilder name,ref uint nameSize,StringBuilder domain,ref uint domainSize,out int use);
        internal static string UserName(string account){return (account??"").Split('\\').Last();}
        internal static string DefaultAccount(Profile source,string sourceComputer)
        {
            string account=source.Account??"";return account.StartsWith(sourceComputer+"\\",StringComparison.OrdinalIgnoreCase)?Environment.MachineName+"\\"+UserName(account):account;
        }
        // Account names and SIDs recorded in the open backup. A domain PC that can't reach a domain controller (off the
        // district network) can't turn names into SIDs or back, so the restore falls back to what the backup recorded.
        // Identity still rests on the SID: only a recorded name gives its recorded SID, and an unresolvable SID is accepted
        // only when it is one of the backup's own domain-user SIDs.
        static readonly Dictionary<string,string> recorded=new Dictionary<string,string>(StringComparer.OrdinalIgnoreCase);
        internal static void Remember(IEnumerable<Profile> profiles)
        {
            lock(recorded){recorded.Clear();if(profiles!=null)foreach(var p in profiles)if(p!=null&&!String.IsNullOrWhiteSpace(p.Account)&&!String.IsNullOrWhiteSpace(p.Sid)&&p.Account!=p.Sid&&p.Account.IndexOf('\\')>0)recorded[p.Account]=p.Sid;}
        }
        internal static string RecordedName(string sid){lock(recorded)return recorded.Where(r=>String.Equals(r.Value,sid,StringComparison.OrdinalIgnoreCase)).Select(r=>r.Key).FirstOrDefault();}
        internal static bool RecordedSid(string sid){return RecordedName(sid)!=null;}
        // The name to show for a profile: its Windows name, or the backup's name for it when Windows can't look it up.
        internal static string DisplayName(Profile profile){if(profile==null)return null;if(profile.Account!=profile.Sid)return profile.Account;return RecordedName(profile.Sid)??profile.Account;}
        internal delegate bool SidLookup(byte[] sid,out int use);
        internal static Func<string,SecurityIdentifier> TranslateName=delegate(string account){return (SecurityIdentifier)new NTAccount(account).Translate(typeof(SecurityIdentifier));};
        internal static SidLookup LookupSid=delegate(byte[] bytes,out int use){var name=new StringBuilder(1024);var domain=new StringBuilder(1024);uint n=1024,d=1024;return LookupAccountSid(null,bytes,name,ref n,domain,ref d,out use);};
        internal static string Resolve(string account)
        {
            SecurityIdentifier sid=null;string text=(account??"").Trim();
            if(text.StartsWith("S-1-",StringComparison.OrdinalIgnoreCase))try{sid=new SecurityIdentifier(text);}catch(ArgumentException){}
            if(sid==null){
                Exception failure=null;
                try{sid=TranslateName(text);}catch(IdentityNotMappedException ex){failure=ex;}catch(SystemException ex){failure=ex;}
                if(sid==null){string saved;lock(recorded)recorded.TryGetValue(text,out saved);if(saved==null){if(failure is IdentityNotMappedException)throw failure;throw new IdentityNotMappedException(failure.Message);}sid=new SecurityIdentifier(saved);}
            }
            byte[] bytes=new byte[sid.BinaryLength];sid.GetBinaryForm(bytes,0);int use;
            if(!LookupSid(bytes,out use)){
                int error=Marshal.GetLastWin32Error();
                // Offline: a domain user SID the backup recorded (S-1-5-21-…, not a well-known group) is accepted as that user.
                if(RecordedSid(sid.Value)&&sid.Value.StartsWith("S-1-5-21-",StringComparison.OrdinalIgnoreCase)&&sid.AccountDomainSid!=null)return sid.Value;
                throw new Win32Exception(error);
            }
            if(use!=1)throw new IOException("The destination must be a user account, not a group or system identity.");return sid.Value;
        }
        internal static void ValidateLocalName(string name)
        {
            if(String.IsNullOrWhiteSpace(name)||name.Length>20||name.Any(c=>Char.IsControl(c)||"\"/\\[]:;|=,+*?<>@".Contains(c))||name.EndsWith(".")||name.All(c=>c=='.'))throw new IOException("Enter a valid local user name (up to 20 characters, without domain or special punctuation).");
        }
        // Creates a local account on this PC (also used on its own from the Tools page). Existing accounts
        // are never changed. "admin" adds it to Administrators as well as Users.
        internal static void CreateLocalAccount(string name,string password,bool admin,string comment,Action<string> log)
        {
            ValidateLocalName(name);if(String.IsNullOrEmpty(password))throw new IOException("Type a password for the new account.");
            using(var query=new ManagementObjectSearcher("SELECT DomainRole FROM Win32_ComputerSystem"))using(var rows=query.Get())foreach(ManagementObject row in rows)using(row)if(Convert.ToInt32(row["DomainRole"])>=4)throw new IOException("Local account creation is not supported on a domain controller.");
            string account=Environment.MachineName+"\\"+name;
            var info=new UserInfo {Name=name,Password=password,Privilege=1,Flags=0x201,Comment=comment};uint parameter;uint status;
            try{status=NetUserAdd(null,1,ref info,out parameter);}finally{info.Password=null;}
            if(status!=0)throw new IOException("Windows could not create local account "+name+": "+new Win32Exception((int)status).Message+". Existing accounts are never reset.");
            log("Created "+(admin?"administrator":"standard")+" local account: "+account);
            foreach(var group in admin?new[]{WellKnownSidType.BuiltinUsersSid,WellKnownSidType.BuiltinAdministratorsSid}:new[]{WellKnownSidType.BuiltinUsersSid}){
                string groupName=new SecurityIdentifier(group,null).Translate(typeof(NTAccount)).Value.Split('\\').Last();var member=new GroupMember {Name=account};status=NetLocalGroupAddMembers(null,groupName,3,ref member,1);
                if(status!=0&&status!=1378)throw new IOException("Account was created, but adding it to "+groupName+" failed: "+new Win32Exception((int)status).Message+". The account was kept.");
            }
        }
        internal static string NewProfileMode(Profile source,Profile target,bool filesOnly)
        {
            return !filesOnly&&(source.Sid!=target.Sid||String.Equals(Path.GetFullPath(source.Path),Path.GetFullPath(target.Path),StringComparison.OrdinalIgnoreCase))?"Replace":"Overwrite";
        }
        internal static void Prepare(RestoreAccountPlan plan,Action<string> log)
        {
            if(plan.CreateLocal){string password=plan.Password;plan.Password=null;CreateLocalAccount(UserName(plan.Account),password,false,"Created for Profile Wizard restore",log);}
            string sid=Resolve(plan.Account);if(plan.ResolvedSid!=null&&sid!=plan.ResolvedSid)throw new IOException("Destination account identity changed after review: "+plan.Account);plan.ResolvedSid=sid;
            var existing=Migration.Profiles().FirstOrDefault(p=>p.Sid==sid);if(existing!=null){if(plan.CreateProfile)throw new IOException("A destination profile appeared after review. Reopen the restore wizard to review its existing data: "+plan.Account);if(existing.Loaded||existing.Special)throw new IOException("Destination profile must be signed out: "+plan.Account);return;}if(!plan.CreateProfile)throw new IOException("The destination profile disappeared after review. Reopen the restore wizard.");
            var path=InitializeProfile(sid,plan.Account,plan.CreateLocal);
            log("Initialized destination profile: "+plan.Account+" at "+path);
        }
    }
}
