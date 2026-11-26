using System.Collections.Generic;
using System.Text;

namespace KingdomRogue.Run
{
    /// <summary>
    /// K16: the "负面效果" page of the details panel (F6 / Y). Lists the run's negative effects and the crown level in force.
    /// The periodic negatives (K8, every 4 days) and the blood-moon curses (K9) plug in through <see cref="DescribeLines"/>.
    /// </summary>
    internal static class NegativeEffects
    {
        /// <summary>
        /// One line per owned negative effect (name, stacks/cap, total effect, day gained), grouped by the caller's own headings.
        /// Empty until K8/K9 exist.
        /// </summary>
        public static List<string> DescribeLines() => new();

        public static bool ChoicePending => false;

        public static string PageText()
        {
            var sb = new StringBuilder();
            sb.AppendLine("<b><color=#FF6B6B>定期负面（每 4 天） / 血月诅咒</color></b>");
            var lines = DescribeLines();
            if (lines.Count == 0)
                sb.AppendLine("  <color=#757575>定期负面 / 血月诅咒：待 K8/K9 实现</color>");
            foreach (var line in lines)
                sb.AppendLine(line);
            sb.AppendLine();
            sb.AppendLine("<b><color=#FFB74D>难度管理器（王冠等级效果）</color></b>");
            var crown = DifficultyManager.DetailLines();
            if (crown.Count == 0)
                sb.AppendLine("  <color=#757575>—</color>");
            foreach (var line in crown)
                sb.AppendLine(line);
            return sb.ToString();
        }
    }
}
