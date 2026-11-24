using System;
using System.Collections.Generic;
using System.Linq;
using System.Text;
using KingdomRogue.Core;
using KingdomRogue.Data;
using KingdomRogue.Systems;
using UnityEngine;

namespace KingdomRogue.Run
{
    /// <summary>
    /// 难度管理器 v1.1 (docs/难度管理器.md): crown level 0 = vanilla「非常困难」, levels 1-20 stack rules on top.
    /// Runtime application: <see cref="Tick"/> keeps the current campaign's DifficultyData entry and the EnemyManager fields in sync
    /// with the run's crown level (snapshots of the pristine data are restored when the run/mod/practice mode ends);
    /// health, damage, growth, blood moon and extra waves are done by <see cref="DifficultyHooks"/> and <see cref="DamageHooks"/>
    /// reading the queries below. Never touches CampaignSaveData.difficultyLevel.
    /// </summary>
    internal static class DifficultyManager
    {
        /// <summary>Fallback steps when vanilla has no spread (docs §2.2): health +15%, damage +10% per step, count +10% of the base.</summary>
        public const float HealthPerStep = 0.15f, DamagePerStep = 0.10f, CountFallbackRel = 0.10f;

        private static readonly System.Random Rng = new();

        // ───────────── mode / level queries ─────────────

        private static int _practiceFrame = -1;
        private static bool _practice;

        /// <summary>Peaceful campaign or cfg Difficulty.Practice: no baseline swap, no crown rules, no unlocks, no legacy bonus.</summary>
        public static bool Practice
        {
            get
            {
                if (Time.frameCount == _practiceFrame)
                    return _practice;
                _practiceFrame = Time.frameCount;
                var p = Plugin.Practice != null && Plugin.Practice.Value;
                if (!p && !(Plugin.ForceDifficultyOnPeaceful != null && Plugin.ForceDifficultyOnPeaceful.Value))
                {
                    try { p = CampaignSaveData.current != null && CampaignSaveData.current.difficultyLevel == DifficultyData.DifficultyLevel.Peaceful; }
                    catch { p = false; }
                }
                return _practice = p;
            }
        }

        private static RunState Run => RunManager.Run;

        /// <summary>The difficulty rules are in force: a live run, not practice, mod on.</summary>
        public static bool Active => Plugin.ModEnabled != null && Plugin.ModEnabled.Value && RunManager.HasRun && !Practice;

        /// <summary>Effective crown level (0 in practice mode / without a run).</summary>
        public static int Level => Active ? DifficultyRules.Clamp(Run.CrownLevel) : 0;

        public static CrownEffects Fx => DifficultyRules.For(Level);

        // ───────────── effective values (read by the hooks) ─────────────

        public static bool EliteTonight => Active && Fx.EliteNight && Run != null && (Run.DawnCount + 1) % DifficultyRules.EliteNightEvery == 0;

        private static bool NightNow => RunManager.IsNight;

        /// <summary>Enemy health multiplier at this moment (damage taken by enemies is divided by it). Includes elite night (+2 steps) and the cfg global.</summary>
        public static float EnemyHealthMult
        {
            get
            {
                if (!Active)
                    return 1f;
                var steps = Fx.HealthSteps + (EliteTonight && NightNow ? 2 : 0);
                return (1f + HealthPerStep * steps * Plugin.HealthStepMult.Value) * Plugin.EnemyHealthMult.Value;
            }
        }

        public static float EnemyDamageMult =>
            Active ? (1f + DamagePerStep * Fx.DamageSteps * Plugin.DamageStepMult.Value) * Plugin.EnemyDamageMult.Value : 1f;

        public static float RampMult => Active ? 1f + (Fx.Ramp - 1f) * Plugin.RampStepMult.Value : 1f;

        /// <summary>Blood-moon interval shortening in days (0 = vanilla).</summary>
        public static int BloodMoonDelta => Active ? Fx.BloodMoonSteps * Math.Max(0, Mathf.RoundToInt(Plugin.BloodMoonStepDays.Value)) : 0;

        /// <summary>20 级「双王之夜」: the last island treats every night as a blood moon.</summary>
        public static bool DoubleKingNightHere => Active && Fx.DoubleKingNight && IsFinalIsland();

        public static float PriceSurcharge => Active ? Fx.PriceUp : 0f;
        public static bool RareWeightCut => Active && Fx.RareCut;
        public static int GoldDropCut => Active ? Fx.GoldDropCut : 0;
        public static int KingCapCut => Active ? Fx.KingCapCut : 0;
        public static bool ExtraWaveActive => Active && Fx.ExtraWave;

