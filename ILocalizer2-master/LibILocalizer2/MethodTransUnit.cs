// Ignore Spelling: Tgt

using System.Security.Cryptography;
using System.Text;

using dnlib.DotNet;
using dnlib.DotNet.Emit;

using Localization.Xliff.OM.Core;

namespace LibILocalizer2
{
    public class MethodTransUnit
    {
        static readonly string ignorableSegIdPrefix = "__IGNORABLE_";

        /// <summary>
        /// Methods classified by namespace+name whose string arguments are NOT UI text.
        /// When a ldstr is directly consumed by one of these, we skip it.
        /// </summary>
        static readonly HashSet<(string ns, string name)> SkipConsumers = [
            // String comparison — the ldstr is a comparison target, not UI text
            ("System.String", "Equals"),
            ("System.String", "Compare"),
            ("System.String", "CompareOrdinal"),
            ("System.String", "IndexOf"),
            ("System.String", "IndexOfAny"),
            ("System.String", "LastIndexOf"),
            ("System.String", "LastIndexOfAny"),
            ("System.String", "StartsWith"),
            ("System.String", "EndsWith"),
            ("System.String", "Contains"),
            ("System.String", "IsNullOrEmpty"),
            ("System.String", "IsNullOrWhiteSpace"),
            ("System.String", "op_Equality"),
            ("System.String", "op_Inequality"),
            // Console/Diagnostics — logging/debug strings
            ("System.Console", "Write"),
            ("System.Console", "WriteLine"),
            ("System.Diagnostics.Debug", "Write"),
            ("System.Diagnostics.Debug", "WriteLine"),
            ("System.Diagnostics.Debug", "Print"),
            // Type/Reflection — type name strings
            ("System.Type", "GetType"),
            ("System.Type", "GetTypeFromHandle"),
        ];

        /// <summary>
        /// Namespace prefixes that indicate non-UI string consumption.
        /// </summary>
        static readonly string[] SkipNamespacePrefixes = [
            "System.IO",
            "System.Reflection",
        ];

        static bool IsSkippableByConsumer(IList<Instruction> instrs, int ldstrIndex)
        {
            // Look at the next 1-3 instructions to find the consumer
            int end = Math.Min(ldstrIndex + 4, instrs.Count);
            for (int j = ldstrIndex + 1; j < end; j++)
            {
                var instr = instrs[j];
                if (instr.OpCode == OpCodes.Call || instr.OpCode == OpCodes.Callvirt || instr.OpCode == OpCodes.Newobj)
                {
                    if (instr.Operand is IMethod method)
                    {
                        string? fn = method.DeclaringType?.FullName;
                        if (fn is null) return false;

                        // Check exact (ns, name) entries
                        if (SkipConsumers.Contains((fn, method.Name))) return true;

                        // Check namespace prefixes (IO, Reflection)
                        foreach (var prefix in SkipNamespacePrefixes)
                            if (fn.StartsWith(prefix, StringComparison.Ordinal)) return true;
                    }
                    // Once we hit a call with this string on stack, it's the consumer — stop looking
                    break;
                }
                if (instr.OpCode == OpCodes.Stloc_0 || instr.OpCode == OpCodes.Stloc_1 ||
                    instr.OpCode == OpCodes.Stloc_2 || instr.OpCode == OpCodes.Stloc_3 ||
                    instr.OpCode == OpCodes.Stloc_S || instr.OpCode == OpCodes.Stloc ||
                    instr.OpCode == OpCodes.Stfld || instr.OpCode == OpCodes.Stsfld ||
                    instr.OpCode == OpCodes.Stind_Ref)
                {
                    // Stored to variable/field — could be used anywhere for UI, keep by default
                    break;
                }
                if (instr.OpCode == OpCodes.Box)
                {
                    // Boxed to object — conservative, keep
                    break;
                }
                // Skip nop/prefix-only instructions before the consumer
                if (instr.OpCode == OpCodes.Nop || instr.OpCode.OpCodeType == OpCodeType.Prefix)
                    continue;
                // Unrecognized instruction — keep the string (conservative)
                break;
            }
            return false;
        }

