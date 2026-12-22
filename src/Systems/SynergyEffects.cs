using System;
using System.Collections.Generic;
using System.Linq;
using System.Text;
using HarmonyLib;
using KingdomRogue.Core;
using KingdomRogue.Data;
using KingdomRogue.Run;
using UnityEngine;

namespace KingdomRogue.Systems
{
    internal sealed class BondDef
    {
        public School School;
        public string Name1, Desc1, Name2, Desc2;
        /// <summary>Listed on the F6 page as 即将推出; never reaches a tier.</summary>
        public bool Placeholder;
    }

    /// <summary>
    /// v2 batch 3 (H1–H4, H6): school bonds. Points come from the held cards (<see cref="Points"/>), the passives are derived in
    /// <see cref="Apply"/> from <c>RunManager.RebuildStats</c>, so nothing but the spare purse coins is saved.
    /// Everything voyage-related that is not a plain stat lives here (not in VoyageEffects.cs) to keep merges small.
    /// </summary>
    internal static class SynergyEffects
    {
        public const string HermesCardId = "eco_hermes";
        public const int Tier1Points = 5, Tier2Points = 11;
        public static readonly int[] EconThresholds = { 8, 16, 24, 32 };
        public static readonly string[] Roman = { "", "Ⅰ", "Ⅱ", "Ⅲ", "Ⅳ" };
        public static readonly string[] PurseNames = { "", "大钱袋", "双钱袋", "三钱袋", "金库" };
        public static readonly string[] PurseDescs =
        {
            "",
            "钱袋换成赫尔墨斯钱袋（袋口更宽）",
            "增加备用钱袋，容量等于主钱袋；主钱袋装满后多出的金币进入备用钱袋，不再掉落",
            "备用钱袋容量 ×2；皇家银行利息按「主钱袋 + 备用钱袋」计算（仍受利息上限限制）",
            "备用钱袋容量 ×3；每天黎明备用钱袋里每 20 枚金币另生 1 枚",
        };

        public static readonly BondDef[] Bonds =
        {
            new() { School = School.Knight, Name1 = "携剑扈从", Desc1 = "已有的特殊兵可以编进骑士小队（北欧为狂战士）。不额外生成单位",
                    Name2 = "百战之师", Desc2 = "每队可以编入 2 名已有的特殊兵，并且留在队里。这些单位享受骑士减伤与反伤的一半" },
            new() { School = School.Hunt, Name1 = "猎获", Desc1 = "达到 5 点后，每猎杀 1 只兔子（含北欧松鸡、松鼠）全局攻速 +0.1%，每头鹿 +0.3%（本局累计，最多 +100%；有森林之王时数值和上限都 +50%）",
                    Name2 = "猎手本色", Desc2 = "猎获累计的数值同样加到全体友军的双倍伤害概率上" },
            new() { School = School.Archery, Name1 = "火箭 Ⅰ", Desc1 = "弓手每次射击 10% 概率射出火箭（原版火箭：命中后灼烧）",
                    Name2 = "火箭 Ⅱ", Desc2 = "火箭概率提高到 25%（与「火焰箭雨」概率相加）" },
            new() { School = School.Bulwark, Name1 = "塔上戒备", Desc1 = "城墙反伤 2 点。站在箭塔上的弓手攻击速度 +30%，下塔即恢复，上下塔不叠加",
                    Name2 = "黎明修缮", Desc2 = "每个黎明所有城墙回满生命，已经打掉的城墙也修复到满血" },
            new() { School = School.Siege, Name1 = "熟练工兵", Desc1 = "当前地图有的工程兵种（投石机、弩炮、长矛兵，以及忍者、狂战士、战魂）双倍伤害概率 +20%",
                    Name2 = "烈焰弹", Desc2 = "工程兵种双倍伤害概率合计 +50%；本图有投石机时，投石机命中处的敌人被点燃（3 秒，每秒 1 点灼烧，吃火油桶、焦土加成）" },
            new() { School = School.Crown, Name1 = "王旗", Desc1 = $"任一君主 {BondEffects.RoyalRange:0} 格内的战斗单位移速 +15%、双倍伤害概率 +25%",
                    Name2 = "御驾亲征", Desc2 = $"移速改为 +25%；君主 {BondEffects.RoyalHealRange:0} 格内的部队每次打出双倍伤害，25% 概率回复 1 点生命（骑士为钱袋 1 枚金币，不超过上限）" },
            new() { School = School.Voyage, Name1 = "扩编登船", Desc1 = "大船多带 1 名工匠、2 名农民",
                    Name2 = "随行小队", Desc2 = "在上一档之外，再多带 4 名弓手和 1 支骑士小队。小队可以不带弓手，也可以把跟着的弓手都带上，不受船上弓手坑数量限制" },
            new() { School = School.Treasury, Name1 = "军饷", Desc1 = $"每天黎明优先从国库扣 {BondEffects.PayCoins} 枚金币（国库不足时从君主钱袋扣，都不足则当天不生效）；付清的这一天全体战斗单位攻速 +30%",
                    Name2 = "王室卫队", Desc2 = $"城堡左右两侧各常驻 1 支骑士小队（骑士 + 随从弓手）；骑士阵亡后 {BondEffects.GuardRespawnDays} 天补齐" },
            new() { School = School.Harvest, Name1 = "铁剑", Desc1 = "农田每次产出金币时，按 0.3% × 这次挖出的金币数的概率掉落一件铁匠铺盔甲（侍从捡到晋升为骑士）",
                    Name2 = "特殊金币", Desc2 = "农田每次产出金币时，另按 0.3% × 这次挖出的金币数的概率掉落一枚金色的特殊金币，只有骑士和侍从会捡（钱袋满了也会专门走过去，夜里只捡城墙内的）；" +
                                                $"捡到的单位钱袋上限 +{HarvestBond.CapPerCoin}（不补金币）、攻击和打传送门伤害各 +{HarvestBond.AttackPerCoin}，侍从不会因此晋升，之后晋升为骑士时加成保留，被打到降级时消失" },
            new() { School = School.Random, Name1 = "偶得", Desc1 = "通过随机获得的卡，数值效果 +10%（开关类效果不变）",
                    Name2 = "奇缘", Desc2 = "通过随机获得的卡，数值效果 +25%（开关类效果不变）" },
        };

        // ───────────── points (pure functions of the picks) ─────────────

        public static int[] Points(IReadOnlyDictionary<string, int> picks)
        {
            var pts = new int[(int)School.Random + 1];
            if (picks == null)
                return pts;
            foreach (var kv in picks)
            {
                if (kv.Value <= 0)
                    continue;
                var def = UpgradeCatalog.Get(kv.Key);
                if (def == null || def.Id == HermesCardId)
                    continue;
                if (def.IsKing)
                {
                    pts[(int)def.School] += 4 * kv.Value;
                    continue;
                }
                if (def.School2.HasValue)
                {
                    pts[(int)def.School] += kv.Value;
                    if (def.School2.Value != def.School)
                        pts[(int)def.School2.Value] += kv.Value;
                    if (def.School3.HasValue && def.School3.Value != def.School && def.School3.Value != def.School2.Value)
                        pts[(int)def.School3.Value] += kv.Value;
                    continue;
                }
                pts[(int)def.School] += 2 * kv.Value;
            }
            return pts;
        }

        public static int EconOf(int[] pts) => pts[(int)School.Treasury] + pts[(int)School.Harvest] + pts[(int)School.Hunt];

        public static int EconLevel(int econPoints) => EconThresholds.Count(t => econPoints >= t);

        public static int Tier(int points) => points >= Tier2Points ? 2 : points >= Tier1Points ? 1 : 0;

        public static int PurseLevelOf(IReadOnlyDictionary<string, int> picks) =>
            Math.Min(4, EconLevel(EconOf(Points(picks))));

        public const string MajestyCardId = "crown_majesty";

        /// <summary>王冠威仪 card: one more king card allowed (used by <see cref="CardRules.KingCap"/>).</summary>
        public static int KingCapBonus(IReadOnlyDictionary<string, int> picks) =>
            picks != null && picks.TryGetValue(MajestyCardId, out var n) && n > 0 ? 1 : 0;

