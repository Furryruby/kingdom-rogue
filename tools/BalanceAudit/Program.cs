using System.Collections;
using System.Globalization;
using System.Reflection;
using System.Text;

// 读卡面，按 docs/数值管理器.md 的尺子折成倍数，写出报告。不改卡。
// dotnet run -c Release --project tools/BalanceAudit -- <dll> <gameDir> <out.md>
var root = Path.GetFullPath(Path.Combine(AppContext.BaseDirectory, "..", "..", "..", "..", ".."));
var dll = args.Length > 0 ? args[0] : Path.Combine(root, "src", "bin", "Release", "net6.0", "KingdomRogue.dll");
var gameDir = args.Length > 1 ? args[1] : DefaultGameDir();
var outPath = args.Length > 2 ? args[2] : Path.Combine(root, "docs", "数值管理报告.md");

static string DefaultGameDir()
{
    var env = Environment.GetEnvironmentVariable("KINGDOM_GAMEDIR");
    var candidates = new List<string>();
    if (!string.IsNullOrWhiteSpace(env))
        candidates.Add(env);
    var pf86 = Environment.GetFolderPath(Environment.SpecialFolder.ProgramFilesX86);
    var pf = Environment.GetFolderPath(Environment.SpecialFolder.ProgramFiles);
    if (!string.IsNullOrEmpty(pf86))
        candidates.Add(Path.Combine(pf86, "Steam", "steamapps", "common", "Kingdom Two Crowns"));
    if (!string.IsNullOrEmpty(pf))
        candidates.Add(Path.Combine(pf, "Steam", "steamapps", "common", "Kingdom Two Crowns"));
    foreach (var drive in new[] { "C", "D", "E", "F" })
    {
        candidates.Add(drive + @":\SteamLibrary\steamapps\common\Kingdom Two Crowns");
        candidates.Add(drive + @":\Steam\steamapps\common\Kingdom Two Crowns");
    }
    foreach (var candidate in candidates)
    {
        if (File.Exists(Path.Combine(candidate, "KingdomTwoCrowns.exe")))
            return candidate;
    }
    throw new InvalidOperationException("找不到游戏目录。请传入参数，或设置环境变量 KINGDOM_GAMEDIR。");
}

var probe = new[] { Path.GetDirectoryName(dll), Path.Combine(gameDir, "BepInEx", "core"), Path.Combine(gameDir, "BepInEx", "interop") };
AppDomain.CurrentDomain.AssemblyResolve += (_, e) =>
{
    var name = new AssemblyName(e.Name).Name + ".dll";
    foreach (var dir in probe)
    {
        if (string.IsNullOrEmpty(dir))
            continue;
        var p = Path.Combine(dir, name);
        if (File.Exists(p))
            return Assembly.LoadFrom(p);
    }
    return null;
};

var asm = Assembly.LoadFrom(dll);
var catalog = asm.GetType("KingdomRogue.Data.UpgradeCatalog", true);
var all = ((IEnumerable)catalog.GetField("All", BindingFlags.Public | BindingFlags.Static).GetValue(null)).Cast<object>().ToList();
var schoolName = catalog.GetMethod("SchoolName", BindingFlags.Public | BindingFlags.NonPublic | BindingFlags.Static);
object Field(object o, string n) => o.GetType().GetField(n)?.GetValue(o) ?? o.GetType().GetProperty(n)?.GetValue(o);
string School(object s) => s == null ? "" : (string)schoolName.Invoke(null, new[] { s });
string Desc(object def, int n)
{
    try { return ((Func<int, string>)Field(def, "Desc"))?.Invoke(n) ?? ""; }
    catch (Exception ex) { return "(描述读取失败 " + ex.GetType().Name + ")"; }
}

var tierCn = new Dictionary<string, string>
{
    ["Basic"] = "基础", ["Advanced"] = "进阶", ["Fusion"] = "融合", ["King"] = "王卡", ["KingAdvanced"] = "进阶王卡",
};
var budget = new Dictionary<string, Budget>
{
    ["Basic"] = new Budget(10, 6, 10, 10, 10),
    ["Advanced"] = new Budget(15, 9, 15, 15, 15),
    ["Fusion"] = new Budget(25, 12, 25, 25, 20),
    ["King"] = new Budget(25, 12, 25, 25, 15),
    ["KingAdvanced"] = new Budget(40, 20, 40, 40, 25),
};

