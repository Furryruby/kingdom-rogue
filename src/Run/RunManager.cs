using System;
using System.Collections.Generic;
using System.Linq;
using KingdomRogue.Core;
using KingdomRogue.Data;
using KingdomRogue.Systems;
using UnityEngine;

namespace KingdomRogue.Run
{
    internal sealed class Toast
    {
        public string Text;
        public float Until;
        public Color Color;
    }

    /// <summary>Owns the run lifecycle: loading, dawn rewards, drafts, picks and run end.</summary>
    internal static class RunManager
    {
        public static RunState Run { get; private set; }
        public static MetaState Meta { get; private set; }
        public static RogueStats Stats { get; private set; } = new();
        public static readonly List<Toast> Toasts = new();

        /// <summary>Remaining crown-ward blocks for the current night (not persisted).</summary>
        public static int WardCharges;

        public static event Action StatsChanged;

        private static bool? _wasDaytime;
        private static float _dirtySaveAt = -1f;
        private static float _playingSince = -1f;
        private static float _staleCheckAt;
        private static int _staleHits;
        private static bool _staleReported;
        private static bool _holdLogged;
        private static readonly System.Random Rng = new();

        public static bool HasRun => Run != null && !Run.Ended;
        public static bool OfferOpen => HasRun && Run.CurrentOffer.Count > 0;
        public static bool HeirloomOpen => OfferOpen && Run.OfferIsHeirloom;

        /// <summary>The legacy shop is on screen (new dynasty, or opened by the debug hotkey): the game is paused while it is.</summary>
        public static bool LegacyPanelOpen => HasRun && (Run.LegacyOpen || DebugLegacyPanel);

        /// <summary>Debug hotkey: reopen the shop mid-run; confirming only closes it (no start effects are handed out again).</summary>
        public static bool DebugLegacyPanel;

        /// <summary>Points breakdown of the run that just ended (shown on screen until dismissed).</summary>
        public static RunResult LastResult;

        /// <summary>The crown-level selection panel (难度管理器) is on screen: after the legacy shop, before the first draft; the game is paused.</summary>
        public static bool CrownPanelOpen => DifficultyManager.CrownPanelOpen;

        /// <summary>
        /// J3: a draft / heirloom choice (or the 先见 negative-effect choice) is open or queued (the next one opens next frame). Such a choice is mandatory:
        /// the game is paused, the pad is switched into mod mode, F7 / B cannot collapse the panel and the backpack is locked until all are picked.
        /// Counting the queued ones keeps the pause (and the pad mode) from flickering between two consecutive choices.
        /// </summary>
        public static bool DraftPending => HasRun && (Run.CurrentOffer.Count > 0 || Run.PendingDrafts > 0 || Run.PendingHeirloom > 0 || NegativeEffects.ChoicePending || NegativeEffects.NoticePending);

        /// <summary>Seconds (realtime) when the current offer appeared; pad confirm is ignored for <see cref="OfferLockSeconds"/> after it (anti mis-press).</summary>
        public static float OfferOpenedAt { get; private set; } = -100f;
        public const float OfferLockSeconds = 0.6f;
        public static bool OfferLocked => Time.realtimeSinceStartup < OfferOpenedAt + OfferLockSeconds;
        private static bool _offerWasOpen;
        private static float _offerRemindAt;
        private static int _offerDeferDawn = -1;
        private static string OfferKind => Run.OfferIsHeirloom ? "heirloom" : "draft";

        /// <summary>K16: the F6 / Y details panel (MOD 菜单) is on screen; written every frame by RogueDriver.</summary>
        public static bool DetailsOpen;

        /// <summary>Anything that must freeze the game: a pending draft or 先见 choice, the legacy shop, the crown panel or the details panel.</summary>
        public static bool WantsPause => LegacyPanelOpen || CrownPanelOpen || DraftPending || (HasRun && DetailsOpen);

        /// <summary>Refreshed every frame from the director and enemy manager.</summary>
        public static bool IsNight { get; private set; }
        public static bool IsRedMoon { get; private set; }

        /// <summary>调试：立刻把血月开关拨到指定状态，下一帧仍以游戏里的血月为准。</summary>
        public static void DebugForcePhase(bool night, bool red)
        {
            IsNight = night;
            DebugForceRedMoon(red);
        }

        public static void DebugForceRedMoon(bool on)
        {
            try
            {
                if (GameAccess.Mgr?.enemies != null)
                    GameAccess.Mgr.enemies.isRedMoon = on;
            }
            catch (Exception ex)
            {
                RogueLog.Debug("DebugForceRedMoon: " + ex.Message);
            }
            IsRedMoon = on;
        }

        /// <summary>mod 总开关关闭时调用：本局进度落盘并卸下，所有加成清零（存档文件保留，重新开启后继续）。</summary>
        public static void Suspend()
        {
            ContractPause.ForceRelease();
            DifficultyManager.Restore("mod switched off");
            try { Systems.ShopStock.RestoreAll(); }
            catch (Exception ex) { RogueLog.Warn("Suspend: shop caps: " + ex.Message); }
            try
            {
                if (Run != null)
                    RunStore.SaveRun(Run);
            }
            catch (Exception ex) { RogueLog.Warn("Suspend: save failed: " + ex.Message); }
            _dirtySaveAt = -1f;
            Run = null;
            Systems.SynergyEffects.Reset();
            Stats = new RogueStats();
            WardCharges = 0;
            DebugLegacyPanel = false;
            Toasts.Clear();
            _wasDaytime = null;
        }

        /// <summary>mod 总开关重新开启时调用：下一帧 <see cref="Tick"/> 会按当前存档重新读取本局。</summary>
        public static void Resume()
        {
            Run = null;
            _wasDaytime = null;
            StatApplier.ForceNextTick();
        }

        private static bool _playtestBatchDone;

        private static void MaybePlaytestBatch()
        {
            if (!Plugin.DebugAllowed || _playtestBatchDone || !HasRun)
                return;
            var flag = Plugin.SetCardStacks?.Value ?? "";
            if (flag.IndexOf("playtest_batch", StringComparison.OrdinalIgnoreCase) < 0)
                return;
            _playtestBatchDone = true;
            RogueLog.Info("[moon] playtest batch start");
            DebugPlaytestBatch();
        }

        public static void Tick()
        {
            MaybePlaytestBatch();
            if (!GameAccess.IsPlaying || !GameAccess.HasAuthority)
            {
                _wasDaytime = null;
                _playingSince = -1f;
                return;
            }
            if (_playingSince < 0f)
                _playingSince = Time.realtimeSinceStartup;

            var key = GameAccess.CampaignKey;
            if (key == null)
                return;

            if (Run == null || Run.CampaignKey != key || Run.Ended)
                LoadRunFor(key);
            TryStartDeferredDynasty();
            CheckStaleRun(key);
            if (HoldOldEffects)
                return;

            DetectLandChange();
            DetectDayPhase();
            DetectRedMoon();

            if (Run.CrownOpen && !Run.LegacyOpen)
                DifficultyManager.PrepareCrownPanel(Run);

            // J3: remember when a new offer showed up (empty -> open) for the 0.6 s mis-press lock; a reroll does not restart it.
            var offerOpenNow = Run.CurrentOffer.Count > 0;
            if (offerOpenNow && !_offerWasOpen)
            {
                OfferOpenedAt = Time.realtimeSinceStartup;
                _offerRemindAt = OfferOpenedAt + 20f;
                RogueLog.Info($"[offer] OPEN kind={OfferKind} count={Run.CurrentOffer.Count} choiceCount={ChoiceCount} sea={Stats != null && Stats.SeaRoute} advisor={Stats != null && Stats.ExtraDraftChoices > 0} cards={string.Join(",", Run.CurrentOffer)}");
            }
            else if (offerOpenNow && Time.realtimeSinceStartup >= _offerRemindAt)
            {
                _offerRemindAt = Time.realtimeSinceStartup + 20f;
                RogueLog.Info($"[offer] WAITING kind={OfferKind} for {Time.realtimeSinceStartup - OfferOpenedAt:0}s cards={string.Join(",", Run.CurrentOffer)}");
            }
            _offerWasOpen = offerOpenNow;

            // No draft is generated while the legacy shop or the crown panel is open: the first draft comes after both are confirmed.
            if ((NegativeEffects.ChoicePending || NegativeEffects.NoticePending) && Run.PendingDrafts > 0 && Run.CurrentOffer.Count == 0 && _offerDeferDawn != Run.DawnCount)
            {
                _offerDeferDawn = Run.DawnCount;
                RogueLog.Info($"[offer] deferred: a 先见 choice or confirm popup is open, {Run.PendingDrafts} draft(s) waiting");
            }
            if (Run.AwaitingNewGame)
            {
                // 结算之后停在这一局里，不开下一局的抽卡。
            }
            else if (Run.CurrentOffer.Count == 0 && !Run.LegacyOpen && !Run.CrownOpen && !NegativeEffects.ChoicePending && !NegativeEffects.NoticePending)
            {
                debugOfferOpen = false;
                if (Run.PendingHeirloom > 0)
                {
                    Run.PendingHeirloom--;
                    GenerateHeirloomOffer();
                    MarkDirty();
                }
                else if (Run.PendingDrafts > 0)
                {
                    Run.PendingDrafts--;
                    var king = false;
                    var periodic = false;
                    if (Run.PendingPeriodic > 0)
                    {
                        periodic = true;
                        Run.PendingPeriodic--;
                    }
                    else if (Run.PendingKingDrafts > 0)
                    {
                        king = true;
                        Run.PendingKingDrafts--;
                    }
                    Run.OfferIsPeriodic = periodic;
                    Run.OfferIsKingDraft = king;
                    GenerateOffer(true);
                    MarkDirty();
                }
            }

            if (_dirtySaveAt > 0 && Time.realtimeSinceStartup >= _dirtySaveAt)
            {
                _dirtySaveAt = -1f;
                Systems.Promotions.WriteSave();
                RunStore.SaveRun(Run);
            }
        }

        private static void TryStartDeferredDynasty()
        {
            if (Run == null || !Run.AwaitingNewGame)
                return;
            var stamp = GameAccess.CampaignStamp;
            if (stamp == 0 || stamp == Run.CampaignStamp)
                return;
            RogueLog.Info($"[KingdomRogue] [run] new game stamp {Run.CampaignStamp} -> {stamp}");
            Run.AwaitingNewGame = false;
            Run.CampaignStamp = stamp;
            Run.RewardedDawns?.Remove("start");
            Run.PendingDrafts += Math.Max(1, Plugin.StartingDrafts.Value);
            Run.RerollCharges += BaseRerollsPerIsland;
            Run.PaidRerolls = 0;
            Run.RerollMigrated = true;
            Run.LastLand = GameAccess.CurrentLand;
            Run.LegacyOpen = true;
            Run.LegacyApplied = false;
            Run.CrownOpen = !DifficultyManager.Practice;
            Run.CrownLocked = !Run.CrownOpen;
            Run.CrownApplied = !Run.CrownOpen;
            Push($"新的王朝开始了！可用传承点 {LegacyShop.Available}", new Color(1f, 0.85f, 0.3f));
            RunStore.SaveRun(Run);
        }

