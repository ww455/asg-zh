using dnlib.DotNet;
using dnlib.DotNet.Emit;
using System.Text.Json;
using System.Xml;
using System.Xml.Linq;

var command = args.Length > 0 ? args[0] : "help";
var asmPath = args.Length > 1 ? args[1] : @"E:\asg-zh-master\ASG_Slayed.exe";
var extra = args.Length > 2 ? args[2] : "";

var module = ModuleDefMD.Load(asmPath);

switch (command)
{
    case "analyze":
        CmdAnalyze(module, extra);
        break;
    case "find-strings":
        CmdFindStrings(module, extra);
        break;
    case "find-class":
        CmdFindClass(module, extra);
        break;
    case "generate-csm":
        CmdGenerateCsm(module, extra);
        break;
    case "patch-csm":
        CmdPatchCsm(module, extra);
        break;
    case "replace-strings":
        CmdReplaceStrings(module, extra, args.Length > 3 ? args[3] : "");
        break;
    case "dump-il":
        CmdDumpIl(module, extra);
        break;
    default:
        Console.WriteLine("""
ASM Tool - ASG Assembly Manipulation Tool
Usage: dotnet run -- <asmPath> <command> [args]

Commands:
  analyze <filter>       Analyze classes containing <filter>
  find-strings <pattern> Find strings containing <pattern>
  find-class <pattern>   Find classes containing string <pattern>
  generate-csm [outfile] Extract CSM messages and generate zh-cn.json
  patch-csm [outfile]    Patch assembly with GetLoc calls for CSM units 1 & 2
""");
        break;
}

