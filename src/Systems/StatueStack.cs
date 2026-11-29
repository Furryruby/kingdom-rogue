using System;
using System.Collections.Generic;
using HarmonyLib;
using KingdomRogue.Core;
using KingdomRogue.Data;
using KingdomRogue.Run;
using UnityEngine;

namespace KingdomRogue.Systems
{
    /// <summary>
    /// When a blessing card and the island's lit statue are both active, numeric statue deltas are multiplied by 1.5.
    /// Two cards that grant the same blessing do not stack with each other. Non-numeric parts (tint, duration) are not stacked.
    /// Knight purse: the vanilla statue adds 3 coins; half of that is 1.5, rounded away from zero to +2 on top of the statue cap.
    /// </summary>
    internal static class StatueStack
    {
        private static readonly Dictionary<Statue.Deity, string> Last = new();
        private static float _archerReduction = -1f;
        private static float _workerFactor = 1f;
        private static float _farmFactor = 1f;
        private static readonly Dictionary<int, float> FarmBase = new();

        public static int KnightExtraCoins => Stack(Statue.Deity.Knight) >= 1.5f ? 2 : 0;

        /// <summary>Multiplier on the unbuffed worker time. 1 = no extra. Below 1 = faster.</summary>
        public static float WorkerTimeFactor
        {
            get
            {
                if (Stack(Statue.Deity.Worker) < 1.5f || _workerFactor >= 0.999f)
                    return 1f;
                return Mathf.Max(0.25f, 1f - 1.5f * (1f - _workerFactor));
            }
        }

        public static float Stack(Statue.Deity deity)
        {
            if (!RunManager.HasRun || RunManager.Stats == null)
                return 0f;
            var card = HasCard(deity);
            var lit = Lit(deity);
            if (card && lit)
                return 1.5f;
            if (card || lit)
                return 1f;
            return 0f;
        }

        public static void Patch(Harmony harmony)
        {
            Hook(harmony, typeof(Archer), nameof(Archer.ActivateBuff), nameof(Archer_Prefix), nameof(Archer_Postfix));
            Hook(harmony, typeof(Worker), nameof(Worker.ActivateBuff), nameof(Worker_Prefix), nameof(Worker_Postfix));
            Hook(harmony, typeof(Farmer), nameof(Farmer.ActivateBuff), nameof(Farmer_Prefix), nameof(Farmer_Postfix));
            Hook(harmony, typeof(Knight), nameof(Knight.ActivateStatueBuff), nameof(Knight_Prefix), nameof(Knight_Postfix));
        }

        private static void Hook(Harmony harmony, Type type, string name, string prefix, string postfix)
        {
            var m = AccessTools.Method(type, name);
            if (m == null)
            {
                RogueLog.Warn($"[bless] {type.Name}.{name} not found");
                return;
            }
            harmony.Patch(m, prefix: new HarmonyMethod(typeof(StatueStack), prefix), postfix: new HarmonyMethod(typeof(StatueStack), postfix));
        }

        public static void Tick()
        {
            if (!RunManager.HasRun)
                return;
            LogAll();
            try
            {
                if (_archerReduction >= 0f)
                {
                    foreach (var a in GameAccess.FindAll<Archer>())
                        if (a != null)
                            ApplyArcher(a);
                }
                if (Stack(Statue.Deity.Farmer) >= 1.5f && _farmFactor > 0f && _farmFactor < 0.999f)
                {
                    foreach (var f in GameAccess.FindAll<Farmer>())
                    {
                        if (f == null || !FarmBase.TryGetValue(f.GetInstanceID(), out var b) || b <= 0f)
                            continue;
                        f._farmTime = b * Mathf.Max(0.25f, 1f - 1.5f * (1f - _farmFactor));
                    }
                }
            }
            catch (Exception ex) { RogueLog.Debug("StatueStack.Tick: " + ex.Message); }
        }

        /// <summary>Slash cooldown to use instead of the cached unbuffed value. Returns the unbuffed value when the statue is not a numeric speed buff.</summary>
        public static float KnightSlash(Knight k, float unbuffed)
        {
            if (k == null || !k.statueBuffActive)
                return unbuffed;
            var statue = k._statueBuffSlashCooldown;
            if (statue <= 0.05f || statue >= unbuffed - 0.01f)
                return unbuffed;
            if (Stack(Statue.Deity.Knight) >= 1.5f)
                return statue - 0.5f * (unbuffed - statue);
            return statue;
        }

        private static bool HasCard(Statue.Deity deity)
        {
            var s = RunManager.Stats;
            return deity switch
            {
                Statue.Deity.Archer => s.BlessArcher,
                Statue.Deity.Worker => s.BlessWorker,
                Statue.Deity.Knight => s.BlessKnight,
                Statue.Deity.Farmer => s.BlessFarmer,
                _ => false,
            };
        }