        /// <summary>Text for the "+1 骑士" badge on a card face and in the card list export.</summary>
        public static string PointBadge(UpgradeDef def)
        {
            if (def == null)
                return "";
            if (def.IsKing)
                return $"+4 {UpgradeCatalog.SchoolName(def.School)}";
            if (def.School2.HasValue)
                return $"+1 {UpgradeCatalog.SchoolName(def.School)} +1 {UpgradeCatalog.SchoolName(def.School2.Value)}";
            return $"+2 {UpgradeCatalog.SchoolName(def.School)}";
        }

        // ───────────── derived state ─────────────

        private static int _veteranCap = 15;
        /// <summary>Veterans kept per kind (15, 25 with the voyage bond). Read by VoyageEffects / LegacyShop.</summary>
        public static int VeteranCap => _veteranCap;

        private static readonly Dictionary<string, int> Prev = new();
        private static string _prevRunId;
        private static int _downFrom;

        public static void Reset()
        {
            Prev.Clear();
            _prevRunId = null;
            _veteranCap = 15;
            _downFrom = 0;
            _pendingRestore = false;
            _refilling = false;
            Squads.Clear();
            BuildBase.Clear();
            BurnUntil.Clear();
            BondEffects.Reset();
        }

        /// <summary>Called by <c>RunManager.RebuildStats</c> after the cards: points → tiers → passive stat values (+ announcements).</summary>
        public static void Apply(RunState run, RogueStats s)
        {
            var pts = Points(run?.Picks);
            s.SchoolPoints = pts;
            s.EconPoints = EconOf(pts);
            s.PurseLevel = Math.Min(4, EconLevel(s.EconPoints));
            if (s.PurseLevel >= 1)
                s.HermesPurse = true;

            int T(School sc) => Tier(pts[(int)sc]);
            var tiers = new int[Bonds.Length];
            for (var i = 0; i < Bonds.Length; i++)
                tiers[i] = Bonds[i].Placeholder ? 0 : T(Bonds[i].School);
            if (s.BondTiers == null || s.BondTiers.Length <= (int)School.Random)
                s.BondTiers = new int[(int)School.Random + 1];
            for (var i = 0; i < Bonds.Length; i++)
                s.BondTiers[(int)Bonds[i].School] = tiers[i];

            var voyage = T(School.Voyage);
            if (voyage >= 1)
            {
                s.BoatExtraWorkers += 1;
                s.BoatExtraFarmers += 2;
            }
            if (voyage >= 2)
            {
                s.BoatExtraArchers += 4;
                s.BoatExtraKnights += 1;
                s.SquadArchersUncapped = true;
            }

            var knight = T(School.Knight);
            s.SquadSpecials = knight;
            s.SquadShare = knight >= 2;
            if (knight > 0)
            {
                try { EnlistLivingKnights(); }
                catch (Exception ex) { RogueLog.Debug("enlist: " + ex.Message); }
            }

            var archery = T(School.Archery);
            s.FireArrowChance += archery >= 2 ? 0.25f : archery >= 1 ? 0.10f : 0f;

            var bulwark = T(School.Bulwark);
            s.MasonSong = false;
            s.WallThornBonus = bulwark >= 1 ? 2 : 0;
            s.TowerArcherHaste = bulwark >= 1;
            s.NightFortify = bulwark >= 2;

            var siege = T(School.Siege);
            s.EngineerBonus = siege >= 2 ? 0.5f : siege >= 1 ? 0.2f : 0f;
            s.FlameShot = siege >= 2;

            s.VeteranCap = 15;
            _veteranCap = s.VeteranCap;
            BondEffects.Apply(s);

            Announce(run, s, tiers);
        }

        private static string TierName(BondDef b, int tier) => tier >= 2 ? b.Name2 : b.Name1;

        private static void Announce(RunState run, RogueStats s, int[] tiers)
        {
            if (run == null)
                return;
            var cur = new Dictionary<string, int>();
            for (var i = 0; i < Bonds.Length; i++)
                cur[Bonds[i].School.ToString()] = tiers[i];
            cur["Purse"] = s.PurseLevel;

            if (_prevRunId != run.RunId)
            {
                // First build for this run (load / new run): record the state silently, no popups.
                _prevRunId = run.RunId;
                Prev.Clear();
                foreach (var kv in cur)
                    Prev[kv.Key] = kv.Value;
                RogueLog.Info("[synergy] initial " + Summary(s));
                return;
            }

            var changed = false;
            foreach (var kv in cur)
            {
                Prev.TryGetValue(kv.Key, out var before);
                if (kv.Value == before)
                    continue;
                changed = true;
                if (kv.Key == "Purse")
                {
                    if (kv.Value > before)
                    {
                        for (var l = before + 1; l <= kv.Value; l++)
                        {
                            Established(School.Treasury, $"钱袋 {Roman[l]} —— {PurseNames[l]}", $"Purse {Roman[l]} {PurseNames[l]}");
                            if (l >= 2)
                            {
                                var cap = (l - 1) * MainCap(GameAccess.MainPlayer()?.wallet);
                                RunManager.Push(l == 2 ? $"获得备用钱袋（容量 {cap}）：主钱袋装满后多出的金币会存进去" : $"备用钱袋容量提升到 {cap}",
                                    RunManager.SchoolColor(School.Treasury), 8f);
                                RogueLog.Info($"[purse] spare purse level {l}: capacity {cap}");
                            }
                        }
                    }
                    else
                    {
                        RunManager.Push($"流派羁绊失效：经济 {Roman[before]} —— {PurseNames[before]}", RunManager.SchoolColor(School.Treasury), 8f);
                        RogueLog.Info($"Synergy lost: Purse {Roman[before]} {PurseNames[before]} (level {before} -> {kv.Value})");
                        if (before >= 2)
                            _downFrom = Math.Max(_downFrom, before);
                    }
                    continue;
                }
                var bond = Bonds.First(b => b.School.ToString() == kv.Key);
                if (kv.Value > before)
                {
                    for (var t = before + 1; t <= kv.Value; t++)
                        Established(bond.School, $"{UpgradeCatalog.SchoolName(bond.School)} {Roman[t]} —— {TierName(bond, t)}",
                            $"{UpgradeCatalog.SchoolName(bond.School)} {Roman[t]} {TierName(bond, t)}");
                }
                else
                {
                    RunManager.Push($"流派羁绊失效：{UpgradeCatalog.SchoolName(bond.School)} {Roman[before]} —— {TierName(bond, before)}", RunManager.SchoolColor(bond.School), 8f);
                    RogueLog.Info($"Synergy lost: {UpgradeCatalog.SchoolName(bond.School)} {Roman[before]} {TierName(bond, before)} (tier {before} -> {kv.Value})");
                }
            }
            foreach (var kv in cur)
                Prev[kv.Key] = kv.Value;
            if (changed)
                RogueLog.Info("[synergy] " + Summary(s));
        }

        private static void Established(School school, string text, string logText)
        {
            RunManager.Push("流派羁绊：" + text, RunManager.SchoolColor(school), 8f);
            RogueLog.Info("Synergy established: " + logText);
            PlayChime();
        }

        /// <summary>One coin-pickup sound (the only UI sound we can reach without loading assets).</summary>
        private static void PlayChime()
        {
            try
            {
                var w = GameAccess.MainPlayer()?.wallet;
                var emitter = w?.currencyPickupSound?.Coins;
                emitter?.Play(w.transform.position, false);
            }
            catch (Exception ex) { RogueLog.Debug("PlayChime: " + ex.Message); }
        }

        // ───────────── patches ─────────────

        public static void Patch(Harmony harmony)
        {
            P(harmony, typeof(Player), nameof(Player.CoinFellFromBag), prefix: nameof(CoinFell_Prefix));
            // 2026-11-24 游戏内实测：补丁 IslandSaveData.SerializeObjects(Nullable<int>) 会让 il2cpp 蹦床抛 NullReferenceException
            // （Buffer.Memmove，参数是可空值类型），每次存档 1 次，原函数没执行、存档变小。改补丁参数全是 int 的 Save(campaign, land, challengeId)。
            P(harmony, typeof(IslandSaveData), nameof(IslandSaveData.Save), prefix: nameof(Serialize_Prefix), args: new[] { typeof(int), typeof(int), typeof(int) });
            P(harmony, typeof(Managers), "OnLevelLoaded", postfix: nameof(LevelLoaded_Postfix));
            P(harmony, typeof(Knight), nameof(Knight.DoCharge), postfix: nameof(DoCharge_Postfix));
            P(harmony, typeof(Knight), nameof(Knight.DisbandAdditionalFollowers), postfix: nameof(Disband_Postfix));
            P(harmony, typeof(Archer), nameof(Archer.FireArrow), prefix: nameof(FireArrow_Prefix), postfix: nameof(FireArrow_Postfix), args: new[] { typeof(int), typeof(bool) });
            P(harmony, typeof(Arrow), "OnEnable", postfix: nameof(Arrow_OnEnable_Postfix));
            BondEffects.Patch(harmony);
        }