        /// <summary>Never below 1: used for farm, prey and mint yields (12 级).</summary>
        public static int CutDrop(int amount) => amount > 0 && GoldDropCut > 0 ? Math.Max(1, amount - GoldDropCut) : amount;

        // ───────────── contracts (§5b) ─────────────

        public static float ContractCostMult =>
            (Active ? Fx.ContractTier switch { 1 => 1.25f, >= 2 => 1.5f, _ => 1f } : 1f) * (Plugin.ContractCostMult?.Value ?? 1f); // null-safe: tools/CardExport reads card text outside the game

        public static float ContractGainMult =>
            (Active && Fx.ContractTier >= 3 ? 0.8f : 1f) * (Plugin.ContractGainMult?.Value ?? 1f);

        /// <summary>Dawns between two contracts: 3, or 2 from crown 15.</summary>
        public static int ContractInterval => Active && Fx.ContractTier >= 3 ? 2 : 3;

        public static bool CurseContracts => Active && Fx.ContractTier >= 2;

        // ───────────── start blessing / penalties ─────────────

        public static IEnumerable<string> ActivePenalties =>
            Active && Run != null && Run.CrownLocked ? Run.PenaltyPool.Take(Fx.Penalties) : Enumerable.Empty<string>();

        public static bool HasPenalty(string id) => ActivePenalties.Contains(id);

        public static bool HasBlessing(string id) => Active && Run != null && Run.BlessingId == id;

        /// <summary>熟悉地形: friendly damage +20% until the first blood moon starts.</summary>
        public static float TerrainBonus =>
            HasBlessing(DifficultyRules.BTerrain) && Run.RedMoonsSurvived == 0 && !Run.RedMoonTonight ? 1.2f : 1f;

        /// <summary>First dawn that brings a contract: 1 with 恶魔催债, otherwise one interval in.</summary>
        public static int ContractAnchor => HasPenalty(DifficultyRules.PDebt) ? 1 : ContractInterval;

        /// <summary>Does the contract schedule fire at this dawn count?</summary>
        public static bool ContractDue(int dawnCount)
        {
            var anchor = ContractAnchor;
            return dawnCount >= anchor && (dawnCount - anchor) % ContractInterval == 0;
        }

        public static int RerollSurcharge => HasPenalty(DifficultyRules.PFate) ? 1 : 0;

        /// <summary>不眠之夜: first night enemy count ×1.5.</summary>
        public static bool SleeplessTonight => HasPenalty(DifficultyRules.PSleepless) && Run.DawnCount == 0;

        // ───────────── DifficultyData / EnemyManager application ─────────────

        private sealed class Snap
        {
            public float Dm, Bosses, Crushers, Retal, PortalDef, Event, FallStone, BbbCd;
            public int PortalHp, LevelSize, MaskedHp, Berry;

            public static Snap Of(DifficultyData d) => new()
            {
                Dm = d.difficultyMultiplier, Bosses = d.difficultyMultiplierBosses, Crushers = d.difficultyMultiplierBBBCrushers,
                Retal = d.retaliationMultiplier, PortalDef = d.portalDefenseMultiplier, Event = d.eventMultiplier,
                FallStone = d.FallingStoneToughTrollChance, BbbCd = d.BBBDefenseCooldown,
                PortalHp = d.portalHealthAddition, LevelSize = d.levelSizeAddition, MaskedHp = d.maskedTrollHealthAddition, Berry = d.BerryBushCount,
            };

            public void WriteTo(DifficultyData d)
            {
                d.difficultyMultiplier = Dm; d.difficultyMultiplierBosses = Bosses; d.difficultyMultiplierBBBCrushers = Crushers;
                d.retaliationMultiplier = Retal; d.portalDefenseMultiplier = PortalDef; d.eventMultiplier = Event;
                d.FallingStoneToughTrollChance = FallStone; d.BBBDefenseCooldown = BbbCd;
                d.portalHealthAddition = PortalHp; d.levelSizeAddition = LevelSize; d.maskedTrollHealthAddition = MaskedHp; d.BerryBushCount = Berry;
            }
        }

        private static readonly Dictionary<int, Snap> Snaps = new();
        private static DifficultyData.DifficultyLevel? _patched;
        private static IntPtr _lastEm;
        private static string _lastKey;