        private static void LoadRunFor(string key)
        {
            Meta ??= RunStore.LoadMeta();
            RogueKeys.Resolve();
            Run = RunStore.LoadRun(key);
            Systems.BoardingPriority.ResetMemory();
            MigrateContracts(Run);
            SkipUnknownCards(Run);
            DifficultyManager.MigratePenalties(Run);
            SchoolWeights.Ensure(Run);
            SchoolWeights.Rebuild(Run);
            if (Run.Ended)
            {
                var endedStamp = Run.CampaignStamp;
                RunStore.ArchiveRun(Run);
                if (endedStamp != 0 && GameAccess.CampaignStamp == endedStamp)
                {
                    Run = new RunState
                    {
                        CampaignKey = key,
                        CampaignStamp = endedStamp,
                        AwaitingNewGame = true,
                    };
                    Run.RewardedDawns.Add("start");
                    RogueLog.Info("[KingdomRogue] [run] ended, draft waits for a new game");
                }
                else
                    Run = new RunState { CampaignKey = key };
            }

            if (Run.PickOrder.Count == 0 && !Run.RewardedDawns.Contains("start"))
            {
                Run.RewardedDawns.Add("start");
                Run.CampaignStamp = GameAccess.CampaignStamp;
                Run.PendingDrafts += Math.Max(1, Plugin.StartingDrafts.Value);
                // J4: the first island counts as a new island (3 reroll charges); 命运丝线 adds its levels when the legacy shop is confirmed.
                Run.RerollCharges += BaseRerollsPerIsland;
                Run.PaidRerolls = 0;
                Run.RerollMigrated = true;
                Run.LastLand = GameAccess.CurrentLand;
                // The legacy shop opens (game paused) before the first draft; start effects are handed out when it is confirmed.
                Run.LegacyOpen = true;
                Run.LegacyApplied = false;
                // Then the crown level / start blessing panel (not in practice mode: level 0, no blessing).
                Run.CrownOpen = !DifficultyManager.Practice;
                Run.CrownLocked = !Run.CrownOpen;
                Run.CrownApplied = !Run.CrownOpen;
                Push($"新的王朝开始了！可用传承点 {LegacyShop.Available}", new Color(1f, 0.85f, 0.3f));
                RunStore.SaveRun(Run);
            }
            else if (!Run.LegacyApplied && !Run.LegacyOpen)
            {
                // Run saved before the legacy shop existed: nothing to hand out, never open the panel for it.
                Run.LegacyApplied = true;
            }
            Run.PreferredSchool ??= "";
            Run.BlessingOffer ??= new List<string>();
            Run.PenaltyPool ??= new List<string>();
            Run.BlessingId ??= "";
            if (!Run.CrownOpen && !Run.CrownLocked)
            {
                // Run saved before the difficulty manager existed (or a debug-created one): crown level 0, nothing to choose.
                Run.CrownLocked = true;
                Run.CrownApplied = true;
            }

            if (!Run.RerollMigrated)
            {
                // Old save (v2): the free rerolls become reroll charges.
                Run.RerollCharges += Math.Max(0, Run.FreeRerolls);
                RogueLog.Info($"Reroll migration: FreeRerolls {Run.FreeRerolls} -> RerollCharges {Run.RerollCharges}");
                Run.FreeRerolls = 0;
                Run.RerollMigrated = true;
            }

            Run.VisitedLands ??= new HashSet<int>();
            Run.Veterans ??= new Dictionary<string, int>();
            Run.LastVoyage ??= new Dictionary<string, int>();
            Run.Backpack ??= new Dictionary<string, int>();
            Run.Negatives ??= new List<NegativeGain>();
            Run.Negatives.RemoveAll(g => g == null || NegativeEffects.Get(g.Id) == null);
            Run.NegativeChoice ??= new List<string>();
            Run.NegativeChoice.RemoveAll(id => NegativeEffects.Get(id) == null);
            Run.NegativeQueue ??= new List<string>();
            Run.NegativeNew ??= new List<string>();
            foreach (var bad in Run.Backpack.Where(kv => kv.Value <= 0 || !Enum.TryParse<StructureKind>(kv.Key, out _)).Select(kv => kv.Key).ToList())
            {
                RogueLog.Info($"Unknown backpack entry skipped: {bad}");
                Run.Backpack.Remove(bad);
            }
            if (Run.LastLand >= 0)
                Run.VisitedLands.Add(Run.LastLand);
            RebuildStats();
            WardCharges = Stats.CrownWardPerNight;
            RogueLog.Info($"Run loaded for {key}: picks={Run.PickOrder.Count} dawns={Run.DawnCount} pending={Run.PendingDrafts}");
            SchoolWeights.Ensure(Run);
            SchoolWeights.Rebuild(Run);
            RogueLog.Info($"[random] load key={key} weights {SchoolWeights.Dump(Run)} whimRaw=[{(Run.WhimRaw == null ? "" : string.Join(",", Run.WhimRaw))}]");
            RogueLog.Info("[negative] restored " + NegativeEffects.Dump());
        }

        /// <summary>
        /// K7: demon contracts and curse cards are gone. A signed contract becomes the fusion card that kept its boon (the two that were not kept
        /// pay <see cref="UpgradeCatalog.DroppedContractCoins"/> coins each); curses and 赎罪之约 are dropped; open/queued contracts are discarded.
        /// Runs once per save, before <see cref="SkipUnknownCards"/> would silently drop the old ids.
        /// </summary>
        private static void MigrateContracts(RunState run)
        {
            if (run.ContractsMigrated)
                return;
            run.ContractsMigrated = true;
            var notes = new List<string>();
            var coins = 0;
            foreach (var kv in UpgradeCatalog.ContractMigration)
            {
                var at = run.PickOrder.IndexOf(kv.Key);
                var owned = run.Picks.Remove(kv.Key) | run.PickOrder.RemoveAll(id => id == kv.Key) > 0;
                if (!owned)
                    continue;
                if (kv.Value == null)
                {
                    coins += UpgradeCatalog.DroppedContractCoins;
                    notes.Add($"{kv.Key} -> {UpgradeCatalog.DroppedContractCoins} coins");
                    continue;
                }
                if (run.Stacks(kv.Value) > 0)
                {
                    notes.Add($"{kv.Key} dropped ({kv.Value} already owned)");
                    continue;
                }
                run.Picks[kv.Value] = 1;
                run.PickOrder.Insert(at >= 0 ? Math.Min(at, run.PickOrder.Count) : run.PickOrder.Count, kv.Value);
                notes.Add($"{kv.Key} -> {kv.Value}");
            }
            foreach (var id in UpgradeCatalog.RemovedCurseIds)
                if (run.Picks.Remove(id) | run.PickOrder.RemoveAll(x => x == id) > 0)
                    notes.Add($"{id} removed");
            if (run.OfferIsContract)
            {
                notes.Add($"open contract offer [{string.Join(",", run.CurrentOffer)}] discarded");
                run.CurrentOffer = new List<string>();
                run.OfferIsContract = false;
            }
            if (run.PendingContracts > 0)
            {
                notes.Add($"{run.PendingContracts} pending contract(s) discarded");
                run.PendingContracts = 0;
            }
            if (run.GreedNightsLeft > 0)
            {
                notes.Add($"greed nights {run.GreedNightsLeft} cleared");
                run.GreedNightsLeft = 0;
            }
            if (run.PenaltyPool != null && run.PenaltyPool.Contains("pen_debt"))
                notes.Add("start penalty pen_debt is inert now");
            if (coins > 0)
            {
                var player = GameAccess.MainPlayer();
                GameAccess.GiveCoins(player, coins);
                if (player == null)
                    notes.Add("no player to receive the coins");
            }
            RogueLog.Info("contract migration: " + (notes.Count == 0 ? "nothing to migrate" : string.Join("; ", notes)) + (coins > 0 ? $" (+{coins} coins)" : ""));
            if (notes.Count > 0)
                Push("已签契约换成融合卡" + (coins > 0 ? $"，折算 {coins} 金币" : "") , SchoolColor(School.Blood), 10f);
            RunStore.SaveRun(run);
        }

        /// <summary>Drops card ids that no longer exist (removed cards in old saves) instead of failing.</summary>
        private static void SkipUnknownCards(RunState run)
        {
            foreach (var id in run.Picks.Keys.ToList())
            {
                if (UpgradeCatalog.Get(id) != null)
                    continue;
                RogueLog.Info($"Unknown card id skipped: {id}");
                run.Picks.Remove(id);
            }
            foreach (var id in run.PickOrder.Where(i => UpgradeCatalog.Get(i) == null).Distinct().ToList())
            {
                if (!run.Picks.ContainsKey(id))
                    RogueLog.Info($"Unknown card id skipped: {id}");
                run.PickOrder.RemoveAll(i => i == id);
            }
            // Cards whose max level was lowered (v4: 淬火箭头, 神射手, 锁子甲) keep only the new maximum.
            foreach (var kv in run.Picks.ToList())
            {
                var def = UpgradeCatalog.Get(kv.Key);
                if (def == null || def.IsRepeatable || kv.Value <= def.MaxStacks)
                    continue;
                RogueLog.Info($"Card stacks clamped: {kv.Key} {kv.Value} -> {def.MaxStacks}");
                run.Picks[kv.Key] = def.MaxStacks;
            }
            if (run.CurrentOffer.Count > 0)
            {
                var kept = new List<string>();
                foreach (var id in run.CurrentOffer)
                {
                    if (UpgradeCatalog.Get(id) != null)
                        kept.Add(id);
                    else
                        RogueLog.Info($"Unknown card id skipped: {id}");
                }
                if (kept.Count == 0)
                {
                    // The whole open offer vanished: give the draft back so it is not lost.
                    if (run.OfferIsHeirloom)
                        run.PendingHeirloom++;
                    else
                        run.PendingDrafts++;
                    run.OfferIsHeirloom = false;
                }
                run.CurrentOffer = kept;
            }
        }

