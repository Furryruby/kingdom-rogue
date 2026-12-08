using System;
using System.Collections.Generic;
using System.Linq;
using System.Text;
using KingdomRogue.Core;
using KingdomRogue.Systems;
using UnityEngine;

namespace KingdomRogue.Run
{
    /// <summary>
    /// 难度管理器 v4 (docs/需求_v4_游戏性改动.md K10/K11): crown level 0 = vanilla「非常困难」, levels 1-15 weaken our economy, units and walls
    /// (enemy count / speed / blood moons are left to the negative effects, K8/K9), plus monster growth +2% per level (K31).
    /// Rules only apply from the dawn count cfg Difficulty.ActivateAfterDay on (J8) — before that the run plays at level 0 (<see cref="EffectiveLevel"/>),
    /// except the lines picked as start penalties, which apply from day 1 (<see cref="TierNow"/>).
    /// Runtime application: <see cref="Tick"/> keeps the current campaign's DifficultyData entry and the EnemyManager fields at the VeryHard baseline
    /// (snapshots of the pristine data are restored when the run/mod/practice mode ends); the table lines are applied by <see cref="DifficultyHooks"/>
    /// (growth, enemy health, cave spawns, farms, unit speed), <see cref="StatApplier"/> (attack speed, prices, wall/knight health) and
    /// <see cref="EconomyEffects"/> (coin vanish), all reading the queries below. Never touches CampaignSaveData.difficultyLevel.
    /// </summary>
    internal static class DifficultyManager
    {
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

        /// <summary>Days ActivateAfterDay+1 through ActivateAfterDay+5 apply half of every crown line. The next dawn is full.</summary>
        public static float EffectScale
        {
            get
            {
                if (!CrownInForce)
                    return 0f;
                return Run.DawnCount < ActivateAfterDay + 5 ? 0.5f : 1f;
            }
        }

        public static bool HalfCrown => CrownInForce && EffectScale < 1f;

        /// <summary>Level the rules are applied at right now: the chosen level once in force, 0 (vanilla 非常困难) before.</summary>
        public static int EffectiveLevel => CrownInForce ? Level : 0;

        // ───────────── table lines (read by the hooks) ─────────────

        private static int _earlyFrame = -1;
        private static int _earlyMask;

        /// <summary>Bit mask of the lines picked as start penalties (in force from day 1), refreshed once per frame.</summary>
        private static int EarlyMask
        {
            get
            {
                if (Time.frameCount == _earlyFrame)
                    return _earlyMask;
                _earlyFrame = Time.frameCount;
                var mask = 0;
                foreach (var k in ActivePenalties)
                    mask |= 1 << (int)k;
                return _earlyMask = mask;
            }
        }

        public static bool IsEarly(CrownKind k) => (EarlyMask & (1 << (int)k)) != 0;

        /// <summary>Tier of one line right now: the chosen level's tier once the crown is in force (or from day 1 for a start penalty), else 0.</summary>
        public static int TierNow(CrownKind k) =>
            Active ? DifficultyRules.For(CrownInForce || IsEarly(k) ? Level : 0).Tier(k) : 0;

        public static float Value(CrownKind k, int tier) => DifficultyConfig.Tier(DifficultyConfig.Entry(k), tier);

        private static float Raw(CrownKind k, float max) => Mathf.Clamp(Value(k, TierNow(k)), 0f, max);

        private static float Now(CrownKind k, float max) => Raw(k, max) * EffectScale;

        /// <summary>Whole part of a scaled integer, plus the fraction as a stable per-dawn coin flip (salt keeps prices from flickering).</summary>
        private static int StableInt(float full, int salt)
        {
            if (full <= 0f || EffectScale <= 0f)
                return 0;
            var v = full * EffectScale;
            var whole = Mathf.FloorToInt(v + 1e-4f);
            var frac = v - whole;
            if (frac <= 0.001f)
                return whole;
            var dawn = Run?.DawnCount ?? 0;
            var h = unchecked(salt * 1103515245 + dawn * 12345);
            return ((h & 0x7fffffff) % 10000) / 10000f < frac ? whole + 1 : whole;
        }

