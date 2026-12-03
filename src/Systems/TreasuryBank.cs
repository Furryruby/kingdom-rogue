using System;
using KingdomRogue.Core;
using KingdomRogue.Run;
using UnityEngine;

namespace KingdomRogue.Systems
{
    /// <summary>
    /// K26 国库 = the castle's vanilla banker. The deposit is Banker._wallet (coins he picked up and has not dropped off yet) plus
    /// Banker._stashedCoins; vanilla Banker.Payout pays the monarch from the wallet first, then from the stash (each stash coin also calls
    /// Castle.SetStash for the coin pile), and Banker.HandleOnDayStart adds its own interest on the stash. The mod only adds coins to the
    /// stash; without a banker on the island they wait in <see cref="RunState.TreasuryPending"/> and move over once one shows up.
    /// </summary>
    internal static class TreasuryBank
    {
        private static Banker _banker;
        private static float _nextScan;

        /// <summary>调试：当作岛上没有银行家，让利息先记在待转入。</summary>
        public static bool DebugIgnoreBanker;

        private static RunState Run => RunManager.Run;

        /// <summary>Coins held by the banker (wallet + stash); 0 without a banker.</summary>
        public static int Deposit
        {
            get
            {
                var b = Banker;
                if (b == null)
                    return 0;
                try { return Math.Max(0, b._stashedCoins) + (b._wallet != null ? b._wallet.Coins : 0); }
                catch { return 0; }
            }
        }

        /// <summary>Interest booked while there was no banker yet.</summary>
        public static int Pending => RunManager.HasRun ? Math.Max(0, Run.TreasuryPending) : 0;

        /// <summary>Everything the treasury holds: banker deposit + pending.</summary>
        public static int Balance => Deposit + Pending;

        /// <summary>
        /// Takes <paramref name="amount"/> coins out of the treasury (pending first, then the banker's stash, then his wallet).
        /// All or nothing: false (and nothing taken) when the balance is short or this machine has no world authority.
        /// </summary>
        public static bool TrySpend(int amount)
        {
            if (amount <= 0)
                return true;
            if (!RunManager.HasRun || !GameAccess.HasAuthority || Balance < amount)
                return false;
            var left = amount;
            var fromPending = Math.Min(left, Pending);
            Run.TreasuryPending -= fromPending;
            left -= fromPending;
            var b = Banker;
            var fromStash = 0;
            var fromWallet = 0;
            try
            {
                if (left > 0 && b != null)
                {
                    fromStash = Math.Min(left, Math.Max(0, b._stashedCoins));
                    b._stashedCoins -= fromStash;
                    left -= fromStash;
                    if (left > 0 && b._wallet != null)
                    {
                        fromWallet = Math.Min(left, b._wallet.Coins);
                        b._wallet.Coins -= fromWallet;
                        left -= fromWallet;
                    }
                    if (fromStash > 0)
                        SyncPile(b);
                }
            }
            catch (Exception ex) { RogueLog.Warn("[bank] TrySpend: " + ex.Message); }
            RunManager.MarkDirty();
            RogueLog.Info($"[bank] spend {amount - left}/{amount} (pending -{fromPending}, stash -{fromStash}, banker wallet -{fromWallet}) -> balance {Balance}");
            return left == 0;
        }

        /// <summary>K26: the dawn interest goes to the banker, or waits as pending while the island has none.</summary>
        public static void AddInterest(int amount)
        {
            if (amount <= 0 || !RunManager.HasRun)
                return;
            var b = GameAccess.HasAuthority ? _banker = Find() : null;
            if (b != null)
            {
                try
                {
                    b._stashedCoins += amount;
                    SyncPile(b);
                }
                catch (Exception ex)
                {
                    RogueLog.Warn("[bank] banker deposit failed, kept as pending: " + ex.Message);
                    b = null;
                }
            }
            if (b == null)
                Run.TreasuryPending += amount;
            RunManager.MarkDirty();
            RogueLog.Info($"[bank] interest +{amount} -> {(b != null ? "banker" : "pending")} (pending {Pending}, banker stash {StashNow()})");
        }