        private static void DetectLandChange()
        {
            var land = GameAccess.CurrentLand;
            if (land < 0 || land == Run.LastLand)
                return;
            var first = Run.LastLand < 0;
            Run.VisitedLands ??= new HashSet<int>();
            if (Run.LastLand >= 0)
                Run.VisitedLands.Add(Run.LastLand);
            var newLand = Run.VisitedLands.Add(land);
            RogueLog.Info($"Land changed {Run.LastLand} -> {land} (new={newLand}, visited=[{string.Join(",", Run.VisitedLands)}])");
            RogueLog.Info("[random] land-keep weights " + SchoolWeights.Dump(Run));
            try
            {
                var day = GameAccess.Director != null && GameAccess.Director.IsDaytime;
                if (!first && day && Run.RedMoonTonight)
                    NoteUnpaidBloodMoon("land=" + land);
                else if (!first)
                    RogueLog.Info($"[moon] land={land} phase={(day ? "day" : "night")} isRedMoon={IsRedMoon} redTonight={Run.RedMoonTonight}");
            }
            catch (Exception ex) { RogueLog.Debug("[moon] land change: " + ex.Message); }
            Run.LastLand = land;
            Systems.CoinMarks.Clear("land changed");
            MapUnits.InvalidateCache();
            RogueLog.Info("Map units: " + MapUnits.Dump());
            if (!first)
            {
                if (newLand)
                {
                    Run.PendingDrafts += 1;
                    Push("登陆新岛屿：获得 1 次额外抽卡", new Color(0.5f, 0.9f, 1f));
                    GrantIslandRerolls();
                }
                try { Systems.VoyageEffects.OnLanding(Run, Stats, newLand); }
                catch (Exception ex) { RogueLog.Error("VoyageEffects.OnLanding: " + ex); }
                try { Systems.SynergyEffects.OnLanding(Run, Stats, newLand); }
                catch (Exception ex) { RogueLog.Error("SynergyEffects.OnLanding: " + ex); }
                RebuildStats();
            }
            MarkDirty();
        }

        private static void DetectDayPhase()
        {
            var director = GameAccess.Director;
            if (director == null)
                return;

            bool day;
            try { day = director.IsDaytime; }
            catch { return; }
            IsNight = !day;

            if (_wasDaytime == null)
            {
                _wasDaytime = day;
                return;
            }

            if (_wasDaytime.Value == day)
                return;
            _wasDaytime = day;

            if (day)
                OnDawn();
            else
                OnNightfall();
        }

        private static bool _redMoonAnnounced;

        private static void DetectRedMoon()
        {
            bool red;
            try { red = GameAccess.Mgr?.enemies?.isRedMoon ?? false; }
            catch { red = false; }
            if (red && !IsRedMoon && !_redMoonAnnounced)
            {
                _redMoonAnnounced = true;
                Push("血月升起了！", new Color(0.9f, 0.2f, 0.25f), 6f);
            }
            IsRedMoon = red;
            if (red && IsNight && !Run.RedMoonTonight)
            {
                Run.RedMoonTonight = true;
                Run.ScheduledBloodMoon = Systems.DifficultyHooks.IsCalendarBloodMoon();
                RogueLog.Info($"Red moon detected tonight scheduled={Run.ScheduledBloodMoon}");
                try { Systems.SynergyEffects.OnRedMoonStart(Run, Stats); }
                catch (Exception ex) { RogueLog.Error("SynergyEffects.OnRedMoonStart: " + ex); }
                MarkDirty();
            }
        }

        private static void OnNightfall()
        {
            RogueLog.Info($"Nightfall (dawn {Run.DawnCount}, redMoon={IsRedMoon})");
            WardCharges = Stats.CrownWardPerNight;
            if (WardCharges > 0)
                Push($"王冠护符已充能（{WardCharges} 次）", new Color(0.8f, 0.7f, 1f));
            KingdomEffects.OnNightfall();
            try { Systems.SynergyEffects.OnNightfall(); }
            catch (Exception ex) { RogueLog.Error("SynergyEffects.OnNightfall: " + ex); }
            try { NegativeEffects.OnNightfall(); }
            catch (Exception ex) { RogueLog.Error("NegativeEffects.OnNightfall: " + ex); }
            try { Systems.StatApplier.RefreshNow(); }
            catch (Exception ex) { RogueLog.Error("StatApplier.RefreshNow: " + ex); }
        }

        private static void NoteUnpaidBloodMoon(string why)
        {
            RogueLog.Info($"[moon] {why} kept RedMoonTonight scheduled={Run.ScheduledBloodMoon} (sail or land change does not cancel an unpaid blood moon)");
        }

        /// <summary>结算昨晚的血月。换岛不会提前清掉标志，所以登船后的下一黎明仍然能进到这里。</summary>
        private static bool SettleSurvivedMoon(bool toast)
        {
            var survived = Run.RedMoonTonight;
            var scheduled = Run.ScheduledBloodMoon;
            Run.RedMoonTonight = false;
            Run.ScheduledBloodMoon = false;
            if (!survived)
                return false;
            Run.RedMoonsSurvived++;
            if (scheduled)
            {
                Run.PendingDrafts++;
                Run.PendingKingDrafts++;
                if (toast)
                    Push("熬过血月：获得 1 次王卡抽卡", SchoolColor(School.Blood), 8f);
                RogueLog.Info($"[moon] scheduled blood moon survived -> king draft (total {Run.RedMoonsSurvived})");
            }
            else
                RogueLog.Info($"[moon] revenge blood moon survived, no extra draft (total {Run.RedMoonsSurvived})");
            if (toast)
                Push($"熬过了血月！（本局已存活 {Run.RedMoonsSurvived} 个血月）", SchoolColor(School.Blood), 8f);
            try { Systems.SynergyEffects.OnRedMoonSurvived(Run, Stats, scheduled); }
            catch (Exception ex) { RogueLog.Error("SynergyEffects.OnRedMoonSurvived: " + ex); }
            return true;
        }

        /// <summary>蓝月：定期血月之后的恢复日过完，再给一次王卡抽卡。</summary>
        private static void SettleBlueMoon(bool toast, bool once)
        {
            if (!Systems.DifficultyHooks.IsBlueMoonMorning())
                return;
            if (once)
            {
                Run.RewardedDawns ??= new System.Collections.Generic.HashSet<string>();
                var key = $"blue-L{GameAccess.CurrentLand}-D{GameAccess.IslandDay}";
                if (!Run.RewardedDawns.Add(key))
                {
                    RogueLog.Info("[moon] blue moon already paid " + key);
                    return;
                }
            }
            Run.PendingDrafts++;
            Run.PendingKingDrafts++;
            if (toast)
                Push("蓝月过去了：获得 1 次王卡抽卡", SchoolColor(School.Blood), 8f);
            RogueLog.Info("[moon] recovery day survived -> king draft");
        }

        private static void OnDawn()
        {
            _redMoonAnnounced = false;
            var dawnKey = $"L{GameAccess.CurrentLand}_D{GameAccess.IslandDay}";
            if (!Run.RewardedDawns.Add(dawnKey))
                return;

            Run.DawnCount++;
            RogueLog.Info($"Dawn {Run.DawnCount}");
            try { Systems.Whim.RollNewDay(); }
            catch (Exception ex) { RogueLog.Debug("Whim dawn: " + ex.Message); }
            try { Systems.WorkWatch.NoteDawn(); }
            catch (Exception ex) { RogueLog.Debug("WorkWatch dawn: " + ex.Message); }
            var every = Intervals.DraftDays();
            if (Run.DawnCount % every == 0)
            {
                // 定期抽卡（默认每 4 个黎明）。丰年已删除，不再翻倍。
                var periodic = Math.Max(1, Stats.DraftsPerDawn);
                Run.PendingDrafts += periodic;
                Run.PendingPeriodic += periodic;
                Push($"第 {Run.DawnCount} 个黎明：定期抽卡 +{periodic}", new Color(1f, 0.85f, 0.4f));
                RogueLog.Info($"Periodic draft +{periodic} at dawn {Run.DawnCount} (every {every})");
            }
            var survivedRedMoon = SettleSurvivedMoon(toast: true);
            SettleBlueMoon(toast: true, once: true);
            if (Run.LandingBattleLeft > 0 && VoyageEffects.LandingBattleSameFrame)
                RogueLog.Info("[landing] 登陆战 dawn skipped, still on the arrival day");
            else if (Run.LandingBattleLeft > 0)
            {
                if (GameAccess.CurrentLand != Run.LandingBattleLand)
                {
                    Run.LandingBattleLeft = 0;
                    Run.LandingBattleLand = -1;
                }
                else
                {
                    Run.LandingBattleLeft--;
                    RogueLog.Info($"[landing] 登陆战 days left {Run.LandingBattleLeft}");
                    if (Run.LandingBattleLeft <= 0)
                        Run.LandingBattleLand = -1;
                }
            }
            try { VoyageEffects.TickShore(); }
            catch (Exception ex) { RogueLog.Error("VoyageEffects.TickShore: " + ex); }

            try { DifficultyManager.OnDawn(); }
            catch (Exception ex) { RogueLog.Error("DifficultyManager.OnDawn: " + ex); }
            try { NegativeEffects.OnDawn(Run.DawnCount, survivedRedMoon); }
            catch (Exception ex) { RogueLog.Error("NegativeEffects.OnDawn: " + ex); }

            try { Systems.StatApplier.RefreshNow(); }
            catch (Exception ex) { RogueLog.Error("StatApplier.RefreshNow: " + ex); }

            try { KingdomEffects.OnDawn(Run, Stats, survivedRedMoon); }
            catch (Exception ex) { RogueLog.Error("KingdomEffects.OnDawn: " + ex); }

            try { EconomyEffects.OnDawn(Run, Stats); }
            catch (Exception ex) { RogueLog.Error("EconomyEffects.OnDawn: " + ex); }
            try { TechUnlocker.ApplyNow(); TechUnlocker.ApplyBlessings(); }
            catch (Exception ex) { RogueLog.Error("TechUnlocker dawn: " + ex); }
            try { StructureManager.OnDawn(); }
            catch (Exception ex) { RogueLog.Error("StructureManager.OnDawn: " + ex); }
            try { HuntEffects.OnDawn(Stats); }
            catch (Exception ex) { RogueLog.Error("HuntEffects.OnDawn: " + ex); }
            try { Systems.SynergyEffects.OnDawn(Run, Stats); }
            catch (Exception ex) { RogueLog.Error("SynergyEffects.OnDawn: " + ex); }

            Push($"第 {Run.DawnCount} 个黎明：王国存活！", new Color(1f, 0.95f, 0.6f));
            MarkDirty();
        }

        public static void OnGameLost() => EndRun(false, null);

        /// <summary>
        /// Game.DefeatGreed fired. Counts as the campaign win (unlocks the next crown level, settles the run) when it happens on the
        /// campaign's last island, or on any island with cfg Difficulty.WinOnAnyGreedDefeat. The context is always logged so the rule can be verified.
        /// </summary>
        public static void OnGreedDefeated(bool hasDied)
        {
            if (!HasRun)
                return;
            int land = GameAccess.CurrentLand, max = -1, done = -1;
            try { max = CampaignSaveData.current.MaxIslands; done = CampaignSaveData.current.NumIslandsCompleted; } catch { }
            var final = DifficultyManager.IsFinalIsland();
            var win = final || Plugin.WinOnAnyGreedDefeat.Value;
            RogueLog.Info($"[difficulty] Game.DefeatGreed(hasDied={hasDied}) land={land} maxIslands={max} islandsCompleted={done} finalIsland={final} -> {(win ? "campaign WON" : "island cleared only (no win)")}");
            if (!win)
            {
                Push("贪婪在这座岛上被击败了！", new Color(1f, 0.85f, 0.3f), 6f);
                return;
            }
            Run.Won = true;
            var text = DifficultyManager.OnCampaignWon();
            StructureManager.ResetForRunEnd();
            EndRun(true, text);
        }

