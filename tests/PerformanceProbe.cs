using System;
using System.Diagnostics;
using System.Security.Cryptography;

static class PerformanceProbe
{
    static void Main()
    {
        byte[] sample = new byte[64 * 1024 * 1024];
        using (var managed = SHA256.Create())
        using (var native = new SHA256Cng())
        {
            var clock = Stopwatch.StartNew(); var expected = managed.ComputeHash(sample); clock.Stop();
            Console.WriteLine(managed.GetType().Name + ": " + clock.Elapsed.TotalSeconds.ToString("F3") + " seconds / 64 MiB");
            clock.Restart(); var actual = native.ComputeHash(sample); clock.Stop();
            if (BitConverter.ToString(expected) != BitConverter.ToString(actual)) throw new Exception("Digest mismatch.");
            Console.WriteLine("SHA256Cng: " + clock.Elapsed.TotalSeconds.ToString("F3") + " seconds / 64 MiB (matching digest)");
        }
    }
}
