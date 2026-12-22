using System;
using KingdomRogue.Core;
using KingdomRogue.Run;
using KingdomRogue.Systems;
using UnityEngine;

namespace KingdomRogue.UI
{
    /// <summary>
    /// Mouse buttons shown on the right while debug mode is on. Keyboard hotkeys keep working.
    /// Clicks are remembered here and run on the next Update, not inside OnGUI.
    /// </summary>
    internal static class DebugPanel
    {
        private struct Item
        {
            public string Label;
            public Action Act;
        }

        private static readonly string[] PageNames = { "城墙", "卡牌", "单位", "其他" };

        private static readonly Item[][] Pages =
        {
            new[]
            {
                new Item { Label = "加 50 金币", Act = () => DebugActions.AddCoins(50) },
                new Item { Label = "瞬间建完", Act = DebugActions.CompleteConstruction },
                new Item { Label = "升级最近建筑", Act = DebugActions.ForceUpgradeNearest },
                new Item { Label = "城墙设为 1 血", Act = DebugActions.WallsToOneHp },
                new Item { Label = "刷一波敌人", Act = () => DebugActions.Enemies(false) },
                new Item { Label = "强制血月", Act = () => DebugActions.Enemies(true) },
                new Item { Label = "时间 ×20", Act = RogueDebug.ToggleFastClock },
                new Item { Label = "时间 ×0.25", Act = RogueDebug.ToggleSlowClock },
                new Item { Label = "写入属性日志", Act = RunManager.DebugDumpStats },
                new Item { Label = "主钱袋=10", Act = () => DebugActions.SetMainCoins(10) },
                new Item { Label = "主钱袋=35", Act = () => DebugActions.SetMainCoins(35) },
                new Item { Label = "重算王国边界", Act = Systems.RogueDebug.RecalcBorders },
            },
            new[]
            {
                new Item { Label = "五派精英晋升", Act = DebugActions.GiveElites },
                new Item { Label = "海上霸主", Act = DebugActions.GiveSeaRuler },
                new Item { Label = "挂上不倒", Act = DebugActions.GiveStand },
                new Item { Label = "挂上登岛民兵", Act = DebugActions.GiveCamp },
                new Item { Label = "卸掉融合王卡", Act = DebugActions.ClearFusion },
                new Item { Label = "应用配置卡组", Act = DebugActions.ApplyConfiguredStacks },
                new Item { Label = "配置卡放进选项", Act = RunManager.DebugOfferConfigured },
                new Item { Label = "正式抽卡", Act = RunManager.DebugGrantDraft },
                new Item { Label = "血月王卡", Act = RunManager.DebugGrantKingDraft },
                new Item { Label = "已解锁融合王卡", Act = RunManager.DebugOfferHighTier },
                new Item { Label = "定期负面", Act = () => NegativeEffects.DebugDraw(NegativeKind.Periodic) },
                new Item { Label = "血月诅咒", Act = () => NegativeEffects.DebugDraw(NegativeKind.Blood) },
            },
            new[]
            {
                new Item { Label = "建筑金币 50", Act = () => Promotions.OnBuildingCoins(50) },
                new Item { Label = "精英过一档", Act = Promotions.DebugCrossOnce },
                new Item { Label = "生成弓手", Act = DebugActions.SpawnArcher },
                new Item { Label = "生成农民", Act = DebugActions.SpawnFarmer },
                new Item { Label = "拆最近城墙", Act = DebugActions.DestroyNearestWall },
                new Item { Label = "拆最近传送门", Act = DebugActions.DestroyNearestPortal },
                new Item { Label = "2P +10 金币", Act = () => DebugActions.AddSecondPlayerCoins(10) },
                new Item { Label = "脚下烽火台", Act = DebugActions.PlaceBrazier },
                new Item { Label = "传送到 TeleportX", Act = DebugActions.Teleport },
                new Item { Label = "摇铃看登船", Act = DebugActions.RingBoarding },
                new Item { Label = "补骑士小队", Act = SynergyEffects.DebugSquad },
                new Item { Label = "兔群繁衍", Act = () => HuntEffects.SpawnRabbits(RunManager.Stats, true) },
                new Item { Label = "鹿群迁徙", Act = () => HuntEffects.SpawnDeer(RunManager.Stats, true) },
                new Item { Label = "模拟登岛", Act = VoyageEffects.DebugSimulateLanding },
            },
            new[]
            {
                new Item { Label = "备用钱袋 +50", Act = () => SynergyEffects.DebugAddSpare(50) },
                new Item { Label = "加 3 宝石", Act = () => DebugActions.AddGems(3) },
                new Item { Label = "清空钱袋", Act = DebugActions.EmptyPurse },
                new Item { Label = "模拟抽卡 200 次", Act = () => RunManager.DebugSimulateDrafts(200) },
                new Item { Label = "复核未测项", Act = DebugActions.ReviewUntested },
                new Item { Label = "测抱走船墙", Act = DebugActions.ReviewMissing },
                new Item { Label = "测商路抽卡", Act = DebugActions.DraftSea },
                new Item { Label = "测顾问抽卡", Act = DebugActions.DraftAdvisor },
                new Item { Label = "测两张抽卡", Act = DebugActions.DraftBoth },
                new Item { Label = "测王卡表", Act = DebugActions.RunKingTable },
                new Item { Label = "金矢三口袋", Act = DebugActions.PrepPaidPockets },
                new Item { Label = "更换坐骑", Act = DebugActions.FastMount },
                new Item { Label = "重置本局", Act = ConfirmReset },
            },
        };

