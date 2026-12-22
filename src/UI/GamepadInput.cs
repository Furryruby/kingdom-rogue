using System;
using KingdomRogue.Core;
using KingdomRogue.Run;
using KingdomRogue.Systems;
using UnityEngine;
using static KingdomRogue.UI.UiKit;

namespace KingdomRogue.UI
{
    /// <summary>
    /// Gamepad layer of the mod ("mod 模式"). See docs/手柄支持.md and docs/调研/v2技术调研_B.md.
    /// <para>
    /// The game binds almost every pad button (A/B/D-pad-down = pay, X/Y/LB/RB/D-pad-up = ruler ability, sticks/D-pad = move, Start = pause),
    /// so the mod never competes for them: a single click of View (Back/Select) enters/leaves "mod mode", in which every Rewired
    /// Joystick map is disabled (the monarch stops, nothing pays) and the pad drives the mod's panels instead. The legacy shop, the
    /// crown selection, pending drafts / contracts and the details panel enter mod mode automatically while they are open (the game is paused).
    /// </para>
    /// <para>
    /// K24 exception: while the backpack holds buildings, the right stick works in normal play (←/→ = next building, ↓ = put down).
    /// Only the right stick's own game bindings are switched off (<see cref="PadDevice.SetRightStickReserved"/>); the left stick / D-pad
    /// keep moving the monarch and every button keeps its game action.
    /// </para>
    /// <para>
    /// Everything is read once per frame in <see cref="Tick"/> (from RogueDriver.Update, also while Time.timeScale = 0) and exposed as
    /// plain static flags; OnGUI only reads the cached flags. With no pad connected (or Gamepad.Enabled = false) Tick costs one float compare per frame.
    /// </para>
    /// </summary>
    internal static class GamepadInput
    {
        // ───────────── state ─────────────

        /// <summary>A pad is connected and readable.</summary>
        public static bool Connected { get; private set; }

        /// <summary>Mod mode is on: the game's pad input is blocked and the flags below are live.</summary>
        public static bool Active { get; private set; }

        // Per-frame actions (valid only while Active; navigation repeats while held).
        public static bool Left, Right, Up, Down;
        public static bool Confirm;   // A / ✕
        public static bool Back;      // B / ○
        public static bool Reroll;    // X / □
        public static bool Details;   // Y / △
        public static bool Prev;      // LB
        public static bool Next;      // RB
        public static bool Place;     // RT
        public static bool Start;     // Start / Options (confirm in the legacy shop)

        /// <summary>Focused card index in the draft panel.</summary>
        public static int CardFocus;

        /// <summary>Set when mod mode was entered by hand: the driver un-collapses a collapsed draft once.</summary>
        public static bool WantExpand;

        // UI context written by RogueDriver each frame (only for the hint bar).
        public static bool UiOfferShown, UiDetails, UiBondPage;

        /// <summary>0..1 progress of the "hold View in the game menu to toggle the mod" gesture (for the menu switch).</summary>
        public static float MenuHold { get; private set; }

        private static PadBtn _prev;
        private static int _prevDirs;
        private static float _repeatAt;
        private static float _nextProbe;
        private static float _lockUntil;
        private static float _holdStart = -1f;
        private static bool _holdFired;
        private static bool _manual;
        private static bool _prevAuto;
        private static bool _releasing;
        private static float _releaseDeadline;
        private static bool _warned;

        private const float NavThreshold = 0.55f;
        private const float RepeatFirst = 0.4f;
        private const float RepeatNext = 0.12f;
        private const float MenuHoldSeconds = 0.8f;

        private static PadBtn ModeButton
        {
            get
            {
                var s = Plugin.GamepadModeButton?.Value ?? "View";
                return s.Trim().ToLowerInvariant() switch
                {
                    "start" or "menu" or "options" => PadBtn.Menu,
                    "l3" => PadBtn.L3,
                    "r3" => PadBtn.R3,
                    _ => PadBtn.View,
                };
            }
        }

        /// <summary>Label of the mode button on the connected pad (View / Share / − …).</summary>
        public static string ModeLabel => PadDevice.Label(ModeButton);

