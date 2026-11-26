using System;
using System.Collections.Generic;
using System.Linq;
using KingdomRogue.Systems;
using UnityEngine;

namespace KingdomRogue.Data
{
    internal enum School { Treasury, Harvest, Hunt, Archery, Bulwark, Knight, Siege, Crown, Blood, Voyage }

    internal enum Tier { Basic, Advanced, Fusion, King, KingAdvanced, Contract, Curse }

    internal enum Rarity { Common, Rare, Epic }

    internal sealed class UpgradeDef
    {
        public string Id;
        public School School;
        /// <summary>Second school of a fusion card.</summary>
        public School? School2;
        public Tier Tier;
        public Rarity Rarity;
        public int MaxStacks = 1;
        public string Name;
        /// <summary>Description for the given stack count (the count the player would have after picking).</summary>
        public Func<int, string> Desc;
        public Action<RogueStats, int> Apply;
        /// <summary>One-shot effect run at pick time with the new stack count.</summary>
        public Action<int> OnAcquire;
        /// <summary>Specific card that must be owned first, on top of the tier rules.</summary>
        public string Requires;
        public string Tag;
        /// <summary>Units this card acts on (any of them is enough). The card is kept out of the pool on maps with none of them (see <see cref="MapUnits"/>).</summary>
        public UnitKind RequiresUnits = UnitKind.None;
        /// <summary>For the card list export: maps (static table) on which the card can appear; empty = every map.</summary>
        public string MapNote => RequiresUnits == UnitKind.None ? "" : MapUnits.Describe(RequiresUnits);

        /// <summary>School-point badge for the card face ("+1 骑士", fusions list both schools, kings give 2).</summary>
        public string PointText => SynergyEffects.PointBadge(this);

        public bool IsRepeatable => MaxStacks >= 99;
        public bool IsKing => Tier == Tier.King || Tier == Tier.KingAdvanced;
        public bool IsContract => Tier == Tier.Contract;
        /// <summary>诅咒卡 (王冠 10 级起): forced on landing, never drafted, not counted as a school card.</summary>
        public bool IsCurse => Tier == Tier.Curse;
        public bool HasSchool(School s) => School == s || School2 == s;
    }

    internal static class UpgradeCatalog
    {
        public static readonly List<UpgradeDef> All = new();
        private static readonly Dictionary<string, UpgradeDef> ById = new();

        public const int MaxKingCards = 2;

        public static UpgradeDef Get(string id) => id != null && ById.TryGetValue(id, out var d) ? d : null;

        private static void Add(UpgradeDef def)
        {
            All.Add(def);
            ById[def.Id] = def;
        }

        static UpgradeCatalog()
        {
            AddTreasury();
            AddHarvest();
            AddHunt();
            AddArchery();
            AddBulwark();
            AddKnight();
            AddSiege();
            AddCrown();
            AddBlood();
            AddVoyage();
            AddFusions();
            AddKings();
            AddContracts();
            AddCurses();
            AddMapRules();
        }

        /// <summary>I3: tags the engineering cards with the units they act on and makes their text list only the units present on the map.</summary>
        private static void AddMapRules()
        {
            const UnitKind bp = UnitKind.Ballista | UnitKind.Pikeman;
            MapCard("siege_catapult", UnitKind.Catapult, n => $"{MapUnits.NamesOf(UnitKind.Catapult)} {50 * n}% 概率造成双倍伤害");
            MapCard("war_siege", bp, n => $"{MapUnits.NamesOf(bp)} {50 * n}% 概率造成双倍伤害");
            MapCard("fus_pitchfork", bp, _ => $"每 3 名农民使{MapUnits.NamesOf(bp)}双倍伤害概率 +10%");
            const UnitKind cbp = UnitKind.Catapult | UnitKind.Ballista | UnitKind.Pikeman;
            MapCard("fus_artillery", cbp, _ => $"君主附近 8 格内，{MapUnits.NamesOf(cbp)}伤害 ×1.5");
            MapCard("fus_navygun", UnitKind.Pikeman, _ => $"每名老兵{MapUnits.NamesOf(UnitKind.Pikeman)}再使攻城双倍伤害概率 +5%（按人数累加，最多 15 名，合计每名 +11%）");
            MapCard("siege_works", cbp, n => $"本图守城单位（{MapUnits.NamesOf(cbp)}）价格 -{25 * n}%，投石机/弩炮装填速度 +{50 * n}%");
            MapCard("siege_ninja", UnitKind.Ninja, null);
            MapCard("siege_berserker", UnitKind.Berserker, null);
            // 兵工厂 always has fire damage, so it is never filtered; its text only lists the engineering units of this map.
            MapCard("king_arsenal", UnitKind.None, _ => $"{MapUnits.NamesOf(cbp)}伤害 ×2，火焰伤害 ×1.5（四舍五入）");
        }

        private static void MapCard(string id, UnitKind units, Func<int, string> desc)
        {
            var def = Get(id);
            if (def == null)
                return;
            def.RequiresUnits = units;
            if (desc != null)
                def.Desc = desc;
        }

        private static void AddCard(string id, School school, Tier tier, Rarity rarity, int maxStacks, string name,
            Func<int, string> desc, Action<RogueStats, int> apply = null, Action<int> onAcquire = null, string requires = null, string tag = null)
        {
            Add(new UpgradeDef
            {
                Id = id, School = school, Tier = tier, Rarity = rarity, MaxStacks = maxStacks, Name = name,
                Desc = desc, Apply = apply, OnAcquire = onAcquire, Requires = requires, Tag = tag,
            });
        }

        // ───────────── 🟡 国库 ─────────────
        private static void AddTreasury()
        {
            Add(new UpgradeDef
            {
                Id = "eco_tax", School = School.Treasury, Tier = Tier.Basic, Rarity = Rarity.Common, MaxStacks = 3,
                Name = "王室税吏",
                Desc = n => $"君主拾取金币时有 {15 * n}% 概率额外获得 1 枚金币",
                Apply = (s, n) => s.CoinBonusChance += 0.15f * n,
            });
            Add(new UpgradeDef
            {
                Id = "eco_windfall", School = School.Treasury, Tier = Tier.Basic, Rarity = Rarity.Common, MaxStacks = 99,
                Name = "意外之财",
                Desc = _ => "立即获得 10 枚金币",
                OnAcquire = _ =>
                {
                    foreach (var p in Core.GameAccess.ActivePlayers())
                        Core.GameAccess.GiveCoins(p, 10);
                },
            });
            Add(new UpgradeDef
            {
                Id = "eco_guild", School = School.Treasury, Tier = Tier.Basic, Rarity = Rarity.Rare, MaxStacks = 3,
                Name = "工匠行会",
                Desc = n => $"建筑、升级与商店价格降低 {10 * n}%（最低 1 枚）",
                Apply = (s, n) => s.PriceDiscount += 0.10f * n,
            });
            Add(new UpgradeDef
            {
                Id = "eco_interest", School = School.Treasury, Tier = Tier.Advanced, Rarity = Rarity.Rare, MaxStacks = 3,
                Name = "皇家银行",
                Desc = n => $"每天黎明获得钱袋金币 {8 * n}% 的利息（每次最多 {4 * n} 枚）",
                Apply = (s, n) => { s.InterestPct += 0.08f * n; s.InterestCap += 4 * n; },
            });
            AddStructure("struct_mint", School.Treasury, StructureKind.Mint, Rarity.Rare, "铸币所",
                "在城堡附近的空位自动建造铸币所：每天黎明产出 2 枚金币");
            AddCard("eco_hermes", School.Treasury, Tier.Basic, Rarity.Rare, 1, "赫尔墨斯钱袋",
                _ => Systems.SynergyEffects.HermesDesc());
            AddCard("eco_compound", School.Treasury, Tier.Advanced, Rarity.Epic, 1, "复利契据",
                _ => "利息比例 +5%，利息上限 ×3（需要已拥有皇家银行；皇家银行被夺走后失效）",
                (s, _) => { s.InterestPct += 0.05f; s.InterestCapMult *= 3f; }, requires: "eco_interest");
            AddCard("eco_morale", School.Treasury, Tier.Advanced, Rarity.Rare, 1, "金库士气",
                _ => $"君主主钱袋里每枚金币使我方攻击速度 +1%，每颗宝石 +5%（备用钱袋不算，最多 +{StatApplier.MoraleCap * 100f:0}%）；" +
                     $"作用于弓手、骑士、忍者、狂战士、长枪兵的攻击间隔与投石机、弩炮的装填{MoraleNow()}",
                (s, _) => s.TreasuryMorale = true);
        }

