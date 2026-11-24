using System.Collections;
using System.Reflection;
using System.Text;

// Usage: dotnet run -c Release -- [KingdomRogue.dll] [GameDir] [out.md]
var root = Path.GetFullPath(Path.Combine(AppContext.BaseDirectory, "..", "..", "..", "..", ".."));
var dll = args.Length > 0 ? args[0] : Path.Combine(root, "src", "bin", "Release", "net6.0", "KingdomRogue.dll");
var gameDir = args.Length > 1 ? args[1] : @"C:\Program Files (x86)\Steam\steamapps\common\Kingdom Two Crowns";
var outPath = args.Length > 2 ? args[2] : Path.Combine(root, "docs", "当前卡牌清单.md");

var probe = new[] { Path.GetDirectoryName(dll), Path.Combine(gameDir, "BepInEx", "core"), Path.Combine(gameDir, "BepInEx", "interop") };
AppDomain.CurrentDomain.AssemblyResolve += (_, e) =>
{
    var name = new AssemblyName(e.Name).Name + ".dll";
    foreach (var dir in probe)
    {
        var p = Path.Combine(dir, name);
        if (File.Exists(p))
            return Assembly.LoadFrom(p);
    }
    return null;
};

var asm = Assembly.LoadFrom(dll);
var catalog = asm.GetType("KingdomRogue.Data.UpgradeCatalog", true);
var all = (IEnumerable)catalog.GetField("All", BindingFlags.Public | BindingFlags.Static).GetValue(null);
var schoolName = catalog.GetMethod("SchoolName", BindingFlags.Public | BindingFlags.NonPublic | BindingFlags.Static);

object F(object o, string n) => o.GetType().GetField(n)?.GetValue(o) ?? o.GetType().GetProperty(n)?.GetValue(o);
string School(object s) => s == null ? "" : schoolName != null ? (string)schoolName.Invoke(null, new[] { s }) : s.ToString();

var tierNames = new Dictionary<string, string>
{
    ["Basic"] = "基础", ["Advanced"] = "进阶", ["Fusion"] = "融合", ["King"] = "王卡", ["KingAdvanced"] = "进阶王卡", ["Contract"] = "契约",
};
var rarityNames = new Dictionary<string, string> { ["Common"] = "普通", ["Rare"] = "稀有", ["Epic"] = "史诗", ["King"] = "王卡" };
string Tier(object t) => tierNames.TryGetValue(t.ToString(), out var v) ? v : t.ToString();
string Rarity(object r) => rarityNames.TryGetValue(r.ToString(), out var v) ? v : r.ToString();
string Cell(string s) => (s ?? "").Replace("|", "\\|").Replace("\n", " ");

string Desc(object def, int n)
{
    try { return ((Func<int, string>)F(def, "Desc"))?.Invoke(n) ?? ""; }
    catch (Exception ex) { return $"(desc error: {ex.GetType().Name})"; }
}

string MapNote(object d) => (string)F(d, "MapNote") is { Length: > 0 } m ? m : "全部";

var defs = all.Cast<object>().ToList();
var sb = new StringBuilder();
sb.AppendLine("# 当前卡牌清单（从代码自动导出）");
sb.AppendLine();
sb.AppendLine($"> 由 `tools/CardExport` 从 `KingdomRogue.dll` 的 `UpgradeCatalog.All` 导出，共 {defs.Count} 张，导出时间 {DateTime.Now:yyyy-MM-dd HH:mm}。");
sb.AppendLine("> 「效果」是 1 层时的描述；可叠多层的卡另列满层描述。改了卡牌后重新运行：`cd tools/CardExport; dotnet run -c Release`。");
sb.AppendLine();
sb.AppendLine("## 改数值去哪里改");
sb.AppendLine();
sb.AppendLine("| 内容 | 位置 |");
sb.AppendLine("|---|---|");
sb.AppendLine("| 卡牌名称、描述、层数、稀有度、效果数值 | `src/Data/UpgradeCatalog.cs`（`AddCard` / `AddFusion` / `AddKing` / `AddContract`） |");
sb.AppendLine("| 前置规则（进阶需同流派基础、融合需两流派各 1 张、王卡需同流派 2 张） | `src/Data/CardRules.cs` |");
sb.AppendLine("| 每局王卡上限（当前 2） | `UpgradeCatalog.MaxKingCards` |");
sb.AppendLine("| 抽卡权重：普通 10 / 稀有 6 / 史诗 3 / 王卡 2，推进已有流派或非基础卡 ×1.8 | `RunManager.Weight` |");
sb.AppendLine("| 每次选项数（3 + 加成，最多 6） | `RunManager.ChoiceCount` / `MaxOfferSize` |");
sb.AppendLine("| 效果的具体实现（伤害、经济、城墙、航海等） | `src/Systems/*.cs`，属性字段在 `src/Data/RogueStats.cs` |");
sb.AppendLine();
sb.AppendLine("验收状态（✅/⏳）见 `肉鸽选项表.md` 和 `开发进度.md`。");
sb.AppendLine();

