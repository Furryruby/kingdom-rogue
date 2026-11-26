using System;
using HarmonyLib;
using KingdomRogue.Core;
using KingdomRogue.Data;
using KingdomRogue.Run;
using UnityEngine;

namespace KingdomRogue.Systems
{
    /// <summary>Scales every hit at <c>Damageable.ReceiveDamage</c>: kingdom damage up, damage to the kingdom down.</summary>
    internal static class DamageHooks
    {
        private const DamageSource EnemySources =
            DamageSource.Troll | DamageSource.Ogre | DamageSource.Stealer | DamageSource.Crusher |
            DamageSource.GreedProjectile | DamageSource.BoulderEnemy | DamageSource.SerpentAttack;

        private const DamageSource SiegeSources = DamageSource.Bolt | DamageSource.Pike | DamageSource.BoulderFriendly;

        // The 3-argument overload may forward to the 4-argument one; only the outermost call is scaled.
        private static int _depth;
        private static IntPtr _lastKill;
        private static int _lastKillFrame = -1;

        /// <summary>Guards against a stuck depth counter if the original method ever throws.</summary>
        public static void EndFrame() => _depth = 0;

        public static void Patch(Harmony harmony)
        {
            var prefix = new HarmonyMethod(typeof(DamageHooks), nameof(Prefix));
            var postfix = new HarmonyMethod(typeof(DamageHooks), nameof(Postfix));
            var patched = 0;
            foreach (var sig in new[]
                     {
                         new[] { typeof(int), typeof(GameObject), typeof(DamageSource) },
                         new[] { typeof(int), typeof(GameObject), typeof(DamageSource), typeof(Vector2) },
                     })
            {
                var m = AccessTools.Method(typeof(Damageable), nameof(Damageable.ReceiveDamage), sig);
                if (m == null)
                    continue;
                harmony.Patch(m, prefix: prefix, postfix: postfix);
                patched++;
            }
            if (patched == 0)
                RogueLog.Warn("Damageable.ReceiveDamage not found — combat upgrades disabled");
        }

