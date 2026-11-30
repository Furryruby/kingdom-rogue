using System;
using System.Collections.Generic;
using System.Linq;
using HarmonyLib;
using KingdomRogue.Core;
using KingdomRogue.Data;
using KingdomRogue.Run;
using UnityEngine;

namespace KingdomRogue.Systems
{
        /// <summary>
        /// Periodically rewrites unit/building fields from cached vanilla values, so effects stack correctly,
        /// follow newly spawned units and revert when a run ends.
        /// Work is split across frames so a late-game full FindAll sweep does not hitch every ~1.5s.
        /// </summary>
        internal static class StatApplier
        {
            /// <summary>Delay between phases; 4 phases ≈ one full refresh every ~1.6s (same cadence as the old monolithic 1.5s tick).</summary>
            private const float PhaseInterval = 0.4f;
            private const int PhaseCount = 4;
            private static float _next;
            private static int _phase;

        private static readonly Dictionary<long, float[]> Base = new();
        private static readonly Dictionary<long, PriceEntry> Prices = new();
        private static readonly HashSet<long> Seen = new();

        public static int FarmlandCount { get; private set; }
        public static int FarmerCount { get; private set; }
        private static int _vanillaDeerCoins = -1;

        private sealed class PriceEntry
        {
            public bool Eligible;
            public bool Shop;
            public bool Shield;
            /// <summary>NPC shield shop (shields picked up by archers and workers): kept at its original price on Norse Lands (K29). Not the castle knight shield shop.</summary>
            public bool NpcShield;
            /// <summary>Buys a siege unit (catapult workshop, oil barrel, pike shop, ballista tower upgrade): 守城工事 applies.</summary>
            public bool Siege;
            public int Original;
            public int LastSet = int.MinValue;
        }

        public static void Patch(Harmony harmony)
        {
            var select = AccessTools.Method(typeof(Payable), nameof(Payable.Select));
            if (select != null)
                harmony.Patch(select, prefix: new HarmonyMethod(typeof(StatApplier), nameof(PayableSelect_Prefix)));
        }

        private static void PayableSelect_Prefix(Payable __instance)
        {
            try { ApplyDiscount(__instance, RunManager.Stats); }
            catch (Exception ex) { RogueLog.Debug("PayableSelect_Prefix: " + ex.Message); }
        }

        public static void ForceNextTick()
        {
            _next = 0f;
            _phase = 0;
        }

        public const float MoraleCap = 0.6f;

        /// <summary>金库士气: attack-speed bonus (0..<see cref="MoraleCap"/>) from the coins and gems in the main purse, refreshed every tick.</summary>
        public static float MoraleBonus { get; private set; }

        private static float _loggedMorale;

        /// <summary>Cooldown factor for every friendly attacker: +X% attack speed = cooldown / (1 + X); 金库士气, the bonds and the crown's 迟钝 cut are summed.</summary>
        private static float AttackSpeedFactor => 1f / Mathf.Max(0.1f, 1f + MoraleBonus + BondEffects.AttackSpeedBonus - DifficultyManager.AttackSpeedCut);

        private static string _moraleSig = "";

        private static void UpdateMorale(RogueStats s)
        {
            var players = GameAccess.ActivePlayers().Where(p => p != null).ToList();
            var coop = players.Count >= 2;
            var c0 = players.Count > 0 ? GameAccess.Coins(players[0]) : 0;
            var c1 = players.Count > 1 ? GameAccess.Coins(players[1]) : 0;
            var g0 = players.Count > 0 ? GameAccess.Gems(players[0]) : 0;
            var g1 = players.Count > 1 ? GameAccess.Gems(players[1]) : 0;
            var bonus = 0f;
            if (s.TreasuryMorale)
            {
                var raw = coop
                    ? ((c0 + c1) * 0.01f + (g0 + g1) * 0.05f) * 0.5f
                    : c0 * 0.01f + g0 * 0.05f;
                bonus = Mathf.Min(MoraleCap, raw);
            }
            MoraleBonus = bonus;
            if (coop && s.TreasuryMorale)
            {
                var sig = $"{c0}+{c1}/{g0}+{g1}/{bonus:0.###}";
                if (sig != _moraleSig)
                {
                    _moraleSig = sig;
                    RogueLog.Info($"[morale] coop coins={c0}+{c1} gems={g0}+{g1} -> +{bonus * 100f:0}%");
                }
            }
            else if (Mathf.Abs(bonus - _loggedMorale) >= 0.05f || (bonus <= 0f && _loggedMorale > 0f))
            {
                _loggedMorale = bonus;
                RogueLog.Info($"[morale] coins={c0} gems={g0} -> attack speed +{bonus * 100f:0}% (cooldown x{AttackSpeedFactor:0.###})");
            }
        }