static void CmdGenerateCsm(ModuleDefMD module, string outputFile)
{
    if (string.IsNullOrEmpty(outputFile))
        outputFile = "zh-cn_csm.json";

    // Stage 1: Find CSM entries from the data class (#-separated compound strings)
    var csmEntries = new List<CsmEntry>();
    string? dataClassName = null;

    foreach (var type in module.Types)
    {
        if (!type.HasMethods) continue;
        foreach (var method in type.Methods)
        {
            if (!method.HasBody) continue;
            foreach (var instr in method.Body.Instructions)
            {
                if (instr.OpCode == OpCodes.Ldstr)
                {
                    var s = (string)instr.Operand!;
                    if (TryParseCsmMessage(s, out var entry) && entry != null)
                    {
                        csmEntries.Add(entry);
                        dataClassName = type.FullName;
                    }
                }
            }
        }
    }

    // Deduplicate by shortName
    var uniqueDataEntries = new Dictionary<string, CsmEntry>();
    foreach (var e in csmEntries)
        if (!uniqueDataEntries.ContainsKey(e.ShortName))
            uniqueDataEntries[e.ShortName] = e;

    Console.WriteLine($"Data class: {dataClassName}");
    Console.WriteLine($"Data entries: {uniqueDataEntries.Count}");

    // Stage 2: Extract ALL alert-type strings from the monitoring class
    var monAlertTypes = new HashSet<string>();
    var monDescriptions = new HashSet<string>();
    var allDescPatterns = new HashSet<string>();

    foreach (var type in module.Types)
    {
        if (!type.HasMethods) continue;
        foreach (var method in type.Methods)
        {
            if (!method.HasBody) continue;
            foreach (var instr in method.Body.Instructions)
            {
                if (instr.OpCode == OpCodes.Ldstr)
                {
                    var s = (string)instr.Operand!;
                    
                    // Collect all strings that look like CSM messages
                    // Alert labels (short all-caps names shown in CSM panel)
                    if (s.Length > 3 && s.Length < 60 && (
                        s.All(c => char.IsUpper(c) || c is ' ' or '_' or '-' or '⚠' or '°' or '#')))
                    {
                        if (s.Contains(" ") || s.Contains("_") || s.Contains("⚠"))
                            monAlertTypes.Add(s);
                    }

                    // Description patterns
                    if (s.Contains(":") && s.Length > 15 && !s.Contains("#") && !s.Contains(".md"))
                    {
                        var trimmed = s.Trim();
                        var hexChars = new HashSet<char>("0123456789ABCDEFabcdef #-.");
                        if (!trimmed.All(c => hexChars.Contains(c)))
                            monDescriptions.Add(trimmed);
                    }

                    // Specific known patterns
                    if (s.EndsWith(": fault.") || s.EndsWith(": fault") ||
                        s.EndsWith(": disconnected.") || s.EndsWith(": disconnected") ||
                        s.Contains("temperature high") || s.Contains("temperature low") ||
                        s.Contains("circuit breaker tripped") || s.Contains("DISCONNECTED") ||
                        s.Contains("LEAK") || s.Contains("SHUTDOWN") || s.Contains("EMERGENCY") ||
                        s.Contains("UNPOWERED") || s.Contains("BUS") || s.Contains("VENTING") ||
                        s.Contains("coils array") || s.Contains("converter") ||
                        s.Contains("BATTERY") || s.Contains("POWER OUTPUT") ||
                        (s.StartsWith("⚠") && s.Length > 3))
                    {
                        allDescPatterns.Add(s);
                    }
                }
            }
        }
    }

    Console.WriteLine($"Monitor alert types: {monAlertTypes.Count}");
    Console.WriteLine($"Monitor descriptions: {monDescriptions.Count}");
    Console.WriteLine($"Pattern matches: {allDescPatterns.Count}");

    // Stage 3: Build runtime JSON
    var unit1 = new Dictionary<string, string>(); // CSM display texts
    var unit2 = new Dictionary<string, string>(); // CSM voice/descriptions

    // Add from data entries
    foreach (var e in uniqueDataEntries.Values)
    {
        if (!string.IsNullOrEmpty(e.AlertType) && e.AlertType != e.ShortName && !e.AlertType.Contains('#'))
            unit1[e.AlertType] = e.AlertType;
        if (!string.IsNullOrEmpty(e.Description) && !e.Description.Contains('#'))
            unit2[e.Description] = e.Description;
    }

    // Add from monitoring class - short alert labels that appear in CSM panel
    foreach (var s in monAlertTypes.OrderBy(x => x))
    {
        if (s == "" || s == " FAULT" || s == ": fault." || s == ": fault" || s == " FAULT " ||
            s.All(c => char.IsDigit(c) || c == '-' || c == '#'))
            continue;
        unit1[s] = s;
    }

    // Add description patterns
    foreach (var s in allDescPatterns.OrderBy(x => x))
    {
        if (s.Length < 3 || s.Contains('#') || s.Contains("SegoeUI") || s.Contains("0#"))
            continue;
        unit2[s] = s;
    }

    // Build runtime dict
    var runtime = new Dictionary<string, Dictionary<string, string>>();
    runtime["1"] = unit1;
    runtime["2"] = unit2;

    var options = new JsonSerializerOptions 
    { 
        WriteIndented = true,
        Encoder = System.Text.Encodings.Web.JavaScriptEncoder.UnsafeRelaxedJsonEscaping
    };
    var json = JsonSerializer.Serialize(runtime, options);
    File.WriteAllText(outputFile, json);

    Console.WriteLine($"\nWritten to: {outputFile}");
    Console.WriteLine($"Unit 1 (CSM display texts): {unit1.Count} entries");
    Console.WriteLine($"Unit 2 (CSM voice/TTS): {unit2.Count} entries");
    
    Console.WriteLine("\n=== Unit 1 Samples ===");
    foreach (var kv in unit1.Take(20))
        Console.WriteLine($"  \"{kv.Key}\"");
    
    Console.WriteLine("\n=== Unit 2 Samples ===");
    foreach (var kv in unit2.Take(20))
        Console.WriteLine($"  \"{kv.Key}\"");
}

static bool TryParseCsmMessage(string s, out CsmEntry? entry)
{
    entry = null;
    // Format: digits#UPPER_CASE_NAME#Description#AlertType
    var parts = s.Split('#');
    if (parts.Length >= 4 && 
        parts[0].All(char.IsDigit) && 
        parts[0].Length >= 5 &&
        parts[1].Any(char.IsUpper) &&
        parts[2].Length > 3)
    {
        entry = new CsmEntry
        {
            Id = parts[0],
            ShortName = parts[1],
            Description = parts[2],
            AlertType = parts[3]
        };
        return true;
    }
    return false;
}

