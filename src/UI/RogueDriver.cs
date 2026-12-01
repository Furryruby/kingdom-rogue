using System;
using System.Linq;
using System.Text;
using Il2CppInterop.Runtime.Attributes;
using KingdomRogue.Core;
using KingdomRogue.Data;
using KingdomRogue.Run;
using KingdomRogue.Systems;
using UnityEngine;

namespace KingdomRogue.UI
{
    /// <summary>Per-frame driver for all systems plus the IMGUI draft panel, HUD and details panel.</summary>
    [RegisterTypeInIl2Cpp]
    public class RogueDriver : MonoBehaviour
    {
        private bool _showDetails;
        private int _detailsLine;
        private int _detailsPage; // F6 + Tab / LB·RB cycle the details pages, see PageNames
        private GUIStyle _badge;

        private Font _font;
        private bool _fontTried;
        private GUIStyle _title, _body, _small, _smallCenter, _cardName, _hud, _toast, _detailsStyle;
        private GUIStyle _fillPanel, _fillCard, _fillCardHover, _fillSolid;
        private Texture2D _texPanel, _texCard, _texCardHover, _texShade;
        private float _scale = 1f;
        private float _abandonArmedUntil;

        public RogueDriver(IntPtr ptr) : base(ptr) { }

        private void Update()
        {
            try
            {
                // 总开关快捷键：仅在游戏菜单（开始菜单/暂停菜单）打开时有效。
                if (GameAccess.InMenu && Input.GetKeyDown(KeyCode.F4))
                    ToggleMod();

                // Insert：开关调试模式（调试热键 + 详细战斗日志），随时可用，写回 cfg。
                if (Plugin.DebugAllowed && Input.GetKeyDown(KeyCode.Insert))
                    ToggleDebugMode();

                // 手柄：读取一次本帧输入（无手柄时几乎零开销）；菜单里长按 View 也能切换总开关。
                GamepadInput.Tick();
                RogueDebug.TickClock();

                if (!Plugin.ModEnabled.Value)
                {
                    ContractPause.Sync(false);
                    return;
                }

                HitchProbe.BeginFrame();
                FeasibilityProbe.Tick();
                RunManager.Tick();
                HitchProbe.Mark(HitchProbe.RunMgr);
                StatApplier.Tick();
                HitchProbe.Mark(HitchProbe.Stat);
                TechUnlocker.Tick();
                HitchProbe.Mark(HitchProbe.Tech);
                StructureManager.Tick();
                HitchProbe.Mark(HitchProbe.Struct);
                UnitSpawner.Tick();
                HitchProbe.Mark(HitchProbe.Spawn);
                KingdomEffects.Tick();
                HitchProbe.Mark(HitchProbe.Kingdom);
                VoyageEffects.Tick();
                HitchProbe.Mark(HitchProbe.Voyage);
                HuntEffects.Tick();
                HitchProbe.Mark(HitchProbe.Hunt);
                HarvestEffects.Tick();
                HitchProbe.Mark(HitchProbe.Harvest);
                SynergyEffects.Tick();
                HitchProbe.Mark(HitchProbe.Synergy);
                TreasuryBank.Tick();
                HitchProbe.Mark(HitchProbe.Treasury);
                DifficultyManager.Tick();
                HitchProbe.Mark(HitchProbe.DiffMgr);
                DifficultyHooks.Tick();
                HitchProbe.Mark(HitchProbe.DiffHooks);
                HandleInput();
                HitchProbe.Mark(HitchProbe.Input);
            }
            catch (Exception ex)
            {
                RogueLog.Error("RogueDriver.Update: " + ex);
            }
            finally
            {
                // Whatever happened above, the pause always follows the real contract state (or is released).
                if (RunManager.DetailsOpen != _showDetails)
                    RogueLog.Info($"[details] {(_showDetails ? "open" : "closed")} page={PageNames[_detailsPage]} draftPending={RunManager.DraftPending} timeScale={Time.timeScale:0.##}");
                if (RunManager.DetailsOpen && !_showDetails)
                    NegativeEffects.ClearNew();
                RunManager.DetailsOpen = _showDetails;
                try { ContractPause.Sync(Plugin.ModEnabled.Value && RunManager.WantsPause); }
                catch (Exception ex) { RogueLog.Warn("ContractPause.Sync: " + ex.Message); }
                try { InputGuard.SyncCursor(Plugin.ModEnabled.Value && RunManager.WantsPause); }
                catch (Exception ex) { RogueLog.Debug("InputGuard: " + ex.Message); }
            }
        }

        private void OnDestroy()
        {
            ContractPause.ForceRelease();
            GamepadInput.ForceRelease();
        }

        private void OnApplicationQuit()
        {
            ContractPause.ForceRelease();
            GamepadInput.ForceRelease();
        }

        private void LateUpdate()
        {
            if (!Plugin.ModEnabled.Value)
                return;
            HitchProbe.Start();
            DamageHooks.EndFrame();
            HitchProbe.Mark(HitchProbe.Late);
        }

        private static void ToggleMod() => Plugin.SetModEnabled(!Plugin.ModEnabled.Value);

        private static readonly string[] PageNames = { "本局强化", "流派羁绊", "负面效果" };

        private void FlipPage(int delta)
        {
            _detailsPage = (_detailsPage + delta + PageNames.Length) % PageNames.Length;
            _detailsLine = 0;
        }

        private string PageTabs()
        {
            var sb = new StringBuilder();
            for (var i = 0; i < PageNames.Length; i++)
                sb.Append(i == _detailsPage ? $"<b><color=#FFD54F>【{PageNames[i]}】</color></b> " : $"<color=#9E9E9E>{PageNames[i]}</color> ");
            sb.Append("　<color=#9E9E9E>Tab / LB·RB 切换　游戏已暂停，F6 关闭后恢复</color>");
            return sb.ToString();
        }