        private static int _page;
        private static float _resetUntil;
        private static Action _pending;
        private static Rect _bounds;
        private static Rect[] _buttons = new Rect[12];
        private static int _buttonCount;
        private static Rect _prevRect;
        private static Rect _nextRect;
        private static bool _cursorOn;
        private static bool _cursorWas;
        private static CursorLockMode _lockWas;

        public static bool Open
        {
            get
            {
                try
                {
                    return Plugin.DebugAllowed
                        && Plugin.DebugHotkeys != null && Plugin.DebugHotkeys.Value
                        && Plugin.ModEnabled != null && Plugin.ModEnabled.Value
                        && GameAccess.IsPlaying
                        && RunManager.HasRun;
                }
                catch
                {
                    return false;
                }
            }
        }

        /// <summary>True while the pointer is over the panel, so a click on a button does not also throw a coin.</summary>
        public static bool PointerOver
        {
            get
            {
                if (!Open || _bounds.width < 1f)
                    return false;
                var p = new Vector2(Input.mousePosition.x, Screen.height - Input.mousePosition.y);
                return UiKit.Contains(_bounds, p);
            }
        }

        public static void RunPending()
        {
            var act = _pending;
            _pending = null;
            if (act == null)
                return;
            try { act(); }
            catch (Exception ex) { RogueLog.Warn("[debug] panel: " + ex.Message); }
        }

        /// <summary>Consumes a left click on the panel during OnGUI. The action itself waits for <see cref="RunPending"/>.</summary>
        public static bool TakeClick()
        {
            if (!Open || _bounds.width < 1f)
                return false;
            var ev = Event.current;
            if (ev == null || ev.type != EventType.MouseDown || ev.button != 0)
                return false;
            var pos = ev.mousePosition;
            if (!UiKit.Contains(_bounds, pos))
                return false;
            ev.Use();
            var page = Pages[_page];
            var n = Math.Min(_buttonCount, page.Length);
            for (var i = 0; i < n; i++)
            {
                if (!UiKit.Contains(_buttons[i], pos))
                    continue;
                RogueLog.Info("[debug] panel " + page[i].Label);
                _pending = page[i].Act;
                return true;
            }
            if (UiKit.Contains(_prevRect, pos))
                _page = (_page + PageNames.Length - 1) % PageNames.Length;
            else if (UiKit.Contains(_nextRect, pos))
                _page = (_page + 1) % PageNames.Length;
            return true;
        }