static void CmdAnalyze(ModuleDefMD module, string filter)
{
    Console.WriteLine($"Assembly: {module.Assembly?.Name}");
    Console.WriteLine($"Module: {module.Name}");
    Console.WriteLine($"Total types: {module.Types.Count}");
    Console.WriteLine();

    int count = 0;
    foreach (var type in module.Types)
    {
        if (!string.IsNullOrEmpty(filter) &&
            !type.FullName.Contains(filter, StringComparison.OrdinalIgnoreCase))
            continue;

        if (!type.HasMethods) continue;
        count++;

        Console.WriteLine($"\n=== {type.FullName} ===");
        Console.WriteLine($"  Methods: {type.Methods.Count}");

        foreach (var method in type.Methods)
        {
            if (!method.HasBody) continue;
            Console.WriteLine($"\n  [{method.Name}]");
            Console.WriteLine($"    Body: {method.Body.Instructions.Count} instr");

            var strs = method.Body.Instructions
                .Where(i => i.OpCode == OpCodes.Ldstr)
                .Select(i => (string)i.Operand)
                .Distinct()
                .ToList();
            if (strs.Count > 0)
            {
                Console.WriteLine($"    Strings ({strs.Count}):");
                foreach (var s in strs.Take(20))
                    Console.WriteLine($"      \"{EscapeStr(s)}\"");
                if (strs.Count > 20)
                    Console.WriteLine($"      ... and {strs.Count - 20} more");
            }
        }
    }

    Console.WriteLine($"\nTotal matching types: {count}");
}

static void CmdFindStrings(ModuleDefMD module, string search)
{
    Console.WriteLine($"Searching for string: \"{search}\"\n");
    foreach (var type in module.Types)
    {
        if (!type.HasMethods) continue;
        foreach (var method in type.Methods)
        {
            if (!method.HasBody) continue;
            foreach (var instr in method.Body.Instructions)
            {
                if (instr.OpCode == OpCodes.Ldstr)
                {
                    var s = (string)instr.Operand;
                    if (s.IndexOf(search, StringComparison.OrdinalIgnoreCase) >= 0)
                    {
                        Console.WriteLine($"[{type.FullName}] ::{method.Name}: \"{EscapeStr(s)}\"");
                    }
                }
            }
        }
    }
}

static void CmdFindClass(ModuleDefMD module, string search)
{
    Console.WriteLine($"Searching for class containing string: \"{search}\"\n");
    var found = new HashSet<string>();

    foreach (var type in module.Types)
    {
        if (!type.HasMethods) continue;
        foreach (var method in type.Methods)
        {
            if (!method.HasBody) continue;
            foreach (var instr in method.Body.Instructions)
            {
                if (instr.OpCode == OpCodes.Ldstr)
                {
                    var s = (string)instr.Operand;
                    if (s.IndexOf(search, StringComparison.OrdinalIgnoreCase) >= 0)
                    {
                        found.Add(type.FullName);
                        break;
                    }
                }
            }
        }
    }

    foreach (var f in found.OrderBy(x => x))
        Console.WriteLine($"  {f}");
    Console.WriteLine($"\nTotal: {found.Count}");
}