        private static void ToggleDebugMode()
        {
            var on = !Plugin.DebugHotkeys.Value;
            Plugin.DebugHotkeys.Value = on;
            Plugin.LogDamage.Value = on;
            RogueLog.Info($"Debug mode {(on ? "ON" : "OFF")} (Insert): DebugHotkeys={on} LogDamage={on}");
            RunManager.Push(on ? "调试模式：开（调试热键与详细日志已启用，再按 Insert 关闭）" : "调试模式：关", Color.cyan);
        }
        private void HandleInput()
        {
            if (Plugin.DebugHotkeys.Value && Input.GetKeyDown(KeyCode.F10))
            {
                var ctrl = Input.GetKey(KeyCode.LeftControl) || Input.GetKey(KeyCode.RightControl);
                var shift = Input.GetKey(KeyCode.LeftShift) || Input.GetKey(KeyCode.RightShift);
                var altF10 = Input.GetKey(KeyCode.LeftAlt) || Input.GetKey(KeyCode.RightAlt);
                if (altF10)
                {
                    // Alt+F10: give the nearest knight its bond squad specials right now (berserker on Norse, marksman archer elsewhere).
                    SynergyEffects.DebugSquad();
                }
                else if (ctrl && shift)
                {
                    var n = 0;
                    var found = 0;
                    foreach (var b in GameAccess.FindAll<ConstructionBuildingComponent>(includeInactive: true))
                    {
                        if (b == null)
                            continue;
                        found++;
                        if (b._currentBuildPoints >= b._buildPoints)
                            continue;
                        try { b.ForceComplete(); n++; }
                        catch (System.Exception ex) { RogueLog.Warn("ForceComplete: " + ex.Message); }
                    }
                    RogueLog.Info($"Debug: completed {n} scaffoldings (found {found} construction components)");
                    RunManager.Push($"调试：瞬间完成 {n} 处建造", Color.cyan);
                }
                else if (ctrl)
                    DebugEnemies(redMoon: false);
                else if (Input.GetKey(KeyCode.LeftShift) || Input.GetKey(KeyCode.RightShift))
                {
                    var n = 0;
                    foreach (var w in GameAccess.FindAll<Wall>())
                    {
                        var d = w != null ? w._damageable : null;
                        if (d == null || d.isDead)
                            continue;
                        d.hitPoints = 1;
                        n++;
                    }
                    RogueLog.Info($"Debug: {n} walls set to 1 hp");
                    RunManager.Push($"调试：{n} 座城墙血量设为 1", Color.cyan);
                }
                else
                {
                    UnitSpawner.SpawnNearPlayer("Archer", 1);
                    RunManager.Push("调试：生成 1 名弓箭手", Color.cyan);
                }
            }
            if (Plugin.DebugHotkeys.Value && Input.GetKeyDown(KeyCode.F11)
                && (Input.GetKey(KeyCode.LeftControl) || Input.GetKey(KeyCode.RightControl))
                && !Input.GetKey(KeyCode.LeftShift) && !Input.GetKey(KeyCode.RightShift))
                DebugEnemies(redMoon: true);

            var f6Ctrl = Input.GetKey(KeyCode.LeftControl) || Input.GetKey(KeyCode.RightControl);
            var f6Shift = Input.GetKey(KeyCode.LeftShift) || Input.GetKey(KeyCode.RightShift);
            var f6Alt = Input.GetKey(KeyCode.LeftAlt) || Input.GetKey(KeyCode.RightAlt);
            if (Plugin.DebugHotkeys.Value && f6Ctrl && f6Shift && Input.GetKeyDown(KeyCode.F6))
                RunManager.DebugSimulateDrafts(200);
            else if (Plugin.DebugHotkeys.Value && f6Ctrl && f6Alt && !f6Shift && Input.GetKeyDown(KeyCode.F6))
            {
                Plugin.Cfg?.Reload();
                RunManager.DebugSetCardStacks(Plugin.SetCardStacks?.Value);
            }
            else if (Input.GetKeyDown(KeyCode.F6) && !f6Ctrl && !f6Alt)
            {
                _showDetails = !_showDetails;
                _detailsLine = 0;
            }
            if (_showDetails)
            {
                if (Input.GetKeyDown(KeyCode.Tab))
                    FlipPage(Input.GetKey(KeyCode.LeftShift) || Input.GetKey(KeyCode.RightShift) ? -1 : 1);
                if (Input.GetKeyDown(KeyCode.PageDown))
                    _detailsLine += 10;
                if (Input.GetKeyDown(KeyCode.PageUp))
                    _detailsLine = Math.Max(0, _detailsLine - 10);
            }
            if (!RunManager.HasRun)
                return;

            var choiceOpen = NegativeEffects.ChoiceOpen;
            if (choiceOpen && !_choiceWasOpen)
            {
                _choiceOpenedAt = Time.realtimeSinceStartup;
                GamepadInput.ResetFocus();
                RogueLog.Info($"[negative] 先见 panel OPEN options={string.Join(",", RunManager.Run.NegativeChoice)} (game paused until picked: keys 1-2)");
            }
            _choiceWasOpen = choiceOpen;

            if (Plugin.DebugHotkeys.Value && Input.GetKeyDown(KeyCode.F5))
            {
                // Shift+F5 opens/closes the legacy shop mid-run, Ctrl+F5 gives 100 legacy points (plain F5 stays "unlocked fusion/king cards").
                // Alt+F5 family = crown-level (difficulty) debug; F3 is reserved for the voyage debug keys of main.
                var ctrl5 = Input.GetKey(KeyCode.LeftControl) || Input.GetKey(KeyCode.RightControl);
                var shift5 = Input.GetKey(KeyCode.LeftShift) || Input.GetKey(KeyCode.RightShift);
                var alt5 = Input.GetKey(KeyCode.LeftAlt) || Input.GetKey(KeyCode.RightAlt);
                if (alt5)
                {
                    if (!ctrl5 && !shift5)
                        DifficultyManager.DebugSetLevel(1);            // Alt+F5: crown level +1
                    else if (shift5 && !ctrl5)
                        DifficultyManager.DebugSetLevel(-1);           // Alt+Shift+F5: crown level -1
                    else if (ctrl5 && !shift5)
                        DifficultyManager.Dump("Alt+Ctrl+F5");         // Alt+Ctrl+F5: dump applied difficulty + blood-moon table
                    else
                        DifficultyManager.DebugUnlockAll();            // Alt+Ctrl+Shift+F5: unlock all crown levels
                }
                else if (shift5 && !ctrl5)
                    RunManager.DebugOpenLegacy();
                else if (ctrl5 && !shift5)
                    RunManager.DebugGrantLegacy(100);
            }

            // The legacy shop owns the keyboard while it is open (the game is paused): no draft, details or building keys.
            if (RunManager.LegacyPanelOpen)
            {
                LegacyPanel.HandleKeys();
                if (GamepadInput.Active)
                    LegacyPanel.HandlePad();
                if (Plugin.DebugHotkeys.Value && Input.GetKeyDown(KeyCode.F11) && (Input.GetKey(KeyCode.LeftShift) || Input.GetKey(KeyCode.RightShift))
                    && !Input.GetKey(KeyCode.LeftControl) && !Input.GetKey(KeyCode.RightControl))
                    RunManager.DumpLegacy();
                return;
            }

            // The crown selection owns the keyboard while it is open (the game is paused).
            CrownPanel.HandleKeys();
            if (RunManager.CrownPanelOpen)
            {
                if (GamepadInput.Active)
                    CrownPanel.HandlePad();
                return;
            }

            if (GamepadInput.Active)
                HandlePadMain();

            // J3: the backpack stays locked until every pending draft / contract is chosen (the game is paused meanwhile).
            if (GameAccess.IsPlaying && !RunManager.DraftPending && !Input.GetKey(KeyCode.LeftControl) && !Input.GetKey(KeyCode.RightControl)
                && !Input.GetKey(KeyCode.LeftShift) && !Input.GetKey(KeyCode.RightShift) && !Input.GetKey(KeyCode.LeftAlt) && !Input.GetKey(KeyCode.RightAlt))
            {
                if (Input.GetKeyDown(RogueKeys.BackpackCycle))
                    StructureManager.CycleBackpack();
                if (Input.GetKeyDown(RogueKeys.BackpackPlace))
                    StructureManager.TryPlaceFromBackpack();
            }

            // J3: every offer (draft, heirloom) is mandatory: it cannot be collapsed (F7 no longer does anything), skipped or saved for later.
            if (NegativeEffects.NoticePending && NoticeConfirmKey())
            {
                NegativeEffects.ConfirmNotice();
                return;
            }
            if (RunManager.OfferOpen)
            {
                NudgeFocus(RunManager.Run.CurrentOffer.Count);
                if (ConfirmKey())
                {
                    RunManager.Pick(Mathf.Clamp(GamepadInput.CardFocus, 0, Math.Max(0, RunManager.Run.CurrentOffer.Count - 1)), "keyboard");
                    StatApplier.ForceNextTick();
                    return;
                }
                for (var i = 0; i < RunManager.Run.CurrentOffer.Count && i < RunManager.MaxOfferSize; i++)
                {
                    if (Input.GetKeyDown(KeyCode.Alpha1 + i))
                    {
                        RunManager.Pick(i, "keyboard");
                        StatApplier.ForceNextTick();
                        return;
                    }
                }
                if (!RunManager.HeirloomOpen && Input.GetKeyDown(KeyCode.R))
                    RunManager.Reroll();
            }
            else if (NegativeEffects.ChoiceOpen && !ChoiceLocked)
            {
                NudgeFocus(RunManager.Run.NegativeChoice.Count);
                if (ConfirmKey())
                {
                    NegativeEffects.Choose(Mathf.Clamp(GamepadInput.CardFocus, 0, RunManager.Run.NegativeChoice.Count - 1), "keyboard");
                    return;
                }
                for (var i = 0; i < RunManager.Run.NegativeChoice.Count; i++)
                {
                    if (Input.GetKeyDown(KeyCode.Alpha1 + i))
                    {
                        NegativeEffects.Choose(i, "keyboard");
                        return;
                    }
                }
            }

            if (Plugin.DebugHotkeys.Value)
            {
                var shiftDown = Input.GetKey(KeyCode.LeftShift) || Input.GetKey(KeyCode.RightShift);
                if (Input.GetKeyDown(KeyCode.F8))
                {
                    var ctrlDown = Input.GetKey(KeyCode.LeftControl) || Input.GetKey(KeyCode.RightControl);
                    var altDown = Input.GetKey(KeyCode.LeftAlt) || Input.GetKey(KeyCode.RightAlt);
                    if (ctrlDown && altDown && !shiftDown)
                    {
                        Plugin.Cfg?.Reload();
                        NegativeEffects.DebugGrant(Plugin.GrantNegatives?.Value);
                        RunManager.Push("调试：已按配置加上负面层数", Color.cyan);
                    }
                    else if (ctrlDown && shiftDown)
                    {
                        var p = GameAccess.MainPlayer();
                        var taken = p == null ? 0 : GameAccess.TakeCoins(p, GameAccess.Coins(p));
                        RogueLog.Info($"Debug: emptied purse ({taken} coins)");
                        RunManager.Push($"调试：清空钱袋（{taken} 金币）", Color.cyan);
                    }
                    else if (ctrlDown)
                        DebugTeleport();
                    else if (shiftDown)
                        NegativeEffects.DebugDraw(NegativeKind.Periodic);
                    else if (altDown)
                        NegativeEffects.DebugDraw(NegativeKind.Blood);
                    else
                        RunManager.DebugGrantDraft();
                }
                if (Input.GetKeyDown(KeyCode.F5) && !Input.GetKey(KeyCode.LeftControl) && !Input.GetKey(KeyCode.RightControl) && !shiftDown
                    && !Input.GetKey(KeyCode.LeftAlt) && !Input.GetKey(KeyCode.RightAlt))
                    RunManager.DebugOfferHighTier();
                if (Input.GetKeyDown(KeyCode.F11))
                {
                    if (shiftDown && (Input.GetKey(KeyCode.LeftControl) || Input.GetKey(KeyCode.RightControl)))
                        DebugForceUpgradeNearest();
                    else if (shiftDown)
                        RunManager.DebugDumpStats();
                    else if (!Input.GetKey(KeyCode.LeftControl) && !Input.GetKey(KeyCode.RightControl))
                    {
                        StructureManager.PlaceAtPlayer(StructureKind.Brazier);
                        RunManager.Push("调试：在君主脚下建造了烽火台（夜间灼烧附近敌人）", Color.cyan);
                    }
                }
                var ctrl = Input.GetKey(KeyCode.LeftControl) || Input.GetKey(KeyCode.RightControl);
                var shift = Input.GetKey(KeyCode.LeftShift) || Input.GetKey(KeyCode.RightShift);
                var alt = Input.GetKey(KeyCode.LeftAlt) || Input.GetKey(KeyCode.RightAlt);
                if (!ctrl && !shift && !alt && Input.GetKeyDown(KeyCode.F9))
                    RunManager.DebugOfferConfigured();
                if (ctrl && shift && Input.GetKeyDown(KeyCode.F9))
                {
                    if (alt)
                    {
                        GameAccess.GiveCoins(GameAccess.MainPlayer(), 3, CurrencyType.Gems);
                        RogueLog.Info("Debug: +3 gems");
                        RunManager.Push("调试：+3 宝石", new Color(0.6f, 1f, 0.9f));
                    }
                    else
                    {
                        GameAccess.GiveCoins(GameAccess.MainPlayer(), 50);
                        RogueLog.Info("Debug: +50 coins");
                    }
                }
                if (!ctrl && !shift && Input.GetKeyDown(KeyCode.F2))
                    VoyageEffects.DebugSail();
                if (Input.GetKeyDown(KeyCode.F3))
                {
                    if (alt && shift && !ctrl)
                        FeasibilityProbe.PromoteNearest();
                    else if (ctrl && shift)
                        VoyageEffects.DebugSpawnCrew();
                    else if (ctrl)
                        VoyageEffects.DebugSummon();
                    else if (shift)
                        VoyageEffects.DumpEmbarkables();
                    else
                        VoyageEffects.DebugLaunchBoat();
                }
                if (ctrl && shift && !alt && Input.GetKeyDown(KeyCode.F12))
                {
                    UnitSpawner.SpawnNearPlayer("Farmer", 1);
                    RogueLog.Info("Debug: spawned 1 farmer near the monarch (peasant promoted to Farmer)");
                    RunManager.Push("调试：在君主身边生成 1 名农民（需要农舍才会开垦农田）", Color.cyan);
                }
                if (ctrl && alt && Input.GetKeyDown(KeyCode.F12))
                    HarvestBond.DebugSpawn(armor: shift);
                if (ctrl && shift && Input.GetKeyDown(KeyCode.F7))
                    VoyageEffects.DebugSimulateLanding();
                if (ctrl && !shift && !alt && Input.GetKeyDown(KeyCode.F7))
                    RogueDebug.ToggleFastClock();
                if (ctrl && alt && !shift && Input.GetKeyDown(KeyCode.F7))
                    RogueDebug.ToggleSlowClock();
                if (alt && !ctrl && !shift && Input.GetKeyDown(KeyCode.F7))
                    SynergyEffects.DebugAddSpare(50); // Alt+F7: +50 coins in the spare purse (needs purse level II+)
                if (shift && !ctrl && !alt && Input.GetKeyDown(KeyCode.F9))
                    HuntEffects.SpawnRabbits(RunManager.Stats, true);
                if (alt && !ctrl && !shift && Input.GetKeyDown(KeyCode.F9))
                    HuntEffects.SpawnDeer(RunManager.Stats, true);
                if (ctrl && !shift && Input.GetKeyDown(KeyCode.F9))
                {
                    StructureManager.ResetForRunEnd();
                    RunManager.ResetRunManually();
                }
            }
        }

