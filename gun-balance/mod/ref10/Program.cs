// The headset runs .NET 10, this PC has the .NET 9 SDK: copies its reference files with version 10 on them, so the mod asks for what the headset has.
// ref10 <ref folder> <out folder>      ref10 <dll> = show what a dll asks for      ref10 -six <dll> = make it ask for .NET 6
using Mono.Cecil;
if (args.Length == 1) { foreach (var a in AssemblyDefinition.ReadAssembly(args[0]).MainModule.AssemblyReferences) Console.WriteLine(a.Name + " " + a.Version); return; }
if (args[0] == "-six")   // the finished mod asks for .NET 6 like the game's other mods, so any newer one will do
{
    var m = AssemblyDefinition.ReadAssembly(new MemoryStream(File.ReadAllBytes(args[1]))); foreach (var r in m.MainModule.AssemblyReferences) if (r.Version.Major == 10) r.Version = new Version(6, 0, 0, 0);
    m.Write(args[1]); return;
}
Directory.CreateDirectory(args[1]);
foreach (var f in Directory.GetFiles(args[0], "*.dll"))
{
    using var a = AssemblyDefinition.ReadAssembly(f); Version V(Version v) => v.Major == 9 && v.Minor == 0 ? new Version(10, 0, 0, 0) : v;
    a.Name.Version = V(a.Name.Version); foreach (var r in a.MainModule.AssemblyReferences) r.Version = V(r.Version);
    a.Write(Path.Combine(args[1], Path.GetFileName(f)));
}