        private static bool TryGetData(DifficultyData.DifficultyLevel lvl, out DifficultyData d)
        {
            d = null;
            try
            {
                var dict = BiomeHolder.Inst?.difficultyLevels;
                if (dict == null || !dict.ContainsKey(lvl))
                    return false;
                d = dict[lvl];
                return d != null;
            }
            catch (Exception ex)
            {
                RogueLog.Debug("TryGetData: " + ex.Message);
                return false;
            }
        }

        private static bool EnsureSnaps()
        {
            foreach (DifficultyData.DifficultyLevel lvl in Enum.GetValues(typeof(DifficultyData.DifficultyLevel)))
            {
                if (Snaps.ContainsKey((int)lvl))
                    continue;
                if (!TryGetData(lvl, out var d))
                    return false;
                Snaps[(int)lvl] = Snap.Of(d);
            }
            return true;
        }

        private static Snap VeryHard => Snaps.TryGetValue((int)DifficultyData.DifficultyLevel.VeryHard, out var s) ? s : null;
        private static Snap Hard => Snaps.TryGetValue((int)DifficultyData.DifficultyLevel.Hard, out var s) ? s : null;

        private static float Step(float vh, float hd, float fallbackRel)
        {
            var d = vh - hd;
            return Math.Abs(d) > 1e-4f ? d : vh * fallbackRel;
        }

        /// <summary>vanilla VeryHard value + steps × (VeryHard − Hard); bosses additionally ×1.3 from crown 13.</summary>
        private static float CountValue(int cat, float steps)
        {
            var vh = VeryHard;
            var hd = Hard ?? vh;
            if (vh == null)
                return 1f;
            float b = cat == 0 ? vh.Dm : cat == 1 ? vh.Bosses : vh.Crushers;
            float h = cat == 0 ? hd.Dm : cat == 1 ? hd.Bosses : hd.Crushers;
            var v = b + steps * Step(b, h, CountFallbackRel);
            if (cat == 1 && Fx.BossPlus)
                v *= 1.3f;
            return Math.Max(0f, v);
        }

        private static float TotalCountSteps => Fx.CountSteps * Plugin.CountStepMult.Value;

        public static int CountCategory(EnemyType t) => t switch
        {
            EnemyType.Boss or EnemyType.KillerBoss or EnemyType.BossWithStealer or EnemyType.GauntletBoss => 1,
            EnemyType.Crusher => 2,
            _ => 0,
        };

        /// <summary>Extra count ratio of a night modifier worth <paramref name="extraSteps"/> count steps, relative to the base steps already applied to the EnemyManager.</summary>
        public static float CountRatio(EnemyType type, int extraSteps)
        {
            if (extraSteps <= 0 || VeryHard == null)
                return 1f;
            var cat = CountCategory(type);
            var baseV = CountValue(cat, TotalCountSteps);
            if (baseV <= 1e-4f)
                return 1f;
            return CountValue(cat, TotalCountSteps + extraSteps * Plugin.CountStepMult.Value) / baseV;
        }

        private static string CfgKey() =>
            $"{Plugin.CountStepMult.Value}/{Plugin.HealthStepMult.Value}/{Plugin.DamageStepMult.Value}/{Plugin.RampStepMult.Value}/{Plugin.BloodMoonStepDays.Value}/" +
            $"{Plugin.EnemyHealthMult.Value}/{Plugin.EnemyCountMult.Value}/{Plugin.EnemyDamageMult.Value}";

        /// <summary>Called every frame by the driver (after RunManager.Tick).</summary>
        public static void Tick()
        {
            var want = Plugin.ModEnabled != null && Plugin.ModEnabled.Value && RunManager.HasRun && !Practice && (GameAccess.IsPlaying || GameAccess.InMenu);
            if (!want)
            {
                Restore("not active");
                return;
            }

            DifficultyData.DifficultyLevel cur;
            try { cur = CampaignSaveData.current.difficultyLevel; }
            catch { return; }

            EnemyManager em = null;
            try { em = GameAccess.Mgr?.enemies; } catch { }
            var emPtr = em != null ? em.Pointer : IntPtr.Zero;
            var key = $"{Run.CampaignKey}/{cur}/{Level}/{CfgKey()}";
            if (key == _lastKey && emPtr == _lastEm && _patched == cur)
                return;

            if (!EnsureSnaps())
                return;
            if (_patched.HasValue && _patched.Value != cur)
                Restore("campaign difficulty changed");

            var levelChanged = key != _lastKey;
            ApplyData(cur);
            if (em != null)
                ApplyToEnemyManager(em, cur);
            _lastKey = key;
            _lastEm = emPtr;
            if (levelChanged || emPtr != IntPtr.Zero)
                Dump(levelChanged ? "level/config changed" : "enemy manager (re)loaded");
            DifficultyHooks.OnLevelChanged();
        }

