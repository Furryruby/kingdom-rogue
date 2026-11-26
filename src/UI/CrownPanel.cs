using System;
using System.Linq;
using System.Text;
using KingdomRogue.Core;
using KingdomRogue.Run;
using UnityEngine;
using static KingdomRogue.UI.UiKit;

namespace KingdomRogue.UI
{
    /// <summary>
    /// The crown level (王冠等级) selection panel: shown after the legacy shop closes and before the first draft, game paused.
    /// ←/→ change the level, ↑/↓ (or 1-3) pick one of the vertically stacked blessings, Enter confirms; the pad uses the same
    /// directions and every control also works with the mouse.
    /// Plain static class like <see cref="LegacyPanel"/>: <see cref="HandleKeys"/> from Update, <see cref="Draw"/> from OnGUI.
    /// </summary>
    internal static class CrownPanel
    {
        private static bool _init;
        private static int _level;
        private static int _blessing;

        private static readonly Color Gold = new(1f, 0.85f, 0.3f);
        private static readonly Color Green = new(0.35f, 0.8f, 0.45f);
        private static readonly Color Grey = new(0.35f, 0.35f, 0.38f);

        private const int MaxRuleRows = 9;

        private static int Highest => DifficultyManager.SelectableHighest;

        private static void EnsureInit()
        {
            if (!_init)
            {
                _init = true;
                _level = RunManager.Meta?.SelectedCrown ?? 0;
                _blessing = 0;
            }
            // Insert / cfg can switch the test unlock while the panel is open.
            _level = Mathf.Clamp(_level, 0, Highest);
        }

        public static void HandleKeys()
        {
            if (!DifficultyManager.CrownPanelOpen)
            {
                _init = false;
                return;
            }
            EnsureInit();
            if (Input.GetKeyDown(KeyCode.LeftArrow))
                Change(-1);
            if (Input.GetKeyDown(KeyCode.RightArrow))
                Change(1);
            if (Input.GetKeyDown(KeyCode.UpArrow))
                MoveBlessing(-1);
            if (Input.GetKeyDown(KeyCode.DownArrow))
                MoveBlessing(1);
            var offer = RunManager.Run.BlessingOffer;
            for (var i = 0; i < offer.Count && i < 3; i++)
                if (Input.GetKeyDown(KeyCode.Alpha1 + i) || Input.GetKeyDown(KeyCode.Keypad1 + i))
                    _blessing = i;
            if (Input.GetKeyDown(RogueKeys.LegacyConfirm) || Input.GetKeyDown(KeyCode.KeypadEnter))
                Confirm();
        }

        /// <summary>Gamepad (only while GamepadInput.Active): ←/→ level, ↑/↓ blessing, A confirm. Call after <see cref="HandleKeys"/>.</summary>
        public static void HandlePad()
        {
            if (!DifficultyManager.CrownPanelOpen)
                return;
            EnsureInit();
            if (GamepadInput.Left || GamepadInput.Prev)
                Change(-1);
            if (GamepadInput.Right || GamepadInput.Next)
                Change(1);
            if (GamepadInput.Up)
                MoveBlessing(-1);
            if (GamepadInput.Down)
                MoveBlessing(1);
            if (GamepadInput.Confirm)
                Confirm();
        }

        private static void Change(int delta) => _level = Mathf.Clamp(_level + delta, 0, Highest);

        private static void MoveBlessing(int delta)
        {
            var n = Math.Min(3, RunManager.Run.BlessingOffer.Count);
            if (n > 0)
                _blessing = (_blessing + delta + n) % n;
        }

        private static void Confirm()
        {
            var offer = RunManager.Run.BlessingOffer;
            var id = offer.Count > 0 ? offer[Mathf.Clamp(_blessing, 0, offer.Count - 1)] : "";
            DifficultyManager.ConfirmCrown(_level, id);
            _init = false;
        }

