using System;
using System.Reflection;
using BepInEx;
using BepInEx.Configuration;
using BepInEx.Unity.IL2CPP;
using HarmonyLib;
using KingdomRogue.Core;
using KingdomRogue.Systems;
using KingdomRogue.UI;
using UnityEngine;

namespace KingdomRogue
{
    [BepInPlugin(Guid, "KingdomRogue", Version)]
    public class Plugin : BasePlugin
    {
        public const string Guid = "com.mod.kingdomrogue";
        public const string Version = "0.1.0";

        internal static ConfigEntry<int> StartingDrafts;
        internal static ConfigEntry<int> DraftEveryNDawns;
        internal static ConfigEntry<float> StructureScale;
        internal static ConfigEntry<float> StructureZ;
        internal static ConfigEntry<float> StructureYOffset;
        internal static ConfigEntry<int> StructureSortingOffset;
        internal static ConfigEntry<float> UiScale;
        internal static ConfigEntry<bool> DebugHotkeys;
        internal static ConfigEntry<float> TestArcherDamageMult;
        internal static ConfigEntry<bool> LogDamage;
        internal static ConfigEntry<string> OfferCards;
        internal static ConfigEntry<float> TeleportX;
        internal static ConfigFile Cfg;

        private Harmony _harmony;

        public override void Load()
        {
            RogueLog.Init(Log);
            StartingDrafts = Config.Bind("Run", "StartingDrafts", 1, "新一局开始时获得的抽卡次数");
            DraftEveryNDawns = Config.Bind("Run", "DraftEveryNDawns", 1, "每隔几个黎明获得一次抽卡");
            StructureScale = Config.Bind("Visual", "StructureScale", 1f, "特殊建筑的显示缩放");
            StructureZ = Config.Bind("Visual", "StructureDepth", 0.5f, "特殊建筑相对君主的 Z 深度（越大越靠后）");
            StructureYOffset = Config.Bind("Visual", "StructureYOffset", 0f, "特殊建筑的高度偏移（浮空调负，陷地调正）");
            StructureSortingOffset = Config.Bind("Visual", "StructureSortingOffset", 0, "特殊建筑的渲染层级偏移（被场景挡住调大，挡住单位调小）");
            UiScale = Config.Bind("Visual", "UiScale", 1f, "界面缩放（在 1080p 基础上）");
            DebugHotkeys = Config.Bind("Debug", "DebugHotkeys", false, "启用调试热键：F8 额外抽卡，Shift+F8 额外一份恶魔契约，F10 在君主身旁生成弓箭手，F11 在君主脚下放烽火台，F5 只给已解锁的融合/王卡，F9 给出 OfferCards 里的卡，Shift+F9 立即触发鹿群迁徙，Ctrl+F9 重置本局");
            TestArcherDamageMult = Config.Bind("Test", "ArcherDamageMultiplier", 1f, "弓箭伤害的固定倍率，独立于抽卡（3 = +200%）");
            LogDamage = Config.Bind("Debug", "LogDamage", false, "记录我方对敌人/野生动物造成的每次伤害");
            OfferCards = Config.Bind("Debug", "OfferCards", "", "按 F9 时重新读取本项，并把这些卡牌 id（逗号分隔）直接放进选项，无视前置规则");
            TeleportX = Config.Bind("Debug", "TeleportX", 0f, "按 Ctrl+F8 时重新读取本项，并把君主传送到该 x 坐标（Shift+F11 的价格日志里有各建筑的 x）");
            Cfg = Config;
            RogueLog.Verbose = Config.Bind("Debug", "VerboseLogging", false, "输出详细日志").Value;

            RegisterTypeInIl2Cpp.RegisterAssembly(Assembly.GetExecutingAssembly());

            _harmony = new Harmony(Guid);
            TryPatch("Economy", () => EconomyEffects.Patch(_harmony));
            TryPatch("Damage", () => DamageHooks.Patch(_harmony));
            TryPatch("Prices", () => StatApplier.Patch(_harmony));
            TryPatch("Game", () => GamePatches.Patch(_harmony));
            TryPatch("Voyage", () => VoyageEffects.Patch(_harmony));

            var go = new GameObject("KingdomRogue");
            UnityEngine.Object.DontDestroyOnLoad(go);
            go.hideFlags = HideFlags.HideAndDontSave;
            go.AddComponent<RogueDriver>();

            Log.LogInfo($"=== KingdomRogue v{Version} loaded ===");
        }

        private void TryPatch(string name, Action patch)
        {
            try
            {
                patch();
                Log.LogInfo($"[OK] {name} patches");
            }
            catch (Exception ex)
            {
                Log.LogError($"[FAIL] {name} patches: {ex}");
            }
        }

        public override bool Unload()
        {
            _harmony?.UnpatchSelf();
            return true;
        }
    }
}