        // ───────────── per-frame update ─────────────

        public static void Tick()
        {
            ClearFrame();
            try
            {
                TickCore();
            }
            catch (Exception ex)
            {
                if (!_warned)
                {
                    _warned = true;
                    RogueLog.Warn("[pad] Tick: " + ex);
                }
                ForceRelease();
            }
        }

        private static void ClearFrame()
        {
            Left = Right = Up = Down = false;
            Confirm = Back = Reroll = Details = Prev = Next = Place = Start = false;
            WantExpand = false;
        }

        private static void TickCore()
        {
            if (Plugin.GamepadEnabled == null || !Plugin.GamepadEnabled.Value)
            {
                if (Connected || Active || _releasing)
                    Shutdown();
                return;
            }

            var now = Time.unscaledTime;
            if (!Connected)
            {
                if (now < _nextProbe)
                    return;
                _nextProbe = now + 1f;
                if (!PadDevice.Probe(Plugin.GamepadAllowP2.Value))
                    return;
                if (!PadDevice.Poll(out var first, out _))
                    return;
                Connected = true;
                _prev = first;
                _prevDirs = 0;
                RogueLog.Info("[pad] gamepad connected: " + PadDevice.HardwareName);
                if (Plugin.DebugHotkeys != null && Plugin.DebugHotkeys.Value)
                    RogueLog.Info("[pad] bindings (game's own pad maps):" + PadDevice.DescribeBindings());
                return;
            }

            var watchdog = false;
            if (now >= _nextProbe)
            {
                _nextProbe = now + 1f;
                watchdog = true;
                if (!PadDevice.Probe(Plugin.GamepadAllowP2.Value))
                {
                    RogueLog.Info("[pad] gamepad disconnected");
                    Shutdown();
                    return;
                }
            }

            if (!PadDevice.Poll(out var held, out var stick))
            {
                Shutdown();
                return;
            }
            // P1 and P2 pads are merged before edge detection: a button the other pad already holds gives no new press, so two pads
            // confirming at about the same time pick only once (the first press wins; the next offer is behind OfferLocked anyway).
            var pressed = held & ~_prev;
            _prev = held;
            var mode = ModeButton;
            if (pressed != PadBtn.None && Plugin.DebugHotkeys != null && Plugin.DebugHotkeys.Value)
                RogueLog.Info($"[pad] raw press: {pressed} ({DescribePress(pressed)}) active={Active} rstick={PadDevice.RightStickReserved}");

            // Block release is delayed until every button is up, otherwise re-enabling the maps while B/A is still held would make
            // the monarch pay right after leaving mod mode (Rewired reports a freshly enabled held button as "just pressed").
            if (_releasing && !Active && (held == PadBtn.None || now > _releaseDeadline))
                EndRelease();

            if (!Active && !_releasing && (pressed & (PadBtn.South | PadBtn.East | PadBtn.DDown)) != 0)
                TracePay(now);

            var offerOpen = RunManager.HasRun && RunManager.Run != null
                && (RunManager.Run.CurrentOffer.Count > 0 || NegativeEffects.ChoicePending);
            if (offerOpen)
                PadDevice.Probe(Plugin.GamepadAllowP2 != null && Plugin.GamepadAllowP2.Value);

            // ── game menu (start / pause menu): hold the mode button to flip the mod switch (the pad twin of F4) ──
            // 选卡开着时，切换单人/双人或键盘/手柄会把菜单标志顶起来。这时不能丢掉选卡的手柄。
            if ((GameAccess.InMenu || MenuShown()) && !offerOpen)
            {
                PadDevice.SetRightStickReserved(false);
                if (Active || _releasing)
                {
                    _manual = false;
                    Active = false;
                    EndRelease();
                }
                if ((held & mode) != 0)
                {
                    if (_holdStart < 0f)
                        _holdStart = now;
                    MenuHold = Mathf.Clamp01((now - _holdStart) / MenuHoldSeconds);
                    if (!_holdFired && MenuHold >= 1f)
                    {
                        _holdFired = true;
                        Plugin.SetModEnabled(!Plugin.ModEnabled.Value);
                        PadDevice.Rumble(0.6f, 0.2f);
                    }
                }
                else
                {
                    _holdStart = -1f;
                    _holdFired = false;
                    MenuHold = 0f;
                }
                return;
            }
            _holdStart = -1f;
            _holdFired = false;
            MenuHold = 0f;

            if (!Plugin.ModEnabled.Value || !GameAccess.IsPlaying || !RunManager.HasRun)
            {
                PadDevice.SetRightStickReserved(false);
                _manual = false;
                _prevAuto = false;
                if (Active)
                    Deactivate();
                return;
            }

            // ── mode switching ──
            // J3: a pending draft / heirloom / 先见 choice also switches the pad into mod mode (the game is paused, the choice is mandatory).
            var panel = RunManager.LegacyPanelOpen || RunManager.CrownPanelOpen || RunManager.DraftPending;
            if (panel && !_prevAuto)
                _manual = false;   // a paused panel takes over; afterwards play continues normally
            _prevAuto = panel;
            // K16: the details panel pauses too, so it also takes the pad; it keeps a manual mode that was on (Y opened it from mod mode).
            var auto = panel || RunManager.DetailsOpen;

            if (!auto && (pressed & mode) != 0)
            {
                _manual = !_manual;
                if (_manual)
                    WantExpand = true;
            }

            var want = auto || _manual;
            if (want && !Active)
            {
                Activate(now, panel, panel ? "panel" : auto ? "details" : "manual");
                if (offerOpen)
                    RogueLog.Info("[pad] draft input restored");
            }
            else if (!want && Active)
                Deactivate();
            else if (Active)
                PadDevice.SetBlocked(true);   // watchdog: the game may have re-enabled maps

            // K24: with buildings in the backpack, the right stick belongs to the mod even in normal play (only its own game bindings
            // are switched off; the left stick / D-pad and every button keep driving the monarch).
            var pack = StructureManager.BackpackTotal > 0;
            PadDevice.SetRightStickReserved(pack, watchdog);

            if (!Active)
            {
                if (pack && !RunManager.DraftPending)
                    TickBackpack();
                return;
            }

            // ── translate input into actions ──
            var dirs = 0;
            if ((held & PadBtn.DLeft) != 0)
                dirs |= 1;
            if ((held & PadBtn.DRight) != 0)
                dirs |= 2;
            if ((held & PadBtn.DUp) != 0)
                dirs |= 4;
            if ((held & PadBtn.DDown) != 0)
                dirs |= 8;
            if (Mathf.Abs(stick.x) >= Mathf.Abs(stick.y))
            {
                if (stick.x < -NavThreshold)
                    dirs |= 1;
                else if (stick.x > NavThreshold)
                    dirs |= 2;
            }
            else if (stick.y > NavThreshold)
                dirs |= 4;
            else if (stick.y < -NavThreshold)
                dirs |= 8;

            var fire = 0;
            var fresh = dirs & ~_prevDirs;
            if (fresh != 0)
            {
                fire = fresh;
                _repeatAt = now + RepeatFirst;
            }
            else if (dirs != 0 && now >= _repeatAt)
            {
                fire = dirs;
                _repeatAt = now + RepeatNext;
            }
            _prevDirs = dirs;

            if (now < _lockUntil)
                return;   // grace period after activation: swallow button mashing from before the panel appeared

            Left = (fire & 1) != 0;
            Right = (fire & 2) != 0;
            Up = (fire & 4) != 0;
            Down = (fire & 8) != 0;
            Confirm = (pressed & PadBtn.South) != 0;
            Back = (pressed & PadBtn.East) != 0;
            Reroll = (pressed & PadBtn.West) != 0;
            Details = (pressed & PadBtn.North) != 0;
            Prev = (pressed & PadBtn.LB) != 0;
            Next = (pressed & PadBtn.RB) != 0;
            Place = (pressed & PadBtn.RT) != 0;
            Start = (pressed & PadBtn.Menu) != 0 && mode != PadBtn.Menu;
        }