var rows = new List<Row>();
var missing = new List<string>();
foreach (var def in all)
{
    var id = (string)Field(def, "Id");
    var tier = Field(def, "Tier").ToString();
    if (!budget.ContainsKey(tier))
        continue;
    var max = (int)Field(def, "MaxStacks");
    var school = School(Field(def, "School"));
    var school2 = Field(def, "School2");
    if (school2 != null)
        school += " + " + School(school2);
    var text = Desc(def, 1);
    if (!Known.TryGetValue(id, out var g))
    {
        missing.Add(id);
        g = new Guess(1, 1, 0, 0, 0, 0, 0, 0, true, "还没有折算");
    }
    var b = budget[tier];
    var combat = g.Combat / g.Unit;
    var ehp = g.Ehp / g.Unit;
    var face = Share(combat, b.Combat) + Share(g.Gold, b.Gold) + Share(g.Build, b.Build)
        + Share(ehp, b.Ehp) + Share(g.Price, b.Price) + g.Extra;
    var allowed = Math.Min(4.0, 1.0 / Math.Max(0.05, g.Uptime));
    string flag = "";
    if (!g.Utility)
    {
        if (face > allowed * 1.45)
            flag = "偏高";
        else if ((g.Uptime >= 0.75 && face < 0.50) || (g.Uptime < 0.75 && face < 0.45))
            flag = "偏低";
    }
    rows.Add(new Row
    {
        Id = id, Name = (string)Field(def, "Name"), Tier = tier, TierCn = tierCn[tier], School = school,
        Max = max, Text = text, Face = face, Allowed = allowed, Uptime = g.Uptime, Flag = flag,
        Utility = g.Utility, Note = g.Note,
        Parts = Parts(g, b),
    });
}

var median = new Dictionary<string, double>();
foreach (var group in rows.Where(r => !r.Utility).GroupBy(r => r.Tier))
{
    var values = group.Select(r => r.Face).OrderBy(v => v).ToList();
    median[group.Key] = values.Count == 0 ? 1 : values[values.Count / 2];
}
foreach (var r in rows)
{
    var mid = median.TryGetValue(r.Tier, out var m) && m > 0.05 ? m : 1;
    r.VsPeers = r.Utility ? 0 : r.Face / mid;
}

var sb = new StringBuilder();
sb.AppendLine("# 数值管理报告");
sb.AppendLine();
sb.AppendLine($"> 生成时间 {DateTime.Now:yyyy-MM-dd HH:mm}。读了 {rows.Count} 张卡的卡面。规则见 `docs/数值管理器.md`。这次只出报告，没有改任何卡的数值。");
sb.AppendLine("> 倍数是「这一层相对于该等级预算」。可叠多层的卡，满层大约是层数乘这一层；卡面写了共用上限的，以折算说明为准。");
sb.AppendLine();
sb.AppendLine("## 同级中位数");
sb.AppendLine();
sb.AppendLine("中位数来自这一批评分，不是设计预算。设计预算的 1.0 才是「一张这个等级的卡该有的一份」。中位数高于 1，说明这一级现在的卡面整体比尺子肥。");
sb.AppendLine();
sb.AppendLine("| 等级 | 计入的卡 | 账面倍数中位数 |");
sb.AppendLine("|---|---|---|");
foreach (var key in new[] { "Basic", "Advanced", "Fusion", "King", "KingAdvanced" })
{
    var n = rows.Count(r => r.Tier == key && !r.Utility);
    var mid = median.TryGetValue(key, out var m) ? m : 0;
    sb.AppendLine($"| {tierCn[key]} | {n} | {F(mid)} |");
}
sb.AppendLine();

void Section(string title, string lead, IEnumerable<Row> list)
{
    var items = list.ToList();
    sb.AppendLine("## " + title);
    sb.AppendLine();
    sb.AppendLine(lead);
    sb.AppendLine();
    if (items.Count == 0)
    {
        sb.AppendLine("没有。");
        sb.AppendLine();
        return;
    }
    sb.AppendLine("| 等级 | 卡 | 描述 | 账面 | 允许上限 | 相对同级中位数 | 折算 |");
    sb.AppendLine("|---|---|---|---|---|---|---|");
    foreach (var r in items)
        sb.AppendLine($"| {r.TierCn} | {r.Name} `{r.Id}` | {Cell(r.Text)} | {F(r.Face)} | {F(r.Allowed)} | {F(r.VsPeers)} | {Cell(r.Note)} |");
    sb.AppendLine();
}

Section("明显高于该等级",
    "账面超过「条件补偿上限 × 1.45」。补偿上限是 min(4, 1/覆盖比例)，平时生效的卡上限就是 1.45 倍。",
    rows.Where(r => r.Flag == "偏高").OrderByDescending(r => r.Face / r.Allowed));
Section("明显低于该等级",
    "平时生效却不到预算的一半，或者触发很窄、账面却连 0.45 倍都不到。条件苛刻但账面已经抬上去的，不记在这里。",
    rows.Where(r => r.Flag == "偏低").OrderBy(r => r.Face));

