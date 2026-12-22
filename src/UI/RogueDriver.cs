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
        private float _modalBottom;
        private bool _uiLayoutLogged;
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

        private bool _playtestPauseLogged;
        private float _guiFit = 1f;
        private float _guiFitCheckedAt = -10f;
        private bool _guiFitLogged;

        /// <summary>这轮自动测试期间把时间停住，避免夜里的存档继续走。</summary>
        private void HoldPlaytestPause()
        {
            var flag = Plugin.SetCardStacks?.Value ?? "";
            if (!Plugin.DebugAllowed)
                return;
            if (flag.IndexOf("playtest_batch", StringComparison.OrdinalIgnoreCase) < 0)
                return;
            if (!GameAccess.IsPlaying)
                return;
            if (Time.timeScale <= 0.001f)
                return;
            Time.timeScale = 0f;
            if (_playtestPauseLogged)
                return;
            _playtestPauseLogged = true;
            RogueLog.Info("[moon] playtest pause timeScale=0");
        }

        private void Update()
        {
            HoldPlaytestPause();
            Systems.RandomSchool.Tick(Time.deltaTime);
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
                    DebugPanel.SyncCursor(false);
                    PadDevice.SetMouseBlocked(false);
                    return;
                }

                DebugPanel.RunPending();

                HitchProbe.BeginFrame();
                FeasibilityProbe.Tick();
                RunManager.Tick();
                HitchProbe.Mark(HitchProbe.RunMgr);
                if (RunManager.HoldOldEffects)
                {
                    HandleInput();
                    HitchProbe.Mark(HitchProbe.Input);
                    return;
                }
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
                FusionCards.Tick();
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
                var pause = Plugin.ModEnabled.Value && RunManager.WantsPause;
                try { ContractPause.Sync(pause); }
                catch (Exception ex) { RogueLog.Warn("ContractPause.Sync: " + ex.Message); }
                // Release the debug cursor before the pause grabs it, and take it back after the pause lets go.
                if (pause)
                    DebugPanel.SyncCursor(false);
                try { InputGuard.SyncCursor(pause); }
                catch (Exception ex) { RogueLog.Debug("InputGuard: " + ex.Message); }
                if (!pause)
                    DebugPanel.SyncCursor(DebugPanel.Open);
                try { PadDevice.SetMouseBlocked(DebugPanel.PointerOver); }
                catch (Exception ex) { RogueLog.Debug("SetMouseBlocked: " + ex.Message); }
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
            HoldPlaytestPause();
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
            RunManager.Push(on ? "调试模式：开（右侧可以鼠标点，热键仍可用，再按 Insert 关闭）" : "调试模式：关", Color.cyan);
        }
        private void HandleInput()
        {
            if (Plugin.DebugHotkeys.Value && Input.GetKeyDown(KeyCode.F10))
            {
                var ctrl = Input.GetKey(KeyCode.LeftControl) || Input.GetKey(KeyCode.RightControl);
                var shift = Input.GetKey(KeyCode.LeftShift) || Input.GetKey(KeyCode.RightShift);
                var altF10 = Input.GetKey(KeyCode.LeftAlt) || Input.GetKey(KeyCode.RightAlt);
                if (ctrl && altF10)
                    DebugActions.DestroyNearestWall();
                else if (altF10)
                {
                    // Alt+F10: give the nearest knight its bond squad specials right now (berserker on Norse, marksman archer elsewhere).
                    SynergyEffects.DebugSquad();
                }
                else if (ctrl && shift)
                    DebugActions.CompleteConstruction();
                else if (ctrl)
                    DebugActions.Enemies(redMoon: false);
                else if (Input.GetKey(KeyCode.LeftShift) || Input.GetKey(KeyCode.RightShift))
                    DebugActions.WallsToOneHp();
                else
                    DebugActions.SpawnArcher();
            }
            if (Plugin.DebugHotkeys.Value && Input.GetKeyDown(KeyCode.F11)
                && (Input.GetKey(KeyCode.LeftControl) || Input.GetKey(KeyCode.RightControl))
                && !Input.GetKey(KeyCode.LeftShift) && !Input.GetKey(KeyCode.RightShift)
                && !Input.GetKey(KeyCode.LeftAlt) && !Input.GetKey(KeyCode.RightAlt))
                DebugActions.Enemies(redMoon: true);
            if (Plugin.DebugHotkeys.Value && Input.GetKeyDown(KeyCode.F11)
                && (Input.GetKey(KeyCode.LeftControl) || Input.GetKey(KeyCode.RightControl))
                && (Input.GetKey(KeyCode.LeftAlt) || Input.GetKey(KeyCode.RightAlt))
                && !Input.GetKey(KeyCode.LeftShift) && !Input.GetKey(KeyCode.RightShift))
                DebugActions.DestroyNearestPortal();

            var f6Ctrl = Input.GetKey(KeyCode.LeftControl) || Input.GetKey(KeyCode.RightControl);
            var f6Shift = Input.GetKey(KeyCode.LeftShift) || Input.GetKey(KeyCode.RightShift);
            var f6Alt = Input.GetKey(KeyCode.LeftAlt) || Input.GetKey(KeyCode.RightAlt);
            if (Plugin.DebugHotkeys.Value && f6Ctrl && f6Shift && f6Alt && Input.GetKeyDown(KeyCode.F6))
                VeteranLook.SelfTest();
            else if (Plugin.DebugHotkeys.Value && f6Ctrl && f6Shift && Input.GetKeyDown(KeyCode.F6))
                RunManager.DebugSimulateDrafts(200);
            else if (Plugin.DebugHotkeys.Value && f6Ctrl && f6Alt && !f6Shift && Input.GetKeyDown(KeyCode.F6))
            {
                Plugin.Cfg?.Reload();
                RunManager.DebugSetCardStacks(Plugin.SetCardStacks?.Value);
            }
            else if (Plugin.DebugHotkeys.Value && f6Alt && f6Shift && !f6Ctrl && Input.GetKeyDown(KeyCode.F6))
                Systems.RandomSchool.SelfTest();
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
                if (Input.GetKeyDown(KeyCode.R))
                    NegativeEffects.RerollChoice();
            }

            if (Plugin.DebugHotkeys.Value)
            {
                var shiftDown = Input.GetKey(KeyCode.LeftShift) || Input.GetKey(KeyCode.RightShift);
                if (Input.GetKeyDown(KeyCode.F8))
                {
                    var ctrlDown = Input.GetKey(KeyCode.LeftControl) || Input.GetKey(KeyCode.RightControl);
                    var altDown = Input.GetKey(KeyCode.LeftAlt) || Input.GetKey(KeyCode.RightAlt);
                    if (ctrlDown && altDown && shiftDown)
                        RunManager.DebugPlaytestBatch();
                    else if (ctrlDown && altDown && !shiftDown)
                    {
                        Plugin.Cfg?.Reload();
                        NegativeEffects.DebugGrant(Plugin.GrantNegatives?.Value);
                        RunManager.Push("调试：已按配置加上负面层数", Color.cyan);
                    }
                    else if (ctrlDown && shiftDown)
                        DebugActions.EmptyPurse();
                    else if (ctrlDown)
                        DebugActions.Teleport();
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
                    var altF11 = Input.GetKey(KeyCode.LeftAlt) || Input.GetKey(KeyCode.RightAlt);
                    if (shiftDown && (Input.GetKey(KeyCode.LeftControl) || Input.GetKey(KeyCode.RightControl)))
                        DebugActions.ForceUpgradeNearest();
                    else if (shiftDown && altF11)
                        DamageHooks.DebugBloodMail();
                    else if (shiftDown)
                        RunManager.DebugDumpStats();
                    else if (!Input.GetKey(KeyCode.LeftControl) && !Input.GetKey(KeyCode.RightControl))
                        DebugActions.PlaceBrazier();
                }
                var ctrl = Input.GetKey(KeyCode.LeftControl) || Input.GetKey(KeyCode.RightControl);
                var shift = Input.GetKey(KeyCode.LeftShift) || Input.GetKey(KeyCode.RightShift);
                var alt = Input.GetKey(KeyCode.LeftAlt) || Input.GetKey(KeyCode.RightAlt);
                if (!ctrl && !shift && !alt && Input.GetKeyDown(KeyCode.F9))
                    RunManager.DebugOfferConfigured();
                if (ctrl && shift && Input.GetKeyDown(KeyCode.F9))
                {
                    if (alt)
                        DebugActions.AddGems(3);
                    else
                        DebugActions.AddCoins(50);
                }
                if (ctrl && alt && !shift && Input.GetKeyDown(KeyCode.F9))
                    DebugActions.AddSecondPlayerCoins(10);
                if (!ctrl && !shift && Input.GetKeyDown(KeyCode.F2))
                    VoyageEffects.DebugSail();
                if (ctrl && shift && !alt && Input.GetKeyDown(KeyCode.F2))
                    KingdomEffects.DebugOwnedSample();
                if (ctrl && !shift && !alt && Input.GetKeyDown(KeyCode.F2))
                    Promotions.DebugCrossOnce();
                if (ctrl && !shift && !alt && Input.GetKeyDown(KeyCode.F4))
                    StatApplier.DebugHarvestCap();
                if (ctrl && shift && !alt && Input.GetKeyDown(KeyCode.F4))
                    SynergyEffects.DebugChargeExisting();
                if (ctrl && alt && !shift && Input.GetKeyDown(KeyCode.F4))
                    RogueDebug.RecalcBorders();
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
                    DebugActions.SpawnFarmer();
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
                if (alt && shift && !ctrl && Input.GetKeyDown(KeyCode.F9))
                    HuntEffects.DebugFurCap();
                if (ctrl && !shift && !alt && Input.GetKeyDown(KeyCode.F9))
                    DebugActions.ResetRun();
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
                if (GamepadInput.Reroll && !ChoiceLocked)
                    NegativeEffects.RerollChoice();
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

        /// <summary>
        /// IMGUI uses <see cref="Screen.width"/>, which on a 150% desktop is 1.5× the window.
        /// The camera renders into the real window, so the extra GUI coordinates are clipped.
        /// Scale the whole mod UI down to the camera's pixel size when that happens.
        /// </summary>
        private void ApplyGuiFit()
        {
            if (Time.realtimeSinceStartup - _guiFitCheckedAt > 1f)
            {
                _guiFitCheckedAt = Time.realtimeSinceStartup;
                var fit = 1f;
                var cam = Camera.main;
                var camW = cam != null ? cam.pixelWidth : 0;
                var camH = cam != null ? cam.pixelHeight : 0;
                if (camH > 200 && Screen.height > camH + 8)
                    fit = camH / (float)Screen.height;
                else if (camW > 200 && Screen.width > camW + 8)
                    fit = camW / (float)Screen.width;
                else if (Screen.dpi >= 120f)
                {
                    // Measured on this machine: Screen is 2560x1600 while the window is 1706x1066, and Screen.dpi is 144.
                    // 2560 * 96/144 = 1706. The camera is untagged, so the desktop DPI is the size we can trust.
                    fit = 96f / Screen.dpi;
                }
                if (!_guiFitLogged || Mathf.Abs(fit - _guiFit) > 0.02f)
                {
                    _guiFitLogged = true;
                    RogueLog.Info($"[ui] fit={fit:0.###} screen={Screen.width}x{Screen.height} camera={camW}x{camH} dpi={Screen.dpi:0}");
                }
                _guiFit = fit;
            }
            if (_guiFit < 0.99f)
                GUI.matrix = Matrix4x4.Scale(new Vector3(_guiFit, _guiFit, 1f));
        }

        private void OnGUI()
        {
            HitchProbe.Start();
            ApplyGuiFit();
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
                DrawRandomNotices();
                if (!RunManager.HasRun)
                    return;
                if (DebugPanel.TakeClick())
                {
                    DebugPanel.Draw();
                    return;
                }
                DrawHud();
                // The legacy shop covers everything else while it is open.
                if (RunManager.LegacyPanelOpen)
                {
                    LegacyPanel.Draw();
                    DebugPanel.Draw();
                    return;
                }
                // The crown selection (after the legacy shop, before the first draft) covers everything too.
                if (RunManager.CrownPanelOpen)
                {
                    CrownPanel.Draw();
                    DebugPanel.Draw();
                    return;
                }
                // 抽卡、先见画在顶栏下面。F6 再画在它们下面，两边都不互相盖住。
                _modalBottom = 0f;
                if (RunManager.OfferOpen)
                    DrawDraft();
                else if (NegativeEffects.ChoiceOpen)
                    DrawForesight();
                if (NegativeEffects.NoticePending)
                    DrawNotice();
                if (_showDetails)
                    DrawDetails();
                DebugPanel.Draw();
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
                      $"  融合 {owned.Count(d => d.Tier == Tier.Fusion)}  王卡流派 {CardRules.KingCards(run.Picks)}/{CardRules.KingCap}");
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

        private GUIStyle _noticeStyle;

        private void DrawRandomNotices()
        {
            var list = Systems.RandomSchool.Notices;
            if (list.Count == 0)
                return;
            _noticeStyle ??= new GUIStyle(_body)
            {
                wordWrap = true,
                alignment = TextAnchor.UpperLeft,
                fontSize = (int)Mathf.Max(16, Px(18)),
                richText = true,
            };
            var y = Px(78);
            foreach (var n in list)
            {
                var text = n.Text + $"\n<color=#FFE082>还剩 {Mathf.CeilToInt(Mathf.Max(0f, n.Left))} 秒（游戏暂停不计时）</color>";
                var h = Mathf.Max(Px(84), Mathf.RoundToInt(_noticeStyle.CalcHeight(new GUIContent(StripColor(text)), Px(760)) + Px(18)));
                var rect = new Rect(Px(20), y, Px(780), h);
                Fill(rect, _fillPanel);
                GUI.color = new Color(0.85f, 0.75f, 1f);
                GUI.Label(new Rect(rect.x + Px(12), rect.y + Px(8), rect.width - Px(24), rect.height - Px(12)), text, _noticeStyle);
                GUI.color = Color.white;
                y += h + Px(8);
            }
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
            var panelTop = HudBottom() + Px(8);
            var y0 = panelTop + Px(8) + titleH + hintH + Px(8);
            Fill(new Rect(x0 - Px(16), panelTop, totalW + Px(32), y0 - panelTop + cardH + Px(40)), _fillPanel);
            var queued = RunManager.Run.NegativeQueue.Count;
            var reroll = NegativeEffects.CanRerollChoice
                ? $"R 重抽 ×{RunManager.Run.RerollCharges} · {NegativeEffects.RerollCost} 金"
                : $"<color=#9E9E9E>R 重抽需要 2 次、{NegativeEffects.RerollCost} 金</color>";
            GUI.Label(new Rect(x0, panelTop + Px(6), totalW, titleH),
                $"<color=#FF8A65>先见：从两个负面效果中选一个承受</color>", _title);
            GUI.Label(new Rect(x0, panelTop + Px(6) + titleH, totalW, hintH),
                $"<color=#BDBDBD>游戏已暂停{(queued > 0 ? $"，之后还有 {queued} 次" : "")}　｜　按 1-{n} 或点击卡片　｜　{reroll}</color>", _smallCenter);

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
            _modalBottom = y0 + cardH + Px(52);
        }

        /// <summary>顶栏（有背包时含第二行）的下沿。抽卡面板从这里再往下画。</summary>
        private float HudBottom()
        {
            var bottom = Px(10) + Px(28);
            if (StructureManager.BackpackTotal > 0)
                bottom = Px(34) + Px(28);
            return bottom;
        }

        private void DrawDraft()
        {
            var run = RunManager.Run;
            var offer = run.CurrentOffer;
            var n = offer.Count;
            float cardH = Px(280), gap = Px(14);
            var cardW = Mathf.Min(Px(360), (Screen.width - Px(80) - (n - 1) * gap) / Mathf.Max(1, n));
            var cardsW = n * cardW + (n - 1) * gap;
            var totalW = Mathf.Min(Mathf.Max(cardsW, Px(960)), Screen.width - Px(32));
            var x0 = (Screen.width - totalW) / 2f;
            var cardsX0 = (Screen.width - cardsW) / 2f;
            var y0 = HudBottom() + Px(56);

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
            _modalBottom = y0 + cardH + Px(52);
        }

        [HideFromIl2Cpp]
        private void DrawCard(Rect rect, int index, UpgradeDef def, RunState run)
        {
            var ev = Event.current;
            var hover = ev != null && Contains(rect, ev.mousePosition);
            var padFocus = index == GamepadInput.CardFocus;
            Fill(rect, hover || padFocus ? _fillCardHover : _fillCard);
            if (def.IsKing)
            {
                var gold = new Color(1f, 0.78f, 0.22f, 1f);
                GUI.color = gold;
                Fill(new Rect(rect.x - Px(4), rect.y - Px(4), rect.width + Px(8), Px(6)), _fillSolid);
                Fill(new Rect(rect.x - Px(4), rect.y + rect.height - Px(2), rect.width + Px(8), Px(6)), _fillSolid);
                Fill(new Rect(rect.x - Px(4), rect.y, Px(6), rect.height), _fillSolid);
                Fill(new Rect(rect.x + rect.width - Px(2), rect.y, Px(6), rect.height), _fillSolid);
                GUI.color = Color.white;
            }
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

            // The longest king faces (狩猎图腾、圆桌骑士、岛志) need the room under the title, not a fixed 90px box.
            var descY = Px(56);
            var footH = Px(52);
            var descH = Mathf.Max(Px(72), inner.height - descY - footH);
            GUI.Label(new Rect(inner.x, inner.y + descY, inner.width, descH), def.Desc(next), _body);
            var foot = new Rect(inner.x, inner.y + descY + descH, inner.width, footH);
            var kingHint = CardRules.SecondKingHint(run.Picks, def);
            if (!string.IsNullOrEmpty(kingHint))
                GUI.Label(foot, $"<color=#FFE082>{kingHint}</color>", _small);
            else
            {
                var unlocks = CardRules.UnlockedBy(def, run.Picks);
                if (unlocks.Count > 0)
                {
                    var names = string.Join("、", unlocks.Take(3).Select(u => u.Name)) + (unlocks.Count > 3 ? $" 等 {unlocks.Count} 张" : "");
                    GUI.Label(foot, $"<color=#FF9E40>◆ 解锁：{names}</color>", _small);
                }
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
            var modal = RunManager.OfferOpen || NegativeEffects.ChoiceOpen;
            var top = modal ? Mathf.Max(Px(44), _modalBottom + Px(8)) : Px(44);
            // 手柄提示条画在最后，高约 50。翻页提示留在它上面。
            var foot = GamepadInput.Active ? Px(120) : Px(90);
            var height = Mathf.Max(Px(140), Screen.height - top - foot);
            var rect = new Rect(Px(12), top, modal ? Screen.width - Px(24) : Px(720), height);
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
                    sb.AppendLine($"      <color=#9E9E9E>本王朝偏好流派：{CardRules.FusionPrefText(CardRules.FusionPrefOf(run.PreferredSchool))}　王卡上限 {CardRules.KingCap}</color>");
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
            if (modal && !_uiLayoutLogged)
            {
                _uiLayoutLogged = true;
                var hintY = rect.y + rect.height - Px(30);
                RogueLog.Info($"[ui] hudBottom={HudBottom():0} modalBottom={_modalBottom:0} details={rect.y:0}-{rect.yMax:0} hint={hintY:0} screen={Screen.height} padBar={GamepadInput.Active}");
            }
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

