using System;
using System.IO;
using System.Linq;

using System.Xml;
using System.Management;


using System.Text.RegularExpressions;

namespace ProfileWizard
{
    internal sealed class DomainState
    {
        public string Name {get;set;} public string Domain {get;set;} public bool PartOfDomain {get;set;} public int Role {get;set;}
    }
    internal sealed class DomainRequest
    {
        public string Operation {get;set;} public string Domain {get;set;} public string Workgroup {get;set;} public string NewName {get;set;}
        public string Username {get;set;} public string Password {get;set;}
        public string ExpectedComputer {get;set;} public string ExpectedDomain {get;set;} public bool ExpectedPartOfDomain {get;set;}
    }
    internal sealed class DomainResult
    {
        public bool Success {get;set;} public bool RestartRequired {get;set;} public string Message {get;set;}
    }
    internal static class DomainDefaults
    {
        internal static string ConfigPath {get{return AppDomain.CurrentDomain.SetupInformation.ConfigurationFile;}}
        internal static bool ValidDomain(string value){return !String.IsNullOrWhiteSpace(value)&&value.Length<=253&&value.Split('.').All(label=>Regex.IsMatch(label,@"^[A-Za-z0-9](?:[A-Za-z0-9-]{0,61}[A-Za-z0-9])?$"));}
        internal static bool ValidWorkgroup(string value){return !String.IsNullOrEmpty(value)&&Regex.IsMatch(value,@"^[A-Za-z0-9][A-Za-z0-9_-]{0,14}$");}
        internal static bool ValidComputerName(string value){return !String.IsNullOrEmpty(value)&&Regex.IsMatch(value,@"^[A-Za-z0-9][A-Za-z0-9-]{0,14}$")&&!Regex.IsMatch(value,@"^[0-9]+$");}
        static XmlDocument Read(string path){var document=new XmlDocument {XmlResolver=null};using(var reader=XmlReader.Create(path,new XmlReaderSettings {DtdProcessing=DtdProcessing.Prohibit,XmlResolver=null}))document.Load(reader);return document;}
        internal static void Load(AppPreferences value,string path=null)
        {
            path=path??ConfigPath;if(!File.Exists(path))return;var doc=Read(path);
            foreach(XmlNode node in doc.SelectNodes("/configuration/appSettings/add")){
                if(node.Attributes["key"].Value=="DefaultDomain")value.DefaultDomain=node.Attributes["value"].Value;
                if(node.Attributes["key"].Value=="DefaultWorkgroup")value.DefaultWorkgroup=node.Attributes["value"].Value;
            }
        }
        internal static void Save(AppPreferences value,string path=null)
        {
            if(!String.IsNullOrEmpty(value.DefaultDomain)&&!ValidDomain(value.DefaultDomain))throw new IOException("Enter a domain such as ad.example.org, without a URL or username.");
            if(!ValidWorkgroup(value.DefaultWorkgroup))throw new IOException("Enter a workgroup of 1–15 letters, digits, hyphens or underscores.");
            path=path??ConfigPath;var previous=new AppPreferences();Load(previous,path);if(previous.DefaultDomain==value.DefaultDomain&&previous.DefaultWorkgroup==value.DefaultWorkgroup)return;
            var doc=Read(path);var settings=doc.SelectSingleNode("/configuration/appSettings");if(settings==null){settings=doc.CreateElement("appSettings");doc.DocumentElement.AppendChild(settings);}
            foreach(string key in new[]{"DefaultDomain","DefaultWorkgroup"}){
                var node=settings.SelectSingleNode("add[@key='"+key+"']") as XmlElement;if(node==null){node=doc.CreateElement("add");node.SetAttribute("key",key);settings.AppendChild(node);}node.SetAttribute("value",key=="DefaultDomain"?value.DefaultDomain:value.DefaultWorkgroup);
            }
            string temporary=path+"."+Guid.NewGuid().ToString("N")+".tmp";try{doc.Save(temporary);File.Replace(temporary,path,null);}finally{if(File.Exists(temporary))File.Delete(temporary);}
        }
    }
    internal static class DomainMembership
    {
        internal static DomainState Inspect()
        {
            using(var query=new ManagementObjectSearcher("SELECT Name,Domain,PartOfDomain,DomainRole FROM Win32_ComputerSystem"))using(var rows=query.Get())foreach(ManagementObject row in rows)using(row)return new DomainState {Name=Convert.ToString(row["Name"]),Domain=Convert.ToString(row["Domain"]),PartOfDomain=Convert.ToBoolean(row["PartOfDomain"]),Role=Convert.ToInt32(row["DomainRole"])};
            throw new IOException("Windows did not return this computer's domain membership.");
        }
        internal static void Validate(DomainRequest request)
        {
            if(request==null||!new[]{"join","leave","rename"}.Contains(request.Operation)||String.IsNullOrWhiteSpace(request.ExpectedComputer)||String.IsNullOrWhiteSpace(request.ExpectedDomain))throw new IOException("Refresh this computer's membership before continuing.");
            if(request.Operation=="join"&&!DomainDefaults.ValidDomain(request.Domain))throw new IOException("Enter a valid domain name.");
            if(request.Operation=="leave"&&!DomainDefaults.ValidWorkgroup(request.Workgroup))throw new IOException("Enter a valid workgroup name.");
            if((request.Operation=="rename"||!String.IsNullOrEmpty(request.NewName))&&!DomainDefaults.ValidComputerName(request.NewName))throw new IOException("Computer names must use 1–15 letters, digits or hyphens, and cannot be all digits.");
            if((request.Operation!="rename"||request.ExpectedPartOfDomain)&&(String.IsNullOrWhiteSpace(request.Username)||String.IsNullOrEmpty(request.Password)))throw new IOException("Enter credentials for this operation.");
            if((request.Username??"").Length>512||(request.Password??"").Length>4096)throw new IOException("Credential input is too long.");
        }
        internal static string Review(DomainRequest request){return "Computer: "+request.ExpectedComputer+"\nCurrent "+(request.ExpectedPartOfDomain?"domain: ":"workgroup: ")+request.ExpectedDomain+"\nAction: "+request.Operation+"\n"+(request.Operation=="join"?"Join domain: "+request.Domain:request.Operation=="leave"?"Move to workgroup: "+request.Workgroup:"")+(request.Operation=="leave"||String.IsNullOrEmpty(request.NewName)?"":"\nNew computer name: "+request.NewName)+"\n\nA successful change requires a restart. The app will not restart this PC automatically.";}
        internal static string Redact(string message,DomainRequest request){if(request==null)return message;foreach(string value in new[]{request.Password,request.Username})if(!String.IsNullOrEmpty(value))message=message.Replace(value,"[credential]");return message;}
        internal static DomainResult Execute(DomainRequest request,Action<string> log,Func<DomainRequest,DomainResult> simulated=null)
        {
            try{
                Validate(request);log("Domain tool: "+request.Operation+" on "+request.ExpectedComputer+". Credentials are not saved. Using native Windows APIs.");
                DomainResult result;
                if(simulated!=null)result=simulated(request);
                else result=NativeDomainOperations.Execute(request);
                result.Message=Redact(result.Message??"Windows returned no details.",request);if(!result.Success)throw new DomainChangeException(result.Message,result.RestartRequired);log(result.Message);return result;
            }catch(DomainChangeException ex){throw new DomainChangeException(Redact(ex.Message,request),ex.RestartRequired);}catch(Exception ex){throw new IOException(Redact(ex.Message,request),null);}finally{if(request!=null){request.Password=null;request.Username=null;}}
        }
    }
}