        private static void P(Harmony harmony, Type type, string name, string prefix = null, string postfix = null, Type[] args = null)
        {
            try
            {
                var m = args == null ? AccessTools.Method(type, name) : AccessTools.Method(type, name, args);
                if (m == null)
                {
                    RogueLog.Warn($"Synergy: {type.Name}.{name} not found — the related bond effect is disabled");
                    return;
                }
                harmony.Patch(m,
                    prefix: prefix != null ? new HarmonyMethod(typeof(SynergyEffects), prefix) : null,
                    postfix: postfix != null ? new HarmonyMethod(typeof(SynergyEffects), postfix) : null);
            }
            catch (Exception ex)
            {
                RogueLog.Warn($"Synergy: patching {type.Name}.{name} failed: {ex.Message}");
            }
        }

        // ───────────── per-frame ─────────────

        private static float _next1s;

        public static void Tick()
        {
            if (!RunManager.HasRun || !GameAccess.IsPlaying)
                return;
            var now = Time.time;
            try
            {
                if (_pendingRestore)
                    RestoreSpare();
            }
            catch (Exception ex) { RogueLog.Debug("SynergyEffects.Tick: " + ex.Message); }
            try { HarvestBond.Tick(); }
            catch (Exception ex) { RogueLog.Debug("HarvestBond.Tick: " + ex.Message); }

            if (now < _next1s)
                return;
            _next1s = now + 1f;
            try { ClampSpare("tick"); }
            catch (Exception ex) { RogueLog.Debug("ClampSpare: " + ex.Message); }
            try { PurseTick(); }
            catch (Exception ex) { RogueLog.Debug("PurseTick: " + ex.Message); }
            try { DropCheck(); }
            catch (Exception ex) { RogueLog.Debug("DropCheck: " + ex.Message); }
            try { MasonTick(); }
            catch (Exception ex) { RogueLog.Debug("MasonTick: " + ex.Message); }
            try { BondEffects.Tick(); }
            catch (Exception ex) { RogueLog.Debug("BondEffects.Tick: " + ex.Message); }
        }

        // ───────────── H2: purse ─────────────

        private static readonly Dictionary<string, int> ObservedCap = new();
        private static int _overflowLogs;
        private static bool _refilling;
        private static float _nextRefill;
        private static bool _pendingRestore;

        private static string BagKey(Wallet w)
        {
            try
            {
                var n = w != null && w._currencyBag != null ? w._currencyBag.name : "";
                return n.IndexOf("Hermes", StringComparison.OrdinalIgnoreCase) >= 0 ? "Hermes" : "Bag";
            }
            catch { return "Bag"; }
        }

        /// <summary>Physical capacity of the main purse: measured at the first overflow (see <see cref="CoinFell_Prefix"/>), else the cfg estimate.</summary>
        public static int MainCap(Wallet w)
        {
            var key = BagKey(w);
            if (ObservedCap.TryGetValue(key, out var seen) && seen > 0)
                return seen;
            return Math.Max(10, key == "Hermes" ? Plugin.PurseCapHermes.Value : Plugin.PurseCapBag.Value);
        }

        public static int SpareCap(RogueStats s, Wallet w) => s.PurseLevel >= 2 ? (s.PurseLevel - 1) * MainCap(w) : 0;

        /// <summary>HUD text next to the purse, e.g. "备用 37/80" (purse level II and above).</summary>
        public static string PurseHud()
        {
            var run = RunManager.Run;
            var s = RunManager.Stats;
            if (run == null || s == null || s.PurseLevel < 2)
                return null;
            var w = GameAccess.MainPlayer()?.wallet;
            return $"钱袋 {Roman[s.PurseLevel]} · 备用 {run.SpareCoins}/{SpareCap(s, w)}";
        }

        /// <summary>Level III+: the royal bank pays interest on main + spare coins.</summary>
        public static int InterestBase(Player player)
        {
            var coins = player?.wallet?.Coins ?? 0;
            var run = RunManager.Run;
            if (run != null && RunManager.Stats.PurseLevel >= 3 && player != null && GameAccess.MainPlayer() != null && player.Pointer == GameAccess.MainPlayer().Pointer)
                coins += run.SpareCoins;
            return coins;
        }

        // The vanilla overflow ("a coin fell out of the bag"): take the coin from the wallet into the spare purse instead.
        private static bool CoinFell_Prefix(Player __instance, CurrencyType __0)
        {
            try
            {
                if (!RunManager.HasRun || __0 != CurrencyType.Coins || __instance == null)
                    return true;
                var wallet = __instance.wallet;
                if (wallet == null)
                    return true;
                var run = RunManager.Run;
                var s = RunManager.Stats;
                var idx = GameAccess.PlayerIndex(__instance);
                var isMain = idx <= 0;

                // Measure the physical capacity: the fallen coin has already been removed from the visual stack.
                var key = BagKey(wallet);
                var visual = -1;
                try { visual = wallet._currencyBag != null ? wallet._currencyBag._currencyObjects.Count + 1 : -1; } catch { }
                if (visual > 0 && !ObservedCap.ContainsKey(key + idx))
                {
                    ObservedCap[key + idx] = visual;
                    RogueLog.Info($"[purse] player={idx} purse capacity measured: bag={key} capacity={visual} (wallet coins {wallet.Coins})");
                }
                if (_overflowLogs++ < 40)
                    RogueLog.Info($"[purse] overflow #{_overflowLogs}: player={idx} coins={wallet.Coins} visual={visual} bag={key} spare={run.SpareCoins} level={s.PurseLevel} isMain={isMain}");

                if (s.PurseLevel < 2 || idx < 0)
                    return true;
                SyncSpare(run);
                var capWallet = GameAccess.MainPlayer()?.wallet ?? wallet;
                var cap = SpareCap(s, capWallet);
                if (run.SpareCoins >= cap)
                {
                    RogueLog.Info($"[purse] overflow player={idx} spare full -> vanilla");
                    return true;
                }
                wallet.RemoveCurrency(CurrencyType.Coins, 1);
                if (idx <= 0)
                    run.SpareFrom0++;
                else
                    run.SpareFrom1++;
                run.SpareCoins = run.SpareFrom0 + run.SpareFrom1;
                RunManager.MarkDirty();
                RogueLog.Info($"[purse] overflow player={idx} -> spare {run.SpareCoins}/{cap}");
                return false;
            }
            catch (Exception ex)
            {
                RogueLog.Debug("CoinFell_Prefix: " + ex.Message);
                return true;
            }
        }

        private static void SyncSpare(RunState run)
        {
            if (run.SpareFrom0 + run.SpareFrom1 == run.SpareCoins)
                return;
            if (run.SpareFrom0 == 0 && run.SpareFrom1 == 0 && run.SpareCoins > 0)
                run.SpareFrom0 = run.SpareCoins;
            else
                run.SpareCoins = run.SpareFrom0 + run.SpareFrom1;
        }

