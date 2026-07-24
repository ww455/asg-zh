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
    case "classify-context":
        CmdClassifyContext(module, extra);
        break;
    case "inject-hook":
        CmdInjectHook(module, extra);
        break;
    case "dump-il":
        CmdDumpIl(module, extra);
        break;
    case "extract-strings":
        CmdExtractStrings(module, extra);
        break;
    default:
        Console.WriteLine("""
ASM Tool - ASG Assembly Manipulation Tool
Usage: dotnet run -- <command> [asmPath] [args]

Commands:
  analyze <filter>            Analyze classes containing <filter>
  find-strings <pattern>      Find strings containing <pattern>
  find-class <pattern>        Find classes containing string <pattern>
  generate-csm [outfile]      Extract CSM messages and generate zh-cn.json
  patch-csm [outfile]         Patch assembly with GetLoc calls for CSM units 1 & 2
  replace-strings <xlfDir> [excludeTmx]  Static string replacement
  inject-hook <hookDll>       Inject Hook.Init() call at assembly entry point
  classify-context [outfile]  Classify ldstr as UI/assertion/exception via IL context
  dump-il <filter>            Dump IL for matching types
  extract-strings [outfile]   Extract ALL strings + detect Concat/Format patterns → CSV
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
    var rtLocDll = Path.Combine(exeDir, "tools", "rtlocalizer", "bin", "Release", "net48", "RtLocalizer.dll");
    if (!File.Exists(rtLocDll))
    {
        Console.WriteLine($"  [ERROR] RtLocalizer.dll not found at {rtLocDll}");
        Console.WriteLine("  Build it first: dotnet build tools/rtlocalizer/");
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

    // ===== Render-call wrapper injection (set_Text + DrawText + TextLayout.ctor) =====
    // Catches text from non-ldstr sources (variables, properties, method returns)
    // that flow into WinForms controls or Direct2D DrawText.
    totalPatches += InjectRenderCallWrappersMod(module, rtLocMod);

    Console.WriteLine($"\n  Total: {totalPatches} patches");

    // Step 3: Save patched assembly
    var opts = new dnlib.DotNet.Writer.ModuleWriterOptions(module);
    opts.MetadataOptions.Flags |= dnlib.DotNet.Writer.MetadataFlags.KeepOldMaxStack;
    module.Write(asmOutputPath, opts);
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

/// <summary>Find a static method by name with exact parameter count in RtLocalizer (for non-GetLoc methods).</summary>
static IMethod? FindRtLocMethodRef(ModuleDefMD targetModule, ModuleDef rtLocModule, int paramCount, string methodName)
{
    foreach (var t in rtLocModule.Types)
    {
        if (t.Name == "StringExtension")
        {
            foreach (var m in t.Methods)
            {
                if (m.Name == methodName && m.IsStatic && m.Parameters.Count == paramCount)
                {
                    return targetModule.Import(m);
                }
            }
        }
    }
    return null;
}

/// <summary>Replace rendering call sites with wrapper methods (set_Text ➔ SetTextLoc, etc.).</summary>
static int InjectRenderCallWrappersMod(ModuleDefMD module, ModuleDef rtLocMod)
{
    var setTextLoc = FindRtLocMethodRef(module, rtLocMod, 2, "SetTextLoc");
    var drawTextLoc = FindRtLocMethodRef(module, rtLocMod, 5, "DrawTextLoc");
    var getLocStr = FindRtLocMethodRef(module, rtLocMod, 1, "GetLoc");

    if (setTextLoc == null) Console.WriteLine("  [RenderWrappers] WARN: SetTextLoc not found");
    if (drawTextLoc == null) Console.WriteLine("  [RenderWrappers] WARN: DrawTextLoc not found");
    if (getLocStr == null) Console.WriteLine("  [RenderWrappers] WARN: GetLoc(string) not found");

    int setTextCount = 0, textLayoutCount = 0, drawTextCount = 0;

    foreach (var type in module.Types)
    {
        foreach (var method in type.Methods)
        {
            if (!method.HasBody) continue;

            bool methodModified = false;
            var instrs = method.Body.Instructions;
            for (int i = 0; i < instrs.Count; i++)
            {
                var instr = instrs[i];
                if (instr.Operand is not IMethod mr) continue;

                var declType = mr.DeclaringType?.FullName ?? "";
                var methName = mr.Name ?? "";

                // Case 1: Control.set_Text(string) → SetTextLoc(object, string)
                if (setTextLoc != null
                    && (instr.OpCode == OpCodes.Callvirt || instr.OpCode == OpCodes.Call)
                    && methName == "set_Text"
                    && declType.Contains("System.Windows.Forms.Control"))
                {
                    instr.OpCode = OpCodes.Call;
                    instr.Operand = setTextLoc;
                    setTextCount++; methodModified = true;
                }
                // Case 2: TextLayout.ctor → store args, GetLoc text, re-push, newobj
                // newobj stays unchanged (CLR requirement for obfuscated code).
                // Instead, we intercept the text on the stack BEFORE newobj fires:
                //   stloc factory  (pop all 5 ctor args to locals)
                //   stloc text
                //   stloc format
                //   stloc width
                //   stloc height
                //   ldloc text      (load text back)
                //   call GetLoc     (translate)
                //   stloc text      (save translated back)
                //   ldloc factory   (re-push all 5 args)
                //   ldloc text
                //   ldloc format
                //   ldloc width
                //   ldloc height
                //   newobj ...      (original, unchanged — CLR is happy)
                else if (getLocStr != null
                    && instr.OpCode == OpCodes.Newobj
                    && methName == ".ctor"
                    && declType == "SharpDX.DirectWrite.TextLayout")
                {
                    // ctor signature: .ctor(IDisposable factory, string text, TextFormat format, float width, float height)
                    var factoryVar = new Local(module.CorLibTypes.Object);
                    var textVar = new Local(module.CorLibTypes.String);
                    var formatVar = new Local(module.CorLibTypes.Object);
                    var widthVar = new Local(module.CorLibTypes.Single);
                    var heightVar = new Local(module.CorLibTypes.Single);

                    method.Body.Variables.Add(factoryVar);
                    method.Body.Variables.Add(textVar);
                    method.Body.Variables.Add(formatVar);
                    method.Body.Variables.Add(widthVar);
                    method.Body.Variables.Add(heightVar);

                    // Build the intercept sequence.
                    // Stack before newobj (bottom→top): [factory, text, format, width, height]
                    // CLR pops from TOP, so stloc order must be height→width→format→text→factory.
                    var patchInstrs = new Instruction[]
                    {
                        Instruction.Create(OpCodes.Stloc, heightVar),   // pop height
                        Instruction.Create(OpCodes.Stloc, widthVar),    // pop width
                        Instruction.Create(OpCodes.Stloc, formatVar),   // pop format
                        Instruction.Create(OpCodes.Stloc, textVar),     // pop text ← THIS is what we translate
                        Instruction.Create(OpCodes.Stloc, factoryVar),  // pop factory
                        Instruction.Create(OpCodes.Ldloc, textVar),     // load text
                        Instruction.Create(OpCodes.Call, getLocStr),    // GetLoc(text) → translated text
                        Instruction.Create(OpCodes.Stloc, textVar),     // save translated text back
                        Instruction.Create(OpCodes.Ldloc, factoryVar),  // re-push factory
                        Instruction.Create(OpCodes.Ldloc, textVar),     // re-push translated text
                        Instruction.Create(OpCodes.Ldloc, formatVar),   // re-push format
                        Instruction.Create(OpCodes.Ldloc, widthVar),    // re-push width
                        Instruction.Create(OpCodes.Ldloc, heightVar),   // re-push height
                    };

                    // Insert before newobj (in reverse order to maintain forward sequence)
                    for (int j = patchInstrs.Length - 1; j >= 0; j--)
                        instrs.Insert(i, patchInstrs[j]);

                    i += patchInstrs.Length;
                    textLayoutCount++; methodModified = true;
                }
                // Case 3: RenderTarget.DrawText → DrawTextLoc
                else if (drawTextLoc != null
                    && (instr.OpCode == OpCodes.Callvirt || instr.OpCode == OpCodes.Call)
                    && methName == "DrawText"
                    && declType.Contains("SharpDX.Direct2D1.RenderTarget"))
                {
                    instr.OpCode = OpCodes.Call;
                    instr.Operand = drawTextLoc;
                    drawTextCount++; methodModified = true;
                }
                }

                // Increase max stack and fix branches for obfuscated methods.
                // TextLayout intercept adds 13 IL instructions which can overflow short branches.
                if (methodModified) { method.Body.MaxStack = 32; method.Body.SimplifyBranches(); }
            }
        }

    int total = setTextCount + textLayoutCount + drawTextCount;
    if (total > 0)
        Console.WriteLine($"  [RenderWrappers] Replaced {setTextCount} set_Text, {textLayoutCount} TextLayout.ctor, {drawTextCount} DrawText calls");
    return total;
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

/// <summary>Inject a call to AsgTextHook.Hook.Init() at the assembly entry point.</summary>
static void CmdInjectHook(ModuleDefMD module, string hookDllPath)
{
    if (string.IsNullOrEmpty(hookDllPath) || !File.Exists(hookDllPath))
    {
        Console.WriteLine("[ERROR] Hook DLL path is required and must exist:");
        Console.WriteLine("  dotnet run -- inject-hook <path-to-AsgTextHook.dll>");
        return;
    }

    Console.WriteLine($"Hook DLL: {hookDllPath}\n");

    // Step 1: Load the hook assembly and find Hook.Init()
    var hookAsm = AssemblyDef.Load(hookDllPath);
    var hookMod = hookAsm.ManifestModule;
    IMethod? initMethod = null;

    foreach (var t in hookMod.Types)
    {
        if (t.Name == "Hook")
        {
            foreach (var m in t.Methods)
            {
                if (m.Name == "Init" && m.IsStatic && m.Parameters.Count == 0)
                {
                    initMethod = module.Import(m);
                    break;
                }
            }
        }
    }

    if (initMethod == null)
    {
        Console.WriteLine("[ERROR] Cannot find Hook.Init() in hook DLL");
        return;
    }
    Console.WriteLine($"Found: {initMethod.FullName}");

    // Step 2: Find the assembly entry point
    var entryPoint = module.ManagedEntryPoint as MethodDef;
    if (entryPoint == null || !entryPoint.HasBody)
    {
        Console.WriteLine("[ERROR] Cannot find managed entry point in target assembly");
        Console.WriteLine($"  ManagedEntryPoint type: {module.ManagedEntryPoint?.GetType().Name ?? "null"}");
        return;
    }
    Console.WriteLine($"Entry point: [{entryPoint.DeclaringType?.FullName}] ::{entryPoint.Name} ({entryPoint.Body.Instructions.Count} instr)\n");

    // Step 3: Inject call to Hook.Init() at position 0 (before existing code)
    var body = entryPoint.Body;
    body.SimplifyBranches();

    // Check not already injected
    bool alreadyInjected = body.Instructions.Any(i =>
        i.OpCode == OpCodes.Call && ReferenceEquals(i.Operand, initMethod));
    if (alreadyInjected)
    {
        Console.WriteLine("[OK] Hook.Init() already injected — nothing to do.");
        return;
    }

    // Insert at start
    body.Instructions.Insert(0, Instruction.Create(OpCodes.Call, initMethod));
    body.OptimizeBranches();
    body.UpdateInstructionOffsets();
    body.MaxStack = (ushort)Math.Max((int)body.MaxStack, 1);

    // Step 4: Save
    var outputPath = Path.Combine(
        Path.GetDirectoryName(Path.GetFullPath(module.Location)) ?? ".",
        Path.GetFileNameWithoutExtension(module.Location) + "_hooked.exe");
    module.Write(outputPath);

    Console.WriteLine($"Injected Hook.Init() at entry point start.");
    Console.WriteLine($"Saved: {outputPath}");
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

static void CmdClassifyContext(ModuleDefMD module, string outputFile)
{
    if (string.IsNullOrEmpty(outputFile))
        outputFile = "classify_context.json";

    Console.WriteLine("Classifying ldstr by direct call-site context...\n");

    // For each string, collect the DIRECT observed contexts (not method-level heuristics)
    var perString = new Dictionary<string, HashSet<string>>();
    int totalMethods = 0, totalLdstr = 0;

    // Pre-build set of well-known non-UI consumer signatures
    // Format: "TypeFullName::MethodName" or "TypeFullName::.ctor" for constructors
    var nonUiConsumers = new Dictionary<string, string>(StringComparer.Ordinal)
    {
        // Assertions
        ["System.Diagnostics.Debug::Assert"] = "assert_debug",
        ["System.Diagnostics.Contracts.Contract::Requires"] = "assert_contract",
        ["System.Diagnostics.Contracts.Contract::Assert"] = "assert_contract",
        ["System.Diagnostics.Contracts.Contract::Ensures"] = "assert_contract",
        ["System.Runtime.CompilerServices.CallSiteOps::SetNotable"] = "assert_debug",

        // Logging
        ["System.Console::WriteLine"] = "console_log",
        ["System.Console::Write"] = "console_log",
        ["System.Diagnostics.Debug::WriteLine"] = "debug_log",
        ["System.Diagnostics.Debug::Write"] = "debug_log",
        ["System.Diagnostics.Debug::Print"] = "debug_log",
        ["System.Diagnostics.Debug::Fail"] = "debug_log",
        ["System.Diagnostics.Trace::WriteLine"] = "debug_log",
        ["System.Diagnostics.Trace::Write"] = "debug_log",

        // nameof
        ["System.Runtime.CompilerServices.CallSiteOps::NameOf"] = "nameof",
    };

    foreach (var type in module.Types)
    {
        foreach (var method in type.Methods)
        {
            if (!method.HasBody) continue;
            totalMethods++;
            bool isProperty = method.Name.StartsWith("set_") || method.Name.StartsWith("get_");
            bool methodHasIo = HasIOContext(method);

            var instrs = method.Body.Instructions;
            try { method.Body.SimplifyBranches(); } catch { }

            // Track: local var index → string text it was assigned from
            var varToString = new Dictionary<uint, string>();
            // Track: local var index → we already classified it (avoid redundant work)
            var varClassified = new HashSet<uint>();

            for (int i = 0; i < instrs.Count; i++)
            {
                var instr = instrs[i];

                // ── CASE 1: ldstr (possibly followed by stloc) ──
                if (instr.OpCode == OpCodes.Ldstr)
                {
                    var s = (string)instr.Operand!;
                    if (string.IsNullOrEmpty(s)) continue;
                    totalLdstr++;

                    // Check if next instruction is stloc
                    if (i + 1 < instrs.Count && IsStloc(instrs[i + 1], out int stIdx))
                    {
                        varToString[(uint)stIdx] = s;
                        continue; // stored for later — will be caught by ldloc tracking
                    }

                    // Direct usage: scan forward to find consumer
                    ClassifyStringUsage(s, instrs, i + 1, isProperty, methodHasIo, nonUiConsumers, perString);
                    continue;
                }

                // ── CASE 2: ldloc of a previously tracked string ──
                if (IsLdloc(instr, out int ldIdx))
                {
                    uint uLdIdx = (uint)ldIdx;
                    if (varToString.TryGetValue(uLdIdx, out var trackedString) &&
                        !varClassified.Contains(uLdIdx))
                    {
                        varClassified.Add(uLdIdx);
                        ClassifyStringUsage(trackedString, instrs, i + 1, isProperty, methodHasIo, nonUiConsumers, perString);
                    }
                }
            }
        }
    }

    // ── Classify ─────────────────────────────────────────────────
    var stats = new Dictionary<string, int>();
    var skipped = new List<(string Text, string Contexts)>();
    var ambiguous = new List<(string Text, string Contexts)>();
    var unknown = 0;

    // UI contexts: consumer is a text-rendering API → definitely UI
    var uiContexts = new HashSet<string>(StringComparer.Ordinal)
    {
        "ui_control_text", "ui_drawtext", "ui_gdi_drawstring", "getloc_string"
    };

    // Non-UI contexts: confirmed NOT user-visible
    var nonUiContexts = new HashSet<string>(StringComparer.Ordinal)
    {
        "assert_debug", "assert_contract", "exception_ctor",
        "console_log", "debug_log", "argument_exception",
        "field_assign", "prop_accessor", "io_method",
        "nameof"
    };

    var confirmedUi = new List<(string Text, string Contexts)>();
    var uiAndOther = new List<(string Text, string Contexts)>();

    foreach (var kv in perString)
    {
        foreach (var ctx in kv.Value)
        {
            if (!stats.ContainsKey(ctx)) stats[ctx] = 0;
            stats[ctx]++;
        }

        string ctxs = string.Join(",", kv.Value);

        // No context found → unknown, keep (might be UI)
        if (kv.Value.Count == 0)
        {
            unknown++;
            continue;
        }

        // Has UI context(s) → confirmed UI
        if (kv.Value.Overlaps(uiContexts))
        {
            if (kv.Value.All(c => uiContexts.Contains(c)))
                confirmedUi.Add((kv.Key, ctxs)); // only UI contexts
            else
                uiAndOther.Add((kv.Key, ctxs)); // UI + other contexts → still keep
            continue;
        }

        // Only non-UI contexts → skip
        if (kv.Value.All(c => nonUiContexts.Contains(c)))
            skipped.Add((kv.Key, ctxs));
        // Has BOTH non-UI and other (unknown) contexts → ambiguous, keep
        else if (kv.Value.Overlaps(nonUiContexts))
            ambiguous.Add((kv.Key, ctxs));
        // Only unknown/neutral contexts → keep (not added to any skip list)
    }

    // ── Output JSON ───────────────────────────────────────────────
    var output = new Dictionary<string, object>
    {
        ["total_unique_strings"] = perString.Count,
        ["total_ldstr_occurrences"] = totalLdstr,
        ["total_methods_scanned"] = totalMethods,
        ["confirmed_ui_count"] = confirmedUi.Count,
        ["ui_and_other_count"] = uiAndOther.Count,
        ["skipped_count"] = skipped.Count,
        ["ambiguous_count"] = ambiguous.Count,
        ["unknown_count"] = unknown,
        ["stats"] = stats,
        ["confirmed_ui"] = confirmedUi.OrderBy(x => x.Text).Select(x => new { text = x.Text, contexts = x.Contexts }).ToList(),
        ["ui_and_other"] = uiAndOther.OrderBy(x => x.Text).Select(x => new { text = x.Text, contexts = x.Contexts }).ToList(),
        ["skipped_strings"] = skipped.OrderBy(x => x.Text).Select(x => new { text = x.Text, contexts = x.Contexts }).ToList(),
        ["ambiguous"] = ambiguous.OrderBy(x => x.Text).Select(x => new { text = x.Text, contexts = x.Contexts }).ToList()
    };

    var options = new JsonSerializerOptions
    {
        WriteIndented = true,
        Encoder = System.Text.Encodings.Web.JavaScriptEncoder.UnsafeRelaxedJsonEscaping
    };
    var json = JsonSerializer.Serialize(output, options);
    File.WriteAllText(outputFile, json);

    Console.WriteLine($"Methods scanned: {totalMethods}");
    Console.WriteLine($"Total unique strings: {perString.Count}");
    Console.WriteLine($"Total ldstr occurrences: {totalLdstr}");
    Console.WriteLine($"Confirmed UI (UI sinks): {confirmedUi.Count}");
    Console.WriteLine($"UI + other contexts): {uiAndOther.Count}");
    Console.WriteLine($"Skipped (non-UI contexts only): {skipped.Count}");
    Console.WriteLine($"Ambiguous (mixed non-UI + unknown): {ambiguous.Count}");
    Console.WriteLine($"Unknown (no context found): {unknown}");
    Console.WriteLine($"\nStats:");
    foreach (var kv in stats.OrderByDescending(x => x.Value))
        Console.WriteLine($"  {kv.Key}: {kv.Value}");

    if (skipped.Count > 0)
    {
        Console.WriteLine($"\nSkipped samples (first 30):");
        foreach (var (text, ctxs) in skipped.Take(30))
            Console.WriteLine($"  [{ctxs}] {EscapeStr(text)}");
    }
    if (ambiguous.Count > 0)
    {
        Console.WriteLine($"\nAmbiguous samples (first 20):");
        foreach (var (text, ctxs) in ambiguous.Take(20))
            Console.WriteLine($"  [{ctxs}] {EscapeStr(text)}");
    }
    Console.WriteLine($"\nOutput: {outputFile}");
}

// ── Helper: check if instruction stores to a local variable ──
static bool IsStloc(Instruction instr, out int localIndex)
{
    localIndex = -1;
    switch (instr.OpCode.Code)
    {
        case Code.Stloc_0: localIndex = 0; return true;
        case Code.Stloc_1: localIndex = 1; return true;
        case Code.Stloc_2: localIndex = 2; return true;
        case Code.Stloc_3: localIndex = 3; return true;
        case Code.Stloc_S:
            localIndex = ((Local)instr.Operand).Index;
            return true;
    }
    return false;
}

// ── Helper: check if instruction loads from a local variable ──
static bool IsLdloc(Instruction instr, out int localIndex)
{
    localIndex = -1;
    switch (instr.OpCode.Code)
    {
        case Code.Ldloc_0: localIndex = 0; return true;
        case Code.Ldloc_1: localIndex = 1; return true;
        case Code.Ldloc_2: localIndex = 2; return true;
        case Code.Ldloc_3: localIndex = 3; return true;
        case Code.Ldloc_S:
            localIndex = ((Local)instr.Operand).Index;
            return true;
    }
    return false;
}

// ── Classify a single string by scanning forward to find its consumer ──
static void ClassifyStringUsage(string s, IList<Instruction> instrs, int startIdx,
    bool isProperty, bool methodHasIo,
    Dictionary<string, string> nonUiConsumers,
    Dictionary<string, HashSet<string>> perString)
{
    if (!perString.ContainsKey(s))
        perString[s] = new HashSet<string>();

    bool foundConsumer = false;

    for (int j = startIdx; j < Math.Min(startIdx + 10, instrs.Count); j++)
    {
        var instr = instrs[j];

        // Skip nop / branches / prefixes
        if (instr.OpCode == OpCodes.Nop) continue;
        if (instr.OpCode.FlowControl == FlowControl.Branch) continue;
        if (instr.OpCode.OpCodeType == OpCodeType.Prefix) continue;

        // Skip argument/value loads (intermediate between string and its consumer)
        if (instr.OpCode == OpCodes.Ldstr) continue;
        if (instr.OpCode == OpCodes.Ldnull) continue;
        if (instr.OpCode == OpCodes.Ldtoken) continue;
        if (instr.OpCode == OpCodes.Ldarg || instr.OpCode == OpCodes.Ldarg_0 ||
            instr.OpCode == OpCodes.Ldarg_1 || instr.OpCode == OpCodes.Ldarg_2 ||
            instr.OpCode == OpCodes.Ldarg_3 || instr.OpCode == OpCodes.Ldarg_S)
            continue;
        if (instr.OpCode.Code >= Code.Ldloc_0 && instr.OpCode.Code <= Code.Ldloc_S) continue;
        if (instr.OpCode == OpCodes.Ldc_I4 || instr.OpCode == OpCodes.Ldc_I8 ||
            instr.OpCode == OpCodes.Ldc_R4 || instr.OpCode == OpCodes.Ldc_R8)
            continue;

        // Stloc — store for later (the real consumer is further away)
        if (IsStloc(instr, out _)) { foundConsumer = true; break; }

        // Call/Callvirt — check consumer
        if (instr.OpCode == OpCodes.Call || instr.OpCode == OpCodes.Callvirt)
        {
            if (instr.Operand is IMethod called)
            {
                var fn = called.DeclaringType?.FullName ?? "";
                var mn = called.Name;
                string key = $"{fn}::{mn}";

                if (nonUiConsumers.TryGetValue(key, out var ctx))
                    perString[s].Add(ctx);

                // ── UI sinks (string reaches a rendering API) ──
                if ((fn == "System.Windows.Forms.Control" || fn.EndsWith(".Control")) && mn == "set_Text")
                    perString[s].Add("ui_control_text");
                if (fn.Contains("RenderTarget") && mn == "DrawText")
                    perString[s].Add("ui_drawtext");
                if (fn.Contains("RenderTarget") && mn == "DrawTextLayout")
                    perString[s].Add("ui_drawtext");
                if (fn.Contains("Graphics") && (mn == "DrawString" || mn == "MeasureString"))
                    perString[s].Add("ui_gdi_drawstring");
                if (fn == "System.Windows.Forms.TextBoxBase" && mn == "set_Text")
                    perString[s].Add("ui_control_text");
                if (fn == "System.Windows.Forms.ListControl" && (mn == "set_Text" || mn.StartsWith("set_")))
                    perString[s].Add("ui_control_text");

                // Exception constructor
                if (fn.Contains("Exception") && mn == ".ctor")
                    perString[s].Add("exception_ctor");

                // ArgumentException helpers
                if (fn.StartsWith("System.ArgumentNullException") ||
                    fn.StartsWith("System.ArgumentException") ||
                    fn.StartsWith("System.ArgumentOutOfRangeException"))
                    perString[s].Add("argument_exception");

                // String.Format (neutral — used for both UI and internal)
                if (fn == "System.String" && mn == "Format")
                    perString[s].Add("string_format");

                // GetLoc — it IS UI
                if (mn == "GetLoc")
                    perString[s].Add("getloc_string");
            }
            foundConsumer = true;
            break;
        }

        // Newobj — creating exception
        if (instr.OpCode == OpCodes.Newobj)
        {
            if (instr.Operand is IMethod ctor &&
                ctor.DeclaringType?.FullName.Contains("Exception") == true)
                perString[s].Add("exception_ctor");
            foundConsumer = true;
            break;
        }

        // Stfld/Stsfld — field assign
        if (instr.OpCode == OpCodes.Stfld || instr.OpCode == OpCodes.Stsfld)
        {
            perString[s].Add("field_assign");
            foundConsumer = true;
            break;
        }

        // Ret — returning string
        if (instr.OpCode == OpCodes.Ret)
        {
            if (isProperty)
                perString[s].Add("prop_accessor");
            foundConsumer = true;
            break;
        }

        // Throw — exception
        if (instr.OpCode == OpCodes.Throw)
        {
            perString[s].Add("exception_ctor");
            foundConsumer = true;
            break;
        }

        break; // unknown instruction — stop
    }

    // Fallback: if no consumer found, use method-level context
    if (!foundConsumer)
    {
        if (isProperty)
            perString[s].Add("prop_accessor");
        if (methodHasIo && s.Length > 3)
            perString[s].Add("io_method");
    }
}

// ── extract-strings: Comprehensive string extraction + Concat/Format pattern detection ──
// Scans all IL for ldstr and String.Concat/Format calls, reconstructs format strings
// for dynamic runtime strings, and outputs a CSV cross-referenced with translations.json.
static void CmdExtractStrings(ModuleDefMD module, string outputFile)
{
    if (string.IsNullOrEmpty(outputFile))
        outputFile = "extracted_strings.csv";

    // ── Load existing translations for cross-reference ──
    // module.Location is e.g. "E:\asg-zh-master\ASG_Slayed.exe" — one dir up is project root
    var moduleDir = Path.GetDirectoryName(Path.GetFullPath(module.Location)) ?? ".";
    var transJson = Path.Combine(moduleDir, "translations.json");
    var masterCsv = Path.Combine(moduleDir, "scripts", "xlf", "xlf_merged_single.csv");

    var knownEntries = new Dictionary<string, HashSet<string>>(StringComparer.Ordinal);
    knownEntries["translations"] = new HashSet<string>(StringComparer.Ordinal);
    knownEntries["csv"] = new HashSet<string>(StringComparer.Ordinal);

    // Load translations.json
    if (File.Exists(transJson))
    {
        try
        {
            var j = JsonSerializer.Deserialize<Dictionary<string, object>>(File.ReadAllText(transJson));
            if (j != null && j.TryGetValue("entries", out var entriesObj) && entriesObj is JsonElement je)
            {
                foreach (var kv in je.EnumerateObject())
                    knownEntries["translations"].Add(kv.Name);
            }
        }
        catch { }
        Console.WriteLine($"  translations.json: {knownEntries["translations"].Count} entries");
    }
    else Console.WriteLine("  [WARN] translations.json not found — no cross-ref");

    // Load master CSV
    if (File.Exists(masterCsv))
    {
        try
        {
            foreach (var line in File.ReadLines(masterCsv).Skip(1))
            {
                // CSV columns: source_file,unit_id,segment_id,source,target,context
                // Extract column 4 (source) — handle quoted fields properly
                var src = ParseCsvColumn(line, 3); // 0-indexed column index
                if (src != null && src.Length > 0)
                    knownEntries["csv"].Add(src);
            }
        }
        catch { }
        Console.WriteLine($"  master CSV: {knownEntries["csv"].Count} source entries");
    }
    else Console.WriteLine("  [WARN] master CSV not found — no cross-ref");

    Console.WriteLine();

    // ── Phase 1: Collect ALL ldstr with source contexts ──
    var ldstrMap = new Dictionary<string, HashSet<string>>(StringComparer.Ordinal); // text → set of "Type::Method"
    var concatPatterns = new Dictionary<string, HashSet<string>>(StringComparer.Ordinal); // format string → set of "Type::Method"
    var formatPatterns = new Dictionary<string, HashSet<string>>(StringComparer.Ordinal); // format string → set of "Type::Method"

    int totalMethods = 0;
    int totalLdstrOccurrences = 0;

    // Pre-identify String.Concat and String.Format method descriptors
    // We match by declaring type name and method name (cross-assembly via string comparison)
    var concatNames = new HashSet<string>(StringComparer.Ordinal)
    {
        "System.String::Concat"
    };
    var formatNames = new HashSet<string>(StringComparer.Ordinal)
    {
        "System.String::Format"
    };

    foreach (var type in module.Types)
    {
        if (!type.HasMethods) continue;
        foreach (var method in type.Methods)
        {
            if (!method.HasBody) continue;
            totalMethods++;
            var context = $"{type.FullName}::{method.Name}";

            var instrs = method.Body.Instructions;
            try { method.Body.SimplifyBranches(); } catch { }

            for (int i = 0; i < instrs.Count; i++)
            {
                var instr = instrs[i];

                // ── Track ldstr ──
                if (instr.OpCode == OpCodes.Ldstr)
                {
                    var s = (string)instr.Operand!;
                    if (string.IsNullOrEmpty(s)) continue;
                    totalLdstrOccurrences++;
                    if (!ldstrMap.ContainsKey(s))
                        ldstrMap[s] = new HashSet<string>();
                    ldstrMap[s].Add(context);
                    continue;
                }

                // ── Detect calls ──
                if (instr.OpCode != OpCodes.Call && instr.OpCode != OpCodes.Callvirt)
                    continue;
                if (instr.Operand is not IMethod called) continue;
                var declFullName = called.DeclaringType?.FullName ?? "";
                var methodKey = $"{declFullName}::{called.Name}";

                // ── String.Concat detection ──
                if (concatNames.Contains(methodKey))
                {
                    // Determine arg count from method signature
                    // Concat(string,string) → 2, Concat(string,string,string) → 3, Concat(string,string,string,string) → 4
                    // Concat(object) and Concat(params string[]) have different sigs
                    var sig = called.MethodSig;
                    if (sig == null) continue;
                    int paramCount = sig.Params.Count;
                    // Skip params string[] overload (has exactly 1 param of type string[])
                    if (paramCount == 1) continue;

                    // Scan backward to find the args
                    var args = ScanBackwardValuePushes(instrs, i, paramCount);
                    if (args.Count < paramCount) continue; // couldn't find enough args

                    // Reconstruct: ldstr → static text, anything else → {N}
                    var parts = new List<string>();
                    int placeholderIdx = 0;
                    bool hasDynamic = false;
                    foreach (var arg in args)
                    {
                        if (arg.OpCode == OpCodes.Ldstr)
                        {
                            var text = (string)arg.Operand!;
                            if (text.Length > 0)
                                parts.Add(text);
                            // else: empty string from concat, skip it
                        }
                        else
                        {
                            parts.Add($"{{{placeholderIdx}}}");
                            placeholderIdx++;
                            hasDynamic = true;
                        }
                    }

                    // Only keep if it has at least one dynamic part (purely static concat is just a ldstr)
                    // AND at least one static ldstr part (otherwise it's fully dynamic → not a pattern we can use)
                    if (hasDynamic)
                    {
                        var hasStatic = args.Any(a => a.OpCode == OpCodes.Ldstr && ((string)a.Operand!).Length > 0);
                        if (hasStatic)
                        {
                            var reconstructed = string.Join("", parts);
                            if (!concatPatterns.ContainsKey(reconstructed))
                                concatPatterns[reconstructed] = new HashSet<string>();
                            concatPatterns[reconstructed].Add(context);
                        }
                    }
                }

                // ── String.Format detection ──
                if (formatNames.Contains(methodKey))
                {
                    var sig = called.MethodSig;
                    if (sig == null) continue;
                    int paramCount = sig.Params.Count;
                    // Format format, arg0, arg1, ...  (at least 1 param: the format string)
                    // Skip params object[] overload (paramCount == 1)
                    if (paramCount < 2) continue;

                    // Scan backward: the last paramCount instructions before the call are the args
                    // First arg (bottom of stack) = format string
                    var args = ScanBackwardValuePushes(instrs, i, paramCount);
                    if (args.Count < paramCount) continue;

                    // The first arg (lowest on stack, last in the reversed list) should be the format string
                    // args are in left-to-right order (arg1, arg2, ..., argN)
                    var formatArg = args[0];
                    if (formatArg.OpCode == OpCodes.Ldstr)
                    {
                        var formatStr = (string)formatArg.Operand!;
                        if (formatStr.Length > 0 && (formatStr.Contains("{0") || formatStr.Contains("{1")))
                        {
                            if (!formatPatterns.ContainsKey(formatStr))
                                formatPatterns[formatStr] = new HashSet<string>();
                            formatPatterns[formatStr].Add(context);
                        }
                    }
                }
            }
        }
    }

    // ── Phase 2: Cross-reference and write CSV ──
    Console.WriteLine($"Methods scanned:        {totalMethods}");
    Console.WriteLine($"Total ldstr occurrences: {totalLdstrOccurrences}");
    Console.WriteLine($"Unique ldstr strings:    {ldstrMap.Count}");
    Console.WriteLine($"Concat patterns found:   {concatPatterns.Count}");
    Console.WriteLine($"Format patterns found:   {formatPatterns.Count}");
    Console.WriteLine();

    using var sw = new StreamWriter(outputFile, false, System.Text.Encoding.UTF8);
    sw.WriteLine("source,type,context,in_translations,in_csv,occurrences,likely_ui");

    int written = 0;
    int uiCount = 0;

    // Helper: write one row
    void WriteRow(string src, string type, string ctx, int occ)
    {
        var inTrans = knownEntries["translations"].Contains(src) ? "yes" : "no";
        var inCsv = knownEntries["csv"].Contains(src) ? "yes" : "no";
        var likelyUi = IsLikelyUiString(src, type) ? "yes" : "no";
        sw.WriteLine($"{EscapeCsv(src)},{type},{EscapeCsv(ctx)},{inTrans},{inCsv},{occ},{likelyUi}");
        written++;
        if (likelyUi == "yes") uiCount++;
    }

    // Write all ldstr (sorted by likely_ui first, then alphabetically)
    foreach (var kv in ldstrMap.OrderByDescending(x => IsLikelyUiString(x.Key, "ldstr")).ThenBy(x => x.Key))
    {
        var src = kv.Key;
        var ctx = string.Join("; ", kv.Value.OrderBy(x => x).Take(5));
        if (kv.Value.Count > 5) ctx += $" ... (+{kv.Value.Count - 5} more)";
        WriteRow(src, "ldstr", ctx, kv.Value.Count);
    }

    // Write concat patterns (all likely_ui)
    foreach (var kv in concatPatterns.OrderBy(x => x.Key))
    {
        var ctx = string.Join("; ", kv.Value.OrderBy(x => x).Take(3));
        if (kv.Value.Count > 3) ctx += $" ... (+{kv.Value.Count - 3} more)";
        WriteRow(kv.Key, "concat", ctx, kv.Value.Count);
    }

    // Write format patterns (all likely_ui)
    foreach (var kv in formatPatterns.OrderBy(x => x.Key))
    {
        var ctx = string.Join("; ", kv.Value.OrderBy(x => x).Take(3));
        if (kv.Value.Count > 3) ctx += $" ... (+{kv.Value.Count - 3} more)";
        WriteRow(kv.Key, "format", ctx, kv.Value.Count);
    }

    Console.WriteLine($"Output CSV: {outputFile} ({written} rows, {uiCount} likely UI)");
    Console.WriteLine();

    // ── Summary of NEW strings (not in translations or CSV) ──
    var newLdstr = ldstrMap.Where(kv => !knownEntries["translations"].Contains(kv.Key) && !knownEntries["csv"].Contains(kv.Key)).ToList();
    var newConcat = concatPatterns.Where(kv => !knownEntries["translations"].Contains(kv.Key) && !knownEntries["csv"].Contains(kv.Key)).ToList();
    var newFormat = formatPatterns.Where(kv => !knownEntries["translations"].Contains(kv.Key) && !knownEntries["csv"].Contains(kv.Key)).ToList();

    Console.WriteLine("=== NEW strings not in translations.json or master CSV ===");
    Console.WriteLine($"  New ldstr:   {newLdstr.Count} (UI: {newLdstr.Count(kv => IsLikelyUiString(kv.Key, "ldstr"))})");
    Console.WriteLine($"  New concat:  {newConcat.Count}");
    Console.WriteLine($"  New format:  {newFormat.Count}");

    if (newLdstr.Count > 0)
    {
        Console.WriteLine("\nNew likely-UI ldstr (up to 30):");
        foreach (var (text, ctxs) in newLdstr.Where(kv => IsLikelyUiString(kv.Key, "ldstr")).Take(30))
        {
            var sampleCtx = ctxs.First();
            Console.WriteLine($"  \"{EscapeStr(text)}\"  ← {sampleCtx}");
        }
    }
    if (newConcat.Count > 0)
    {
        Console.WriteLine("\nNew concat patterns:");
        foreach (var (text, ctxs) in newConcat.Take(20))
        {
            var sampleCtx = ctxs.First();
            Console.WriteLine($"  \"{EscapeStr(text)}\"  ← {sampleCtx}");
        }
    }
    if (newFormat.Count > 0)
    {
        Console.WriteLine("\nNew format patterns:");
        foreach (var (text, ctxs) in newFormat.Take(20))
        {
            var sampleCtx = ctxs.First();
            Console.WriteLine($"  \"{EscapeStr(text)}\"  ← {sampleCtx}");
        }
    }
    Console.WriteLine();
    Console.WriteLine("Done! Add new strings to master CSV for translation.");
}

/// <summary>Heuristic: is this string likely user-visible UI text (vs internal code identifier, field name, path, etc.)?</summary>
static bool IsLikelyUiString(string s, string type)
{
    // Concat and Format patterns are UI candidates, but filter out identifier templates
    if (type == "concat" || type == "format")
    {
        // If after removing placeholders only identifier chars remain, it's a serialization key
        if (s.Contains("{0") || s.Contains("{1"))
        {
            var stripped = System.Text.RegularExpressions.Regex.Replace(s, @"\{\d+\}", "");
            if (stripped.Length > 0 && stripped.All(c => char.IsLetterOrDigit(c) || c is '.' or '_'))
            {
                if (!stripped.Contains(' ') && stripped.Length < 30)
                    return false;
            }
        }
        return true;
    }

    // Empty or whitespace → no
    if (string.IsNullOrWhiteSpace(s)) return false;

    // Starts with '.' → field name (.fusionLines, .soundEmitterFactory) → no
    if (s[0] == '.') return false;
    // Starts with '_' → private field (_fusionPower, _status) → no
    if (s[0] == '_') return false;

    // Starts with digit → IDs, counts → no
    if (char.IsDigit(s[0]) && s.All(c => char.IsDigit(c) || c is '.' or '-' or '+' or 'e' or 'E'))
        return false;

    // Pure registry path → no
    if (s.StartsWith("SOFTWARE\\", StringComparison.OrdinalIgnoreCase) ||
        s.StartsWith("HKEY_", StringComparison.OrdinalIgnoreCase))
        return false;

    // Contains path separators → file paths → no
    if (s.Contains('\\') || s.Contains(":/")) return false;

    // File extensions → resource refs → skip
    string[] exts = { ".json", ".xml", ".md", ".exe", ".dll", ".txt", ".png", ".wav", ".ogg", ".cs", ".unity" };
    foreach (var ext in exts)
        if (s.EndsWith(ext, StringComparison.OrdinalIgnoreCase)) return false;

    // Very short → unlikely UI (but keep if it has UI chars)
    if (s.Length <= 2)
    {
        return s.Any(c => c > 127 || c is '§' or '○' or '⚠' or '°' or '●' or '○' or '◆' or '◇' or '★' or '☆');
    }

    // All-numeric string → no
    if (s.All(c => char.IsDigit(c) || c is ' ' or '.' or '-' or '+' or ',' or '%' or 'x' or '×'))
        return s.Length > 3; // "100%" or "3.14" could be UI, "17" or "42" is probably not

    // Has special UI characters → almost certainly UI
    if (s.Any(c => c is '§' or '○' or '⚠' or '°' or '●' or '◆' or '◇' or '★' or '☆' or '☀' or '▶' or '◆' or '⊙'))
        return true;

    // Contains {0} style placeholder → template string → check if it's UI or code identifier
    if (s.Contains("{0") || s.Contains("{1"))
    {
        // If removing all {N} leaves only identifier chars (. _ letters digits), it's a
        // serialization key template (e.g. "{0}_status", "{0}.multiLabel", "{0}lst") → skip
        var stripped = System.Text.RegularExpressions.Regex.Replace(s, @"\{\d+\}", "");
        if (stripped.Length > 0 && stripped.All(c => char.IsLetterOrDigit(c) || c is '.' or '_'))
        {
            // But keep it if it has spaces or looks like natural language
            if (!stripped.Contains(' ') && stripped.Length < 30)
                return false;
        }
        return true; // has multi-word content around placeholders → UI
    }

    // Has spaces and mixed case → natural language → likely UI
    bool hasSpace = s.Contains(' ');
    bool hasUpper = s.Any(char.IsUpper);
    bool hasLower = s.Any(char.IsLower);

    if (hasSpace && hasUpper && hasLower) return true;
    if (hasSpace && s.Length > 10) return true; // long multi-word → UI

    // Starts with lowercase letter + has spaces → UI (e.g., "back to Earth")
    if (hasSpace && char.IsLower(s[0]) && hasUpper) return true;

    // Contains punctuation typical of UI text
    if (s.Contains(',') && hasSpace) return true;
    if (s.Contains(':') && hasSpace) return true;

    // Pure code identifier (ASCII alphanumeric + underscore, no spaces) → skip
    if (s.All(c => char.IsLetterOrDigit(c) || c == '_') && !hasSpace)
    {
        // Exception: if it's all uppercase and >2 chars but also all same case, might be acronym/UI label
        // But be conservative: only keep genuinely multi-word-like patterns
        if (s.All(char.IsUpper) && s.Length > 2 && s.Length < 10)
        {
            // Check it's not a single word like "UID", "TEXT", "MODE" etc.
            // These show up in many contexts and are usually enum/property names
            return false;
        }
        return false;
    }

    // Has non-ASCII chars (CJK, accented, etc.) → could be existing translation
    if (s.Any(c => c > 127)) return true;

    // Format strings like "OS: {0}" are caught above by {0} check
    // Numbers like "3.14" → probably UI (display value)

    return false;
}

/// <summary>Scan backward from a call instruction to find the last N value-pushing instructions (the call's arguments).</summary>
static List<Instruction> ScanBackwardValuePushes(IList<Instruction> instrs, int callIndex, int count)
{
    var result = new List<Instruction>();
    int found = 0;
    for (int i = callIndex - 1; i >= 0 && found < count; i--)
    {
        var instr = instrs[i];
        if (IsValuePush(instr))
        {
            result.Add(instr);
            found++;
        }
    }
    result.Reverse(); // reverse to get left-to-right argument order
    return result;
}

/// <summary>Check if an instruction pushes a new value onto the evaluation stack.</summary>
static bool IsValuePush(Instruction instr)
{
    switch (instr.OpCode.Code)
    {
        // Load constant
        case Code.Ldnull:
        case Code.Ldstr:
        // Load local
        case Code.Ldloc_0: case Code.Ldloc_1: case Code.Ldloc_2: case Code.Ldloc_3:
        case Code.Ldloc_S:
        case Code.Ldloca_S:
        // Load argument
        case Code.Ldarg_0: case Code.Ldarg_1: case Code.Ldarg_2: case Code.Ldarg_3:
        case Code.Ldarg_S:
        case Code.Ldarga_S:
        // Load integer constant
        case Code.Ldc_I4_M1: case Code.Ldc_I4_0: case Code.Ldc_I4_1:
        case Code.Ldc_I4_2: case Code.Ldc_I4_3: case Code.Ldc_I4_4:
        case Code.Ldc_I4_5: case Code.Ldc_I4_6: case Code.Ldc_I4_7:
        case Code.Ldc_I4_8:
        case Code.Ldc_I4_S: case Code.Ldc_I4:
        case Code.Ldc_I8: case Code.Ldc_R4: case Code.Ldc_R8:
        // Load field
        case Code.Ldfld: case Code.Ldflda: case Code.Ldsfld: case Code.Ldsflda:
        // Load element
        case Code.Ldelem: case Code.Ldelem_I: case Code.Ldelem_I1: case Code.Ldelem_I2:
        case Code.Ldelem_I4: case Code.Ldelem_I8: case Code.Ldelem_R4: case Code.Ldelem_R8:
        case Code.Ldelem_Ref: case Code.Ldelem_U1: case Code.Ldelem_U2: case Code.Ldelem_U4:
        case Code.Ldlen:
        // Load indirect
        case Code.Ldind_I: case Code.Ldind_I1: case Code.Ldind_I2: case Code.Ldind_I4:
        case Code.Ldind_I8: case Code.Ldind_R4: case Code.Ldind_R8: case Code.Ldind_Ref:
        case Code.Ldind_U1: case Code.Ldind_U2: case Code.Ldind_U4:
        // Address-of
        case Code.Ldtoken:
        // Box
        case Code.Box:
        // New
        case Code.Newarr: case Code.Newobj:
        // Dup (duplicates top of stack — still a push)
        case Code.Dup:
        // Sizeof
        case Code.Sizeof:
        // Call and Callvirt (if non-void return — handled by caller)
        case Code.Call: case Code.Callvirt:
            return true;
        default:
            return false;
    }
}

/// <summary>Parse a column from a CSV line, handling quoted fields properly.</summary>
static string? ParseCsvColumn(string line, int colIndex)
{
    int currentCol = 0;
    bool inQuotes = false;
    for (int i = 0; i < line.Length; i++)
    {
        if (line[i] == '"') { inQuotes = !inQuotes; continue; }
        if (!inQuotes && line[i] == ',')
        {
            currentCol++;
            continue;
        }
        if (currentCol == colIndex)
        {
            // Collect rest of this column (until next unquoted comma)
            int start = i;
            int end = start;
            bool q = false;
            while (end < line.Length)
            {
                if (line[end] == '"') q = !q;
                else if (!q && line[end] == ',') break;
                end++;
            }
            var val = line[start..end].Trim();
            // Unescape: remove surrounding quotes, replace "" with "
            if (val.Length >= 2 && val[0] == '"' && val[^1] == '"')
                val = val[1..^1].Replace("\"\"", "\"");
            return val;
        }
    }
    return null;
}

static string EscapeCsv(string s)
{
    if (s.Contains(',') || s.Contains('"') || s.Contains('\n') || s.Contains('\r'))
        return "\"" + s.Replace("\"", "\"\"") + "\"";
    return s;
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
