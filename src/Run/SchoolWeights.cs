using System.Collections.Generic;
using System.Linq;
using System.Text;
using KingdomRogue.Data;

namespace KingdomRogue.Run
{
    /// <summary>
    /// Draft and random-grant school weights. Every player-facing school starts at 10.
    /// A chosen single-school card adds 2. A chosen fusion adds 1 to each of its schools.
    /// A chosen fusion king sets those schools back to 10. Random grants are not choices.
    /// </summary>
    internal static class SchoolWeights
    {
        public const int Start = 10;

        public const string RulesText =
            "流派权重：每个流派从 10 开始。选到单流派卡，该派 +2；选到融合卡，涉及的流派各 +1；选到融合王卡后，这几派回到 10。\n抽卡和随机获得都先乘流派权重，再乘原来的卡牌权重。偏好路线仍另外 ×1.5，该路线的王卡再 ×5。";

        public static void Ensure(RunState run)
        {
            if (run == null)
                return;
            run.WeightPicks ??= new List<string>();
            run.RandomStacks ??= new Dictionary<string, int>();
            run.WhimRaw ??= new List<int>();
            var n = (int)School.Random + 1;
            run.SchoolWeight ??= new List<int>();
            while (run.SchoolWeight.Count < n)
                run.SchoolWeight.Add(Start);
            if (run.SchoolWeight.Count > n)
                run.SchoolWeight.RemoveRange(n, run.SchoolWeight.Count - n);
        }

        public static void NoteChoice(RunState run, string id)
        {
            if (run == null || string.IsNullOrEmpty(id))
                return;
            Ensure(run);
            run.WeightPicks.Add(id);
            Rebuild(run);
        }

        public static void ForgetChoice(RunState run, string id)
        {
            if (run?.WeightPicks == null || string.IsNullOrEmpty(id))
                return;
            run.WeightPicks.Remove(id);
            Rebuild(run);
        }

        public static void Rebuild(RunState run)
        {
            Ensure(run);
            for (var i = 0; i < run.SchoolWeight.Count; i++)
                run.SchoolWeight[i] = Start;
            foreach (var id in run.WeightPicks)
            {
                var def = UpgradeCatalog.Get(id);
                if (def == null)
                    continue;
                if (def.FusionKing)
                {
                    Set(run, def.School, Start);
                    if (def.School2.HasValue)
                        Set(run, def.School2.Value, Start);
                    if (def.School3.HasValue)
                        Set(run, def.School3.Value, Start);
                    continue;
                }
                if (def.School2.HasValue)
                {
                    Add(run, def.School, 1);
                    if (def.School2.Value != def.School)
                        Add(run, def.School2.Value, 1);
                    if (def.School3.HasValue && def.School3.Value != def.School && def.School3.Value != def.School2.Value)
                        Add(run, def.School3.Value, 1);
                }
                else
                    Add(run, def.School, 2);
            }
        }

        /// <summary>1 when every involved school is still at the starting weight.</summary>
        public static float Factor(RunState run, UpgradeDef def)
        {
            if (run == null || def == null)
                return 1f;
            Ensure(run);
            var schools = new List<School> { def.School };
            if (def.School2.HasValue && def.School2.Value != def.School)
                schools.Add(def.School2.Value);
            if (def.School3.HasValue && !schools.Contains(def.School3.Value))
                schools.Add(def.School3.Value);
            schools.RemoveAll(s => s == School.Blood);
            if (schools.Count == 0)
                return 1f;
            float sum = 0f;
            foreach (var s in schools)
                sum += run.SchoolWeight[(int)s];
            return sum / schools.Count / Start;
        }

        public static string Dump(RunState run)
        {
            Ensure(run);
            var sb = new StringBuilder();
            foreach (School s in System.Enum.GetValues(typeof(School)))
            {
                if (s == School.Blood)
                    continue;
                if (sb.Length > 0)
                    sb.Append(' ');
                sb.Append(UpgradeCatalog.SchoolName(s)).Append('=').Append(run.SchoolWeight[(int)s]);
            }
            return sb.ToString();
        }

        private static void Add(RunState run, School school, int n)
        {
            if (school == School.Blood)
                return;
            run.SchoolWeight[(int)school] += n;
        }

        private static void Set(RunState run, School school, int n)
        {
            if (school == School.Blood)
                return;
            run.SchoolWeight[(int)school] = n;
        }
    }
}