        private static void PurseTick()
        {
            var run = RunManager.Run;
            var s = RunManager.Stats;
            SyncSpare(run);
            if (s.PurseLevel < 2 || run.SpareCoins <= 0 || RunManager.IsNight)
            {
                _refilling = false;
                return;
            }
            if (Time.time < _nextRefill)
                return;
            var moved = 0;
            foreach (var player in GameAccess.ActivePlayers())
            {
                if (player?.wallet == null)
                    continue;
                var idx = GameAccess.PlayerIndex(player);
                var from = idx <= 0 ? run.SpareFrom0 : run.SpareFrom1;
                if (from <= 0)
                    continue;
                var w = player.wallet;
                var coins = w.Coins;
                var cap = MainCap(w);
                var target = Plugin.PurseRefillTarget.Value > 0 ? Plugin.PurseRefillTarget.Value : (int)(cap * 0.9f);
                var below = Plugin.PurseRefillBelow.Value > 0 ? Plugin.PurseRefillBelow.Value : cap / 2;
                if (coins >= below || coins >= target)
                    continue;
                var n = Math.Min(Math.Min(from, target - coins), 20);
                if (n <= 0)
                    continue;
                w.AddCurrency(CurrencyType.Coins, n);
                if (idx <= 0)
                    run.SpareFrom0 -= n;
                else
                    run.SpareFrom1 -= n;
                moved += n;
                RogueLog.Info($"[purse] refill player={idx} +{n}: {coins} -> {coins + n} (target {target}, below {below}, cap {cap})");
            }
            if (moved <= 0)
            {
                _refilling = false;
                return;
            }
            run.SpareCoins = run.SpareFrom0 + run.SpareFrom1;
            _refilling = true;
            RunManager.MarkDirty();
            _nextRefill = Time.time + 0.6f + moved * 0.15f;
            PlayChime();
            RogueLog.Info($"[purse] refill spare now {run.SpareCoins}");
        }

        /// <summary>After a level drop the spare purse may hold more than its new capacity: the excess falls at the monarch's feet.</summary>
        private static void DropCheck()
        {
            if (_downFrom <= 0)
                return;
            var player = GameAccess.MainPlayer();
            if (player == null)
                return;
            var run = RunManager.Run;
            var s = RunManager.Stats;
            var cap = SpareCap(s, player.wallet);
            var excess = run.SpareCoins - cap;
            var from = _downFrom;
            _downFrom = 0;
            if (excess <= 0)
            {
                RogueLog.Info($"Purse downgraded: level {from} -> {s.PurseLevel}, spare {run.SpareCoins} fits the new capacity {cap}");
                return;
            }
            run.SpareCoins = cap;
            var over = run.SpareFrom0 + run.SpareFrom1 - cap;
            var cut0 = Math.Min(run.SpareFrom0, Math.Max(0, over));
            run.SpareFrom0 -= cut0;
            over -= cut0;
            run.SpareFrom1 = Math.Max(0, run.SpareFrom1 - over);
            GameAccess.DropCoin(player.transform.position, excess, selfDropped: true);
            RunManager.MarkDirty();
            RunManager.Push($"钱袋降级：{excess} 枚备用金币掉在脚下", RunManager.SchoolColor(School.Treasury), 7f);
            RogueLog.Info($"Purse downgraded: level {from} -> {s.PurseLevel}, dropped {excess} spare coins at the king's feet (spare now {run.SpareCoins}, capacity {cap})");
        }

        // The game's single save funnel: snapshot the spare purse together with the wallet coins it saves.
        private static void Serialize_Prefix()
        {
            try
            {
                var run = RunManager.Run;
                if (run == null || run.Ended)
                    return;
                run.SpareCoinsAtSave = run.SpareCoins;
                BoardingPriority.OnGameSave();
                Promotions.WriteSave();
                RunStore.SaveRun(run);
                RogueLog.Info($"[purse] game save: spare snapshot={run.SpareCoinsAtSave} (main coins {GameAccess.Coins(GameAccess.MainPlayer())}, dawn={GameAccess.IslandDay}, night={RunManager.IsNight})");
            }
            catch (Exception ex) { RogueLog.Debug("Serialize_Prefix: " + ex.Message); }
        }

        private static void LevelLoaded_Postfix(bool __0)
        {
            BuildBase.Clear();
            BoardingPriority.OnLevelLoaded();
            Promotions.OnLevelLoaded();
            CrewWork.OnLevelLoaded();
            // Loading from a save brings the wallet back to the saved value: the spare purse must go back to the same moment.
            if (__0)
                _pendingRestore = true;
        }

        private static void RestoreSpare()
        {
            _pendingRestore = false;
            var run = RunManager.Run;
            if (run == null)
                return;
            RogueLog.Info($"[purse] loaded from game save: spare {run.SpareCoins} -> {run.SpareCoinsAtSave}");
            run.SpareCoins = run.SpareCoinsAtSave;
            SyncSpare(run);
            RunManager.MarkDirty();
            ClampSpare("load");
        }

        /// <summary>Spare coins above the current purse capacity are cut. A load can restore a snapshot taken when the bag was larger.</summary>
        private static void ClampSpare(string why)
        {
            var run = RunManager.Run;
            var s = RunManager.Stats;
            var player = GameAccess.MainPlayer();
            if (run == null || s == null || player?.wallet == null || s.PurseLevel < 2)
                return;
            SyncSpare(run);
            var cap = SpareCap(s, player.wallet);
            if (cap <= 0 || run.SpareCoins <= cap)
                return;
            var before = run.SpareCoins;
            run.SpareCoins = cap;
            if (run.SpareCoinsAtSave > cap)
                run.SpareCoinsAtSave = cap;
            var over = run.SpareFrom0 + run.SpareFrom1 - cap;
            var cut0 = Math.Min(run.SpareFrom0, Math.Max(0, over));
            run.SpareFrom0 -= cut0;
            over -= cut0;
            run.SpareFrom1 = Math.Max(0, run.SpareFrom1 - over);
            RunManager.MarkDirty();
            RogueLog.Info($"[purse] spare clamped {before} -> {cap} ({why})");
        }

        // ───────────── H1 hooks from RunManager ─────────────

        public static void OnDawn(RunState run, RogueStats s)
        {
            BondEffects.OnDawn(run, s);
            RestoreWalls();
            if (s.PurseLevel >= 4 && run.SpareCoins >= 20)
            {
                var w = GameAccess.MainPlayer()?.wallet;
                var room = Math.Max(0, SpareCap(s, w) - run.SpareCoins);
                var bonus = Math.Min(run.SpareCoins / 20, room);
                if (bonus > 0)
                {
                    run.SpareCoins += bonus;
                    RunManager.Push($"金库：备用钱袋生出 {bonus} 枚金币", RunManager.SchoolColor(School.Treasury));
                    RogueLog.Info($"[purse] vault dawn bonus +{bonus} (spare {run.SpareCoins})");
                }
            }
        }

        public static void OnNightfall()
        {
        }

        public static void DebugRestoreWalls() => RestoreWalls();

        private static void RestoreWalls()
        {
            var s = RunManager.Stats;
            if (s == null || !s.NightFortify)
                return;
            var healed = 0;
            foreach (var w in GameAccess.FindAll<Wall>(true))
            {
                var d = w != null ? w._damageable : null;
                if (d == null)
                    continue;
                var max = w.GetTotalMaxHitPoints();
                if (max <= 0)
                    continue;
                if (!d.isDead && d.hitPoints >= max)
                    continue;
                d.isDead = false;
                d.hitPoints = max;
                try { w.UpdateGraphics(); }
                catch (Exception ex) { RogueLog.Warn("dawn wall graphics: " + ex.Message); }
                healed++;
            }
            if (healed > 0)
                RunManager.Push($"黎明修缮：{healed} 座城墙回到满血", RunManager.SchoolColor(School.Bulwark));
            RogueLog.Info($"Dawn fortify: {healed} walls restored to full health");
        }

        public static void OnRedMoonStart(RunState run, RogueStats s)
        {
            if (!s.CrimsonOmen)
                return;
            RunManager.WardCharges++;
            RunManager.Push("猩红预兆：血月之夜获得 1 次王冠护符", RunManager.SchoolColor(School.Blood), 7f);
            RogueLog.Info($"Crimson omen: +1 crown ward (now {RunManager.WardCharges})");
        }

        public static void OnRedMoonSurvived(RunState run, RogueStats s, bool scheduled)
        {
            if (!scheduled || !s.BloodGift)
                return;
            run.PendingDrafts++;
            RunManager.Push("血之馈赠：额外获得 1 次抽卡", RunManager.SchoolColor(School.Blood), 8f);
            RogueLog.Info("Blood gift: +1 draft after surviving a scheduled red moon");
        }

        // ───────────── K30 voyage landing ─────────────

        public static void OnLanding(RunState run, RogueStats s, bool newLand) => BondEffects.OnLanding(run, s, newLand);

        // ───────────── H3: bulwark construction time ─────────────

        private static readonly Dictionary<IntPtr, (int baseP, int applied)> BuildBase = new();
        private static int _masonLogs;

