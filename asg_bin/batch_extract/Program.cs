using dnlib.DotNet;
using LibILocalizer2;

string asmPath = args[0];
string outputDir = args.Length > 1 ? args[1] : "xlf_out";

Directory.CreateDirectory(outputDir);
var origDir = Environment.CurrentDirectory;
Environment.CurrentDirectory = outputDir;

var module = ModuleDefMD.Load(asmPath);
Console.WriteLine($"Loaded: {asmPath}");

int extracted = 0;
int skipped = 0;

foreach (var type in module.Types)
{
    if (!type.HasMethods) { skipped++; continue; }
    var tf = TypeTransFile.TryExtract(type);
    if (tf is null) { skipped++; continue; }

    string safeName = type.FullName
        .Replace(" ", "_")
        .Replace(".", "_")
        .Replace("/", "_")
        .Replace("\\", "_")
        .Replace("`", "_")
        .Replace("[", "_")
        .Replace("]", "_")
        .Replace(",", "_");
    if (safeName.Length > 100) safeName = safeName[..100];

    tf.name = safeName;
    tf.Save();
    extracted++;

    if (extracted % 50 == 0)
        Console.WriteLine($"  ... {extracted} types extracted");
}

Environment.CurrentDirectory = origDir;
Console.WriteLine($"\nDone: {extracted} types extracted, {skipped} skipped (no strings)");
