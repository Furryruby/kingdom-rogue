using System;
using HarmonyLib;
using KingdomRogue.Core;
using KingdomRogue.Data;
using KingdomRogue.Run;
using UnityEngine;

namespace KingdomRogue.Systems
{
    /// <summary>Rolls every hit at <c>Damageable.ReceiveDamage</c> (K6): double-damage / halve chances for the kingdom's hits, block / double chances for hits on the kingdom.</summary>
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
                    var roll = "";
                    if (RunManager.HasRun)
                    {
                        var s = RunManager.Stats;
                        var mods = OutgoingMods(__1, __2, victim);
                        mods.Add(DifficultyManager.TerrainBonus);
                        if (arrow && HuntEffects.IsWildlife(victim))
                        {
                            mods.Add(s.WildlifeDamageMult);
                            mods.Mult *= s.WildlifeDamageX;
                            // 围猎：人在城墙外打野生动物时，再 +20% 双倍概率。没有城墙不算。
                            if (s.HuntDrive)
                            {
                                var atk = ResolveAttacker(__1);
                                if (atk != null && KingdomEffects.OutsideWalls(atk.transform.position.x))
                                    mods.Bonus += 0.2f;
                            }
                        }
                        __0 = ResolveOutgoing(__0, mods, out roll, out var multiple);
                        BondEffects.OnOutgoingHit(ResolveAttacker(__1), multiple);
                        // 难度管理器: enemies have no editable health, so "more health" = the damage they take is divided (portals use DifficultyData instead).
                        if (victim.GetComponent<Enemy>() != null && !IsPortal(victim) && !HuntEffects.IsWildlife(victim))
                        {
                            var hp = DifficultyManager.EnemyHealthMult;
                            if (hp > 0.01f && !Mathf.Approximately(hp, 1f))
                            {
                                __0 = Scale(__0, 1f / hp);
                                roll += $" hpDiv={hp:0.##}";
                            }
                        }
                        // Fire arrows are rolled once per shot in SynergyEffects and turned into vanilla fire arrows at launch (burning via
                        // Arrow.TryDamage). Only when that is unavailable is the roll made here at hit time: +1 fire damage and ignite.
                        if (arrow && s.FireArrowChance > 0f && SynergyEffects.UseHitFallback(__1) && UnityEngine.Random.value < Mathf.Clamp01(s.FireArrowChance))
                        {
                            __0 += RoundMult(1, s.FireDamageMult);
                            SynergyEffects.IgniteTarget(victim, __1);
                        }
                        // 烈焰弹 (siege bond II): a catapult hit ignites the enemies around the impact.
                        if (s.FlameShot && (__2 & DamageSource.BoulderFriendly) != 0 && MapUnits.Has(UnitKind.Catapult))
                            SynergyEffects.CatapultFlame(victim, __1);
                    }
                    if (arrow)
                        __0 = Scale(__0, testMult);
                    if (Plugin.LogDamage.Value)
                        RogueLog.Info($"[dmg] {victim.name} hp={__instance.hitPoints}/{__instance.initialHitPoints} src={__2} {before}->{__0} {roll} kingDist={_lastKingDist:0.#}");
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
                if (ResolveIncoming(ref __0, IncomingMods(victim, wall), out var hitRoll))
                    __0 = 0;
                else if (__0 > 0 && BondEffects.BloodNight)
                {
                    var bs = RunManager.Stats;
                    if (wall != null && bs.BloodRampart)
                        __0 = Math.Max(1, Mathf.RoundToInt(__0 * 0.75f));
                    else if (wall == null && bs.BloodMail)
                        __0 = Math.Max(1, Mathf.RoundToInt(__0 / 1.4f));
                }
                if (Plugin.LogDamage.Value)
                    RogueLog.Info(wall != null
                        ? $"[dmg] wall {wall.name} L{wall.level} hp={__instance.hitPoints} hit {raw}->{__0} {hitRoll}"
                        : $"[dmg] unit {victim.name} hp={__instance.hitPoints} hit {raw}->{__0} src={__2} {hitRoll}");
                if (wall != null)
                {
                    var s = RunManager.Stats;
                    if (s.WallThorns)
                        Thorns(__1, victim);
                    if (s.DailyRevive && __0 > 0 && KingdomEffects.TryUndying(wall, __instance, __0))
                        return false;
                }
                else
                {
                    var knight = victim.GetComponent<Knight>();
                    if (knight != null)
                    {
                        var s = RunManager.Stats;
                        // 反伤: any melee hit that was not cancelled by protection reflects, even a blocked one.
                        if (s.KnightThorns > 0 && IsMeleeHit(__2))
                            KnightThornsHit(__1, victim);
                        if (s.DailyRevive && __0 > 0 && KingdomEffects.TryUndyingKnight(__instance, __0))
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
                if (Plugin.LogDamage.Value && kingdomTarget && _depth == 0)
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

                if (kingdomTarget)
                    Promotions.OnDied(go);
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
                    var pos = __instance.transform.position;
                    var inside = KingdomEffects.InsideWalls(pos.x);
                    if (inside)
                    {
                        GameAccess.DropCoin(pos);
                        RogueLog.Info($"[dmg] kill coin from {__instance.name} to=entity (chance {chance:P0})");
                    }
                    else
                    {
                        Player nearest = null;
                        try { nearest = GameAccess.Kingdom?.GetNearestPlayer(pos.x); } catch { }
                        nearest ??= GameAccess.MainPlayer();
                        GameAccess.GiveCoins(nearest, 1);
                        RogueLog.Info($"[dmg] kill coin from {__instance.name} to=purse player={GameAccess.PlayerIndex(nearest)} (chance {chance:P0})");
                    }
                }
                if (!wildlife)
                    BondEffects.OnEnemyKilled(go);
                if (run != null && wildlife)
                {
                    HuntEffects.OnWildlifeKilled(__instance, run, s);
                    BondEffects.OnWildlifeKilled(go, run);
                    if ((__2 & DamageSource.Arrow) != 0)
                        HuntEffects.OnArcherHunt(ResolveAttacker(__1), s);
                    Promotions.OnHuntKill(ResolveAttacker(__1));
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
            if (Promotions.IsPromoted(knight))
                dmg += 1;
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
        private static bool _lastStandHit;
        public static float LastBonus { get; private set; }
        public static bool HasLastBonus { get; private set; }

        /// <summary>F6 line. Uses the last resolved outgoing bonus so it matches the combat log; before any hit, the standing global bonus.</summary>
        public static string ExpectationText()
        {
            var s = RunManager.Stats;
            var bonus = HasLastBonus ? LastBonus : Math.Max(0f, (s?.GlobalOutgoingMult ?? 1f) - 1f);
            var note = HasLastBonus ? "" : "　<color=#9E9E9E>尚未打出伤害，这是常驻加成；打出后改为最近一次</color>";
            return $"<b>加成合计</b> +{bonus * 100f:0}%　<b>总伤害倍率期望</b> ×{1f + bonus:0.##}（暴击另计）{note}";
        }

        /// <summary>登陆战: the night after landing on a new island.</summary>
        private static bool LandingBattleNow => RunManager.Stats.LandingBattle && RunManager.IsNight && RunManager.Run is { LandingBattleTonight: true };

        /// <summary>
        /// K6: percentages become chances. <see cref="Bonus"/> = Σ +X% (X% chance of double damage; every full 100% is a sure extra multiple),
        /// <see cref="Mult"/> = product of the ×N cards (applied first, rounded half away from zero, at least 1),
        /// <see cref="Reduce"/> = Σ −X% (outgoing: chance to halve; incoming: chance to block the hit, capped at <see cref="MaxBlock"/>).
        /// </summary>
        private struct HitMods
        {
            public float Bonus;
            public float Mult;
            public float Reduce;
            public bool Crit;

            /// <summary>Adds a "1 ± X" stat: the part above 1 is a bonus, the part below 1 a reduction.</summary>
            public void Add(float signedMult)
            {
                var d = signedMult - 1f;
                if (d > 0f)
                    Bonus += d;
                else
                    Reduce -= d;
            }
        }

        public const float MaxBlock = 0.75f;

        private static HitMods OutgoingMods(GameObject damager, DamageSource source, GameObject victim)
        {
            _lastStandHit = false;
            var s = RunManager.Stats;
            var run = RunManager.Run;
            var m = new HitMods { Mult = 1f };
            m.Add(s.GlobalOutgoingMult);
            if (s.BloodPact && run != null)
                m.Bonus += Mathf.Min(0.3f, 0.1f * run.RedMoonsSurvived);
            if (RunManager.IsNight)
            {
                m.Add(s.NightOutgoingMult);
                if (RunManager.IsRedMoon)
                    m.Add(s.RedMoonDamageMult);
                if (LandingBattleNow)
                    m.Bonus += 0.3f;
            }
            else
            {
                m.Add(s.DayOutgoingMult);
            }

            var attacker = ResolveAttacker(damager);
            var elite = EliteUnits.KindOf(attacker);
            var origin = attacker != null ? attacker : damager;
            _lastKingDist = -1f;
            var nearKing = false;
            var allBroke = true;
            var anyPlayer = false;
            if (origin != null)
            {
                foreach (var p in GameAccess.ActivePlayers())
                {
                    if (p == null)
                        continue;
                    anyPlayer = true;
                    if (GameAccess.Coins(p) > 0)
                        allBroke = false;
                    var dist = Mathf.Abs(origin.transform.position.x - p.transform.position.x);
                    if (_lastKingDist < 0f || dist < _lastKingDist)
                        _lastKingDist = dist;
                    if (dist <= 8f)
                        nearKing = true;
                }
            }
            if (!anyPlayer)
                allBroke = false;

            // Map-bound unit cards: no DamageSource exists for these units, so look at who is attacking (stars/arrows resolve to their shooter).
            if (origin != null)
            {
                if (s.NinjaDamageMult != 1f && origin.GetComponentInParent<Ninja>() != null)
                    m.Add(s.NinjaDamageMult);
                if (s.BerserkerDamageMult != 1f && origin.GetComponentInParent<Berserker>() != null)
                    m.Add(s.BerserkerDamageMult);
            }

            // 熟练工兵 / 烈焰弹 (siege bond): the engineering units that exist on this map hit harder.
            if (s.EngineerBonus > 0f)
            {
                var eng = ((source & DamageSource.BoulderFriendly) != 0 && MapUnits.Has(UnitKind.Catapult))
                          || ((source & DamageSource.Bolt) != 0 && MapUnits.Has(UnitKind.Ballista))
                          || ((source & DamageSource.Pike) != 0 && MapUnits.Has(UnitKind.Pikeman))
                          || (origin != null && (origin.GetComponentInParent<Ninja>() != null || origin.GetComponentInParent<Berserker>() != null
                                                 || origin.GetComponentInParent<HelsGhost>() != null));
                if (eng)
                    m.Bonus += s.EngineerBonus;
            }

            if ((source & DamageSource.Arrow) != 0)
            {
                m.Add(s.ArrowDamageMult);
                if (elite == EliteKind.Marksman)
                    m.Mult *= s.MarksmanDamageMult;
                if (run != null && run.SacrificeActive)
                    m.Bonus += 0.25f;
                var squadArcher = s.KnightArcherDamageMult > 1f || s.SquadArcherPortalMult > 1f;
                var archer = squadArcher && attacker != null ? attacker.GetComponent<Archer>() : null;
                if (archer != null && archer.HasKnight())
                {
                    m.Add(s.KnightArcherDamageMult);
                    // 攻城盾卫: archers following a knight hit portals harder.
                    if (s.SquadArcherPortalMult > 1f && victim != null && IsPortal(victim))
                        m.Add(s.SquadArcherPortalMult);
                }
                var crit = s.CritChance;
                if (crit > 0f && UnityEngine.Random.value < crit)
                {
                    m.Mult *= s.CritMult;
                    m.Crit = true;
                }
            }
            if ((source & DamageSource.Knight) != 0)
                m.Add(s.KnightDamageMult);
            if ((source & DamageSource.Bolt) != 0)
            {
                m.Add(s.SiegeDamageMult);
                m.Mult *= s.EngineerDamageX;
            }
            if ((source & DamageSource.Pike) != 0)
            {
                m.Add(s.PikeDamageMult);
                m.Bonus += Mathf.Min(0.5f, s.PikePerThreeFarmers * (StatApplier.FarmerCount / 3));
                m.Mult *= s.PikeArsenalX;
            }
            if ((source & DamageSource.BoulderFriendly) != 0)
            {
                m.Add(s.CatapultDamageMult);
                m.Mult *= s.EngineerDamageX;
            }
            if ((source & SiegeSources) != 0 && nearKing)
                m.Mult *= s.RoyalArtilleryMult;
            if ((source & DamageSource.Fire) != 0)
                m.Mult *= s.FireDamageMult;
            if (s.LastStand && nearKing && allBroke)
            {
                m.Bonus += 0.5f;
                _lastStandHit = true;
            }

            // 战旗：人在任意一面旗的范围内只加一次，多面旗不叠加。圣骑士把这一次加成翻倍。
            if (origin != null && StructureManager.InBannerAura(origin.transform.position.x))
                m.Bonus += elite == EliteKind.Paladin && s.BannerDoubleOnPaladin ? 0.8f : 0.4f;
            m.Bonus += BondEffects.CritBonus(origin);
            if (s.IronKingdomMult > 1f)
                m.Mult *= s.IronKingdomMult;
            return m;
        }

        private static HitMods IncomingMods(GameObject victim, Wall wall)
        {
            var s = RunManager.Stats;
            var m = new HitMods { Mult = 1f };
            m.Add(DifficultyManager.EnemyDamageMult);
            if (RunManager.IsNight)
                m.Add(s.NightIncomingMult);

            if (wall != null)
            {
                m.Add(s.WallDamageTakenMult);
                m.Bonus += s.WallCorrosion;
                m.Reduce += Mathf.Min(0.3f, s.WallDamagePerFarmland * StatApplier.FarmlandCount);
                if (RunManager.IsNight)
                    m.Add(s.WallDamageTakenNightMult);
                if (s.KnightShieldWallPct > 0f && KnightNear(wall.transform.position.x, 5f))
                    m.Reduce += s.KnightShieldWallPct;
                return m;
            }

            m.Add(s.UnitDamageTakenMult);
            if (LandingBattleNow)
                m.Reduce += 0.3f;
            if (victim.GetComponent<Farmer>() != null || victim.GetComponent<Worker>() != null || victim.GetComponent<Peasant>() != null)
                m.Add(s.CivilianDamageTakenMult);
            var knight = victim.GetComponent<Knight>();
            if (knight != null)
                m.Add(s.KnightTakenMult);
            else if (s.SquadShare && EliteUnits.IsSquadSpecial(victim))
                m.Reduce += Mathf.Max(0f, 1f - s.KnightTakenMult) * 0.5f; // 百战之师: half of the knight's block chance
            if (s.NinjaTakenMult != 1f && victim.GetComponentInParent<Ninja>() != null)
                m.Add(s.NinjaTakenMult);

            var elite = EliteUnits.KindOf(victim);
            if (elite == EliteKind.Paladin)
                m.Add(s.PaladinDamageTakenMult);
            if (StructureManager.InBannerAura(victim.transform.position.x))
                m.Reduce += elite == EliteKind.Paladin && s.BannerDoubleOnPaladin ? 0.5f : 0.25f;
            // 攻城盾卫: knights charging a portal (the expedition squad) take less damage.
            if (knight != null && s.SquadKnightTakenMult < 1f && IsCharging(knight))
                m.Add(s.SquadKnightTakenMult);
            return m;
        }

        /// <summary>K6 outgoing roll: ×N cards (rounded), then the bonus multiple, then the halving chance. Never below 1.</summary>
        private static int ResolveOutgoing(int damage, HitMods m, out string roll, out int multiple)
        {
            var log = Plugin.LogDamage.Value;
            var d = RoundMult(damage, m.Mult);
            var k = RollMultiple(m.Bonus, out var r1);
            multiple = k;
            d *= k;
            LastBonus = m.Bonus;
            HasLastBonus = true;
            roll = log ? $"x{m.Mult:0.##}{(m.Crit ? "(crit)" : "")} bonus={m.Bonus * 100f:0}% roll={(r1 < 0f ? "-" : r1.ToString("0.00"))}->x{k}{(_lastStandHit ? " laststand" : "")}" : "";
            if (m.Reduce > 0f)
            {
                var r2 = UnityEngine.Random.value;
                var halved = r2 < Mathf.Min(1f, m.Reduce);
                if (halved)
                    d = Math.Max(1, (d + 1) / 2);
                if (log)
                    roll += $" halve={m.Reduce * 100f:0}% roll={r2:0.00}{(halved ? "->halved" : "")}";
            }
            return d;
        }

        /// <summary>K6 incoming roll: the block chance (capped at <see cref="MaxBlock"/>) first, then the enemy's bonus multiple. True = blocked.</summary>
        private static bool ResolveIncoming(ref int damage, HitMods m, out string roll)
        {
            roll = "";
            var log = Plugin.LogDamage.Value;
            var block = Mathf.Clamp(m.Reduce, 0f, MaxBlock);
            if (block > 0f)
            {
                var r0 = UnityEngine.Random.value;
                var blocked = r0 < block;
                if (log)
                    roll = $"block={block * 100f:0}%{(m.Reduce > MaxBlock ? $"(raw {m.Reduce * 100f:0}%)" : "")} roll={r0:0.00}{(blocked ? "->BLOCKED" : "")}";
                if (blocked)
                    return true;
            }
            var k = RollMultiple(m.Bonus, out var r1);
            damage *= k;
            if (log && m.Bonus > 0f)
                roll += $" enemyBonus={m.Bonus * 100f:0}% roll={(r1 < 0f ? "-" : r1.ToString("0.00"))}->x{k}";
            return false;
        }

        /// <summary>1 + ⌊bonus⌋ sure multiples, plus one more with the chance of the remainder. <paramref name="r"/> = the roll, -1 when none was needed.</summary>
        private static int RollMultiple(float bonus, out float r)
        {
            r = -1f;
            if (bonus <= 0f)
                return 1;
            var whole = Mathf.FloorToInt(bonus + 1e-4f);
            var frac = bonus - whole;
            var k = 1 + whole;
            if (frac > 1e-4f)
            {
                r = UnityEngine.Random.value;
                if (r < frac)
                    k++;
            }
            return k;
        }

        /// <summary>Multiplicative cards (×1.5, ×2, ×3): rounded half away from zero, at least 1.</summary>
        private static int RoundMult(int damage, float mult) =>
            Mathf.Approximately(mult, 1f) ? damage : Math.Max(1, (int)Math.Round(damage * mult, MidpointRounding.AwayFromZero));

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
