using System;
using System.IO;
using System.Reflection;
static class ProfileRepairScopeTests
{
    static int Main(string[] args){try{var type=Assembly.LoadFrom(args[0]).GetType("ProfileDirectoryRepairTool");string expected=(string)type.GetField("Computer",BindingFlags.NonPublic|BindingFlags.Static).GetRawConstantValue();if(Environment.MachineName.Equals(expected,StringComparison.OrdinalIgnoreCase))throw new Exception("Do not run this wrong-machine test on the affected laptop.");try{type.GetMethod("Guard",BindingFlags.NonPublic|BindingFlags.Static).Invoke(null,null);throw new Exception("Wrong-machine guard did not block.");}catch(TargetInvocationException ex){if(!(ex.InnerException is IOException)||!ex.InnerException.Message.StartsWith("This repair is scoped to "))throw;Console.WriteLine("PASS repair guard refuses this non-target PC without profile changes: "+ex.InnerException.Message);}return 0;}catch(Exception ex){Console.Error.WriteLine(ex);return 1;}}
}