        public static void Draw()
        {
            if (!DifficultyManager.CrownPanelOpen)
                return;
            EnsureInit();
            var run = RunManager.Run;
            var meta = RunManager.Meta;
            var rules = DifficultyRules.UpTo(_level).Where(r => r.Level > 0).OrderByDescending(r => r.Level).ToList();
            var shown = rules.Take(MaxRuleRows).ToList();

            var w = Px(1180);
            var x = (Screen.width - w) / 2f;
            var y = Px(36);
            var rowH = Px(30);
            var penalties = DifficultyManager.PenaltiesFor(_level);
            var blessings = Math.Min(3, run.BlessingOffer.Count);
            var blessH = Px(46);
            var blessGap = Px(6);
            var textW = w - Px(64);
            var ruleTexts = shown.Select(r => $"<color={(r.Kind == RuleKind.Minor ? "#BDBDBD" : r.Kind == RuleKind.Major ? "#FF9E40" : "#FF5252")}>{r.Level} 级{(DifficultyRules.IsBigStep(r.Level) ? "【大】" : "")} {r.Name}：{r.Text}</color>").ToList();
            var ruleHs = ruleTexts.Select(t => Mathf.Max(rowH, Mathf.CeilToInt(TextHeight(Small, t, textW)) + Px(6))).ToList();
            var penTexts = penalties.Select(p => $"<color=#FF8A80>{p.Name}：{p.Desc}</color>").ToList();
            var penHs = penTexts.Select(t => Mathf.Max(rowH, Mathf.CeilToInt(TextHeight(Small, t, textW)) + Px(6))).ToList();
            var h = Px(310) + (ruleHs.Count == 0 ? rowH : ruleHs.Sum()) + (rules.Count > shown.Count ? rowH : 0) + penHs.Sum() + Px(170)
                    + Math.Max(1, blessings) * (blessH + blessGap);
            Fill(new Rect(x, y, w, h), FillPanel);

            GUI.Label(new Rect(x, y + Px(8), w, Px(36)), "<color=#FFD54F>王冠 · 选择本王朝的难度（游戏已暂停）</color>", UiKit.Title);

            // level selector
            var yy = y + Px(56);
            var left = new Rect(x + Px(24), yy, Px(70), Px(46));
            var right = new Rect(x + Px(24) + Px(420), yy, Px(70), Px(46));
            DrawButton(left, "◀", new Color(0.4f, 0.45f, 0.6f), _level > 0);
            DrawButton(right, "▶", new Color(0.4f, 0.45f, 0.6f), _level < Highest);
            GUI.Label(new Rect(x + Px(24) + Px(80), yy, Px(330), Px(46)), $"<color=#FFB74D>王冠 {_level}</color>" +
                (_level == 0 ? " <color=#9E9E9E>（原版非常困难）</color>" : DifficultyRules.IsBigStep(_level) ? " <color=#FF9E40>大提升</color>" : ""), UiKit.Title);
            if (Clicked(left))
                Change(-1);
            if (Clicked(right))
                Change(1);

            var info = new StringBuilder();
            var real = Math.Max(0, meta?.HighestCrown ?? 0);
            if (DifficultyManager.TestUnlockAll)
                info.Append($"<color=#FF80AB>测试：全部解锁</color>　<color=#9E9E9E>真实进度 0–{real} 级，不会改写</color>");
            else
            {
                info.Append($"已解锁 0–{Highest} 级");
                if (Highest < DifficultyRules.MaxLevel)
                    info.Append($"　<color=#9E9E9E>以当前最高等级通关一个王朝后解锁 {Highest + 1} 级</color>");
            }
            info.Append($"　传承点加成 <color=#FFD54F>×{(10 + _level) / 10f:0.0#}</color>");
            GUI.Label(new Rect(x + Px(530), yy + Px(2), w - Px(550), Px(44)), info.ToString(), Body);

            var added = DifficultyRules.Rule(_level);
            var newText = _level == 0 || added == null ? "本级新增：无" : $"本级新增：{added.Name}——{added.Text}";
            GUI.Label(new Rect(x + Px(24), yy + Px(54), w - Px(48), Px(28)), $"<color=#FFD54F>{newText}</color>", Small);
            GUI.Label(new Rect(x + Px(24), yy + Px(82), w - Px(48), Px(28)), $"<color=#BDBDBD>累计：{DifficultyManager.StepSummary(_level)}</color>", Small);
            var after = DifficultyManager.ActivateAfterDay;
            GUI.Label(new Rect(x + Px(24), yy + Px(110), w - Px(48), Px(28)),
                after > 0 && _level > 0
                    ? $"<color=#7CE08A>前 {after} 天按 0 级（原版非常困难）进行，第 {after + 1} 天黎明起王冠难度生效；开局祝福和开局惩罚立即生效</color>"
                    : "<color=#9E9E9E>王冠难度从开局起生效</color>", Small);

            // rules
            var ry = yy + Px(146);
            GUI.Label(new Rect(x + Px(24), ry, w - Px(48), Px(28)), _level == 0 ? "<color=#E0E0E0>规则：无额外规则（与原版「非常困难」一致，仅有 mod 本身的玩法）</color>" : "<color=#E0E0E0>本级生效的规则（累计，最新在前）：</color>", Body);
            ry += Px(30);
            for (var i = 0; i < ruleTexts.Count; i++)
            {
                GUI.Label(new Rect(x + Px(40), ry, textW, ruleHs[i]), ruleTexts[i], Small);
                ry += ruleHs[i];
            }
            if (rules.Count > shown.Count)
            {
                GUI.Label(new Rect(x + Px(40), ry, w - Px(64), rowH), $"<color=#757575>……另有 {rules.Count - shown.Count} 条较低等级的规则（局内 F6 详情可查看全部）</color>", Small);
                ry += rowH;
            }

            // penalties
            ry += Px(6);
            if (penalties.Count > 0)
            {
                GUI.Label(new Rect(x + Px(24), ry, w - Px(48), Px(28)), "<color=#FF6B6B>开局惩罚（从本级效果里随机挑选，开局即生效，本局固定）：</color>", Body);
                ry += Px(30);
                for (var i = 0; i < penTexts.Count; i++)
                {
                    GUI.Label(new Rect(x + Px(40), ry, textW, penHs[i]), penTexts[i], Small);
                    ry += penHs[i];
                }
            }
            else
            {
                GUI.Label(new Rect(x + Px(24), ry, w - Px(48), Px(28)), "<color=#7CE08A>本级没有开局惩罚（7 级起 1 项，14 级起 2 项）</color>", Body);
                ry += Px(30);
            }

            // blessings
            ry += Px(8);
            GUI.Label(new Rect(x + Px(24), ry, w - Px(48), Px(28)), "<color=#7CE08A>选择一个开局祝福（↑/↓）：</color>", Body);
            ry += Px(32);
            var offer = run.BlessingOffer;
            var nameW = Px(300);
            for (var i = 0; i < blessings; i++)
            {
                var b = DifficultyRules.Blessing(offer[i]);
                if (b == null)
                    continue;
                var rect = new Rect(x + Px(24), ry + i * (blessH + blessGap), w - Px(48), blessH);
                var sel = i == _blessing;
                Fill(rect, sel || Hover(rect) ? FillCardHover : FillCard);
                if (sel)
                    FillColor(new Rect(rect.x, rect.y, Px(5), rect.height), Gold);
                if (sel && GamepadInput.Active)
                    GamepadInput.DrawFocusFrame(rect);
                GUI.Label(new Rect(rect.x + Px(16), rect.y + Px(8), nameW, Px(32)), $"<color={(sel ? "#FFD54F" : "#E0E0E0")}>{(sel ? "▶ " : "")}[{i + 1}] {b.Name}</color>", CardName);
                GUI.Label(new Rect(rect.x + Px(16) + nameW, rect.y + Px(12), rect.width - nameW - Px(28), Px(30)), $"<color={(sel ? "#FFFFFF" : "#BDBDBD")}>{b.Desc}</color>", Small);
                if (Clicked(rect))
                    _blessing = i;
            }
            ry += Math.Max(1, blessings) * (blessH + blessGap) + Px(8);

            var confirm = new Rect(x + w - Px(24) - Px(360), ry, Px(360), Px(44));
            DrawButton(confirm, "确认并开始  Enter", Green, true);
            GUI.Label(new Rect(x + Px(24), ry + Px(4), w - Px(430), Px(40)),
                "<color=#9E9E9E>←/→ 选择等级　↑/↓ 或 1-3 选择祝福　Enter 确认　也可以用鼠标点击　确认后本局等级不能更改</color>", Small);
            if (Clicked(confirm))
                Confirm();
        }

        private static void DrawButton(Rect rect, string text, Color color, bool enabled)
        {
            var hover = enabled && Hover(rect);
            var c = enabled ? color : Grey;
            FillColor(rect, new Color(c.r, c.g, c.b, hover ? 0.95f : 0.75f));
            GUI.Label(rect, enabled ? $"<color=#FFFFFF>{text}</color>" : $"<color=#8A8A8A>{text}</color>", UiKit.Title);
        }
    }
}
