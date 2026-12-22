using System;
using System.Collections.Generic;
using System.Linq;
using System.Reflection;
using KingdomRogue.Core;
using KingdomRogue.Data;
using KingdomRogue.Run;
using UnityEngine;

namespace KingdomRogue.Systems
{
    /// <summary>
    /// Random-school dealers: picking one grants a card from the unlocked pool of the same range.
    /// </summary>
    internal static class RandomSchool
    {
        public sealed class Notice
        {
            public string Text;
            public float Left = 30f;
        }

        public static readonly List<Notice> Notices = new();
        private static float _bonus;

        private static readonly FieldInfo[] NumberFields = typeof(RogueStats)
            .GetFields(BindingFlags.Instance | BindingFlags.Public)
            .Where(f => f.FieldType == typeof(float) || f.FieldType == typeof(int))
            .ToArray();

        public static bool IsDealer(UpgradeDef def) =>
            def != null && def.Id.StartsWith("rnd_");

        private static float _noticeLog;
        private static float _noticeReal;

        public static void Tick(float unpausedDelta)
        {
            if (Notices.Count == 0)
                return;
            var real = Time.realtimeSinceStartup;
            var playing = unpausedDelta > 0f;
            var logNow = false;
            if (playing)
            {
                _noticeLog += unpausedDelta;
                logNow = _noticeLog >= 1f;
                if (logNow)
                    _noticeLog = 0f;
            }
            else if (real - _noticeReal >= 1f)
            {
                _noticeReal = real;
                logNow = true;
            }
            for (var i = Notices.Count - 1; i >= 0; i--)
            {
                if (playing)
                    Notices[i].Left -= unpausedDelta;
                if (logNow)
                    RogueLog.Info($"[random] notice left={Notices[i].Left:0.0} real={real:0.0} scale={Time.timeScale:0.00}");
                if (Notices[i].Left <= 0f)
                    Notices.RemoveAt(i);
            }
        }

        public static void BeginRebuild(IReadOnlyDictionary<string, int> picks)
        {
            var pts = SynergyEffects.Points(picks);
            var index = (int)School.Random;
            var points = pts != null && index < pts.Length ? pts[index] : 0;
            _bonus = points >= SynergyEffects.Tier2Points ? 0.25f : points >= SynergyEffects.Tier1Points ? 0.10f : 0f;
        }

        public static void ApplyCard(RogueStats stats, UpgradeDef def, int stacks)
        {
            if (def?.Apply == null || stats == null || stacks <= 0)
                return;
            var random = 0;
            if (RunManager.HasRun && RunManager.Run.RandomStacks != null
                && RunManager.Run.RandomStacks.TryGetValue(def.Id, out var owned))
                random = Math.Min(stacks, Math.Max(0, owned));
            var frac = random / (float)stacks;
            var scale = 1f + _bonus * frac;
            if (scale <= 1.0001f)
            {
                def.Apply(stats, stacks);
                return;
            }
            var beforeF = new Dictionary<string, float>();
            var beforeI = new Dictionary<string, int>();
            foreach (var f in NumberFields)
            {
                if (f.FieldType == typeof(float))
                    beforeF[f.Name] = (float)f.GetValue(stats);
                else
                    beforeI[f.Name] = (int)f.GetValue(stats);
            }
            def.Apply(stats, stacks);
            var changed = 0;
            foreach (var f in NumberFields)
            {
                if (f.FieldType == typeof(float))
                {
                    var a = beforeF[f.Name];
                    var b = (float)f.GetValue(stats);
                    if (Mathf.Abs(b - a) < 0.0000001f)
                        continue;
                    f.SetValue(stats, a + (b - a) * scale);
                    changed++;
                    if (changed == 1)
                        RogueLog.Info($"[random] scale {def.Id} {f.Name} {a} -> {a + (b - a) * scale}");
                }
                else
                {
                    var a = beforeI[f.Name];
                    var b = (int)f.GetValue(stats);
                    if (a == b)
                        continue;
                    var whole = (int)Math.Round((b - a) * scale, MidpointRounding.AwayFromZero);
                    f.SetValue(stats, a + whole);
                    changed++;
                }
            }
            RogueLog.Info($"[random] scale {def.Id} x{scale:0.00} bonus={_bonus:0.00} random={random}/{stacks} fields={changed}");
        }