        public static void Tick()
        {
            if (!GameAccess.IsPlaying || Time.time < _next)
                return;
            _next = Time.time + PhaseInterval;

            var s = RunManager.Stats;
            switch (_phase)
            {
                case 0:
                    Seen.Clear();
                    try { UpdateMorale(s); } catch (Exception ex) { RogueLog.Debug("UpdateMorale: " + ex.Message); }
                    try { BlessingStack.LogState(s); } catch (Exception ex) { RogueLog.Debug("BlessingStack: " + ex.Message); }
                    try { ShopStock.Tick(s.ShopStockStacks); } catch (Exception ex) { RogueLog.Debug("ShopStock: " + ex.Message); }
                    if (DifficultyManager.AttackSpeedCut > 0f)
                        DifficultyManager.NoteFirst(CrownKind.AttackSpeed, $"attack speed -{DifficultyManager.AttackSpeedCut:0.##} (morale +{MoraleBonus:0.##}) -> cooldown x{AttackSpeedFactor:0.###}");
                    try { ApplyArchers(s); } catch (Exception ex) { RogueLog.Debug("ApplyArchers: " + ex.Message); }
                    try { ApplyKnights(s); } catch (Exception ex) { RogueLog.Debug("ApplyKnights: " + ex.Message); }
                    break;
                case 1:
                    try { ApplyWalls(); } catch (Exception ex) { RogueLog.Debug("ApplyWalls: " + ex.Message); }
                    try { ApplyFighters(s); } catch (Exception ex) { RogueLog.Debug("ApplyFighters: " + ex.Message); }
                    try { ApplyCivilians(s); } catch (Exception ex) { RogueLog.Debug("ApplyCivilians: " + ex.Message); }
                    break;
                case 2:
                    try { ApplyFarmlands(s); } catch (Exception ex) { RogueLog.Debug("ApplyFarmlands: " + ex.Message); }
                    try { ApplySteeds(s); } catch (Exception ex) { RogueLog.Debug("ApplySteeds: " + ex.Message); }
                    try { ApplyWildlife(s); } catch (Exception ex) { RogueLog.Debug("ApplyWildlife: " + ex.Message); }
                    break;
                default:
                    try { ApplyMapUnits(s); } catch (Exception ex) { RogueLog.Debug("ApplyMapUnits: " + ex.Message); }
                    try { ApplyPrices(s); } catch (Exception ex) { RogueLog.Debug("ApplyPrices: " + ex.Message); }
                    Prune();
                    break;
            }
            _phase = (_phase + 1) % PhaseCount;
        }

        /// <summary>Cache key that a destroyed object's successor never inherits: native pointers get reused after a land change or upgrade, instance ids do not.</summary>
        private static long KeyOf(Il2CppSystem.Object obj)
        {
            var u = obj.TryCast<UnityEngine.Object>();
            return u != null ? u.GetInstanceID() : (long)obj.Pointer | (1L << 62);
        }

        private static float[] GetBase(Il2CppSystem.Object obj, Func<float[]> capture)
        {
            var ptr = KeyOf(obj);
            Seen.Add(ptr);
            if (!Base.TryGetValue(ptr, out var values))
            {
                values = capture();
                Base[ptr] = values;
            }
            return values;
        }

        private static void Prune()
        {
            if (Base.Count > Seen.Count * 2 + 64)
            {
                var stale = new List<long>();
                foreach (var key in Base.Keys)
                    if (!Seen.Contains(key))
                        stale.Add(key);
                foreach (var key in stale)
                    Base.Remove(key);
            }
            if (LoggedPurse.Count > 512)
                LoggedPurse.Clear();
        }

