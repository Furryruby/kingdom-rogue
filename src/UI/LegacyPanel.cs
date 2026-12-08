using System;
using System.Linq;
using System.Text;
using KingdomRogue.Core;
using KingdomRogue.Data;
using KingdomRogue.Run;
using UnityEngine;
using static KingdomRogue.UI.UiKit;

namespace KingdomRogue.UI
{
    /// <summary>
    /// The legacy shop panel (F) and the run-end points summary. Plain static class (not part of the injected driver):
    /// <see cref="HandleKeys"/> runs from Update, <see cref="Draw"/> / <see cref="DrawResult"/> from OnGUI.
    /// </summary>
    internal static class LegacyPanel
    {
        private static int _sel;

        private static readonly Color Gold = new(1f, 0.85f, 0.3f);
        private static readonly Color Green = new(0.35f, 0.8f, 0.45f);
        private static readonly Color Grey = new(0.35f, 0.35f, 0.38f);

        // ───────────── keyboard ─────────────

        public static void HandleKeys()
        {
            if (!RunManager.LegacyPanelOpen)
                return;
            var items = LegacyShop.Items;
            if (Input.GetKeyDown(RogueKeys.LegacyUp))
                _sel = (_sel + items.Count - 1) % items.Count;
            if (Input.GetKeyDown(RogueKeys.LegacyDown))
                _sel = (_sel + 1) % items.Count;
            for (var i = 0; i < items.Count && i < 10; i++)
                if (Input.GetKeyDown(i < 9 ? KeyCode.Alpha1 + i : KeyCode.Alpha0) || Input.GetKeyDown(i < 9 ? KeyCode.Keypad1 + i : KeyCode.Keypad0))
                    _sel = i;
            _sel = Mathf.Clamp(_sel, 0, items.Count - 1);

            if (Input.GetKeyDown(RogueKeys.LegacyBuy))
                LegacyShop.Buy(items[_sel]);
            if (Input.GetKeyDown(RogueKeys.LegacyRefund))
                LegacyShop.Refund(items[_sel]);
            if (Input.GetKeyDown(RogueKeys.LegacyReset))
                LegacyShop.ResetAll();
            if (Input.GetKeyDown(RogueKeys.LegacySchoolNext))
                LegacyShop.CycleSchool(Input.GetKey(KeyCode.LeftShift) || Input.GetKey(KeyCode.RightShift) ? -1 : 1);
            if (Input.GetKeyDown(RogueKeys.LegacyConfirm) || Input.GetKeyDown(KeyCode.KeypadEnter))
                RunManager.ConfirmLegacy();
        }

        // ───────────── gamepad (only while GamepadInput.Active; the panel is paused and auto-enters mod mode) ─────────────

        public static void HandlePad()
        {
            if (!RunManager.LegacyPanelOpen)
                return;
            var items = LegacyShop.Items;
            if (GamepadInput.Up)
                _sel = (_sel + items.Count - 1) % items.Count;
            if (GamepadInput.Down)
                _sel = (_sel + 1) % items.Count;
            _sel = Mathf.Clamp(_sel, 0, items.Count - 1);
            if (GamepadInput.Left || GamepadInput.Prev)
                LegacyShop.CycleSchool(-1);
            if (GamepadInput.Right || GamepadInput.Next)
                LegacyShop.CycleSchool(1);
            if (GamepadInput.Confirm)
                LegacyShop.Buy(items[_sel]);
            if (GamepadInput.Details)
                LegacyShop.Refund(items[_sel]);
            if (GamepadInput.Reroll)
                LegacyShop.ResetAll();
            if (GamepadInput.Start)
                RunManager.ConfirmLegacy();
        }

        // ───────────── shop panel ─────────────

