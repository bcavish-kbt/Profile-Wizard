using System;
using System.IO;
using System.Drawing;
using System.Windows.Forms;
using System.Web.Script.Serialization;
namespace ProfileWizard
{
    internal sealed class AppPreferences
    {
        public bool ShowTour {get;set;} public string ProtectedAccounts {get;set;} public int OutputHeight {get;set;}
        public string DefaultDomain {get;set;} public string DefaultWorkgroup {get;set;}
        public bool CompactToolbar {get;set;} public int Workers {get;set;} public bool UnattendedAppInstalls {get;set;}
        // What runs on its own when the app opens. All off until turned on in Settings > Start-up; each still runs when
        // asked (Sizes button, opening Name / Domain, opening Restore). Settings files from older versions read as off.
        public bool StartupSizes {get;set;} public bool StartupDomain {get;set;} public bool StartupBackups {get;set;}
        public AppPreferences(){Workers=16;ShowTour=true;ProtectedAccounts="tech*;admin*;administrator";OutputHeight=210;DefaultDomain="";DefaultWorkgroup="WORKGROUP";CompactToolbar=true;}
        internal static string PathName {get{return Path.Combine(Environment.GetFolderPath(Environment.SpecialFolder.LocalApplicationData),"Profile Wizard","settings.json");}}
        internal static AppPreferences Load(string path=null){try{var value=new JavaScriptSerializer().Deserialize<AppPreferences>(File.ReadAllText(path??PathName));if(value!=null&&(value.Workers<1||value.Workers>WorkerPolicy.Maximum))value.Workers=16;return value??new AppPreferences();}catch{return new AppPreferences();}}
        internal void Save(string path=null){path=path??PathName;if(Workers<1||Workers>WorkerPolicy.Maximum)throw new IOException("Choose 1–64 workers.");if((ProtectedAccounts??"").Length>3000)throw new IOException("Protected account rules are too long.");Directory.CreateDirectory(Path.GetDirectoryName(path));string temp=path+"."+Guid.NewGuid().ToString("N")+".tmp";File.WriteAllText(temp,new JavaScriptSerializer().Serialize(this));if(File.Exists(path))File.Replace(temp,path,null);else File.Move(temp,path);}
    }
    internal interface ISpotlightHost { void ShowSpotlightTour(Action<Form> preview=null); }
    internal static class AppGuide
    {
        internal static void Show(Form owner,AppPreferences preferences,Action save,Action<Form> preview=null)
        {
            var workspace=owner as ISpotlightHost;
            if(workspace==null)throw new InvalidOperationException("Open the tour from the main workspace.");
            workspace.ShowSpotlightTour(preview);
        }
        internal static void Settings(Form owner,AppPreferences preferences,Action theme,Action save,Action<Form> preview=null,Action<Color,Color,Color> applyColors=null)
        {
            WorkspaceSettings.Show(owner,preferences,save,applyColors,preview);
        }
    }
}