        private static string MoraleNow()
        {
            try { return Run.RunManager.HasRun && Run.RunManager.Stats.TreasuryMorale ? $"。当前 +{StatApplier.MoraleBonus * 100f:0}%" : ""; }
            catch { return ""; }
        }

        // ───────────── 🟢 丰收 ─────────────
        private static void AddHarvest()
        {
            Add(new UpgradeDef
            {
                Id = "eco_harvest", School = School.Harvest, Tier = Tier.Basic, Rarity = Rarity.Common, MaxStacks = 3,
                Name = "丰收祭典",
                Desc = n => $"每块农田收获时多产出 {n} 枚金币",
                Apply = (s, n) => s.FarmYieldBonus += n,
            });
            Add(new UpgradeDef
            {
                Id = "eco_refuge", School = School.Harvest, Tier = Tier.Basic, Rarity = Rarity.Rare, MaxStacks = 1,
                Name = "流民收容所",
                Desc = n => $"每个流民营地的流民上限 +{n}；每天黎明，未满的营地额外召来 {n} 名流民（不超过上限）",
                Apply = (s, n) => s.BeggarsPerDawn += n,
            });
            Add(new UpgradeDef
            {
                Id = "unit_militia", School = School.Harvest, Tier = Tier.Basic, Rarity = Rarity.Common, MaxStacks = 2, Tag = "★特殊单位",
                Name = "民兵训练",
                Desc = n => $"农民与工人攻击力 +{n}，工人建造速度 +{20 * n}%",
                Apply = (s, n) => { s.MilitiaAttackBonus += n; s.WorkerWorkTimeMult *= 1f / (1f + 0.2f * n); },
            });
            AddCard("harvest_lumber", School.Harvest, Tier.Basic, Rarity.Common, 3, "伐木",
                n => $"工人砍倒的每棵树多掉落 {n} 枚金币",
                (s, n) => s.LumberCoins += n);
            AddBlessing("build_bless_farmer", School.Harvest, "神像祝福·农", "农民", s => s.BlessFarmer = true);
            AddCard("harvest_soil", School.Harvest, Tier.Advanced, Rarity.Rare, 2, "沃土",
                n => $"每座农舍可开垦的农田 +{n}",
                (s, n) => s.ExtraFarmlandsPerFarmhouse += n);
            AddCard("harvest_granary", School.Harvest, Tier.Advanced, Rarity.Rare, 1, "冬储粮仓",
                _ => "冬季每天黎明，每块农田仍上交 2 枚金币",
                (s, _) => s.WinterCoinsPerFarmland += 2);
            AddCard("harvest_rally", School.Harvest, Tier.Advanced, Rarity.Rare, 1, "流民归心",
                _ => $"流民离开营地，跑到城门内侧等待雇佣（同时最多 {HarvestEffects.RallyCap} 名）；营地照原版继续再生流民",
                (s, _) => s.BeggarRally = true);
            AddCard("harvest_tireless", School.Harvest, Tier.Advanced, Rarity.Rare, 1, "勤勉农夫",
                _ => "农民在夜晚和敌人来袭时也留在农田工作，没有休息时间（冬季照常休息）。夜里在城外工作，会被敌人攻击",
                (s, _) => s.TirelessFarmers = true);
        }

        // ───────────── 🟤 狩猎 ─────────────
        private static void AddHunt()
        {
            Add(new UpgradeDef
            {
                Id = "hunt_instinct", School = School.Hunt, Tier = Tier.Basic, Rarity = Rarity.Common, MaxStacks = 3,
                Name = "猎人本能",
                Desc = n => $"弓手对野生动物的加成 +{100 * n}%：每满 100% 必定多 1 倍，即必定造成 {1 + n} 倍伤害（与其他双倍伤害概率相加）",
                Apply = (s, n) => s.WildlifeDamageMult += 1f * n,
            });
            Add(new UpgradeDef
            {
                Id = "hunt_fur", School = School.Hunt, Tier = Tier.Basic, Rarity = Rarity.Common, MaxStacks = 3,
                Name = "皮毛商人",
                Desc = n => $"兔子被猎杀时 {33 * n}% 概率多掉 1 枚金币",
                Apply = (s, n) => s.RabbitExtraCoinChance += 0.33f * n,
            });
            Add(new UpgradeDef
            {
                Id = "hunt_migration", School = School.Hunt, Tier = Tier.Basic, Rarity = Rarity.Common, MaxStacks = 2,
                Name = "兔群繁衍",
                Desc = n => $"每天黎明，草地上多出现 {2 * n} 只兔子（全图上限 30 只，冬天不生成）",
                Apply = (s, n) => s.RabbitsPerDawn += 2 * n,
            });
            AddCard("hunt_training", School.Hunt, Tier.Basic, Rarity.Common, 2, "猎手训练",
                n => $"弓手每天猎杀的前 {HuntEffects.TrainingKills} 只野生动物，每只使这名弓手当晚射击间隔 -{5 * n}%（次日黎明清零）",
                (s, n) => s.HunterTrainingPct += 0.05f * n);
            AddCard("hunt_herd", School.Hunt, Tier.Advanced, Rarity.Rare, 2, "鹿群",
                n => $"每天黎明多出现 {n} 只鹿（复制森林里的活鹿；全图鹿达到 {HuntEffects.MaxHerdDeer} 只时不再增加）",
                (s, n) => s.DeerHerdPerDawn += n);
            AddCard("hunt_snare", School.Hunt, Tier.Advanced, Rarity.Rare, 1, "猎兔陷阱",
                _ => "弓手射向兔子的箭必定命中（原版兔子本来就不会被吓跑，所以只强化命中）",
                (s, _) => s.RabbitSnare = true);
            Add(new UpgradeDef
            {
                Id = "hunt_hound", School = School.Hunt, Tier = Tier.Advanced, Rarity = Rarity.Rare, MaxStacks = 1,
                Name = "追猎犬",
                Desc = _ => "弓手发现猎物的距离与离开城墙打猎的范围 +50%",
                Apply = (s, _) => s.HuntRangeMult *= 1.5f,
            });
        }

