// Ignore Spelling: Defs Dict

using dnlib.DotNet;

using Localization.Xliff.OM.Core;

using Localization.Xliff.OM.Serialization;

namespace LibILocalizer2
{
    public class TypeTransFile(string name)
    {
        public static TypeTransFile? TryExtract(TypeDef type, string? name = null, bool skipConsumerFilter = false)
        {
            name ??= type.Name;
            TypeTransFile? tf = null;
            foreach (var method in type.Methods)
            {
                var mu = MethodTransUnit.TryExtract(method, skipConsumerFilter: skipConsumerFilter);
                if (mu is not null)
                {
                    tf ??= new TypeTransFile(name);
                    tf.Add(mu);
                }
            }
            return tf;
        }

        public static Dictionary<TypeTransFile, List<TypeDef>> BuildTypeDefsDict(ModuleDefMD module)
        {
            Dictionary<TypeTransFile, List<TypeDef>> tfDefs = [];
            foreach (var type in module.GetTypes())
            {
                var tf = TryExtract(type);
                if (tf is null) continue;
                if (!tfDefs.TryAdd(tf, [type]))
                {
                    tfDefs[tf].Add(type);
                }
            }
            return tfDefs;
        }

        public static TypeTransFile Load(string filename)
        {
            using var stream = new FileStream(filename, FileMode.Open, FileAccess.Read);
            var file = new XliffReader().Deserialize(stream).Files.First();
            TypeTransFile tf = new(file.Id);
            foreach (var unit in file.CollapseChildren<Unit>())
            {
                tf.Add(new MethodTransUnit(unit));
            }
            return tf;
        }

        public string name = name;
        readonly List<(string id, MethodTransUnit mu)> methodUnits = [];
        readonly Dictionary<string, int> hashCnts = [];

        public IReadOnlyList<(string id, MethodTransUnit mu)> MethodUnits => methodUnits.AsReadOnly();

        public void Save()
        {
            var xlfDoc = new XliffDocument("en-us")
            {
                TargetLanguage = "zh-cn"
            };
            var file = new Localization.Xliff.OM.Core.File(name);
            xlfDoc.Files.Add(file);
            foreach (var (id, mu) in methodUnits)
            {
                file.Containers.Add(mu.ToUnit(id));
            }
            using var stream =
                new FileStream(Path.ChangeExtension(name, "xlf"), FileMode.Create, FileAccess.Write);
            new XliffWriter().Serialize(stream, xlfDoc);
        }

        public void Add(MethodTransUnit mu)
        {
            string id = hashCnts.TryAdd(mu.SegsHash, 1)
                ? mu.SegsHash
                : $"{mu.SegsHash}_{hashCnts[mu.SegsHash]++}";
            methodUnits.Add((id, mu));
        }

        public void Apply(TypeDef type)
        {
            int muIdx = 0;
            foreach (var method in type.Methods)
            {
                if (methodUnits[muIdx].mu.TryApply(method)) ++muIdx;
                if (muIdx == methodUnits.Count) return;
            }
            throw new InvalidOperationException(
                $"Cannot apply {name} to {type.FullName}. Bug? Corruption?");
        }

        public override bool Equals(object? obj)
        {
            if (obj is not TypeTransFile b) return false;
            if (b.methodUnits.Count != methodUnits.Count) return false;
            for (int i = 0; i < methodUnits.Count; i++)
            {
                if (methodUnits[i] != b.methodUnits[i]) return false;
            }
            return true;
        }

        public static bool operator ==(TypeTransFile? a, TypeTransFile? b)
            => a is null ? b is null : a.Equals(b);

        public static bool operator !=(TypeTransFile? a, TypeTransFile? b) => !(a == b);

        public override int GetHashCode()
        {
            unchecked
            {
                int hash = 19;
                foreach (var mu in methodUnits)
                {
                    hash = (hash * 31) + mu.GetHashCode();
                }
                return hash;
            }
        }
    }
}