        private static bool PlainKey() =>
            !Input.GetKey(KeyCode.LeftControl) && !Input.GetKey(KeyCode.RightControl)
            && !Input.GetKey(KeyCode.LeftShift) && !Input.GetKey(KeyCode.RightShift)
            && !Input.GetKey(KeyCode.LeftAlt) && !Input.GetKey(KeyCode.RightAlt);

        private static void NudgeFocus(int count)
        {
            if (count <= 0 || !PlainKey())
                return;
            var left = Input.GetKeyDown(KeyCode.LeftArrow) || Input.GetKeyDown(KeyCode.A);
            var right = Input.GetKeyDown(KeyCode.RightArrow) || Input.GetKeyDown(KeyCode.D);
            if (left)
                GamepadInput.CardFocus = Math.Max(0, GamepadInput.CardFocus - 1);
            if (right)
                GamepadInput.CardFocus = Math.Min(count - 1, GamepadInput.CardFocus + 1);
        }

        private static bool ConfirmKey() =>
            PlainKey() && (Input.GetKeyDown(KeyCode.Space) || Input.GetKeyDown(KeyCode.Return) || Input.GetKeyDown(KeyCode.KeypadEnter));

        private static bool NoticeConfirmKey() =>
            ConfirmKey() || (Input.GetMouseButtonDown(0));

        private void DrawNotice()
        {
            var text = NegativeEffects.NoticeText ?? "";
            var w = Px(720);
            var h = Px(160);
            var rect = new Rect((Screen.width - w) / 2f, Px(180), w, h);
            Fill(rect, _fillPanel);
            GUI.Label(new Rect(rect.x + Px(16), rect.y + Px(16), rect.width - Px(32), Px(80)),
                $"<color=#FF8A65>{text}</color>", _body);
            GUI.Label(new Rect(rect.x + Px(16), rect.y + Px(100), rect.width - Px(32), Px(40)),
                "<color=#BDBDBD>效果已经生效。按空格、回车或点击此处继续。</color>", _small);
            var ev = Event.current;
            if (ev != null && ev.type == EventType.MouseDown && ev.button == 0 && Contains(rect, ev.mousePosition))
            {
                ev.Use();
                NegativeEffects.ConfirmNotice();
            }
        }