        private static void EndRun(bool won, string winText)
        {
            if (!HasRun)
                return;
            var picks = Run.PickOrder.Count;
            var result = LegacyShop.ComputeGain(Run, Stats);
            var gained = result.Total;
            LastResult = result;
            DebugLegacyPanel = false;
            Meta ??= RunStore.LoadMeta();
            Meta.Legacy += gained;
            Meta.RunsFinished++;
            Meta.BestDawns = Math.Max(Meta.BestDawns, Run.DawnCount);
            Meta.BestPicks = Math.Max(Meta.BestPicks, picks);
            RunStore.SaveMeta(Meta);

            Run.Ended = true;
            RunStore.SaveRun(Run);
            RunStore.ArchiveRun(Run);
            RogueLog.Info($"Run ended ({(won ? "WON" : "lost")}): dawns={Run.DawnCount} picks={picks} crown={result.CrownLevel} legacy+{gained} ({result.Describe()}) total={Meta.Legacy} available={LegacyShop.Available}");
            if (won && !string.IsNullOrEmpty(winText))
                Push("通关！" + winText, new Color(1f, 0.85f, 0.3f), 12f);
            Run = null;
            Systems.SynergyEffects.Reset();
            DifficultyManager.Restore("run ended");
            Stats = new RogueStats();
            StatsChanged?.Invoke();
        }

        public static void ResetRunManually() => AbandonRun("manual reset", "本局 Rogue 进度已重置：下次进入游戏时重新开始（传承点与王冠解锁保留）");

        /// <summary>排一个王室卫队骑士，马上放弃本局，看这次排队有没有被清掉。</summary>
        public static void DebugAbandonWithGuardQueue()
        {
            if (!HasRun)
                return;
            var castle = GameAccess.Kingdom?.castle;
            var x = (castle != null ? castle.transform.position.x : 0f) - 6f;
            Systems.UnitSpawner.SpawnAt("Knight", x, 1, ch =>
                RogueLog.Info("[bond] royal guard LATE after abandon " + (ch != null ? ch.name : "null")));
            RogueLog.Info($"[guard-abandon] queued={Systems.UnitSpawner.PendingCount} before abandon");
            ResetRunManually();
        }

        /// <summary>
        /// The save menu deleted, restarted or started a new game in campaign slot <paramref name="campaignIndex"/>: archive that slot's run
        /// (no legacy points) so the next game there starts a new dynasty.
        /// </summary>
        public static void ForgetCampaignSlot(int campaignIndex, string why, bool slotsShiftUp = false)
        {
            var challenges = new HashSet<int> { 0 };
            try
            {
                var g = GlobalSaveData.loaded;
                if (g != null && !g.InChallenge)
                    challenges.Add(g.currentChallenge);
            }
            catch { }
            foreach (var ch in challenges)
            {
                var key = $"ch{ch}_c{campaignIndex}";
                if (Run != null && Run.CampaignKey == key)
                {
                    if (Run.Ended)
                    {
                        Run = null;
                        RunStore.ArchiveKey(key);
                        RogueLog.Info($"[run] {key}: {why} -> ended run file archived");
                    }
                    else
                        AbandonRun(why, null);
                }
                else
                {
                    var id = RunStore.ArchiveKey(key);
                    RogueLog.Info(id != null ? $"[run] {key}: {why} -> run {id} archived" : $"[run] {key}: {why} (no run file)");
                }
                if (slotsShiftUp)
                    ShiftSlotsUp(ch, campaignIndex);
            }
        }

        /// <summary>
        /// Deleting a campaign moves every later campaign up one slot (slot 8 becomes slot 7 ...), so their run files must follow:
        /// run_ch{ch}_c{k} becomes c{k-1} for every k above the deleted slot, and the run in memory is re-keyed the same way.
        /// </summary>
        private static void ShiftSlotsUp(int challenge, int deletedIndex)
        {
            var moved = RunStore.ShiftDown(challenge, deletedIndex);
            if (moved.Count > 0)
                RogueLog.Info($"[run] save slots moved up after deleting c{deletedIndex}: {string.Join(", ", moved)}");
            if (Run == null || Run.CampaignKey == null)
                return;
            var prefix = $"ch{challenge}_c";
            if (Run.CampaignKey.StartsWith(prefix) && int.TryParse(Run.CampaignKey.Substring(prefix.Length), out var k) && k > deletedIndex)
            {
                var newKey = prefix + (k - 1);
                RogueLog.Info($"[run] run in memory re-keyed {Run.CampaignKey} -> {newKey}");
                Run.CampaignKey = newKey;
                RunStore.SaveRun(Run);
            }
        }

        /// <summary>The run belongs to the campaign now loaded (the menu's abandon button only acts on that one).</summary>
        public static bool RunMatchesCurrentCampaign => HasRun && Run.CampaignKey == GameAccess.CampaignKey;

        /// <summary>
        /// Ends the run without settling legacy points and archives its file (ended_*.json); the next Tick starts a new dynasty
        /// (legacy shop, crown panel, start draft). Used by the menu button, the debug reset and the stale-run check.
        /// </summary>
        private static void AbandonRun(string why, string toast)
        {
            if (Run == null)
                return;
            RogueLog.Info($"Run abandoned ({why}): {Run.CampaignKey} id={Run.RunId} dawns={Run.DawnCount} picks={Run.PickOrder.Count} negatives={Run.Negatives?.Count ?? 0} equivDays={Run.EquivDays:0.##}");
            Run.CampaignStamp = 0;
            Run.Ended = true;
            RunStore.SaveRun(Run);
            RunStore.ArchiveRun(Run);
            Run = null;
            _dirtySaveAt = -1f;
            _staleHits = 0;
            StructureManager.ResetForRunEnd();
            UnitSpawner.CancelPending();
            Systems.SynergyEffects.Reset();
            DifficultyManager.Restore(why);
            DebugLegacyPanel = false;
            Stats = new RogueStats();
            WardCharges = 0;
            StatsChanged?.Invoke();
            if (toast != null)
                Push(toast, Color.red, 10f);
        }

        /// <summary>Days the run's dawn count may exceed the game's reign days (reloading a save replays the last dawn) before it counts as left over.</summary>
        private const int StaleDawnSlack = 2;
        private const float StaleSettleSeconds = 3f;

        /// <summary>
        /// The run file is keyed by challenge + campaign slot only, so a new game started in a slot (without losing the crown first) used to
        /// inherit the previous game's run: its cards, negatives, dawn count (crown rules in force from day 1) and growth days (huge first-night waves).
        /// A run is left over when the game's reign is younger than the run (fewer reign days than survived dawns) — confirmed by the campaign
        /// start time when both are known — or when the campaign start time changed and the game is on its first day. Needs two checks in a row,
        /// a few seconds after the game started playing, so a half-loaded save is never mistaken for a new game.
        /// </summary>
        /// <summary>True while the loaded run looks like a previous game. Effects stay off until the new-game check settles.</summary>
        public static bool HoldOldEffects { get; private set; }

        private static bool TryReadReign(out int reignDays, out int stamp, out bool stale)
        {
            reignDays = -1;
            stamp = 0;
            stale = false;
            if (Run == null || Run.Ended)
                return false;
            reignDays = GameAccess.ReignDays;
            if (reignDays < 0)
                return false;
            stamp = GameAccess.CampaignStamp;
            var progress = Run.PickOrder.Count > 0 || Run.DawnCount > 0 || (Run.Negatives?.Count ?? 0) > 0;
            var stampKnown = stamp != 0 && Run.CampaignStamp != 0;
            var stampDiffers = stampKnown && stamp != Run.CampaignStamp;
            var regressed = Run.DawnCount > reignDays + StaleDawnSlack;
            stale = progress && ((regressed && (!stampKnown || stampDiffers)) || (stampDiffers && reignDays <= 1));
            return true;
        }

        private static void CheckStaleRun(string key)
        {
            if (Run == null || Run.Ended)
            {
                HoldOldEffects = false;
                return;
            }
            if (!TryReadReign(out var reignDays, out var stamp, out var stale))
                return;
            HoldOldEffects = stale;
            if (stale && !_holdLogged)
            {
                _holdLogged = true;
                RogueLog.Info($"[run] effects held: dawns={Run.DawnCount} reign={reignDays} stamp {Run.CampaignStamp}->{stamp}");
            }
            if (!stale)
                _holdLogged = false;
            var now = Time.realtimeSinceStartup;
            if (now < _staleCheckAt || now - _playingSince < StaleSettleSeconds)
                return;
            _staleCheckAt = now + 1f;
            var regressed = Run.DawnCount > reignDays + StaleDawnSlack;
            if (!stale)
            {
                _staleHits = 0;
                if (regressed && !_staleReported)
                {
                    _staleReported = true;
                    RogueLog.Warn($"[run] {key}: run has {Run.DawnCount} dawns but the reign has {reignDays} days, same campaign start {stamp} (an older save copy?) - run kept");
                }
                if (stamp != 0 && Run.CampaignStamp != stamp && !regressed)
                {
                    if (Run.CampaignStamp != 0)
                        RogueLog.Warn($"[run] {key}: campaign start changed {Run.CampaignStamp} -> {stamp} on reign day {reignDays}; run kept, start time adopted");
                    Run.CampaignStamp = stamp;
                    MarkDirty();
                }
                return;
            }

            if (++_staleHits < 2)
                return;
            RogueLog.Warn($"[run] {key}: left-over run from an earlier game (run dawns {Run.DawnCount}, reign days {reignDays}, run start {Run.CampaignStamp}, campaign start {stamp}) -> archived, new dynasty");
            AbandonRun("new game", "检测到这是一局新游戏：上一局的 Rogue 进度已归档，本局重新开始");
            LoadRunFor(key);
        }

        /// <summary>假装战役开局时间变了、黎明数也远超在位天数，确认旧效果会被按住，然后放回去。</summary>
        public static void DebugHoldWindow()
        {
            if (!HasRun)
                return;
            var stamp = Run.CampaignStamp;
            var dawn = Run.DawnCount;
            Run.CampaignStamp = stamp == 1 ? 2 : 1;
            Run.DawnCount = Math.Max(dawn, GameAccess.ReignDays + StaleDawnSlack + 5);
            var held = TryReadReign(out var reign, out var nowStamp, out var stale);
            RogueLog.Info($"[run] hold test read={held} suspect={stale} dawns={Run.DawnCount} reign={reign} stamp {stamp}->{nowStamp}");
            Run.CampaignStamp = stamp;
            Run.DawnCount = dawn;
            TryReadReign(out _, out _, out var after);
            RogueLog.Info($"[run] hold test restored suspect={after} dawns={Run.DawnCount}");
        }

        public static void DebugGrantDraft()
        {
            if (!HasRun)
                return;
            Run.PendingDrafts++;
            MarkDirty();
        }

