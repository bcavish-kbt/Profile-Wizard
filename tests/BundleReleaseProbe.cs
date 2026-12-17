using System;
using System.IO;
using System.IO.Compression;
using System.Linq;
using ProfileWizard;
static class BundleReleaseProbe
{
    static void Main(string[] args)
    {
        string release=Path.GetFullPath(args[0]),cache=Path.GetFullPath(args[1]),repository=Path.GetFullPath(Path.Combine(release,"..",".."));
        // The app's own helpers come from the packed file, unchanged.
        bool lz4Bundled=true;try{lz4Bundled=PortableToolBundle.Resolve(release,"engines\\lz4.exe",cache)!="";}catch(IOException){lz4Bundled=false;}
        if(lz4Bundled)throw new Exception("The LZ4 engine was removed in 1.0 but is still bundled.");
        Console.WriteLine("PASS the LZ4 engine is not bundled");
        foreach(string codec in new[]{"zstd"}){
            string fromBundle=PortableToolBundle.Resolve(release,"engines\\"+codec+".exe",cache),original=Path.Combine(args[2],"engines",codec+".exe");
            if(!File.Exists(fromBundle))throw new Exception("Missing bundled helper: "+codec);
            if(Migration.Hash(fromBundle)!=Migration.Hash(original))throw new Exception("Bundled codec bytes differ: "+codec);
        }
        Console.WriteLine("PASS bundled codecs match original pinned helper bytes; nothing was launched.");
        // ProfileWizard.pwtools holds only the app's helpers and logo, no vendor tools.
        using(var zip=ZipFile.OpenRead(Path.Combine(release,PortableToolBundle.FileName))){
            var groups=zip.Entries.Select(e=>e.FullName.Split('/')[0]).Distinct().ToArray();
            if(groups.Any(g=>g!="engines"&&g!="branding"))throw new Exception("ProfileWizard.pwtools still carries vendor tools: "+String.Join(", ",groups));
        }
        Console.WriteLine("PASS ProfileWizard.pwtools carries only the app's own helpers and logo");
        // Tools\ holds exactly the four tools, each as a plain folder identical to the project's source copy.
        var folders=Directory.GetDirectories(Path.Combine(release,"Tools")).Select(Path.GetFileName).OrderBy(n=>n).ToArray();
        if(String.Join(",",folders)!="Glary,Revo,WinUtil,WizTree")throw new Exception("Tools folder should hold only Glary, Revo, WinUtil and WizTree: "+String.Join(", ",folders));
        foreach(var pair in new[]{new[]{"Glary","guportable"},new[]{"WizTree","wiztree"},new[]{"WinUtil","winutil"}}){
            string shipped=Path.Combine(release,"Tools",pair[0]),source=Path.Combine(repository,"tools",pair[1]);
            foreach(string file in Directory.GetFiles(source,"*",SearchOption.AllDirectories)){
                string copy=Path.Combine(shipped,file.Substring(source.Length+1));
                if(!File.Exists(copy)||Migration.Hash(copy)!=Migration.Hash(file))throw new Exception("Tools\\"+pair[0]+" differs from tools\\"+pair[1]+": "+file.Substring(source.Length+1));
            }
        }
        string glary=PortableTools.FindGlary(release,""),wiztree=PortableTools.FindWizTree(release,"");
        if(!glary.StartsWith(Path.Combine(release,"Tools","Glary"),StringComparison.OrdinalIgnoreCase))throw new Exception("Glary was not found in Tools\\Glary: "+glary);
        if(!wiztree.StartsWith(Path.Combine(release,"Tools","WizTree"),StringComparison.OrdinalIgnoreCase))throw new Exception("WizTree was not found in Tools\\WizTree: "+wiztree);
        Console.WriteLine("PASS Glary and WizTree run from Tools\\Glary and Tools\\WizTree, identical to the project copies");
        string revoZip=Path.Combine(release,"Tools","Revo",PortableTools.RevoZip);
        if(!File.Exists(revoZip)||!String.Equals(Migration.Hash(revoZip),PortableTools.RevoZipSha256,StringComparison.OrdinalIgnoreCase))throw new Exception("Tools\\Revo does not hold the original Revo ZIP.");
        string revo=PortableTools.FindRevo(release,"",Path.Combine(cache,"revo-expanded"));if(!File.Exists(revo))throw new Exception("Revo Uninstaller did not expand: "+PortableTools.BundleError);
        Console.WriteLine("PASS Tools\\Revo carries the original Revo ZIP and expands RevoUPort.exe without executing it");
        string winUtil=Path.Combine(release,"Tools","WinUtil","winutil.ps1");
        string version=(string)typeof(MainForm).GetMethod("WinUtilVersion",System.Reflection.BindingFlags.Static|System.Reflection.BindingFlags.NonPublic).Invoke(null,new object[]{winUtil});
        if(String.IsNullOrEmpty(version))throw new Exception("Shipped winutil.ps1 has no readable version");
        Console.WriteLine("PASS Tools\\WinUtil ships the unchanged WinUtil script "+version+", ready to run from disk");
    }
}
