using dnlib.DotNet;
using dnlib.DotNet.Emit;

var asmPath = @"E:\asg-zh-master\ASG_Slayed.exe";
var module = ModuleDefMD.Load(asmPath);

// Find the monitoring class
var monClass = module.Types.FirstOrDefault(t => t.FullName.Contains("URyvFxgQiBEkfo1p9YdF"));
if (monClass == null) { Console.WriteLine("Not found"); return; }

Console.WriteLine($"Class: {monClass.FullName}");
Console.WriteLine($"Methods: {monClass.Methods.Count}");

var allStrings = new HashSet<string>();

foreach (var method in monClass.Methods)
{
    if (!method.HasBody) continue;
    var strs = method.Body.Instructions
        .Where(i => i.OpCode == OpCodes.Ldstr)
        .Select(i => (string)i.Operand)
        .Distinct()
        .ToList();
    
    // Only show methods with meaningful CSM strings
    var csmStrs = strs.Where(s => 
        s.Contains("⚠") || s.Contains(" FAULT") || s.Contains(" TRIPPED") || 
        s.Contains(" DISCONNECTED") || s.Contains(" UNPOWERED") ||
        s.Contains(" HIGH") || s.Contains(" LOW") || s.Contains(" LEAK") ||
        s.Contains(": fault") || s.Contains(": temperature") || s.Contains(": disconnected") ||
        s.Contains(": voltage") || s.Contains("EMERGENCY") || s.Contains("SHUTDOWN") ||
        s.Length > 10
    ).ToList();
    
    if (csmStrs.Count > 0)
    {
        Console.WriteLine($"\n[{method.Name}] ({strs.Count} strs, {csmStrs.Count} csm):");
        foreach (var s in csmStrs)
        {
            allStrings.Add(s);
            Console.WriteLine($"  \"{s}\"");
        }
    }
}

Console.WriteLine($"\n\n=== ALL UNIQUE CSM STRINGS: {allStrings.Count} ===");
foreach (var s in allStrings.OrderBy(x => x))
    Console.WriteLine($"  \"{s}\"");