sb.AppendLine("## 全部卡");
sb.AppendLine();
sb.AppendLine("| 等级 | 卡 | 描述 | 层数 | 账面 | 允许 | 同级 | 判断 | 各方面 | 折算说明 |");
sb.AppendLine("|---|---|---|---|---|---|---|---|---|---|");
foreach (var r in rows.OrderBy(r => r.Tier).ThenByDescending(r => r.Face))
{
    var judge = r.Utility ? "功能" : string.IsNullOrEmpty(r.Flag) ? "" : r.Flag;
    sb.AppendLine($"| {r.TierCn} | {r.Name} `{r.Id}` | {Cell(r.Text)} | {(r.Max >= 99 ? "∞" : r.Max.ToString())} | {F(r.Face)} | {F(r.Allowed)} | {(r.Utility ? "" : F(r.VsPeers))} | {judge} | {Cell(r.Parts)} | {Cell(r.Note)} |");
}
sb.AppendLine();
if (missing.Count > 0)
{
    sb.AppendLine("## 还没有折算");
    sb.AppendLine();
    foreach (var id in missing)
        sb.AppendLine("- `" + id + "`");
    sb.AppendLine();
}

File.WriteAllText(outPath, sb.ToString(), new UTF8Encoding(false));
Console.WriteLine($"cards={rows.Count} high={rows.Count(r => r.Flag == "偏高")} low={rows.Count(r => r.Flag == "偏低")} missing={missing.Count} -> {outPath}");

static double Share(double raw, double bud) => Math.Abs(bud) < 0.001 ? 0 : raw / bud;
static string F(double v) => v.ToString("0.00", CultureInfo.InvariantCulture);
static string Cell(string s) => (s ?? "").Replace("|", "\\|").Replace("\n", " ");
static string Parts(Guess g, Budget b)
{
    var bits = new List<string>();
    void Add(string name, double raw, double bud)
    {
        if (Math.Abs(raw) < 0.05)
            return;
        bits.Add($"{name} {F(Share(raw, bud))}");
    }
    Add("战斗", g.Combat / g.Unit, b.Combat);
    Add("生命", g.Ehp / g.Unit, b.Ehp);
    Add("金币", g.Gold, b.Gold);
    Add("施工", g.Build, b.Build);
    Add("物价", g.Price, b.Price);
    if (Math.Abs(g.Extra) > 0.05)
        bits.Add("其他 " + F(g.Extra));
    return bits.Count == 0 ? "—" : string.Join("，", bits);
}

internal sealed class Budget
{
    public Budget(double combat, double gold, double build, double ehp, double price)
    {
        Combat = combat; Gold = gold; Build = build; Ehp = ehp; Price = price;
    }
    public double Combat, Gold, Build, Ehp, Price;
}

internal sealed class Guess
{
    public Guess(double uptime, double unit, double combat, double gold, double build, double ehp, double price, double extra, bool utility, string note)
    {
        Uptime = uptime; Unit = unit; Combat = combat; Gold = gold; Build = build; Ehp = ehp; Price = price; Extra = extra; Utility = utility; Note = note;
    }
    public double Uptime, Unit, Combat, Gold, Build, Ehp, Price, Extra;
    public bool Utility;
    public string Note;
}

internal sealed class Row
{
    public string Id, Name, Tier, TierCn, School, Text, Note, Flag, Parts;
    public int Max;
    public double Face, Allowed, Uptime, VsPeers;
    public bool Utility;
}

// 覆盖、人数系数、各方面的账面量。战斗/生命是百分数，金币是每天枚数，施工和物价是百分数。其他是已经折好的「该等级份数」。
static class Known
{
    public static bool TryGetValue(string id, out Guess g) => Store.TryGetValue(id, out g);
    static readonly Dictionary<string, Guess> Store = Build();