        /// <summary>石匠号子 only. Autumn no longer rewrites construction points; it slows every worker's work time.</summary>
        private static void MasonTick()
        {
            if (!RunManager.Stats.MasonSong)
            {
                if (BuildBase.Count > 0)
                    BuildBase.Clear();
                return;
            }
            var adjusted = 0;
            foreach (var c in GameAccess.FindAll<ConstructionBuildingComponent>())
            {
                if (c == null)
                    continue;
                if (c.GetComponentInParent<Wall>() == null && c.GetComponentInParent<Tower>() == null)
                    continue;
                var key = c.Pointer;
                var cur = c._buildPoints;
                if (!BuildBase.TryGetValue(key, out var e) || cur != e.applied)
                    e = (cur, cur);
                var want = Math.Max(1, (int)Math.Round(e.baseP * 0.7));
                if (cur != want)
                {
                    c._buildPoints = want;
                    adjusted++;
                    if (_masonLogs++ < 30)
                        RogueLog.Info($"[build] {c.name} points {cur} -> {want} (base {e.baseP}, mason=True)");
                }
                BuildBase[key] = (e.baseP, want);
            }
            if (BuildBase.Count > 300)
                BuildBase.Clear();
            if (adjusted > 0)
                RogueLog.Debug($"Mason song adjusted {adjusted} construction components");
        }

        // ───────────── H3: siege flame ─────────────

        private static readonly Dictionary<IntPtr, float> BurnUntil = new();
        private const float FlameRadius = 2.5f;

        /// <summary>烈焰弹: a catapult boulder hit sets the enemies around the impact on fire (vanilla delayed fire damage: 3 ticks x 1).</summary>
        public static void CatapultFlame(GameObject victim, GameObject damager)
        {
            if (victim == null)
                return;
            var now = Time.time;
            if (BurnUntil.Count > 300)
                BurnUntil.Clear();
            var x = victim.transform.position.x;
            var burned = 0;
            void Ignite(GameObject go)
            {
                var d = go != null ? go.GetComponent<Damageable>() : null;
                if (d == null || d.isDead || !d.IsDamagedBy(DamageSource.Fire))
                    return;
                if (BurnUntil.TryGetValue(d.Pointer, out var until) && until > now)
                    return;
                BurnUntil[d.Pointer] = now + 3f;
                d.ApplyDelayedDamage(1f, 1f, 1, 3, damager != null ? damager : go, DamageSource.Fire, true);
                burned++;
            }
            Ignite(victim);
            foreach (var e in GameAccess.FindAll<Enemy>())
                if (e != null && Mathf.Abs(e.transform.position.x - x) <= FlameRadius)
                    Ignite(e.gameObject);
            if (burned > 0 && Plugin.LogDamage.Value)
                RogueLog.Info($"[dmg] catapult flame at x={x:0.#}: {burned} enemies ignited (3s)");
        }

        // ───────────── H6: fire arrows ─────────────
        // 换 Archer.ActiveArrowAttack 会让 ArrowAttack.FireArrowInternal 抛 NullReferenceException（火箭预制体没有预热），所以攻击资产不动：
        // 弓手照常射出普通箭，这支箭在 Arrow.OnEnable 里被改成火箭——像北欧油火弓塔 (OilFireArcherTower._fireArrow) 那样用一支
        // isFireArrow 的箭：打开 isFireArrow、拷贝火箭预制体的灼烧参数、精灵和拖尾，命中与灼烧交给原版 Arrow.TryDamage。
        // 箭来自对象池，下一次不是火箭的出场时还原。拿不到火箭预制体、或 OnEnable 不在射击调用内同步发生时，退回命中时 IgniteTarget。

        /// <summary>Hit-time fire arrow: ignite a single target (vanilla delayed fire damage, 3 ticks x 1, not stacking while burning).</summary>
        public static void IgniteTarget(GameObject victim, GameObject damager)
        {
            try
            {
                var d = victim != null ? victim.GetComponent<Damageable>() : null;
                if (d == null || d.isDead || !d.IsDamagedBy(DamageSource.Fire))
                {
                    if (Plugin.LogDamage.Value && _igniteSkipLogs++ < 15)
                        RogueLog.Info($"[dmg] fire arrow skipped: {(victim != null ? victim.name : "null")} damageable={(d != null)} dead={(d != null && d.isDead)} fireOk={(d != null && d.IsDamagedBy(DamageSource.Fire))}");
                    return;
                }
                var now = Time.time;
                if (BurnUntil.Count > 300)
                    BurnUntil.Clear();
                if (BurnUntil.TryGetValue(d.Pointer, out var until) && until > now)
                    return;
                BurnUntil[d.Pointer] = now + 3f;
                _fireShots++;
                d.ApplyDelayedDamage(1f, 1f, 1, 3, damager != null ? damager : victim, DamageSource.Fire, true);
                if (Plugin.LogDamage.Value)
                    RogueLog.Info($"[dmg] fire arrow -> {victim.name}");
            }
            catch (Exception ex) { RogueLog.Debug("IgniteTarget: " + ex.Message); }
        }

        private static int _igniteSkipLogs;
        private static int _shots, _fireShots, _batchShots, _batchFire;
        public static int FireShotsTotal => _fireShots;
        public static int ShotsTotal => _shots;

        private sealed class ArrowLook
        {
            public bool IsFire;
            public int PerTick, Ticks, HitDamage;
            public float DelayTime, DelayOffset;
            public DamageSource Source;
            public Sprite Sprite;
            public Material TrailMaterial;
            public Gradient TrailColors;
        }

        /// <summary>Pooled arrows we turned into fire arrows, with their own look to restore on the next normal shot.</summary>
        private static readonly Dictionary<IntPtr, ArrowLook> Converted = new();
        private static Arrow _armedFire;          // fire prefab to copy onto the arrow spawned by the current Archer.FireArrow call
        private static Arrow _globalFirePrefab;   // any loaded isFireArrow prefab (Norse oil-fire tower / other maps' fire arrows)
        private static float _nextPrefabSearch;
        private static int _syncMisses, _syncHits;
        /// <summary>OnEnable did not run inside Archer.FireArrow three times in a row before ever working: use the hit-time fallback.</summary>
        private static bool ConversionBroken => _syncHits == 0 && _syncMisses >= 3;

        private static int _fireErrs, _armLogs;
        private static void FireErr(string where, Exception ex)
        {
            if (_fireErrs++ < 5)
                RogueLog.Warn($"[fire] {where} failed: {ex}");
        }

        private static Arrow FirePrefabFor(Archer archer)
        {
            try
            {
                var own = archer != null ? archer._fireArrowAttack : null;
                var prefab = own != null ? own._arrowPrefab : null;
                if (prefab != null && prefab.isFireArrow)
                    return prefab;
                if (_globalFirePrefab == null && Time.realtimeSinceStartup >= _nextPrefabSearch)
                {
                    _nextPrefabSearch = Time.realtimeSinceStartup + 30f;
                    foreach (var a in Resources.FindObjectsOfTypeAll<Arrow>())
                    {
                        if (a == null || !a.isFireArrow || a.gameObject.scene.IsValid())
                            continue;
                        _globalFirePrefab = a;
                        if (a.name.IndexOf("Fire", StringComparison.OrdinalIgnoreCase) >= 0)
                            break;
                    }
                    RogueLog.Info($"[fire] fire arrow prefab for {(archer != null ? archer.name : "?")}: {(_globalFirePrefab != null ? _globalFirePrefab.name : "none")} (own fire attack {(own != null ? "has no fire prefab" : "missing")})");
                }
                return _globalFirePrefab;
            }
            catch (Exception ex)
            {
                FireErr("FirePrefabFor", ex);
                return null;
            }
        }

        private static ArrowLook Capture(Arrow a)
        {
            var look = new ArrowLook
            {
                IsFire = a.isFireArrow, PerTick = a.damagePerTick, Ticks = a.damageTicks, HitDamage = a.hitDamage,
                DelayTime = a.damageDelayTime, DelayOffset = a.damageDelayOffset, Source = a._damageSource,
            };
            var sr = a._spriteRenderer;
            if (sr != null)
                look.Sprite = sr.sprite;
            try
            {
                // TrailRenderer.colorGradient 在 IL2CPP 下会抛 MissingMethodException (BindingsMarshaller.ConvertToManaged)，只拷材质。
                var tr = a._trail;
                if (tr != null)
                    look.TrailMaterial = tr.sharedMaterial;
            }
            catch (Exception ex) { FireErr("Capture.trail", ex); }
            return look;
        }