        private static void ApplyData(DifficultyData.DifficultyLevel curLvl)
        {
            if (!TryGetData(curLvl, out var cur) || VeryHard == null)
                return;
            var vh = VeryHard;
            var hd = Hard ?? vh;
            var fx = Fx;
            var n = TotalCountSteps;
            var hs = fx.HealthSteps * Plugin.HealthStepMult.Value;

            cur.difficultyMultiplier = CountValue(0, n);
            cur.difficultyMultiplierBosses = CountValue(1, n);
            cur.difficultyMultiplierBBBCrushers = CountValue(2, n);
            cur.retaliationMultiplier = Math.Max(0f, vh.Retal + n * Step(vh.Retal, hd.Retal, CountFallbackRel));
            cur.portalDefenseMultiplier = Math.Max(0f, vh.PortalDef + n * Step(vh.PortalDef, hd.PortalDef, CountFallbackRel));
            cur.eventMultiplier = Math.Max(0f, vh.Event + n * Step(vh.Event, hd.Event, CountFallbackRel));
            cur.portalHealthAddition = vh.PortalHp + Mathf.RoundToInt(hs * (vh.PortalHp - hd.PortalHp)) + (fx.BossPlus ? 3 : 0);
            cur.maskedTrollHealthAddition = vh.MaskedHp + Mathf.RoundToInt(hs * (vh.MaskedHp - hd.MaskedHp));
            cur.levelSizeAddition = vh.LevelSize;
            cur.BerryBushCount = vh.Berry;
            cur.FallingStoneToughTrollChance = vh.FallStone;
            cur.BBBDefenseCooldown = vh.BbbCd;
            _patched = curLvl;
        }

        private static void ApplyToEnemyManager(EnemyManager em, DifficultyData.DifficultyLevel curLvl)
        {
            if (!TryGetData(curLvl, out var cur))
                return;
            em.difficultyMultiplier = cur.difficultyMultiplier;
            em.difficultyMultiplierBosses = cur.difficultyMultiplierBosses;
            em.difficultyMultiplierBBBCrushers = cur.difficultyMultiplierBBBCrushers;
        }

        /// <summary>Harmony hook: EnemyManager.Awake just copied the (original) values; overwrite them straight away when a run is live.</summary>
        public static void OnEnemyManagerAwake(EnemyManager em)
        {
            try
            {
                if (!Active || em == null || !_patched.HasValue)
                    return;
                ApplyData(_patched.Value);
                ApplyToEnemyManager(em, _patched.Value);
                RogueLog.Info($"[difficulty] EnemyManager.Awake: applied crown={Level} count x{em.difficultyMultiplier:0.##} bosses x{em.difficultyMultiplierBosses:0.##} crushers x{em.difficultyMultiplierBBBCrushers:0.##}");
            }
            catch (Exception ex) { RogueLog.Warn("OnEnemyManagerAwake: " + ex.Message); }
        }

        /// <summary>Writes the pristine snapshot back (run ended, mod off, practice mode, other campaign).</summary>
        public static void Restore(string why)
        {
            if (!_patched.HasValue)
            {
                _lastKey = null;
                return;
            }
            try
            {
                var lvl = _patched.Value;
                if (Snaps.TryGetValue((int)lvl, out var snap) && TryGetData(lvl, out var d))
                {
                    snap.WriteTo(d);
                    try
                    {
                        var em = GameAccess.Mgr?.enemies;
                        if (em != null)
                            ApplyToEnemyManager(em, lvl);
                    }
                    catch { }
                    RogueLog.Info($"[difficulty] restored vanilla {lvl} data ({why})");
                }
            }
            catch (Exception ex) { RogueLog.Warn("Restore difficulty: " + ex.Message); }
            _patched = null;
            _lastKey = null;
            _lastEm = IntPtr.Zero;
            DifficultyHooks.OnLevelChanged();
        }

        // ───────────── flow: crown panel, blessings, penalties ─────────────

        /// <summary>The crown selection panel is on screen (game paused): after the legacy shop, before the first draft.</summary>
        public static bool CrownPanelOpen => RunManager.HasRun && Run.CrownOpen && !Run.LegacyOpen && !RunManager.DebugLegacyPanel;