        /// <summary>
        /// Gamepad actions for the draft / details / backpack while mod mode is on (see <see cref="GamepadInput"/>).
        /// Legacy shop and crown panels are handled by their own HandlePad.
        /// </summary>
        private void HandlePadMain()
        {
            var offerShown = RunManager.OfferOpen;
            // J3: a freshly shown offer ignores confirm/reroll for 0.6 s (the player may still be pressing A / ↓ to pay a vendor).
            var offerLocked = offerShown && RunManager.OfferLocked;
            var n = offerShown ? Math.Min(RunManager.Run.CurrentOffer.Count, RunManager.MaxOfferSize) : 0;
            GamepadInput.UiOfferShown = offerShown;
            GamepadInput.UiDetails = _showDetails;
            GamepadInput.UiBondPage = _detailsPage == 1;
            // K24: the 先见 choice shares CardFocus but has no draft cards (n = 0), so clamp to whichever panel is open.
            var focusable = n > 0 ? n : NegativeEffects.ChoiceOpen ? RunManager.Run.NegativeChoice.Count : 0;
            GamepadInput.CardFocus = focusable > 0 ? Mathf.Clamp(GamepadInput.CardFocus, 0, focusable - 1) : 0;

            if (GamepadInput.Details)
            {
                _showDetails = !_showDetails;
                _detailsLine = 0;
                GamepadInput.UiDetails = _showDetails;
            }
            if (_showDetails)
            {
                // The details panel owns the pad: ↑/↓ scroll, LB/RB cycle the pages (the keyboard's Tab / Shift+Tab), B closes it.
                if (GamepadInput.Prev)
                    FlipPage(-1);
                if (GamepadInput.Next)
                    FlipPage(1);
                if (GamepadInput.Up)
                    _detailsLine = Math.Max(0, _detailsLine - 5);
                if (GamepadInput.Down)
                    _detailsLine += 5;
                if (GamepadInput.Back)
                    _showDetails = false;
                return;
            }

            if (NegativeEffects.NoticePending)
            {
                if (GamepadInput.Confirm)
                    NegativeEffects.ConfirmNotice();
                return;
            }

            if (NegativeEffects.ChoiceOpen)
            {
                var count = RunManager.Run.NegativeChoice.Count;
                if (GamepadInput.Left)
                    GamepadInput.CardFocus = Math.Max(0, GamepadInput.CardFocus - 1);
                if (GamepadInput.Right)
                    GamepadInput.CardFocus = Math.Min(count - 1, GamepadInput.CardFocus + 1);
                if (GamepadInput.Confirm && !ChoiceLocked)
                {
                    var index = Mathf.Clamp(GamepadInput.CardFocus, 0, count - 1);
                    GamepadInput.ResetFocus();
                    GamepadInput.Pulse();
                    NegativeEffects.Choose(index);
                }
                return;
            }

            if (n > 0)
            {
                if (GamepadInput.Left)
                    GamepadInput.CardFocus = Math.Max(0, GamepadInput.CardFocus - 1);
                if (GamepadInput.Right)
                    GamepadInput.CardFocus = Math.Min(n - 1, GamepadInput.CardFocus + 1);
                if (GamepadInput.Confirm && !offerLocked)
                {
                    var index = GamepadInput.CardFocus;
                    GamepadInput.ResetFocus();
                    GamepadInput.Pulse();
                    RunManager.Pick(index, "pad");
                    StatApplier.ForceNextTick();
                    return;
                }
                if (GamepadInput.Reroll && !RunManager.HeirloomOpen && !offerLocked)
                {
                    RunManager.Reroll();
                    GamepadInput.ResetFocus();
                }
                // J3: B (collapse the draft) no longer works: an offer must be chosen.
                return;
            }

            // J3: backpack is locked while any draft / contract is pending.
            if (!RunManager.DraftPending && StructureManager.BackpackTotal > 0)
            {
                if (GamepadInput.Up || GamepadInput.Prev || (n == 0 && GamepadInput.Left))
                    StructureManager.CycleBackpack(-1);
                if (GamepadInput.Down || GamepadInput.Next || (n == 0 && GamepadInput.Right))
                    StructureManager.CycleBackpack(1);
                if ((GamepadInput.Place || (n == 0 && GamepadInput.Confirm)) && StructureManager.TryPlaceFromBackpack())
                {
                    GamepadInput.Pulse();
                    GamepadInput.ExitManual();
                    return;
                }
            }

            if (n == 0)
            {
                if (GamepadInput.Reroll && RunManager.LastResult != null)
                    RunManager.LastResult = null;
                if (GamepadInput.Back)
                    GamepadInput.ExitManual();
            }
        }

        private static void DebugForceUpgradeNearest()
        {
            var player = GameAccess.MainPlayer();
            if (player == null)
                return;
            var px = player.transform.position.x;
            PayableUpgrade best = null;
            var bestDist = 6f;
            foreach (var u in GameAccess.FindAll<PayableUpgrade>())
            {
                if (u == null || !u.HasUpgrade())
                    continue;
                var dist = Mathf.Abs(u.transform.position.x - px);
                if (dist < bestDist)
                {
                    best = u;
                    bestDist = dist;
                }
            }
            if (best == null)
            {
                RunManager.Push("调试：君主 6 格内没有可升级的建筑", Color.cyan);
                return;
            }
            var name = best.name;
            var bx = best.transform.position.x;
            // Pay() reads the paying player (interactingPlayer); nobody is paying outside the kingdom, which threw a NullReferenceException.
            Player prevPayer = null;
            try
            {
                prevPayer = best.interactingPlayer;
                if (prevPayer == null)
                    best.interactingPlayer = player;
            }
            catch { }
            try { best.UpgradeNow(); }
            catch (System.Exception ex)
            {
                bool gone;
                try { gone = best == null || !best.gameObject.activeInHierarchy || !best.HasUpgrade(); }
                catch { gone = true; }
                RogueLog.Warn($"UpgradeNow {name}@{bx:F1}: {ex.GetType().Name}: {ex.Message} (upgrade {(gone ? "still happened" : "did not happen")})");
                if (!gone)
                {
                    RunManager.Push($"调试：强制升级 {name} 失败（见日志）", Color.cyan);
                    return;
                }
            }
            try
            {
                if (best != null && prevPayer == null)
                    best.interactingPlayer = null;
            }
            catch { }
            RogueLog.Info($"Debug: force-upgraded {name} at x={bx:F1}");
            RunManager.Push($"调试：强制升级 {name}", Color.cyan);
        }

        private static void DebugTeleport()
        {
            Plugin.Cfg.Reload();
            var player = GameAccess.MainPlayer();
            if (player == null)
                return;
            var x = Plugin.TeleportX.Value;
            var pos = player.transform.position;
            player.transform.position = new Vector3(x, pos.y, pos.z);
            RogueLog.Info($"Debug: teleported king {pos.x:F1} -> {x:F1}");
            RunManager.Push($"调试：传送到 x={x:F0}", Color.cyan);
        }

        private static void DebugEnemies(bool redMoon)
        {
            try
            {
                var enemies = GameAccess.Mgr?.enemies;
                if (enemies == null)
                    return;
                if (redMoon)
                {
                    enemies.RecvRedMoonStart();
                    RunManager.Push("调试：强制开启血月", Color.cyan);
                }
                else
                {
                    var waves = Resources.FindObjectsOfTypeAll<Wave>();
                    Wave pick = null;
                    foreach (var w in waves)
                    {
                        if (w.type != WaveType.Regular)
                            continue;
                        if (pick == null || w.name == "Regular")
                            pick = w;
                    }
                    if (pick != null)
                    {
                        enemies.SpawnWaveImmediate(pick);
                        RunManager.Push($"调试：刷出一波敌人（{pick.name}）", Color.cyan);
                    }
                    else
                    {
                        enemies.SpawnRetaliation();
                        RunManager.Push("调试：没有找到普通波次，尝试反击波", Color.cyan);
                    }
                }
                RogueLog.Info($"Debug enemies redMoon={redMoon}");
            }
            catch (System.Exception ex)
            {
                RogueLog.Warn("Debug enemies failed: " + ex.Message);
            }
        }

        // ───────────── IMGUI ─────────────

        private static Texture2D SolidTexture(Color c)
        {
            var t = new Texture2D(1, 1);
            t.SetPixel(0, 0, c);
            t.Apply();
            t.hideFlags = HideFlags.HideAndDontSave;
            return t;
        }

        // GUI.DrawTexture, GUI.Button and scroll views are stripped from this IL2CPP build;
        // only GUI.Label(Rect, string, GUIStyle) is known to survive, so all drawing goes through it.
        private static GUIStyle FillStyle(Texture2D tex)
        {
            var s = new GUIStyle();
            s.normal.background = tex;
            return s;
        }

