using System.Reflection;
using System.Text.RegularExpressions;

using WeCantSpell.Hunspell;

namespace LibILocalizer2
{
    internal static class ASGNameTool
    {
        static readonly Regex splitPascalCamel = new(
            @"(?<=[A-Z])(?=[A-Z][a-z])|(?<=[^A-Z])(?=[A-Z])|(?<=[A-Za-z])(?=[^A-Za-z])",
            RegexOptions.Compiled);

        static readonly Regex blackList = new(
            @"(method_|Interface|Class|Int|Double|Float|Struct)\d+",
            RegexOptions.Compiled);

        static readonly WordList dict = InitDict();
        static WordList InitDict()
        {
            var assembly = Assembly.GetExecutingAssembly();
            var resNames = assembly.GetManifestResourceNames();
            return WordList.CreateFromStreams(
                assembly.GetManifestResourceStream(resNames.Single(n => n.EndsWith("en_asg.dic")))!,
                assembly.GetManifestResourceStream(resNames.Single(n => n.EndsWith("en_asg.aff")))!);
        }

        public static bool IsDeobfed(string name)
        {
            if (blackList.IsMatch(name)) return false;
            var words = splitPascalCamel.Replace(name, " ")
                .Replace('_', ' ')
                .Split(' ', StringSplitOptions.RemoveEmptyEntries | StringSplitOptions.TrimEntries);
            foreach (var w in words)
            {
                if (!dict.Check(w))
                {
                    return false;
                }
            }
            return true;
        }
    }
}