        /// <summary>Rolls the blessing offer and the penalty pool once (persisted, so reloading does not reroll).</summary>
        public static void PrepareCrownPanel(RunState run)
        {
            if (run.BlessingOffer.Count == 0)
                run.BlessingOffer = DifficultyRules.Blessings.OrderBy(_ => Rng.Next()).Take(3).Select(b => b.Id).ToList();
            if (run.PenaltyPool.Count == 0)
                run.PenaltyPool = DifficultyRules.Penalties.OrderBy(_ => Rng.Next()).Select(p => p.Id).ToList();
        }

        public static bool IsUnlocked(int level) => RunManager.Meta != null && level <= RunManager.Meta.HighestCrown;

        public static List<StartOption> PenaltiesFor(int level)
        {
            var run = Run;
            if (run == null)
                return new List<StartOption>();
            return run.PenaltyPool.Take(DifficultyRules.For(level).Penalties).Select(DifficultyRules.Penalty).Where(p => p != null).ToList();
        }

        /// <summary>Panel confirm: locks the level, then hands out penalties and the chosen blessing exactly once.</summary>
        public static void ConfirmCrown(int level, string blessingId)
        {
            var run = Run;
            if (run == null || !run.CrownOpen)
                return;
            level = DifficultyRules.Clamp(Math.Min(level, RunManager.Meta?.HighestCrown ?? 0));
            run.CrownLevel = level;
            run.CrownLocked = true;
            run.CrownOpen = false;
            run.BlessingId = blessingId ?? "";
            if (RunManager.Meta != null)
            {
                RunManager.Meta.SelectedCrown = level;
                RunStore.SaveMeta(RunManager.Meta);
            }

            var lines = new List<string>();
            if (!run.CrownApplied)
            {
                run.CrownApplied = true;
                foreach (var p in PenaltiesFor(level))
                    ApplyPenalty(run, p.Id, lines);
                var b = DifficultyRules.Blessing(blessingId);
                if (b != null)
                    ApplyBlessing(run, b.Id, lines);
            }
            RunManager.RebuildStats();
            StatApplier.ForceNextTick();
            RunStore.SaveRun(run);
            RogueLog.Info($"[difficulty] crown={level} chosen; blessing={blessingId}; penalties=[{string.Join(",", PenaltiesFor(level).Select(p => p.Id))}]; start effects: {(lines.Count == 0 ? "none" : string.Join("; ", lines))}");
            RunManager.Push($"王冠 {level}：{(lines.Count == 0 ? "没有开局效果" : string.Join("，", lines))}", new Color(1f, 0.85f, 0.3f), 9f);
        }

        private static void ApplyBlessing(RunState run, string id, List<string> lines)
        {
            switch (id)
            {
                case DifficultyRules.BGold:
                    foreach (var p in GameAccess.ActivePlayers())
                        GameAccess.GiveCoins(p, 15);
                    lines.Add("祝福·充盈国库 +15 金币");
                    break;
                case DifficultyRules.BGuard:
                    UnitSpawner.SpawnNearPlayer("Archer", 3);
                    lines.Add("祝福·老练卫队 +3 弓手");
                    break;
                case DifficultyRules.BProphet:
                    run.PendingDrafts++;
                    lines.Add("祝福·先知 +1 次抽卡");
                    break;
                case DifficultyRules.BCraft:
                    lines.Add($"祝福·工匠先行 {UpgradeWalls()} 座城墙升级");
                    break;
                case DifficultyRules.BBeacon:
                    StructureManager.AddToBackpack(StructureKind.Brazier, 1);
                    lines.Add("祝福·随身烽火 背包烽火台 ×1");
                    break;
                case DifficultyRules.BTerrain:
                    lines.Add("祝福·熟悉地形（首个血月前友军伤害 +20%）");
                    break;
            }
        }