        // ───────────── 🔴 箭雨 ─────────────
        private static void AddArchery()
        {
            Add(new UpgradeDef
            {
                Id = "war_arrow", School = School.Archery, Tier = Tier.Basic, Rarity = Rarity.Common, MaxStacks = 2,
                Name = "淬火箭头",
                Desc = n => $"弓箭 {35 * n}% 概率造成双倍伤害",
                Apply = (s, n) => s.ArrowDamageMult += 0.35f * n,
            });
            Add(new UpgradeDef
            {
                Id = "war_rapid", School = School.Archery, Tier = Tier.Basic, Rarity = Rarity.Common, MaxStacks = 3,
                Name = "速射训练",
                Desc = n => $"弓手射击间隔 -{15 * n}%",
                Apply = (s, n) => s.ArcherCooldownMult *= 1f - 0.15f * n,
            });
            Add(new UpgradeDef
            {
                Id = "war_range", School = School.Archery, Tier = Tier.Basic, Rarity = Rarity.Common, MaxStacks = 2,
                Name = "鹰眼",
                Desc = n => $"弓手射程 +{15 * n}%",
                Apply = (s, n) => s.ArcherRangeMult += 0.15f * n,
            });
            Add(new UpgradeDef
            {
                Id = "unit_merc", School = School.Archery, Tier = Tier.Basic, Rarity = Rarity.Rare, MaxStacks = 99, Tag = "★特殊单位",
                Name = "雇佣兵",
                Desc = _ => "立即在君主身旁招募 2 名弓手",
                OnAcquire = _ => UnitSpawner.SpawnNearPlayer("Archer", 2),
            });
            Add(new UpgradeDef
            {
                Id = "unit_marksman", School = School.Archery, Tier = Tier.Advanced, Rarity = Rarity.Epic, MaxStacks = 2, Tag = "★特殊单位",
                Name = "神射手",
                Desc = n => $"每 {MarksmanEvery(n)} 名弓手中有 1 名成为神射手：头顶金星，伤害 ×2，射速 +30%，射程 +20%",
                Apply = (s, n) => s.MarksmanEvery = MarksmanEvery(n),
            });
            AddBlessing("build_bless_archer", School.Archery, "神像祝福·弓", "弓手", s => s.BlessArcher = true);
            AddStructure("struct_barracks", School.Archery, StructureKind.Barracks, Rarity.Epic, "兵营",
                "获得 1 座兵营放入背包（{B} 切换，{G} 在君主位置放下，放下后不能收回）：每 2 个黎明训练 1 名弓手");
            AddCard("war_trueaim", School.Archery, Tier.Advanced, Rarity.Rare, 1, "必中之誓",
                _ => "所有弓手百发百中；已有弓手神像祝福时，弓箭另有 15% 概率暴击造成 ×3 伤害",
                (s, _) => s.PerfectAim = true);
        }

        // ───────────── ⚪ 铁壁 ─────────────
        private static void AddBulwark()
        {
            Add(new UpgradeDef
            {
                Id = "war_wall", School = School.Bulwark, Tier = Tier.Basic, Rarity = Rarity.Common, MaxStacks = 3,
                Name = "坚固城墙",
                Desc = n => $"城墙 {20 * n}% 概率挡下伤害",
                Apply = (s, n) => s.WallDamageTakenMult -= 0.2f * n,
            });
            Add(new UpgradeDef
            {
                Id = "build_stone", School = School.Bulwark, Tier = Tier.Basic, Rarity = Rarity.Rare, MaxStacks = 1,
                Name = "石匠技艺",
                Desc = _ => "解锁石制建筑（石墙、石塔与对应的城堡升级）",
                Apply = (s, _) => s.StoneTech = true,
                OnAcquire = _ => TechUnlocker.ApplyNow(),
            });
            Add(new UpgradeDef
            {
                Id = "build_fortify", School = School.Bulwark, Tier = Tier.Advanced, Rarity = Rarity.Rare, MaxStacks = 99,
                Name = "城防加固",
                Desc = _ => "立即将所有城墙与箭塔提升一级（受当前科技限制）",
                OnAcquire = _ => TechUnlocker.FortifyAll(),
            });
            Add(new UpgradeDef
            {
                Id = "build_iron", School = School.Bulwark, Tier = Tier.Advanced, Rarity = Rarity.Epic, MaxStacks = 1, Requires = "build_stone",
                Name = "铁匠技艺",
                Desc = _ => "解锁铁制建筑（需要石匠技艺）",
                Apply = (s, _) => s.IronTech = true,
                OnAcquire = _ => TechUnlocker.ApplyNow(),
            });
            AddBlessing("build_bless_worker", School.Bulwark, "神像祝福·工", "工人", s => s.BlessWorker = true);
            AddCard("wall_mend", School.Bulwark, Tier.Basic, Rarity.Common, 2, "快速修缮",
                n => $"夜间城墙每 10 秒自动回复 {n} 点生命",
                (s, n) => s.WallRegenPerTick += n);
        }

        // ───────────── 🔵 骑士 ─────────────
        private static void AddKnight()
        {
            Add(new UpgradeDef
            {
                Id = "war_knight", School = School.Knight, Tier = Tier.Basic, Rarity = Rarity.Rare, MaxStacks = 3,
                Name = "坚盾誓约",
                Desc = n => $"骑士 {20 * n}% 概率挡下伤害；骑士被敌人近战攻击时，对攻击者反伤 {n} 点",
                Apply = (s, n) => { s.KnightTakenMult -= 0.2f * n; s.KnightThorns += n; },
            });
            Add(new UpgradeDef
            {
                Id = "war_armor", School = School.Knight, Tier = Tier.Basic, Rarity = Rarity.Rare, MaxStacks = 2,
                Name = "锁子甲",
                Desc = n => $"我方单位 {15 * n}% 概率挡下伤害",
                Apply = (s, n) => s.UnitDamageTakenMult -= 0.15f * n,
            });
            Add(new UpgradeDef
            {
                Id = "unit_paladin", School = School.Knight, Tier = Tier.Advanced, Rarity = Rarity.Epic, MaxStacks = 1, Tag = "★特殊单位",
                Name = "圣骑士团",
                Desc = _ => "所有骑士晋升为圣骑士：头顶白星，50% 概率挡下伤害，反伤伤害 ×2",
                Apply = (s, _) => { s.Paladins = true; s.KnightThornsMult *= 2f; },
            });
            AddBlessing("build_bless_knight", School.Knight, "神像祝福·骑", "骑士", s => s.BlessKnight = true);
            AddStructure("struct_banner", School.Knight, StructureKind.Banner, Rarity.Rare, "战旗",
                "获得 1 面战旗放入背包（{B} 切换，{G} 在君主位置放下，放下后不能收回）：半径 8 内友军 40% 概率造成双倍伤害、25% 概率挡下伤害");
            AddCard("knight_squire", School.Knight, Tier.Basic, Rarity.Common, 2, "侍从学徒",
                n => $"盾牌价格 -{n} 枚金币，骑士 {10 * n}% 概率挡下伤害",
                (s, n) => { s.ShieldPriceCut += n; s.KnightTakenMult -= 0.1f * n; });
            AddCard("knight_shieldwall", School.Knight, Tier.Advanced, Rarity.Rare, 1, "盾墙",
                _ => "骑士站在城墙 5 格内时，该城墙 25% 概率挡下伤害",
                (s, _) => s.KnightShieldWallPct += 0.25f);
        }