        private static void ApplyLook(Arrow a, ArrowLook look)
        {
            a.isFireArrow = look.IsFire;
            a.damagePerTick = look.PerTick;
            a.damageTicks = look.Ticks;
            a.hitDamage = look.HitDamage;
            a.damageDelayTime = look.DelayTime;
            a.damageDelayOffset = look.DelayOffset;
            a._damageSource = look.Source;
            var sr = a._spriteRenderer;
            if (sr != null && look.Sprite != null)
                sr.sprite = look.Sprite;
            try
            {
                var tr = a._trail;
                if (tr != null && look.TrailMaterial != null)
                    tr.sharedMaterial = look.TrailMaterial;
            }
            catch (Exception ex) { FireErr("ApplyLook.trail", ex); }
        }

        private static void Arrow_OnEnable_Postfix(Arrow __instance)
        {
            try
            {
                if (__instance == null)
                    return;
                var key = __instance.Pointer;
                if (_armedFire != null)
                {
                    var prefab = _armedFire;
                    _armedFire = null;
                    _syncHits++;
                    if (!Converted.ContainsKey(key))
                        Converted[key] = Capture(__instance);
                    var fire = Capture(prefab);
                    fire.HitDamage = Converted[key].HitDamage;   // the direct hit stays the archer's own (other cards scale it); the fire adds the burn
                    ApplyLook(__instance, fire);
                    _fireShots++;
                    _batchFire++;
                    if (Plugin.LogDamage.Value)
                        RogueLog.Info($"[dmg] fire arrow launched (copied from {prefab.name}: burn {fire.Ticks}x{fire.PerTick}, every {fire.DelayTime:0.#}s)");
                    return;
                }
                if (Converted.TryGetValue(key, out var own))
                {
                    ApplyLook(__instance, own);
                    Converted.Remove(key);
                }
                if (Converted.Count > 200)
                    Converted.Clear();
            }
            catch (Exception ex) { FireErr("Arrow_OnEnable", ex); }
        }

        private static void FireArrow_Prefix(Archer __instance)
        {
            _armedFire = null;
            try
            {
                if (!RunManager.HasRun || __instance == null)
                    return;
                var chance = Mathf.Clamp01(RunManager.Stats.FireArrowChance);
                if (chance <= 0f)
                    return;
                _shots++;
                _batchShots++;
                if (!ConversionBroken && UnityEngine.Random.value < chance)
                {
                    _armedFire = FirePrefabFor(__instance);
                    if (Plugin.LogDamage.Value && _armLogs++ < 6)
                        RogueLog.Info($"[fire] armed={(_armedFire != null ? _armedFire.name : "null")} broken={ConversionBroken} syncHits={_syncHits} misses={_syncMisses}");
                }
                if (_batchShots >= 100)
                {
                    if (Plugin.LogDamage.Value)
                        RogueLog.Info($"[fire] last {_batchShots} arrows: {_batchFire} fire arrows (chance {chance:P0}); total {_fireShots}/{_shots}");
                    _batchShots = _batchFire = 0;
                }
            }
            catch (Exception ex)
            {
                FireErr("FireArrow_Prefix", ex);
            }
        }

        private static void FireArrow_Postfix()
        {
            if (_armedFire == null)
                return;
            _armedFire = null;
            _syncMisses++;
            if (ConversionBroken)
                RogueLog.Warn("[fire] arrows are not enabled inside Archer.FireArrow; fire arrows fall back to hit-time ignition");
        }

        /// <summary>
        /// True when a hit by this arrow should roll the hit-time fallback (+1 fire damage, ignite): an archer's arrow that is not
        /// already a fire arrow, while launch-time conversion is unavailable (broken, or no fire-arrow prefab is loaded).
        /// </summary>
        public static bool UseHitFallback(GameObject damager)
        {
            try
            {
                var arrow = damager != null ? damager.GetComponent<Arrow>() : null;
                if (arrow == null || arrow.isFireArrow)
                    return false;
                var shooter = arrow.archer;
                var archer = shooter != null ? shooter.GetComponent<Archer>() : null;
                if (archer == null)
                    return false;
                return ConversionBroken || FirePrefabFor(archer) == null;
            }
            catch { return false; }
        }

        // ───────────── H4: knight squad specials ─────────────

        private sealed class Squad
        {
            public int Id;
            public readonly List<GameObject> Specials = new();
            public int BaseMaxArchers = -1;
        }

        private static readonly Dictionary<IntPtr, Squad> Squads = new();
        private static int _squadCounter;

        private static Squad SquadOf(Knight k)
        {
            if (!Squads.TryGetValue(k.Pointer, out var sq))
            {
                sq = new Squad { Id = ++_squadCounter };
                Squads[k.Pointer] = sq;
            }
            return sq;
        }

        private static bool IsAlive(GameObject go)
        {
            if (go == null)
                return false;
            var d = go.GetComponent<Damageable>();
            return d == null || !d.isDead;
        }

        private static void DoCharge_Postfix(Knight __instance)
        {
            try
            {
                if (!RunManager.HasRun || __instance == null)
                    return;
                var want = RunManager.Stats.SquadSpecials;
                if (want > 0)
                    TopUpSquad(__instance, want, "charge");
            }
            catch (Exception ex) { RogueLog.Warn("DoCharge_Postfix: " + ex.Message); }
        }

        private static void Disband_Postfix(Knight __instance)
        {
            try
            {
                if (__instance == null || !Squads.TryGetValue(__instance.Pointer, out var sq))
                    return;
                sq.Specials.RemoveAll(g => !IsAlive(g));
                foreach (var g in sq.Specials)
                    Recruit(__instance, g);
                if (sq.Specials.Count > 0)
                    RogueLog.Info($"[synergy] squad kept {sq.Specials.Count} special(s) after disband (knight #{sq.Id})");
            }
            catch (Exception ex) { RogueLog.Debug("Disband_Postfix: " + ex.Message); }
        }

        /// <summary>
        /// Makes sure the knight's squad has its extra units alive and following: <paramref name="tier"/> berserkers (Norse) or
        /// 2 x <paramref name="tier"/> archers (every map whose special unit cannot join a squad: no special unit, or the Shogun ninja).
        /// </summary>
        private static void EnlistLivingKnights()
        {
            if (!RunManager.HasRun || RunManager.Stats.SquadSpecials <= 0)
                return;
            var knights = GameAccess.FindAll<Knight>();
            if (knights == null)
                return;
            foreach (var knight in knights)
                if (knight != null)
                    TopUpSquad(knight, RunManager.Stats.SquadSpecials, "live");
        }

        private static void TopUpSquad(Knight knight, int tier, string why)
        {
            var sq = SquadOf(knight);
            sq.Specials.RemoveAll(g => !IsAlive(g));
            var berserker = MapUnits.SquadSpecialJoins(MapUnits.Biome);
            var want = tier * (berserker ? 1 : 2);
            foreach (var g in sq.Specials.ToList())
                Recruit(knight, g);
            if (sq.BaseMaxArchers < 0)
                sq.BaseMaxArchers = knight._maxArchers;
            // The extra archers must not take the places vanilla archers would fill.
            knight._maxArchers = berserker ? sq.BaseMaxArchers : sq.BaseMaxArchers + want;
            var need = want - sq.Specials.Count;
            if (need <= 0 || !berserker)
            {
                if (need > 0)
                    RogueLog.Info($"[synergy] squad enlist skipped ({why}): this map has no berserker to enlist, not spawning");
                return;
            }
            var seen = 0;
            foreach (var b in GameAccess.FindAll<Berserker>())
            {
                if (need <= 0 || b == null)
                    break;
                seen++;
                if (!IsAlive(b.gameObject))
                {
                    RogueLog.Info($"[synergy] squad skip dead berserker {b.name} ({why})");
                    continue;
                }
                if (sq.Specials.Contains(b.gameObject))
                    continue;
                var taken = false;
                foreach (var other in Squads.Values)
                    if (other.Specials.Contains(b.gameObject))
                        taken = true;
                if (taken)
                {
                    RogueLog.Info($"[synergy] squad skip taken berserker {b.name} ({why})");
                    continue;
                }
                var dist = Mathf.Abs(b.transform.position.x - knight.transform.position.x);
                if (!Recruit(knight, b.gameObject))
                {
                    RogueLog.Info($"[synergy] squad recruit failed berserker {b.name} dist={dist:0.0} side={SafeSide(b)} knightSide={SafeSide(knight)} ({why})");
                    continue;
                }
                sq.Specials.Add(b.gameObject);
                need--;
                RogueLog.Info($"[synergy] squad enlisted berserker {b.name} for knight #{sq.Id} dist={dist:0.0} ({sq.Specials.Count}/{want}) ({why})");
            }
            if (need > 0)
                RogueLog.Info($"[synergy] squad still needs {need} berserker(s) after scanning {seen} ({why})");
        }