        private static void ApplyArchers(RogueStats s)
        {
            var archers = GameAccess.FindAll<Archer>();
            var desiredMarksmen = s.MarksmanEvery > 0 ? archers.Length / s.MarksmanEvery : 0;
            EliteUnits.Balance(archers, EliteKind.Marksman, desiredMarksmen);

            foreach (var a in archers)
            {
                if (a == null)
                    continue;
                var scanner = a._wildlifeScanner;
                var b = GetBase(a, () => new[]
                {
                    a.shootCooldownTime, a.shootCooldownWithKnightTime, a.shootRange, a.towerShootRange, a.perfectArrowProbability,
                    a.borderHuntRange.max, scanner != null ? scanner.range : 0f,
                });
                var hunt = a.borderHuntRange;
                hunt.max = Mathf.Max(hunt.min, b[5] * s.HuntRangeMult);
                a.borderHuntRange = hunt;
                if (scanner != null && b[6] > 0f)
                    scanner.range = b[6] * s.HuntRangeMult;
                var elite = EliteUnits.Is(a.gameObject, EliteKind.Marksman);
                var cd = s.ArcherCooldownMult * (elite ? 0.7f : 1f);
                if (RunManager.IsNight)
                {
                    cd *= s.NightArcherCooldownMult;
                    if (s.HunterTrainingPct > 0f)
                        cd *= Mathf.Max(0.5f, 1f - s.HunterTrainingPct * HuntEffects.TrainedKills(a));
                }
                if (s.WallsideCooldownMult < 1f && KingdomEffects.NearWall(a.transform.position.x, 3f))
                    cd *= s.WallsideCooldownMult;
                cd *= AttackSpeedFactor;
                cd *= BlessingStack.TimeFactor(Statue.Deity.Archer, s);
                cd = Mathf.Max(0.25f, cd);
                var range = s.ArcherRangeMult * (elite ? 1.2f * s.MarksmanRangeMult : 1f);
                a.shootCooldownTime = b[0] * cd;
                a.shootCooldownWithKnightTime = b[1] * cd;
                a.shootRange = b[2] * range;
                a.towerShootRange = b[3] * range;
                a.perfectArrowProbability = elite || s.PerfectAim ? 1f : b[4];
            }
        }

        private static void ApplyKnights(RogueStats s)
        {
            var knights = GameAccess.FindAll<Knight>();
            EliteUnits.Balance(knights, EliteKind.Paladin, s.Paladins ? knights.Length : 0);
            var clamp = !HarvestBond.RestorePending;
            foreach (var k in knights)
                if (k != null)
                    ApplyKnight(k, s, clamp);
        }

        /// <summary>
        /// Cooldown, attack / portal damage (+ the 特殊金币 bonus) and the purse capacity of one knight or squire.
        /// Also called right after the game rewrites those fields (OnEnable, statue buff, promotion, demotion).
        /// </summary>
        public static void ApplyKnight(Knight k, RogueStats s, bool clampCoins)
        {
            var b = GetBase(k, () => new float[] { k._slashCooldown, k._portalDamage, k._attackDamage });
            var extra = HarvestBond.AttackBonus(k);
            k._slashCooldown = b[0] * s.KnightCooldownMult * AttackSpeedFactor * BlessingStack.TimeFactor(Statue.Deity.Knight, s);
            k._portalDamage = Mathf.Max(1, Mathf.RoundToInt(b[1] * s.KnightPortalDamageMult)) + extra;
            k._attackDamage = (int)b[2] + extra;
            ApplyPurse(k, clampCoins);
        }

        public const int MinKnightPurse = 2;
        /// <summary>Every vanilla knight / squire prefab has <c>_statueBuffMaxCoins</c> = purse capacity + 3 (调研 1.1).</summary>
        private const int StatueBuffCoins = 3;
        private static readonly Dictionary<IntPtr, int> LoggedPurse = new();