        public static void Draw()
        {
            if (!RunManager.LegacyPanelOpen)
                return;
            var run = RunManager.Run;
            var meta = RunManager.Meta;
            var items = LegacyShop.Items;
            var dynasty = run.LegacyOpen;

            var w = Px(1180);
            var x = (Screen.width - w) / 2f;
            var y = Px(36);
            var rowH = Px(40);
            var top = y + Px(168);
            var h = Px(168) + items.Count * rowH + Px(168);
            Fill(new Rect(x, y, w, h), FillPanel);

            GUI.Label(new Rect(x, y + Px(8), w, Px(36)),
                dynasty ? "<color=#FFD54F>传承 · 新王朝开始（游戏已暂停）</color>" : "<color=#FFD54F>传承（调试查看：确认只关闭面板，不重复发放开局效果）</color>", UiKit.Title);

            var sb = new StringBuilder();
            sb.Append($"可用传承点 <color=#FFD54F>{LegacyShop.Available}</color>　累计 {meta.Legacy}　已花 {meta.LegacySpent}　<color=#9E9E9E>购买永久有效；每个新王朝都可以免费退款重配</color>");
            GUI.Label(new Rect(x + Px(24), y + Px(48), w - Px(48), Px(26)), sb.ToString(), Body);
            GUI.Label(new Rect(x + Px(24), y + Px(76), w - Px(48), Px(56)),
                $"<color=#FFE082>{SchoolWeights.RulesText}</color>", Small);
            if (dynasty && RunManager.LastResult != null)
                GUI.Label(new Rect(x + Px(24), y + Px(134), w - Px(48), Px(26)), "<color=#9E9E9E>上一局：" + RunManager.LastResult.Describe() + "</color>", Small);

            for (var i = 0; i < items.Count; i++)
                DrawRow(new Rect(x + Px(20), top + i * rowH, w - Px(40), rowH - Px(6)), i, items[i]);

            var yy = top + items.Count * rowH + Px(4);
            DrawSchoolRow(x + Px(20), yy, w - Px(40));
            yy += Px(92);

            var resetLabel = $"全部退款（免费洗点）  {RogueKeys.Label(RogueKeys.LegacyReset)}";
            var confirmLabel = dynasty ? $"确认并开始  {Key(RogueKeys.LegacyConfirm)}" : $"关闭  {Key(RogueKeys.LegacyConfirm)}";
            var font = UiKit.Title != null ? UiKit.Title.fontSize : Px(22);
            var resetW = Mathf.Clamp(EstimateWidth(resetLabel, font) + Px(110), Px(280), w * 0.56f);
            var confirmW = Mathf.Clamp(EstimateWidth(confirmLabel, font) + Px(28), Px(220), w * 0.34f);
            var resetRect = new Rect(x + Px(16), yy + Px(6), resetW, Px(40));
            var confirmRect = new Rect(x + w - Px(16) - confirmW, yy + Px(6), confirmW, Px(40));
            DrawButton(resetRect, resetLabel, new Color(0.7f, 0.35f, 0.3f), meta.LegacySpent > 0);
            DrawButton(confirmRect, confirmLabel, Green, true);
            var hintX = resetRect.xMax + Px(10);
            var hintW = Mathf.Max(Px(80), confirmRect.x - hintX - Px(10));
            GUI.Label(new Rect(hintX, yy + Px(4), hintW, Px(44)),
                $"<color=#9E9E9E>↑/↓ 或 1-0 选择　{Key(RogueKeys.LegacyBuy)} 买一级　{Key(RogueKeys.LegacyRefund)} 退一级　{Key(RogueKeys.LegacySchoolNext)} 切换流派　也可以用鼠标点击</color>", Small);

            if (Clicked(resetRect))
                LegacyShop.ResetAll();
            if (Clicked(confirmRect))
                RunManager.ConfirmLegacy();
        }

        private static string Key(KeyCode k) => k switch
        {
            KeyCode.RightArrow => "→",
            KeyCode.LeftArrow => "←",
            KeyCode.UpArrow => "↑",
            KeyCode.DownArrow => "↓",
            KeyCode.Return => "Enter",
            _ => k.ToString(),
        };

        private static void DrawRow(Rect rect, int index, LegacyItem item)
        {
            var lv = LegacyShop.Level(item.Id);
            var selected = index == _sel;
            Fill(rect, selected || Hover(rect) ? FillCardHover : FillCard);
            if (selected)
                FillColor(new Rect(rect.x, rect.y, Px(5), rect.height), Gold);
            if (selected && GamepadInput.Active)
                GamepadInput.DrawFocusFrame(rect);

            var key = index < 9 ? (index + 1).ToString() : "0";
            var owned = lv > 0 ? "#FFD54F" : "#E0E0E0";
            GUI.Label(new Rect(rect.x + Px(14), rect.y + Px(2), Px(230), rect.height), $"<color={owned}>[{key}] {item.Name}</color>", CardName);

            var pips = new StringBuilder();
            for (var i = 0; i < item.MaxLevel; i++)
                pips.Append(i < lv ? "■" : "□");
            GUI.Label(new Rect(rect.x + Px(250), rect.y + Px(2), Px(150), rect.height), $"<color={owned}>Lv {lv}/{item.MaxLevel}  {pips}</color>", Body);

            GUI.Label(new Rect(rect.x + Px(410), rect.y + Px(4), Px(500), rect.height), $"<color=#BDBDBD>{item.Desc(lv)}</color>", Small);

            var price = LegacyShop.NextPrice(item);
            var priceText = lv >= item.MaxLevel ? "<color=#7CE08A>已满级</color>"
                : $"下一级 <color={(price <= LegacyShop.Available ? "#FFD54F" : "#FF6B6B")}>{price}</color> 点";
            GUI.Label(new Rect(rect.x + rect.width - Px(300), rect.y + Px(2), Px(150), rect.height), priceText, Body);

            var minus = new Rect(rect.x + rect.width - Px(140), rect.y + Px(6), Px(60), rect.height - Px(12));
            var plus = new Rect(rect.x + rect.width - Px(70), rect.y + Px(6), Px(60), rect.height - Px(12));
            DrawButton(minus, "−", new Color(0.7f, 0.35f, 0.3f), LegacyShop.CanRefund(item));
            DrawButton(plus, "＋", Green, LegacyShop.CanBuy(item));

            if (Clicked(plus))
            {
                _sel = index;
                LegacyShop.Buy(item);
            }
            else if (Clicked(minus))
            {
                _sel = index;
                LegacyShop.Refund(item);
            }
            else if (Clicked(rect))
                _sel = index;
        }

