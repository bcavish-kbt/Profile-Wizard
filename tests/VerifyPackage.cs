using System;
using System.Linq;
using ProfileWizard;

static class VerifyPackage
{
    static void Main(string[] args)
    {
        if (args.Length != 1) throw new ArgumentException("Specify a package folder. This command only reads it.");
        var package = Migration.Read(args[0]);
        var progress = new ProgressTracker();
        Migration.Verify(args[0], package, Console.WriteLine, progress);
        Console.WriteLine("Verified " + package.Profiles.Sum(p => p.Files.Count) + " files; elapsed " + ProgressStatus.Duration(progress.Snapshot().Elapsed));
        Console.WriteLine("Printer-only failure: " + Migration.PrinterOnlyFailure(package));
    }
}