        /// <summary>
        /// A knight's health is its purse (调研 1.2): capacity = vanilla (statue buff included) × 脆墙 (rounded, at least 2) + 特殊金币 bonus;
        /// <c>payTaxesAbove</c> follows, otherwise the extra coins would be paid to the monarch as taxes.
        /// </summary>
        private static void ApplyPurse(Knight k, bool clampCoins)
        {
            var w = k.Wallet;
            if (w == null)
                return;
            var vanilla = (k.statueBuffActive ? k._statueBuffMaxCoins : k._statueBuffMaxCoins - StatueBuffCoins) + BlessingStack.KnightCoinExtra(RunManager.Stats);
            if (vanilla <= 0)
                return;
            var mult = DifficultyManager.WallHpMult;
            var scaled = mult < 0.999f ? Mathf.Max(MinKnightPurse, Mathf.RoundToInt(vanilla * mult)) : vanilla;
            var cap = scaled + HarvestBond.CapBonus(k);
            if (w.TotalCapacity != cap || w.payTaxesAbove != cap)
            {
                var before = w.TotalCapacity;
                w.TotalCapacity = cap;
                w.payTaxesAbove = cap;
                if (w.Coins < cap)
                    w.CanGrabCoins = true;
                if (scaled < vanilla)
                    DifficultyManager.NoteFirst(CrownKind.WallHp, $"{k.name} purse {vanilla} -> {scaled} (x{mult:0.##})");
                if (!LoggedPurse.TryGetValue(k.Pointer, out var logged) || logged != cap)
                {
                    LoggedPurse[k.Pointer] = cap;
                    if (Plugin.LogDifficulty.Value || cap != vanilla)
                        RogueLog.Info($"[knight] {k.name} purse cap {before} -> {cap} (vanilla {vanilla}{(k.statueBuffActive ? " statue" : "")}, x{mult:0.##}, special +{cap - scaled})");
                }
            }
            if (clampCoins && w.Coins > cap)
            {
                RogueLog.Info($"[knight] {k.name} coins {w.Coins} -> {cap} (over the purse cap)");
                w.SetCurrency(CurrencyType.Coins, cap);
            }
        }

        /// <summary>脆墙 (crown 11/15): wall max HP × <see cref="DifficultyManager.WallHpMult"/> (knights: <see cref="ApplyPurse"/>).</summary>
        private static void ApplyWalls()
        {
            var hp = DifficultyManager.WallHpMult;
            foreach (var w in GameAccess.FindAll<Wall>())
                if (w != null)
                    ScaleMaxHp(w._damageable != null ? w._damageable : w.GetComponent<Damageable>(), hp, "Wall");
        }

        /// <summary>
        /// Max HP of <paramref name="d"/> = vanilla × mult (rounded, at least 1). Keyed by the Damageable so it never clashes with the owner's own base values;
        /// base[0] = vanilla max HP, base[1] = max HP currently applied, so a change heals the difference in or clamps the current HP down.
        /// </summary>
        private static void ScaleMaxHp(Damageable d, float mult, string what)
        {
            if (d == null || d.isDead || !d.useHitPoints)
                return;
            var v = GetBase(d, () => new float[] { d.initialHitPoints, d.initialHitPoints });
            var target = Mathf.Max(1, Mathf.RoundToInt(v[0] * mult));
            var applied = (int)v[1];
            if (target == applied)
                return;
            d.initialHitPoints = target;
            d.hitPoints = target > applied ? d.hitPoints + (target - applied) : Mathf.Min(d.hitPoints, target);
            v[1] = target;
            if (target < (int)v[0])
                DifficultyManager.NoteFirst(CrownKind.WallHp, $"{what} {d.name} max HP {(int)v[0]} -> {target} (x{mult:0.##})");
            if (Plugin.LogDifficulty.Value)
                RogueLog.Info($"[difficulty] {what} {d.name} max HP {applied} -> {target} (base {(int)v[0]})");
        }