        private static void ApplyPenalty(RunState run, string id, List<string> lines)
        {
            switch (id)
            {
                case DifficultyRules.PPurse:
                    var halved = 0;
                    foreach (var p in GameAccess.ActivePlayers())
                        halved += GameAccess.TakeCoins(p, GameAccess.Coins(p) / 2);
                    lines.Add($"惩罚·空空钱袋 -{halved} 金币");
                    break;
                case DifficultyRules.PHesitate:
                    var before = run.PendingDrafts;
                    run.PendingDrafts = Math.Max(1, run.PendingDrafts - 1);
                    lines.Add(run.PendingDrafts < before ? "惩罚·迟疑 -1 次抽卡" : "惩罚·迟疑（已是最少 1 次）");
                    break;
                case DifficultyRules.PFate:
                    lines.Add("惩罚·昂贵命运 重抽费用 +1");
                    break;
                case DifficultyRules.PBarren:
                    lines.Add($"惩罚·荒芜 -{RemoveBeggars(2)} 名流民");
                    break;
                case DifficultyRules.PSleepless:
                    lines.Add("惩罚·不眠之夜 第一晚数量 +50%");
                    break;
                case DifficultyRules.PDebt:
                    lines.Add("惩罚·恶魔催债 第 1 个黎明签契约");
                    break;
            }
        }

        private static int UpgradeWalls()
        {
            var kingdom = GameAccess.Kingdom;
            var done = 0;
            foreach (var w in GameAccess.FindAll<Wall>())
            {
                try
                {
                    var pu = w != null ? w._payableUpgrade : null;
                    if (pu == null || !pu.HasUpgrade())
                        continue;
                    if (kingdom != null && ((pu.requiresStoneTech && !kingdom.StoneBuildingUnlocked) || (pu.requiresIronTech && !kingdom.IronBuildingUnlocked)))
                        continue;
                    pu.UpgradeNow();
                    done++;
                }
                catch (Exception ex) { RogueLog.Warn("UpgradeWalls: " + ex.Message); }
            }
            return done;
        }

        private static int RemoveBeggars(int count)
        {
            var removed = 0;
            foreach (var camp in GameAccess.FindAll<BeggarCamp>())
            {
                if (camp == null || camp._beggars == null)
                    continue;
                var list = new List<Beggar>();
                for (var i = 0; i < camp._beggars.Count; i++)
                    list.Add(camp._beggars[i]);
                foreach (var b in list)
                {
                    if (removed >= count)
                        return removed;
                    if (b == null)
                        continue;
                    try
                    {
                        camp.RemoveBeggar(b);
                        UnityEngine.Object.Destroy(b.gameObject);
                        removed++;
                    }
                    catch (Exception ex) { RogueLog.Warn("RemoveBeggar: " + ex.Message); }
                }
            }
            return removed;
        }

        // ───────────── curses (§5) ─────────────

        public static void OnNewIsland()
        {
            if (Active && Fx.Curses)
                GrantCurse("new island");
        }

        public static void GrantCurse(string why)
        {
            var run = Run;
            if (run == null)
                return;
            var pool = UpgradeCatalog.CurseIds.Where(id => run.Stacks(id) == 0).ToList();
            if (pool.Count == 0)
            {
                RunManager.Push("诅咒已经缠满了你的王国", RunManager.SchoolColor(School.Blood), 6f);
                return;
            }
            var def = UpgradeCatalog.Get(pool[Rng.Next(pool.Count)]);
            run.Picks[def.Id] = 1;
            RunManager.RebuildStats();
            RunManager.Push($"诅咒降临：{def.Name}（{def.Desc(1).Replace("\n", " ")}）", new Color(0.75f, 0.3f, 0.9f), 9f);
            RogueLog.Info($"[difficulty] curse {def.Id} granted ({why})");
            RunManager.MarkDirty();
        }

        // ───────────── unlock progress (§4) ─────────────

        /// <summary>Campaign won (Game.DefeatGreed): count the win and unlock the next level. Practice mode counts nothing.</summary>
        public static string OnCampaignWon()
        {
            var meta = RunManager.Meta;
            if (meta == null || Run == null)
                return "";
            if (Practice)
                return "练习模式：不计入王冠解锁";
            var level = DifficultyRules.Clamp(Run.CrownLevel);
            var key = level.ToString();
            meta.CrownWins[key] = (meta.CrownWins.TryGetValue(key, out var n) ? n : 0) + 1;
            var text = $"在王冠 {level} 级通关（累计 {meta.CrownWins[key]} 次）";
            if (level >= meta.HighestCrown && meta.HighestCrown < DifficultyRules.MaxLevel)
            {
                meta.HighestCrown = level + 1;
                text += $"，解锁王冠 {meta.HighestCrown} 级！";
            }
            RunStore.SaveMeta(meta);
            RogueLog.Info($"[difficulty] campaign won at crown={level}; highest unlocked={meta.HighestCrown}; wins={string.Join(",", meta.CrownWins.Select(kv => kv.Key + ":" + kv.Value))}");
            return text;
        }