        /// <summary>调试：立刻打开一次和熬过定期血月相同的王卡抽取。面板还开着就排到下一次。</summary>
        public static void DebugGrantKingDraft()
        {
            if (!HasRun)
                return;
            var blocked = Run.LegacyOpen || Run.CrownOpen || NegativeEffects.ChoicePending || NegativeEffects.NoticePending;
            if (Run.CurrentOffer.Count == 0 && !blocked)
            {
                Run.OfferIsPeriodic = false;
                Run.OfferIsKingDraft = true;
                GenerateOffer(true);
                MarkDirty();
                Push("调试：血月王卡抽卡", SchoolColor(School.Blood), 6f);
                RogueLog.Info("[moon] debug king draft opened " + string.Join(",", Run.CurrentOffer));
                return;
            }
            Run.PendingDrafts++;
            Run.PendingKingDrafts++;
            MarkDirty();
            Push("调试：下一次抽卡是血月王卡", SchoolColor(School.Blood), 6f);
            RogueLog.Info($"[moon] debug king draft queued pending={Run.PendingDrafts} king={Run.PendingKingDrafts}");
        }

        /// <summary>Offers the card ids listed in the config, ignoring prerequisites, to test specific cards.</summary>
        private static string CoinPair()
        {
            var players = GameAccess.ActivePlayers().ToList();
            var c0 = players.Count > 0 ? GameAccess.Coins(players[0]) : 0;
            var c1 = players.Count > 1 ? GameAccess.Coins(players[1]) : 0;
            var g0 = players.Count > 0 ? GameAccess.Gems(players[0]) : 0;
            var g1 = players.Count > 1 ? GameAccess.Gems(players[1]) : 0;
            return $"coins1P={c0} coins2P={c1} gems1P={g0} gems2P={g1} ";
        }

        /// <summary>Ctrl+Alt+F6: set card stacks from Debug.SetCardStacks ("id:n,id:n") and rebuild.</summary>
        public static void DebugSetCardStacks(string csv)
        {
            if (!HasRun || string.IsNullOrWhiteSpace(csv))
                return;
            foreach (var raw in csv.Split(','))
            {
                var part = raw.Trim();
                var colon = part.IndexOf(':');
                if (colon <= 0)
                    continue;
                var id = part.Substring(0, colon).Trim();
                if (!int.TryParse(part.Substring(colon + 1).Trim(), out var n))
                    continue;
                var def = UpgradeCatalog.Get(id);
                if (def == null)
                {
                    RogueLog.Warn("[debug] unknown card " + id);
                    continue;
                }
                n = Math.Max(0, Math.Min(def.MaxStacks, n));
                if (n <= 0)
                {
                    Run.Picks.Remove(id);
                    Run.PickOrder.RemoveAll(x => x == id);
                    SchoolWeights.ForgetChoice(Run, id);
                }
                else
                {
                    Run.Picks[id] = n;
                    if (!Run.PickOrder.Contains(id))
                        Run.PickOrder.Add(id);
                    if (!Run.WeightPicks.Contains(id))
                        SchoolWeights.NoteChoice(Run, id);
                }
                RogueLog.Info($"[debug] set {id}={n}");
            }
            RebuildStats();
            Systems.StatApplier.ForceNextTick();
            MarkDirty();
            Push("调试：卡牌层数已设置", Color.cyan);
        }

        public static void DebugOfferConfigured()
        {
            if (!HasRun)
                return;
            if (HeirloomOpen)
            {
                Push("传家宝待选中：调试选项被忽略", Color.cyan);
                return;
            }
            Plugin.Cfg.Reload();
            var ids = Plugin.OfferCards.Value.Split(',', StringSplitOptions.RemoveEmptyEntries | StringSplitOptions.TrimEntries);
            var cards = ids.Select(UpgradeCatalog.Get).Where(u => u != null && Run.Stacks(u.Id) < u.MaxStacks).ToList();
            var unknown = ids.Where(id => UpgradeCatalog.Get(id) == null).ToList();
            if (unknown.Count > 0)
                RogueLog.Warn("OfferCards: unknown ids " + string.Join(",", unknown));
            if (cards.Count == 0)
            {
                Push("调试：OfferCards 里没有可用的卡", Color.cyan);
                return;
            }
            RequeueCurrentOffer();
            Run.CurrentOffer = cards.Take(MaxOfferSize).Select(u => u.Id).ToList();
            Push($"调试：给出指定的 {Run.CurrentOffer.Count} 张卡", Color.cyan);
            MarkDirty();
        }

        /// <summary>Replaces the current offer with unlocked fusion and king cards so they can be tested directly.</summary>
        public static void DebugOfferHighTier()
        {
            if (!HasRun)
                return;
            if (HeirloomOpen)
            {
                Push("传家宝待选中：调试选项被忽略", Color.cyan);
                return;
            }
            var cards = UpgradeCatalog.All
                .Where(u => (u.Tier == Tier.Fusion || u.IsKing) && IsAvailable(u))
                .OrderBy(_ => Rng.Next())
                .Take(Math.Max(3, ChoiceCount))
                .ToList();
            if (cards.Count == 0)
            {
                Push("调试：还没有解锁任何融合卡或王卡", Color.cyan);
                return;
            }
            RequeueCurrentOffer();
            Run.CurrentOffer = cards.Select(u => u.Id).ToList();
            Push($"调试：给出 {cards.Count} 张已解锁的融合/王卡", Color.cyan);
            MarkDirty();
        }

        /// <summary>Debug offers replace the open one; give the replaced draft back so it isn't lost.</summary>
        static bool debugOfferOpen;

        static void RequeueCurrentOffer()
        {
            if (Run.CurrentOffer.Count > 0 && !debugOfferOpen)
            {
                if (Run.OfferIsHeirloom)
                    Run.PendingHeirloom++;
                else
                    Run.PendingDrafts++;
                Run.OfferIsHeirloom = false;
            }
            debugOfferOpen = true;
        }

        /// <summary>Logs every stat that differs from neutral, plus run counters, to compare before/after reloads.</summary>
        public static void DebugDumpStats()
        {
            if (!HasRun)
                return;
            RogueLog.Info("[negative] " + NegativeEffects.Dump());
            RogueLog.Info(Systems.TreasuryBank.Dump() + $"; [difficulty] equivDays={Run.EquivDays:0.##}");
            var neutral = new RogueStats();
            var diffs = typeof(RogueStats).GetFields()
                .Where(f => !f.FieldType.IsArray) // SchoolPoints: printed by SynergyEffects.Dump
                .Select(f => (f.Name, Now: f.GetValue(Stats), Base: f.GetValue(neutral)))
                .Where(x => !Equals(x.Now, x.Base))
                .Select(x => $"{x.Name}={x.Now}");
            RogueLog.Info($"[stats] dawn={Run.DawnCount} picks={Run.PickOrder.Count} drafts={Run.PendingDrafts} " +
                          $"redMoons={Run.RedMoonsSurvived} loan={Run.LoanDawnsLeft} night={IsNight} redMoon={IsRedMoon} " +
                          $"econPoints={Stats.EconPoints} purseLevel={Stats.PurseLevel} spare={Run.SpareCoins} " +
                          $"knightThornsDmg={DamageHooks.KnightThornsDamage(Stats)} land={GameAccess.CurrentLand} coins={GameAccess.Coins(GameAccess.MainPlayer())} " +
                          CoinPair() +
                          $" walls={Systems.KingdomEffects.WallCount} strongWalls={Systems.KingdomEffects.StrongWalls} farmlands={Systems.StatApplier.FarmlandCount} kingX={GameAccess.MainPlayer()?.transform.position.x:F1}");
            RogueLog.Info("[stats] " + string.Join(" ", diffs));
            RogueLog.Info("[stats] picks: " + string.Join(",", Run.PickOrder));
            DumpLegacy();
            try { DifficultyManager.Dump("Shift+F11"); }
            catch (Exception ex) { RogueLog.Warn("DifficultyDump: " + ex.Message); }
            try { StatApplier.DumpPrices(); }
            catch (Exception ex) { RogueLog.Warn("DumpPrices: " + ex.Message); }
            try { Systems.KingdomEffects.DumpWalls(); }
            catch (Exception ex) { RogueLog.Warn("DumpWalls: " + ex.Message); }
            try { Systems.RogueDebug.DumpBorders(); }
            catch (Exception ex) { RogueLog.Warn("DumpBorders: " + ex.Message); }
            try { Systems.VoyageEffects.Dump(); }
            catch (Exception ex) { RogueLog.Warn("VoyageDump: " + ex.Message); }
            try { Systems.SynergyEffects.Dump(); }
            catch (Exception ex) { RogueLog.Warn("SynergyDump: " + ex.Message); }
            try { Systems.RogueDebug.DumpNear(); Systems.RogueDebug.DumpFarms(); Systems.RogueDebug.DumpUnits(); }
            catch (Exception ex) { RogueLog.Warn("DebugTools dump: " + ex.Message); }
            try { Systems.ShopStock.Dump(); }
            catch (Exception ex) { RogueLog.Warn("ShopDump: " + ex.Message); }
            Push("调试：属性已写入日志", Color.cyan);
        }

        /// <summary>Shift+F11 [legacy] line: shop purchases and the run-side flags they feed.</summary>
        public static void DumpLegacy()
        {
            var meta = Meta;
            if (meta == null)
                return;
            RogueLog.Info($"[legacy] points total={meta.Legacy} spent={meta.LegacySpent} available={LegacyShop.Available} runsFinished={meta.RunsFinished} crownLevel={CrownLevel.Current}");
            RogueLog.Info("[legacy] owned: " + (meta.LegacyUpgrades.Count == 0 ? "(none)" : string.Join(" ", LegacyShop.Items.Where(i => LegacyShop.Level(i.Id) > 0).Select(i => $"{i.Id}={LegacyShop.Level(i.Id)}/{i.MaxLevel}"))));
            RogueLog.Info("[legacy] shop: " + string.Join(" | ", LegacyShop.Items.Select(i => $"{i.Name}×{i.MaxLevel}")));
            RogueLog.Info($"[followup] veteranMax={VeteranLook.MaxStacks} thornBonus={Stats?.WallThornBonus} towerHaste={Stats?.TowerArcherHaste} mason={Stats?.MasonSong} autumnWork={1f / 0.9f:0.00}");
            try { VeteranLook.ProbeCapOne(); }
            catch (Exception ex) { RogueLog.Warn("veteran cap probe: " + ex.Message); }
            try { DifficultyHooks.DumpShoreClassify(); }
            catch (Exception ex) { RogueLog.Warn("shore classify: " + ex.Message); }
            try { StatApplier.DumpTowerHaste(); }
            catch (Exception ex) { RogueLog.Warn("tower haste probe: " + ex.Message); }
            if (Run != null)
                RogueLog.Info($"[legacy] run: open={Run.LegacyOpen} applied={Run.LegacyApplied} pendingHeirloom={Run.PendingHeirloom} pityMisses={Run.PityMisses} " +
                              $"preferredSchool='{Run.PreferredSchool}' kingCap={CardRules.KingCap} foresight={LegacyShop.ForesightOwned} rerollCharges={Run.RerollCharges} rerollsThisIsland={Run.PaidRerolls} veterans={string.Join(",", Run.Veterans.Select(kv => kv.Key + "=" + kv.Value))}");
            if (LastResult != null)
                RogueLog.Info("[legacy] last result: " + LastResult.Describe());
        }