        private static bool Lit(Statue.Deity deity)
        {
            foreach (var st in GameAccess.FindAll<Statue>())
            {
                if (st != null && st.deity == deity && st.deityStatus == Statue.DeityStatus.Activated)
                    return true;
            }
            try
            {
                var save = CampaignSaveData.current;
                if (save != null && CampaignSaveData.GetDeityStatus(deity, save) == Statue.DeityStatus.Activated)
                    return true;
            }
            catch { }
            return false;
        }

        private static void LogAll()
        {
            foreach (var d in new[] { Statue.Deity.Archer, Statue.Deity.Worker, Statue.Deity.Knight, Statue.Deity.Farmer })
            {
                var card = HasCard(d) ? "on" : "off";
                var statue = Lit(d) ? "on" : "off";
                var line = $"[bless] {d} card={card} statue={statue} stack={Stack(d):0.0}";
                if (Last.TryGetValue(d, out var prev) && prev == line)
                    continue;
                Last[d] = line;
                RogueLog.Info(line);
            }
        }

        private static void NoteBuff(Statue.Deity deity, BuffData data)
        {
            if (data == null)
                return;
            RogueLog.Info($"[bless] vanilla {deity} BuffData cooldownReduction={data.AttackCooldownReduction:0.###} speed={data.SpeedModifer:0.###} duration={data.EffectDuration:0.###} type={data.BuffType}");
            if (data.BuffType != BuffType.AttackCooldownReduction && data.BuffType != BuffType.MovementSpeed)
                RogueLog.Info($"[bless] non-numeric {deity} buff type {data.BuffType} is not stacked");
        }

        private static void Archer_Prefix(Archer __instance, BuffData __0) => NoteBuff(Statue.Deity.Archer, __0);

        private static void Archer_Postfix(Archer __instance)
        {
            if (__instance == null)
                return;
            if (_archerReduction < 0f && __instance._cooldownReduction > 0.001f)
                _archerReduction = __instance._cooldownReduction;
            ApplyArcher(__instance);
            if (_archerReduction >= 0f)
                RogueLog.Info($"[bless] Archer cooldownReduction vanilla={_archerReduction:0.###} now={__instance._cooldownReduction:0.###} stack={Stack(Statue.Deity.Archer):0.0}");
        }

        private static void ApplyArcher(Archer a)
        {
            if (_archerReduction < 0f)
                return;
            var stack = Stack(Statue.Deity.Archer);
            if (stack >= 1.5f)
                a._cooldownReduction = _archerReduction * 1.5f;
            else if (stack >= 1f)
                a._cooldownReduction = _archerReduction;
        }

        private static void Worker_Prefix(Worker __instance, out float __state) =>
            __state = __instance != null ? __instance.workTime : 0f;

        private static void Worker_Postfix(Worker __instance, BuffData __0, float __state)
        {
            NoteBuff(Statue.Deity.Worker, __0);
            if (__instance == null || __state <= 0.01f)
                return;
            var after = __instance.workTime;
            if (Mathf.Abs(after - __state) > 0.01f)
                _workerFactor = after / __state;
            RogueLog.Info($"[bless] Worker workTime {__state:0.###}->{after:0.###} factor={_workerFactor:0.###} (non-workTime fields are not stacked)");
        }

        private static void Farmer_Prefix(Farmer __instance, out float __state)
        {
            __state = __instance != null ? __instance._farmTime : 0f;
            if (__instance != null && !FarmBase.ContainsKey(__instance.GetInstanceID()))
                FarmBase[__instance.GetInstanceID()] = __state;
        }

        private static void Farmer_Postfix(Farmer __instance, BuffData __0, float __state)
        {
            NoteBuff(Statue.Deity.Farmer, __0);
            if (__instance == null || __state <= 0.01f)
                return;
            var after = __instance._farmTime;
            if (Mathf.Abs(after - __state) > 0.01f)
                _farmFactor = after / __state;
            RogueLog.Info($"[bless] Farmer farmTime {__state:0.###}->{after:0.###} factor={_farmFactor:0.###}");
            if (Stack(Statue.Deity.Farmer) >= 1.5f && _farmFactor < 0.999f)
                __instance._farmTime = __state * Mathf.Max(0.25f, 1f - 1.5f * (1f - _farmFactor));
        }

        private static void Knight_Prefix(Knight __instance, out float __state) =>
            __state = __instance != null ? __instance._slashCooldown : 0f;

        private static void Knight_Postfix(Knight __instance, float __state)
        {
            if (__instance == null)
                return;
            RogueLog.Info($"[bless] Knight slash {__state:0.###}->{__instance._slashCooldown:0.###} statueSlash={__instance._statueBuffSlashCooldown:0.###} statueCoins={__instance._statueBuffMaxCoins} active={__instance.statueBuffActive} extraCoins={KnightExtraCoins}");
        }
    }
}