    static Dictionary<string, Guess> Build()
    {
        Guess G(double up, double unit, double combat, double gold, double build, double ehp, double price, double extra, string note, bool utility = false)
            => new Guess(up, unit, combat, gold, build, ehp, price, extra, utility, note);
        var m = new Dictionary<string, Guess>();
        void A(string id, Guess g) => m[id] = g;

        A("eco_guild", G(1, 1, 0, 0, 0, 0, 10, 0, "每层价格 -10%"));
        A("eco_tax", G(1, 1, 0, 3, 0, 0, 0, 0, "假设每天亲手捡 20 枚，15% 再得 1 枚，大约 +3 金"));
        A("eco_windfall", G(1, 1, 0, 2, 0, 0, 0, 0, "10 金只在拿卡时进账，按大约 5 天摊成每天 2 金"));
        A("harvest_lumber", G(1, 1, 0, 5, 0, 0, 0, 0, "大约每天 10 棵树，一半多 1 金"));
        A("harvest_market", G(1, 1, 0, 0, 0, 0, 0, 0, "货架变多，不直接加战斗或金币", true));
        A("eco_harvest", G(1, 1, 0, 8, 0, 0, 0, 0, "8 块田各 +1 金；全图另有每天 9 金上限，多层不会线性变肥"));
        A("eco_refuge", G(1, 1, 0, 0, 0, 0, 0, 0, "每天多 1 名流民", true));
        A("unit_militia", G(1, 1, 0, 0, 20, 0, 0, 0.4, "建造 +20%；移速 +10% 另计 0.4 份"));
        A("hunt_fur", G(1, 1, 0, 4, 0, 0, 0, 0, "33% 多 1 金，按每天大约打出 4 枚估，上限 8 枚"));
        A("hunt_instinct", G(1, 1, 25, 0, 0, 0, 0, 0, "对动物 +1 伤接近翻倍，只占弓手输出约四分之一，折成 +25%"));
        A("hunt_migration", G(1, 1, 0, 4, 0, 0, 0, 0, "多 6 只兔子，按大约一半被打掉、每只 1 金"));
        A("hunt_quarry", G(1, 1, 0, 4, 0, 0, 0, 0, "一层把兔和鹿合计上限 +8，不保证当天打完"));
        A("unit_merc", G(1, 1, 0, 0, 0, 0, 0, 0, "立刻 2 名弓手", true));
        A("war_arrow", G(1, 1, 10, 0, 0, 0, 0, 0, "双倍概率 +10% 就是期望伤害 +10%"));
        A("war_range", G(1, 1, 0, 0, 0, 0, 0, 0.5, "射程 +15% 不直接加伤害，估半份"));
        A("war_rapid", G(1, 1, 10, 0, 0, 0, 0, 0, "攻速 +10%"));
        A("build_stone", G(1, 1, 0, 0, 0, 0, 0, 0, "解锁石制建筑", true));
        A("wall_mend", G(0.5, 1, 0, 0, 0, 15, 0, 0, "夜里回血，按有效生命 +15%，只在夜里"));
        A("war_wall", G(1, 1, 0, 0, 0, 25, 0, 0, "20% 挡格约等于有效生命 +25%"));
        A("knight_charge", G(0.7, 1.5, 20, 0, 0, 0, 0, 0.3, "小队攻速 +20%，人数少先 ÷1.5；移速另计。覆盖按不全程在打"));
        A("knight_squire", G(1, 1.5, 0, 0, 0, 11, 0, 0.4, "10% 挡格约 +11% 有效生命再 ÷1.5；盾牌 -1 金另计"));
        A("knight_volley", G(0.7, 1.5, 20, 0, 0, 0, 0, 0, "小队弓手攻速 +20%，人数少 ÷1.5"));
        A("war_armor", G(1, 1, 0, 0, 0, 18, 0, 0, "全体 15% 挡格约 +18% 有效生命"));
        A("war_knight", G(1, 1.5, 0, 0, 0, 25, 0, 1, "20% 挡格约 +25% 有效生命后 ÷1.5；反伤 2 点按一份伤害计"));
        A("blood_frenzy", G(0.0625, 1, 40, 0, 0, 0, 0, 0, "血月夜期望伤害 +40%。血月约 16 天一夜，补偿最多 4 倍"));
        A("blood_laststand", G(0.1, 1, 50, 0, 0, 0, 0, 0, "两边钱袋都空才触发，估一成时间；触发时期望 +50%"));
        A("siege_berserker", G(1, 1, 30, 0, 0, 50, 0, 0, "狂战士按普通人数量。期望伤害 +30%，生命 +50%"));
        A("siege_catapult", G(1, 2, 20, 0, 0, 0, 0, 0, "投石很少，双倍 +20% 先 ÷2"));
        A("siege_ninja", G(1, 1.5, 40, 0, 0, 18, 0, 0, "双倍 +40%，15% 挡格约 +18% 生命，人数少再 ÷1.5"));
        A("siege_oil", G(1, 1, 20, 0, 0, 0, 0, 0, "火焰 ×1.5 是 +50%，火焰只占一部分输出，折成整体 +20%"));
        A("siege_works", G(1, 2, 50, 0, 0, 0, 25, 0, "装填 +50% 按投石/弩炮 ÷2；单位价格 -25% 另计"));
        A("war_siege", G(1, 1, 0, 0, 0, 0, 0, 2, "弩炮双倍 +20%÷2 与长矛 +15%÷1.5 各约 1 份，两样都有时相加"));
        A("crown_edict", G(1, 1, 0, 1, 0, 0, 0, 0, "重抽少 1 金，按偶尔重抽折每天约 1 金"));
        A("eco_dice", G(1, 1, 0, 0, 0, 0, 0, 0, "每座岛多 1 次重抽", true));
        A("eco_gems", G(1, 1, 0, 4, 0, 0, 0, 0, "3 天 1 颗宝石，按 1 颗大约 12 金折每天 4 金"));
        A("war_steed", G(1, 1, 0, 0, 0, 0, 0, 0.6, "坐骑速度和体力，估 0.6 份"));
        A("voy_shipwright", G(0.45, 1, 0, 0, 25, 0, 0, 0.3, "造船工时 -25%，造船只占一部分工程；送的船板另计"));
        A("voy_supply", G(1, 1, 0, 4, 0, 0, 0, 0, "每人 2 金，只有 1 层。按 8 人、约 4 天一座岛，摊成每天 4 金"));
        A("voy_tailwind", G(0.25, 1, 0, 0, 0, 0, 0, 1.2, "登岛当天全体移速翻倍、君主 +30%。按大约四分之一时间在刚登的岛上估"));
        A("voy_game", G(0.25, 1, 0, 4, 0, 0, 0, 0, "前 3 天猎金 +50%。按打猎每天约 8 金、登岛窗口约占四分之一"));
        A("voy_stipend", G(0.25, 1, 0, 11, 0, 0, 0, 0, "连续 3 个黎明各 15 金，合计 45。按大约 4 天一座岛摊成每天约 11 金"));

        A("eco_compound", G(0.7, 1, 0, 6, 0, 0, 0, 0, "要已有银行。利息 +5% 并且上限 ×3，按每天多大约 6 金估"));
        A("eco_interest", G(1, 1, 0, 6, 0, 0, 0, 0, "一层 20%，上限 10 金。按钱袋约 30 金计，实际大约 6 金"));
        A("eco_morale", G(1, 1, 10, 0, 0, 0, 0, 0, "钱袋里的金币换成攻速，按中期大约 +10% 估，上限 +20%"));
        A("struct_mint", G(1, 1, 0, 6, 0, 0, 0, 0, "一座铸币所每天 6 金。这张可以反复拿"));
        A("build_bless_farmer", G(1, 1, 0, 5, 0, 0, 0, 0.8, "神像让农活明显变快，再加一块田。速度另计 0.8 份，金币按大约 +5"));
        A("farm_promote", G(0.6, 1, 0, 4, 0, 0, 0, 0, "先收满 50 金才晋升，×1.5 只作用在晋升的那几块田"));
        A("harvest_granary", G(0.25, 1, 0, 16, 0, 0, 0, 0, "只有冬季。8 块田 ×2 金。冬季大约占四分之一时间"));
        A("harvest_rally", G(1, 1, 0, 0, 0, 0, 0, 0, "流民改到城堡旁等待雇佣", true));
        A("harvest_soil", G(1, 1, 0, 2, 0, 0, 0, 0.4, "多 1 块田，大约每天 2 金，田本身另计"));
        A("harvest_tireless", G(0.5, 1, 0, 6, 0, 0, 0, 0, "夜里继续种田，按多收大约 6 金、只有夜里"));
        A("hunt_herd", G(1, 1, 0, 4, 0, 0, 0, 0.5, "多 1 头鹿。打掉大约 4 金，多出来的猎物另计 0.5 份"));
        A("hunt_hound", G(1, 1, 0, 0, 0, 0, 0, 0.7, "发现和出猎距离 +50%，估 0.7 份"));
        A("hunt_promote", G(0.6, 1, 12, 0, 0, 0, 0, 0, "晋升后 50% 再射一支，最多 4 人。先要猎满 30 只。折成整体大约 +12%"));
        A("hunt_snare", G(1, 1, 20, 0, 0, 0, 0, 0, "必中按少空箭大约两成，折成期望 +20%"));
        A("hunt_stag", G(1, 1, 0, 12, 0, 0, 0, 0, "再多 3 头鹿，按每头大约 4 金。需要已有鹿群"));
        A("hunt_trophy", G(1, 1, 6, 5, 0, 0, 0, 0, "每天 5 金。攻速要十个黎明才到 +10%，按中期大约 +6% 估"));
        A("build_bless_archer", G(1, 1, 30, 0, 0, 0, 0, 0, "弓手神像大约让射击明显变快，按 +30% 攻速估，原版倍率没有逐项重测"));
        A("struct_barracks", G(1, 1, 0, 0, 0, 0, 0, 0, "每 2 个黎明 1 名弓手", true));
        A("unit_marksman", G(0.6, 1.5, 25, 0, 0, 0, 0, 0, "小队弓手晋升后 50% 再射一支。人数少 ÷1.5，还要先射满 30 箭"));
        A("build_bless_worker", G(1, 1, 0, 0, 30, 0, 0, 0, "工人神像让干活变快，按建造大约 +30% 估"));
        A("build_fortify", G(1, 1, 0, 0, 0, 0, 0, 0, "城墙和箭塔立刻升一级", true));
        A("build_iron", G(1, 1, 0, 0, 0, 0, 0, 0, "解锁铁制建筑", true));
        A("work_promote", G(0.7, 1, 0, 0, 12, 0, 0, 0, "晋升后工作 +30%，但只有付满 50 金的几名工匠，折成整体建造 +12%"));
        A("build_bless_knight", G(1, 1.5, 30, 0, 0, 0, 0, 0.4, "骑士神像攻速按 +30% 再 ÷1.5；钱袋变大另计"));
        A("knight_promote", G(0.6, 1.5, 40, 0, 0, 30, 0, 0, "攻击 +1、钱袋 +30%、反伤 +1。人数少 ÷1.5，还要先吃下 30 金"));
        A("knight_shieldwall", G(0.6, 1, 0, 0, 0, 15, 0, 0, "骑士靠近时城墙多 25% 挡格，按经常站在墙边、折成有效生命 +15%"));
        A("struct_banner", G(0.45, 1, 40, 0, 0, 33, 0, 0, "旗内期望伤害 +40%，25% 挡格约 +33% 生命。人不会一直站在旗里"));
        A("blood_gift", G(0.0625, 1, 0, 0, 0, 0, 0, 1.5, "每个血月多 1 次抽卡，估 1.5 份"));
        A("blood_mail", G(0.0625, 1, 0, 0, 0, 40, 0, 0, "血月夜有效生命 +40%，补偿上限 4 倍"));
        A("blood_pact", G(0.6, 1, 20, 0, 0, 0, 0, 0, "每个血月 +10% 双倍，上限 +30%。按一局里大约叠到 +20%"));
        A("blood_rampart", G(0.0625, 1, 0, 0, 0, 33, 0, 0, "血月夜城墙受伤 -25%，约等于有效生命 +33%"));
        A("blood_sacrifice", G(1, 1, 18, -3, 0, 0, 0, 0, "花 3 金，弓箭期望 +25%，弓箭约占输出七成，折成 +18%"));
        A("struct_brazier", G(0.5, 1, 20, 0, 0, 0, 0, 0, "夜里灼烧，按大约 +20% 输出、只在夜里"));
        A("crown_dog", G(1, 1, 0, 0, 0, 0, 0, 0, "小狗不被抱走", true));
        A("crown_hermit", G(1, 1, 0, 0, 0, 0, 0, 0, "隐者不被抱走", true));
        A("crown_majesty", G(1, 1, 0, 0, 0, 0, 0, 0, "王卡上限 +1", true));
        A("crown_page", G(0.8, 1, 0, 0, 0, 0, 0, 0.7, "君主附近移速 +15%，估 0.7 份"));
        A("eco_advisor", G(1, 1, 0, 0, 0, 0, 0, 0, "每次抽卡多 1 个选项", true));
        A("war_ward", G(0.5, 1, 0, 0, 0, 0, 0, 0, "每晚挡 1 次打到君主的攻击", true));
        A("voy_landing", G(0.2, 1, 30, 0, 0, 43, 0, 0, "回到旧岛后的前 3 天。期望伤害 +30%，30% 挡格约 +43% 生命"));
        A("voy_searoute", G(1, 1, 0, 0, 0, 0, 0, 0, "每次抽卡多 1 个选项", true));
        A("voy_veterans", G(0.6, 1, 12, 2, 10, 0, 0, 0, "老兵分在几种单位上。按中期人数估战斗 +12%、建造 +10%、农田大约 +2 金"));

        A("fk_paid", G(0.7, 1, 35, -6, 0, 0, 0, 0, "有金币时再射一支，弓手输出大约 +50%，折成整体 +35%，同时在花钱"));
        A("fus_arms", G(1, 1, 0, 0, 0, 0, 30, 0, "商店和工坊再 -30%"));
        A("fus_farmtax", G(1, 1, 0, 8, 0, 0, 0, 0, "每块田 1 金，上限 10。按 8 块田"));
        A("fus_furtrade", G(1, 1, 0, 14, 0, 0, 0, 0, "5 金再加 3 块碎片，碎片按每天合成 1 颗宝石、大约 9 金"));
        A("fus_goldlegion", G(1, 1, 0, 3, 0, 0, 0, 0, "箭杀 25% 掉 1 金，按每天大约 3 枚"));
        A("fus_loan", G(1, 1, 0, 1, 0, 0, 0, 0.8, "先拿 30，十天还 20，净得 10。手头变宽另计 0.8 份"));
        A("fus_mintmaster", G(1, 1, 0, 7, 0, 0, 0, 0, "会造出一座每天 6 金的铸币所，再 +1。已有铸币所时这张只多 +1"));
        A("fus_warspoils", G(1, 1, 0, 2, 0, 0, 0, 0, "反伤击杀才 50% 掉钱，这种击杀不多，按每天大约 2 金"));
        A("fk_camp", G(1, 1, 0, 0, 0, 0, 0, 1.6, "营地刷新里大约四成半会变成能用的人，估 1.6 份"));
        A("fus_bounty", G(1, 1, 0, 0, 0, 32, 0, 0, "8 块田是 +24% 挡格，约 +32% 有效生命，上限 +30% 挡格"));
        A("fus_estate", G(1, 1, 0, 8, 0, 0, 0, 1, "农夫神像再加每块田 1 金。8 块田约 +8 金，神像速度另计 1 份"));
        A("fus_militia", G(1, 1, 0, 0, 0, 15, 0, 0.3, "农民和工人 30% 挡格，他们不是主力，折成整体有效生命 +15%；移速另计"));
        A("fus_pitchfork", G(1, 1.5, 30, 0, 0, 0, 0, 0, "大约 9 名农民是长矛双倍 +30%，人数少再 ÷1.5，上限 +50%"));
        A("fus_bloodhunt", G(1, 1, 10, 0, 0, 0, 0, 0, "全体期望 +10%。融合预算按王卡的 +25%"));
        A("fus_drive", G(0.4, 1, 20, 0, 0, 0, 0, 0, "城外打动物时期望 +20%。出城打猎按四成时间"));
        A("fus_huntereye", G(0.3, 1, 200, 0, 0, 0, 0, 0, "对动物 ×3 是 +200% 伤害。打猎大约占三成时间"));
        A("fus_tamer", G(1, 1, 0, 0, 0, 0, 0, 0.8, "坐骑在森林里不减速，估 0.8 份"));
        A("fk_double", G(1, 1, 35, 0, 0, 0, 0, 0, "50% 再射一支，弓手输出 +50%，弓手约占整体输出七成，折成 +35%"));
        A("fus_arrownight", G(0.5, 1, 43, 0, 0, 0, 0, 0, "夜里间隔 -30% 约等于攻速 +43%，只在夜里"));
        A("fus_firerain", G(1, 1, 20, 0, 0, 0, 0, 0, "30% 火箭。灼烧按让这一箭大约再多一半伤害，折成整体 +20%"));
        A("fus_horsearcher", G(0.7, 1.5, 50, 0, 0, 0, 0, 0, "小队弓手期望 +50%，人数少 ÷1.5"));
        A("fus_parapet", G(0.55, 1, 43, 0, 0, 0, 0, 0, "靠墙时间隔 -30% 约等于攻速 +43%。弓手不会一直贴墙"));
        A("fus_fortress", G(1, 1, 0, 0, 0, 33, 0, 0, "城墙再 +25% 挡格，约 +33% 有效生命"));
        A("fus_royalcity", G(1, 1, 0, 0, 0, 0, 15, 1.2, "城堡价格 -30% 按物价预算的一部分；立刻升级另计 1.2 份"));
        A("fus_sappers", G(1, 1, 0, 0, 50, 0, 0, 0, "建造 +50%。融合的施工预算是 +25%，工时还有 70% 下限"));
        A("fus_thorns", G(0.5, 1, 20, 0, 0, 0, 0, 0, "撞墙的 1 血怪会被反伤清掉。按夜里有攻城时大约 +20% 输出"));
        A("fk_stand", G(1, 1, 0, 0, 0, 50, 0, 2.5, "城墙生命 +50%。骑士生命 +50% 因为人少再 ÷1.5，约 1.3 份，和每天第一次复活合在其他 2.5 份里"));
        A("fus_martyr", G(0.3, 1, 0, 0, 0, 0, 0, 1.2, "骑士死时周围短时间无敌。不是每天都死骑士"));
        A("fus_siegeknight", G(0.3, 1.5, 25, 0, 0, 40, 0, 0, "只在攻传送门时。骑士 50% 挡格、弓手对门期望 +50%，人数少 ÷1.5"));
        A("fus_artillery", G(0.6, 2, 50, 0, 0, 0, 0, 0, "君主附近攻城单位 ×1.5。投石和弩炮先 ÷2，也不总站在君主旁边"));
        A("fus_scorch", G(1, 1, 35, 0, 0, -20, 0, 0, "火焰 ×2 折成整体大约 +35%，夜里城墙有概率挨双倍伤害，扣掉一截有效生命"));
        A("fus_usurp", G(1, 1, 0, 0, 0, 0, 0, 0, "立刻一张随机王卡", true));
        A("fus_crownsac", G(0.4, 1, 15, 0, 0, 0, 0, 0, "护符触发时周围掉 3 点伤害。要先有护符，触发也不密"));
        A("fus_loneking", G(0.5, 1, 0, 0, 0, 0, 0, 1, "每晚第一次受击给周围 5 秒无敌，估 1 份"));
        A("fus_craftsmen", G(0.6, 1, 0, 0, 20, 0, 0, 0, "大约 10 名老兵工人各 -2% 工时，折成建造大约 +20%。要先有老兵"));
        A("fus_expedition", G(0.6, 1.5, 0, 0, 0, 19, 0, 0, "大约 8 名老兵骑士各 +2% 挡格，约 +19% 有效生命，再 ÷1.5"));
        A("fus_migration", G(0.25, 1, 0, 0, 0, 0, 0, 1.3, "登陆时每名农民再带 2 名平民。大约 4 天才登一次岛"));
        A("fus_navyarcher", G(0.6, 1, 15, 0, 0, 0, 0, 0, "老兵弓手再 +4% 双倍，和原有老兵合计封顶 +30%。这张自己大约贡献 +15%"));
        A("fus_navygun", G(0.5, 1.5, 40, 0, 0, 0, 0, 0, "老兵长矛再 +5% 双倍。按大约 8 人、人数少 ÷1.5，而且要先有老兵"));
        A("fus_seatrade", G(1, 1, 0, 6, 0, 0, 0, 0, "单人拿钱袋 60%。按大约 40 金、4 天一座岛，摊成每天约 6 金。要先有备用钱袋"));

        A("king_empire", G(1, 1, 0, 4, 0, 0, 10, 0, "利息上限 ×2，按多大约 4 金；价格再 -10%"));
        A("king_population", G(1, 1, 0, 0, 0, 0, 0, 1.4, "每天 2 名平民，估 1.4 份"));
        A("king_forest", G(1, 1, 0, 10, 0, 0, 0, 0.4, "猎物金币 ×2。按打猎每天大约 10 金的增量，上限翻倍另计"));
        A("king_iron", G(1, 1, 25, 0, 0, 0, 0, 0, "全体伤害 ×1.25，就是期望 +25%，对齐王卡预算"));
        A("king_architect", G(1, 1, 0, 0, 0, 0, 5, 1.2, "特殊建筑效果 +50% 要手上真有那些建筑，估 1.2 份；价格 -5%"));
        A("king_roundtable", G(1, 1.5, 0, 0, 0, 67, 0, 1.3, "40% 挡格约 +67% 有效生命，人数少再 ÷1.5。反伤 ×2 和骑士神像另计"));
        A("king_destiny", G(0.4, 1, 0, 0, 0, 0, 0, 1.3, "每座岛第一次打到君主时免伤，并给周围短时间无敌"));
        A("king_searuler", G(1, 1, 0, 0, 0, 0, 0, 2.2, "一条船多带 2 弓、2 工、2 农和 1 支骑士小队，人口明显多于一份王卡预算"));

        A("king_goldtouch", G(1, 1, 0, 10, 0, 0, 0, 0, "按每天捡 20 枚、一半再多 1 枚，大约 +10 金。进阶王预算是每天 20 金"));
        A("king_granary", G(1, 1, 0, 20, 0, 0, 0, 0, "每天 20 金，对齐进阶王的金币预算"));
        A("king_totem", G(1, 1, 0, 16, 0, 0, 0, 0, "每天大约 8 次猎杀，50% 出碎片，3 片 1 宝石。按每天 1 颗多、大约 16 金"));
        A("king_volley", G(1, 1, 40, 0, 0, 0, 0, 0, "20% 概率 ×3，期望 +40%，对齐进阶王的战斗预算"));
        A("king_eternal", G(1, 1, 0, 0, 0, 50, 0, 0, "城墙最大生命 +50%"));
        A("king_excalibur", G(1, 1.5, 40, 4, 0, 50, 0, 0, "反伤 ×3 按骑士伤害 +40% 再 ÷1.5；钱袋 +50%；反伤击杀掉钱大约每天 4 金"));
        A("king_dynasty", G(1, 1, 0, 0, 0, 0, 0, 0, "本局结束的传承点 ×2，不增加局内战斗或金币", true));
        A("king_islandlog", G(0.65, 1, 40, 0, 0, 0, 0, 0, "每座岛攻速 +5%、双倍 +5%。按大约 4 座岛折成期望 +40%。满 6 座会更高"));
        return m;
    }
}