        private static void Fill(Rect r, GUIStyle fill) => GUI.Label(r, "", fill);

        private static bool Contains(Rect r, Vector2 p) => p.x >= r.x && p.x <= r.x + r.width && p.y >= r.y && p.y <= r.y + r.height;

        private void EnsureStyles()
        {
            _scale = Mathf.Max(0.6f, Screen.height / 1080f * Plugin.UiScale.Value);
            if (!_fontTried)
            {
                _fontTried = true;
                _font = UiKit.LoadFont(Plugin.UiFont?.Value);
            }

            if (_texPanel == null)
            {
                _texPanel = SolidTexture(new Color(0.05f, 0.04f, 0.06f, 0.82f));
                _texCard = SolidTexture(new Color(0.12f, 0.1f, 0.12f, 0.95f));
                _texCardHover = SolidTexture(new Color(0.22f, 0.18f, 0.16f, 0.97f));
                _texShade = SolidTexture(new Color(1f, 1f, 1f, 1f));
                _fillPanel = FillStyle(_texPanel);
                _fillCard = FillStyle(_texCard);
                _fillCardHover = FillStyle(_texCardHover);
                _fillSolid = FillStyle(_texShade);
                _title = null;
            }

            if (_title != null && _title.fontSize == Px(22))
            {
                SyncKit();
                return;
            }

            GUIStyle Make(int size, FontStyle style, TextAnchor anchor, bool wrap)
            {
                var s = new GUIStyle(GUI.skin.label)
                {
                    fontSize = Px(size),
                    fontStyle = style,
                    alignment = anchor,
                    wordWrap = wrap,
                    richText = true,
                    // Fixed label rects are sized for Microsoft YaHei; a taller fallback font must not get its glyph bottoms cut off.
                    clipping = TextClipping.Overflow,
                };
                if (_font != null)
                    s.font = _font;
                s.normal.textColor = Color.white;
                return s;
            }

            _title = Make(22, FontStyle.Bold, TextAnchor.MiddleCenter, false);
            _cardName = Make(21, FontStyle.Bold, TextAnchor.UpperLeft, true);
            _body = Make(16, FontStyle.Normal, TextAnchor.UpperLeft, true);
            _small = Make(14, FontStyle.Normal, TextAnchor.UpperLeft, true);
            _smallCenter = Make(14, FontStyle.Normal, TextAnchor.MiddleCenter, false);
            _badge = Make(14, FontStyle.Bold, TextAnchor.UpperRight, false);
            _hud = Make(15, FontStyle.Bold, TextAnchor.UpperLeft, false);
            _toast = Make(17, FontStyle.Bold, TextAnchor.MiddleRight, false);
            _detailsStyle = Make(14, FontStyle.Normal, TextAnchor.UpperLeft, false);
            // Unwrapped detail lines can be wider than the panel: clip them at its edge (rows get extra height, see DrawDetails).
            _detailsStyle.clipping = TextClipping.Clip;
            SyncKit();
        }

        /// <summary>Hands the styles to the static panel classes (<see cref="LegacyPanel"/>).</summary>
        private void SyncKit()
        {
            UiKit.Scale = _scale;
            UiKit.Title = _title;
            UiKit.Body = _body;
            UiKit.Small = _small;
            UiKit.CardName = _cardName;
            UiKit.Hud = _hud;
            UiKit.FillPanel = _fillPanel;
            UiKit.FillCard = _fillCard;
            UiKit.FillCardHover = _fillCardHover;
            UiKit.FillSolid = _fillSolid;
        }

        private int Px(float v) => Mathf.RoundToInt(v * _scale);

        private static string Hex(Color c)
        {
            static int B(float v) => Mathf.Clamp(Mathf.RoundToInt(v * 255f), 0, 255);
            return $"{B(c.r):X2}{B(c.g):X2}{B(c.b):X2}";
        }

        private static readonly System.Collections.Generic.HashSet<string> ReportedGuiErrors = new();

        private void OnGUI()
        {
            HitchProbe.Start();
            OnGuiMain();
            HitchProbe.Mark(HitchProbe.Gui);
            try
            {
                if (GamepadInput.Active)
                    GamepadInput.DrawOverlay();
            }
            catch (Exception ex)
            {
                if (ReportedGuiErrors.Add("pad:" + ex.Message))
                    RogueLog.Warn("OnGUI(pad): " + ex);
            }
        }

        private void OnGuiMain()
        {
            try
            {
                // 开始菜单（及暂停菜单）上的 mod 总开关：无论开关状态都要画出来，否则关掉后就没法再打开。
                if (GameAccess.InMenu)
                {
                    EnsureStyles();
                    DrawModSwitch();
                }
                // The points summary of the run that just ended stays up (even on the game's loss screen) until clicked.
                if (Plugin.ModEnabled.Value && RunManager.LastResult != null)
                {
                    EnsureStyles();
                    LegacyPanel.DrawResult();
                }
                if (!Plugin.ModEnabled.Value || !GameAccess.IsPlaying)
                    return;
                EnsureStyles();
                DrawToasts();
                if (!RunManager.HasRun)
                    return;
                DrawHud();
                // The legacy shop covers everything else while it is open.
                if (RunManager.LegacyPanelOpen)
                {
                    LegacyPanel.Draw();
                    return;
                }
                // The crown selection (after the legacy shop, before the first draft) covers everything too.
                if (RunManager.CrownPanelOpen)
                {
                    CrownPanel.Draw();
                    return;
                }
                // J3: every offer (and the 先见 choice) is mandatory; the details panel (Y / F6) never covers it.
                var modal = RunManager.OfferOpen || NegativeEffects.ChoiceOpen || NegativeEffects.NoticePending;
                if (_showDetails && modal)
                    DrawDetails();
                if (RunManager.OfferOpen)
                    DrawDraft();
                else if (NegativeEffects.ChoiceOpen)
                    DrawForesight();
                if (NegativeEffects.NoticePending)
                    DrawNotice();
                if (_showDetails && !modal)
                    DrawDetails();
            }
            catch (Exception ex)
            {
                if (ReportedGuiErrors.Add(ex.Message))
                    RogueLog.Warn("OnGUI: " + ex);
            }
        }

        /// <summary>游戏菜单左上角的 mod 总开关：点击或 F4 切换。</summary>
        private void DrawModSwitch()
        {
            var on = Plugin.ModEnabled.Value;
            var padHint = GamepadInput.Connected;
            var rect = new Rect(Px(24), Px(20), Px(400), Px(padHint ? 92 : 66));
            var ev = Event.current;
            var hover = ev != null && Contains(rect, ev.mousePosition);

            Fill(rect, hover ? _fillCardHover : _fillPanel);
            GUI.color = on ? new Color(0.35f, 0.85f, 0.45f, 1f) : new Color(0.9f, 0.35f, 0.35f, 1f);
            Fill(new Rect(rect.x, rect.y, Px(6), rect.height), _fillSolid);
            GUI.color = Color.white;

            var stateText = on ? "<color=#7CE08A>已开启</color>" : "<color=#FF6B6B>已关闭</color>";
            GUI.Label(new Rect(rect.x + Px(18), rect.y + Px(6), rect.width - Px(24), Px(28)),
                $"王国 Rogue Mod：{stateText}", _cardName);
            var hint = on
                ? "点击或按 F4 关闭（关闭后游戏恢复原版）"
                : "点击或按 F4 开启（关闭期间不会改动游戏）";
            GUI.Label(new Rect(rect.x + Px(18), rect.y + Px(36), rect.width - Px(24), Px(24)),
                $"<color=#BDBDBD>{hint}</color>", _small);
            if (padHint)
            {
                var hold = GamepadInput.MenuHold;
                var padText = hold > 0f ? $"手柄：继续按住 {GamepadInput.ModeLabel}……{(int)(hold * 100)}%" : $"手柄：按住 {GamepadInput.ModeLabel} 约 1 秒切换";
                GUI.Label(new Rect(rect.x + Px(18), rect.y + Px(62), rect.width - Px(24), Px(24)),
                    $"<color=#BDBDBD>{padText}</color>", _small);
            }

            if (hover && ev.type == EventType.MouseDown && ev.button == 0)
            {
                ev.Use();
                ToggleMod();
            }

            if (on && RunManager.RunMatchesCurrentCampaign)
                DrawAbandonButton(rect.y + rect.height + Px(8));
        }

