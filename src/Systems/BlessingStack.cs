using System;
using System.Collections.Generic;
using System.Globalization;
using HarmonyLib;
using KingdomRogue.Core;
using KingdomRogue.Data;
using KingdomRogue.Run;
using UnityEngine;

namespace KingdomRogue.Systems
{
    /// <summary>
    /// G2. The vanilla statue buff and the matching card are the same buff, so they do not stack by themselves.
    /// The first time a watched number changes we record vanilla's ratio, put the field back, and
    /// <see cref="StatApplier"/> writes unbuffed × factor. One source keeps vanilla (stack 1). Both sources use 1.5.
    /// Fields that never change are logged once as non-numeric and are not stacked.
    /// </summary>
    internal static class BlessingStack
    {
        private static readonly Dictionary<string, float> Ratio = new();
        private static readonly HashSet<string> LoggedMeasure = new();
        private static readonly HashSet<string> LoggedFlat = new();
        private static readonly Dictionary<string, string> LoggedState = new();

        private static float _a0, _a1, _w0, _w1, _w2, _f0, _f1, _k0;
        private static bool _statuesKnown, _statueArcher, _statueWorker, _statueFarmer, _statueKnight;

        /// <summary>Next dawn, night, landing, card or portal drop looks the statues up again. Until then every unit shares this answer.</summary>
        public static void Invalidate() => _statuesKnown = false;

        public static void Patch(Harmony harmony)
        {
            PatchBuff(harmony, typeof(Archer), nameof(Archer_Prefix), nameof(Archer_Postfix));
            PatchBuff(harmony, typeof(Worker), nameof(Worker_Prefix), nameof(Worker_Postfix));
            PatchBuff(harmony, typeof(Farmer), nameof(Farmer_Prefix), nameof(Farmer_Postfix));
            var knight = AccessTools.Method(typeof(Knight), nameof(Knight.ActivateStatueBuff));
            if (knight != null)
                harmony.Patch(knight,
                    prefix: new HarmonyMethod(typeof(BlessingStack), nameof(Knight_Prefix)),
                    postfix: new HarmonyMethod(typeof(BlessingStack), nameof(Knight_Postfix)));
            else
                RogueLog.Warn("[bless] Knight.ActivateStatueBuff not found");

            var pay = AccessTools.Method(typeof(Statue), "Pay");
            if (pay != null)
                harmony.Patch(pay, postfix: new HarmonyMethod(typeof(BlessingStack), nameof(StatuePay_Postfix)));
            else
                RogueLog.Warn("[bless] Statue.Pay not found");

            var plots = AccessTools.PropertySetter(typeof(Farmhouse), nameof(Farmhouse.farmerStatueExtraFarmlands));
            if (plots != null)
                harmony.Patch(plots, prefix: new HarmonyMethod(typeof(BlessingStack), nameof(ExtraPlots_Prefix)));
            else
                RogueLog.Warn("[bless] Farmhouse.farmerStatueExtraFarmlands setter not found");
        }

        /// <summary>The statue writes its own plot count. With the card already owned, that write becomes one and a half.</summary>
        private static void ExtraPlots_Prefix(ref int __0)
        {
            if (__0 <= 0 || !RunManager.HasRun)
                return;
            var stack = Stack(Statue.Deity.Farmer, RunManager.Stats);
            if (stack < 1.25f)
            {
                if (__0 > _farmerPlots)
                    _farmerPlots = __0;
                return;
            }
            var want = Mathf.Max(1, Mathf.RoundToInt(_farmerPlots * stack));
            if (__0 <= _farmerPlots && __0 != want)
                __0 = want;
        }

        /// <summary>Paying for the farmer or worker statue while the matching card is already owned refreshes immediately to 1.5.</summary>
        private static void StatuePay_Postfix(Statue __instance)
        {
            try
            {
                Invalidate();
                if (__instance == null || !RunManager.HasRun)
                    return;
                if (__instance.deity != Statue.Deity.Farmer && __instance.deity != Statue.Deity.Worker)
                    return;
                if (__instance.deityStatus != Statue.DeityStatus.Activated)
                    return;
                var card = CardOn(__instance.deity, RunManager.Stats);
                RogueLog.Info($"[bless] {__instance.deity} statue paid card={(card ? "on" : "off")} -> refresh");
                StatApplier.RefreshNow();
            }
            catch (Exception ex) { RogueLog.Debug("StatuePay_Postfix: " + ex.Message); }
        }

