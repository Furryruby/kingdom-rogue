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
    /// K33 丰收 bond. 5 点 铁剑: a farm harvest may drop a vanilla forge armor (<c>ToolArmor</c>, a squire picking it up becomes a knight).
    /// 11 点 特殊金币: a harvest may drop a tinted copy of the armor that only knights and squires pick up; it gives the unit +6 purse
    /// capacity and +2 attack / portal damage (applied by <see cref="StatApplier.ApplyKnight"/>) until it is demoted.
    /// Vanilla only sends squires after armor, from 7 tiles and while the kingdom is safe (调研 2.2 / 3.3), so the special coins are
    /// dispatched here: one unit per coin, the nearest free knight or squire, walking through the vanilla GrabArmor state.
    /// </summary>
    internal static class HarvestBond
    {
        public const int CapPerCoin = 6, AttackPerCoin = 2;
        public static float ArmorChance => BondChance(0.003f);

        public static float ChanceFor(int coins) => Mathf.Min(1f, BondChance(0.003f * Mathf.Max(0, coins)));

        public static void DebugArmorRolls()
        {
            var hits = 0;
            for (var i = 0; i < 1000; i++)
                if (UnityEngine.Random.value < ArmorChance)
                    hits++;
            RogueLog.Info($"[review] armor chance={ArmorChance:P2} hits={hits}/1000");
        }
        public static float CoinChance => BondChance(0.003f);

        private static float BondChance(float formal)
        {
            var raw = Plugin.HarvestBondChance?.Value;
            if (string.IsNullOrWhiteSpace(raw))
                return formal;
            if (float.TryParse(raw, System.Globalization.NumberStyles.Float, System.Globalization.CultureInfo.InvariantCulture, out var p) && p > 0f)
                return p >= 1f ? 1f : p;
            return formal;
        }
        private const float TickInterval = 10f, PickRange = 1.2f, StallSeconds = 12f, RestoreDelay = 3f;
        private static readonly Color CoinTint = new(1f, 0.82f, 0.15f);

        /// <summary>Special coins held per knight / squire (by object pointer). Not in the game save: see <see cref="RestoreHeld"/>.</summary>
        private static readonly Dictionary<IntPtr, int> Held = new();

        private sealed class Item
        {
            public int Id;
            public GameObject Go;
            public Droppable D;
            public HarvestDrop Record;
            public Knight Assigned;
            public float Deadline, BestDist, ProgressAt;
            public bool Nudged;
            public readonly HashSet<IntPtr> Tried = new();
        }

        private static readonly List<Item> Items = new();
        private static int _nextId = 1;
        private static float _next, _restoreAt;
        private static DroppableArmor _armorPrefab;

        /// <summary>After a level load the bonuses are handed out again before over-cap coins are clamped.</summary>
        public static bool RestorePending { get; private set; } = true;

        private static int HeldBy(Knight k) => k != null && Held.TryGetValue(k.Pointer, out var n) ? n : 0;

        private static readonly HashSet<IntPtr> IronSword = new();

        /// <summary>这名骑士身上的丰收特殊金币数。登船探针用来排序。</summary>
        internal static int SpecialCoinCount(Knight k) => HeldBy(k);

        /// <summary>登船探针用：给这一名骑士记上特殊金币和铁剑。只在内存里，关探针后不再读取。</summary>
        internal static void MarkForProbe(Knight k, int coins, bool iron)
        {
            if (k == null)
                return;
            if (coins > 0)
                Held[k.Pointer] = coins;
            else
                Held.Remove(k.Pointer);
            if (iron)
                IronSword.Add(k.Pointer);
            else
                IronSword.Remove(k.Pointer);
        }

        /// <summary>这名骑士是不是由铁匠铺盔甲晋升来的。只活在内存里，读档后要重新晋升才还在。</summary>
        internal static bool HasIronSword(Knight k) => k != null && IronSword.Contains(k.Pointer);
        public static int CapBonus(Knight k) => HeldBy(k) * CapPerCoin;
        public static int AttackBonus(Knight k) => HeldBy(k) * AttackPerCoin;

        private static int Tier => RunManager.HasRun && RunManager.Stats != null ? RunManager.Stats.BondTiers[(int)School.Harvest] : 0;
        private static string LandKey => GameAccess.CurrentLand.ToString();

        public static void Reset()
        {
            foreach (var it in Items)
                if (it.Go != null)
                    UnityEngine.Object.Destroy(it.Go);
            Items.Clear();
            Held.Clear();
            IronSword.Clear();
            TickCoins.Clear();
            RestorePending = true;
            _restoreAt = 0f;
        }

        // ───────────── patches ─────────────

        /// <summary>Dedup when both <see cref="DropCoins_Postfix"/> and the ReceiveFarming rollover fire for one harvest.</summary>
        private static IntPtr _lastFarmDrop;
        private static float _lastFarmDropAt;

        public static void Patch(Harmony harmony)
        {
            // DropCoins is an IEnumerator; on some IL2CPP builds the postfix never runs. ReceiveFarming is Void and
            // fires every farming tick — detect point rollover (harvest) there, and keep DropCoins as a backup.
            P(harmony, typeof(Farmland), nameof(Farmland.DropCoins), postfix: nameof(DropCoins_Postfix));
            // Last: N8 may lower coinYield for this farming tick, then restore it. Read the yield that actually drops.
            P(harmony, typeof(Farmland), nameof(Farmland.ReceiveFarming), prefix: nameof(ReceiveFarming_Prefix), postfix: nameof(ReceiveFarming_Postfix), last: true);
            P(harmony, typeof(Knight), nameof(Knight.OnTriggerEnter2D), prefix: nameof(Trigger_Prefix));
            P(harmony, typeof(Knight), nameof(Knight.CanPickupDroppable), postfix: nameof(CanPickup_Postfix));
            P(harmony, typeof(Knight), nameof(Knight.OnEnable), postfix: nameof(Reapply_Postfix));
            P(harmony, typeof(Knight), nameof(Knight.ActivateStatueBuff), postfix: nameof(Reapply_Postfix));
            P(harmony, typeof(Knight), nameof(Knight.DeactivateBuff), postfix: nameof(Reapply_Postfix));
            P(harmony, typeof(Knight), nameof(Knight.OnKnightPromote), postfix: nameof(Promote_Postfix));
            P(harmony, typeof(Character), nameof(Character.Demote), prefix: nameof(Demote_Prefix));
            P(harmony, typeof(Managers), "OnLevelLoaded", postfix: nameof(LevelLoaded_Postfix));
        }

        private static void P(Harmony harmony, Type type, string name, string prefix = null, string postfix = null, bool last = false)
        {
            try
            {
                var m = AccessTools.Method(type, name);
                if (m == null)
                {
                    RogueLog.Warn($"[bond] harvest: {type.Name}.{name} not found");
                    return;
                }
                HarmonyMethod pre = null, post = null;
                if (prefix != null)
                {
                    pre = new HarmonyMethod(typeof(HarvestBond), prefix);
                    if (last)
                        pre.priority = Priority.Last;
                }
                if (postfix != null)
                {
                    post = new HarmonyMethod(typeof(HarvestBond), postfix);
                    if (last)
                        post.priority = Priority.Last;
                }
                harmony.Patch(m, prefix: pre, postfix: post);
            }
            catch (Exception ex) { RogueLog.Warn($"[bond] harvest: patch {type.Name}.{name} failed: {ex.Message}"); }
        }

        private static void DropCoins_Postfix(Farmland __instance)
        {
            try { TryFarmDrop(__instance, "farm"); }
            catch (Exception ex) { RogueLog.Debug("Harvest DropCoins_Postfix: " + ex.Message); }
        }

        /// <summary>Coin yield of the current farming tick, after N8. Keyed by farmland pointer.</summary>
        private static readonly Dictionary<IntPtr, int> TickCoins = new();

        /// <summary>Farm points before this tick; -1 = skip.</summary>
        private static void ReceiveFarming_Prefix(Farmland __instance, out int __state)
        {
            __state = -1;
            try
            {
                if (__instance == null)
                    return;
                __state = __instance.currentFarmPoints;
                TickCoins[__instance.Pointer] = Mathf.Max(0, __instance.coinYield);
            }
            catch { __state = -1; }
        }

        private static void ReceiveFarming_Postfix(Farmland __instance, int __state)
        {
            try
            {
                if (__instance == null || __state < 0)
                    return;
                // Harvest resets points (e.g. 4→0). Pure progress increases them; skipped ticks leave them unchanged.
                if (__instance.currentFarmPoints >= __state)
                    return;
                var coins = TickCoins.TryGetValue(__instance.Pointer, out var saved) ? saved : -1;
                TryFarmDrop(__instance, "farm", coins);
            }
            catch (Exception ex) { RogueLog.Debug("Harvest ReceiveFarming_Postfix: " + ex.Message); }
        }

        private static void TryFarmDrop(Farmland farm, string why, int coinsOverride = -1)
        {
            if (farm == null || farm.yieldCurrencyType != CurrencyType.Coins)
                return;
            var tier = Tier;
            if (tier < 1)
                return;
            var now = Time.unscaledTime;
            if (farm.Pointer == _lastFarmDrop && now - _lastFarmDropAt < 0.75f)
                return;
            _lastFarmDrop = farm.Pointer;
            _lastFarmDropAt = now;

            var x = farm.transform.position.x;
            var coins = 0;
            try { coins = coinsOverride >= 0 ? coinsOverride : Mathf.Max(0, farm.coinYield); }
            catch { coins = 0; }
            var armorChance = ChanceFor(coins);
            var coinChance = ChanceFor(coins);
            var dropBoost = Promotions.FarmBonusNear(x) ? 2f : 1f;
            RogueLog.Info($"[bond] harvest chance coins={coins} armor={armorChance * dropBoost:P2} special={coinChance * dropBoost:P2} tier={tier} boost={dropBoost:0}");
            if (UnityEngine.Random.value < armorChance * dropBoost)
                SpawnArmor(x, why);
            if (tier >= 2 && UnityEngine.Random.value < coinChance * dropBoost)
                SpawnCoin(x, why);
        }

        private static Item Find(GameObject go)
        {
            if (go == null)
                return null;
            var ptr = go.Pointer;
            foreach (var it in Items)
                if (it.Go != null && it.Go.Pointer == ptr)
                    return it;
            return null;
        }

        private static Item Find(Component c)
        {
            if (c == null || Items.Count == 0)
                return null;
            var d = c.GetComponentInParent<Droppable>();
            return d != null ? Find(d.gameObject) : null;
        }

        /// <summary>Vanilla promotes a squire touching armor and ignores it on a knight; a special coin is taken by either, with no promotion.</summary>
        private static bool Trigger_Prefix(Knight __instance, Collider2D __0)
        {
            try
            {
                var it = Find(__0);
                if (it == null)
                    return true;
                if (it.Assigned != null && it.Assigned.Pointer == __instance.Pointer)
                    Grant(__instance, it);
                else
                    RogueLog.Info($"[bond] special coin #{it.Id} ignored {__instance.name} assigned={(it.Assigned != null ? it.Assigned.name : "nobody")}");
                return false;
            }
            catch (Exception ex)
            {
                RogueLog.Debug("Harvest Trigger_Prefix: " + ex.Message);
                return true;
            }
        }

        /// <summary>Only the dispatched unit may claim a special coin (also keeps DroppableRegistrar from handing it to a second squire).</summary>
        private static void CanPickup_Postfix(Knight __instance, Droppable __0, ref bool __result)
        {
            try
            {
                var it = Find(__0);
                if (it != null)
                    __result = !it.D.pickedUp && it.Assigned != null && it.Assigned.Pointer == __instance.Pointer;
            }
            catch { }
        }

        private static void Reapply_Postfix(Knight __instance)
        {
            try
            {
                if (__instance != null && RunManager.Stats != null)
                    StatApplier.ApplyKnight(__instance, RunManager.Stats, false);
            }
            catch (Exception ex) { RogueLog.Debug("Harvest Reapply_Postfix: " + ex.Message); }
        }

        /// <summary>Promotion replaces the squire by a new knight object: the special coins move with it.</summary>
        private static void Promote_Postfix(Knight __0, Knight __1)
        {
            try
            {
                if (__0 == null || __1 == null)
                    return;
                if (__0._needsArmor)
                    IronSword.Add(__1.Pointer);
                if (!Held.TryGetValue(__0.Pointer, out var n) || n <= 0)
                    return;
                Held.Remove(__0.Pointer);
                Held[__1.Pointer] = HeldBy(__1) + n;
                var s = RunManager.Stats;
                StatApplier.ApplyKnight(__0, s, false);
                StatApplier.ApplyKnight(__1, s, false);
                RogueLog.Info($"[bond] harvest special coin x{n} kept on promotion {__0.name} -> {__1.name}: cap {__1.Wallet?.TotalCapacity} atk {__1._attackDamage} portal {__1._portalDamage}");
            }
            catch (Exception ex) { RogueLog.Debug("Harvest Promote_Postfix: " + ex.Message); }
        }

        private static void Demote_Prefix(Character __instance)
        {
            try
            {
                var k = __instance != null ? __instance.GetComponent<Knight>() : null;
                if (k == null || !Held.TryGetValue(k.Pointer, out var n) || n <= 0)
                    return;
                Held.Remove(k.Pointer);
                var run = RunManager.Run;
                if (run != null)
                {
                    run.HarvestHeld[LandKey] = Math.Max(0, run.HarvestHeld.GetValueOrDefault(LandKey) - n);
                    RunManager.MarkDirty();
                }
                // The object goes back to the pool: leave it with its vanilla values.
                StatApplier.ApplyKnight(k, RunManager.Stats, false);
                RogueLog.Info($"[bond] harvest special coin x{n} lost: {k.name} demoted");
            }
            catch (Exception ex) { RogueLog.Debug("Harvest Demote_Prefix: " + ex.Message); }
        }

        private static void LevelLoaded_Postfix()
        {
            Items.Clear();
            Held.Clear();
            TickCoins.Clear();
            RestorePending = true;
            _restoreAt = Time.time + RestoreDelay;
        }

        // ───────────── spawning ─────────────

        private static DroppableArmor ArmorPrefab()
        {
            if (_armorPrefab != null)
                return _armorPrefab;
            try
            {
                var all = Resources.FindObjectsOfTypeAll<DroppableArmor>();
                _armorPrefab = all.FirstOrDefault(a => a != null && !a.gameObject.scene.IsValid() && a.name == "ToolArmor")
                               ?? all.FirstOrDefault(a => a != null && !a.gameObject.scene.IsValid())
                               ?? all.FirstOrDefault(a => a != null);
            }
            catch (Exception ex) { RogueLog.Warn("[bond] harvest: ToolArmor prefab lookup failed: " + ex.Message); }
            if (_armorPrefab == null)
                RogueLog.Warn("[bond] harvest: no ToolArmor prefab found");
            return _armorPrefab;
        }

        private static Vector3 DropPos(float x) => new(x, GameAccess.GroundY() + 1f, 0.01f);
        private static Vector2 DropForce => new(UnityEngine.Random.Range(-1.5f, 1.5f), 3f);

        public static void SpawnArmor(float x, string why)
        {
            var prefab = ArmorPrefab();
            if (prefab == null)
                return;
            var go = Pool.SpawnOrInstantiateGO(prefab.gameObject, DropPos(x), Quaternion.identity, null);
            if (go == null)
                return;
            var parent = GameAccess.GameLayer();
            if (parent != null)
                go.transform.SetParent(parent, true);
            go.GetComponent<Droppable>()?.Drop(DropForce, PickUpPolicy.Anybody);
            RogueLog.Info($"[bond] harvest armor dropped at x={x:0} ({why})");
            if (why == "farm")
                RunManager.Push("铁剑：农田里挖出了一件盔甲，侍从捡到会晋升为骑士", RunManager.SchoolColor(School.Harvest), 6f);
        }

        public static void SpawnCoin(float x, string why, HarvestDrop record = null)
        {
            var prefab = ArmorPrefab();
            var run = RunManager.Run;
            if (prefab == null || run == null)
                return;
            // A plain copy, not a pooled one: the tint and the disabled biome swappers must never reach a real armor.
            var go = UnityEngine.Object.Instantiate(prefab.gameObject, DropPos(x), Quaternion.identity);
            var parent = GameAccess.GameLayer();
            if (parent != null)
                go.transform.SetParent(parent, true);
            go.name = "RogueSpecialCoin";
            foreach (var c in go.GetComponentsInChildren<BiomeSpriteSwapper>(true))
                c.enabled = false;
            foreach (var c in go.GetComponentsInChildren<BiomeAnimationSwapper>(true))
                c.enabled = false;
            foreach (var r in go.GetComponentsInChildren<SpriteRenderer>(true))
                r.color = CoinTint;
            try { go.GetComponent<Persistent>()?.DontPersistInstance(true, null); }
            catch (Exception ex) { RogueLog.Debug("special coin DontPersistInstance: " + ex.Message); }
            var d = go.GetComponent<Droppable>();
            if (d == null)
            {
                UnityEngine.Object.Destroy(go);
                return;
            }
            d.selfDestruct = false;
            d.Drop(DropForce, PickUpPolicy.Anybody);
            d._originalEnemyPolicy = PickUpPolicy.Nobody;
            d.CurrentEnemyPolicy = PickUpPolicy.Nobody;
            if (record == null)
            {
                record = new HarvestDrop { Land = GameAccess.CurrentLand, X = x };
                run.HarvestGround.Add(record);
                RunManager.MarkDirty();
            }
            var it = new Item { Id = _nextId++, Go = go, D = d, Record = record };
            Items.Add(it);
            RogueLog.Info($"[bond] harvest special coin #{it.Id} dropped at x={x:0} ({why})");
            if (why == "farm")
                RunManager.Push("特殊金币：农田里掉出了一枚特殊金币，附近的骑士或侍从会去捡", RunManager.SchoolColor(School.Harvest), 6f);
        }

        /// <summary>把分数最高的两名骑士放进君主的小队，好让特殊金币的选取里出现跟随小队。</summary>
        private static void EnsureFollower()
        {
            var knights = GameAccess.FindAll<Knight>();
            if (knights == null || knights.Length == 0)
            {
                RogueLog.Info("[bond] no knight to put in formation");
                return;
            }
            var already = 0;
            foreach (var k in knights)
                if (BoardingPriority.FollowsMonarch(k))
                    already++;
            if (already >= 2)
            {
                RogueLog.Info($"[bond] followers already {already}");
                return;
            }
            var player = GameAccess.MainPlayer();
            var formation = PlayerFormation(player);
            if (formation == null && player != null)
            {
                var activate = AccessTools.Method(player.GetType(), "ActivateFormation");
                if (activate != null && activate.GetParameters().Length == 0)
                {
                    try { activate.Invoke(player, null); }
                    catch (Exception ex) { RogueLog.Warn("[bond] ActivateFormation: " + ex.Message); }
                }
                else if (activate != null)
                    RogueLog.Info("[bond] ActivateFormation params=" + string.Join(",", activate.GetParameters().Select(p => p.ParameterType.Name)));
                formation = PlayerFormation(player);
            }
            Formation form = formation as Formation;
            if (form == null || form.formationType != Formation.FormationType.PlayerFormation)
            {
                form = null;
                foreach (var f in GameAccess.FindAll<Formation>(includeInactive: true))
                {
                    if (f != null && f.formationType == Formation.FormationType.PlayerFormation)
                    {
                        form = f;
                        break;
                    }
                }
            }
            if (form == null)
            {
                RogueLog.Info("[bond] no player formation");
                return;
            }
            try
            {
                form.followPlayer = true;
                form.maxRecruitDistance = 500f;
                form.StartRecruiting();
            }
            catch (Exception ex) { RogueLog.Warn("[bond] StartRecruiting: " + ex.Message); }
            var gaps = new List<int>();
            try
            {
                var types = form.unitTypes;
                var slots = form.units;
                var n = Math.Min(types?.Length ?? 0, slots?.Length ?? 0);
                for (var i = 0; i < n; i++)
                {
                    if (slots[i] == null && (types[i] == Formation.UnitTypes.Gap || types[i] == Formation.UnitTypes.Knight || types[i] == Formation.UnitTypes.Squire))
                        gaps.Add(i);
                }
                RogueLog.Info("[bond] open slots " + string.Join(",", gaps));
            }
            catch (Exception ex) { RogueLog.Warn("[bond] slots: " + ex.Message); }
            var setFormation = AccessTools.Method(typeof(Knight), "set__currentFormation");
            var ranked = knights.Where(k => k != null).OrderByDescending(BoardingPriority.Bonus).Take(2).ToArray();
            var place = 0;
            foreach (var knight in ranked)
            {
                try
                {
                    if (player != null)
                    {
                        var px = player.transform.position;
                        knight.transform.position = new Vector3(px.x + (place == 0 ? -1.2f : 1.2f), px.y, px.z);
                    }
                    place++;
                    var unit = knight.TryCast<Formation.IFormationUnit>();
                    var slot = -1;
                    if (unit != null && gaps.Count > 0)
                    {
                        slot = gaps[0];
                        gaps.RemoveAt(0);
                        form.unitTypes[slot] = Formation.UnitTypes.Knight;
                        form.units[slot] = unit;
                    }
                    setFormation?.Invoke(knight, new object[] { form });
                    var inForm = unit != null && form.IsInFormation(unit);
                    var readType = slot >= 0 ? form.unitTypes[slot].ToString() : "-";
                    RogueLog.Info($"[bond] join {knight.name} slot={slot} typeNow={readType} inForm={inForm} follow={BoardingPriority.FollowsMonarch(knight)} bonus={BoardingPriority.Bonus(knight)}");
                }
                catch (Exception ex)
                {
                    RogueLog.Warn("[bond] join " + knight.name + ": " + (ex.InnerException?.Message ?? ex.Message));
                }
            }
        }

        private static object PlayerFormation(Player player)
        {
            if (player == null)
                return null;
            var getter = AccessTools.PropertyGetter(player.GetType(), "_formation")
                         ?? AccessTools.Method(player.GetType(), "get__formation");
            if (getter == null)
                return null;
            try { return getter.Invoke(player, null); }
            catch (Exception ex)
            {
                RogueLog.Warn("[bond] player formation: " + ex.Message);
                return null;
            }
        }

        /// <summary>Debug (Ctrl+Alt+F12 / Ctrl+Alt+Shift+F12): at the monarch's feet.</summary>
        public static void DebugSpawn(bool armor)
        {
            var p = GameAccess.MainPlayer();
            if (p == null || !RunManager.HasRun)
                return;
            EnsureFollower();
            var x = p.transform.position.x + 6f;
            if (armor)
                SpawnArmor(x, "debug");
            else
            {
                SpawnCoin(x, "debug");
                ProveOwner();
            }
            RunManager.Push(armor ? "调试：在君主脚下生成 1 件盔甲" : "调试：在君主脚下生成 1 枚特殊金币", Color.cyan);
        }

        /// <summary>把没被派中的骑士挪到币上撞一次，确认他捡不走，再让被派中的人捡。</summary>
        private static void ProveOwner()
        {
            if (Items.Count == 0)
                return;
            var it = Items[Items.Count - 1];
            var knights = GameAccess.FindAll<Knight>();
            try { Dispatch(it, knights); }
            catch (Exception ex)
            {
                RogueLog.Warn("[bond] passerby dispatch: " + ex.Message);
                return;
            }
            if (it.Assigned == null || it.Go == null || it.D == null)
            {
                RogueLog.Info("[bond] passerby test: nobody assigned");
                return;
            }
            var col = it.Go.GetComponent<Collider2D>() ?? it.Go.GetComponentInChildren<Collider2D>();
            if (col == null)
            {
                RogueLog.Info("[bond] passerby test: no collider");
                return;
            }
            Knight other = null;
            if (knights != null)
            {
                foreach (var k in knights)
                {
                    if (k != null && k.Pointer != it.Assigned.Pointer && Available(k))
                    {
                        other = k;
                        break;
                    }
                }
            }
            if (other == null)
            {
                RogueLog.Info("[bond] passerby test: no second knight");
                return;
            }
            var coinX = it.Go.transform.position.x;
            other.transform.position = new Vector3(coinX, other.transform.position.y, other.transform.position.z);
            try { other.OnTriggerEnter2D(col); }
            catch (Exception ex) { RogueLog.Warn("[bond] passerby touch: " + ex.Message); }
            var held = it.Go != null && it.D != null && !it.D.pickedUp;
            RogueLog.Info($"[bond] passerby {other.name} touched #{it.Id} assigned={it.Assigned.name} stillThere={held}");
            if (!held || it.Assigned == null)
                return;
            it.Assigned.transform.position = new Vector3(coinX, it.Assigned.transform.position.y, it.Assigned.transform.position.z);
            try { it.Assigned.OnTriggerEnter2D(col); }
            catch (Exception ex) { RogueLog.Warn("[bond] assignee touch: " + ex.Message); }
        }

        // ───────────── pick-up ─────────────

        private static void Grant(Knight k, Item it)
        {
            if (k == null || it.D == null || it.D.pickedUp)
                return;
            if (it.Assigned == null || it.Assigned.Pointer != k.Pointer)
                return;
            it.D.pickedUp = true;
            var run = RunManager.Run;
            var w = k.Wallet;
            var capBefore = w != null ? w.TotalCapacity : 0;
            var atkBefore = k._attackDamage;
            var portalBefore = k._portalDamage;
            Held[k.Pointer] = HeldBy(k) + 1;
            if (run != null)
            {
                run.HarvestHeld[LandKey] = run.HarvestHeld.GetValueOrDefault(LandKey) + 1;
                run.HarvestGround.Remove(it.Record);
                RunManager.MarkDirty();
            }
            StatApplier.ApplyKnight(k, RunManager.Stats, false);
            Release(it);
            if (k._targetArmor != null && k._targetArmor.Pointer == it.D.Pointer)
                k.SetDroppableTarget(null);
            Items.Remove(it);
            UnityEngine.Object.Destroy(it.Go);
            var holds = HeldBy(k);
            CoinScale.Apply(k, holds);
            var root = k.transform.localScale.x;
            var body = 0f;
            var bodyName = "";
            foreach (var child in k.GetComponentsInChildren<Transform>(true))
            {
                if (child == null || (child.name != "CoinBody" && child.name != "EliteBody"))
                    continue;
                body = child.localScale.x;
                bodyName = child.name;
                break;
            }
            RogueLog.Info($"[bond] harvest special coin #{it.Id} picked by {k.name} cap {capBefore}->{w?.TotalCapacity} atk {atkBefore}->{k._attackDamage} " +
                          $"portal {portalBefore}->{k._portalDamage} (holds {holds}, scale={1f + 0.1f * holds:0.00}, body={bodyName}:{body:0.00}, root={root:0.00}, coins {w?.Coins})");
            RunManager.Push($"特殊金币：{(k._needsArmor ? "侍从" : "骑士")}钱袋上限 +{CapPerCoin}、攻击 +{AttackPerCoin}", RunManager.SchoolColor(School.Harvest), 6f);
        }

        // ───────────── dispatch (every 0.5s) ─────────────

        public static void Tick()
        {
            if (!RunManager.HasRun || !GameAccess.IsPlaying || Time.time < _next)
                return;
            _next = Time.time + TickInterval;
            if (RestorePending && Time.time >= _restoreAt)
            {
                RestorePending = false;
                try { RestoreHeld(); } catch (Exception ex) { RogueLog.Warn("[bond] harvest restore failed: " + ex.Message); }
                try { RespawnGround(); } catch (Exception ex) { RogueLog.Warn("[bond] harvest respawn failed: " + ex.Message); }
            }
            if (Items.Count == 0)
                return;
            var knights = GameAccess.FindAll<Knight>();
            UpdateWalls();
            for (var i = Items.Count - 1; i >= 0; i--)
            {
                var it = Items[i];
                try { Dispatch(it, knights); }
                catch (Exception ex) { RogueLog.Debug("Harvest Dispatch: " + ex.Message); }
            }
        }

        private static void Dispatch(Item it, Knight[] knights)
        {
            if (it.Go == null || it.D == null)
            {
                Items.Remove(it);
                RunManager.Run?.HarvestGround.Remove(it.Record);
                RunManager.MarkDirty();
                RogueLog.Info($"[bond] harvest special coin #{it.Id} vanished");
                return;
            }
            var x = it.Go.transform.position.x;
            it.Record.X = x;
            var allowed = !RunManager.IsNight || InsideWalls(x);
            var k = it.Assigned;
            if (k != null)
            {
                string why = null;
                if (!allowed)
                    why = "night outside the walls";
                else if (!Available(k))
                    why = "unit busy or gone";
                else if (k._targetArmor == null || k._targetArmor.Pointer != it.D.Pointer)
                    why = "target replaced";
                else if (Time.time > it.Deadline)
                    why = "timeout";
                if (why == null)
                {
                    var dist = Mathf.Abs(k.transform.position.x - x);
                    if (dist <= PickRange)
                    {
                        Grant(k, it);
                        return;
                    }
                    if (dist < it.BestDist - 0.5f)
                    {
                        it.BestDist = dist;
                        it.ProgressAt = Time.time;
                    }
                    else if (Time.time - it.ProgressAt > StallSeconds)
                        why = "stuck";
                    else if (!it.Nudged && Time.time - it.ProgressAt > StallSeconds / 2f)
                    {
                        it.Nudged = true;
                        try { k._mover?.SetGoal(x, Mathf.Max(1f, k._walkSpeed)); } catch { }
                    }
                }
                if (why == null)
                    return;
                it.Tried.Add(k.Pointer);
                Release(it);
                RogueLog.Info($"[bond] harvest special coin #{it.Id} reassigned ({why}, was {(k != null ? k.name : "?")})");
            }
            if (!allowed)
                return;

            Knight best = null;
            var bestDist = float.MaxValue;
            var bestBonus = int.MinValue;
            var followers = 0;
            for (var pass = 0; pass < 2 && best == null; pass++)
            {
                foreach (var c in knights)
                {
                    if (c == null || !Available(c) || IsAssigned(c) || (pass == 0 && it.Tried.Contains(c.Pointer)))
                        continue;
                    var bonus = BoardingPriority.Bonus(c);
                    if (BoardingPriority.FollowsMonarch(c))
                    {
                        bonus += 5000;
                        if (pass == 0)
                            followers++;
                    }
                    var d = Mathf.Abs(c.transform.position.x - x);
                    if (bonus > bestBonus || (bonus == bestBonus && d < bestDist))
                    {
                        best = c;
                        bestDist = d;
                        bestBonus = bonus;
                    }
                }
                if (best == null && pass == 0)
                    it.Tried.Clear();
            }
            if (best == null)
                return;
            it.Assigned = best;
            it.BestDist = bestDist;
            it.ProgressAt = Time.time;
            it.Nudged = false;
            it.Deadline = Time.time + 20f + 2f * bestDist / Mathf.Max(0.5f, best._walkSpeed);
            best.SetDroppableTarget(it.D);
            RogueLog.Info($"[bond] special coin #{it.Id} assigned to {best.name} dist={bestDist:0.#} bonus={bestBonus} follow={BoardingPriority.FollowsMonarch(best)} followersInPick={followers} ({(best._needsArmor ? "squire" : "knight")}, coins {best.Wallet?.Coins}/{best.Wallet?.TotalCapacity}, deadline {it.Deadline - Time.time:0}s)");
        }

        private static void Release(Item it)
        {
            var k = it.Assigned;
            it.Assigned = null;
            try
            {
                if (k != null && k._targetArmor != null && it.D != null && k._targetArmor.Pointer == it.D.Pointer)
                    k.SetDroppableTarget(null);
            }
            catch { }
        }

        private static bool IsAssigned(Knight k)
        {
            foreach (var it in Items)
                if (it.Assigned != null && it.Assigned.Pointer == k.Pointer)
                    return true;
            return false;
        }

        /// <summary>Not out on a war-squad charge, retreating, controlled by a player, boarding or petrified-inactive.</summary>
        private static bool Available(Knight k)
        {
            try
            {
                return k != null && k.gameObject.activeInHierarchy && k.Wallet != null && !k.isCharging && !k.isRetreating
                       && !k._beingControlled && !k.summonedToBoat;
            }
            catch { return false; }
        }

        private static float _wallMin, _wallMax, _wallsAt = -1f;

        private static void UpdateWalls()
        {
            if (Time.time < _wallsAt)
                return;
            _wallsAt = Time.time + 2f;
            var castle = GameAccess.Kingdom?.castle;
            var cx = castle != null ? castle.transform.position.x : 0f;
            _wallMin = _wallMax = cx;
            foreach (var w in GameAccess.FindAll<Wall>())
            {
                if (w == null || w._damageable == null || w._damageable.isDead)
                    continue;
                var wx = w.transform.position.x;
                _wallMin = Mathf.Min(_wallMin, wx);
                _wallMax = Mathf.Max(_wallMax, wx);
            }
        }

        private static bool InsideWalls(float x) => x >= _wallMin && x <= _wallMax;

        // ───────────── after a load ─────────────

        /// <summary>
        /// The game save keeps the knights' coins but not which ones hold special coins: units whose saved coins are above their normal
        /// cap get them first (that many over the cap), the rest go one by one to knights before squires, nearest the castle first.
        /// </summary>
        private static void RestoreHeld()
        {
            var run = RunManager.Run;
            Held.Clear();
            var want = run.HarvestHeld.GetValueOrDefault(LandKey);
            if (want <= 0)
                return;
            var castle = GameAccess.Kingdom?.castle;
            var cx = castle != null ? castle.transform.position.x : 0f;
            var units = GameAccess.FindAll<Knight>().Where(k => k != null && k.gameObject.activeInHierarchy && k.Wallet != null)
                .OrderBy(k => k._needsArmor).ThenBy(k => Mathf.Abs(k.transform.position.x - cx)).ToList();
            var left = want;
            foreach (var k in units)
            {
                var over = k.Wallet.Coins - k.Wallet.TotalCapacity;
                if (over <= 0 || left <= 0)
                    continue;
                var n = Math.Min(left, (over + CapPerCoin - 1) / CapPerCoin);
                Held[k.Pointer] = n;
                left -= n;
            }
            for (var i = 0; left > 0 && units.Count > 0; i++, left--)
            {
                var k = units[i % units.Count];
                Held[k.Pointer] = HeldBy(k) + 1;
            }
            if (left > 0)
            {
                run.HarvestHeld[LandKey] = want - left;
                RunManager.MarkDirty();
            }
            var s = RunManager.Stats;
            foreach (var k in units)
                if (HeldBy(k) > 0)
                    StatApplier.ApplyKnight(k, s, false);
            RogueLog.Info($"[bond] harvest restore after load: land {LandKey} held {want} -> " +
                          string.Join(", ", units.Where(k => HeldBy(k) > 0).Select(k => $"{k.name}@{k.transform.position.x:0} x{HeldBy(k)} cap {k.Wallet.TotalCapacity}")) +
                          (left > 0 ? $" ({left} dropped: no knight or squire on this land)" : ""));
        }

        private static void RespawnGround()
        {
            var run = RunManager.Run;
            var land = GameAccess.CurrentLand;
            var records = run.HarvestGround.Where(r => r.Land == land).ToList();
            foreach (var r in records)
                if (Items.All(it => it.Record != r))
                    SpawnCoin(r.X, "restored after load", r);
            if (records.Count > 0)
                RogueLog.Info($"[bond] harvest: {records.Count} special coin(s) on the ground restored on land {land}");
        }

        // ───────────── text ─────────────

        public static string Describe()
        {
            var run = RunManager.Run;
            var held = run != null ? run.HarvestHeld.GetValueOrDefault(LandKey) : 0;
            return $"harvest tier={Tier} ground={Items.Count} heldHere={held} live={Held.Values.Sum()} " +
                   string.Join(",", Items.Select(it => $"#{it.Id}@{(it.Go != null ? it.Go.transform.position.x : 0f):0}->{(it.Assigned != null ? it.Assigned.name : "-")}"));
        }

        public static string LiveText(RunState run, int tier)
        {
            if (tier < 2)
                return null;
            return $"本岛：骑士/侍从持有特殊金币 {run.HarvestHeld.GetValueOrDefault(LandKey)} 枚，地上待捡 {Items.Count} 枚";
        }
    }
}
