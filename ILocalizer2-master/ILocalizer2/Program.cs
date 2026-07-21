using dnlib.DotNet;
using dnlib.DotNet.Writer;

using LibILocalizer2;


string moduleFilename = args[0];
string[] inputPaths = args[1..];

var module = ModuleDefMD.Load(moduleFilename);

Console.Write("[INFO] Building Trans-TypeDef dictionary...");
var tfDefs = TypeTransFile.BuildTypeDefsDict(module);
Console.WriteLine("Done.");

int successCnt = 0;
List<string> failedList = [];
foreach (var tf in LoadTypeFiles(inputPaths))
{
    if (!tfDefs.TryGetValue(tf, out var typeDefs))
    {
        failedList.Add(tf.name);
        Console.WriteLine($"[WARN] {tf.name} has NO MATCHING TypeDef.");
        continue;
    }
    if (typeDefs.Count > 1)
    {
        failedList.Add(tf.name);
        Console.WriteLine($"[WARN] {tf.name} has MULTIPLE MATCHING TypeDefs:");
        foreach (var typeDef in typeDefs)
        {
            Console.WriteLine(typeDef.FullName);
        }
        Console.WriteLine($"Skip {tf.name}");
        continue;
    }
    ++successCnt;
    // Console.WriteLine($"[INFO] {tf.name} match {typeDefs.First().FullName}");
    tf.Apply(typeDefs.First());
}

if (failedList.Count > 0)
{
    Console.WriteLine($"[WARN] {successCnt} trans-file(s) applied, {failedList.Count} FAILED:");
    foreach (var name in failedList)
    {
        Console.WriteLine(name);
    }
}
else
{
    Console.WriteLine($"[INFO] All {successCnt} trans-file(s) applied.");
}

Console.Write("[INFO] Saving module...");
module.Write(
    Path.Join(Path.GetDirectoryName(moduleFilename),
        $"{Path.GetFileNameWithoutExtension(moduleFilename)}_Localized{Path.GetExtension(moduleFilename)}"),
    new ModuleWriterOptions(module)
);
Console.WriteLine("Done.");

static IEnumerable<TypeTransFile> LoadTypeFiles(string[] inputPaths)
{
    foreach (var p in inputPaths)
    {
        if (File.Exists(p)) yield return TypeTransFile.Load(p);
        else if (Directory.Exists(p))
        {
            foreach (var f in
                Directory.GetFiles(p, "*.xlf", SearchOption.AllDirectories))
            {
                yield return TypeTransFile.Load(f);
            }
        }
        else throw new FileNotFoundException(p);
    }
}
