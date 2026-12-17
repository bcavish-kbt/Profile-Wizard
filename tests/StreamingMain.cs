using System;
using System.IO;
static class StreamingOnly
{
    static void Main(){string root=Path.Combine(AppDomain.CurrentDomain.BaseDirectory,"streaming-"+Guid.NewGuid().ToString("N"));Directory.CreateDirectory(root);StreamingTests.Run(root);Console.WriteLine("Artifacts: "+root);}
}