        private static bool Prefix(Damageable __instance, ref int __0, GameObject __1, DamageSource __2, out bool __state)
        {
            __state = false;
            _depth++;
            var testMult = Plugin.TestArcherDamageMult.Value;
            var active = RunManager.HasRun || !Mathf.Approximately(testMult, 1f);
            if (_depth > 1 || !active || __instance == null || __0 <= 0)
            {
                if (_depth > 1 && RunManager.HasRun && __instance != null && __0 > 0 && IsKingdomTarget(__instance.gameObject))
                    __state = !__instance.isDead;
                return true;
            }

            try
            {
                var victim = __instance.gameObject;
                if (IsKingdomTarget(victim))
                {
                    __state = !__instance.isDead;
                    var before = __0;
                    var arrow = (__2 & DamageSource.Arrow) != 0;
                    var mult = 1f;
                    if (RunManager.HasRun)
                    {
                        mult = OutgoingMultiplier(__1, __2, victim) * DifficultyManager.TerrainBonus;
                        if (arrow && HuntEffects.IsWildlife(victim))
                            mult *= RunManager.Stats.WildlifeDamageMult;
                        // 难度管理器: enemies have no editable health, so "more health" = the damage they take is divided (portals use DifficultyData instead).
                        if (victim.GetComponent<Enemy>() != null && !IsPortal(victim) && !HuntEffects.IsWildlife(victim))
                        {
                            var hp = DifficultyManager.EnemyHealthMult;
                            if (hp > 0.01f && !Mathf.Approximately(hp, 1f))
                                mult /= hp;
                        }
                        __0 = Scale(__0, mult);
                        var s = RunManager.Stats;
                        // Fire arrows are rolled once per shot in SynergyEffects and turned into vanilla fire arrows at launch (burning via
                        // Arrow.TryDamage). Only when that is unavailable is the roll made here at hit time: +1 fire damage and ignite.
                        if (arrow && s.FireArrowChance > 0f && SynergyEffects.UseHitFallback(__1) && UnityEngine.Random.value < Mathf.Clamp01(s.FireArrowChance))
                        {
                            __0 += Scale(1, s.FireDamageMult);
                            SynergyEffects.IgniteTarget(victim, __1);
                        }
                        // 烈焰弹 (siege bond II): a catapult hit ignites the enemies around the impact.
                        if (s.FlameShot && (__2 & DamageSource.BoulderFriendly) != 0 && MapUnits.Has(UnitKind.Catapult))
                            SynergyEffects.CatapultFlame(victim, __1);
                    }
                    if (arrow)
                        __0 = Scale(__0, testMult);
                    if (Plugin.LogDamage.Value)
                        RogueLog.Info($"[dmg] {victim.name} hp={__instance.hitPoints}/{__instance.initialHitPoints} src={__2} {before}->{__0} x{mult:0.##} kingDist={_lastKingDist:0.#}");
                    return __0 > 0;
                }

                if (!RunManager.HasRun || !IsHostile(__1, __2))
                    return true;

                if (victim.GetComponent<Player>() != null)
                    return !BlockPlayerHit(victim);

                var wall = victim.GetComponent<Wall>();
                if (wall == null)
                {
                    var x = victim.transform.position.x;
                    if (KingdomEffects.IsProtected(x))
                        return false;
                    if (RunManager.Stats.LoneKing && KingdomEffects.TryLoneKing(x))
                        return false;
                    __state = !__instance.isDead;
                }

                var raw = __0;
                __0 = Scale(__0, IncomingMultiplier(victim, wall) * DifficultyManager.EnemyDamageMult);
                if (wall != null)
                {
                    if (Plugin.LogDamage.Value)
                        RogueLog.Info($"[dmg] wall {wall.name} L{wall.level} hp={__instance.hitPoints} hit {raw}->{__0}");
                    var s = RunManager.Stats;
                    if (s.WallThorns)
                        Thorns(__1, victim);
                    if (s.WallUndying && __0 > 0 && KingdomEffects.TryUndying(wall, __instance, __0))
                        return false;
                }
                else
                {
                    var knight = victim.GetComponent<Knight>();
                    if (knight != null)
                    {
                        var s = RunManager.Stats;
                        // 反伤: any melee hit that was not cancelled by protection reflects, even if the hit itself rounds down to 0.
                        if (s.KnightThorns > 0 && IsMeleeHit(__2))
                            KnightThornsHit(__1, victim);
                        if (s.KnightUndying && __0 > 0 && KingdomEffects.TryUndyingKnight(__instance, __0))
                            return false;
                    }
                    else if (RunManager.Stats.SquadShare && RunManager.Stats.KnightThorns > 0 && IsMeleeHit(__2) && EliteUnits.IsSquadSpecial(victim))
                    {
                        // 百战之师: the squad specials share half of the knight's thorns.
                        KnightThornsHit(__1, victim, half: true);
                    }
                }
                return __0 > 0;
            }
            catch (Exception ex)
            {
                RogueLog.Debug("DamageHooks.Prefix: " + ex.Message);
                return true;
            }
        }

        private static void Postfix(Damageable __instance, GameObject __1, DamageSource __2, bool __state)
        {
            _depth = Math.Max(0, _depth - 1);
            if (!__state || __instance == null)
                return;
            try
            {
                var go = __instance.gameObject;
                var kingdomTarget = IsKingdomTarget(go);
                if (Plugin.LogDamage.Value && kingdomTarget)
                    RogueLog.Info($"[dmg] {go.name} after hit hp={__instance.hitPoints} dead={__instance.isDead}");
                if (!__instance.isDead || !RunManager.HasRun)
                    return;
                var ptr = __instance.Pointer;
                if (ptr == _lastKill && Time.frameCount == _lastKillFrame)
                    return;
                _lastKill = ptr;
                _lastKillFrame = Time.frameCount;
                var run = RunManager.Run;
                var s = RunManager.Stats;

                if (!kingdomTarget)
                {
                    if (s.MartyrKnights && go.GetComponent<Knight>() != null)
                        KingdomEffects.AddZone(go.transform.position.x, 8f, 10f, "殉道者");
                    return;
                }

                if (run != null)
                    run.Kills++;
                if (IsPortal(go))
                {
                    // J7: only the end-of-map cliff portal / cave pays a draft; ordinary portals do not.
                    DraftTriggers.OnPortalKilled(go);
                    return;
                }

                var wildlife = HuntEffects.IsWildlife(go);
                var chance = 0f;
                if ((__2 & DamageSource.Arrow) != 0)
                    chance += s.ArrowKillCoinChance;
                if (_thornsKnight)
                    chance += s.KnightKillCoinChance;
                if (!wildlife && RunManager.IsNight)
                    chance += s.NightKillCoinChance;
                if (Plugin.LogDamage.Value)
                    RogueLog.Info($"[dmg] kill {go.name} src={__2} night={RunManager.IsNight} coinChance={chance:P0}");
                if (chance > 0f && UnityEngine.Random.value < chance)
                {
                    GameAccess.DropCoin(__instance.transform.position);
                    if (Plugin.LogDamage.Value)
                        RogueLog.Info($"[dmg] kill coin from {__instance.name} (chance {chance:P0})");
                }
                if (run != null && wildlife)
                {
                    HuntEffects.OnWildlifeKilled(__instance, run, s);
                    if ((__2 & DamageSource.Arrow) != 0)
                        HuntEffects.OnArcherHunt(ResolveAttacker(__1), s);
                }
            }
            catch (Exception ex)
            {
                RogueLog.Warn("DamageHooks.Postfix: " + ex);
            }
        }

