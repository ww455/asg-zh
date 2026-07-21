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

        public static MethodTransUnit? TryExtract(MethodDef method, bool copySrcToTgt = true)
        {
            // '\r' will not be preserved in XLIFF so we remove them at first to avoid weird mismatch.
            var strs = method.Body?.Instructions
                .Where(i => i.OpCode == OpCodes.Ldstr)
                .Select(i => (i.Operand as string)!.Replace("\r", ""));
            if (strs is null || !strs.Any()) return null;
            MethodTransUnit mu = new();
            if (ASGNameTool.IsDeobfed(method.Name)) mu.methodName = method.Name;
            foreach (var s in strs)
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