static void CmdPatchCsm(ModuleDefMD module, string outputFile)
{
    Console.WriteLine("CSM runtime replacement patching\n");

    // Derive assembly output path from input EXE (never overwrite the JSON path)
    var asmOutputPath = !string.IsNullOrEmpty(outputFile) && outputFile.EndsWith(".exe")
        ? outputFile
        : Path.Combine(
            Path.GetDirectoryName(Path.GetFullPath(module.Location)) ?? ".",
            Path.GetFileNameWithoutExtension(module.Location) + "_mod.exe");
    outputFile = null; // prevent accidental use of wrong path

    // Step 1: Load RtLocalizer.dll and get GetLoc method reference
    var exeDir = Path.GetDirectoryName(Path.GetFullPath(module.Location)) ?? ".";
    var rtLocDll = Path.Combine(exeDir, "asg_bin", "rtlocalizer", "bin", "Release", "net10.0", "RtLocalizer.dll");
    if (!File.Exists(rtLocDll))
    {
        Console.WriteLine($"  [ERROR] RtLocalizer.dll not found at {rtLocDll}");
        Console.WriteLine("  Build it first: dotnet build asg_bin/rtlocalizer/");
        return;
    }
    var rtLocAsm = AssemblyDef.Load(rtLocDll);
    var rtLocMod = rtLocAsm.ManifestModule;
    var getLocMethod = FindGetLocMethodRef(module, rtLocMod);
    if (getLocMethod == null)
    {
        Console.WriteLine("  [ERROR] Cannot find StringExtension.GetLoc in RtLocalizer.dll");
        return;
    }

    Console.WriteLine($"  RtLocalizer: {rtLocDll}");
    Console.WriteLine($"  GetLoc ref: {getLocMethod.FullName}");
    Console.WriteLine();

    int totalPatches = 0;

    // ===== Unit 1: CSM display text (ELE9 Incoming/Ongoing methods) =====
    totalPatches += PatchUnit(module, getLocMethod, 1,
        searches: ["Incoming Conditions", "Ongoing Conditions"],
        matchCall: null); // Patch ALL non-framework string calls in these methods

    // ===== Unit 2: CSM voice/TTS =====
    // The CSM message ToString (CSM {0}: [{1}, {2}, {3}]) is in FAWoIYgrlQ6CT9APRAYf.m7iW6RgrvqnRLpE5DNrv
    // TTS playback happens in the voice handler class
    // Search for "CSM {0}" to find CSM message type, then patch its string getters
    totalPatches += PatchUnit(module, getLocMethod, 2,
        searches: ["CSM {0}: [{1}"]);

    // ===== Unit 3: Nav task parameter names (Install methods) =====
    // Patch ALL non-framework string calls in Install methods
    totalPatches += PatchUnit(module, getLocMethod, 3,
        searches: ["uiDialog can't be null"],
        matchCall: null);

    // ===== Unit 4: Map object descriptions (ReadString in Deserialize methods) =====
    totalPatches += PatchUnit4(module, getLocMethod);

    // ===== Unit 5: Flight analyzer chart labels =====
    totalPatches += PatchUnit(module, getLocMethod, 5,
        searches: ["xGrid", "numPts"],
        matchCall: null);

    // ===== Unit 6: Checklist names =====
    totalPatches += PatchUnit(module, getLocMethod, 6,
        searches: ["\u26a0 no checklist"],
        matchCall: null);

    // ===== Unit 7: Crew role names =====
    totalPatches += PatchUnit(module, getLocMethod, 7,
        searches: ["Role"],
        matchCall: null);

    Console.WriteLine($"\n  Total: {totalPatches} patches");

    // Step 3: Save patched assembly
    module.Write(asmOutputPath);
    Console.WriteLine($"\n  Saved: {asmOutputPath}");
    Console.WriteLine("  Done!");
}

/// <summary>Generic unit patcher: find methods containing any search string, then inject GetLoc on matching calls.</summary>
static int PatchUnit(ModuleDefMD module, IMethod getLocMethod, int unitId,
    string[] searches, Predicate<IMethod>? matchCall = null)
{
    int patched = 0;
    foreach (var m in module.Types.SelectMany(t => t.Methods))
    {
        if (!m.HasBody) continue;
        if (!searches.Any(s => ContainsString(m, s))) continue;
        int n = InjectGetLocOnStringCalls(m, getLocMethod, unitId, matchCall);
        if (n > 0)
        {
            Console.WriteLine($"  [Unit {unitId}] Patched {n} sites in [{m.DeclaringType?.FullName}] ::{m.Name}");
            patched += n;
        }
    }
    return patched;
}