        /// <summary>
        /// Attack cooldowns of the other fighters (berserkers are handled with their health in <see cref="ApplyMapUnits"/>);
        /// catapult crank and ballista reload also take 守城工事.
        /// </summary>
        private static void ApplyFighters(RogueStats s)
        {
            var reload = (1f + s.SiegeReloadPct) / AttackSpeedFactor;
            foreach (var c in GameAccess.FindAll<Catapult>())
            {
                if (c == null)
                    continue;
                var b = GetBase(c, () => new[] { c.crankRate });
                c.crankRate = b[0] * reload;
            }
            foreach (var bal in GameAccess.FindAll<Ballista>())
            {
                if (bal == null)
                    continue;
                var b = GetBase(bal, () => new float[] { bal.reloadWork });
                bal.reloadWork = Mathf.Max(1, Mathf.RoundToInt(b[0] / reload));
            }
            foreach (var n in GameAccess.FindAll<Ninja>())
            {
                if (n == null)
                    continue;
                var b = GetBase(n, () => new[] { n._strikeCooldown });
                n._strikeCooldown = b[0] * AttackSpeedFactor;
            }
            foreach (var p in GameAccess.FindAll<Pikeman>())
            {
                if (p == null)
                    continue;
                var r = p._attackCooldown;
                var b = GetBase(p, () => new[] { r.min, r.max });
                r.min = b[0] * AttackSpeedFactor;
                r.max = b[1] * AttackSpeedFactor;
                p._attackCooldown = r;
            }
        }

        private static void ApplyCivilians(RogueStats s)
        {
            var farmers = 0;
            foreach (var f in GameAccess.FindAll<Farmer>())
            {
                if (f == null)
                    continue;
                farmers++;
                var b = GetBase(f, () => new float[] { f._attackDamage, f._farmTime, f._forageTime });
                f._attackDamage = (int)b[0] + s.MilitiaAttackBonus;
                var farm = BlessingStack.TimeFactor(Statue.Deity.Farmer, s);
                f._farmTime = b[1] * farm;
                f._forageTime = b[2] * farm;
            }
            FarmerCount = farmers;
            foreach (var w in GameAccess.FindAll<Worker>())
            {
                if (w == null)
                    continue;
                var b = GetBase(w, () => new[] { w.attackDamage, w.workTime, w.walkSpeed, w.runSpeed });
                w.attackDamage = (int)b[0] + s.MilitiaAttackBonus;
                w.workTime = b[1] * s.WorkerWorkTimeMult * BlessingStack.TimeFactor(Statue.Deity.Worker, s);
                w.walkSpeed = b[2] * BlessingStack.SpeedFactor("Worker.walkSpeed", Statue.Deity.Worker, s);
                w.runSpeed = b[3] * BlessingStack.SpeedFactor("Worker.runSpeed", Statue.Deity.Worker, s);
            }
        }

        private static void ApplyFarmlands(RogueStats s)
        {
            var lands = GameAccess.FindAll<Farmland>();
            FarmlandCount = 0;
            foreach (var f in lands)
            {
                if (f == null)
                    continue;
                FarmlandCount++;
                var b = GetBase(f, () => new float[] { f.coinYield });
                var yield = Mathf.RoundToInt(((int)b[0] + s.FarmYieldBonus) * s.FarmYieldMult);
                if (s.FarmYieldBonus < 0)
                    yield = Mathf.Max(1, yield); // 饥荒 curse never zeroes a farm
                f.coinYield = yield; // 薄田 is rolled per harvest in DifficultyHooks.Farm_Prefix
            }
            foreach (var c in GameAccess.FindAll<BeggarCamp>())
            {
                if (c == null)
                    continue;
                var b = GetBase(c, () => new float[] { c.maxBeggars });
                var target = (int)b[0] + s.BeggarsPerDawn;
                if (c.maxBeggars != target)
                {
                    RogueLog.Info($"BeggarCamp {c.name} maxBeggars {c.maxBeggars} -> {target}");
                    c.maxBeggars = target;
                }
            }
            foreach (var h in GameAccess.FindAll<Farmhouse>())
            {
                if (h == null)
                    continue;
                var b = GetBase(h, () => new float[] { h.maxFarmlands });
                var target = (int)b[0] + s.ExtraFarmlandsPerFarmhouse;
                if (h.maxFarmlands != target)
                {
                    RogueLog.Info($"Farmhouse {h.name} maxFarmlands {h.maxFarmlands} -> {target}");
                    h.maxFarmlands = target;
                }
            }
        }

