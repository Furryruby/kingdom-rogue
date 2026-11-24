using Mono.Cecil;
using System.Text;

// Usage:
//   ApiDump types <Name1,Name2,...>     dump full members (declared + base chain) of the named types
//   ApiDump find <regex>                list type names matching regex
//   ApiDump members <regex>             list "Type.Member" whose member name matches regex
var dllPath = Environment.GetEnvironmentVariable("APIDUMP_DLL")
    ?? @"C:\Program Files (x86)\Steam\steamapps\common\Kingdom Two Crowns\BepInEx\interop\Assembly-CSharp.dll";

var resolver = new DefaultAssemblyResolver();
resolver.AddSearchDirectory(Path.GetDirectoryName(dllPath)!);
using var module = ModuleDefinition.ReadModule(dllPath, new ReaderParameters { AssemblyResolver = resolver, ReadingMode = ReadingMode.Deferred });

var all = new List<TypeDefinition>();
void Collect(IEnumerable<TypeDefinition> ts) { foreach (var t in ts) { all.Add(t); Collect(t.NestedTypes); } }
Collect(module.Types);

var mode = args.Length > 0 ? args[0] : "find";
var arg = args.Length > 1 ? args[1] : ".";
var sb = new StringBuilder();

switch (mode)
{
    case "find":
    {
        var rx = new System.Text.RegularExpressions.Regex(arg, System.Text.RegularExpressions.RegexOptions.IgnoreCase);
        foreach (var t in all.Where(t => rx.IsMatch(t.Name)).OrderBy(t => t.FullName))
            sb.AppendLine($"{t.FullName} : {t.BaseType?.Name}");
        break;
    }
    case "members":
    {
        var rx = new System.Text.RegularExpressions.Regex(arg, System.Text.RegularExpressions.RegexOptions.IgnoreCase);
        foreach (var t in all.OrderBy(t => t.FullName))
        {
            foreach (var f in t.Fields.Where(f => rx.IsMatch(f.Name) && !f.Name.StartsWith("NativeFieldInfoPtr")))
                sb.AppendLine($"{t.FullName}.F {f.FieldType.Name} {f.Name}");
            foreach (var p in t.Properties.Where(p => rx.IsMatch(p.Name)))
                sb.AppendLine($"{t.FullName}.P {p.PropertyType.Name} {p.Name}");
            foreach (var m in t.Methods.Where(m => !m.IsSpecialName && rx.IsMatch(m.Name)))
                sb.AppendLine($"{t.FullName}.M {m.ReturnType.Name} {m.Name}({Params(m)}){(m.IsStatic ? " static" : "")}");
        }
        break;
    }
    case "types":
    {
        foreach (var name in arg.Split(',', StringSplitOptions.RemoveEmptyEntries | StringSplitOptions.TrimEntries))
        {
            var t = all.FirstOrDefault(x => x.FullName == name) ?? all.FirstOrDefault(x => x.Name == name);
            if (t == null) { sb.AppendLine($"### {name}: NOT FOUND"); continue; }
            Dump(t, sb, true);
        }
        break;
    }
}

Console.OutputEncoding = Encoding.UTF8;
Console.Write(sb.ToString());
return 0;

static void Dump(TypeDefinition type, StringBuilder sb, bool withBases)
{
    sb.AppendLine();
    sb.AppendLine($"=== {type.FullName} : {type.BaseType?.FullName} ===");
    if (type.IsEnum)
    {
        foreach (var f in type.Fields.Where(f => f.IsStatic && f.HasConstant))
            sb.AppendLine($"  {f.Name} = {f.Constant}");
        return;
    }
    foreach (var f in type.Fields.Where(f => !f.Name.StartsWith("NativeFieldInfoPtr") && !f.Name.StartsWith("NativeMethodInfoPtr")).OrderBy(f => f.Name))
        sb.AppendLine($"  F {(f.IsStatic ? "static " : "")}{f.FieldType.Name} {f.Name}");
    foreach (var p in type.Properties.OrderBy(p => p.Name))
        sb.AppendLine($"  P {(p.GetMethod?.IsStatic == true ? "static " : "")}{p.PropertyType.Name} {p.Name}{(p.SetMethod != null ? " {set}" : "")}");
    foreach (var m in type.Methods.Where(m => !m.IsSpecialName || m.Name == ".ctor").Where(m => m.Name != ".ctor").OrderBy(m => m.Name))
        sb.AppendLine($"  M {(m.IsStatic ? "static " : "")}{(m.IsVirtual ? "virtual " : "")}{m.ReturnType.Name} {m.Name}{(m.HasGenericParameters ? "<" + string.Join(",", m.GenericParameters.Select(g => g.Name)) + ">" : "")}({Params(m)})");
    foreach (var e in type.Events)
        sb.AppendLine($"  E {e.EventType.Name} {e.Name}");
    if (!withBases) return;
    var cur = type.BaseType;
    while (cur != null)
    {
        TypeDefinition bt;
        try { bt = cur.Resolve(); } catch { break; }
        if (bt == null || bt.Module != type.Module) { sb.AppendLine($"  (base {cur.FullName})"); break; }
        sb.AppendLine($"  --- base {bt.FullName}: see separately");
        cur = bt.BaseType;
    }
}

static string Params(MethodDefinition m) => string.Join(", ", m.Parameters.Select(p => $"{p.ParameterType.Name} {p.Name}"));