/// <summary>Unit 4: Map object descriptions - find ALL ReadString() calls on BinaryReader and inject GetLoc(4).</summary>
static int PatchUnit4(ModuleDefMD module, IMethod getLocMethod)
{
    int patched = 0;
    foreach (var m in module.Types.SelectMany(t => t.Methods))
    {
        if (!m.HasBody) continue;
        m.Body.SimplifyBranches();
        var instrs = m.Body.Instructions;
        var toInject = new List<(int Index, Instruction Instr1, Instruction Instr2)>();

        for (int i = 0; i < instrs.Count; i++)
        {
            var instr = instrs[i];
            if (instr.OpCode != OpCodes.Callvirt && instr.OpCode != OpCodes.Call) continue;
            var calledMethod = instr.Operand as IMethod;
            if (calledMethod?.MethodSig == null) continue;
            if (calledMethod.Name != "ReadString") continue;
            if (calledMethod.DeclaringType?.FullName != "System.IO.BinaryReader") continue;

            // Check not already patched (next is our GetLoc call)
            int nextIdx = i + 1;
            bool skip = false;
            if (nextIdx < instrs.Count)
            {
                var nextInstr = instrs[nextIdx];
                if (nextInstr.OpCode == OpCodes.Ldc_I4) { try { if (nextInstr.GetLdcI4Value() == 4) skip = true; } catch { } }
                if (!skip && nextInstr.OpCode == OpCodes.Call && ReferenceEquals(nextInstr.Operand, getLocMethod)) skip = true;
            }
            if (skip) continue;

            toInject.Add((nextIdx,
                Instruction.Create(OpCodes.Ldc_I4, 4),
                Instruction.Create(OpCodes.Call, getLocMethod)));
        }

        for (int pi = toInject.Count - 1; pi >= 0; pi--)
        {
            var (idx, i1, i2) = toInject[pi];
            instrs.Insert(idx, i1);
            instrs.Insert(idx + 1, i2);
        }
        if (toInject.Count > 0)
        {
            m.Body.OptimizeBranches();
            m.Body.UpdateInstructionOffsets();
            m.Body.MaxStack = (ushort)(m.Body.MaxStack + 1);
            Console.WriteLine($"  [Unit 4] Patched {toInject.Count} sites in [{m.DeclaringType?.FullName}] ::{m.Name}");
            patched += toInject.Count;
        }
    }
    return patched;
}

static bool ContainsString(MethodDef method, string search)
{
    foreach (var instr in method.Body.Instructions)
    {
        if (instr.OpCode == OpCodes.Ldstr)
        {
            var s = (string)instr.Operand;
            if (s.IndexOf(search, StringComparison.OrdinalIgnoreCase) >= 0)
                return true;
        }
    }
    return false;
}

static IMethod? FindGetLocMethodRef(ModuleDefMD targetModule, ModuleDef rtLocModule)
{
    foreach (var t in rtLocModule.Types)
    {
        if (t.Name == "StringExtension")
        {
            foreach (var m in t.Methods)
            {
                if (m.Name == "GetLoc" && m.IsStatic && m.Parameters.Count == 2)
                {
                    return targetModule.Import(m);
                }
            }
        }
    }
    return null;
}