        private static void OnSpecialSpawned(Knight knight, Character ch, bool berserker, int want, string why)
        {
            if (knight == null || ch == null)
                return;
            var go = ch.gameObject;
            var sq = SquadOf(knight);
            if (!Recruit(knight, go))
            {
                RogueLog.Warn($"Squad extra could not join the squad ({(berserker ? "Berserker" : "Archer")} component missing?)");
                return;
            }
            EliteUnits.TagSquadSpecial(go, berserker ? EliteKind.SquadBerserker : EliteKind.SquadArcher);
            sq.Specials.Add(go);
            RogueLog.Info($"Squad extra spawned: {(berserker ? "Berserker" : "archer")} (squad of knight #{sq.Id}, {sq.Specials.Count}/{want})");
            if (sq.Specials.Count >= want)
                RunManager.Push(berserker ? $"携剑扈从：骑士小队多了 {want} 名狂战士" : $"携剑扈从：骑士小队多了 {want} 名弓手", RunManager.SchoolColor(School.Knight), 5f);
        }

        private static string SafeSide(Component c)
        {
            try
            {
                if (c is Berserker b)
                    return b.side.ToString();
                if (c is Knight k)
                    return k.side.ToString();
            }
            catch { }
            return "?";
        }

        private static bool Recruit(Knight knight, GameObject go)
        {
            if (knight == null || go == null)
                return false;
            var b = go.GetComponent<Berserker>();
            if (b != null)
            {
                var ok = false;
                try { ok = b.TryRecruit(knight); }
                catch (Exception ex)
                {
                    RogueLog.Warn("[synergy] TryRecruit failed: " + ex.Message);
                    return false;
                }
                if (!ok)
                    RogueLog.Info($"[synergy] TryRecruit returned false for {go.name}");
                return ok;
            }
            var a = go.GetComponent<Archer>();
            if (a == null)
                return false;
            if (!a.HasKnight() || a._knight == null || a._knight.Pointer != knight.Pointer)
                a.SetKnight(knight);
            return true;
        }

        /// <summary>
        /// Ctrl+Shift+F4. If the scene has no berserker, place one existing prefab next to the nearest knight and leave it unassigned.
        /// Then call that knight's real <c>DoCharge</c> so the charge postfix runs. Does not enlist or destroy on its own.
        /// </summary>
        public static void DebugChargeExisting()
        {
            if (!RunManager.HasRun)
                return;
            var before = CountSceneBerserkers();
            Knight knight = null;
            var best = float.MaxValue;
            var player = GameAccess.MainPlayer();
            foreach (var k in GameAccess.FindAll<Knight>())
            {
                if (k == null || !k.gameObject.scene.IsValid())
                    continue;
                var d = player != null ? Mathf.Abs(k.transform.position.x - player.transform.position.x) : 0f;
                if (d < best)
                {
                    best = d;
                    knight = k;
                }
            }
            if (before == 0 && knight != null)
            {
                var x = knight.transform.position.x + 3f;
                var y = knight.transform.position.y;
                foreach (var prefab in Resources.FindObjectsOfTypeAll<Berserker>())
                {
                    if (prefab == null || prefab.gameObject.scene.IsValid())
                        continue;
                    UnityEngine.Object.Instantiate(prefab.gameObject, new Vector3(x, y, 0f), Quaternion.identity);
                    RogueLog.Info("[synergy] charge test placed existing " + prefab.name);
                    break;
                }
            }
            var placed = CountSceneBerserkers();
            if (knight == null)
            {
                RogueLog.Info($"[synergy] charge test no knight map={MapUnits.BiomeName(MapUnits.Biome)} berserkers={placed}");
                return;
            }
            var candidates = new List<string>();
            foreach (var b in GameAccess.FindAll<Berserker>())
            {
                if (b == null || !b.gameObject.scene.IsValid())
                    continue;
                var dist = Mathf.Abs(b.transform.position.x - knight.transform.position.x);
                candidates.Add($"{b.name}@{b.transform.position.x:0} dist={dist:0.0}");
            }
            RogueLog.Info($"[synergy] charge test knight={knight.name} x={knight.transform.position.x:0.0} candidates={candidates.Count} [{string.Join("; ", candidates)}] map={MapUnits.BiomeName(MapUnits.Biome)} before={before} placed={placed} squadSpecials={RunManager.Stats.SquadSpecials}");
            try { knight.DoCharge(); }
            catch (Exception ex) { RogueLog.Warn("[synergy] DoCharge failed: " + ex.Message); }
            RogueLog.Info($"[synergy] charge test after DoCharge berserkers={CountSceneBerserkers()} (scene before place={before})");
        }

        /// <summary>北欧：先数场上的狂战士，再放进一只已有的，只走编入，不另生成。测完把这只删掉。</summary>
        public static void DebugEnlistExisting()
        {
            if (!RunManager.HasRun)
                return;
            var before = CountSceneBerserkers();
            Berserker spawned = null;
            var player = GameAccess.MainPlayer();
            var x = (player != null ? player.transform.position.x : 0f) + 8f;
            foreach (var prefab in Resources.FindObjectsOfTypeAll<Berserker>())
            {
                if (prefab == null || prefab.gameObject.scene.IsValid())
                    continue;
                var go = UnityEngine.Object.Instantiate(prefab.gameObject, new Vector3(x, player != null ? player.transform.position.y : 0f, 0f), Quaternion.identity);
                spawned = go.GetComponent<Berserker>();
                RogueLog.Info("[synergy] dlc placed existing " + prefab.name);
                break;
            }
            var placed = CountSceneBerserkers();
            Knight knight = null;
            var best = float.MaxValue;
            foreach (var k in GameAccess.FindAll<Knight>())
            {
                if (k == null || !k.gameObject.scene.IsValid())
                    continue;
                var d = player != null ? Mathf.Abs(k.transform.position.x - player.transform.position.x) : 0f;
                if (d < best)
                {
                    best = d;
                    knight = k;
                }
            }
            Knight placedKnight = null;
            if (knight == null)
            {
                foreach (var prefab in Resources.FindObjectsOfTypeAll<Knight>())
                {
                    if (prefab == null || prefab.gameObject.scene.IsValid())
                        continue;
                    var go = UnityEngine.Object.Instantiate(prefab.gameObject, new Vector3(x + 3f, player != null ? player.transform.position.y : 0f, 0f), Quaternion.identity);
                    placedKnight = go.GetComponent<Knight>();
                    knight = placedKnight;
                    RogueLog.Info("[synergy] dlc placed knight " + prefab.name);
                    break;
                }
            }
            if (knight != null)
                TopUpSquad(knight, 1, "dlc");
            var after = CountSceneBerserkers();
            RogueLog.Info($"[synergy] dlc enlist before={before} placed={placed} after={after} knight={(knight != null)} map={MapUnits.BiomeName(MapUnits.Biome)}");
            if (spawned != null)
                UnityEngine.Object.Destroy(spawned.gameObject);
            if (placedKnight != null)
                UnityEngine.Object.Destroy(placedKnight.gameObject);
        }

        private static int CountSceneBerserkers()
        {
            var n = 0;
            foreach (var b in GameAccess.FindAll<Berserker>())
                if (b != null && b.gameObject.scene.IsValid())
                    n++;
            return n;
        }