        // ───────────── 🟠 攻城 ─────────────
        private static void AddSiege()
        {
            Add(new UpgradeDef
            {
                Id = "war_siege", School = School.Siege, Tier = Tier.Basic, Rarity = Rarity.Common, MaxStacks = 2,
                Name = "重型弩矢",
                Desc = n => $"弩炮与长矛兵 {50 * n}% 概率造成双倍伤害",
                Apply = (s, n) => s.SiegeDamageMult += 0.5f * n,
            });
            AddStructure("struct_brazier", School.Siege, StructureKind.Brazier, Rarity.Rare, "烽火台",
                "获得 1 座烽火台放入背包（{B} 切换，{G} 在君主位置放下，放下后不能收回）：夜间每 3 秒灼烧半径 7 内的敌人");
            AddCard("siege_catapult", School.Siege, Tier.Basic, Rarity.Common, 2, "投石工匠",
                n => $"投石机 {50 * n}% 概率造成双倍伤害",
                (s, n) => s.CatapultDamageMult += 0.5f * n);
            // I3 map-bound cards: only drafted on maps that have the unit (RequiresUnits is set in AddMapRules).
            AddCard("siege_ninja", School.Siege, Tier.Basic, Rarity.Rare, 2, "影流忍术",
                n => $"忍者 {40 * n}% 概率造成双倍伤害、{15 * n}% 概率挡下伤害（只在 Shogun 地图出现）",
                (s, n) => { s.NinjaDamageMult += 0.4f * n; s.NinjaTakenMult -= 0.15f * n; });
            AddCard("siege_berserker", School.Siege, Tier.Basic, Rarity.Rare, 2, "狂战之怒",
                n => $"狂战士 {30 * n}% 概率造成双倍伤害，生命 +{50 * n}%（只在 Norse Lands 地图出现）",
                (s, n) => { s.BerserkerDamageMult += 0.3f * n; s.BerserkerHpMult += 0.5f * n; });
            AddCard("siege_works", School.Siege, Tier.Basic, Rarity.Common, 2, "守城工事",
                n => $"守城单位（投石机、弩炮、长矛兵）价格 -{25 * n}%，投石机/弩炮装填速度 +{50 * n}%",
                (s, n) => { s.SiegePriceCut += 0.25f * n; s.SiegeReloadPct += 0.5f * n; });
            AddCard("siege_oil", School.Siege, Tier.Basic, Rarity.Common, 2, "火油桶",
                n => $"火焰伤害（含烽火台、火焰箭雨）×{1 + 0.5f * n:0.#}（四舍五入，最少 1 点）",
                (s, n) => s.FireDamageMult += 0.5f * n);
        }

        // ───────────── 🟣 王权 ─────────────
        private static void AddCrown()
        {
            Add(new UpgradeDef
            {
                Id = "war_steed", School = School.Crown, Tier = Tier.Basic, Rarity = Rarity.Common, MaxStacks = 2,
                Name = "良驹",
                Desc = n => $"坐骑速度 +{10 * n}%，体力消耗 -{20 * n}%",
                Apply = (s, n) => { s.SteedSpeedMult += 0.1f * n; s.SteedStaminaMult *= 1f - 0.2f * n; },
            });
            Add(new UpgradeDef
            {
                Id = "eco_dice", School = School.Crown, Tier = Tier.Basic, Rarity = Rarity.Rare, MaxStacks = 2,
                Name = "命运骰子",
                Desc = n => $"每登上一个新岛，重抽次数 +{n}",
                Apply = (s, n) => s.RerollsPerIsland += n,
            });
            Add(new UpgradeDef
            {
                Id = "eco_gems", School = School.Crown, Tier = Tier.Basic, Rarity = Rarity.Epic, MaxStacks = 1,
                Name = "宝石矿脉",
                Desc = _ => "每 3 个黎明获得 1 颗宝石",
                Apply = (s, _) => s.GemEveryNDawns = 3,
            });
            Add(new UpgradeDef
            {
                Id = "war_ward", School = School.Crown, Tier = Tier.Advanced, Rarity = Rarity.Epic, MaxStacks = 2,
                Name = "王冠护符",
                Desc = n => $"每晚抵挡 {n} 次对君主的攻击",
                Apply = (s, n) => s.CrownWardPerNight += n,
            });
            Add(new UpgradeDef
            {
                Id = "eco_advisor", School = School.Crown, Tier = Tier.Advanced, Rarity = Rarity.Epic, MaxStacks = 1,
                Name = "王室顾问",
                Desc = _ => "每次抽卡多 1 个选项",
                Apply = (s, _) => s.ExtraDraftChoices += 1,
            });
        }

        // ───────────── ⚫ 血月 ─────────────
        private static void AddBlood()
        {
            AddCard("blood_bounty", School.Blood, Tier.Basic, Rarity.Common, 3, "夜袭赏金",
                n => $"夜间击杀敌人时 {10 * n}% 概率掉落 1 枚金币",
                (s, n) => s.NightKillCoinChance += 0.1f * n);
            AddCard("blood_frenzy", School.Blood, Tier.Basic, Rarity.Rare, 2, "血月狂热",
                n => $"血月当晚全体友军 {40 * n}% 概率造成双倍伤害",
                (s, n) => s.RedMoonDamageMult += 0.4f * n);
            AddCard("blood_laststand", School.Blood, Tier.Basic, Rarity.Rare, 1, "背水一战",
                _ => "君主钱袋里没有金币时，君主附近 8 格内友军 50% 概率造成双倍伤害",
                (s, _) => s.LastStand = true);
            AddCard("blood_sacrifice", School.Blood, Tier.Advanced, Rarity.Epic, 1, "献祭之火",
                _ => "每天黎明自动献出 3 枚金币；献祭成功后，到下个黎明前弓箭 60% 概率造成双倍伤害",
                (s, _) => s.SacrificeFire = true);
            AddCard("blood_pact", School.Blood, Tier.Advanced, Rarity.Epic, 1, "嗜血契约",
                _ => "本局每存活一个血月，全体友军双倍伤害概率永久 +8%（拿卡前存活的也算）",
                (s, _) => s.BloodPact = true);
        }