        /// <summary>Things the kingdom attacks: greed enemies, portals and huntable wildlife.</summary>
        private static bool IsKingdomTarget(GameObject victim) =>
            victim.GetComponent<Enemy>() != null || IsPortal(victim) || HuntEffects.IsWildlife(victim);

        private static bool IsPortal(GameObject go) => go.GetComponent<Portal>() != null || go.GetComponent<BombablePortal>() != null;

        private static bool IsHostile(GameObject damager, DamageSource source)
        {
            if ((source & EnemySources) != 0)
                return true;
            return damager != null && damager.GetComponent<Enemy>() != null;
        }

        private static GameObject ResolveAttacker(GameObject damager)
        {
            if (damager == null)
                return null;
            var arrow = damager.GetComponent<Arrow>();
            if (arrow != null && arrow.archer != null)
                return arrow.archer;
            return damager;
        }

        /// <summary>Crown ward, then 天命之子. Returns true when the hit on the monarch is cancelled.</summary>
        private static bool BlockPlayerHit(GameObject player)
        {
            var s = RunManager.Stats;
            var run = RunManager.Run;
            var x = player.transform.position.x;
            if (RunManager.WardCharges > 0)
            {
                RunManager.WardCharges--;
                RunManager.Push($"王冠护符挡下了攻击！（剩余 {RunManager.WardCharges}）", new Color(0.8f, 0.7f, 1f));
                if (s.CrownSacrifice)
                    CrownBlast(x, player);
                return true;
            }
            var land = GameAccess.CurrentLand;
            if (s.DestinyChild && run != null && run.DestinyUsedLand != land)
            {
                run.DestinyUsedLand = land;
                RunManager.MarkDirty();
                KingdomEffects.AddZone(x, 8f, 5f, "天命之子");
                return true;
            }
            return KingdomEffects.IsProtected(x);
        }

        private static void CrownBlast(float x, GameObject source)
        {
            var hit = 0;
            foreach (var e in GameAccess.FindAll<Enemy>())
            {
                if (e == null || Mathf.Abs(e.transform.position.x - x) > 15f)
                    continue;
                var d = e.GetComponent<Damageable>();
                if (d == null || d.isDead)
                    continue;
                d.ReceiveDamage(3, source, DamageSource.Fire);
                hit++;
            }
            RunManager.Push($"王冠献祭：{hit} 个敌人受到冲击", RunManager.SchoolColor(Data.School.Blood));
            RogueLog.Info($"Crown sacrifice hit {hit} enemies");
        }

        private static bool IsMeleeHit(DamageSource source) =>
            (source & (DamageSource.GreedProjectile | DamageSource.BoulderEnemy)) == 0;

        // True only while a knight-thorns hit is being delivered, so its kill is credited to the thorns coin chance.
        private static bool _thornsKnight;

        /// <summary>Reflected damage = thorns points x thorns multiplier, rounded, at least 1.</summary>
        public static int KnightThornsDamage(Data.RogueStats s) =>
            s.KnightThorns <= 0 ? 0 : Math.Max(1, (int)Math.Round(s.KnightThorns * s.KnightThornsMult, MidpointRounding.AwayFromZero));

        private static void KnightThornsHit(GameObject damager, GameObject knight, bool half = false)
        {
            var d = damager != null ? damager.GetComponent<Damageable>() : null;
            if (d == null || d.isDead)
                return;
            var dmg = KnightThornsDamage(RunManager.Stats);
            if (half && dmg > 0)
                dmg = Math.Max(1, (int)Math.Round(dmg / 2.0, MidpointRounding.AwayFromZero));
            if (dmg <= 0)
                return;
            _thornsKnight = true;
            try { d.ReceiveDamage(dmg, knight, DamageSource.Trap); }
            finally { _thornsKnight = false; }
            if (Plugin.LogDamage.Value)
                RogueLog.Info($"[dmg] knight thorns {dmg} -> {damager.name} hp={d.hitPoints} dead={d.isDead}");
        }

