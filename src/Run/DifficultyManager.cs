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
    /// 难度管理器 v2 (docs/难度管理器.md §0): crown level 0 = vanilla「非常困难」, levels 1-15 stack rules on top,
    /// and only from the dawn count cfg Difficulty.ActivateAfterDay on (J8) — before that the run plays at level 0 (<see cref="EffectiveLevel"/>).
    /// Runtime application: <see cref="Tick"/> keeps the current campaign's DifficultyData entry and the EnemyManager fields in sync
    /// with the effective crown level (snapshots of the pristine data are restored when the run/mod/practice mode ends);
    /// health, speed, growth, blood moon, cave spawns and economy cuts are done by <see cref="DifficultyHooks"/> (and <see cref="DamageHooks"/>
    /// for the legacy damage rules) reading the queries below. Never touches CampaignSaveData.difficultyLevel.
    /// </summary>
    internal static class DifficultyManager
    {
        /// <summary>Legacy steps: health +15% (elite night), damage +10% per step; count step = VeryHard − Hard, or +10% of the base without a spread.</summary>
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

        /// <summary>Crown level chosen for this run (0 in practice mode / without a run). HUD, legacy bonus and unlocks use it; the rules use <see cref="EffectiveLevel"/>.</summary>
        public static int Level => Active ? DifficultyRules.Clamp(Run.CrownLevel) : 0;

        // ───────────── J8: the crown weighs in only after the first days ─────────────

        public static int ActivateAfterDay => Math.Max(0, DifficultyConfig.ActivateAfterDay?.Value ?? 0);

        /// <summary>The crown rules are in force: a live run and at least ActivateAfterDay dawns survived (day ActivateAfterDay + 1 onwards).</summary>
        public static bool CrownInForce => Active && Run != null && Run.DawnCount >= ActivateAfterDay;

        /// <summary>Level the rules are applied at right now: the chosen level once in force, 0 (vanilla 非常困难) before.</summary>
        public static int EffectiveLevel => CrownInForce ? Level : 0;

        public static CrownEffects Fx => DifficultyRules.For(EffectiveLevel);

        // ───────────── effective values (read by the hooks) ─────────────

        public static bool EliteTonight => Active && DifficultyConfig.LegacyEliteNight.Value && Fx.LegacyEliteNight && Run != null && (Run.DawnCount + 1) % DifficultyRules.EliteNightEvery == 0;

        private static bool NightNow => RunManager.IsNight;

        /// <summary>Enemy damage-taken divisor: legacy elite night (+2 steps) and the cfg global. The crown health rule is the flat <see cref="HealthBonus"/>.</summary>
        public static float EnemyHealthMult
        {
            get
            {
                if (!Active)
                    return 1f;
                var steps = EliteTonight && NightNow ? 2 : 0;
                return (1f + HealthPerStep * steps * Plugin.HealthStepMult.Value) * Plugin.EnemyHealthMult.Value;
            }
        }

        /// <summary>Hit points added to every spawned enemy except bosses and crushers (3 级 +1, 12 级 +2).</summary>
        public static int HealthBonus => Active ? Mathf.RoundToInt(DifficultyConfig.Tier(DifficultyConfig.HealthBonus, Fx.HealthTier)) : 0;

        /// <summary>Enemy walking speed multiplier (6 级 ×1.1, 15 级 ×1.2).</summary>
        public static float SpeedMult => Active ? 1f + Math.Max(0f, DifficultyConfig.Tier(DifficultyConfig.SpeedPct, Fx.SpeedTier)) : 1f;

        public static int LegacyDamageSteps => Active && DifficultyConfig.LegacyAttack.Value ? Fx.LegacyDamageSteps : 0;

        public static float EnemyDamageMult =>
            Active ? (1f + DamagePerStep * LegacyDamageSteps * Plugin.DamageStepMult.Value) * Plugin.EnemyDamageMult.Value : 1f;

        /// <summary>成长速度: targetDay × this (1 + 4% per level).</summary>
        public static float RampMult => Active ? 1f + DifficultyConfig.GrowthPerLevel.Value * EffectiveLevel * Plugin.RampStepMult.Value : 1f;

        public static int GrowthMaxDay => Math.Max(1, DifficultyConfig.GrowthMaxDay.Value);

        /// <summary>Blood-moon interval shortening in days (0 = vanilla).</summary>
        public static int BloodMoonDelta => Active ? Fx.BloodMoonSteps * Math.Max(0, DifficultyConfig.BloodMoonDaysPerStep.Value) : 0;

        public static int BloodMoonMinInterval => Math.Max(1, DifficultyConfig.BloodMoonMinInterval.Value);

        /// <summary>旧「双王之夜」: the last island treats every night as a blood moon.</summary>
        public static bool DoubleKingNightHere => Active && DifficultyConfig.LegacyDoubleKingNight.Value && Fx.LegacyDoubleKingNight && IsFinalIsland();

        public static float CountPct => Active ? Math.Max(-0.9f, DifficultyConfig.Tier(DifficultyConfig.CountPct, Fx.CountTier)) : 0f;
        public static float PriceSurcharge => Active ? DifficultyConfig.Tier(DifficultyConfig.PricePct, Fx.PriceTier) : 0f;
        public static bool RareWeightCut => Active && DifficultyConfig.LegacyRareCut.Value && Fx.LegacyRareCut;
        public static int KingCapCut => Active && DifficultyConfig.LegacyKingCap.Value ? Fx.LegacyKingCapCut : 0;
        public static bool ExtraWaveActive => Active && DifficultyConfig.LegacyExtraWave.Value && Fx.LegacyExtraWave;
        public static bool BossPlus => Active && DifficultyConfig.LegacyBossPlus.Value && Fx.LegacyBossPlus;
        public static int BloodMoonCountSteps => Active && DifficultyConfig.LegacyBloodMoonCount.Value ? Fx.LegacyBloodMoonCountSteps : 0;

        /// <summary>经济收益削减比例（5 级 15%，13 级 30%）。</summary>
        public static float EconomyCut => Active ? Mathf.Clamp(DifficultyConfig.Tier(DifficultyConfig.EconomyCut, Fx.EconomyTier), 0f, 0.95f) : 0f;

        /// <summary>Farm, prey, mint and merchant yields: every coin is withheld with probability <see cref="EconomyCut"/>, at least 1 is kept.</summary>
        public static int CutDrop(int amount)
        {
            var cut = EconomyCut;
            if (amount <= 1 || cut <= 0f)
                return amount;
            var kept = 0;
            for (var i = 0; i < amount; i++)
                if (Rng.NextDouble() >= cut)
                    kept++;
            return Math.Max(1, kept);
        }

        /// <summary>Interest is scaled directly (×0.85 / ×0.7), never to 0.</summary>
        public static int CutInterest(int amount)
        {
            var cut = EconomyCut;
            return amount > 0 && cut > 0f ? Math.Max(1, Mathf.RoundToInt(amount * (1f - cut))) : amount;
        }

        /// <summary>Single-coin roll (merchant drops one coin per call): true = withhold this coin.</summary>
        public static bool WithholdCoin()
        {
            var cut = EconomyCut;
            return cut > 0f && Rng.NextDouble() < cut;
        }

        // ───────────── 巢穴: cave spawns upgraded while a cave is being bombed ─────────────

        public static float CaveStrongChance => Active ? Mathf.Clamp01(DifficultyConfig.Tier(DifficultyConfig.CaveStrongChance, Fx.CaveTier)) : 0f;
        public static float CaveTopChance => Active && Fx.CaveTier >= 2 ? Mathf.Clamp01(DifficultyConfig.CaveTopChance.Value) : 0f;

        /// <summary>Rolls one cave spawn: 0 = keep, 1 = strong (精英), 2 = strongest tier.</summary>
        public static int RollCaveUpgrade()
        {
            var top = CaveTopChance;
            var strong = CaveStrongChance;
            if (top <= 0f && strong <= 0f)
                return 0;
            var r = Rng.NextDouble();
            if (r < top)
                return 2;
            return r < top + strong ? 1 : 0;
        }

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
            Active && Run != null && Run.CrownLocked ? Run.PenaltyPool.Take(DifficultyRules.For(Level).Penalties) : Enumerable.Empty<string>();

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

        /// <summary>vanilla VeryHard value × (1 + crown count %) + night steps × (VeryHard − Hard); bosses ×1.3 with the legacy boss rule.</summary>
        private static float CountValue(int cat, float steps)
        {
            var vh = VeryHard;
            var hd = Hard ?? vh;
            if (vh == null)
                return 1f;
            float b = cat == 0 ? vh.Dm : cat == 1 ? vh.Bosses : vh.Crushers;
            float h = cat == 0 ? hd.Dm : cat == 1 ? hd.Bosses : hd.Crushers;
            var v = b * (1f + CountPct) + steps * Step(b, h, CountFallbackRel);
            if (cat == 1 && BossPlus)
                v *= 1.3f;
            return Math.Max(0f, v);
        }

        /// <summary>The crown count rule is a percentage now; steps only come from night modifiers (legacy elite night / blood-moon count).</summary>
        private const float TotalCountSteps = 0f;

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
            $"{Plugin.CountStepMult.Value}/{Plugin.HealthStepMult.Value}/{Plugin.DamageStepMult.Value}/{Plugin.RampStepMult.Value}/" +
            $"{Plugin.EnemyHealthMult.Value}/{Plugin.EnemyCountMult.Value}/{Plugin.EnemyDamageMult.Value}/" +
            $"{DifficultyConfig.CountPct.Value}/{DifficultyConfig.BloodMoonDaysPerStep.Value}/{DifficultyConfig.BloodMoonMinInterval.Value}/{DifficultyConfig.GrowthPerLevel.Value}/" +
            $"{DifficultyConfig.LegacyBossPlus.Value}/{DifficultyConfig.LegacyDoubleKingNight.Value}/{DifficultyConfig.ActivateAfterDay.Value}";

        private static string _forceRun;
        private static bool _forceLast;

        /// <summary>J8: announces the moment the crown rules come into force. A freshly loaded run only takes a baseline, so reloading never re-announces.</summary>
        private static void CheckActivation()
        {
            var key = $"{Run.CampaignKey}/{Run.CrownLevel}";
            var now = CrownInForce;
            if (key != _forceRun)
            {
                _forceRun = key;
                _forceLast = now;
                return;
            }
            if (now == _forceLast)
                return;
            _forceLast = now;
            if (!now)
                return;
            var day = GameAccess.Director?.TotalDaysInReign ?? -1;
            RogueLog.Info($"[difficulty] crown pressure: level {Level} in force from dawn {Run.DawnCount} (ActivateAfterDay={ActivateAfterDay}, reign day {day})");
            if (Level > 0)
                RunManager.Push($"王冠的重压降临：难度 {Level} 级生效", new Color(1f, 0.55f, 0.25f), 9f);
        }

        /// <summary>Called every frame by the driver (after RunManager.Tick).</summary>
        public static void Tick()
        {
            DifficultyHooks.ResetCaveScope();
            var want = Plugin.ModEnabled != null && Plugin.ModEnabled.Value && RunManager.HasRun && !Practice && (GameAccess.IsPlaying || GameAccess.InMenu);
            if (!want)
            {
                _forceRun = null;
                Restore("not active");
                return;
            }
            CheckActivation();

            DifficultyData.DifficultyLevel cur;
            try { cur = CampaignSaveData.current.difficultyLevel; }
            catch { return; }

            EnemyManager em = null;
            try { em = GameAccess.Mgr?.enemies; } catch { }
            var emPtr = em != null ? em.Pointer : IntPtr.Zero;
            var key = $"{Run.CampaignKey}/{cur}/{EffectiveLevel}/{CfgKey()}";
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

            cur.difficultyMultiplier = CountValue(0, TotalCountSteps);
            cur.difficultyMultiplierBosses = CountValue(1, TotalCountSteps);
            cur.difficultyMultiplierBBBCrushers = CountValue(2, TotalCountSteps);
            cur.retaliationMultiplier = vh.Retal;
            cur.portalDefenseMultiplier = vh.PortalDef;
            cur.eventMultiplier = vh.Event;
            cur.portalHealthAddition = vh.PortalHp + (BossPlus ? 3 : 0);
            cur.maskedTrollHealthAddition = vh.MaskedHp;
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
                DifficultyHooks.OnEnemyManagerAwake();
                RogueLog.Info($"[difficulty] EnemyManager.Awake: applied crown={Level} effective={EffectiveLevel} count x{em.difficultyMultiplier:0.##} bosses x{em.difficultyMultiplierBosses:0.##} crushers x{em.difficultyMultiplierBBBCrushers:0.##}");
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

        /// <summary>K14: cfg Difficulty.UnlockAllCrowns or debug mode (Insert) make every level selectable without touching meta.HighestCrown.</summary>
        public static bool TestUnlockAll =>
            DifficultyConfig.UnlockAllCrowns?.Value == true || Plugin.DebugHotkeys?.Value == true;

        /// <summary>Highest level the crown panel lets the player pick: the real unlock, or 15 in test mode.</summary>
        public static int SelectableHighest =>
            TestUnlockAll ? DifficultyRules.MaxLevel : Math.Min(DifficultyRules.MaxLevel, Math.Max(0, RunManager.Meta?.HighestCrown ?? 0));

        public static bool IsUnlocked(int level) => RunManager.Meta != null && level <= SelectableHighest;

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
            level = DifficultyRules.Clamp(Math.Min(level, SelectableHighest));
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
            RogueLog.Info($"[difficulty] crown={level} chosen (selectable 0-{SelectableHighest}, real unlock {RunManager.Meta?.HighestCrown ?? 0}{(TestUnlockAll ? ", test unlock-all" : "")}); blessing={blessingId}; penalties=[{string.Join(",", PenaltiesFor(level).Select(p => p.Id))}]; start effects: {(lines.Count == 0 ? "none" : string.Join("; ", lines))}");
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
            if (level > meta.HighestCrown)
            {
                RogueLog.Info($"[difficulty] campaign won at crown={level} (above the real unlock {meta.HighestCrown}, picked via UnlockAllCrowns/debug): meta unchanged");
                return $"在王冠 {level} 级通关（测试解锁的等级，不计入解锁进度）";
            }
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

        /// <summary>Cumulative numbers of one crown level, from the tier table and cfg (panel, F6, dumps).</summary>
        internal readonly struct LevelNumbers
        {
            public readonly int Level, Penalties, Health, BloodMoonDays, ContractTier;
            public readonly float Growth, Count, Price, Speed, Economy, CaveStrong, CaveTop;
            public readonly bool Curses;

            public LevelNumbers(int level)
            {
                var fx = DifficultyRules.For(level);
                Level = fx.Level;
                Penalties = fx.Penalties;
                Health = Mathf.RoundToInt(DifficultyConfig.Tier(DifficultyConfig.HealthBonus, fx.HealthTier));
                BloodMoonDays = fx.BloodMoonSteps * Math.Max(0, DifficultyConfig.BloodMoonDaysPerStep.Value);
                ContractTier = fx.ContractTier;
                Growth = 1f + DifficultyConfig.GrowthPerLevel.Value * fx.Level * Plugin.RampStepMult.Value;
                Count = DifficultyConfig.Tier(DifficultyConfig.CountPct, fx.CountTier);
                Price = DifficultyConfig.Tier(DifficultyConfig.PricePct, fx.PriceTier);
                Speed = DifficultyConfig.Tier(DifficultyConfig.SpeedPct, fx.SpeedTier);
                Economy = DifficultyConfig.Tier(DifficultyConfig.EconomyCut, fx.EconomyTier);
                CaveStrong = DifficultyConfig.Tier(DifficultyConfig.CaveStrongChance, fx.CaveTier);
                CaveTop = fx.CaveTier >= 2 ? DifficultyConfig.CaveTopChance.Value : 0f;
                Curses = fx.Curses;
            }

            public string Log() =>
                $"L{Level}: growth x{Growth:0.00} count +{Count:P0} price +{Price:P0} hp +{Health} speed +{Speed:P0} bloodMoon -{BloodMoonDays}d economy -{Economy:P0} " +
                $"cave strong {CaveStrong:P0} top {CaveTop:P0} penalties {Penalties} curses={Curses} contractTier {ContractTier}";
        }

        public static void Dump(string why)
        {
            if (!RunManager.HasRun)
            {
                RogueLog.Info("[difficulty] no run");
                return;
            }
            var sb = new StringBuilder();
            var dir = GameAccess.Director;
            var reignDay = -1;
            try { reignDay = dir != null ? dir.TotalDaysInReign : -1; } catch { }
            sb.Append($"[difficulty] crown={Level} effective={EffectiveLevel} ({why}): practice={Practice} active={Active} " +
                      $"inForce={CrownInForce} (dawn {Run.DawnCount}, reign day {reignDay}, activates after dawn {ActivateAfterDay} = day {ActivateAfterDay + 1}) " +
                      $"night={RunManager.IsNight} red={RunManager.IsRedMoon}");
            sb.Append($"\n[difficulty]   now: growth x{RampMult:0.00} (maxDay {GrowthMaxDay}) count +{CountPct:P0} -> x{(VeryHard != null ? CountValue(0, TotalCountSteps) : 0f):0.00} price +{PriceSurcharge:P0} " +
                      $"hp +{HealthBonus} speed x{SpeedMult:0.00} bloodMoonDelta -{BloodMoonDelta}d (min {BloodMoonMinInterval}) economy -{EconomyCut:P0} " +
                      $"cave strong {CaveStrongChance:P0} top {CaveTopChance:P0} curses={Fx.Curses}");
            try
            {
                var em = GameAccess.Mgr?.enemies;
                if (em != null)
                    sb.Append($"\n[difficulty]   EnemyManager difficultyMultiplier={em.difficultyMultiplier:0.00} bosses={em.difficultyMultiplierBosses:0.00} crushers={em.difficultyMultiplierBBBCrushers:0.00}");
                if (_patched.HasValue && TryGetData(_patched.Value, out var d))
                    sb.Append($"\n[difficulty]   DifficultyData[{_patched.Value}] retaliation={d.retaliationMultiplier:0.00} portalDefense={d.portalDefenseMultiplier:0.00} event={d.eventMultiplier:0.00} " +
                              $"portalHp+{d.portalHealthAddition} maskedTrollHp+{d.maskedTrollHealthAddition} levelSize+{d.levelSizeAddition} bbbCooldown={d.BBBDefenseCooldown:0}");
            }
            catch (Exception ex) { sb.Append("\n[difficulty]   (read failed: " + ex.Message + ")"); }
            sb.Append($"\n[difficulty]   legacy (cfg Legacy*): dmg x{EnemyDamageMult:0.00} (steps {LegacyDamageSteps}) hpDivisor x{EnemyHealthMult:0.00} eliteTonight={EliteTonight} rareCut={RareWeightCut} " +
                      $"kingCapCut={KingCapCut} boss+30%={BossPlus} extraWave={ExtraWaveActive} doubleKingNight={DoubleKingNightHere} redMoonCountSteps={BloodMoonCountSteps}");
            sb.Append($"\n[difficulty]   contracts: cost x{ContractCostMult:0.##} gain x{ContractGainMult:0.##} every {ContractInterval} dawns (first at dawn {ContractAnchor}) cursePacts={CurseContracts}");
            sb.Append($"\n[difficulty]   blessing={Run.BlessingId} penalties=[{string.Join(",", ActivePenalties)}] pool=[{string.Join(",", Run.PenaltyPool)}] terrainBonus x{TerrainBonus:0.#} locked={Run.CrownLocked}");
            sb.Append("\n[difficulty]   table: " + string.Join(" | ", new[] { 0, 3, 6, 9, 12, 15 }.Select(l => new LevelNumbers(l).Log())));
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
            if (Level > 0 && !CrownInForce)
                return $"<color=#FFB74D>王冠 {Level}</color><color=#9E9E9E>（第 {ActivateAfterDay + 1} 天生效）</color>";
            return $"<color=#FFB74D>王冠 {Level}</color>";
        }

        /// <summary>Cumulative numbers of a level for the panel / F6.</summary>
        public static string StepSummary(int level)
        {
            var n = new LevelNumbers(level);
            var parts = new List<string> { $"成长 ×{n.Growth:0.00}" };
            if (n.Count > 0f) parts.Add($"数量 +{n.Count:P0}");
            if (n.Price > 0f) parts.Add($"价格 +{n.Price:P0}");
            if (n.Health > 0) parts.Add($"血量 +{n.Health}");
            if (n.Speed > 0f) parts.Add($"移速 +{n.Speed:P0}");
            if (n.BloodMoonDays > 0) parts.Add($"血月 −{n.BloodMoonDays} 天");
            if (n.Economy > 0f) parts.Add($"收益 −{n.Economy:P0}");
            if (n.CaveStrong > 0f || n.CaveTop > 0f) parts.Add($"巢穴 强力怪 {n.CaveStrong:P0}" + (n.CaveTop > 0f ? $"/最强 {n.CaveTop:P0}" : ""));
            if (n.Penalties > 0) parts.Add($"惩罚 {n.Penalties} 项");
            if (n.Curses) parts.Add("诅咒卡");
            if (n.ContractTier > 0) parts.Add($"契约 {n.ContractTier} 档");
            return string.Join("　", parts);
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
            lines.Add($"<b><color=#FFB74D>王冠 {Level} 级</color></b>　已解锁到 {meta?.HighestCrown ?? 0} 级{(TestUnlockAll ? "<color=#FF80AB>（测试：全部解锁）</color>" : "")}　传承点加成 ×{CrownLevel.LegacyBonusTenths / 10f:0.0#}" + (run.CrownLocked ? "" : "（尚未选择）"));
            lines.Add(CrownInForce
                ? $"      <color=#FF9E40>已生效（第 {ActivateAfterDay} 个黎明起；当前第 {run.DawnCount} 个黎明）</color>"
                : $"      <color=#7CE08A>尚未生效：前 {ActivateAfterDay} 天按 0 级（原版非常困难），第 {ActivateAfterDay + 1} 天黎明起生效（当前第 {run.DawnCount} 个黎明）</color>");
            lines.Add($"      <color=#9E9E9E>本级累计：{StepSummary(Level)}</color>");
            var em = GameAccess.Mgr?.enemies;
            lines.Add($"      <color=#9E9E9E>实际：数量倍率 {(em != null ? em.difficultyMultiplier : 0f):0.00}（Boss {(em != null ? em.difficultyMultiplierBosses : 0f):0.00}）　成长 ×{RampMult:0.00}　血量 +{HealthBonus}　移速 ×{SpeedMult:0.00}　价格 +{PriceSurcharge:P0}　血月间隔 −{BloodMoonDelta} 天　金币收益 −{EconomyCut:P0}</color>");
            foreach (var r in DifficultyRules.UpTo(Level).Where(r => r.Level > 0))
            {
                var color = r.Kind == RuleKind.Minor ? "#BDBDBD" : r.Kind == RuleKind.Major ? "#FF9E40" : "#FF5252";
                lines.Add($"  <color={color}>{r.Level} 级{(DifficultyRules.IsBigStep(r.Level) ? "【大提升】" : "")} {r.Name}：{r.Text}</color>");
            }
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