        // ───────────── 双色融合 ─────────────
        private static void AddVoyage()
        {
            // J2: three cumulative levels. Peasants and special units cannot board (docs/调研/v3调研_单位.md), VoyageEffects turns those slots into archers.
            AddCard("voy_fleet", School.Voyage, Tier.Basic, Rarity.Rare, 3, "远洋舰队",
                n => FleetDesc(n),
                (s, n) =>
                {
                    s.BoatExtraArchers += 1; s.BoatExtraPeasants += 1;
                    if (n >= 2) { s.BoatExtraFarmers += 1; s.BoatExtraWorkers += 1; }
                    if (n >= 3) { s.BoatExtraSpecials += 1; s.BoatExtraKnights += 1; }
                });
            AddCard("voy_shipwright", School.Voyage, Tier.Basic, Rarity.Common, 2, "造船工坊",
                n => $"造船每个部件的工时 -{25 * n}%；修好码头时额外送 {8 * n} 块船板",
                (s, n) => { s.WharfWorkMult *= Mathf.Pow(0.75f, n); s.ExtraBoatParts += 8 * n; });
            AddCard("voy_supply", School.Voyage, Tier.Basic, Rarity.Common, 3, "随船补给",
                n => $"登陆新岛时，每名随船单位带来 {n} 枚金币",
                (s, n) => s.LandingCoinsPerPassenger += n);
            AddCard("voy_veterans", School.Voyage, Tier.Advanced, Rarity.Epic, 1, "老兵传承",
                _ => "随船登岛者成为老兵（本局永久，按人数累加，每种最多 15 名）。每名老兵：弓手 弓箭双倍伤害概率 +5%，骑士 挡下伤害概率 +3%，工人 工时 -4%，长枪兵 攻城双倍伤害概率 +6%；每 5 名老兵农民，每块农田收获 +1 金币",
                (s, _) =>
                {
                    s.VeteranArcherPct += 0.05f; s.VeteranKnightPct += 0.03f; s.VeteranWorkerPct += 0.04f; s.VeteranPikemanPct += 0.06f;
                    s.VeteranFarmers = true;
                });
            AddCard("voy_landing", School.Voyage, Tier.Advanced, Rarity.Rare, 1, "登陆战",
                _ => "登陆新岛的当晚，全体友军 30% 概率造成双倍伤害、30% 概率挡下伤害",
                (s, _) => s.LandingBattle = true);
            AddCard("voy_searoute", School.Voyage, Tier.Advanced, Rarity.Rare, 1, "远洋商路",
                _ => $"拿卡后每登陆一个新岛，每 4 天一次的定期抽卡永久多 1 个选项（最多 +{VoyageEffects.SeaRouteMax}）{SeaRouteNow()}",
                (s, _) => s.SeaRoute = true);
        }

        private static string SeaRouteNow()
        {
            try { return Run.RunManager.HasRun && Run.RunManager.Stats.SeaRoute ? $"。当前 +{Run.RunManager.Run.SeaRouteBonus}" : ""; }
            catch { return ""; }
        }