        public static MethodTransUnit? TryExtract(MethodDef method, bool copySrcToTgt = true, bool skipConsumerFilter = false)
        {
            var instrs = method.Body?.Instructions;
            if (instrs is null) return null;

            var rawStrs = new List<(string text, int index)>();
            for (int i = 0; i < instrs.Count; i++)
            {
                if (instrs[i].OpCode != OpCodes.Ldstr) continue;
                string s = (instrs[i].Operand as string)!;
                // '\r' will not be preserved in XLIFF so we remove them at first.
                s = s.Replace("\r", "");
                if (!skipConsumerFilter || !IsSkippableByConsumer(instrs, i))
                {
                    rawStrs.Add((s, i));
                }
            }

            if (rawStrs.Count == 0) return null;
            MethodTransUnit mu = new();
            if (ASGNameTool.IsDeobfed(method.Name)) mu.methodName = method.Name;
            foreach (var (s, _) in rawStrs)
            {
                mu.segments.Add((s, copySrcToTgt ? s : null));
            }
            mu.UpdateSegHash();
            return mu;
        }

        string? methodName = null;
        string segsHash = string.Empty;
        List<(string src, string? tgt)> segments = [];

        private MethodTransUnit() { }

        public MethodTransUnit(Unit unit)
        {
            foreach (var note in unit.Notes)
            {
                if (note.Id == nameof(methodName)) methodName ??= note.Text;
            }

            foreach (var seg in unit.CollapseChildren<Segment>()
                .Where(s => !s.Id.StartsWith(ignorableSegIdPrefix)))
            {
                string? tgt;
                if (seg.Target is null) tgt = null;
                else tgt = (seg.Target.Text.FirstOrDefault() as PlainText)?.Text ?? string.Empty;
                segments.Add((
                    (seg.Source.Text.FirstOrDefault() as PlainText)?.Text ?? string.Empty,
                    tgt
                ));
            }
            UpdateSegHash();
        }

        public string SegsHash { get => segsHash; }
        public string Name { get => methodName ?? segsHash; }

        void UpdateSegHash(int len = 16)
        {
            if (!segments.Any()) segsHash = string.Empty;
            StringBuilder sb = new();
            foreach (var seg in segments)
            {
                sb.Append(seg.src);
            }
            segsHash = Convert.ToHexString(
                SHA256.HashData(Encoding.UTF8.GetBytes(sb.ToString()))
            )[..len];
        }

        public Unit ToUnit(string id)
        {
            Unit unit = new(id)
            {
                Space = Localization.Xliff.OM.Preservation.Preserve
            };

            if (methodName is not null) unit.AddNote(methodName).Id = nameof(methodName);

            unit.Resources.Add(new Segment($"{ignorableSegIdPrefix}method_begin_mark")
            {
                Source = new Source($"— ¶ —————————————————————\n— {Name}")
            });
            for (int i = 0; i < segments.Count; i++)
            {
                unit.Resources.Add(new Segment(i.ToString())
                {
                    Source = new Source(segments[i].src),
                    Target = segments[i].tgt is null
                        ? null
                        : new Target(segments[i].tgt)
                });
            }
            return unit;
        }

        public bool TryApply(MethodDef method)
        {
            var ldstrs = method.Body?.Instructions
                .Where(i => i.OpCode == OpCodes.Ldstr)
                .ToList();
            if (ldstrs is null || ldstrs.Count != segments.Count) return false;
            for (int i = 0; i < ldstrs.Count; i++)
            {
                // '\r' will not be preserved in XLIFF
                if ((ldstrs[i].Operand as string)!.Replace("\r", "") != segments[i].src) return false;
                if (segments[i].tgt is not null && segments[i].tgt != segments[i].src)
                {
                    // Console.WriteLine($"[INFO] {ldstrs[i]} => {segments[i].tgt!.ToEscapedLiteral()}");
                    ldstrs[i].Operand = segments[i].tgt;
                }
            }
            return true;
        }

        public override bool Equals(object? obj)
            => obj is MethodTransUnit b && b.segsHash == segsHash;

        public static bool operator ==(MethodTransUnit? a, MethodTransUnit? b)
            => a is null ? b is null : a.Equals(b);

        public static bool operator !=(MethodTransUnit? a, MethodTransUnit? b) => !(a == b);

        public override int GetHashCode() => segsHash.GetHashCode();
    }
}
