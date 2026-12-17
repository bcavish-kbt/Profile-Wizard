using System;
using System.IO;
namespace ProfileWizard
{
    internal sealed class CloudUnavailableException : IOException
    {
        internal CloudUnavailableException(string message,Exception inner=null):base(message,inner){}
    }
    internal static class CloudCapture
    {
        // RECALL_ON_DATA_ACCESS and OFFLINE indicate bytes are not fully local.
        // UNPINNED alone is intent, not availability; READONLY is an ordinary file flag.
        // 0x40000 is not tested here: GetFileAttributes can report EA at that bit,
        // while RECALL_ON_OPEN is defined only for directory enumeration structures.
        internal static bool NeedsRecall(FileAttributes attributes){return ((int)attributes&(0x00400000|0x00001000))!=0;}
        internal static void Check(FileAttributes attributes,string path){if(NeedsRecall(attributes))throw new CloudUnavailableException("Cloud/offline data is not fully available in the snapshot: "+path);}
        internal static bool IsUnavailableError(Exception error){int code=error.HResult&0xffff;return (uint)error.HResult>=0x80070000u&&(uint)error.HResult<=0x8007ffffu&&(code==381||code==362||code==388||code==404||code==426||code==4350);}
        // Use only before any ZIP entry exists, never around payload/output writes.
        internal static T BeforeEntry<T>(Func<T> operation){try{return operation();}catch(IOException ex){if(IsUnavailableError(ex))throw new CloudUnavailableException("Cloud/offline content cannot be read from this snapshot: "+ex.Message,ex);throw;}}
        internal static string Exclusion(string path){return "Excluded cloud/offline item (not included; make available offline and recapture if needed): "+path;}
        internal static bool IsExclusion(string message){return message.StartsWith("Excluded cloud/offline item",StringComparison.Ordinal);}
        internal static void Record(Package package,string path,Action<string> log){string text=Exclusion(path);if(!package.Exclusions.Contains(text))package.Exclusions.Add(text);log(text);}
        internal static void Summarize(Package package){int count=package.Exclusions.FindAll(IsExclusion).Count;if(count>0)package.Warnings.Add(count+SummaryText);}
        // Online-only files (OneDrive and similar) stay in the cloud and come back when the user signs in to that service:
        // recorded in the backup, but not a warning.
        internal const string SummaryText=" cloud/offline item(s) or folder subtree(s) were not included: online-only files stay in the cloud and come back when the user signs in to that service (OneDrive and similar). See manifest exclusions; to include them, make them available offline and back up again.";
        internal static bool IsSummary(string warning){return warning!=null&&warning.EndsWith(SummaryText,StringComparison.Ordinal);}
    }
}
