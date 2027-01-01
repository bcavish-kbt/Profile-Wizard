using System;
using System.IO;
static class DomainTestsRunner
{
    static void Main(){string root=Path.Combine(AppDomain.CurrentDomain.BaseDirectory,"domain-tests-"+Guid.NewGuid().ToString("N"));Directory.CreateDirectory(root);DomainToolTests.Run(root);}
}