        private static void AddFusions()
        {
            AddFusion("fus_navyarcher", School.Voyage, School.Archery, "海军弓手",
                "每名老兵弓手再使弓箭双倍伤害概率 +4%（按人数累加，最多 15 名，合计每名 +9%）",
                s => s.VeteranArcherPct += 0.04f);
            AddFusion("fus_craftsmen", School.Voyage, School.Bulwark, "工匠移民",
                "每名老兵工人再使工时 -2%（按人数累加，最多 15 名，合计每名 -6%，工时最低 50%）",
                s => s.VeteranWorkerPct += 0.02f);
            AddFusion("fus_migration", School.Voyage, School.Harvest, "移民潮",
                "登陆新岛时，每名随船农民额外带来 2 名平民",
                s => s.MigrantsPerFarmer += 2);
            AddFusion("fus_expedition", School.Voyage, School.Knight, "远征骑士",
                "每名老兵骑士再使骑士挡下伤害概率 +2%（按人数累加，最多 15 名，合计每名 +5%）",
                s => s.VeteranKnightPct += 0.02f);
            AddFusion("fus_seatrade", School.Voyage, School.Treasury, "海外贸易",
                "登陆新岛时，额外获得钱袋金币 20% 的金币",
                s => s.LandingTradePct += 0.2f);
            AddFusion("fus_navygun", School.Voyage, School.Siege, "海军炮手",
                "每名老兵长枪兵再使攻城双倍伤害概率 +5%（按人数累加，最多 15 名，合计每名 +11%）",
                s => s.VeteranPikemanPct += 0.05f);
            AddFusion("fus_farmtax", School.Treasury, School.Harvest, "农业税",
                "每天黎明，每块农田上交 1 枚金币",
                s => s.DawnCoinsPerFarmland += 1);
            AddFusion("fus_landtax", School.Treasury, School.Bulwark, "地产税",
                "每天黎明，每座 3 级及以上的城墙上交 1 枚金币",
                s => s.DawnCoinsPerStrongWall += 1);
            AddFusion("fus_arms", School.Treasury, School.Siege, "军火订单",
                "商店与工坊（弓、锤、镰刀、盾牌等）价格再 -30%",
                s => s.ShopDiscount += 0.3f);
            AddFusion("fus_loan", School.Treasury, School.Blood, "高利贷",
                "立即获得 30 枚金币；之后 10 个黎明每天还 2 枚",
                _ => { },
                () =>
                {
                    Core.GameAccess.GiveCoins(Core.GameAccess.MainPlayer(), 30);
                    if (Run.RunManager.Run != null)
                        Run.RunManager.Run.LoanDawnsLeft = 10;
                });
            AddFusion("fus_pitchfork", School.Harvest, School.Siege, "草叉阵列",
                "每 3 名农民使弩炮与长矛兵双倍伤害概率 +10%",
                s => s.PikePerThreeFarmers += 0.1f);
            AddFusion("fus_estate", School.Harvest, School.Crown, "王室庄园",
                "农民每天获得农夫神像祝福，每块农田收获多 1 枚金币",
                s => { s.BlessFarmer = true; s.FarmYieldBonus += 1; },
                TechUnlocker.ApplyBlessings);
            AddFusion("fus_harvestmoon", School.Harvest, School.Blood, "收获之月",
                "血月过后的黎明，每块农田上交 3 枚金币",
                s => s.RedMoonDawnCoinsPerFarmland += 3);
            AddFusion("fus_tamer", School.Hunt, School.Crown, "驯兽师",
                "坐骑在森林里不减速，吃草恢复体力的时间减半，速度 +10%",
                s => { s.SteedForestBoost = 1f; s.SteedRestMult *= 0.5f; s.SteedSpeedMult += 0.1f; });
            AddFusion("fus_parapet", School.Archery, School.Bulwark, "箭垛",
                "站在城墙附近（3 格内）的弓手射击间隔 -30%",
                s => s.WallsideCooldownMult *= 0.7f);
            AddFusion("fus_horsearcher", School.Archery, School.Knight, "骑射手",
                "跟随骑士出征的弓手 50% 概率造成双倍伤害",
                s => s.KnightArcherDamageMult += 0.5f);
            AddFusion("fus_arrownight", School.Archery, School.Blood, "箭雨之夜",
                "夜间弓手射击间隔 -30%",
                s => s.NightArcherCooldownMult *= 0.7f);
            AddFusion("fus_royalcity", School.Bulwark, School.Crown, "王城",
                "城堡升级价格 -30%，并立即将所有城墙与箭塔提升一级",
                s => s.CastleDiscount += 0.3f,
                TechUnlocker.FortifyAll);
            AddFusion("fus_thorns", School.Bulwark, School.Blood, "荆棘墙",
                "敌人每次攻击城墙都会受到 1 点反伤",
                s => s.WallThorns = true);
            AddFusion("fus_siegeknight", School.Knight, School.Siege, "攻城盾卫",
                "远征小队（攻打传送门）里的骑士 50% 概率挡下伤害；同队弓手对传送门 50% 概率造成双倍伤害",
                s => { s.SquadKnightTakenMult -= 0.5f; s.SquadArcherPortalMult += 0.5f; });
            AddFusion("fus_martyr", School.Knight, School.Blood, "殉道者",
                "骑士阵亡时，周围 8 格内的友军 10 秒内无敌",
                s => s.MartyrKnights = true);
            AddFusion("fus_artillery", School.Siege, School.Crown, "王室炮兵",
                "君主附近 8 格内，投石机、弩炮与长矛兵伤害 ×1.5",
                s => s.RoyalArtilleryMult *= 1.5f);
            AddFusion("fus_scorch", School.Siege, School.Blood, "焦土",
                "火焰伤害 ×2（四舍五入），但夜间城墙 20% 概率受到双倍伤害",
                s => { s.FireDamageMult *= 2f; s.WallDamageTakenNightMult += 0.2f; });
            AddFusion("fus_crownsac", School.Crown, School.Blood, "王冠献祭",
                "王冠护符挡下攻击时，君主周围 15 格内的敌人受到 3 点伤害（需要已拥有王冠护符）",
                s => s.CrownSacrifice = true, requires: "war_ward");
            AddFusion("fus_goldlegion", School.Treasury, School.Archery, "黄金军团",
                "弓箭击杀敌人时 25% 概率掉落 1 枚金币",
                s => s.ArrowKillCoinChance += 0.25f);
            AddFusion("fus_warspoils", School.Treasury, School.Knight, "荆棘赏金",
                "骑士反伤击杀敌人时 50% 概率掉落 1 枚金币",
                s => s.KnightKillCoinChance += 0.5f);
            AddFusion("fus_mintmaster", School.Treasury, School.Crown, "铸币税",
                "立即在城堡附近的空位建造一座铸币所；每座铸币所每天多产出 1 枚金币",
                s => s.MintBonusCoins += 1,
                () => StructureManager.PlaceMintNearCastle());
            AddFusion("fus_furtrade", School.Treasury, School.Hunt, "皮货贸易",
                "兔子被猎杀时 33% 概率多掉 1 枚金币（可与皮毛商人相加）、鹿多掉 1 枚金币；猎杀野生动物 20% 概率得到宝石碎片，5 片合成 1 颗宝石",
                s => { s.RabbitExtraCoinChance += 0.33f; s.DeerCoinBonus += 1; s.GemShardChance += 0.2f; });
            AddFusion("fus_huntereye", School.Hunt, School.Archery, "猎手之眼",
                "弓手对野生动物伤害 ×3，弓箭对所有敌人 20% 概率造成双倍伤害",
                s => { s.WildlifeDamageX *= 3f; s.ArrowDamageMult += 0.2f; });
            AddFusion("fus_bounty", School.Harvest, School.Bulwark, "丰饶守卫",
                "每块农田使城墙挡下伤害概率 +3%（最多 +30%）",
                s => s.WallDamagePerFarmland += 0.03f);
            AddFusion("fus_militia", School.Harvest, School.Knight, "全民皆兵",
                "农民与工人 30% 概率挡下伤害，攻击力 +1",
                s => { s.CivilianDamageTakenMult -= 0.3f; s.MilitiaAttackBonus += 1; });
            AddFusion("fus_firerain", School.Archery, School.Siege, "火焰箭雨",
                "弓手每次射击有 30% 概率射出火箭（原版火箭：命中后灼烧，吃火油桶、焦土加成）；与箭雨流派羁绊的火箭概率相加，同一支箭只算一次",
                s => s.FireArrowChance += 0.3f);
            AddFusion("fus_sniper", School.Archery, School.Crown, "狙击小队",
                "神射手伤害 ×3，射程再 +30%；若还没有神射手，每 4 名弓手中有 1 名成为神射手",
                s => { s.MarksmanDamageMult = 3f; s.MarksmanRangeMult *= 1.3f; s.SniperSquad = true; });
            AddFusion("fus_fortress", School.Bulwark, School.Knight, "不落要塞",
                "城墙挡下伤害概率再 +25%",
                s => s.WallDamageTakenMult -= 0.25f);
            AddFusion("fus_crusade", School.Knight, School.Crown, "圣战",
                "立即获得 1 面战旗放入背包（{B} 切换，{G} 放下）；战旗光环半径 ×2，对圣骑士效果翻倍",
                s => { s.BannerRadiusMult *= 2f; s.BannerDoubleOnPaladin = true; },
                () => StructureManager.AddToBackpack(StructureKind.Banner));
        }