        /// <summary>K24: right stick while the game owns the pad. The pack is shared; the pushing player's monarch is the spot.</summary>
        private static void TickBackpack()
        {
            var flick = PadDevice.RightFlick(out var index);
            if (flick == StickFlick.None)
                return;
            if (Plugin.DebugHotkeys != null && Plugin.DebugHotkeys.Value)
                RogueLog.Info($"[pad] right stick flick: {flick} (P{(index >= 0 ? (index + 1).ToString() : "?")})");
            switch (flick)
            {
                case StickFlick.Left:
                case StickFlick.Right:
                    StructureManager.CycleBackpack(flick == StickFlick.Left ? -1 : 1);
                    PadDevice.Rumble(0.2f, 0.05f);
                    break;
                case StickFlick.Down:
                    if (StructureManager.TryPlaceFromBackpack(PlayerFor(index)))
                        Pulse();
                    break;
            }
        }

        private static Player PlayerFor(int index)
        {
            if (index >= 0)
            {
                try
                {
                    var p = GameAccess.Kingdom?.GetPlayer(index);
                    if (p != null && p.isActiveAndEnabled)
                        return p;
                }
                catch { }
            }
            return GameAccess.MainPlayer();
        }

        private static string DescribePress(PadBtn pressed)
        {
            var parts = new System.Collections.Generic.List<string>();
            foreach (PadBtn b in Enum.GetValues(typeof(PadBtn)))
                if (b != PadBtn.None && (pressed & b) != 0)
                    parts.Add(PadDevice.PressedOn(b, out var who) ? $"{PadDevice.Label(b)}@P{(who >= 0 ? (who + 1).ToString() : "?")}" : PadDevice.Label(b));
            return string.Join(" ", parts);
        }