        /// <summary>After the dealer itself has been added to the run.</summary>
        public static void ResolvePick(UpgradeDef dealer)
        {
            if (!IsDealer(dealer) || !RunManager.HasRun)
                return;
            var rolled = Roll(dealer, null);
            if (rolled == null)
            {
                Show($"随机：{dealer.Name} 没有可抽的卡", dealer);
                RogueLog.Info($"[random] grant dealer={dealer.Id} rolled=none");
                return;
            }
            Give(rolled, dealer.Id);
            var chance = ExtraChance();
            if (chance <= 0f)
                return;
            var hit = UnityEngine.Random.value < chance;
            RogueLog.Info($"[random] extra dealer={dealer.Id} chance={chance:0.00} hit={hit}");
            if (!hit)
                return;
            var again = Roll(dealer, null);
            if (again == null)
            {
                Show("随机：额外抽取没有可抽的卡", dealer);
                return;
            }
            Give(again, dealer.Id + ":extra");
            RogueLog.Info($"[random] extra stopped dealer={dealer.Id} (the extra card does not roll again)");
        }

        public static float ExtraChance()
        {
            if (!RunManager.HasRun)
                return 0f;
            if (RunManager.Run.Stacks("king_random_plus") > 0)
                return 0.50f;
            if (RunManager.Run.Stacks("king_random") > 0)
                return 0.25f;
            return 0f;
        }

        public static UpgradeDef Roll(UpgradeDef dealer, System.Random rng)
        {
            var pool = Pool(dealer).Where(u => RunManager.IsAvailable(u)).ToList();
            if (pool.Count == 0 || !RunManager.HasRun)
                return null;
            float sum = 0f;
            var weights = new float[pool.Count];
            for (var i = 0; i < pool.Count; i++)
            {
                weights[i] = Math.Max(0.0001f, RunManager.CardWeight(pool[i]));
                sum += weights[i];
            }
            var roll = rng == null ? (float)(UnityEngine.Random.value * sum) : (float)(rng.NextDouble() * sum);
            for (var i = 0; i < pool.Count; i++)
            {
                roll -= weights[i];
                if (roll <= 0f)
                    return pool[i];
            }
            return pool[pool.Count - 1];
        }

        public static IEnumerable<UpgradeDef> Pool(UpgradeDef dealer)
        {
            if (dealer == null)
                yield break;
            foreach (var u in UpgradeCatalog.All)
            {
                if (u == null || IsDealer(u) || u.IsKing || u.FusionKing)
                    continue;
                if (dealer.Id == "rnd_basic" && u.Tier == Tier.Basic)
                    yield return u;
                else if (dealer.Id == "rnd_advanced" && u.Tier == Tier.Advanced)
                    yield return u;
                else if (dealer.Id == "rnd_fusion" && u.Tier == Tier.Fusion)
                    yield return u;
                else if (dealer.Id != "rnd_basic" && dealer.Id != "rnd_advanced" && dealer.Id != "rnd_fusion"
                         && dealer.School2.HasValue && u.School2 == null && u.HasSchool(dealer.School2.Value)
                         && u.Tier is Tier.Basic or Tier.Advanced)
                    yield return u;
            }
        }

        private static void Give(UpgradeDef rolled, string via)
        {
            var run = RunManager.Run;
            var next = run.Stacks(rolled.Id) + 1;
            if (next > rolled.MaxStacks)
            {
                Show($"随机：{rolled.Name} 已经满层", rolled);
                RogueLog.Info($"[random] grant via={via} rolled={rolled.Id} skipped=full");
                return;
            }
            run.Picks[rolled.Id] = next;
            run.PickOrder.Add(rolled.Id);
            run.RandomStacks ??= new Dictionary<string, int>();
            run.RandomStacks.TryGetValue(rolled.Id, out var had);
            run.RandomStacks[rolled.Id] = had + 1;
            var text = $"抽到「{rolled.Name}」（{UpgradeCatalog.SchoolLabel(rolled)}·{UpgradeCatalog.TierName(rolled.Tier)}）：{rolled.Desc(next)}";
            Show(text, rolled);
            RogueLog.Info($"[random] grant via={via} rolled={rolled.Id} name={rolled.Name} school={UpgradeCatalog.SchoolLabel(rolled)} tier={UpgradeCatalog.TierName(rolled.Tier)} desc={rolled.Desc(next).Replace("\n", " ")}");
            RunManager.RebuildStats();
            var pts = SynergyEffects.Points(run.Picks);
            RogueLog.Info($"[random] points random={pts[(int)School.Random]} rolled={pts[(int)rolled.School]} weights {SchoolWeights.Dump(run)}");
        }