        private static void ApplyWildlife(RogueStats s)
        {
            foreach (var d in GameAccess.FindAll<Deer>())
            {
                if (d == null)
                    continue;
                // Cloned deer inherit the already-boosted value, so they take the vanilla one instead.
                var b = GetBase(d, () =>
                {
                    if (d.gameObject.name.Contains("(Clone)") && _vanillaDeerCoins >= 0)
                        return new float[] { _vanillaDeerCoins };
                    _vanillaDeerCoins = d.numCoinsDropped;
                    return new float[] { d.numCoinsDropped };
                });
                var coins = Mathf.RoundToInt(((int)b[0] + s.DeerCoinBonus) * s.DeerCoinMult);
                if (d.numCoinsDropped != coins)
                {
                    RogueLog.Info($"Deer {d.gameObject.name} coins {d.numCoinsDropped} -> {coins} (base {(int)b[0]})");
                    d.numCoinsDropped = coins;
                }
            }
        }

        /// <summary>Field-based effects of the map-bound siege cards: berserker health and attack cooldown.</summary>
        private static void ApplyMapUnits(RogueStats s)
        {
            foreach (var b in GameAccess.FindAll<Berserker>())
            {
                if (b == null)
                    continue;
                var d = b.damageable != null ? b.damageable : b.GetComponent<Damageable>();
                if (d == null || d.isDead)
                    continue;
                // base[0] = vanilla max HP, base[1] = max HP currently applied (so the delta can be healed in / clamped out), base[2] = attack cooldown.
                var v = GetBase(b, () => new float[] { d.initialHitPoints, d.initialHitPoints, b.attackCooldown });
                b.attackCooldown = v[2] * AttackSpeedFactor;
                var target = Mathf.Max(1, Mathf.RoundToInt(v[0] * s.BerserkerHpMult));
                var applied = (int)v[1];
                if (target == applied)
                    continue;
                d.initialHitPoints = target;
                d.hitPoints = target > applied ? d.hitPoints + (target - applied) : Mathf.Min(d.hitPoints, target);
                v[1] = target;
                RogueLog.Info($"Berserker {b.name} max HP {applied} -> {target} (base {(int)v[0]})");
            }
        }

        private static void ApplySteeds(RogueStats s)
        {
            foreach (var p in GameAccess.ActivePlayers())
            {
                var steed = p.steed;
                if (steed == null)
                    continue;
                var b = GetBase(steed, () => new[]
                {
                    steed.walkSpeed, steed.runSpeed, steed.walkStaminaRate, steed.runStaminaRate,
                    steed.forestSpeedMultiplier, steed.eatFullStaminaDelay,
                });
                steed.walkSpeed = b[0] * s.SteedSpeedMult;
                steed.runSpeed = b[1] * s.SteedSpeedMult;
                steed.walkStaminaRate = b[2] * s.SteedStaminaMult;
                steed.runStaminaRate = b[3] * s.SteedStaminaMult;
                steed.forestSpeedMultiplier = s.SteedForestBoost > 0f ? Mathf.Max(1f, b[4]) : b[4];
                steed.eatFullStaminaDelay = b[5] * s.SteedRestMult;
            }
        }

        private static void ApplyPrices(RogueStats s)
        {
            var mgr = GameAccess.Mgr?.payables;
            var all = mgr?.AllPayables;
            if (all == null)
                return;
            for (var i = 0; i < all.Length; i++)
            {
                var p = all[i];
                if (p == null || p.interactingPlayer != null)
                    continue;
                ApplyDiscount(p, s);
            }
        }