        internal static bool DebugForceMenu;

        /// <summary>选卡开着时假装菜单被人数/设备切换顶出来，确认手柄仍会回到选卡。</summary>
        public static void DebugOfferSwitch()
        {
            if (!RunManager.HasRun || RunManager.Run == null)
            {
                RogueLog.Info("[pad] draft switch skipped, no run");
                return;
            }
            var run = RunManager.Run;
            run.CurrentOffer ??= new System.Collections.Generic.List<string>();
            var saved = new System.Collections.Generic.List<string>(run.CurrentOffer);
            var added = run.CurrentOffer.Count == 0;
            if (added)
            {
                run.CurrentOffer.Add("eco_tax");
                run.CurrentOffer.Add("hunt_fur");
            }
            DebugForceMenu = true;
            try
            {
                var connected = PadDevice.Probe(Plugin.GamepadAllowP2 != null && Plugin.GamepadAllowP2.Value);
                RogueLog.Info($"[pad] draft switch test connected={connected} offer={run.CurrentOffer.Count} menu=true");
                if (!connected)
                {
                    RogueLog.Info("[pad] draft no joystick, switch test skipped");
                    return;
                }
                Tick();
                RogueLog.Info($"[pad] draft after switch active={Active}");
            }
            finally
            {
                DebugForceMenu = false;
                if (added)
                {
                    run.CurrentOffer.Clear();
                    foreach (var id in saved)
                        run.CurrentOffer.Add(id);
                }
            }
        }

        private static bool MenuShown()
        {
            if (DebugForceMenu)
                return true;
            try { return Menu.IsMenuShown; }
            catch { return false; }
        }

        private static void Activate(float now, bool auto, string why)
        {
            Active = true;
            _releasing = false;
            _lockUntil = now + (auto ? 0.6f : 0.15f);
            CardFocus = 0;
            _prevDirs = int.MaxValue;   // do not fire the direction that is already held
            _repeatAt = now + 1f;       // ... and do not start auto-repeating it either
            PadDevice.SetBlocked(true);
            PadDevice.Rumble(0.3f, 0.08f);
            RogueLog.Info($"[pad] mod mode ON ({why}), blocking={PadDevice.IsBlocking} maps=[{PadDevice.DescribeMaps()}]");
        }