static int InjectGetLocOnStringCalls(MethodDef method, IMethod getLocMethod, int unitId,
    Predicate<IMethod>? matchCall = null)
{
    // Simplify branches first to prevent "branch too far" errors after code injection
    method.Body.SimplifyBranches();

    var instrs = method.Body.Instructions;
    var toInject = new List<(int Index, Instruction Instr1, Instruction Instr2)>();
    int patches = 0;

    // Build set of .NET types to skip (framework methods don't need GetLoc)
    var frameworkDecls = new HashSet<string>(StringComparer.Ordinal)
    {
        "System.String", "System.Object", "System.Exception",
        "System.Text.StringBuilder", "System.Console", "System.IO."
    };

    for (int i = 0; i < instrs.Count; i++)
    {
        var instr = instrs[i];
        if (instr.OpCode != OpCodes.Callvirt && instr.OpCode != OpCodes.Call)
            continue;

        var calledMethod = instr.Operand as IMethod;
        if (calledMethod?.MethodSig == null) continue;

        // Only target methods that return System.String
        var retType = calledMethod.MethodSig.GetRetType()?.RemovePinnedAndModifiers();
        if (retType is not CorLibTypeSig sig || sig.ElementType != ElementType.String)
            continue;

        // Skip .NET framework string methods
        var declType = calledMethod.DeclaringType;
        if (declType != null)
        {
            string fn = declType.FullName;
            bool isFramework = false;
            foreach (var fw in frameworkDecls)
                if (fn.StartsWith(fw)) { isFramework = true; break; }
            if (isFramework) continue;
        }

        // Apply unit-specific call filter
        if (matchCall != null && !matchCall(calledMethod))
            continue;

        // Skip if already patched (next instruction is our GetLoc call)
        int nextIdx = i + 1;
        if (nextIdx < instrs.Count)
        {
            var nextInstr = instrs[nextIdx];
            bool alreadyPatched = false;
            if (nextInstr.OpCode == OpCodes.Ldc_I4)
            {
                try { if (nextInstr.GetLdcI4Value() == unitId) alreadyPatched = true; } catch { }
            }
            if (!alreadyPatched && nextInstr.OpCode == OpCodes.Call && ReferenceEquals(nextInstr.Operand, getLocMethod))
                alreadyPatched = true;
            if (alreadyPatched) continue;
        }
        // (no consumption check needed - GetLoc only transforms the string on the stack)

        var ldcI4 = Instruction.Create(OpCodes.Ldc_I4, unitId);
        var callInstr = Instruction.Create(OpCodes.Call, getLocMethod);
        toInject.Add((i + 1, ldcI4, callInstr));
        patches++;
    }

    // Apply injections in reverse order to preserve instruction indices
    for (int pi = toInject.Count - 1; pi >= 0; pi--)
    {
        var (idx, instr1, instr2) = toInject[pi];
        instrs.Insert(idx, instr1);
        instrs.Insert(idx + 1, instr2);
    }

    if (patches > 0)
    {
        method.Body.OptimizeBranches();
        method.Body.UpdateInstructionOffsets();
        method.Body.MaxStack = (ushort)(method.Body.MaxStack + 1);
    }

    return patches;
}