        private static readonly System.Collections.Generic.List<float> KnightXs = new();
        private static float _knightScanAt = -1f;

        /// <summary>True when a living knight stands within <paramref name="range"/> of <paramref name="x"/> (positions cached for 0.5s).</summary>
        private static bool KnightNear(float x, float range)
        {
            var now = Time.realtimeSinceStartup;
            if (now >= _knightScanAt)
            {
                _knightScanAt = now + 0.5f;
                KnightXs.Clear();
                foreach (var k in GameAccess.FindAll<Knight>())
                {
                    var dmg = k != null ? k._damageable : null;
                    if (k != null && (dmg == null || !dmg.isDead))
                        KnightXs.Add(k.transform.position.x);
                }
            }
            foreach (var kx in KnightXs)
                if (Mathf.Abs(kx - x) <= range)
                    return true;
            return false;
        }

        private static void Thorns(GameObject damager, GameObject wall)
        {
            var d = damager != null ? damager.GetComponent<Damageable>() : null;
            if (d == null || d.isDead)
                return;
            d.ReceiveDamage(1, wall, DamageSource.Trap);
            if (Plugin.LogDamage.Value)
                RogueLog.Info($"[dmg] thorns 1 -> {damager.name} hp={d.hitPoints}");
        }

        private static float _lastKingDist = -1f;

        /// <summary>登陆战: the night after landing on a new island.</summary>
        private static bool LandingBattleNow => RunManager.Stats.LandingBattle && RunManager.IsNight && RunManager.Run is { LandingBattleTonight: true };

        private static float OutgoingMultiplier(GameObject damager, DamageSource source, GameObject victim)
        {
            var s = RunManager.Stats;
            var run = RunManager.Run;
            var mult = s.GlobalOutgoingMult * s.ContractOutgoingMult;
            if (s.BloodPact && run != null)
                mult *= 1f + 0.08f * run.RedMoonsSurvived;
            if (RunManager.IsNight)
            {
                mult *= s.NightOutgoingMult;
                if (RunManager.IsRedMoon)
                    mult *= s.RedMoonDamageMult;
                if (LandingBattleNow)
                    mult *= 1.3f;
            }
            else
            {
                mult *= s.DayOutgoingMult;
            }

            var attacker = ResolveAttacker(damager);
            var elite = EliteUnits.KindOf(attacker);
            var origin = attacker != null ? attacker : damager;
            var player = GameAccess.MainPlayer();
            _lastKingDist = origin != null && player != null ? Mathf.Abs(origin.transform.position.x - player.transform.position.x) : -1f;
            var nearKing = _lastKingDist >= 0f && _lastKingDist <= 8f;

            // Map-bound unit cards: no DamageSource exists for these units, so look at who is attacking (stars/arrows resolve to their shooter).
            if (origin != null)
            {
                if (s.NinjaDamageMult != 1f && origin.GetComponentInParent<Ninja>() != null)
                    mult *= s.NinjaDamageMult;
                if (s.BerserkerDamageMult != 1f && origin.GetComponentInParent<Berserker>() != null)
                    mult *= s.BerserkerDamageMult;
            }

            // 熟练工兵 / 烈焰弹 (siege bond): the engineering units that exist on this map hit harder.
            if (s.EngineerBonus > 0f)
            {
                var eng = 1f + s.EngineerBonus;
                if ((source & DamageSource.BoulderFriendly) != 0 && MapUnits.Has(UnitKind.Catapult))
                    mult *= eng;
                if ((source & DamageSource.Bolt) != 0 && MapUnits.Has(UnitKind.Ballista))
                    mult *= eng;
                if ((source & DamageSource.Pike) != 0 && MapUnits.Has(UnitKind.Pikeman))
                    mult *= eng;
                if (origin != null && (origin.GetComponentInParent<Ninja>() != null || origin.GetComponentInParent<Berserker>() != null
                                       || origin.GetComponentInParent<HelsGhost>() != null))
                    mult *= eng;
            }

            if ((source & DamageSource.Arrow) != 0)
            {
                mult *= s.ArrowDamageMult;
                if (elite == EliteKind.Marksman)
                    mult *= s.MarksmanDamageMult;
                if (run != null && run.SacrificeActive)
                    mult *= 1.6f;
                var squadArcher = s.KnightArcherDamageMult > 1f || s.SquadArcherPortalMult > 1f;
                var archer = squadArcher && attacker != null ? attacker.GetComponent<Archer>() : null;
                if (archer != null && archer.HasKnight())
                {
                    mult *= s.KnightArcherDamageMult;
                    // 攻城盾卫: archers following a knight hit portals harder.
                    if (s.SquadArcherPortalMult > 1f && victim != null && IsPortal(victim))
                        mult *= s.SquadArcherPortalMult;
                }
                var crit = s.CritChance + (s.PerfectAim && s.BlessArcher ? 0.15f : 0f);
                if (crit > 0f && UnityEngine.Random.value < crit)
                    mult *= s.CritMult;
            }
            if ((source & DamageSource.Knight) != 0)
            {
                mult *= s.KnightDamageMult;
            }
            if ((source & (DamageSource.Bolt | DamageSource.Pike)) != 0)
                mult *= s.SiegeDamageMult * (1f + s.PikePerThreeFarmers * (StatApplier.FarmerCount / 3));
            if ((source & DamageSource.BoulderFriendly) != 0)
                mult *= s.CatapultDamageMult;
            if ((source & SiegeSources) != 0 && nearKing)
                mult *= s.RoyalArtilleryMult;
            if ((source & DamageSource.Fire) != 0)
                mult *= s.FireDamageMult;
            if (s.LastStand && nearKing && GameAccess.Coins(player) == 0)
                mult *= 1.5f;

            if (origin != null && StructureManager.InBannerAura(origin.transform.position.x))
                mult *= elite == EliteKind.Paladin && s.BannerDoubleOnPaladin ? 1.8f : 1.4f;
            return mult;
        }