        /// <summary>Leaves mod mode; the game's pad maps come back once every button is released (or after 1.5 s).</summary>
        private static void Deactivate()
        {
            if (!Active)
                return;
            Active = false;
            _manual = false;
            _releasing = true;
            _releaseDeadline = Time.unscaledTime + 1.5f;
            RogueLog.Info("[pad] mod mode OFF (waiting for buttons to be released)");
        }

        private static void EndRelease()
        {
            var was = PadDevice.IsBlocking;
            _releasing = false;
            PadDevice.SetBlocked(false);
            if (was)
                RogueLog.Info("[pad] game input restored: " + PadDevice.DescribeMaps());
        }

        private static float _nextPayTrace;

        /// <summary>
        /// Debug mode only: a pay button (A / B / ↓) pressed while the game owns the pad. Logs whether any Joystick map is still off
        /// and what the monarch has selected, so "the pad cannot pay here" can be told apart from a mod block.
        /// </summary>
        private static void TracePay(float now)
        {
            if (Plugin.DebugHotkeys == null || !Plugin.DebugHotkeys.Value || now < _nextPayTrace || !GameAccess.IsPlaying)
                return;
            _nextPayTrace = now + 2f;
            var sel = "none";
            try
            {
                var p = GameAccess.MainPlayer()?.selectedPayable;
                if (p != null)
                {
                    string can;
                    try { can = p.CanPay(GameAccess.MainPlayer()) ? "pay" : "nopay"; }
                    catch { can = "?"; }
                    sel = $"{p.name}[{p.GetIl2CppType().Name}]@{p.transform.position.x:F0} price={p.Price} {can}";
                }
            }
            catch (Exception ex) { sel = "? " + ex.Message; }
            RogueLog.Info($"[pad] pay press (game mode): blocking={PadDevice.IsBlocking} maps=[{PadDevice.DescribeMaps()}] selected={sel}");
        }

        private static void Shutdown()
        {
            Connected = false;
            Active = false;
            _manual = false;
            _prevAuto = false;
            _releasing = false;
            _prev = PadBtn.None;
            ClearFrame();
            PadDevice.SetBlocked(false);
            PadDevice.SetRightStickReserved(false);
        }

        /// <summary>Immediately gives the pad back to the game (driver destroy, game quit, errors).</summary>
        public static void ForceRelease()
        {
            Active = false;
            _manual = false;
            _releasing = false;
            ClearFrame();
            try
            {
                PadDevice.SetBlocked(false);
                PadDevice.SetRightStickReserved(false);
            }
            catch { }
        }

        /// <summary>Leaves manual mod mode (B on a non-mandatory screen).</summary>
        public static void ExitManual()
        {
            if (_manual)
            {
                _manual = false;
                Deactivate();
            }
        }

        /// <summary>Resets the card focus after a pick / reroll / new offer.</summary>
        public static void ResetFocus() => CardFocus = 0;

        public static void Pulse() => PadDevice.Rumble(0.5f, 0.12f);

        // ───────────── on-screen help ─────────────

        private static string K(PadBtn b) => $"<color=#FFD54F>[{PadDevice.Label(b)}]</color>";

        private static string Hints()
        {
            var a = K(PadBtn.South);
            if (RunManager.LegacyPanelOpen)
                return $"↑↓ 选择　{a} 买一级　{K(PadBtn.North)} 退一级　←→ / {K(PadBtn.LB)}{K(PadBtn.RB)} 切换流派偏好　{K(PadBtn.West)} 全部退款　{K(PadBtn.Menu)} 确认并开始";
            if (RunManager.CrownPanelOpen)
                return $"←→ 王冠等级　↑↓ 开局祝福　{a} 确认并开始";
            if (UiDetails)
                return $"↑↓ 滚动　{K(PadBtn.LB)}{K(PadBtn.RB)} 切换「本局强化 / 流派羁绊 / 负面效果」页　{K(PadBtn.North)} / {K(PadBtn.East)} 关闭详情（游戏暂停中）";
            if (UiOfferShown)
            {
                var run = RunManager.Run;
                var reroll = run != null && !run.OfferIsHeirloom
                    ? (RunManager.CanReroll
                        ? $"　{K(PadBtn.West)} 重抽 ×{run.RerollCharges}（{RunManager.RerollCost} 金）"
                        : $"　<color=#757575>[{PadDevice.Label(PadBtn.West)}] 重抽 ×{run.RerollCharges}（{RunManager.RerollCost} 金）</color>")
                    : "";
                return $"←→ 选卡　{a} 选择{reroll}　{K(PadBtn.North)} 详情　（抽卡必须选择，选完后游戏自动恢复）";
            }
            if (NegativeEffects.ChoiceOpen)
                return $"←→ 选择　{a} 承受这一项　{K(PadBtn.North)} 详情　（先见：两个负面效果必须选一个）";
            var result = RunManager.LastResult != null ? $"　{K(PadBtn.West)} 关闭结算" : "";
            if (StructureManager.BackpackTotal > 0)
                return $"背包放置：←→ 选择建筑　{a} 放在君主脚下　{K(PadBtn.East)} 退出　{K(PadBtn.North)} 详情{result}　<color=#9E9E9E>（不进手柄模式也可直接用右摇杆：←→ 切换　↓ 放下）</color>";
            return $"{K(PadBtn.North)} 详情{result}　{K(PadBtn.East)} / {K(ModeButton)} 退出手柄模式";
        }