static void CmdReplaceStrings(ModuleDefMD module, string xlfDir, string excludeTmx)
{
    Console.WriteLine("String-level precise replacement\n");

    // Derive output path: <original>_static.exe
    var asmOutputPath = Path.Combine(
        Path.GetDirectoryName(Path.GetFullPath(module.Location)) ?? ".",
        Path.GetFileNameWithoutExtension(module.Location) + "_static.exe");

    // Step 1: Load translation dictionary from merged XLF files
    var transDict = new Dictionary<string, string>();
    int xlfCount = 0, entryCount = 0;
    int excludedCount = 0;

    if (!Directory.Exists(xlfDir))
    {
        Console.WriteLine($"  [ERROR] XLF directory not found: {xlfDir}");
        return;
    }

    // Step 1a: Load runtime strings to exclude from static replacement
    var runtimeStrings = new HashSet<string>();
    if (!string.IsNullOrEmpty(excludeTmx) && File.Exists(excludeTmx))
    {
        try
        {
            // TMX has DTD which causes XDocument issues; use XmlReader to skip DTD
            var settings = new XmlReaderSettings { DtdProcessing = DtdProcessing.Ignore };
            using var reader = XmlReader.Create(excludeTmx, settings);
            var tmx = XDocument.Load(reader);
            foreach (var tu in tmx.Descendants("tu"))
            {
                string? enSource = null;
                foreach (var tuv in tu.Elements("tuv"))
                {
                    var lang = tuv.Attribute("lang")?.Value;
                    var seg = tuv.Element("seg")?.Value;
                    if (lang == "en-US" && seg != null && seg != "/div")
                        enSource = seg;
                }
                if (enSource != null)
                    runtimeStrings.Add(enSource);
            }
            Console.WriteLine($"  Runtime strings loaded (from TMX): {runtimeStrings.Count}");
        }
        catch (Exception ex)
        {
            Console.WriteLine($"  [WARN] Failed to load exclude TMX: {ex.Message}");
        }
    }
    else if (!string.IsNullOrEmpty(excludeTmx))
    {
        Console.WriteLine($"  [WARN] Exclude TMX not found: {excludeTmx}");
    }

    foreach (var xlfFile in Directory.GetFiles(xlfDir, "*.xlf"))
    {
        xlfCount++;
        try
        {
            var xml = XDocument.Load(xlfFile);
            XNamespace ns = "urn:oasis:names:tc:xliff:document:2.0";
            foreach (var seg in xml.Descendants(ns + "segment"))
            {
                var source = seg.Element(ns + "source")?.Value;
                var target = seg.Element(ns + "target")?.Value;
                if (string.IsNullOrEmpty(source) || string.IsNullOrEmpty(target)) continue;
                if (source == target) continue; // untranslated (code identifiers etc.)
                if (source.StartsWith("__IGNORABLE")) continue;
                // Skip runtime GetLoc strings (they should be handled dynamically)
                if (runtimeStrings.Contains(source))
                {
                    excludedCount++;
                    continue;
                }
                if (!transDict.ContainsKey(source))
                {
                    transDict[source] = target;
                    entryCount++;
                }
            }
        }
        catch (Exception ex)
        {
            Console.WriteLine($"  [WARN] Skipping {Path.GetFileName(xlfFile)}: {ex.Message}");
        }
    }

    Console.WriteLine($"  XLF files loaded: {xlfCount}");
    Console.WriteLine($"  Unique translation entries (en→zh): {entryCount}");
    Console.WriteLine($"  Excluded (runtime/GetLoc strings): {excludedCount}");
    Console.WriteLine();

    // Step 2: Pre-scan all methods for I/O context
    var ioMethods = new HashSet<MethodDef>();
    foreach (var type in module.Types)
    {
        foreach (var method in type.Methods)
        {
            if (!method.HasBody) continue;
            if (HasIOContext(method))
                ioMethods.Add(method);
        }
    }
    Console.WriteLine($"  Methods flagged as I/O context: {ioMethods.Count}");
    Console.WriteLine();

    // Step 3: Replace matching ldstr with safety checks
    int replaced = 0, skipped = 0;

    foreach (var type in module.Types)
    {
        foreach (var method in type.Methods)
        {
            if (!method.HasBody) continue;
            bool methodHasIO = ioMethods.Contains(method);

            foreach (var instr in method.Body.Instructions)
            {
                if (instr.OpCode != OpCodes.Ldstr) continue;
                var s = (string)instr.Operand!;
                if (string.IsNullOrEmpty(s)) continue;

                if (!transDict.TryGetValue(s, out var target)) continue;
                if (s == target) continue;

                // Safety check: skip if looks like path/code/format
                if (ShouldSkipReplacement(s, methodHasIO))
                {
                    skipped++;
                    continue;
                }

                instr.Operand = target;
                replaced++;
            }
        }
    }

    Console.WriteLine($"  Strings replaced: {replaced}");
    Console.WriteLine($"  Strings skipped (unsafe): {skipped}");
    Console.WriteLine();

    // Step 4: Save patched assembly
    try
    {
        module.Write(asmOutputPath);
        Console.WriteLine($"  Saved: {asmOutputPath}");
        Console.WriteLine("  Done!");
    }
    catch (Exception ex)
    {
        Console.WriteLine($"  [ERROR] Failed to save: {ex.Message}");
    }
}

/// <summary>Check if method contains I/O-related calls (Path, Directory, File, Assembly, Type).</summary>
static bool HasIOContext(MethodDef method)
{
    foreach (var instr in method.Body.Instructions)
    {
        if (instr.OpCode != OpCodes.Call && instr.OpCode != OpCodes.Callvirt && instr.OpCode != OpCodes.Newobj)
            continue;
        if (instr.Operand is IMethod called)
        {
            var declType = called.DeclaringType;
            if (declType == null) continue;
            string fn = declType.FullName;
            // System.IO namespace → definitely I/O
            if (fn.StartsWith("System.IO", StringComparison.Ordinal)) return true;
            // System.Reflection → assembly loading, type resolution
            if (fn.StartsWith("System.Reflection", StringComparison.Ordinal)) return true;
            // System.Type.GetType → dynamic type loading by name string
            if (fn == "System.Type" && (called.Name == "GetType" || called.Name == "GetTypeFromHandle")) return true;
        }
    }
    return false;
}