        private static void PatchBuff(Harmony harmony, Type type, string prefix, string postfix)
        {
            var m = AccessTools.Method(type, "ActivateBuff");
            if (m == null)
            {
                RogueLog.Warn("[bless] " + type.Name + ".ActivateBuff not found");
                return;
            }
            harmony.Patch(m,
                prefix: new HarmonyMethod(typeof(BlessingStack), prefix),
                postfix: new HarmonyMethod(typeof(BlessingStack), postfix));
        }

        public static bool CardOn(Statue.Deity d, RogueStats s)
        {
            if (s == null)
                return false;
            return d switch
            {
                Statue.Deity.Archer => s.BlessArcher,
                Statue.Deity.Worker => s.BlessWorker,
                Statue.Deity.Farmer => s.BlessFarmer,
                Statue.Deity.Knight => s.BlessKnight,
                _ => false,
            };
        }

        public static bool StatueOn(Statue.Deity d)
        {
            if (!_statuesKnown)
            {
                _statuesKnown = true;
                _statueArcher = _statueWorker = _statueFarmer = _statueKnight = false;
                foreach (var s in GameAccess.FindAll<Statue>())
                {
                    if (s == null || s.deityStatus != Statue.DeityStatus.Activated)
                        continue;
                    switch (s.deity)
                    {
                        case Statue.Deity.Archer: _statueArcher = true; break;
                        case Statue.Deity.Worker: _statueWorker = true; break;
                        case Statue.Deity.Farmer: _statueFarmer = true; break;
                        case Statue.Deity.Knight: _statueKnight = true; break;
                    }
                }
            }
            return d switch
            {
                Statue.Deity.Archer => _statueArcher,
                Statue.Deity.Worker => _statueWorker,
                Statue.Deity.Farmer => _statueFarmer,
                Statue.Deity.Knight => _statueKnight,
                _ => false,
            };
        }

        /// <summary>0, 1, or 1.5.</summary>
        public static float Stack(Statue.Deity d, RogueStats s)
        {
            var card = CardOn(d, s);
            var statue = StatueOn(d);
            if (card && statue)
                return 1.5f;
            if (card || statue)
                return 1f;
            return 0f;
        }

        /// <summary>Multiplier for a "lower is better" time. 1 when we have not measured vanilla or nothing is active.</summary>
        public static float TimeFactor(Statue.Deity d, RogueStats s)
        {
            var stack = Stack(d, s);
            if (stack <= 0f)
                return 1f;
            var key = Key(d);
            if (!Ratio.TryGetValue(key, out var ratio) || ratio <= 0f)
                return 1f;
            var cut = 1f - ratio;
            return Mathf.Clamp(1f - cut * stack, 0.05f, 4f);
        }

        /// <summary>Multiplier for a "higher is better" speed. 1 when that field was not changed by the vanilla buff.</summary>
        public static float SpeedFactor(string field, Statue.Deity d, RogueStats s)
        {
            var stack = Stack(d, s);
            if (stack <= 0f || !Ratio.TryGetValue(field, out var ratio) || ratio <= 0f)
                return 1f;
            return Mathf.Clamp(1f + (ratio - 1f) * stack, 0.05f, 4f);
        }

        /// <summary>Extra coins on top of the vanilla +3, so stack 1.5 pays Round(3×1.5)=5.</summary>
        public static int KnightCoinExtra(RogueStats s)
        {
            if (Stack(Statue.Deity.Knight, s) < 1.49f)
                return 0;
            return Mathf.RoundToInt(3 * 1.5f) - 3;
        }