        // ───────────── 王卡 ─────────────
        private static void AddKings()
        {
            AddKing("king_searuler", School.Voyage, Tier.King, "海上霸主",
                "远洋舰队给的船位加成 ×2（原版船位不变）；登陆新岛时额外 2 次抽卡",
                s => { s.BoatFleetMult *= 2f; s.LandingExtraDrafts += 2; });
            AddKing("king_empire", School.Treasury, Tier.King, "商业帝国",
                "利息上限 ×2，价格再降低 10%",
                s => { s.InterestCapMult *= 2f; s.PriceDiscount += 0.10f; });
            AddKing("king_forest", School.Hunt, Tier.King, "森林之王",
                "每天黎明兔子数量翻倍（每天最多 +10 只），兔子和鹿掉落的金币 ×2",
                s => { s.RabbitDoubling = true; s.RabbitCoinMult *= 2f; s.DeerCoinMult *= 2f; });
            AddKing("king_iron", School.Archery, Tier.King, "铁血王国",
                "全体友军 25% 概率造成双倍伤害",
                s => s.GlobalOutgoingMult += 0.25f);
            AddKing("king_architect", School.Bulwark, Tier.King, "建筑大师",
                "特殊建筑效果 +50%，价格再降低 5%",
                s => { s.StructurePowerMult *= 1.5f; s.PriceDiscount += 0.05f; });
            AddKing("king_population", School.Harvest, Tier.King, "人口爆炸",
                "每天黎明在城堡旁出现 2 名平民",
                s => s.PeasantsPerDawn += 2);
            AddKing("king_roundtable", School.Knight, Tier.King, "圆桌骑士",
                "骑士 40% 概率挡下伤害，反伤伤害 ×2，并每天获得骑士神像祝福",
                s => { s.KnightTakenMult -= 0.4f; s.KnightThornsMult *= 2f; s.BlessKnight = true; });
            AddKing("king_arsenal", School.Siege, Tier.King, "兵工厂",
                "投石机、弩炮与长矛兵伤害 ×2，火焰伤害 ×1.5（四舍五入）",
                s => { s.EngineerDamageX *= 2f; s.FireDamageMult *= 1.5f; });
            AddKing("king_destiny", School.Crown, Tier.King, "天命之子",
                "每座岛上君主第一次受到攻击时免疫，并让周围 8 格内的友军 5 秒内无敌",
                s => s.DestinyChild = true);
            AddKing("king_bloodlord", School.Blood, Tier.King, "血月领主",
                "夜间击杀敌人必定掉落 1 枚金币，但夜间我方 25% 概率受到双倍伤害",
                s => { s.NightKillCoinChance += 1f; s.NightIncomingMult += 0.25f; });

            AddKing("king_goldtouch", School.Treasury, Tier.KingAdvanced, "点石成金",
                "拾取金币时 50% 概率额外获得 1 枚，但所有价格折扣失效",
                s => { s.GoldTouchChance += 0.5f; s.NoDiscounts = true; }, "king_empire");
            AddKing("king_granary", School.Harvest, Tier.KingAdvanced, "千仓万箱",
                "农田产出 ×2，每座农舍可开垦的农田 +2",
                s => { s.FarmYieldMult *= 2f; s.ExtraFarmlandsPerFarmhouse += 2; }, "king_population");
            AddKing("king_totem", School.Hunt, Tier.KingAdvanced, "狩猎图腾",
                "猎杀野生动物额外 50% 概率得到宝石碎片，3 片即可合成 1 颗宝石",
                s => { s.GemShardChance += 0.5f; s.GemShardsPerGem = 3; }, "king_forest");
            AddKing("king_volley", School.Archery, Tier.KingAdvanced, "万箭齐发",
                "弓箭有 25% 概率暴击，造成 ×3 伤害",
                s => s.CritChance += 0.25f, "king_iron");
            AddKing("king_eternal", School.Bulwark, Tier.KingAdvanced, "永恒城墙",
                "每晚每座城墙第一次即将被摧毁时，改为恢复 50% 生命",
                s => s.WallUndying = true, "king_architect");
            AddKing("king_excalibur", School.Knight, Tier.KingAdvanced, "王者之剑",
                "骑士反伤伤害再 ×3；每名骑士每晚第一次将被击倒时，改为回满生命；骑士反伤击杀敌人必定掉落 1 枚金币",
                s => { s.KnightThornsMult *= 3f; s.KnightUndying = true; s.KnightKillCoinChance += 1f; }, "king_roundtable");
            AddKing("king_doomcannon", School.Siege, Tier.KingAdvanced, "末日火炮",
                "特殊建筑效果 ×2（烽火台灼烧范围与伤害、铸币所产出、战旗范围）",
                s => s.StructurePowerMult *= 2f, "king_arsenal");
            AddKing("king_dynasty", School.Crown, Tier.KingAdvanced, "王朝传承",
                "本局结束时获得的传承点 ×2",
                s => s.LegacyDouble = true, "king_destiny");
            AddKing("king_nightless", School.Blood, Tier.KingAdvanced, "不夜城",
                "夜间友军 50% 概率造成双倍伤害；白天 20% 概率伤害减半",
                s => { s.NightOutgoingMult += 0.5f; s.DayOutgoingMult -= 0.2f; }, "king_bloodlord");
        }

        // ───────────── 恶魔契约 ─────────────
        public static readonly string[] ContractIds =
        {
            "pact_greed", "pact_blood", "pact_labor", "pact_lone", "pact_silence", "pact_betray", "pact_tide",
        };

        private static void AddContracts()
        {
            // 契约强度（难度管理器 §5b）：代价按 Cost、好处按 Gain 缩放（王冠等级 × cfg），0–4 级两者都是 1 = 原版数值。
            // 数值在卡面（Desc）、RebuildStats（Apply）和签订时（OnAcquire）每次现算，所以三处始终一致。
            AddContract("pact_greed", "贪婪之约",
                () => $"立即获得 {GoldGain(40)} 枚金币",
                () => $"接下来 {GreedNights} 个夜晚我方 30% 概率受到双倍伤害",
                _ => { },
                () =>
                {
                    Core.GameAccess.GiveCoins(Core.GameAccess.MainPlayer(), GoldGain(40));
                    if (Run.RunManager.Run != null)
                        Run.RunManager.Run.GreedNightsLeft = GreedNights;
                });
            AddContract("pact_blood", "鲜血之约",
                () => $"本局全体友军 {30f * Gain:0.#}% 概率造成双倍伤害",
                () => $"本局我方 {30f * Cost:0.#}% 概率受到双倍伤害",
                s => { s.ContractOutgoingMult += 0.3f * Gain; s.ContractIncomingMult += 0.3f * Cost; });
            AddContract("pact_labor", "劳役之约",
                () => $"工人建造速度 ×{1f + Gain:0.##}",
                () => $"每天黎明支付 {LaborTax} 枚金币劳役税",
                s => { s.WorkerWorkTimeMult *= 1f / (1f + Gain); s.DawnCoinTax += LaborTax; });
            AddContract("pact_lone", "孤王之约",
                () => "每晚君主附近的友军第一次受击时，附近 8 格友军 5 秒无敌",
                () => $"所有价格 +{20f * Cost:0.#}%",
                s => { s.LoneKing = true; s.PriceDiscount -= 0.2f * Cost; });
            AddContract("pact_silence", "噤声之约",
                () => $"每次抽卡选项 +{SilenceChoices}",
                () => "再也不能重抽",
                s => { s.ExtraDraftChoices += SilenceChoices; s.NoRerolls = true; });
            AddContract("pact_betray", "背叛之约",
                () => "立即获得 1 张随机王卡（无视前置，但受王卡上限限制）",
                () => $"随机失去 {BetrayCost} 张已有的普通卡",
                _ => { }, () => Run.RunManager.BetrayalPact(BetrayCost));
            AddContract("pact_tide", "狂潮之约",
                () => "每 4 天一次的定期抽卡变成 2 次",
                () => $"敌人 {40f * Cost:0.#}% 概率对我方造成双倍伤害",
                s => { s.DraftsPerDawn = 2; s.ContractIncomingMult += 0.4f * Cost; });
            // 赎罪之约（王冠 10 级起可能代替一个选项）：不在 ContractIds 里，签订后自己消失，可以反复签。
            AddContract(AtonementId, "赎罪之约",
                () => "移除 1 张诅咒卡",
                () => $"失去 {AtonementCost} 张王卡以外的卡",
                _ => { }, () => Run.RunManager.AtonementPact(AtonementCost));
        }

        public const string AtonementId = "pact_atone";