        public static void Forget() => _banker = null;

        /// <summary>调试：马上再找一次银行家，把待转入的利息存进去。</summary>
        public static void DebugRevertDeposit(int amount)
        {
            if (amount <= 0)
                return;
            var b = Find();
            if (b == null)
                return;
            try
            {
                b._stashedCoins = Math.Max(0, b._stashedCoins - amount);
                SyncPile(b);
            }
            catch (Exception ex) { RogueLog.Warn("[bank] revert: " + ex.Message); }
        }

        public static void DebugFlushPending()
        {
            _nextScan = 0f;
            _banker = null;
            Tick();
        }

        /// <summary>Moves pending interest onto the banker. The scene is searched only until the first banker is found.</summary>
        public static void Tick()
        {
            if (!RunManager.HasRun || !GameAccess.IsPlaying)
                return;
            if (_banker == null)
            {
                if (Run.TreasuryPending <= 0 || Time.time < _nextScan)
                    return;
                _nextScan = Time.time + 10f;
                _banker = Find();
            }
            if (Run.TreasuryPending <= 0 || _banker == null || !GameAccess.HasAuthority)
                return;
            var n = Run.TreasuryPending;
            try
            {
                _banker._stashedCoins += n;
                Run.TreasuryPending = 0;
                SyncPile(_banker);
                RunManager.MarkDirty();
                RogueLog.Info($"[bank] banker found: pending +{n} -> banker stash {_banker._stashedCoins}");
                RunManager.Push($"国库：{n} 枚待转入的利息已存进银行家", RunManager.SchoolColor(Data.School.Treasury), 6f);
            }
            catch (Exception ex) { RogueLog.Warn("[bank] pending transfer failed: " + ex.Message); }
        }

        /// <summary>HUD text, shown once the royal bank is owned or something is pending; null otherwise.</summary>
        public static string HudText()
        {
            if (!RunManager.HasRun || (RunManager.Stats.InterestPct <= 0f && Pending <= 0))
                return null;
            var pending = Pending;
            return Banker != null
                ? $"国库 {Deposit}" + (pending > 0 ? $"（待转入 {pending}）" : "")
                : $"国库 待转入 {pending}（暂无银行家）";
        }

        public static string DetailLine()
        {
            var b = Banker;
            var where = b != null ? $"存款 {Deposit} 枚（存箱 {StashNow()}，银行家手上 {Deposit - StashNow()}）" : "本岛还没有银行家";
            return $"<b>国库（银行家）</b>：{where}　待转入 {Pending} 枚" +
                   "　<color=#9E9E9E>皇家银行的利息存进银行家；按原版方式取回（钱袋少于 39 枚时到城堡附近，银行家分次把存款还给君主）</color>";
        }

        public static string Dump() => $"[bank] banker={(Banker != null ? "yes" : "none")} stash={StashNow()} deposit={Deposit} pending={Pending}";

        private static Banker Banker
        {
            get
            {
                if (_banker != null)
                    return _banker;
                if (Time.time < _nextScan)
                    return null;
                return _banker = Find();
            }
        }

        private static int StashNow()
        {
            try { return Banker != null ? Banker._stashedCoins : 0; }
            catch { return 0; }
        }

        private static Banker Find()
        {
            if (DebugIgnoreBanker)
                return null;
            foreach (var b in GameAccess.FindAll<Banker>(true))
                if (b != null)
                    return b;
            return null;
        }

        /// <summary>The coin pile on the castle follows the stash (vanilla calls Castle.SetStash after every stash change).</summary>
        private static void SyncPile(Banker b)
        {
            try { GameAccess.Kingdom?.castle?.SetStash(b._stashedCoins); }
            catch (Exception ex) { RogueLog.Debug("[bank] Castle.SetStash: " + ex.Message); }
        }
    }
}