        public static void LogState(RogueStats s)
        {
            if (s == null)
                return;
            foreach (var d in new[] { Statue.Deity.Archer, Statue.Deity.Worker, Statue.Deity.Farmer, Statue.Deity.Knight })
            {
                var card = CardOn(d, s);
                var statue = StatueOn(d);
                if (!card && !statue)
                {
                    if (LoggedState.Remove(d.ToString()))
                        RogueLog.Info($"[bless] {d} card=off statue=off stack=0.0");
                    continue;
                }
                var stack = Stack(d, s);
                var line = $"[bless] {d} card={(card ? "on" : "off")} statue={(statue ? "on" : "off")} stack={stack.ToString("0.0", CultureInfo.InvariantCulture)}";
                if (LoggedState.TryGetValue(d.ToString(), out var prev) && prev == line)
                    continue;
                LoggedState[d.ToString()] = line;
                RogueLog.Info(line);
            }
        }

        private static string Key(Statue.Deity d) => d switch
        {
            Statue.Deity.Archer => "Archer.shootCooldownTime",
            Statue.Deity.Worker => "Worker.workTime",
            Statue.Deity.Farmer => "Farmer._farmTime",
            Statue.Deity.Knight => "Knight._slashCooldown",
            _ => d.ToString(),
        };

        private static void Observe(string field, float before, float after, BuffData data)
        {
            var delta = Mathf.Abs(after - before);
            if (before > 0.0001f && delta > 0.0001f)
            {
                var ratio = after / before;
                if (!Ratio.ContainsKey(field))
                    Ratio[field] = ratio;
                if (LoggedMeasure.Add(field))
                    RogueLog.Info($"[bless] measured {field} {before:0.###} -> {after:0.###} (ratio {ratio:0.###})");
                return;
            }
            if (LoggedFlat.Add(field))
            {
                var extra = data != null
                    ? $" AttackCooldownReduction={data.AttackCooldownReduction} SpeedModifer={data.SpeedModifer} EffectDuration={data.EffectDuration}"
                    : "";
                RogueLog.Info($"[bless] {field} non-numeric (watched field unchanged){extra}");
            }
        }

        private static void Archer_Prefix(Archer __instance)
        {
            if (__instance == null)
                return;
            _a0 = __instance.shootCooldownTime;
            _a1 = __instance.shootCooldownWithKnightTime;
        }

        private static void Archer_Postfix(Archer __instance, BuffData buffData)
        {
            if (__instance == null)
                return;
            Observe("Archer.shootCooldownTime", _a0, __instance.shootCooldownTime, buffData);
            Observe("Archer.shootCooldownWithKnightTime", _a1, __instance.shootCooldownWithKnightTime, buffData);
            __instance.shootCooldownTime = _a0;
            __instance.shootCooldownWithKnightTime = _a1;
        }

        private static void Worker_Prefix(Worker __instance)
        {
            if (__instance == null)
                return;
            _w0 = __instance.workTime;
            _w1 = __instance.walkSpeed;
            _w2 = __instance.runSpeed;
        }

        private static void Worker_Postfix(Worker __instance, BuffData buffData)
        {
            if (__instance == null)
                return;
            Observe("Worker.workTime", _w0, __instance.workTime, buffData);
            Observe("Worker.walkSpeed", _w1, __instance.walkSpeed, buffData);
            Observe("Worker.runSpeed", _w2, __instance.runSpeed, buffData);
            __instance.workTime = _w0;
            __instance.walkSpeed = _w1;
            __instance.runSpeed = _w2;
        }

        private static void Farmer_Prefix(Farmer __instance)
        {
            if (__instance == null)
                return;
            _f0 = __instance._farmTime;
            _f1 = __instance._forageTime;
        }

        private static void Farmer_Postfix(Farmer __instance, BuffData buffData)
        {
            if (__instance == null)
                return;
            Observe("Farmer._farmTime", _f0, __instance._farmTime, buffData);
            Observe("Farmer._forageTime", _f1, __instance._forageTime, buffData);
            __instance._farmTime = _f0;
            __instance._forageTime = _f1;
        }

        private static void Knight_Prefix(Knight __instance)
        {
            if (__instance == null)
                return;
            _k0 = __instance._slashCooldown;
        }