        private static float IncomingMultiplier(GameObject victim, Wall wall)
        {
            var s = RunManager.Stats;
            var run = RunManager.Run;
            var common = s.ContractIncomingMult;
            if (RunManager.IsNight)
            {
                common *= s.NightIncomingMult;
                if (run != null && run.GreedNightsLeft > 0)
                    common *= 1.3f;
            }

            if (wall != null)
            {
                var farmBonus = Mathf.Min(0.3f, s.WallDamagePerFarmland * StatApplier.FarmlandCount);
                var night = RunManager.IsNight ? s.WallDamageTakenNightMult : 1f;
                var shield = s.KnightShieldWallPct > 0f && KnightNear(wall.transform.position.x, 5f) ? 1f - s.KnightShieldWallPct : 1f;
                return common * s.WallDamageTakenMult * (1f - farmBonus) * night * shield;
            }

            // 'common' (contract/night/greed increases) is applied exactly once, in the return below — never fold it into 'mult'.
            var mult = s.UnitDamageTakenMult;
            if (LandingBattleNow)
                mult *= 0.7f;
            if (victim.GetComponent<Farmer>() != null || victim.GetComponent<Worker>() != null || victim.GetComponent<Peasant>() != null)
                mult *= s.CivilianDamageTakenMult;
            var knight = victim.GetComponent<Knight>();
            if (knight != null)
                mult *= s.KnightTakenMult;
            else if (s.SquadShare && EliteUnits.IsSquadSpecial(victim))
                mult *= 1f - (1f - s.KnightTakenMult) * 0.5f; // 百战之师: half of the knight's damage reduction
            if (s.NinjaTakenMult != 1f && victim.GetComponentInParent<Ninja>() != null)
                mult *= s.NinjaTakenMult;

            var elite = EliteUnits.KindOf(victim);
            if (elite == EliteKind.Paladin)
                mult *= s.PaladinDamageTakenMult;
            if (StructureManager.InBannerAura(victim.transform.position.x))
                mult *= elite == EliteKind.Paladin && s.BannerDoubleOnPaladin ? 0.56f : 0.75f;
            if (knight != null)
            {
                // 攻城盾卫: knights charging a portal (the expedition squad) take less damage.
                if (s.SquadKnightTakenMult < 1f && IsCharging(knight))
                    mult *= s.SquadKnightTakenMult;
                // All reductions multiply, but never below x0.2 (contract/night increases apply on top).
                mult = Mathf.Max(0.2f, mult);
            }
            return common * mult;
        }

        private static bool IsCharging(Knight k)
        {
            try { return k.isCharging; }
            catch { return false; }
        }

        /// <summary>Multiplies integer damage, rounding the fractional part stochastically.</summary>
        private static int Scale(int damage, float mult)
        {
            if (Mathf.Approximately(mult, 1f))
                return damage;
            var scaled = damage * mult;
            var whole = Mathf.FloorToInt(scaled);
            if (UnityEngine.Random.value < scaled - whole)
                whole++;
            return Mathf.Max(0, whole);
        }
    }
}
