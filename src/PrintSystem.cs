using System;
using System.IO;
using System.Linq;
using System.Management;
namespace ProfileWizard
{
    internal sealed class PrintQueueInfo {public string Name,Driver,Port;}
    internal sealed class PrintPortInfo {public string Name,Address;public int Number;}
    internal interface IPrintSystem
    {
        PrintQueueInfo FindQueue(string name);
        PrintPortInfo FindPort(string name);
        bool PortInUse(string port);
        void AddDriver(string model,string inf);
        void AddPort(string name,string address,int number);
        void AddQueue(string name,string driver,string port);
        void RemovePort(string name);
    }
    // Windows' own printer management classes (the ones behind Add-Printer, Add-PrinterPort and Add-PrinterDriver),
    // called directly.
    internal sealed class WindowsPrintSystem : IPrintSystem
    {
        const string Scope=@"root\StandardCimv2";
        // Names are compared here, not put into the query, so no name can change what is asked.
        static T Find<T>(string query,Func<ManagementObject,T> match) where T:class
        {
            using(var search=new ManagementObjectSearcher(Scope,query))using(var items=search.Get())foreach(ManagementObject item in items)using(item){var found=match(item);if(found!=null)return found;}
            return null;
        }
        static string Text(ManagementBaseObject item,string name){return item.Properties.Cast<PropertyData>().Where(p=>p.Name==name).Select(p=>Convert.ToString(p.Value)).FirstOrDefault();}
        static bool Same(string a,string b){return String.Equals(a,b,StringComparison.OrdinalIgnoreCase);}
        static void Call(string type,string method,string action,params object[] pairs)
        {
            try{
                using(var target=new ManagementClass(Scope,type,null))using(var input=target.GetMethodParameters(method)){
                    for(int i=0;i<pairs.Length;i+=2)input[(string)pairs[i]]=pairs[i+1];
                    using(var result=target.InvokeMethod(method,input,null)){uint code=result==null||result["ReturnValue"]==null?0:Convert.ToUInt32(result["ReturnValue"]);if(code!=0)throw new IOException("Windows could not "+action+" (error "+code+").");}
                }
            }catch(ManagementException ex){throw new IOException("Windows could not "+action+": "+ex.Message.Trim(),ex);}
        }
        public PrintQueueInfo FindQueue(string name){return Find("SELECT Name,DriverName,PortName FROM MSFT_Printer",i=>Same(Text(i,"Name"),name)?new PrintQueueInfo {Name=Text(i,"Name"),Driver=Text(i,"DriverName"),Port=Text(i,"PortName")}:null);}
        public bool PortInUse(string port){return Find("SELECT Name,DriverName,PortName FROM MSFT_Printer",i=>Same(Text(i,"PortName"),port)?"used":null)!=null;}
        public PrintPortInfo FindPort(string name)
        {
            return Find("SELECT * FROM MSFT_PrinterPort",i=>{if(!Same(Text(i,"Name"),name))return null;int number;Int32.TryParse(Text(i,"PortNumber"),out number);return new PrintPortInfo {Name=Text(i,"Name"),Address=Text(i,"PrinterHostAddress"),Number=number};});
        }
        public void AddDriver(string model,string inf){Call("MSFT_PrinterDriver","Add","add the printer driver","Name",model,"InfPath",inf);}
        public void AddPort(string name,string address,int number){Call("MSFT_PrinterPortTasks","AddByTcpPort","add the printer port","Name",name,"PrinterHostAddress",address,"PortNumber",(uint)number);}
        public void AddQueue(string name,string driver,string port){Call("MSFT_Printer","AddByExistingPort","add the printer queue","Name",name,"DriverName",driver,"PortName",port);}
        public void RemovePort(string name)
        {
            Find("SELECT * FROM MSFT_PrinterPort",i=>{if(!Same(Text(i,"Name"),name))return null;try{i.Delete();}catch(ManagementException ex){throw new IOException("Windows could not remove the printer port: "+ex.Message.Trim(),ex);}return "removed";});
        }
    }
}