        /// <summary>Under the mod switch: give up the current campaign's run (two clicks within 5 s). Legacy points and crown unlocks stay.</summary>
        private void DrawAbandonButton(float top)
        {
            var run = RunManager.Run;
            var rect = new Rect(Px(24), top, Px(400), Px(58));
            var ev = Event.current;
            var hover = ev != null && Contains(rect, ev.mousePosition);
            var armed = Time.realtimeSinceStartup < _abandonArmedUntil;

            Fill(rect, hover ? _fillCardHover : _fillPanel);
            GUI.color = armed ? new Color(0.95f, 0.3f, 0.3f, 1f) : new Color(0.6f, 0.6f, 0.6f, 1f);
            Fill(new Rect(rect.x, rect.y, Px(6), rect.height), _fillSolid);
            GUI.color = Color.white;

            var title = armed
                ? "<color=#FF6B6B>再点一次：确认放弃本局</color>"
                : $"放弃本局 Rogue 进度<color=#9E9E9E>（第 {run.DawnCount} 个黎明 · {run.PickOrder.Count} 张卡）</color>";
            GUI.Label(new Rect(rect.x + Px(18), rect.y + Px(5), rect.width - Px(24), Px(26)), title, _body);
            GUI.Label(new Rect(rect.x + Px(18), rect.y + Px(31), rect.width - Px(24), Px(22)),
                "<color=#BDBDBD>卡牌与负面效果清空，下次进入游戏时重新开局；传承点与王冠解锁保留</color>", _small);

            if (hover && ev.type == EventType.MouseDown && ev.button == 0)
            {
                ev.Use();
                if (armed)
                {
                    _abandonArmedUntil = 0f;
                    RunManager.ResetRunManually();
                }
                else
                    _abandonArmedUntil = Time.realtimeSinceStartup + 5f;
            }
        }

        private void DrawHud()
        {
            var run = RunManager.Run;
            var sb = new StringBuilder();
            var owned = run.Picks.Keys.Select(UpgradeCatalog.Get).Where(d => d != null).ToList();
            sb.Append($"<color=#FFD54F>王国 Rogue</color>  黎明 {run.DawnCount}  强化 {run.PickOrder.Count}" +
                      $"  融合 {owned.Count(d => d.Tier == Tier.Fusion)}  王卡 {owned.Count(d => d.IsKing)}/{CardRules.KingCap}");
            // J5: the purse level + spare purse used to sit at the far end of this long line (easy to miss / pushed off a small screen): show it right after the title.
            var purseHud = SynergyEffects.PurseHud();
            if (!string.IsNullOrEmpty(purseHud))
                sb.Append($"  <color=#FFE082>{purseHud}</color>");
            var bankHud = TreasuryBank.HudText();
            if (bankHud != null)
                sb.Append($"  <color=#FFE082>{bankHud}</color>");
            if (run.PendingDrafts > 0 || RunManager.OfferOpen)
            {
                var waiting = run.PendingDrafts + (RunManager.OfferOpen ? 1 : 0);
                if (waiting > 0)
                    sb.Append($"  <color=#FF9E40>待选 {waiting}</color>");
            }
            if (run.Negatives.Count > 0)
                sb.Append($"  <color=#FF8A65>负面 {run.Negatives.Count}{(run.NegativeNew.Count > 0 ? "（新）" : "")}</color>");
            if (NegativeEffects.ChoicePending)
                sb.Append("  <color=#FFEB3B>先见待选</color>");
            var crownText = DifficultyManager.HudText();
            if (crownText.Length > 0)
                sb.Append("  " + crownText);
            if (RunManager.IsRedMoon)
                sb.Append("  <color=#FF5252>血月</color>");
            if (run.RedMoonsSurvived > 0)
                sb.Append($"  <color=#E57373>血月存活 {run.RedMoonsSurvived}</color>");
            if (RunManager.WardCharges > 0)
                sb.Append($"  <color=#C9B6FF>护符 {RunManager.WardCharges}</color>");
            sb.Append("   <color=#9E9E9E>F6 详情</color>");
            sb.Append(GamepadInput.HudHint());

            var rect = new Rect(Px(12), Px(10), Px(900), Px(26));
            GUI.color = new Color(0, 0, 0, 0.7f);
            GUI.Label(new Rect(rect.x + 1, rect.y + 1, rect.width, rect.height), StripColor(sb.ToString()), _hud);
            GUI.color = Color.white;
            GUI.Label(rect, sb.ToString(), _hud);

            if (StructureManager.BackpackTotal > 0)
            {
                var bp = new StringBuilder("背包：");
                var sel = StructureManager.Selected;
                foreach (var kind in StructureManager.BackpackOrder)
                {
                    var text = $"{StructureManager.KindNameCn(kind)} ×{StructureManager.BackpackCount(kind)}";
                    bp.Append(kind == sel ? $"<color=#FFD54F>[{text}]</color>  " : $"<color=#BDBDBD>{text}</color>  ");
                }
                bp.Append($"<color=#E0E0E0>{GamepadInput.BackpackKeys()}</color>");
                var rect2 = new Rect(Px(12), Px(34), Px(1400), Px(26));
                GUI.color = new Color(0, 0, 0, 0.7f);
                GUI.Label(new Rect(rect2.x + 1, rect2.y + 1, rect2.width, rect2.height), StripColor(bp.ToString()), _hud);
                GUI.color = Color.white;
                GUI.Label(rect2, bp.ToString(), _hud);
            }
        }

        private static string StripColor(string s) => System.Text.RegularExpressions.Regex.Replace(s, "<.*?>", "");

        private void DrawToasts()
        {
            var now = Time.realtimeSinceStartup;
            RunManager.Toasts.RemoveAll(t => t.Until < now);
            var y = Px(44);
            foreach (var t in RunManager.Toasts)
            {
                var rect = new Rect(Screen.width - Px(820), y, Px(800), Px(28));
                GUI.color = new Color(0, 0, 0, 0.75f);
                GUI.Label(new Rect(rect.x + 2, rect.y + 2, rect.width, rect.height), t.Text, _toast);
                GUI.color = t.Color;
                GUI.Label(rect, t.Text, _toast);
                y += Px(30);
            }
            GUI.color = Color.white;
        }

        private static bool _choiceWasOpen;
        private static float _choiceOpenedAt = -100f;
        private static bool ChoiceLocked => Time.realtimeSinceStartup < _choiceOpenedAt + RunManager.OfferLockSeconds;