        /// <summary>Same as <see cref="StableInt"/>, but the fraction is rolled per call (one monster, one cave enemy).</summary>
        public static int RollScaledInt(float full)
        {
            if (full <= 0f || EffectScale <= 0f)
                return 0;
            var v = full * EffectScale;
            var whole = Mathf.FloorToInt(v + 1e-4f);
            var frac = v - whole;
            if (frac > 0.001f && UnityEngine.Random.value < frac)
                whole++;
            return whole;
        }

        public static float FarmGoldCut => Now(CrownKind.FarmGold, 0.95f);
        public static float CoinVanishChance => Now(CrownKind.CoinVanish, 1f);
        public static float AttackSpeedCut => Now(CrownKind.AttackSpeed, 0.9f);
        public static int PriceAdd => StableInt(Raw(CrownKind.Price, 99f), 17);
        /// <summary>Hit points added to a spawned monster except bosses. Level 5 is +1; the old level-10 +2 is gone. Half effect rolls the fraction per monster.</summary>
        public static int RollHealthBonus() => RollScaledInt(Raw(CrownKind.EnemyHp, 99f));
        public static int HealthBonus => StableInt(Raw(CrownKind.EnemyHp, 99f), 31);
        public static float FarmSpeedCut => Now(CrownKind.FarmSpeed, 0.9f);
        /// <summary>Walking speed factor of the friendly fighters (7 级 ×0.9, 15 级 ×0.8).</summary>
        public static float UnitSpeedMult => 1f - Now(CrownKind.UnitSpeed, 0.9f);
        /// <summary>Max hit points factor of walls and purse capacity factor of knights / squires (11 级 ×0.85, 15 级 ×0.7).</summary>
        public static float WallHpMult => 1f - Now(CrownKind.WallHp, 0.9f);

        /// <summary>Enemy damage-taken divisor (cfg global only).</summary>
        public static float EnemyHealthMult => Active ? Plugin.EnemyHealthMult.Value : 1f;

        public static float EnemyDamageMult => Active ? Plugin.EnemyDamageMult.Value : 1f;

        /// <summary>成长速度 (1 + GrowthPerLevel per level, 2% since K31): a factor of the equivalent days added each dawn.</summary>
        public static float RampMult => Active ? 1f + DifficultyConfig.GrowthPerLevel.Value * EffectiveLevel * Plugin.RampStepMult.Value : 1f;

        public static int GrowthMaxDay => Math.Max(1, DifficultyConfig.GrowthMaxDay.Value);

        // ───────────── K28: equivalent days, accumulated dawn by dawn ─────────────

        public static float CoopGrowthMult => Math.Max(1f, DifficultyConfig.CoopGrowthMult.Value);

        public static bool CoopNow => GameAccess.ActivePlayers().Count() >= 2;

        private static int ReignDay()
        {
            try { return GameAccess.Director?.CurrentDayForSpawning ?? 0; }
            catch { return 0; }
        }

        /// <summary>Equivalent days the spawn curves are read at; the reign day while the count has not started.</summary>
        public static float EquivDays => Run != null && Run.EquivDays >= 0f ? Run.EquivDays : ReignDay();

        /// <summary>Spawn-curve stretch: equivalent days / reign day (the vanilla targetDay of a night wave is the reign day).</summary>
        public static float EquivRatio
        {
            get
            {
                var reign = ReignDay();
                return reign > 0 ? Mathf.Max(1f, EquivDays / reign) : 1f;
            }
        }

        /// <summary>Equivalent days one day adds right now: crown growth × R2 凶年 × the coop factor.</summary>
        public static float DayGrowth(bool coop) => RampMult * NegativeEffects.GrowthMult * (coop ? CoopGrowthMult : 1f);

        /// <summary>Old runs and new ones start counting at the current reign day (no conversion, K28 11-27 补充).</summary>
        private static void StartEquiv(int offset)
        {
            if (Run == null || Run.EquivDays >= 0f || GameAccess.Director == null)
                return;
            Run.EquivDays = Math.Max(0, ReignDay() + offset);
            RunManager.MarkDirty();
            RogueLog.Info($"[difficulty] equiv days start at {Run.EquivDays:0.##} (reign day {ReignDay()})");
        }