        /// <summary>Debug (Shift+F5): open the legacy shop mid-run, paused; confirming just closes it.</summary>
        public static void DebugOpenLegacy()
        {
            if (!HasRun)
                return;
            DebugLegacyPanel = !DebugLegacyPanel;
            Push(DebugLegacyPanel ? "调试：打开传承面板（游戏暂停；确认只关闭，不重复发放开局效果）" : "调试：关闭传承面板", Color.cyan);
        }

        /// <summary>Debug (Ctrl+F5): +100 legacy points.</summary>
        public static void DebugGrantLegacy(int amount = 100)
        {
            Meta ??= RunStore.LoadMeta();
            Meta.Legacy += amount;
            RunStore.SaveMeta(Meta);
            RogueLog.Info($"Debug: legacy +{amount} (total {Meta.Legacy}, available {LegacyShop.Available})");
            Push($"调试：传承点 +{amount}（可用 {LegacyShop.Available}）", Color.cyan);
        }

        /// <summary>Confirm button / Enter in the shop.</summary>
        public static void ConfirmLegacy()
        {
            if (!HasRun)
                return;
            if (Run.LegacyOpen)
            {
                LegacyShop.ConfirmStart(Run);
                LastResult = null;
            }
            DebugLegacyPanel = false;
        }

        // ───────────── Drafting ─────────────

        public const int MaxOfferSize = 6;

        /// <summary>3 + extra choices (never below 2). 王室顾问、远洋商路：选中之后每次抽卡都多 1 个，不再隔一次。</summary>
        private static int ChoiceBonus =>
            (Stats != null && Stats.ExtraDraftChoices > 0 ? 1 : 0) + (Stats != null && Stats.SeaRoute ? 1 : 0);

        public static int ChoiceCount => Math.Max(2, Math.Min(MaxOfferSize, 3 + ChoiceBonus));

        public static bool IsAvailable(UpgradeDef def) => CardRules.IsAvailable(def, Run.Picks);

        public static float CardWeight(UpgradeDef def) => def == null ? 0f : Weight(def);

        private static float Weight(UpgradeDef def)
        {
            float w = def.IsKing || def.FusionKing ? 2f : def.Rarity switch { Rarity.Common => 10f, Rarity.Rare => 6f, _ => 3f };
            if (def.IsKing && CardRules.KingWeightBoost(Run, def))
                w *= 5f;
            if (def.IsRepeatable && Run.Stacks(def.Id) > 0)
                w *= 0.6f;
            if (def.Tier != Tier.Basic || CardRules.SchoolCards(Run.Picks, def.School) > 0)
                w *= 1.8f;
            w *= SchoolWeights.Factor(Run, def);
            // 流派偏好：选中的融合路线上，每个流派的卡都更常出现（融合卡沾到其中一派也算）。
            var prefLine = CardRules.FusionPrefOf(Run.PreferredSchool);
            if (prefLine != null)
            {
                foreach (var school in prefLine.Schools)
                {
                    if (!def.HasSchool(school))
                        continue;
                    w *= LegacyShop.SchoolWeight;
                    break;
                }
            }
            return w;
        }

        private static bool IsEpic(UpgradeDef def) => def != null && def.Rarity == Rarity.Epic;

        /// <summary>远洋商路的加选项已经算进 <see cref="ChoiceCount"/>，定期抽卡不再另加一次。</summary>
        private static int PeriodicExtraChoices => 0;

        private static List<string> BuildOffer()
        {
            var pool = UpgradeCatalog.All.Where(IsAvailable).ToList();
            var offer = new List<string>();
            var count = Math.Min(Math.Min(MaxOfferSize, ChoiceCount + PeriodicExtraChoices), pool.Count);

            // Prefer one card per school so every draft is a real choice of direction.
            var schools = new HashSet<School>();
            while (offer.Count < count)
            {
                var pick = WeightedPick(pool.Where(u => !offer.Contains(u.Id) && !schools.Contains(u.School)).ToList());
                if (pick == null)
                    break;
                offer.Add(pick.Id);
                schools.Add(pick.School);
            }
            while (offer.Count < count)
            {
                var pick = WeightedPick(pool.Where(u => !offer.Contains(u.Id)).ToList());
                if (pick == null)
                    break;
                offer.Add(pick.Id);
            }
            foreach (var id in offer)
            {
                var shown = UpgradeCatalog.Get(id);
                if (shown != null && shown.IsKing && CardRules.KingWeightBoost(Run, shown))
                    RogueLog.Info($"[KingdomRogue] [offer] king weight x5 {shown.Id}");
            }

            // 史诗保底 (legacy): after PityThreshold picked drafts without an Epic card, this one must contain one.
            if (LegacyShop.PityOwned && Run.PityMisses >= LegacyShop.PityThreshold && offer.Count > 0 && !offer.Any(id => IsEpic(UpgradeCatalog.Get(id))))
            {
                var epic = WeightedPick(pool.Where(u => IsEpic(u) && !offer.Contains(u.Id)).ToList());
                if (epic != null)
                {
                    // Replace a random slot so the offer size and school spread stay as they were.
                    offer[Rng.Next(offer.Count)] = epic.Id;
                    RogueLog.Info($"Pity: forced epic {epic.Id} (misses={Run.PityMisses})");
                }
            }

            ForceFusionKing(offer, pool);
            return offer;
        }

        private static List<string> BuildKingOffer()
        {
            CardRules.AllowKings = true;
            try
            {
                var slots = ChoiceCount;
                var kings = UpgradeCatalog.All.Where(u => (u.IsKing || u.FusionKing) && IsAvailable(u)).ToList();
                var offer = new List<string>();
                var left = kings.ToList();
                while (offer.Count < slots && left.Count > 0)
                {
                    var pick = WeightedPick(left);
                    if (pick == null)
                        break;
                    offer.Add(pick.Id);
                    left.RemoveAll(u => u.Id == pick.Id);
                }
                if (offer.Count < slots)
                {
                    var pad = UpgradeCatalog.All.Where(u => !u.IsKing && !u.FusionKing && IsAvailable(u)
                        && (u.Rarity == Rarity.Rare || u.Tier == Tier.Fusion)).ToList();
                    while (offer.Count < slots)
                    {
                        var pick = WeightedPick(pad.Where(u => !offer.Contains(u.Id)).ToList());
                        if (pick == null)
                            break;
                        offer.Add(pick.Id);
                    }
                }
                if (offer.Count < slots)
                {
                    var any = UpgradeCatalog.All.Where(u => !u.IsKing && !u.FusionKing && IsAvailable(u) && !offer.Contains(u.Id)).ToList();
                    while (offer.Count < slots)
                    {
                        var pick = WeightedPick(any);
                        if (pick == null)
                            break;
                        offer.Add(pick.Id);
                        any.RemoveAll(u => u.Id == pick.Id);
                    }
                }
                RogueLog.Info($"[draft] king offer eligible={kings.Count} shown=[{string.Join(",", offer)}]");
                return offer;
            }
            finally
            {
                CardRules.AllowKings = false;
            }
        }

        private static void ForceFusionKing(List<string> offer, List<UpgradeDef> pool)
        {
            var kings = pool.Where(u => u.FusionKing).ToList();
            var ownedFusion = Run?.Picks != null && UpgradeCatalog.All.Any(u => u.FusionKing && Run.Picks.TryGetValue(u.Id, out var n) && n > 0);
            RogueLog.Info($"[offer] fusion kings available=[{string.Join(",", kings.Select(k => k.Id))}] wait={Run?.FusionKingWait ?? 0} ownedFusion={ownedFusion} offer={offer.Count}");
            // 王卡、进阶王卡和融合王卡只在熬过定期血月的抽卡里出现。
        }

        /// <summary>Debug stand-in for sailing: run the real land-change path once, then show the weights did not move.</summary>
        public static void DebugLandKeep()
        {
            if (!HasRun)
                return;
            var land = GameAccess.CurrentLand;
            if (land < 0)
            {
                RogueLog.Info("[random] land-keep skipped, no island");
                return;
            }
            Run.WhimRaw ??= new System.Collections.Generic.List<int>();
            if (Run.WhimRaw.Count < 4)
            {
                Run.WhimRaw.Clear();
                for (var i = 0; i < 4; i++)
                    Run.WhimRaw.Add(UnityEngine.Random.Range(-20, 41));
            }
            var whim = string.Join(",", Run.WhimRaw);
            var before = SchoolWeights.Dump(Run);
            var spare = Run.SpareCoins;
            var from0 = Run.SpareFrom0;
            var from1 = Run.SpareFrom1;
            var spareSave = Run.SpareCoinsAtSave;
            var drafts = Run.PendingDrafts;
            var charges = Run.RerollCharges;
            var paid = Run.PaidRerolls;
            var shore = Run.ShoreLand;
            var move = Run.ShoreMoveLeft;
            var hunt = Run.ShoreHuntLeft;
            var pay = Run.ShorePayLeft;
            var battleLand = Run.LandingBattleLand;
            var battleLeft = Run.LandingBattleLeft;
            Run.VisitedLands ??= new System.Collections.Generic.HashSet<int>();
            Run.VisitedLands.Add(land);
            Run.LastLand = land == 0 ? 1 : 0;
            DetectLandChange();
            Run.SpareCoins = spare;
            Run.SpareFrom0 = from0;
            Run.SpareFrom1 = from1;
            Run.SpareCoinsAtSave = spareSave;
            Run.PendingDrafts = drafts;
            Run.RerollCharges = charges;
            Run.PaidRerolls = paid;
            Run.ShoreLand = shore;
            Run.ShoreMoveLeft = move;
            Run.ShoreHuntLeft = hunt;
            Run.ShorePayLeft = pay;
            Run.LandingBattleLand = battleLand;
            Run.LandingBattleLeft = battleLeft;
            var after = SchoolWeights.Dump(Run);
            var whimAfter = string.Join(",", Run.WhimRaw);
            RogueLog.Info($"[random] land-keep unchanged={(before == after && whim == whimAfter)} whim={whimAfter} weights {after}");
            SaveNow();
        }