        /// <summary>先见: two negative effects, the player must take one (keys 1/2, click, pad ←→ + confirm).</summary>
        private void DrawForesight()
        {
            var ids = RunManager.Run.NegativeChoice;
            var n = ids.Count;
            float gap = Px(14), pad = Px(12);
            var cardW = Mathf.Min(Px(440), (Screen.width - Px(80) - (n - 1) * gap) / Mathf.Max(1, n));
            var cardsW = n * cardW + (n - 1) * gap;
            var totalW = Mathf.Min(Mathf.Max(cardsW, Px(960)), Screen.width - Px(40));
            var x0 = (Screen.width - totalW) / 2f;
            var cardsX0 = (Screen.width - cardsW) / 2f;

            // Card height follows the longest wrapped description, so a second line is never cut.
            var textW = cardW - pad * 2;
            var effH = 0f;
            var nowH = 0f;
            for (var i = 0; i < n; i++)
            {
                var def = NegativeEffects.Get(ids[i]);
                if (def == null)
                    continue;
                var have = NegativeEffects.Stacks(def.Id);
                effH = Mathf.Max(effH, UiKit.TextHeight(_body, $"选后：{def.Effect(have + 1)}", textW));
                if (have > 0)
                    nowH = Mathf.Max(nowH, UiKit.TextHeight(_small, $"现在：{def.Effect(have)}", textW));
            }
            effH += Px(4);
            if (nowH > 0f)
                nowH += Px(4);
            var cardH = Px(14) + Px(56) + effH + nowH + Px(12);

            var titleH = Px(34);
            var hintH = Px(24);
            var y0 = Px(30) + titleH + hintH + Px(8);
            Fill(new Rect(x0 - Px(16), Px(22), totalW + Px(32), y0 - Px(22) + cardH + Px(40)), _fillPanel);
            var queued = RunManager.Run.NegativeQueue.Count;
            GUI.Label(new Rect(x0, Px(28), totalW, titleH),
                $"<color=#FF8A65>先见：从两个负面效果中选一个承受</color>", _title);
            GUI.Label(new Rect(x0, Px(28) + titleH, totalW, hintH),
                $"<color=#BDBDBD>游戏已暂停{(queued > 0 ? $"，之后还有 {queued} 次" : "")}　｜　按 1-{n} 或点击卡片</color>", _smallCenter);

            var ev = Event.current;
            for (var i = 0; i < n; i++)
            {
                var def = NegativeEffects.Get(ids[i]);
                if (def == null)
                    continue;
                var rect = new Rect(cardsX0 + i * (cardW + gap), y0, cardW, cardH);
                var hover = ev != null && Contains(rect, ev.mousePosition);
                var padFocus = i == GamepadInput.CardFocus;
                Fill(rect, hover || padFocus ? _fillCardHover : _fillCard);
                if (padFocus)
                    GamepadInput.DrawFocusFrame(rect);
                var color = def.Kind == NegativeKind.Blood ? new Color(0.95f, 0.3f, 0.35f) : new Color(1f, 0.55f, 0.35f);
                GUI.color = color;
                Fill(new Rect(rect.x, rect.y, rect.width, Px(6)), _fillSolid);
                GUI.color = Color.white;

                var have = NegativeEffects.Stacks(def.Id);
                var inner = new Rect(rect.x + pad, rect.y + Px(14), textW, rect.height - Px(20));
                GUI.Label(new Rect(inner.x, inner.y, inner.width, Px(30)), $"<color=#{Hex(color)}>[{i + 1}] {def.Name}</color>", _cardName);
                GUI.Label(new Rect(inner.x, inner.y + Px(30), inner.width, Px(22)),
                    $"{def.Id} · {(def.Kind == NegativeKind.Blood ? "血月诅咒" : "定期负面")} · {have} → {have + 1} / {def.Cap} 层", _small);
                GUI.Label(new Rect(inner.x, inner.y + Px(56), inner.width, effH), $"选后：{def.Effect(have + 1)}", _body);
                if (have > 0)
                    GUI.Label(new Rect(inner.x, inner.y + Px(56) + effH, inner.width, nowH), $"<color=#9E9E9E>现在：{def.Effect(have)}</color>", _small);

                if (hover && ev.type == EventType.MouseDown && ev.button == 0 && !ChoiceLocked)
                {
                    ev.Use();
                    NegativeEffects.Choose(i, "mouse");
                    return;
                }
            }

            GUI.Label(new Rect(x0, y0 + cardH + Px(8), totalW, Px(40)),
                "<color=#9E9E9E>来自传承「先见」：必须选一个，不能跳过。方向键或 A/D 切换，空格或回车确认，也可以点击。F6 / Y 可先看详情。</color>", _smallCenter);
        }

        private void DrawDraft()
        {
            var run = RunManager.Run;
            var offer = run.CurrentOffer;
            var n = offer.Count;
            float cardH = Px(230), gap = Px(14);
            var cardW = Mathf.Min(Px(310), (Screen.width - Px(80) - (n - 1) * gap) / Mathf.Max(1, n));
            var cardsW = n * cardW + (n - 1) * gap;
            var totalW = Mathf.Max(cardsW, Px(960));
            var x0 = (Screen.width - totalW) / 2f;
            var cardsX0 = (Screen.width - cardsW) / 2f;
            var y0 = Px(70);

            Fill(new Rect(x0 - Px(16), y0 - Px(48), totalW + Px(32), cardH + Px(96)), _fillPanel);
            string title;
            if (run.OfferIsHeirloom)
            {
                title = $"<color=#FFD54F>传家宝：从 {n} 张基础卡中选 1 张</color>　｜　按 1-{n} 或点击卡片　｜　不能重抽";
            }
            else
            {
                string rerollText;
                if (RunManager.CanReroll)
                    rerollText = $"R 重抽 ×{run.RerollCharges} · {RunManager.RerollCost} 金";
                else
                    rerollText = $"<color=#9E9E9E>R 重抽 ×{run.RerollCharges} · {RunManager.RerollCost} 金（{(run.RerollCharges <= 0 ? "没有次数" : "金币不足")}）</color>";
                var left = run.PendingDrafts + run.PendingHeirloom;
                title = $"选择一项强化（游戏已暂停{(left > 0 ? $"，之后还有 {left} 次选择" : "")}）：按 1-{n}　｜　{rerollText}";
            }
            GUI.Label(new Rect(x0, y0 - Px(44), totalW, Px(36)), title, _title);

            for (var i = 0; i < n; i++)
            {
                var def = UpgradeCatalog.Get(offer[i]);
                if (def == null)
                    continue;
                var rect = new Rect(cardsX0 + i * (cardW + gap), y0, cardW, cardH);
                DrawCard(rect, i, def, run);
            }

            GUI.Label(new Rect(x0, y0 + cardH + Px(8), totalW, Px(40)),
                run.OfferIsHeirloom
                    ? "<color=#9E9E9E>来自传承「传家宝」的额外选择。方向键或 A/D 切换，空格或回车确认，也可以点击。</color>"
                    : "<color=#9E9E9E>抽卡必须选择。方向键或 A/D 切换，空格或回车确认，也可以点击。Esc 打开暂停菜单，F6 / Y 看详情。</color>", _small);
        }

        [HideFromIl2Cpp]
        private void DrawCard(Rect rect, int index, UpgradeDef def, RunState run)
        {
            var ev = Event.current;
            var hover = ev != null && Contains(rect, ev.mousePosition);
            var padFocus = index == GamepadInput.CardFocus;
            Fill(rect, hover || padFocus ? _fillCardHover : _fillCard);
            if (padFocus)
                GamepadInput.DrawFocusFrame(rect);

            var branchColor = RunManager.SchoolColor(def.School);
            GUI.color = branchColor;
            if (def.School2.HasValue)
            {
                Fill(new Rect(rect.x, rect.y, rect.width / 2f, Px(6)), _fillSolid);
                GUI.color = RunManager.SchoolColor(def.School2.Value);
                Fill(new Rect(rect.x + rect.width / 2f, rect.y, rect.width / 2f, Px(6)), _fillSolid);
            }
            else
            {
                Fill(new Rect(rect.x, rect.y, rect.width, Px(6)), _fillSolid);
            }
            GUI.color = Color.white;

            var have = run.Stacks(def.Id);
            var next = have + 1;
            var pad = Px(12);
            var inner = new Rect(rect.x + pad, rect.y + Px(14), rect.width - pad * 2, rect.height - Px(20));

            GUI.Label(new Rect(inner.x, inner.y, inner.width, Px(30)), $"<color=#{Hex(branchColor)}>[{index + 1}] {def.Name}</color>", _cardName);
            var badge = def.PointText;
            if (!string.IsNullOrEmpty(badge))
                GUI.Label(new Rect(inner.x, inner.y + Px(2), inner.width, Px(22)), $"<color=#FFE082>{badge}</color>", _badge);

            var rarityColor = def.Rarity switch { Rarity.Epic => "#E1A0FF", Rarity.Rare => "#80CFFF", _ => "#BDBDBD" };
            var level = def.IsRepeatable ? (have > 0 ? $"已获得 ×{have}" : "可重复") : def.MaxStacks > 1 ? $"Lv {have} → {next} / {def.MaxStacks}" : "唯一";
            var tag = def.Tag != null ? $"  <color=#FFB74D>{def.Tag}</color>" : "";
            GUI.Label(new Rect(inner.x, inner.y + Px(30), inner.width, Px(22)),
                $"{UpgradeCatalog.SchoolLabel(def)} · {UpgradeCatalog.TierName(def.Tier)} · <color={rarityColor}>{UpgradeCatalog.RarityName(def.Rarity)}</color> · {level}{tag}", _small);

            GUI.Label(new Rect(inner.x, inner.y + Px(56), inner.width, Px(90)), def.Desc(next), _body);

            var unlocks = CardRules.UnlockedBy(def, run.Picks);
            if (unlocks.Count > 0)
            {
                var names = string.Join("、", unlocks.Take(3).Select(u => u.Name)) + (unlocks.Count > 3 ? $" 等 {unlocks.Count} 张" : "");
                GUI.Label(new Rect(inner.x, inner.y + Px(146), inner.width, Px(70)), $"<color=#FF9E40>◆ 解锁：{names}</color>", _small);
            }

            if (hover && ev.type == EventType.MouseDown && ev.button == 0)
            {
                ev.Use();
                RunManager.Pick(index, "mouse");
                StatApplier.ForceNextTick();
            }
        }