        /// <summary>From RunManager.OnDawn after the dawn count went up: today's growth, coop judged at this moment.</summary>
        public static void OnDawn()
        {
            if (Run == null)
                return;
            StartEquiv(-1);
            if (Run.EquivDays < 0f)
                return;
            var coop = CoopNow;
            var add = DayGrowth(coop);
            Run.EquivDays += add;
            RogueLog.Info($"[difficulty] equiv day +{add:0.###} ({(coop ? $"coop ×{CoopGrowthMult:0.##}" : "solo")}, crown ×{RampMult:0.00}, R2 ×{NegativeEffects.GrowthMult:0.0#}) -> {Run.EquivDays:0.##} (reign day {ReignDay()})");
        }

        public static int BloodMoonMinInterval => Math.Max(1, DifficultyConfig.BloodMoonMinInterval.Value);

        /// <summary>Farm yield: every coin is withheld with probability <see cref="FarmGoldCut"/>, at least 1 is kept.</summary>
        public static int CutFarmCoins(int amount)
        {
            var cut = FarmGoldCut;
            if (amount <= 1 || cut <= 0f)
                return amount;
            var kept = 0;
            for (var i = 0; i < amount; i++)
                if (Rng.NextDouble() >= cut)
                    kept++;
            return Math.Max(1, kept);
        }

        // ───────────── 巢穴: extra bodies and a chance of +1 hp while a cave wave is spawning ─────────────

        public static float CaveCountBonus
        {
            get
            {
                var tier = TierNow(CrownKind.Cave);
                var full = tier >= 2 ? 0.40f : tier >= 1 ? 0.20f : 0f;
                return full * EffectScale;
            }
        }

        public static float CaveHpChance => CaveCountBonus;

        public static float CaveStrongChance => Now(CrownKind.Cave, 1f);
        public static float CaveTopChance => TierNow(CrownKind.Cave) >= 2 ? Mathf.Clamp01(DifficultyConfig.CaveTopChance.Value) : 0f;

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

        // ───────────── first-trigger log ─────────────

        private static readonly HashSet<CrownKind> Noted = new();
        private static string _notedRun;

        /// <summary>Logs the first time a line actually changes something in this run (one line per kind per run and session; level changes do not reset it).</summary>
        public static void NoteFirst(CrownKind k, string detail)
        {
            var runKey = Run != null ? $"{Run.CampaignKey}/{Run.RunId}" : null;
            if (runKey != _notedRun)
            {
                _notedRun = runKey;
                Noted.Clear();
            }
            if (!Noted.Add(k))
                return;
            RogueLog.Info($"[difficulty] first {DifficultyRules.Def(k).Id} (tier {TierNow(k)}{(IsEarly(k) && !CrownInForce ? ", start penalty" : "")}): {detail}");
        }

        // ───────────── start blessing / penalties ─────────────

        /// <summary>Start penalties: the first <see cref="CrownEffects.Penalties"/> lines of the run's shuffled pool that the chosen level has.</summary>
        public static IEnumerable<CrownKind> ActivePenalties =>
            Active && Run != null && Run.CrownLocked ? PenaltyKinds(Run, Level) : Enumerable.Empty<CrownKind>();

        private static IEnumerable<CrownKind> PenaltyKinds(RunState run, int level)
        {
            var fx = DifficultyRules.For(level);
            return run.PenaltyPool.Select(DifficultyRules.Def).Where(d => d != null && fx.Tier(d.Kind) > 0).Take(fx.Penalties).Select(d => d.Kind);
        }

        public static bool HasBlessing(string id) => Active && Run != null && Run.BlessingId == id;

        /// <summary>熟悉地形已取消。保留方法，伤害钩子乘 1。</summary>
        public static float TerrainBonus => 1f;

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

        public static int CountCategory(EnemyType t) => t switch
        {
            EnemyType.Boss or EnemyType.KillerBoss or EnemyType.BossWithStealer or EnemyType.GauntletBoss => 1,
            EnemyType.Crusher => 2,
            _ => 0,
        };

        private static string CfgKey() =>
            $"{Plugin.RampStepMult.Value}/{DifficultyConfig.GrowthPerLevel.Value}/{DifficultyConfig.ActivateAfterDay.Value}";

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
            LogEffects("in force");
            if (Level > 0)
                RunManager.Push($"王冠的重压降临：难度 {Level} 级生效", new Color(1f, 0.55f, 0.25f), 9f);
        }

        /// <summary>Called every frame by the driver (after RunManager.Tick).</summary>
        public static void Tick()
        {
            DifficultyHooks.ResetCaveScope();
            if (RunManager.HasRun && GameAccess.IsPlaying && GameAccess.HasAuthority)
                StartEquiv(0);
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

        /// <summary>Every campaign difficulty plays with the VeryHard data (crown level 0 = vanilla 非常困难).</summary>
        private static void ApplyData(DifficultyData.DifficultyLevel curLvl)
        {
            if (!TryGetData(curLvl, out var cur) || VeryHard == null)
                return;
            VeryHard.WriteTo(cur);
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

        private static List<string> ShuffledKinds() => DifficultyRules.Kinds.OrderBy(_ => Rng.Next()).Select(d => d.Id).ToList();

        /// <summary>Rolls the blessing offer and the penalty pool once (persisted, so reloading does not reroll).</summary>
        public static void PrepareCrownPanel(RunState run)
        {
            run.BlessingOffer.RemoveAll(id => DifficultyRules.Blessing(id) == null);
            if (run.BlessingOffer.Count < 3)
            {
                var have = new HashSet<string>(run.BlessingOffer);
                foreach (var b in DifficultyRules.Blessings.OrderBy(_ => Rng.Next()))
                {
                    if (have.Contains(b.Id))
                        continue;
                    run.BlessingOffer.Add(b.Id);
                    have.Add(b.Id);
                    if (run.BlessingOffer.Count >= 3)
                        break;
                }
            }
            if (run.PenaltyPool.Count == 0)
                run.PenaltyPool = ShuffledKinds();
        }

        /// <summary>Runs saved before v4 K11 hold the old penalty ids (空空钱袋 …, already handed out once): reroll the pool with table lines.</summary>
        public static void MigratePenalties(RunState run)
        {
            if (run == null || run.PenaltyPool.Count == 0 || run.PenaltyPool.All(id => DifficultyRules.Def(id) != null))
                return;
            var old = string.Join(",", run.PenaltyPool);
            run.PenaltyPool = ShuffledKinds();
            RogueLog.Info($"[difficulty] penalty migration: [{old}] -> [{string.Join(",", run.PenaltyPool)}]");
        }

        /// <summary>K14: cfg Difficulty.UnlockAllCrowns or debug mode (Insert) make every level selectable without touching meta.HighestCrown.</summary>
        public static bool TestUnlockAll =>
            DifficultyConfig.UnlockAllCrowns?.Value == true || Plugin.DebugHotkeys?.Value == true;

        /// <summary>Highest level the crown panel lets the player pick: the real unlock, or 15 in test mode.</summary>
        public static int SelectableHighest =>
            TestUnlockAll ? DifficultyRules.MaxLevel : Math.Min(DifficultyRules.MaxLevel, Math.Max(0, RunManager.Meta?.HighestCrown ?? 0));

        public static bool IsUnlocked(int level) => RunManager.Meta != null && level <= SelectableHighest;

        /// <summary>Start penalties a level would give this run, for the panel: the table lines that skip the J8 grace days.</summary>
        public static List<StartOption> PenaltiesFor(int level)
        {
            var run = Run;
            if (run == null)
                return new List<StartOption>();
            var fx = DifficultyRules.For(level);
            return PenaltyKinds(run, level).Select(k => new StartOption
            {
                Id = DifficultyRules.Def(k).Id,
                Name = $"提前生效·{DifficultyRules.Def(k).Name}",
                Desc = $"{TierText(k, fx.Tier(k))}——开局即生效，不等第 {ActivateAfterDay + 1} 天",
            }).ToList();
        }

        /// <summary>Panel confirm: locks the level, then hands out the chosen blessing exactly once.</summary>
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

            var lines = PenaltiesFor(level).Select(p => $"惩罚·{p.Name}").ToList();
            if (!run.CrownApplied)
            {
                run.CrownApplied = true;
                var b = DifficultyRules.Blessing(blessingId);
                if (b != null)
                    ApplyBlessing(run, b.Id, lines);
            }
            RunManager.RebuildStats();
            StatApplier.ForceNextTick();
            RunStore.SaveRun(run);
            RogueLog.Info($"[difficulty] crown={level} chosen (selectable 0-{SelectableHighest}, real unlock {RunManager.Meta?.HighestCrown ?? 0}{(TestUnlockAll ? ", test unlock-all" : "")}); blessing={blessingId}; penalties=[{string.Join(",", PenaltiesFor(level).Select(p => p.Id))}]; start effects: {(lines.Count == 0 ? "none" : string.Join("; ", lines))}");
            LogEffects("chosen");
            RunManager.Push($"王冠 {level}：{(lines.Count == 0 ? "没有开局效果" : string.Join("，", lines))}", new Color(1f, 0.85f, 0.3f), 9f);
        }

        private static void ApplyBlessing(RunState run, string id, List<string> lines)
        {
            switch (id)
            {
                case DifficultyRules.BGold:
                    var gold = Systems.CoopPayout.Give(15);
                    lines.Add("祝福·充盈国库 合计 +15 金币");
                    RogueLog.Info($"[bless] gold total=15 -> {gold.a}/{gold.b}");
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
                    lines.Add("祝福·熟悉地形（首个血月前友军 20% 概率造成双倍伤害）");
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
            RunManager.Push($"调试：王冠等级 → {run.CrownLevel}（开局祝福的一次性效果不会重新发放）", Color.cyan);
            RogueLog.Info($"[difficulty] debug crown level -> {run.CrownLevel}");
            LogEffects("debug");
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

        // ───────────── text ─────────────

        private static string Pct(float v) => $"{v * 100f:0.#}%";

        /// <summary>Full text of one line at one tier (panel rules, F6, start penalties); "" for tier 0.</summary>
        public static string TierText(CrownKind k, int tier)
        {
            if (tier <= 0)
                return "";
            var v = Value(k, tier);
            return k switch
            {
                CrownKind.FarmGold => $"农田金币 −{Pct(v)}（每次收获每枚金币 {Pct(v)} 概率被扣，至少留 1 枚）",
                CrownKind.CoinVanish => $"拾取金币时 {Pct(v)} 概率消失（只对新产生的世界金币；自己丢下/钱袋溢出的不算）",
                CrownKind.AttackSpeed => $"我方攻击速度 −{Pct(v)}（与金库士气相加）",
                CrownKind.Price => $"所有价格 +{Mathf.RoundToInt(v)}（先加在原价上再算折扣，最低 1；北欧之地弓手和工人用的盾牌固定原价）",
                CrownKind.EnemyHp => $"所有怪物血量 +{Mathf.RoundToInt(v)}（Boss 不加）",
                CrownKind.FarmSpeed => $"农田产出速度 −{Pct(v)}",
                CrownKind.UnitSpeed => $"战斗单位移动速度 −{Pct(v)}（君主、坐骑、工人、农民、流民、平民不受影响）",
                CrownKind.WallHp => $"城墙血量与骑士/侍从钱袋上限 −{Pct(v)}（四舍五入，城墙最低 1、钱袋最低 {StatApplier.MinKnightPurse}）",
                CrownKind.GuardCount => $"传送门守卫波次数量 +{Pct(v)}（至少 +1，只含普通与海滩传送门的防守和接近波）",
                CrownKind.GuardCd => $"传送门守卫冷却 −{Pct(v)}（1 层为原来的 85%）",
                CrownKind.GuardHp => $"传送门守卫 {Pct(v)} 概率生成时生命 +1",
                _ => tier >= 2
                    ? "巢穴中的怪物每波数量 +40%，并且 40% 概率血量 +1"
                    : "巢穴中的怪物每波数量 +20%，并且 20% 概率血量 +1",
            };
        }

        /// <summary>Short label of one line at one tier (summaries, logs); "" for tier 0.</summary>
        private static string TierShort(CrownKind k, int tier)
        {
            if (tier <= 0)
                return "";
            var v = Value(k, tier);
            return k switch
            {
                CrownKind.FarmGold => $"农田金币 −{Pct(v)}",
                CrownKind.CoinVanish => $"拾金消失 {Pct(v)}",
                CrownKind.AttackSpeed => $"攻速 −{Pct(v)}",
                CrownKind.Price => $"价格 +{Mathf.RoundToInt(v)}",
                CrownKind.EnemyHp => $"所有怪物血量 +{Mathf.RoundToInt(v)}",
                CrownKind.FarmSpeed => $"农田产出 −{Pct(v)}",
                CrownKind.UnitSpeed => $"单位移速 −{Pct(v)}",
                CrownKind.WallHp => $"城墙血量/骑士钱袋 −{Pct(v)}",
                CrownKind.GuardCount => $"守门数量 +{Pct(v)}",
                CrownKind.GuardCd => $"守门冷却 −{Pct(v)}",
                CrownKind.GuardHp => $"守门厚皮 {Pct(v)}",
                _ => tier >= 2 ? "巢穴 数量 +40% / 血量 40%+1" : "巢穴 数量 +20% / 血量 20%+1",
            };
        }

        private static float Growth(int level) => 1f + DifficultyConfig.GrowthPerLevel.Value * level * Plugin.RampStepMult.Value;

        /// <summary>Cumulative numbers of a level for the panel / F6.</summary>
        public static string StepSummary(int level)
        {
            var fx = DifficultyRules.For(level);
            var parts = new List<string> { $"怪物成长 ×{Growth(level):0.00}" };
            parts.AddRange(DifficultyRules.Kinds.Select(d => TierShort(d.Kind, fx.Tier(d.Kind))).Where(t => t.Length > 0));
            if (fx.Penalties > 0)
                parts.Add($"开局惩罚 {fx.Penalties} 项");
            return string.Join("　", parts);
        }

        /// <summary>[difficulty] effects: every line of the chosen level with its tier, value and whether it is in force now.</summary>
        private static void LogEffects(string why)
        {
            if (Run == null)
                return;
            var level = DifficultyRules.Clamp(Run.CrownLevel);
            var fx = DifficultyRules.For(level);
            var items = DifficultyRules.Kinds.Where(d => fx.Tier(d.Kind) > 0).Select(d =>
            {
                var state = TierNow(d.Kind) > 0 ? (IsEarly(d.Kind) && !CrownInForce ? "on (start penalty)" : "on") : $"from day {ActivateAfterDay + 1}";
                return $"{d.Id} T{fx.Tier(d.Kind)} {Value(d.Kind, fx.Tier(d.Kind)):0.###} [{state}]";
            }).ToList();
            RogueLog.Info($"[difficulty] effects L{level} ({why}, active={Active}, inForce={CrownInForce}, dawn {Run.DawnCount}): growth x{Growth(level):0.00}" +
                          (items.Count == 0 ? "; no table lines" : "; " + string.Join(" | ", items)));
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
                      $"inForce={CrownInForce} scale={EffectScale:0.#} (dawn {Run.DawnCount}, reign day {reignDay}, half from day {ActivateAfterDay + 1}, full from day {ActivateAfterDay + 6}) " +
                      $"night={RunManager.IsNight} red={RunManager.IsRedMoon}");
            sb.Append($"\n[difficulty]   now: growth x{RampMult:0.00} (maxDay {GrowthMaxDay}) farmGold -{FarmGoldCut:0.##} coinVanish {CoinVanishChance:0.##} attackSpeed -{AttackSpeedCut:0.##} " +
                      $"price +{PriceAdd} hp +{HealthBonus} farmSpeed -{FarmSpeedCut:0.##} unitSpeed x{UnitSpeedMult:0.##} wallHp x{WallHpMult:0.##} " +
                      $"cave count +{CaveCountBonus:0.##} hpChance {CaveHpChance:0.##}");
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
            sb.Append($"\n[difficulty]   blessing={Run.BlessingId} penalties=[{string.Join(",", ActivePenalties.Select(k => DifficultyRules.Def(k).Id))}] pool=[{string.Join(",", Run.PenaltyPool)}] terrainBonus x{TerrainBonus:0.#} locked={Run.CrownLocked}");
            sb.Append("\n[difficulty]   table: " + string.Join(" | ", new[] { 0, 5, 10, 15 }.Select(l => $"L{l}: {StepSummary(l)}")));
            sb.Append("\n[difficulty]   gates: " + string.Join(" | ", new[] { 8, 11, 12 }.Select(l => $"L{l} {DifficultyRules.Rule(l).Text}")));
            sb.Append("\n[season] calendar " + string.Join(" ", new[] { 0, 15, 16, 31, 32, 47, 48, 64 }.Select(d => $"{d}={Systems.Seasons.Name(Systems.Seasons.OfDay(d))}")));
            RogueLog.Info(sb.ToString());
            LogEffects(why);
            DifficultyHooks.DumpBloodMoons();
        }

        public static string HudText()
        {
            if (!RunManager.HasRun)
                return "";
            if (Practice)
                return "<color=#9E9E9E>练习</color>";
            if (Level > 0 && !CrownInForce)
                return $"<color=#FFB74D>王冠 {Level}</color><color=#9E9E9E>（第 {ActivateAfterDay + 1} 天起半效）</color>";
            if (HalfCrown)
                return $"<color=#FFB74D>王冠 {Level}</color><color=#9E9E9E>（半效）</color>";
            return $"<color=#FFB74D>王冠 {Level}</color>";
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
            lines.Add($"<b><color=#FFB74D>王冠 {Level} 级</color></b>　已解锁到 {meta?.HighestCrown ?? 0} 级{(TestUnlockAll ? "<color=#FF80AB>（全部可选）</color>" : "")}　传承点加成 ×{CrownLevel.LegacyBonusTenths / 10f:0.0#}" + (run.CrownLocked ? "" : "（尚未选择）"));
            lines.Add(!CrownInForce
                ? $"      <color=#7CE08A>尚未生效：前 {ActivateAfterDay} 天按 0 级（原版非常困难）。第 {ActivateAfterDay + 1}–{ActivateAfterDay + 5} 天按一半，第 {ActivateAfterDay + 6} 天起完全生效（当前第 {run.DawnCount} 个黎明）</color>"
                : HalfCrown
                    ? $"      <color=#FF9E40>半效（第 {ActivateAfterDay + 1}–{ActivateAfterDay + 5} 天；当前第 {run.DawnCount} 个黎明，第 {ActivateAfterDay + 6} 天起全额）</color>"
                    : $"      <color=#FF9E40>已完全生效（第 {ActivateAfterDay + 5} 个黎明起；当前第 {run.DawnCount} 个黎明）</color>");
            lines.Add($"      <color=#9E9E9E>本级累计：{StepSummary(Level)}</color>");
            var now = DifficultyRules.Kinds.Select(d => TierShort(d.Kind, TierNow(d.Kind))).Where(t => t.Length > 0).ToList();
            lines.Add($"      <color=#9E9E9E>当前实际：怪物成长 ×{RampMult:0.00}　{(now.Count == 0 ? "无等级效果" : string.Join("　", now))}</color>");
            foreach (var r in DifficultyRules.UpTo(Level))
            {
                var color = r.Kind == RuleKind.Minor ? "#BDBDBD" : r.Kind == RuleKind.Major ? "#FF9E40" : "#FF5252";
                lines.Add($"  <color={color}>{r.Level} 级{(DifficultyRules.IsBigStep(r.Level) ? "【大提升】" : "")} {r.Name}：{r.Text}</color>");
            }
            var b = DifficultyRules.Blessing(run.BlessingId);
            if (b != null)
                lines.Add($"  <color=#7CE08A>开局祝福：{b.Name}（{b.Desc}）</color>");
            foreach (var p in run.CrownLocked ? PenaltiesFor(Level) : new List<StartOption>())
                lines.Add($"  <color=#FF6B6B>开局惩罚：{p.Name}（{p.Desc}）</color>");
            return lines;
        }

        // ───────────── helpers ─────────────

        /// <summary>The current island is the campaign's last (heuristic: CurrentLand >= MaxIslands - 1; the win rule uses it).</summary>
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