        public static void Draw()
        {
            if (!Open || UiKit.FillPanel == null || UiKit.CardName == null)
            {
                _bounds = default;
                return;
            }

            var page = Pages[_page];
            var width = UiKit.Px(280);
            var x = Screen.width - width - UiKit.Px(16);
            var y = UiKit.Px(16);
            var row = UiKit.Px(44);
            var gap = UiKit.Px(6);
            var header = UiKit.Px(40);
            var hint = UiKit.Px(68);
            var nav = UiKit.Px(40);
            var height = header + hint + page.Length * (row + gap) + nav + UiKit.Px(16);
            _bounds = new Rect(x, y, width, height);
            UiKit.Fill(_bounds, UiKit.FillPanel);
            GUI.color = new Color(0.45f, 0.75f, 1f, 1f);
            UiKit.Fill(new Rect(x, y, UiKit.Px(6), height), UiKit.FillSolid);
            GUI.color = Color.white;

            GUI.Label(new Rect(x + UiKit.Px(16), y + UiKit.Px(6), width - UiKit.Px(24), header),
                $"<color=#B3E5FC>调试 · {PageNames[_page]} {_page + 1}/{PageNames.Length}</color>", UiKit.CardName);
            GUI.Label(new Rect(x + UiKit.Px(16), y + header, width - UiKit.Px(24), hint),
                "<color=#BDBDBD>鼠标点按钮。走路、付钱仍用键盘。\n指针在这块面板上不会扔金币。Insert 关闭。</color>", UiKit.Small);

            var by = y + header + hint;
            _buttonCount = page.Length;
            if (_buttons.Length < _buttonCount)
                _buttons = new Rect[_buttonCount];
            for (var i = 0; i < page.Length; i++)
            {
                var rect = new Rect(x + UiKit.Px(12), by, width - UiKit.Px(24), row);
                _buttons[i] = rect;
                var hover = UiKit.Hover(rect);
                UiKit.Fill(rect, hover ? UiKit.FillCardHover : UiKit.FillCard);
                var label = page[i].Label;
                if (_page == PageNames.Length - 1 && label == "重置本局" && Time.realtimeSinceStartup < _resetUntil)
                    label = "再点一次重置";
                GUI.Label(new Rect(rect.x + UiKit.Px(12), rect.y + UiKit.Px(6), rect.width - UiKit.Px(20), row - UiKit.Px(8)),
                    $"<color=#FFFFFF>{label}</color>", UiKit.CardName);
                by += row + gap;
            }

            var navW = (width - UiKit.Px(36)) / 2f;
            _prevRect = new Rect(x + UiKit.Px(12), by, navW, nav);
            _nextRect = new Rect(_prevRect.xMax + UiKit.Px(12), by, navW, nav);
            DrawNav(_prevRect, "上一页");
            DrawNav(_nextRect, "下一页");
        }

        /// <summary>Shows the cursor while the panel is up, without pausing the game or blocking the keyboard.</summary>
        public static void SyncCursor(bool show)
        {
            if (show && !_cursorOn)
            {
                _cursorWas = Cursor.visible;
                _lockWas = Cursor.lockState;
                Cursor.visible = true;
                Cursor.lockState = CursorLockMode.None;
                _cursorOn = true;
            }
            else if (!show && _cursorOn)
            {
                Cursor.visible = _cursorWas;
                Cursor.lockState = _lockWas;
                _cursorOn = false;
            }
        }

        private static void DrawNav(Rect rect, string text)
        {
            UiKit.Fill(rect, UiKit.Hover(rect) ? UiKit.FillCardHover : UiKit.FillCard);
            GUI.Label(new Rect(rect.x, rect.y + UiKit.Px(4), rect.width, rect.height - UiKit.Px(4)),
                $"<color=#E0E0E0>{text}</color>", UiKit.CardName);
        }

        private static void ConfirmReset()
        {
            if (Time.realtimeSinceStartup > _resetUntil)
            {
                _resetUntil = Time.realtimeSinceStartup + 5f;
                RunManager.Push("调试：再点一次「重置本局」", Color.cyan);
                return;
            }
            _resetUntil = 0f;
            DebugActions.ResetRun();
        }
    }
}