        /// <summary>Debug (Alt+F10): give the nearest knight its squad specials right now (no real charge needed).</summary>
        public static void DebugSquad()
        {
            if (!RunManager.HasRun)
                return;
            var player = GameAccess.MainPlayer();
            Knight best = null;
            var bestD = float.MaxValue;
            foreach (var k in GameAccess.FindAll<Knight>())
            {
                if (k == null)
                    continue;
                var d = player != null ? Mathf.Abs(k.transform.position.x - player.transform.position.x) : 0f;
                if (d < bestD)
                {
                    best = k;
                    bestD = d;
                }
            }
            if (best == null)
            {
                RunManager.Push("调试：没有骑士", Color.cyan);
                return;
            }
            var want = Math.Max(1, RunManager.Stats.SquadSpecials);
            TopUpSquad(best, want, "debug");
            var attached = 0;
            foreach (var archer in GameAccess.FindAll<Archer>())
            {
                if (archer == null || attached >= 4)
                    continue;
                var following = false;
                try { following = archer.HasKnight() && archer._knight != null; }
                catch { following = true; }
                if (following)
                    continue;
                archer.SetKnight(best);
                attached++;
            }
            RogueLog.Info($"[elite] debug attached {attached} archers to {best.name} x={best.transform.position.x:0}");
            RunManager.Push($"调试：给最近的骑士补齐 {want} 名小队特殊单位，并带上 {attached} 名弓手", Color.cyan);
        }

        public static void DebugAddSpare(int n)
        {
            var run = RunManager.Run;
            if (run == null)
                return;
            run.SpareCoins += n;
            RunManager.MarkDirty();
            RunManager.Push($"调试：备用钱袋 +{n}（现 {run.SpareCoins}；钱袋等级 {RunManager.Stats.PurseLevel}）", Color.cyan);
            RogueLog.Info($"Debug: spare coins +{n} -> {run.SpareCoins}");
        }

        // ───────────── diagnostics / UI text ─────────────

        public static string Summary(RogueStats s)
        {
            var parts = Bonds.Select(b =>
            {
                var p = s.SchoolPoints[(int)b.School];
                return $"{UpgradeCatalog.SchoolName(b.School)}={p}(Ⅰ{(Tier(p) >= 1 ? "✔" : "·")}Ⅱ{(Tier(p) >= 2 ? "✔" : "·")})";
            });
            return $"points: {string.Join(" ", parts)} 国库={s.SchoolPoints[(int)School.Treasury]} 丰收={s.SchoolPoints[(int)School.Harvest]} econ={s.EconPoints} purseLevel={s.PurseLevel}";
        }

        public static void Dump()
        {
            var run = RunManager.Run;
            var s = RunManager.Stats;
            if (run == null || s == null)
                return;
            var w = GameAccess.MainPlayer()?.wallet;
            var bagKey = BagKey(w);
            var observed = string.Join(",", ObservedCap.Select(kv => $"{kv.Key}={kv.Value}"));
            RogueLog.Info($"[synergy] {Summary(s)}");
            RogueLog.Info($"[synergy] EconPoints={s.EconPoints} PurseLevel={s.PurseLevel} (economy level {EconLevel(s.EconPoints)}) " +
                          $"SpareCoins={run.SpareCoins}/{(w != null ? SpareCap(s, w) : 0)} SpareCoinsAtSave={run.SpareCoinsAtSave} mainCoins={(w != null ? w.Coins : -1)} bag={bagKey} " +
                          $"mainCap={(w != null ? MainCap(w) : -1)} observedCap=[{observed}] refilling={_refilling}");
            RogueLog.Info($"[synergy] squadSpecials={s.SquadSpecials} squadShare={s.SquadShare} deerPerDawn={s.DeerPerDawn} deerCoinBonus={s.DeerCoinBonus} " +
                          $"fireArrowChance={s.FireArrowChance:P0} (fire shots {_fireShots}/{_shots}) masonSong={s.MasonSong} nightFortify={s.NightFortify} " +
                          $"engineerBonus={s.EngineerBonus:P0} flameShot={s.FlameShot} rerollsPerIsland={s.RerollsPerIsland} crownKingCapBonus={s.CrownKingCapBonus} kingCap={CardRules.KingCap} " +
                          $"crimsonOmen={s.CrimsonOmen} bloodGift={s.BloodGift} veteranCap={s.VeteranCap} " +
                          $"squads={string.Join(",", Squads.Values.Select(q => $"#{q.Id}:{q.Specials.Count(IsAlive)}"))}");
            RogueLog.Info("[bond] " + BondEffects.Describe(run));
        }

        /// <summary>The F6 "流派羁绊" page (rich-text lines).</summary>
        public static string PageText(RunState run, RogueStats s)
        {
            var sb = new StringBuilder();
            sb.AppendLine("<b><color=#FFD54F>流派羁绊</color></b>　<color=#9E9E9E>（Tab 下一页「负面效果」，Shift+Tab 上一页）</color>");
            sb.AppendLine(DamageHooks.ExpectationText());
            sb.AppendLine("<color=#9E9E9E>计点：单流派每层 2 点；融合卡两个流派各 1 点；王卡 4 点。点数随持有的卡实时变化。钱袋等级只看国库、丰收、狩猎的经济点数。</color>");
            sb.AppendLine();
            var pts = s.SchoolPoints;

            // Economy: one shared line.
            var treasury = pts[(int)School.Treasury];
            var harvest = pts[(int)School.Harvest];
            var hunt = pts[(int)School.Hunt];
            var econLevel = EconLevel(s.EconPoints);
            var nextEcon = EconThresholds.FirstOrDefault(t => s.EconPoints < t);
            sb.AppendLine($"<color=#{ColorHex(School.Treasury)}><b>钱袋（国库 {treasury} + 丰收 {harvest} + 狩猎 {hunt} = {s.EconPoints} 点）</b></color>　" +
                          (s.PurseLevel > 0
                              ? $"<b>钱袋 {Roman[s.PurseLevel]} {PurseNames[s.PurseLevel]}</b>（经济点数 {(econLevel > 0 ? Roman[econLevel] : "0")}）"
                              : "钱袋：原版") +
                          (nextEcon > 0 ? $"　下一档 {nextEcon} 点" : "　经济点数已满级"));
            for (var l = 1; l <= 4; l++)
            {
                var on = s.PurseLevel >= l;
                var line = $"   {(on ? "✔" : "·")} {Roman[l]} {PurseNames[l]}（{EconThresholds[l - 1]} 点）：{PurseDescs[l]}";
                sb.AppendLine(on ? line : $"<color=#757575>{line}</color>");
            }
            if (s.PurseLevel >= 2)
            {
                var w = GameAccess.MainPlayer()?.wallet;
                sb.AppendLine($"   <color=#BDBDBD>备用钱袋 {run.SpareCoins}/{(w != null ? SpareCap(s, w) : 0)}　主钱袋容量约 {(w != null ? MainCap(w) : 0)}（{(ObservedCap.Count > 0 ? "已实测" : "估计，待实测")}）</color>");
            }
            sb.AppendLine();

            foreach (var b in Bonds)
            {
                var p = pts[(int)b.School];
                if (b.Placeholder)
                {
                    sb.AppendLine($"<color=#{ColorHex(b.School)}><b>{UpgradeCatalog.SchoolName(b.School)} {p} 点</b></color>　<color=#757575>羁绊即将推出（点数仍计入钱袋）</color>");
                    continue;
                }
                var tier = Tier(p);
                var next = tier >= 2 ? "已满级" : $"下一档 {(tier == 0 ? Tier1Points : Tier2Points)} 点（{(tier == 0 ? b.Name1 : b.Name2)}）";
                sb.AppendLine($"<color=#{ColorHex(b.School)}><b>{UpgradeCatalog.SchoolName(b.School)} {p} 点</b></color>　{next}");
                var l1 = $"   {(tier >= 1 ? "✔" : "·")} Ⅰ {b.Name1}（{Tier1Points} 点）：{b.Desc1}";
                var l2 = $"   {(tier >= 2 ? "✔" : "·")} Ⅱ {b.Name2}（{Tier2Points} 点）：{b.Desc2}";
                sb.AppendLine(tier >= 1 ? l1 : $"<color=#757575>{l1}</color>");
                sb.AppendLine(tier >= 2 ? l2 : $"<color=#757575>{l2}</color>");
                var live = BondEffects.LiveText(b.School, run, tier);
                if (!string.IsNullOrEmpty(live))
                    sb.AppendLine($"   <color=#BDBDBD>{live}</color>");
            }
            return sb.ToString();
        }

        private static string ColorHex(School sc)
        {
            var c = RunManager.SchoolColor(sc);
            return ((int)(c.r * 255)).ToString("X2") + ((int)(c.g * 255)).ToString("X2") + ((int)(c.b * 255)).ToString("X2");
        }
    }
}
