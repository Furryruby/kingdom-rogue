using HarmonyLib;
using KingdomRogue.Core;
using UnityEngine;

namespace KingdomRogue.Systems
{
    /// <summary>
    /// Four seasons of 16 reign-days each, starting at spring on day 0.
    /// Winter has no income or speed change. Blood-moon dates stay on the vanilla calendar.
    /// </summary>
    internal static class Seasons
    {
        public const int Length = 16;

        public static void Patch(Harmony harmony)
        {
            var m = AccessTools.Method(typeof(Director), "GetSeasonFromDay");
            if (m != null)
                harmony.Patch(m, postfix: new HarmonyMethod(typeof(Seasons), nameof(SeasonFromDay_Postfix)));
        }

        public static Season OfDay(int day)
        {
            var i = ((day % (Length * 4)) + Length * 4) % (Length * 4);
            if (i < Length) return Season.Spring;
            if (i < Length * 2) return Season.Summer;
            if (i < Length * 3) return Season.Autumn;
            return Season.Winter;
        }

        public static Season Now()
        {
            var dir = GameAccess.Director;
            return OfDay(dir != null ? dir.TotalDaysInReign : 0);
        }

        public static float FarmIncome => Now() switch
        {
            Season.Spring => 0.85f,
            Season.Autumn => 1.25f,
            _ => 1f,
        };

        public static float HuntIncome => Now() switch
        {
            Season.Spring => 1.25f,
            Season.Summer => 0.85f,
            _ => 1f,
        };

        /// <summary>Movement multiplier. Summer +20%, autumn −10%.</summary>
        public static float Move => Now() switch
        {
            Season.Summer => 1.2f,
            Season.Autumn => 0.9f,
            _ => 1f,
        };

        /// <summary>Attack-speed multiplier (cooldown is divided by this). Summer +20%, autumn −10%.</summary>
        public static float AttackSpeed => Now() switch
        {
            Season.Summer => 1.2f,
            Season.Autumn => 0.9f,
            _ => 1f,
        };

        /// <summary>Worker task time. Summer finishes 20% faster. Autumn does not slow chopping.</summary>
        public static float WorkTime => Now() == Season.Summer ? 1f / 1.2f : 1f;

        /// <summary>Construction job size. Summer is already faster via work time. Autumn jobs take 10% longer.</summary>
        public static float BuildPoints => Now() == Season.Autumn ? 1f / 0.9f : 1f;

        /// <summary>Whole coins plus a roll for the fraction, so +25% on 1 coin is sometimes 2 and −15% is sometimes 0.</summary>
        public static int ScaleCoins(int n, float mult)
        {
            if (n <= 0 || mult > 0.999f && mult < 1.001f)
                return n;
            var v = n * mult;
            var whole = Mathf.FloorToInt(v + 1e-4f);
            var frac = v - whole;
            if (frac > 0.001f && Random.value < frac)
                whole++;
            return Mathf.Max(0, whole);
        }

        private static Season _shown;

        /// <summary>Point the visible season at the 16-day calendar. No search.</summary>
        public static void Sync()
        {
            var dir = GameAccess.Director;
            if (dir == null)
                return;
            var want = Now();
            if (dir.CurrentSeason != want)
                dir.CurrentSeason = want;
            var world = GameAccess.Mgr != null ? GameAccess.Mgr.world : null;
            if (world != null)
            {
                if (world.currentSeason != want)
                    world.currentSeason = want;
                if (Mathf.Abs(world.seasonChangeDays - Length) > 0.1f)
                    world.seasonChangeDays = Length;
            }
            if (want == _shown)
                return;
            _shown = want;
            var day = dir.TotalDaysInReign;
            RogueLog.Info($"[season] {Name(want)} day={day} inSeason={day % Length} farm x{FarmIncome:0.00} hunt x{HuntIncome:0.00} move x{Move:0.00} attack x{AttackSpeed:0.00} work x{WorkTime:0.00} build x{BuildPoints:0.00}");
        }

        /// <summary>Step the reign day through summer, autumn and winter, log each, then put the day back.</summary>
        public static void DebugWalk()
        {
            var dir = GameAccess.Director;
            if (dir == null)
                return;
            var day = dir.TotalDaysInReign;
            foreach (var d in new[] { 16, 32, 48, day })
            {
                dir.TotalDaysInReign = d;
                _shown = d == 16 ? Season.Spring : d == 32 ? Season.Summer : d == 48 ? Season.Autumn : Season.Winter;
                Sync();
            }
            RogueLog.Info($"[season] walk restored day={dir.TotalDaysInReign}");
        }

        public static string Name(Season s) => s switch
        {
            Season.Spring => "春",
            Season.Summer => "夏",
            Season.Autumn => "秋",
            Season.Winter => "冬",
            _ => s.ToString(),
        };

        private static void SeasonFromDay_Postfix(int __0, ref Season __result) => __result = OfDay(__0);
    }
}