        /// <summary>Key help on the HUD backpack line: keyboard keys, plus the right-stick route while a pad is connected.</summary>
        public static string BackpackKeys()
        {
            var cycle = RogueKeys.Label(RogueKeys.BackpackCycle);
            var place = RogueKeys.Label(RogueKeys.BackpackPlace);
            if (Active)
                return $"[手柄：←→ 切换　{K(PadBtn.South)} 放下　{K(PadBtn.East)} 退出手柄模式]";
            if (Connected)
                return $"[键盘 {cycle} 切换 / {place} 放下　手柄：<color=#FFD54F>右摇杆</color> ←→ 切换　↓ 放下]";
            return $"[{cycle} 切换 / {place} 放下]";
        }

        /// <summary>Plain key text for messages: "B 切换 / G 放下", plus the right stick while a pad is connected.</summary>
        public static string BackpackKeysPlain()
        {
            var keys = $"{RogueKeys.Label(RogueKeys.BackpackCycle)} 切换 / {RogueKeys.Label(RogueKeys.BackpackPlace)} 放下";
            return Connected ? $"{keys}；手柄右摇杆 ←→ 切换 / ↓ 放下" : keys;
        }

        /// <summary>Small hint for the HUD line while a pad is connected but mod mode is off.</summary>
        public static string HudHint()
        {
            if (!Connected)
                return "";
            return $"   <color=#9E9E9E>{PadDevice.Label(ModeButton)} 手柄模式</color>";
        }

        /// <summary>The "you are in mod mode" bar at the bottom of the screen with the key help of the current screen.</summary>
        public static void DrawOverlay()
        {
            if (!Active || Body == null || FillPanel == null)
                return;
            var w = Mathf.Min(Screen.width - Px(40), Px(1500));
            var h = Px(50);
            var rect = new Rect((Screen.width - w) / 2f, Screen.height - h - Px(12), w, h);
            Fill(rect, FillPanel);
            FillColor(new Rect(rect.x, rect.y, Px(6), rect.height), new Color(0.35f, 0.8f, 0.45f));
            GUI.Label(new Rect(rect.x + Px(16), rect.y + Px(2), rect.width - Px(28), rect.height - Px(4)),
                $"<color=#7CE08A>● 手柄模式</color>　<color=#BDBDBD>君主已停止</color>　{Hints()}", Small);
        }

        /// <summary>Focus frame around a rectangle (card, row).</summary>
        public static void DrawFocusFrame(Rect r)
        {
            var t = Mathf.Max(2, Px(3));
            var c = new Color(1f, 0.85f, 0.3f);
            FillColor(new Rect(r.x - t, r.y - t, r.width + 2 * t, t), c);
            FillColor(new Rect(r.x - t, r.y + r.height, r.width + 2 * t, t), c);
            FillColor(new Rect(r.x - t, r.y, t, r.height), c);
            FillColor(new Rect(r.x + r.width, r.y, t, r.height), c);
        }
    }
}