        private static void Knight_Postfix(Knight __instance)
        {
            if (__instance == null)
                return;
            Observe("Knight._slashCooldown", _k0, __instance._slashCooldown, null);
            __instance._slashCooldown = _k0;
        }

        // Farmer statue also opens extra plots on the farmhouse and empowers each field.
        // Card alone writes the vanilla amount. Card plus a lit statue writes one and a half (1 plot rounds to 2).

        private static int _farmerPlots = 1;
        private static bool _farmsTouched;
        private static readonly Dictionary<int, (int points, int coins, int full)> Empower = new();

        public static void ApplyFarmlands(RogueStats s, List<Farmland> lands)
        {
            if (s == null || lands == null)
                return;
            var stack = Stack(Statue.Deity.Farmer, s);
            if (stack <= 0f)
            {
                if (!_farmsTouched)
                    return;
                foreach (var f in lands)
                {
                    if (f == null || !Empower.ContainsKey(f.GetInstanceID()))
                        continue;
                    try { f.EmpowerFarmland(false); }
                    catch (Exception ex) { RogueLog.Debug("unempower: " + ex.Message); }
                }
                Empower.Clear();
                return;
            }
            _farmsTouched = true;
            foreach (var f in lands)
            {
                if (f == null)
                    continue;
                var id = f.GetInstanceID();
                try
                {
                    if (!f.isEmpowered)
                        f.EmpowerFarmland(true);
                }
                catch (Exception ex)
                {
                    RogueLog.Debug("empower: " + ex.Message);
                    continue;
                }
                if (!Empower.TryGetValue(id, out var snap))
                {
                    snap = (f._empowerFarmPoints, f._empowerExtraCoins, f.farmPoints);
                    Empower[id] = snap;
                    RogueLog.Info($"[bless] farmland empower snapshot points={snap.points} coins={snap.coins} farmPoints={snap.full}");
                }
                var wantCoins = Mathf.RoundToInt(snap.coins * stack);
                int wantPoints;
                if (snap.full > snap.points && snap.points > 0)
                    wantPoints = Mathf.Max(1, Mathf.RoundToInt(snap.full - (snap.full - snap.points) * stack));
                else
                    wantPoints = snap.points <= 0 ? snap.points : Mathf.Max(1, Mathf.RoundToInt(snap.points / stack));
                if (f._empowerFarmPoints == wantPoints && f._empowerExtraCoins == wantCoins)
                    continue;
                RogueLog.Info($"[bless] farmland building stack={stack.ToString("0.0", CultureInfo.InvariantCulture)} points {f._empowerFarmPoints}->{wantPoints} coins {f._empowerExtraCoins}->{wantCoins}");
                f._empowerFarmPoints = wantPoints;
                f._empowerExtraCoins = wantCoins;
            }
        }

        public static void ApplyFarmhouses(RogueStats s, List<Farmhouse> houses)
        {
            if (s == null || houses == null)
                return;
            var stack = Stack(Statue.Deity.Farmer, s);
            if (stack <= 0f)
            {
                if (!_farmsTouched)
                    return;
                foreach (var h in houses)
                {
                    if (h != null && h.farmerStatueExtraFarmlands != 0)
                        h.farmerStatueExtraFarmlands = 0;
                }
                _farmsTouched = Empower.Count > 0;
                return;
            }
            _farmsTouched = true;
            foreach (var h in houses)
            {
                if (h != null && h.farmerStatueExtraFarmlands > _farmerPlots && stack < 1.25f)
                    _farmerPlots = h.farmerStatueExtraFarmlands;
            }
            var want = Mathf.Max(1, Mathf.RoundToInt(_farmerPlots * stack));
            foreach (var h in houses)
            {
                if (h == null || h.farmerStatueExtraFarmlands == want)
                    continue;
                RogueLog.Info($"[bless] farmhouse {h.name} extra plots {h.farmerStatueExtraFarmlands} -> {want} (vanilla {_farmerPlots}, stack {stack.ToString("0.0", CultureInfo.InvariantCulture)})");
                h.farmerStatueExtraFarmlands = want;
            }
        }
    }
}
