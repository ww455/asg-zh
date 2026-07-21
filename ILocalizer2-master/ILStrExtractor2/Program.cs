using dnlib.DotNet;

using ILocalizer;

using LibILocalizer2;

var module = ModuleDefMD.Load(args[0]);
var typeRid = uint.Parse(args[1]);
string tfName = args[2];

var type = module.ResolveTypeDef(typeRid);
if (type is null)
{
    Console.WriteLine("[ERR] Invalid RID.");
    return;
}
var tf = TypeTransFile.TryExtract(type, tfName);
if (tf is null)
{
    Console.WriteLine("[ERR] No string in type.");
    return;
}

var typeDefDict = TypeTransFile.BuildTypeDefsDict(module);
if (typeDefDict[tf].Count > 1)
{
    Console.WriteLine("[ERR] Multiple matching types:");
    foreach (var typeDef in typeDefDict[tf])
    {
        Console.WriteLine(typeDef.FullName);
    }
    return;
}

tf.Save();

var verifyTf = TypeTransFile.Load(tfName + ".xlf");
if (verifyTf != tf)
{
    Console.WriteLine($"[ERR] TransFile validation failed.");
    return;
}
