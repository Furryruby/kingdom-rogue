using System;
using KingdomRogue.Core;
using KingdomRogue.Data;
using KingdomRogue.Run;
using UnityEngine;

namespace KingdomRogue.Systems
{
    /// <summary>Building-branch effects that drive vanilla systems: tech age, statue blessings, castle-driven upgrades.</summary>
    internal static class TechUnlocker
    {
        private static int _appliedLand = int.MinValue;

        public static void Tick()
        {
            if (!GameAccess.IsPlaying || !RunManager.HasRun)
                return;
            var land = GameAccess.CurrentLand;
            if (land == _appliedLand || GameAccess.Kingdom == null)
                return;
            _appliedLand = land;
            ApplyNow();
            ApplyBlessings();
        }

        public static void ApplyNow()
        {
            var kingdom = GameAccess.Kingdom;
            var s = RunManager.Stats;
            if (kingdom == null || (!s.StoneTech && !s.IronTech))
                return;
            try
            {
                if (s.StoneTech || s.IronTech)
                    kingdom.StoneBuildingUnlocked = true;
                if (s.IronTech)
                    kingdom.IronBuildingUnlocked = true;
                kingdom.SetMinimumTechAge(s.IronTech ? TechnologyAge.Iron : TechnologyAge.Stone);
                RogueLog.Info($"Tech applied: stone={kingdom.StoneBuildingUnlocked} iron={kingdom.IronBuildingUnlocked}");
            }
            catch (Exception ex)
            {
                RogueLog.Warn("Tech unlock failed: " + ex.Message);
            }
        }

        public static void ApplyBlessings()
        {
            var kingdom = GameAccess.Kingdom;
            var s = RunManager.Stats;
            if (kingdom == null)
                return;
            Bless(kingdom, s.BlessArcher, Statue.Deity.Archer);
            Bless(kingdom, s.BlessKnight, Statue.Deity.Knight);
            Bless(kingdom, s.BlessWorker, Statue.Deity.Worker);
            Bless(kingdom, s.BlessFarmer, Statue.Deity.Farmer);
        }

        private static void Bless(Kingdom kingdom, bool enabled, Statue.Deity deity)
        {
            if (!enabled)
                return;
            try
            {
                kingdom.ActivateStatueBuffForCollection(deity);
                RogueLog.Info($"Blessing {deity} applied");
            }
            catch (Exception ex) { RogueLog.Warn($"Blessing {deity} failed: {ex.Message}"); }
        }

        private static int WallCap(Kingdom k) => k.IronBuildingUnlocked ? 5 : k.StoneBuildingUnlocked ? 3 : 1;
        private static int TowerCap(Kingdom k) => k.IronBuildingUnlocked ? 6 : k.StoneBuildingUnlocked ? 4 : 1;

        public static void FortifyAll()
        {
            var kingdom = GameAccess.Kingdom;
            var castle = kingdom?.castle;
            if (castle == null)
            {
                RunManager.Push("城防加固失败：还没有城堡", Color.red);
                return;
            }

            var wallLevel = -1;
            foreach (var w in GameAccess.FindAll<Wall>())
                if (w != null)
                    wallLevel = Mathf.Max(wallLevel, w.level);
            var towerLevel = -1;
            foreach (var t in GameAccess.FindAll<Tower>())
                if (t != null)
                    towerLevel = Mathf.Max(towerLevel, t.level);

            var wallTarget = Mathf.Min(WallCap(kingdom), Mathf.Max(1, wallLevel + 1));
            var towerTarget = Mathf.Min(TowerCap(kingdom), Mathf.Max(1, towerLevel + 1));
            var parts = new System.Collections.Generic.List<string>();
            try
            {
                if (wallTarget > wallLevel)
                {
                    castle.UpgradeWallsOrWrecks(9999f, wallTarget);
                    parts.Add($"城墙 → Lv{wallTarget}");
                }
            }
            catch (Exception ex) { RogueLog.Warn("UpgradeWallsOrWrecks failed: " + ex.Message); }
            try
            {
                if (towerLevel >= 0 && towerTarget > towerLevel)
                {
                    castle.UpgradeTowers(9999f, towerTarget);
                    parts.Add($"箭塔 → Lv{towerTarget}");
                }
            }
            catch (Exception ex) { RogueLog.Warn("UpgradeTowers failed: " + ex.Message); }
            RogueLog.Info($"Fortify: walls {wallLevel}->{wallTarget}, towers {towerLevel}->{towerTarget}, done=[{string.Join(",", parts)}]");

            if (parts.Count > 0)
                RunManager.Push("城防加固：" + string.Join("，", parts), RunManager.SchoolColor(School.Bulwark));
            else
            {
                RunManager.Push("城防已达当前科技上限，返还 6 枚金币", RunManager.SchoolColor(School.Bulwark));
                GameAccess.GiveCoins(GameAccess.MainPlayer(), 6);
            }
        }
    }
}