        // ───────────── debug ─────────────

        public static void DebugSetLevel(int delta)
        {
            var run = Run;
            if (run == null)
                return;
            if (run.CrownOpen)
            {
                RunManager.Push("调试：王冠选择面板打开中，请先在面板里确认", Color.cyan);
                return;
            }
            if (Practice)
                RunManager.Push("调试：练习模式下王冠规则不生效（等级仍会被记录）", Color.cyan);
            PrepareCrownPanel(run);
            run.CrownLevel = DifficultyRules.Clamp(run.CrownLevel + delta);
            run.CrownLocked = true;
            RunManager.RebuildStats();
            StatApplier.ForceNextTick();
            RunManager.MarkDirty();
            RunManager.Push($"调试：王冠等级 → {run.CrownLevel}（开局祝福/惩罚的一次性效果不会重新发放）", Color.cyan);
            RogueLog.Info($"[difficulty] debug crown level -> {run.CrownLevel}");
        }

        public static void DebugUnlockAll()
        {
            var meta = RunManager.Meta;
            if (meta == null)
                return;
            meta.HighestCrown = DifficultyRules.MaxLevel;
            RunStore.SaveMeta(meta);
            RunManager.Push("调试：已解锁全部王冠等级", Color.cyan);
            RogueLog.Info("[difficulty] debug unlocked all crown levels");
        }

        public static void Dump(string why)
        {
            if (!RunManager.HasRun)
            {
                RogueLog.Info("[difficulty] no run");
                return;
            }
            var fx = Fx;
            var sb = new StringBuilder();
            sb.Append($"[difficulty] crown={Level} applied ({why}): practice={Practice} active={Active} " +
                      $"count x{(VeryHard != null ? CountValue(0, TotalCountSteps) : 0f):0.00} (steps {fx.CountSteps}) hp x{EnemyHealthMult:0.00} (steps {fx.HealthSteps}{(EliteTonight ? ", elite tonight +2" : "")}) " +
                      $"dmg x{EnemyDamageMult:0.00} (steps {fx.DamageSteps}) ramp x{RampMult:0.00} bloodMoonDelta -{BloodMoonDelta}d eliteNight={(fx.EliteNight ? "every " + DifficultyRules.EliteNightEvery : "off")} " +
                      $"night={RunManager.IsNight} red={RunManager.IsRedMoon} dawn={Run.DawnCount}");
            try
            {
                var em = GameAccess.Mgr?.enemies;
                if (em != null)
                    sb.Append($"\n[difficulty]   EnemyManager difficultyMultiplier={em.difficultyMultiplier:0.00} bosses={em.difficultyMultiplierBosses:0.00} crushers={em.difficultyMultiplierBBBCrushers:0.00}");
                if (_patched.HasValue && TryGetData(_patched.Value, out var d))
                    sb.Append($"\n[difficulty]   DifficultyData[{_patched.Value}] retaliation={d.retaliationMultiplier:0.00} portalDefense={d.portalDefenseMultiplier:0.00} event={d.eventMultiplier:0.00} " +
                              $"portalHp+{d.portalHealthAddition} maskedTrollHp+{d.maskedTrollHealthAddition} levelSize+{d.levelSizeAddition} bbbCooldown={d.BBBDefenseCooldown:0}");
                var vh = VeryHard;
                var hd = Hard;
                if (vh != null && hd != null)
                    sb.Append($"\n[difficulty]   vanilla step (VeryHard-Hard): count {vh.Dm - hd.Dm:+0.00;-0.00} bosses {vh.Bosses - hd.Bosses:+0.00;-0.00} crushers {vh.Crushers - hd.Crushers:+0.00;-0.00} " +
                              $"retaliation {vh.Retal - hd.Retal:+0.00;-0.00} portalDefense {vh.PortalDef - hd.PortalDef:+0.00;-0.00} portalHp {vh.PortalHp - hd.PortalHp:+0;-0}");
            }
            catch (Exception ex) { sb.Append("\n[difficulty]   (read failed: " + ex.Message + ")"); }
            sb.Append($"\n[difficulty]   price+{PriceSurcharge:P0} rareCut={RareWeightCut} curses={Fx.Curses} goldDropCut={GoldDropCut} kingCapCut={KingCapCut} boss+30%={fx.BossPlus} extraWave={ExtraWaveActive} doubleKingNight={DoubleKingNightHere}");
            sb.Append($"\n[difficulty]   contracts: cost x{ContractCostMult:0.##} gain x{ContractGainMult:0.##} every {ContractInterval} dawns (first at dawn {ContractAnchor}) cursePacts={CurseContracts}");
            sb.Append($"\n[difficulty]   blessing={Run.BlessingId} penalties=[{string.Join(",", ActivePenalties)}] pool=[{string.Join(",", Run.PenaltyPool)}] terrainBonus x{TerrainBonus:0.#} locked={Run.CrownLocked}");
            RogueLog.Info(sb.ToString());
            DifficultyHooks.DumpBloodMoons();
        }