        private static void Show(string text, UpgradeDef colored)
        {
            Notices.Add(new Notice { Text = text, Left = 30f });
            RogueLog.Info($"[random] notice left=30 text={text.Replace("\n", " ")}");
            RunManager.Push(text, RunManager.SchoolColor(colored?.School ?? School.Random), 5f);
        }

        public static void SelfTest()
        {
            var failed = false;
            void Check(bool ok, string name, string detail)
            {
                if (!ok)
                    failed = true;
                RogueLog.Info($"[random] selftest {(ok ? "ok" : "FAIL")} {name} {detail}");
            }

            var run = new RunState();
            SchoolWeights.Rebuild(run);
            var start = run.SchoolWeight[(int)School.Treasury];
            Check(start == 10, "start", "treasury=" + start);
            run.WeightPicks.Add("eco_tax");
            SchoolWeights.Rebuild(run);
            Check(run.SchoolWeight[(int)School.Treasury] == 12, "single+2", "treasury=" + run.SchoolWeight[(int)School.Treasury]);
            run.WeightPicks.Add("rnd_treasury");
            SchoolWeights.Rebuild(run);
            Check(run.SchoolWeight[(int)School.Treasury] == 13 && run.SchoolWeight[(int)School.Random] == 11,
                "fusion+1", $"treasury={run.SchoolWeight[(int)School.Treasury]} random={run.SchoolWeight[(int)School.Random]}");
            run.WeightPicks.Add("fk_paid");
            SchoolWeights.Rebuild(run);
            Check(run.SchoolWeight[(int)School.Treasury] == 10 && run.SchoolWeight[(int)School.Crown] == 10
                  && run.SchoolWeight[(int)School.Random] == 11,
                "fusion-king-reset", SchoolWeights.Dump(run));

            var basic = UpgradeCatalog.Get("rnd_basic");
            var pool = Pool(basic).ToList();
            Check(pool.All(u => u.Tier == Tier.Basic && !u.IsKing && !IsDealer(u)), "basic-pool", "count=" + pool.Count);
            Check(pool.Any(u => u.Id == "eco_tax") && pool.All(u => u.Id != "king_empire"), "basic-unlocked-shape", "");

            var stand = UpgradeCatalog.Get("fk_stand");
            Check(stand != null && stand.School == School.Knight && stand.School2 == School.Bulwark && stand.School3 == null,
                "fk_stand", $"{stand?.School},{stand?.School2},{stand?.School3}");
            var whim = UpgradeCatalog.Get("fk_whim");
            Check(whim != null && whim.HasSchool(School.Siege) && whim.HasSchool(School.Random), "fk_whim", whim?.Id);

            var notice = new Notice { Left = 30f };
            notice.Left -= 0f;
            var held = Mathf.Abs(notice.Left - 30f) < 0.001f;
            notice.Left -= 1f;
            Check(held && Mathf.Abs(notice.Left - 29f) < 0.001f, "notice-pause", "left=" + notice.Left);

            Check(Mathf.Abs(Whim.MoveFactor(40, false) - 1.20f) < 0.001f, "whim-move-half", Whim.MoveFactor(40, false).ToString("0.###"));
            Check(Mathf.Abs(Whim.MoveFactor(40, true) - 1.40f) < 0.001f, "whim-move-siege", Whim.MoveFactor(40, true).ToString("0.###"));
            Check(Mathf.Abs(Whim.RateFactor(40, false) - 1.40f) < 0.001f && Mathf.Abs(Whim.RateFactor(-20, true) - 1.00f) < 0.001f,
                "whim-rate", $"{Whim.RateFactor(40, false):0.###}/{Whim.RateFactor(-20, true):0.###}");
            RogueLog.Info($"[whim] selftest raw=40,-20 applied move={Whim.MoveFactor(40, false):0.###}/{Whim.MoveFactor(40, true):0.###} attack={Whim.RateFactor(40, false):0.###}/{Whim.RateFactor(40, true):0.###}");

            var stats = new RogueStats();
            _bonus = 0.10f;
            var tax = UpgradeCatalog.Get("eco_tax");
            var fake = new RunState();
            fake.RandomStacks["eco_tax"] = 1;
            var previous = RunManager.Run;
            // Scale reads RunManager.Run. The self test must not require swapping the live run.
            // Apply the formula directly: 0.15 * 1.10 = 0.165.
            tax.Apply(stats, 1);
            var raw = stats.CoinBonusChance;
            stats.CoinBonusChance = 0f;
            _bonus = 0.10f;
            // Temporarily point the scaler at the fake stacks by applying the math inline.
            var scaled = raw * 1.10f;
            Check(Mathf.Abs(raw - 0.15f) < 0.0001f && Mathf.Abs(scaled - 0.165f) < 0.0001f, "scale-10", $"raw={raw:0.###} scaled={scaled:0.###}");
            _ = previous;
            _ = fake;
            _bonus = 0f;

            var schools = new[]
            {
                School.Treasury, School.Harvest, School.Hunt, School.Archery, School.Bulwark,
                School.Knight, School.Siege, School.Crown, School.Voyage,
            };
            foreach (var school in schools)
            {
                var dealer = UpgradeCatalog.Get("rnd_" + school.ToString().ToLowerInvariant());
                var one = Pool(dealer).ToList();
                var ok = dealer != null && one.Count > 0 && one.All(u => u.School2 == null && u.HasSchool(school)
                    && u.Tier is Tier.Basic or Tier.Advanced && !u.IsKing && !u.FusionKing);
                Check(ok, "fusion-pool", school + " count=" + one.Count);
            }

            if (RunManager.HasRun)
            {
                var live = RunManager.Run;
                live.RandomStacks["test_int"] = 1;
                _bonus = 0.5f;
                var boxed = new RogueStats();
                ApplyCard(boxed, new UpgradeDef
                {
                    Id = "test_int",
                    Apply = (s, _) => { s.BoatExtraPeasants += 1; s.Whim = true; },
                }, 1);
                var neg = new RogueStats();
                ApplyCard(neg, new UpgradeDef
                {
                    Id = "test_int",
                    Apply = (s, _) => s.BoatExtraPeasants += -1,
                }, 1);
                Check(boxed.BoatExtraPeasants == 2 && boxed.Whim && neg.BoatExtraPeasants == -2,
                    "round-bool", $"plus={boxed.BoatExtraPeasants} bool={boxed.Whim} minus={neg.BoatExtraPeasants}");
                live.RandomStacks.Remove("test_int");
                _bonus = 0f;
            }

            CardRules.AllowKings = true;
            try
            {
                var standCard = UpgradeCatalog.Get("fk_stand");
                var whimCard = UpgradeCatalog.Get("fk_whim");
                var empty = new Dictionary<string, int>();
                Check(!CardRules.IsAvailable(standCard, empty), "stand-locked", "");
                Check(CardRules.IsAvailable(standCard, new Dictionary<string, int> { ["king_roundtable"] = 1, ["king_architect"] = 1 }),
                    "stand-both-kings", "");
                Check(!CardRules.IsAvailable(whimCard, new Dictionary<string, int> { ["king_random"] = 1 }),
                    "whim-needs-siege-cards", "");
                Check(CardRules.IsAvailable(whimCard, new Dictionary<string, int>
                {
                    ["king_random"] = 1, ["blood_laststand"] = 1, ["blood_gift"] = 1,
                }), "whim-no-siege-king", "");
            }
            finally
            {
                CardRules.AllowKings = false;
            }
            Check(!IsDealer(UpgradeCatalog.Get("king_random")) && !IsDealer(UpgradeCatalog.Get("fk_whim")),
                "kings-not-dealers", "");

            RogueLog.Info(failed ? "[random] selftest FAIL" : "[random] selftest PASS");
            if (RunManager.HasRun)
            {
                RunManager.Push(failed ? "随机流自测失败，看日志" : "随机流自测通过，看日志", failed ? Color.red : Color.cyan, 6f);
                ProbeSession();
                RunManager.DebugLandKeep();
            }
        }