/// <summary>Heuristic: should this string be skipped (not replaced) to avoid breaking game logic?</summary>
static bool ShouldSkipReplacement(string s, bool methodHasIO)
{
    // 1) Path separators → file/directory paths
    if (s.Contains('\\') || s.Contains('/')) return true;

    // 2) Starts with '.' → factory/suffix names (.mdl20kVMainTieBreaker, .soundEmitterFactory)
    if (s.StartsWith('.')) return true;

    // 3) Starts with '_' → private field names (_status, _accWear)
    if (s.StartsWith('_')) return true;

    // 4) Format placeholders → used for string formatting, not raw UI text
    if (s.Contains("{0}")) return true;

    // 5) File extensions → resource references
    string[] extensions = { ".json", ".xml", ".md", ".exe", ".dll", ".txt", ".mdl", ".png", ".wav", ".ogg", ".cs", ".unity" };
    foreach (var ext in extensions)
        if (s.EndsWith(ext, StringComparison.OrdinalIgnoreCase)) return true;

    // 6) Very short strings (1-2 chars) → operators, separators
    if (s.Length <= 2) return true;

    // 7) All-numeric → IDs, counts, indices
    if (s.All(c => char.IsDigit(c) || c is '-' or '+' or '.')) return true;

    // 8) Pure code identifier (ASCII alphanumeric + underscore, no spaces)
    //    This catches "renderer", "staticUpdater", "ESCU", "Environment", "Count" etc.
    //    These are ambiguous (could be UI or code), so we conservatively skip them
    //    unless the method has NO I/O context → then the string is likely UI text
    if (IsCodeIdentifier(s))
    {
        // In a method without I/O context, it might still be UI text
        // But we're conservative: skip unless it has clear UI characteristics
        // (multi-word, contains special chars, etc.)
        if (methodHasIO) return true; // in I/O → definitely skip
        // Even without I/O, single-word English might be a config key, property name etc.
        // Only replace if string looks like obvious UI (multi-word, contains UI patterns)
        // For safety: skip pure identifiers even without I/O context
        // UNLESS the string contains non-ASCII chars (already translated in old version)
        return s.All(c => c < 128); // skip pure ASCII identifiers
    }

    // 9) Method has I/O context → skip ALL replacements in this method
    if (methodHasIO) return true;

    return false; // safe to replace
}

/// <summary>Check if string looks like a code identifier (alphanumeric + underscore, no spaces).</summary>
static bool IsCodeIdentifier(string s)
{
    if (string.IsNullOrEmpty(s)) return false;
    // Must start with letter or underscore
    char first = s[0];
    if (!char.IsLetter(first) && first != '_') return false;
    // Rest must be letters, digits, or underscore
    return s.All(c => char.IsLetterOrDigit(c) || c == '_');
}

static void CmdDumpIl(ModuleDefMD module, string filter)
{
    Console.WriteLine($"Dumping IL for: {filter}\n");
    foreach (var t in module.Types)
    {
        if (!string.IsNullOrEmpty(filter) && t.FullName.IndexOf(filter, StringComparison.OrdinalIgnoreCase) < 0) continue;
        if (!t.HasMethods) continue;
        foreach (var m in t.Methods)
        {
            if (!m.HasBody) continue;
            Console.WriteLine($"=== [{t.FullName}] ::{m.Name} ({m.Body.Instructions.Count} instr) ===");
            foreach (var instr in m.Body.Instructions)
            {
                string operand = instr.Operand?.ToString() ?? "";
                Console.WriteLine($"  {instr.Offset:X4}: {instr.OpCode.Name,-10} {operand}");
            }
            Console.WriteLine();
        }
    }
}

static string EscapeStr(string s) =>
    s.Replace("\\", "\\\\").Replace("\"", "\\\"").Replace("\n", "\\n").Replace("\r", "\\r").Replace("\t", "\\t");

record CsmEntry
{
    public string Id { get; set; } = "";
    public string ShortName { get; set; } = "";
    public string Description { get; set; } = "";
    public string AlertType { get; set; } = "";
}
