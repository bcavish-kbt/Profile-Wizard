using System;
using System.Collections.Generic;
namespace ProfileWizard
{
    // The last part of a restore, once files, settings and printers are in place. The user doesn't have to wait for the
    // apps: the profile is checked first, and if apps are still installing the technician is told the user can sign in.
    internal static class RestoreFinish
    {
        internal static void Run(BackgroundInstalls installs,ProgressTracker progress,Func<bool> checkProfiles,Action listStoreApps,Action<string> announceReady,Action<List<string>> installed,Action checkShortcuts)
        {
            bool passed=checkProfiles();listStoreApps();
            if(installs!=null){
                string notice=ReadyNotice(passed,installs.Done,installs.Completed,installs.Total);
                if(notice!=null)announceReady(notice);
                installed(installs.Finish(progress)??new List<string>());
            }
            // Shortcuts are checked last: until its app is installed, a shortcut looks broken.
            checkShortcuts();
        }
        // Null when there is nothing left to wait for, or when a profile check needs attention first.
        internal static string ReadyNotice(bool checksPassed,bool installsDone,int completed,int total)
        {
            if(!checksPassed||installsDone)return null;
            return "Files, settings and printers are in place. Apps are still installing ("+completed+" of "+total+" done)."+Environment.NewLine+
                "To sign the user in now: press Ctrl+Alt+Del > Switch user. Until the apps finish, don't restart, sign out of this account or close Profile Wizard.";
        }
    }
}