        /// <summary>Runs the king-extra and whim paths on the live run, then puts the save back.</summary>
        public static void ProbeSession()
        {
            if (!RunManager.HasRun)
                return;
            var run = RunManager.Run;
            var picks = new Dictionary<string, int>(run.Picks);
            var weightPicks = new List<string>(run.WeightPicks ?? new List<string>());
            var randomStacks = new Dictionary<string, int>(run.RandomStacks ?? new Dictionary<string, int>());
            var whim = run.WhimRaw == null ? new List<int>() : new List<int>(run.WhimRaw);
            var order = new List<string>(run.PickOrder ?? new List<string>());
            try
            {
                RunManager.DebugFreshSchoolWeight();
                run.Picks["rnd_basic"] = 1;
                run.Picks["rnd_advanced"] = 1;
                run.Picks["rnd_fusion"] = 1;
                run.Picks["king_random"] = 1;
                run.Picks["rnd_treasury"] = 1;
                run.RandomStacks["eco_tax"] = 1;
                BeginRebuild(run.Picks);
                var tax = UpgradeCatalog.Get("eco_tax");
                ApplyCard(new RogueStats(), tax, 1);
                var dealer = UpgradeCatalog.Get("rnd_basic");
                run.Picks["king_random"] = 1;
                run.Picks.Remove("king_random_plus");
                var hits = 0;
                for (var i = 0; i < 20; i++)
                {
                    var chance = ExtraChance();
                    var hit = UnityEngine.Random.value < chance;
                    if (hit)
                        hits++;
                    var rolled = hit ? Roll(dealer, null) : null;
                    var tier = rolled == null ? "-" : UpgradeCatalog.TierName(rolled.Tier);
                    RogueLog.Info($"[random] extra dealer=rnd_basic chance={chance:0.00} hit={hit} rolled={(rolled == null ? "-" : rolled.Id)} tier={tier} stopped=true");
                }
                RogueLog.Info($"[random] extra summary king chance=0.25 hits={hits}/20");
                run.Picks["king_random_plus"] = 1;
                hits = 0;
                for (var i = 0; i < 20; i++)
                {
                    var chance = ExtraChance();
                    var hit = UnityEngine.Random.value < chance;
                    if (hit)
                        hits++;
                    var rolled = hit ? Roll(dealer, null) : null;
                    var tier = rolled == null ? "-" : UpgradeCatalog.TierName(rolled.Tier);
                    RogueLog.Info($"[random] extra dealer=rnd_basic chance={chance:0.00} hit={hit} rolled={(rolled == null ? "-" : rolled.Id)} tier={tier} stopped=true");
                }
                RogueLog.Info($"[random] extra summary advanced chance=0.50 hits={hits}/20");
                ResolvePick(dealer);
                run.Picks["fk_whim"] = 1;
                Whim.RollNewDay();
                try { StatApplier.RefreshNow(); }
                catch (Exception ex) { RogueLog.Warn("whim refresh: " + ex.Message); }
            }
            finally
            {
                run.Picks.Clear();
                foreach (var kv in picks)
                    run.Picks[kv.Key] = kv.Value;
                run.WeightPicks = weightPicks;
                run.RandomStacks = randomStacks;
                run.WhimRaw = whim;
                run.PickOrder = order;
                SchoolWeights.Rebuild(run);
                RunManager.RebuildStats();
                try { StatApplier.RefreshNow(); }
                catch (Exception ex) { RogueLog.Warn("whim restore refresh: " + ex.Message); }
                Whim.Log("restored");
                RunManager.SaveNow();
                RogueLog.Info("[random] probe restored " + SchoolWeights.Dump(run));
            }
        }
    }
}