        /// <summary>Ctrl+Alt+Shift+F8。跑血月登船、蓝月、权重均值和 200 次抽卡模拟。测完把抽卡次数放回去。</summary>
        public static void DebugPlaytestBatch()
        {
            if (!HasRun)
            {
                RogueLog.Info("[moon] debug skipped, no run");
                return;
            }
            var king = Run.PendingKingDrafts;
            var drafts = Run.PendingDrafts;
            var moons = Run.RedMoonsSurvived;
            var red = Run.RedMoonTonight;
            var sched = Run.ScheduledBloodMoon;
            try
            {
                Run.RedMoonTonight = true;
                Run.ScheduledBloodMoon = true;
                NoteUnpaidBloodMoon("debug-sail");
                SettleSurvivedMoon(toast: false);
                RogueLog.Info($"[moon] debug-sail kingDrafts +{Run.PendingKingDrafts - king} expect=1");
                Run.PendingKingDrafts = king;
                Run.PendingDrafts = drafts;
                Run.RedMoonsSurvived = moons;
                Run.RedMoonTonight = true;
                Run.ScheduledBloodMoon = false;
                SettleSurvivedMoon(toast: false);
                RogueLog.Info($"[moon] debug-revenge kingDrafts +{Run.PendingKingDrafts - king} expect=0");
                Run.PendingKingDrafts = king;
                Run.PendingDrafts = drafts;
                Run.RedMoonsSurvived = moons;
                Run.RedMoonTonight = false;
                Run.ScheduledBloodMoon = false;
                Systems.DifficultyHooks.DebugForceBlue = true;
                SettleBlueMoon(toast: false, once: false);
                RogueLog.Info($"[moon] debug-blue kingDrafts +{Run.PendingKingDrafts - king} expect=1");
            }
            finally
            {
                Run.PendingKingDrafts = king;
                Run.PendingDrafts = drafts;
                Run.RedMoonsSurvived = moons;
                Run.RedMoonTonight = red;
                Run.ScheduledBloodMoon = sched;
                Systems.DifficultyHooks.DebugForceBlue = false;
            }
            DebugFactorSample();
            DebugDraftSim("live");
            var savedWeights = Run.SchoolWeight == null ? null : new System.Collections.Generic.List<int>(Run.SchoolWeight);
            try
            {
                SchoolWeights.Ensure(Run);
                for (var i = 0; i < Run.SchoolWeight.Count; i++)
                    Run.SchoolWeight[i] = SchoolWeights.Start;
                Run.SchoolWeight[(int)School.Random] = 40;
                DebugDraftSim("random40");
            }
            finally
            {
                if (savedWeights != null)
                    Run.SchoolWeight = savedWeights;
            }
            var train = UpgradeCatalog.Get("hunt_training");
            var omen = UpgradeCatalog.Get("blood_omen");
            var basic = UpgradeCatalog.Get("rnd_basic");
            var kingCard = UpgradeCatalog.Get("king_random");
            var fusion = UpgradeCatalog.Get("rnd_fusion");
            var schoolFusion = UpgradeCatalog.Get("rnd_hunt");
            RogueLog.Info($"[offer] removed hunt_training={train == null} blood_omen={omen == null} rnd_basic max={basic?.MaxStacks} rnd_fusion max={fusion?.MaxStacks} rnd_hunt max={schoolFusion?.MaxStacks} king_random max={kingCard?.MaxStacks}");
            Systems.DraftTriggers.DebugListPortals();
            UI.GamepadInput.DebugOfferSwitch();
        }

        private static void DebugFactorSample()
        {
            var run = new RunState();
            SchoolWeights.Ensure(run);
            run.SchoolWeight[(int)School.Hunt] = 20;
            run.SchoolWeight[(int)School.Archery] = 10;
            var fusion = SchoolWeights.Factor(run, UpgradeCatalog.Get("fk_double"));
            var single = SchoolWeights.Factor(run, UpgradeCatalog.Get("hunt_instinct"));
            RogueLog.Info($"[offer] factor fk_double hunt=20 archery=10 => {fusion:0.00} expect=1.50 mean=(20+10)/2/10");
            RogueLog.Info($"[offer] factor hunt_instinct hunt=20 => {single:0.00} expect=2.00");
        }

        private static void DebugDraftSim(string label)
        {
            var counts = new System.Collections.Generic.Dictionary<string, int>();
            var offersWithRandom = 0;
            for (var i = 0; i < 200; i++)
            {
                var hit = false;
                foreach (var id in SampleOffer())
                {
                    var def = UpgradeCatalog.Get(id);
                    if (def == null || !def.HasSchool(School.Random))
                        continue;
                    hit = true;
                    counts.TryGetValue(id, out var n);
                    counts[id] = n + 1;
                }
                if (hit)
                    offersWithRandom++;
            }
            var parts = new System.Collections.Generic.List<string>();
            foreach (var kv in counts)
                parts.Add(kv.Key + ":" + kv.Value);
            parts.Sort();
            RogueLog.Info($"[offer] sim {label} n=200 offersWithRandom={offersWithRandom} weights {SchoolWeights.Dump(Run)} cards={string.Join(",", parts)}");
        }

        private static List<string> SampleOffer()
        {
            var pool = UpgradeCatalog.All.Where(IsAvailable).ToList();
            var offer = new List<string>();
            var count = Math.Min(Math.Min(MaxOfferSize, ChoiceCount), pool.Count);
            var schools = new System.Collections.Generic.HashSet<School>();
            while (offer.Count < count)
            {
                var pick = WeightedPick(pool.Where(u => !offer.Contains(u.Id) && !schools.Contains(u.School)).ToList());
                if (pick == null)
                    break;
                offer.Add(pick.Id);
                schools.Add(pick.School);
            }
            while (offer.Count < count)
            {
                var pick = WeightedPick(pool.Where(u => !offer.Contains(u.Id)).ToList());
                if (pick == null)
                    break;
                offer.Add(pick.Id);
            }
            return offer;
        }

        /// <summary>Builds one offer against a blank run so the log shows the starting school weights.</summary>
        public static void DebugFreshSchoolWeight()
        {
            var saved = Run;
            try
            {
                Run = new RunState();
                SchoolWeights.Rebuild(Run);
                var offer = BuildOffer();
                var even = Run.SchoolWeight != null && Run.SchoolWeight.Count > 0 && Run.SchoolWeight.TrueForAll(n => n == SchoolWeights.Start);
                RogueLog.Info("[offer] school-weight " + SchoolWeights.Dump(Run) + (even ? " relative=same-as-card-weight" : "")
                    + " fresh=1 offer=" + string.Join(",", offer));
            }
            finally
            {
                Run = saved;
            }
        }

        private static void GenerateOffer(bool advanceAdvisor)
        {
            var king = Run != null && Run.OfferIsKingDraft;
            if (advanceAdvisor && Run != null)
                Run.DraftSerial++;
            Run.CurrentOffer = king ? BuildKingOffer() : BuildOffer();
            Run.OfferIsHeirloom = false;
            Run.OfferIsKingDraft = king;
            if (Run != null)
            {
                var weights = SchoolWeights.Dump(Run);
                var even = Run.SchoolWeight != null && Run.SchoolWeight.Count > 0 && Run.SchoolWeight.TrueForAll(n => n == SchoolWeights.Start);
                RogueLog.Info("[offer] school-weight " + weights + (even ? " relative=same-as-card-weight" : ""));
            }
            if (PeriodicExtraChoices > 0)
                RogueLog.Info($"[draft] periodic offer: 远洋商路 +{PeriodicExtraChoices} choices -> {Run.CurrentOffer.Count} cards");
            if (Run != null)
                RogueLog.Info(CardRules.FusionDraftLine(Run.Picks, Run.FusionKingWait, advanceAdvisor, Run.CurrentOffer));
        }

        /// <summary>传家宝: 3 random basic cards (different schools where possible), pick 1; no reroll.</summary>
        private static void GenerateHeirloomOffer()
        {
            var pool = UpgradeCatalog.All.Where(u => u.Tier == Tier.Basic && IsAvailable(u)).ToList();
            var offer = new List<string>();
            var schools = new HashSet<School>();
            while (offer.Count < 3 && pool.Count > offer.Count)
            {
                var cands = pool.Where(u => !offer.Contains(u.Id) && !schools.Contains(u.School)).ToList();
                if (cands.Count == 0)
                    cands = pool.Where(u => !offer.Contains(u.Id)).ToList();
                var pick = cands[Rng.Next(cands.Count)];
                offer.Add(pick.Id);
                schools.Add(pick.School);
            }
            if (offer.Count == 0)
                return;
            Run.CurrentOffer = offer;
            Run.OfferIsHeirloom = true;
            Push("传家宝：从 3 张基础卡中选 1 张", new Color(1f, 0.85f, 0.3f));
            RogueLog.Info("Heirloom offer: " + string.Join(",", offer));
        }

        /// <summary>Debug (I3): repeats the simulation once per biome with the map forced, logging how often each map-bound card appeared.</summary>
        private static void DebugSimulateBiomes(int n)
        {
            var mapCards = UpgradeCatalog.All.Where(u => u.RequiresUnits != UnitKind.None).ToList();
            var saved = MapUnits.ForcedBiome;
            try
            {
                for (var b = MapUnits.OakAndBirch; b <= MapUnits.Greece; b++)
                {
                    MapUnits.ForcedBiome = b;
                    var counts = new Dictionary<string, int>();
                    for (var i = 0; i < n; i++)
                        foreach (var id in BuildOffer())
                            counts[id] = counts.TryGetValue(id, out var c) ? c + 1 : 1;
                    RogueLog.Info($"[draftsim/biome] biome={b} {MapUnits.BiomeName(b)} units={MapUnits.Current}: " +
                                  string.Join(" ", mapCards.Select(u => $"{u.Id}={(counts.TryGetValue(u.Id, out var c) ? c : 0)}")));
                }
            }
            finally
            {
                MapUnits.ForcedBiome = saved;
            }
        }

        /// <summary>Debug: builds <paramref name="n"/> offers from the current picks (state untouched) and logs how often each card appeared.</summary>
        public static void DebugSimulateDrafts(int n)
        {
            if (!HasRun)
                return;
            var counts = new Dictionary<string, int>();
            for (var i = 0; i < n; i++)
                foreach (var id in BuildOffer())
                    counts[id] = counts.TryGetValue(id, out var c) ? c + 1 : 1;
            RogueLog.Info($"[draftsim] {n} offers, picks={Run.PickOrder.Count}: " +
                          string.Join(" ", counts.OrderByDescending(kv => kv.Value).Select(kv => $"{kv.Key}={kv.Value}")));
            RogueLog.Info("[draftsim] current map: " + MapUnits.Dump());
            DebugSimulateBiomes(n);
            var guarded = UpgradeCatalog.All.Where(u => u.Requires != null).Select(u => $"{u.Id}(needs {u.Requires}: {(Run.Stacks(u.Requires) > 0 ? "owned" : "missing")}, appeared {(counts.TryGetValue(u.Id, out var c) ? c : 0)})");
            RogueLog.Info("[draftsim] guarded cards: " + string.Join("; ", guarded));
            Push($"调试：模拟 {n} 次抽卡，结果已写入日志", Color.cyan);
        }