var order = new[] { "Basic", "Advanced", "Fusion", "King", "KingAdvanced", "Contract" };
foreach (var group in defs.GroupBy(d => F(d, "Tier").ToString()).OrderBy(g => Array.IndexOf(order, g.Key)))
{
    sb.AppendLine($"## {Tier(group.Key)}（{group.Count()} 张）");
    sb.AppendLine();
    if (group.Key == "Contract")
    {
        sb.AppendLine("| 名称 | id | 好处 | 代价 |\n|---|---|---|---|");
        foreach (var d in group.OrderBy(d => (string)F(d, "Id")))
        {
            var text = System.Text.RegularExpressions.Regex.Replace(Desc(d, 1), "</?color[^>]*>", "");
            var boon = text;
            var cost = "";
            var i = text.IndexOf("代价：", StringComparison.Ordinal);
            if (i >= 0)
            {
                boon = text.Substring(0, i).Trim();
                cost = text.Substring(i + 3).Trim();
            }
            boon = boon.Replace("好处：", "");
            sb.AppendLine($"| {Cell((string)F(d, "Name"))} | `{F(d, "Id")}` | {Cell(boon)} | {Cell(cost)} |");
        }
        sb.AppendLine();
        continue;
    }
    var isFusion = group.Key == "Fusion";
    sb.AppendLine(isFusion
        ? "| 流派 | 计点 | 名称 | id | 效果 | 出现地图 |\n|---|---|---|---|---|---|"
        : "| 流派 | 计点 | 名称 | id | 稀有度 | 层数 | 效果（1 层） | 满层效果 | 前置 | 出现地图 |\n|---|---|---|---|---|---|---|---|---|---|");
    foreach (var d in group.OrderBy(d => (int)F(d, "School")).ThenBy(d => (string)F(d, "Id")))
    {
        var school = School(F(d, "School"));
        var school2 = F(d, "School2");
        if (school2 != null)
            school += " + " + School(school2);
        var pts = Cell(F(d, "PointText") as string);
        var max = (int)F(d, "MaxStacks");
        var stacks = max >= 99 ? "∞" : max.ToString();
        var d1 = Desc(d, 1);
        var dMax = max > 1 && max < 99 ? Desc(d, max) : "";
        if (dMax == d1)
            dMax = "";
        sb.AppendLine(isFusion
            ? $"| {school} | {pts} | {Cell((string)F(d, "Name"))} | `{F(d, "Id")}` | {Cell(d1)} | {Cell(MapNote(d))} |"
            : $"| {school} | {pts} | {Cell((string)F(d, "Name"))} | `{F(d, "Id")}` | {Rarity(F(d, "Rarity"))} | {stacks} | {Cell(d1)} | {Cell(dMax)} | {Cell((string)F(d, "Requires"))} | {Cell(MapNote(d))} |");
    }
    sb.AppendLine();
}

File.WriteAllText(outPath, sb.ToString(), new UTF8Encoding(false));
Console.WriteLine($"Exported {defs.Count} cards -> {outPath}");