        // ───────────── text for HUD / details ─────────────

        public static string HudText()
        {
            if (!RunManager.HasRun)
                return "";
            if (Practice)
                return "<color=#9E9E9E>练习</color>";
            return $"<color=#FFB74D>王冠 {Level}</color>";
        }

        /// <summary>Cumulative numbers of a level for the panel / F6: count, hp, damage, growth, blood moon.</summary>
        public static string StepSummary(int level)
        {
            var fx = DifficultyRules.For(level);
            var bm = fx.BloodMoonSteps * Math.Max(0, Mathf.RoundToInt(Plugin.BloodMoonStepDays.Value));
            return $"数量 +{fx.CountSteps} 档　血量 +{fx.HealthSteps} 档　攻击 +{fx.DamageSteps} 档　成长 ×{1f + (fx.Ramp - 1f) * Plugin.RampStepMult.Value:0.##}　血月间隔 -{bm} 天　开局惩罚 {fx.Penalties} 项";
        }

        public static List<string> DetailLines()
        {
            var lines = new List<string>();
            var run = Run;
            if (run == null)
                return lines;
            var meta = RunManager.Meta;
            if (Practice)
            {
                lines.Add("<b>王冠</b>：练习模式（和平存档或 cfg Practice）——不替换难度、不应用王冠规则、不计入解锁与传承加成");
                return lines;
            }
            var fx = Fx;
            lines.Add($"<b><color=#FFB74D>王冠 {Level} 级</color></b>　已解锁到 {meta?.HighestCrown ?? 0} 级　传承点加成 ×{CrownLevel.LegacyBonusTenths / 10f:0.0#}" + (run.CrownLocked ? "" : "（尚未选择）"));
            lines.Add($"      <color=#9E9E9E>{StepSummary(Level)}</color>");
            var em = GameAccess.Mgr?.enemies;
            lines.Add($"      <color=#9E9E9E>实际：数量倍率 {(em != null ? em.difficultyMultiplier : 0f):0.00}（Boss {(em != null ? em.difficultyMultiplierBosses : 0f):0.00}）　血量 ×{EnemyHealthMult:0.00}　攻击 ×{EnemyDamageMult:0.00}　成长 ×{RampMult:0.00}　血月间隔 -{BloodMoonDelta} 天（对照 docs/调研/难度数据调研.md §6）</color>");
            foreach (var r in DifficultyRules.UpTo(Level).Where(r => r.Level > 0))
                lines.Add($"  <color={(r.Kind == RuleKind.Minor ? "#BDBDBD" : "#FF9E40")}>{r.Level} 级 {r.Name}：{r.Text}</color>");
            var b = DifficultyRules.Blessing(run.BlessingId);
            if (b != null)
                lines.Add($"  <color=#7CE08A>开局祝福：{b.Name}（{b.Desc}）</color>");
            foreach (var id in ActivePenalties)
            {
                var p = DifficultyRules.Penalty(id);
                if (p != null)
                    lines.Add($"  <color=#FF6B6B>开局惩罚：{p.Name}（{p.Desc}）</color>");
            }
            lines.Add($"  <color=#9E9E9E>契约：代价 ×{ContractCostMult:0.##}　好处 ×{ContractGainMult:0.##}　每 {ContractInterval} 个黎明一份（第一份在第 {ContractAnchor} 个黎明）</color>");
            if (EliteTonight)
                lines.Add("  <color=#FF9E40>今晚是精英之夜：数量 +1 档、血量 +2 档</color>");
            return lines;
        }

        // ───────────── helpers ─────────────

        /// <summary>The current island is the campaign's last (heuristic: CurrentLand >= MaxIslands - 1; the 20 级 night rule and the win rule use it).</summary>
        public static bool IsFinalIsland()
        {
            try
            {
                var c = CampaignSaveData.current;
                return c != null && c.CurrentLand >= c.MaxIslands - 1;
            }
            catch { return false; }
        }
    }
}