        public static void ApplyDiscount(Payable p, RogueStats s)
        {
            if (p == null)
                return;
            var ptr = KeyOf(p);
            if (!Prices.TryGetValue(ptr, out var entry))
            {
                var shield = p.TryCast<PayableShield>() != null;
                var shop = shield || p.TryCast<PayableShop>() != null || p.TryCast<PayableWorkshop>() != null;
                entry = new PriceEntry
                {
                    Shop = shop,
                    Shield = shield,
                    NpcShield = IsNpcShieldShop(p),
                    Siege = IsSiegePayable(p),
                    Eligible = shop
                               || p.TryCast<PayableUpgrade>() != null
                               || p.TryCast<CitizenHousePayable>() != null
                               || p.TryCast<PayableWorkshopBarrel>() != null,
                };
                Prices[ptr] = entry;
            }
            if (!entry.Eligible)
                return;

            var current = p.Price;
            if (current != entry.LastSet)
                entry.Original = current;
            if (entry.Original <= 0)
                return;
            if (entry.NpcShield && MapUnits.Biome == MapUnits.Norselands)
            {
                if (current != entry.Original)
                {
                    p.Price = entry.Original;
                    RogueLog.Info($"[prices] norse shield {p.name} kept at {entry.Original} (was {current})");
                }
                entry.LastSet = entry.Original;
                return;
            }
            var add = DifficultyManager.PriceAdd;
            if (entry.Original <= 1 && add <= 0)
            {
                if (current != entry.Original)
                    p.Price = entry.Original;
                entry.LastSet = entry.Original;
                return;
            }

            var discount = s.PriceDiscount;
            if (entry.Shop)
                discount += s.ShopDiscount;
            if (IsCastlePayable(p))
                discount += s.CastleDiscount;
            if (entry.Siege && !s.NoDiscounts)
                discount += s.SiegePriceCut;
            discount = Mathf.Clamp(discount - s.PriceSurcharge, -0.5f, 0.75f);
            var cut = (entry.Shield ? s.ShieldPriceCut : 0) + BondEffects.SupplyCut(s);
            var target = Mathf.Abs(discount) > 0.001f || cut > 0 || add > 0
                ? Mathf.Max(1, Mathf.FloorToInt((entry.Original + add) * (1f - discount) + 0.5001f) - cut)
                : entry.Original;
            if (add > 0)
                DifficultyManager.NoteFirst(CrownKind.Price, $"{p.name} {entry.Original} -> {target} (+{add}, discount {discount:0.##})");
            if (target != current)
                p.Price = target;
            entry.LastSet = target;
        }

        public static void DumpPrices()
        {
            var all = GameAccess.Mgr?.payables?.AllPayables;
            if (all == null)
                return;
            var parts = new List<string>();
            for (var i = 0; i < all.Length; i++)
            {
                var p = all[i];
                if (p == null || !Prices.TryGetValue(KeyOf(p), out var e) || !e.Eligible)
                    continue;
                var tag = (e.Siege ? "攻" : "") + (e.NpcShield ? "盾" : e.Shield ? "骑" : e.Shop ? "店" : IsCastlePayable(p) ? "堡" : "");
                parts.Add($"{p.name}{tag}@{p.transform.position.x:0} {e.Original}->{p.Price}");
            }
            RogueLog.Info("[prices] " + string.Join("; ", parts));
        }

        private static bool IsNpcShieldShop(Payable p)
        {
            var sided = p.TryCast<PayableSidedShop>();
            if (sided == null)
                return false;
            if (sided.shopType == PayableShop.UnsidedShopType.ShieldShop)
                return true;
            var type = sided.SidedShopType;
            return type == PayableShop.ShopType.ShieldShopLeft || type == PayableShop.ShopType.ShieldShopRight;
        }

        private static bool IsSiegePayable(Payable p)
        {
            try
            {
                if (p.TryCast<PayableWorkshop>() != null || p.TryCast<PayableWorkshopBarrel>() != null)
                    return true;
                var item = p.TryCast<PayableShop>()?.itemPrefab;
                if (item != null && item.name.IndexOf("pike", StringComparison.OrdinalIgnoreCase) >= 0)
                    return true;
                var next = p.TryCast<PayableUpgrade>()?.nextPrefab;
                return next != null && next.GetComponentInChildren<Ballista>(true) != null;
            }
            catch { return false; }
        }

        private static bool IsCastlePayable(Payable p)
        {
            try
            {
                var castle = GameAccess.Kingdom?.castle?._payableUpgrade;
                return castle != null && castle.Pointer == p.Pointer;
            }
            catch { return false; }
        }
    }
}