        private static float Cost => Run.DifficultyManager.ContractCostMult;
        private static float Gain => Run.DifficultyManager.ContractGainMult;
        private static int GoldGain(int n) => Math.Max(1, (int)Math.Round(n * Gain, MidpointRounding.AwayFromZero));
        private static int GreedNights => Math.Max(1, (int)Math.Ceiling(3f * Cost - 0.001f));
        private static int LaborTax => Math.Max(1, (int)Math.Round(3f * Cost, MidpointRounding.AwayFromZero));
        private static int SilenceChoices => Math.Max(1, (int)Math.Round(2f * Gain, MidpointRounding.AwayFromZero));
        private static int BetrayCost => Math.Max(2, (int)Math.Round(2f * Cost, MidpointRounding.AwayFromZero));
        private static int AtonementCost => Math.Max(1, (int)Math.Round(1f * Cost, MidpointRounding.AwayFromZero));

        private static void AddContract(string id, string name, Func<string> boon, Func<string> cost, Action<RogueStats> apply, Action onAcquire = null)
        {
            Add(new UpgradeDef
            {
                Id = id, School = School.Blood, Tier = Tier.Contract, Rarity = Rarity.Epic, MaxStacks = 1, Tag = "☠契约",
                Name = name,
                Desc = _ => $"<color=#9CCC65>好处：{boon()}</color>\n<color=#EF5350>代价：{cost()}</color>",
                Apply = (s, _) => apply(s),
                OnAcquire = onAcquire == null ? null : _ => onAcquire(),
            });
        }

        // ───────────── 诅咒卡（难度管理器 §5，王冠 10 级起） ─────────────
        public static readonly string[] CurseIds = { "curse_leak", "curse_cowardice", "curse_rot", "curse_famine", "curse_fog" };

        private static void AddCurses()
        {
            AddCurse("curse_leak", "漏底钱袋", "每个黎明失去钱袋里 10% 的金币", s => s.DawnPurseLossPct += 0.10f);
            AddCurse("curse_cowardice", "怯战", "弓手射击间隔 +20%", s => s.ArcherCooldownMult *= 1.2f);
            AddCurse("curse_rot", "朽木", "城墙 25% 概率受到双倍伤害", s => s.WallDamageTakenMult += 0.25f);
            AddCurse("curse_famine", "饥荒", "农田每次收获 -1 金（最低 1）", s => s.FarmYieldBonus -= 1);
            AddCurse("curse_fog", "迷雾", "抽卡选项 -1（最少 2）", s => s.ExtraDraftChoices -= 1);
        }

        private static void AddCurse(string id, string name, string text, Action<RogueStats> apply)
        {
            Add(new UpgradeDef
            {
                Id = id, School = School.Blood, Tier = Tier.Curse, Rarity = Rarity.Epic, MaxStacks = 1, Tag = "☠诅咒",
                Name = name,
                Desc = _ => $"<color=#C77DFF>诅咒：{text}</color>",
                Apply = (s, _) => apply(s),
            });
        }

        public static int MarksmanEvery(int stacks) => stacks switch { <= 0 => 0, 1 => 4, _ => 3 };

        /// <summary>远洋舰队 card text for level <paramref name="n"/> (what this level adds; levels accumulate).</summary>
        private static string FleetDesc(int n)
        {
            string gain;
            if (n <= 1)
                gain = "弓手 +1、村民 +1（村民上不了船，折算为弓手 +1）";
            else if (n == 2)
                gain = "农民 +1、工人 +1";
            else
            {
                var biome = MapUnits.Biome;
                var special = MapUnits.SpecialUnit(biome);
                gain = biome < 0 ? "特殊单位 +1（本图有特殊单位时；上不了船，折算为弓手 +1）、骑士 +1"
                    : special == UnitKind.None ? "骑士 +1（本图没有特殊单位）"
                    : $"特殊单位 +1（{MapUnits.UnitName(special)}上不了船，折算为弓手 +1）、骑士 +1";
            }
            return $"第 {Math.Min(n, 3)} 级，船每级累积多载：{gain}（共 3 级；海上霸主让舰队加成 ×2）";
        }

        private static void AddBlessing(string id, School school, string name, string role, Action<RogueStats> apply)
        {
            Add(new UpgradeDef
            {
                Id = id, School = school, Tier = Tier.Advanced, Rarity = Rarity.Rare, MaxStacks = 1,
                Name = name,
                Desc = _ => $"每天黎明为所有{role}施加对应神像的祝福",
                Apply = (s, _) => apply(s),
                OnAcquire = _ => TechUnlocker.ApplyBlessings(),
            });
        }

        /// <summary>Fills the backpack hotkey placeholders so descriptions follow the keys actually in use.</summary>
        private static string Keys(string text) =>
            text.Replace("{B}", Core.RogueKeys.Label(Core.RogueKeys.BackpackCycle)).Replace("{G}", Core.RogueKeys.Label(Core.RogueKeys.BackpackPlace));

        private static void AddStructure(string id, School school, StructureKind kind, Rarity rarity, string name, string desc)
        {
            Add(new UpgradeDef
            {
                Id = id, School = school, Tier = Tier.Advanced, Rarity = rarity, MaxStacks = 99, Tag = "★特殊建筑",
                Name = name,
                Desc = _ => Keys(desc),
                OnAcquire = _ => { if (kind == StructureKind.Mint) StructureManager.PlaceMintNearCastle(); else StructureManager.AddToBackpack(kind); },
            });
        }

        private static void AddFusion(string id, School a, School b, string name, string desc, Action<RogueStats> apply, Action onAcquire = null, string requires = null)
        {
            Add(new UpgradeDef
            {
                Id = id, School = a, School2 = b, Tier = Tier.Fusion, Rarity = Rarity.Epic, MaxStacks = 1, Requires = requires,
                Name = name,
                Desc = _ => Keys(desc),
                Apply = (s, _) => apply(s),
                OnAcquire = onAcquire == null ? null : _ => onAcquire(),
            });
        }

        private static void AddKing(string id, School school, Tier tier, string name, string desc, Action<RogueStats> apply, string requires = null)
        {
            Add(new UpgradeDef
            {
                Id = id, School = school, Tier = tier, Rarity = Rarity.Epic, MaxStacks = 1, Requires = requires, Tag = "♛王卡",
                Name = name,
                Desc = _ => desc,
                Apply = (s, _) => apply(s),
            });
        }

        public static string SchoolName(School s) => s switch
        {
            School.Treasury => "国库",
            School.Harvest => "丰收",
            School.Hunt => "狩猎",
            School.Archery => "箭雨",
            School.Bulwark => "铁壁",
            School.Knight => "骑士",
            School.Siege => "攻城",
            School.Crown => "王权",
            School.Blood => "血月",
            School.Voyage => "航海",
            _ => "?",
        };

        public static string SchoolLabel(UpgradeDef def) =>
            def.School2.HasValue ? $"{SchoolName(def.School)}+{SchoolName(def.School2.Value)}" : SchoolName(def.School);

        public static string TierName(Tier t) => t switch
        {
            Tier.Basic => "基础",
            Tier.Advanced => "进阶",
            Tier.Fusion => "融合",
            Tier.King => "王卡",
            Tier.KingAdvanced => "进阶王卡",
            Tier.Contract => "契约",
            Tier.Curse => "诅咒",
            _ => "?",
        };

        public static string RarityName(Rarity r) => r switch
        {
            Rarity.Common => "普通",
            Rarity.Rare => "稀有",
            Rarity.Epic => "史诗",
            _ => "?",
        };
    }
}