        private void DrawDetails()
        {
            var run = RunManager.Run;
            var rect = new Rect(Px(12), Px(44), Px(720), Screen.height - Px(90));
            Fill(rect, _fillPanel);

            var sb = new StringBuilder();
            sb.AppendLine(PageTabs());
            void AppendCard(UpgradeDef def, int stacks)
            {
                var lv = def.IsRepeatable ? $"×{stacks}" : def.MaxStacks > 1 ? $"Lv{stacks}" : "";
                if (CardRules.IsDormant(def, run.Picks))
                {
                    var req = UpgradeCatalog.Get(def.Requires)?.Name ?? def.Requires;
                    sb.AppendLine($"  <color=#616161>{def.Name} {lv}  {UpgradeCatalog.TierName(def.Tier)}　（已失效：需要「{req}」）</color>");
                    sb.AppendLine($"      <color=#616161>{def.Desc(stacks).Replace("\n", "　")}</color>");
                    return;
                }
                if (CardRules.IsMapInvalid(def))
                {
                    sb.AppendLine($"  <color=#616161>{def.Name} {lv}  {UpgradeCatalog.TierName(def.Tier)}　（本岛无效：本岛没有「{MapUnits.NamesOf(def.RequiresUnits)}」，仍计流派点数）</color>");
                    sb.AppendLine($"      <color=#616161>{def.Desc(stacks).Replace("\n", "　")}</color>");
                    return;
                }
                sb.AppendLine($"  {def.Name} {lv}  <color=#757575>{UpgradeCatalog.TierName(def.Tier)}</color>");
                sb.AppendLine($"      <color=#9E9E9E>{def.Desc(stacks).Replace("\n", "　")}</color>");
            }

            var owned = run.Picks.Select(kv => (def: UpgradeCatalog.Get(kv.Key), n: kv.Value)).Where(p => p.def != null).ToList();
            foreach (School s in Enum.GetValues(typeof(School)))
            {
                var mine = owned.Where(p => p.def.School == s && p.def.Tier is Tier.Basic or Tier.Advanced).ToList();
                if (mine.Count == 0)
                    continue;
                sb.AppendLine($"<color=#{Hex(RunManager.SchoolColor(s))}>{UpgradeCatalog.SchoolName(s)}（{CardRules.SchoolCards(run.Picks, s)} 张）</color>");
                foreach (var p in mine)
                    AppendCard(p.def, p.n);
            }
            if (owned.Count == 0)
                sb.AppendLine("  <color=#757575>—</color>");

            foreach (var (title, tiers) in new[] { ("融合", new[] { Tier.Fusion }), ("王卡", new[] { Tier.King, Tier.KingAdvanced }) })
            {
                var mine = owned.Where(p => tiers.Contains(p.def.Tier)).ToList();
                if (mine.Count == 0)
                    continue;
                sb.AppendLine($"<b><color=#FF9E40>{title}</color></b>");
                foreach (var p in mine)
                    AppendCard(p.def, p.n);
            }

            var ready = UpgradeCatalog.All.Where(u => u.Tier != Tier.Basic && run.Stacks(u.Id) == 0 && CardRules.IsAvailable(u, run.Picks)).ToList();
            sb.AppendLine();
            sb.AppendLine($"<b>已解锁的进阶/融合/王卡</b>：{(ready.Count > 0 ? "" : "无")}");
            for (var i = 0; i < ready.Count; i += 6)
                sb.AppendLine("  " + string.Join("、", ready.Skip(i).Take(6).Select(u => u.Name)));

            var here = StructureManager.RecordsHere().GroupBy(r => r.Kind).Select(g => $"{KindName(g.Key)}×{g.Count()}").ToList();
            sb.AppendLine();
            sb.AppendLine($"<b>本岛特殊建筑</b>：{(here.Count > 0 ? string.Join("，", here) : "无")}");
            sb.AppendLine($"<b>背包</b>：{(StructureManager.BackpackTotal > 0 ? string.Join("，", StructureManager.BackpackOrder.Where(k => StructureManager.BackpackCount(k) > 0).Select(k => $"{StructureManager.KindNameCn(k)}×{StructureManager.BackpackCount(k)}")) : "空")}");
            var meta = RunManager.Meta;
            if (meta != null)
            {
                sb.AppendLine($"<b>传承</b>：可用 {LegacyShop.Available} 点（累计 {meta.Legacy}，已花 {meta.LegacySpent}）　已结束 {meta.RunsFinished} 局　最佳 {meta.BestDawns} 个黎明");
                var owned2 = LegacyShop.OwnedSummary();
                sb.AppendLine($"      <color=#9E9E9E>已购：{(owned2.Count > 0 ? string.Join("，", owned2) : "无")}（只读，传承商店只在新王朝开始时开放）</color>");
                if (!string.IsNullOrEmpty(run.PreferredSchool))
                    sb.AppendLine($"      <color=#9E9E9E>本王朝偏好流派：{(Enum.TryParse<School>(run.PreferredSchool, out var ps) ? UpgradeCatalog.SchoolName(ps) : run.PreferredSchool)}　王卡上限 {CardRules.KingCap}</color>");
            }
            sb.AppendLine(TreasuryBank.DetailLine());
            sb.AppendLine($"<b>王冠</b>：{DifficultyManager.HudText()}　<color=#9E9E9E>等级效果见「负面效果」页</color>");
            sb.AppendLine($"<b>击杀</b>：{run.Kills}");
            sb.AppendLine(DamageHooks.ExpectationText());

            var pageText = sb.ToString();
            if (_detailsPage == 1)
            {
                try { pageText = PageTabs() + "\n" + SynergyEffects.PageText(run, RunManager.Stats); }
                catch (Exception ex) { pageText = "流派羁绊页出错：" + ex.Message; }
            }
            else if (_detailsPage == 2)
            {
                try { pageText = PageTabs() + "\n" + NegativeEffects.PageText(); }
                catch (Exception ex) { pageText = "负面效果页出错：" + ex.Message; }
            }
            var lines = pageText.Replace("\r", "").TrimEnd().Split('\n');
            var lineH = Mathf.Max(Px(20), UiKit.LineHeight(_detailsStyle));
            // Each row's clip rect reaches into the next row so descenders of tall fonts are not cut; rows still advance by lineH.
            var rowH = lineH + Px(10);
            var visible = Math.Max(1, (int)((rect.height - Px(44)) / lineH));
            _detailsLine = Mathf.Clamp(_detailsLine, 0, Math.Max(0, lines.Length - visible));
            var y = rect.y + Px(10);
            for (var i = _detailsLine; i < lines.Length && i < _detailsLine + visible; i++)
            {
                GUI.Label(new Rect(rect.x + Px(12), y, rect.width - Px(24), rowH), lines[i], _detailsStyle);
                y += lineH;
            }
            if (lines.Length > visible)
                GUI.Label(new Rect(rect.x + Px(12), rect.y + rect.height - Px(30), rect.width - Px(24), rowH),
                    $"<color=#9E9E9E>PageUp / PageDown 翻页（{_detailsLine + 1}-{Math.Min(lines.Length, _detailsLine + visible)} / {lines.Length}）</color>", _detailsStyle);
        }

        private static string KindName(string kind) => kind switch
        {
            nameof(StructureKind.Mint) => "铸币所",
            nameof(StructureKind.Banner) => "战旗",
            nameof(StructureKind.Brazier) => "烽火台",
            nameof(StructureKind.Barracks) => "兵营",
            _ => kind,
        };
    }
}