        private static void DrawSchoolRow(float x, float y, float width)
        {
            var chosen = LegacyShop.ChosenLine;
            if (chosen == null)
            {
                GUI.Label(new Rect(x + Px(14), y + Px(8), width, Px(30)),
                    "<color=#757575>流派偏好：购买后可在这里选一条融合路线（路线上的流派卡权重 ×1.5，每个王朝都能换）</color>", Small);
                return;
            }
            var lines = CardRules.FusionPrefs;
            GUI.Label(new Rect(x + Px(14), y + Px(8), Px(170), Px(30)), $"偏好路线（{Key(RogueKeys.LegacySchoolNext)}）：", Body);
            var chipW = (width - Px(190)) / lines.Length;
            for (var i = 0; i < lines.Length; i++)
            {
                var line = lines[i];
                var rect = new Rect(x + Px(180) + i * chipW, y + Px(4), chipW - Px(6), Px(44));
                var col = RunManager.SchoolColor(line.Schools[0]);
                var on = line.Id == chosen.Id;
                var schools = string.Join("、", line.Schools.Select(UpgradeCatalog.SchoolName));
                FillColor(rect, on ? new Color(col.r, col.g, col.b, 0.9f) : new Color(0.16f, 0.15f, 0.18f, 0.95f));
                var ink = on ? "#101010" : Hex(col);
                GUI.Label(rect, $"<color=#{ink}>{line.Name}\n{schools}</color>", Small);
                if (Clicked(rect))
                    LegacyShop.SetLine(line.Id);
            }
            GUI.Label(new Rect(x + Px(14), y + Px(50), width, Px(28)),
                $"<color=#FFE082>{CardRules.PartnerText(chosen)}</color>", Small);
        }

        private static GUIStyle _buttonText;
        private static int _buttonTextSize = -1;

        private static GUIStyle ButtonText()
        {
            var src = UiKit.Title;
            if (src == null)
                return GUI.skin.label;
            if (_buttonText == null || _buttonTextSize != src.fontSize)
            {
                _buttonText = new GUIStyle(src)
                {
                    clipping = TextClipping.Clip,
                    wordWrap = false,
                    alignment = TextAnchor.MiddleCenter,
                };
                _buttonTextSize = src.fontSize;
            }
            return _buttonText;
        }

        private static void DrawButton(Rect rect, string text, Color color, bool enabled)
        {
            var hover = enabled && Hover(rect);
            var c = enabled ? color : Grey;
            FillColor(rect, new Color(c.r, c.g, c.b, hover ? 0.95f : 0.75f));
            GUI.Label(rect, enabled ? $"<color=#FFFFFF>{text}</color>" : $"<color=#8A8A8A>{text}</color>", ButtonText());
        }

        // ───────────── run end summary ─────────────

        /// <summary>Points breakdown of the run that just ended; click to dismiss (also dismissed when the next dynasty starts).</summary>
        public static void DrawResult()
        {
            var r = RunManager.LastResult;
            if (r == null || RunManager.LegacyPanelOpen)
                return;
            var w = Px(980);
            var rect = new Rect((Screen.width - w) / 2f, Px(110), w, Px(104));
            Fill(rect, FillPanel);
            FillColor(new Rect(rect.x, rect.y, Px(6), rect.height), Gold);
            GUI.Label(new Rect(rect.x + Px(20), rect.y + Px(8), rect.width - Px(40), Px(30)), "<color=#FFD54F>本局结束</color>", CardName);
            GUI.Label(new Rect(rect.x + Px(20), rect.y + Px(38), rect.width - Px(40), Px(30)), r.Describe(), Body);
            var meta = RunManager.Meta;
            GUI.Label(new Rect(rect.x + Px(20), rect.y + Px(70), rect.width - Px(40), Px(28)),
                $"<color=#9E9E9E>累计传承 {meta?.Legacy ?? 0} 点，可用 {LegacyShop.Available} 点　下一个王朝开始时可在传承商店花费（点击此处关闭）</color>", Small);
            if (Clicked(rect))
                RunManager.LastResult = null;
        }
    }
}