        /// <summary>临时补一张箭雨王卡，看第 5 次正式抽卡是不是必有融合王卡。测完把卡和计数放回去。</summary>
        public static void DebugFusionPity()
        {
            if (!HasRun)
                return;
            var run = Run;
            var wait = run.FusionKingWait;
            var had = run.Picks.TryGetValue("king_volley", out var old);
            try
            {
                run.Picks["king_volley"] = Math.Max(1, old);
                if (!run.PickOrder.Contains("king_volley"))
                    run.PickOrder.Add("king_volley");
                var early = 0;
                run.FusionKingWait = 0;
                for (var i = 0; i < 20; i++)
                {
                    if (BuildOffer().Any(id => UpgradeCatalog.Get(id)?.FusionKing == true))
                        early++;
                }
                var fifth = 0;
                for (var trial = 0; trial < 20; trial++)
                {
                    run.FusionKingWait = 0;
                    List<string> last = null;
                    for (var d = 0; d < 5; d++)
                    {
                        if (UpgradeCatalog.All.Any(u => u.FusionKing && IsAvailable(u)))
                            run.FusionKingWait++;
                        last = BuildOffer();
                    }
                    if (last != null && last.Any(id => UpgradeCatalog.Get(id)?.FusionKing == true))
                        fifth++;
                }
                RogueLog.Info($"[fusion] wait0 {early}/20 fifth {fifth}/20");
            }
            finally
            {
                run.FusionKingWait = wait;
                if (had)
                    run.Picks["king_volley"] = old;
                else
                {
                    run.Picks.Remove("king_volley");
                    run.PickOrder.RemoveAll(x => x == "king_volley");
                }
            }
        }

        /// <summary>篡位 (K7, former 背叛之约 without its cost): one random king the rules would not yet allow, within the king cap.</summary>
        public static void UsurpKing()
        {
            if (!HasRun)
                return;
            var king = CardRules.KingCards(Run.Picks) >= CardRules.KingCap
                ? null
                : UpgradeCatalog.All
                    .Where(d => d.Tier == Tier.King && Run.Stacks(d.Id) == 0)
                    .OrderByDescending(d => CardRules.SchoolCards(Run.Picks, d.School))
                    .ThenBy(_ => Rng.Next())
                    .FirstOrDefault();
            if (king != null)
            {
                Run.Picks[king.Id] = 1;
                Run.PickOrder.Add(king.Id);
                try { king.OnAcquire?.Invoke(1); }
                catch (Exception ex) { RogueLog.Error($"OnAcquire {king.Id}: {ex}"); }
            }
            RebuildStats();
            Push(king != null ? $"篡位：获得王卡「{king.Name}」" : "篡位：王卡已满，没有获得王卡", SchoolColor(School.Blood), 8f);
            RogueLog.Info($"Usurp: gained {king?.Id ?? "none"} (king schools {CardRules.KingCards(Run.Picks)}/{CardRules.KingCap})");
            RogueLog.Info($"[kingcap] schools={CardRules.KingCards(Run.Picks)} cap={CardRules.KingCap}");
        }

        /// <summary>J7: an end-of-map cliff portal / cave was destroyed (see Systems/DraftTriggers): +1 draft. Ordinary portals give nothing.</summary>
        public static void OnSpecialPortalDestroyed(string what)
        {
            if (!HasRun)
                return;
            Run.PendingDrafts++;
            Push($"{what}！获得 1 次额外抽卡", new Color(0.5f, 0.9f, 1f), 6f);
            RogueLog.Info($"[draft] +1 ({what})");
            MarkDirty();
            Systems.StatApplier.ForceNextTick();
        }

        private static UpgradeDef WeightedPick(List<UpgradeDef> candidates)
        {
            if (candidates.Count == 0)
                return null;
            var total = candidates.Sum(Weight);
            var roll = (float)Rng.NextDouble() * total;
            foreach (var c in candidates)
            {
                roll -= Weight(c);
                if (roll <= 0f)
                    return c;
            }
            return candidates[candidates.Count - 1];
        }

        public const int BaseRerollsPerIsland = 3;

        /// <summary>J4: a new island (not the first one, that is handled at the start of the run) gives 3 reroll charges + bonds/legacy; the island's reroll count resets.</summary>
        private static void GrantIslandRerolls()
        {
            var n = BaseRerollsPerIsland + Stats.RerollsPerIsland;
            Run.RerollCharges += n;
            Run.PaidRerolls = 0;
            Push($"新岛屿：重抽次数 +{n}（现有 {Run.RerollCharges}）", new Color(0.5f, 0.9f, 1f));
            RogueLog.Info($"Island rerolls +{n} -> charges {Run.RerollCharges}");
        }

        /// <summary>Coins one reroll costs now: 2 + 2 per reroll already used on this island.</summary>
        public static int RerollCost => Math.Max(0, 2 + Run.PaidRerolls * 2 - (Stats?.EdictDiscount ?? 0));

        /// <summary>A reroll needs a charge AND the coins; the offer panel greys the reroll hint out otherwise.</summary>
        public static bool CanReroll
        {
            get
            {
                if (!HasRun || Run.RerollCharges <= 0)
                    return false;
                var player = GameAccess.MainPlayer();
                return player?.wallet != null && player.wallet.Coins >= RerollCost;
            }
        }

        public static void Reroll()
        {
            if (!OfferOpen || Run.OfferIsHeirloom)
                return;
            if (Run.RerollCharges <= 0)
            {
                Push("没有重抽次数了（登上新岛可获得）", Color.red);
                return;
            }
            var player = GameAccess.MainPlayer();
            var cost = RerollCost;
            if (player == null || player.wallet == null || player.wallet.Coins < cost)
            {
                Push($"金币不足，重抽需要 {cost} 枚", Color.red);
                return;
            }
            player.wallet.RemoveCurrency(CurrencyType.Coins, cost);
            Run.RerollCharges--;
            Run.PaidRerolls++;
            GenerateOffer(false);
            MarkDirty();
        }

        public static void Pick(int index, string via = "pad")
        {
            if (!OfferOpen || index < 0 || index >= Run.CurrentOffer.Count)
                return;
            var def = UpgradeCatalog.Get(Run.CurrentOffer[index]);
            if (!Run.OfferIsHeirloom)
            {
                // 史诗保底 bookkeeping: a draft whose offer showed an Epic card resets the counter, otherwise it counts as a miss.
                Run.PityMisses = Run.CurrentOffer.Any(id => IsEpic(UpgradeCatalog.Get(id))) ? 0 : Run.PityMisses + 1;
            }
            Run.CurrentOffer = new List<string>();
            Run.OfferIsHeirloom = false;
            Run.OfferIsPeriodic = false;
            if (def == null)
                return;

            var unlocked = CardRules.UnlockedBy(def, Run.Picks);
            var stacks = Run.Stacks(def.Id) + 1;
            Run.Picks[def.Id] = stacks;
            Run.PickOrder.Add(def.Id);
            SchoolWeights.NoteChoice(Run, def.Id);
            RebuildStats();

            try { def.OnAcquire?.Invoke(stacks); }
            catch (Exception ex) { RogueLog.Error($"OnAcquire {def.Id}: {ex}"); }
            try { Systems.RandomSchool.ResolvePick(def); }
            catch (Exception ex) { RogueLog.Error($"RandomSchool {def.Id}: {ex}"); }

            Push($"获得：{def.Name}{(def.MaxStacks > 1 && !def.IsRepeatable ? $" Lv{stacks}" : "")}", SchoolColor(def.School));
            if (unlocked.Count > 0)
                Push($"◆ 解锁 {unlocked.Count} 张新卡：{string.Join("、", unlocked.Take(4).Select(u => u.Name))}{(unlocked.Count > 4 ? "…" : "")}",
                    new Color(1f, 0.6f, 0.2f), 8f);
            RogueLog.Info($"Picked {def.Id} ({UpgradeCatalog.SchoolLabel(def)}/{UpgradeCatalog.TierName(def.Tier)}) via={via} unlocked=[{string.Join(",", unlocked.Select(u => u.Id))}]");
            if (def.IsKing)
                RogueLog.Info($"[kingcap] schools={CardRules.KingCards(Run.Picks)} cap={CardRules.KingCap} school={def.School}");

            RunStore.SaveRun(Run);
        }

        public static void RebuildStats()
        {
            var stats = new RogueStats();
            if (Run != null)
            {
                Systems.RandomSchool.BeginRebuild(Run.Picks);
                foreach (var kv in Run.Picks)
                {
                    var def = UpgradeCatalog.Get(kv.Key);
                    if (def == null || CardRules.IsDormant(def, Run.Picks))
                        continue;
                    Systems.RandomSchool.ApplyCard(stats, def, kv.Value);
                }
            }

            // School bonds first: they set the veteran cap read by ApplyVeterans below.
            if (Run != null)
                Systems.SynergyEffects.Apply(Run, stats);
            if (Run != null)
                Systems.VoyageEffects.ApplyVeterans(Run, stats);
            NegativeEffects.Apply(stats);
            Systems.Promotions.Refresh(stats);
            Systems.CrewWork.Refresh(stats);
            stats.RerollsPerIsland += LegacyShop.Level(LegacyShop.Reroll);
            stats.InterestCap = Mathf.RoundToInt(stats.InterestCap * stats.InterestCapMult);
            if (stats.NoDiscounts)
            {
                stats.PriceDiscount = Mathf.Min(0f, stats.PriceDiscount);
                stats.ShopDiscount = 0f;
                stats.CastleDiscount = 0f;
                stats.ShieldPriceCut = 0;
            }
            stats.PriceDiscount = Mathf.Clamp(stats.PriceDiscount, -0.5f, 0.6f);
            stats.PriceSurcharge = Mathf.Clamp(stats.PriceSurcharge, 0f, 0.5f);
            stats.ArcherCooldownMult = Mathf.Max(0.35f, stats.ArcherCooldownMult);
            stats.KnightCooldownMult = Mathf.Max(0.4f, stats.KnightCooldownMult);
            Stats = stats;
            StatsChanged?.Invoke();
            Systems.StatApplier.ForceNextTick();
        }

        public static void SaveNow()
        {
            if (Run == null)
                return;
            _dirtySaveAt = -1f;
            Systems.Promotions.WriteSave();
            RunStore.SaveRun(Run);
        }

        public static void MarkDirty()
        {
            if (_dirtySaveAt < 0)
                _dirtySaveAt = Time.realtimeSinceStartup + 2f;
        }

        public static void Push(string text, Color color, float seconds = 5f)
        {
            Toasts.Add(new Toast { Text = text, Color = color, Until = Time.realtimeSinceStartup + seconds });
            if (Toasts.Count > 6)
                Toasts.RemoveAt(0);
            RogueLog.Info("[toast] " + text);
        }

        public static Color SchoolColor(School s) => s switch
        {
            School.Treasury => new Color(1f, 0.82f, 0.25f),
            School.Harvest => new Color(0.55f, 0.88f, 0.42f),
            School.Hunt => new Color(0.82f, 0.6f, 0.38f),
            School.Archery => new Color(1f, 0.42f, 0.38f),
            School.Bulwark => new Color(0.78f, 0.8f, 0.84f),
            School.Knight => new Color(0.45f, 0.68f, 1f),
            School.Siege => new Color(1f, 0.62f, 0.22f),
            School.Crown => new Color(0.78f, 0.55f, 1f),
            School.Blood => new Color(0.88f, 0.3f, 0.48f),
            School.Voyage => new Color(0.35f, 0.75f, 0.85f),
            School.Random => new Color(0.72f, 0.45f, 0.95f),
            _ => Color.white,
        };
    }
}

