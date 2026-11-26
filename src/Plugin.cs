using System;
using System.Reflection;
using BepInEx;
using BepInEx.Configuration;
using BepInEx.Unity.IL2CPP;
using HarmonyLib;
using KingdomRogue.Core;
using KingdomRogue.Run;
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
        // Purse (H2): the main purse has no capacity field in the game (it is physical), so these are tunable until measured in game.
        internal static ConfigEntry<int> PurseRefillTarget;
        internal static ConfigEntry<int> PurseRefillBelow;
        internal static ConfigEntry<int> PurseCapBag;
        internal static ConfigEntry<int> PurseCapHermes;
        internal static ConfigFile Cfg;

        // ───────────── [Difficulty] 难度管理器（docs/难度管理器.md §0 调参入口；15 级表的数值在 Run/DifficultyConfig.cs）─────────────
        internal static ConfigEntry<bool> Practice;
        internal static ConfigEntry<bool> ForceDifficultyOnPeaceful;
        internal static ConfigEntry<float> CountStepMult, HealthStepMult, DamageStepMult, RampStepMult;
        internal static ConfigEntry<float> EnemyHealthMult, EnemyCountMult, EnemyDamageMult;
        internal static ConfigEntry<float> ContractCostMult, ContractGainMult;
        internal static ConfigEntry<float> ExtraWaveMult, ExtraWaveDelay;
        internal static ConfigEntry<bool> LogDifficulty, WinOnAnyGreedDefeat;

        /// <summary>总开关：关闭后 mod 的补丁、每帧系统、界面全部停用（只保留开始菜单上的开关本身）。</summary>
        internal static ConfigEntry<bool> ModEnabled;
        internal static ConfigEntry<bool> GamepadEnabled, GamepadAllowP2, GamepadRumble;
        internal static ConfigEntry<string> GamepadModeButton;

        private static Plugin _instance;
        private Harmony _harmony;
        private bool _patched;

        /// <summary>切换 mod 总开关：写入 cfg，并立即安装/卸载补丁、挂起/恢复本局。</summary>
        internal static void SetModEnabled(bool on)
        {
            if (_instance == null || ModEnabled == null)
                return;
            if (ModEnabled.Value == on && _instance._patched == on)
                return;
            ModEnabled.Value = on;
            try { Cfg?.Save(); } catch (Exception ex) { RogueLog.Warn("保存配置失败: " + ex.Message); }
            if (on)
            {
                _instance.ApplyPatches();
                RunManager.Resume();
            }
            else
            {
                RunManager.Suspend();
                _instance.RemovePatches();
            }
            RogueLog.Info($"Mod switch: {(on ? "ON" : "OFF")}");
        }

        private void ApplyPatches()
        {
            if (_patched)
                return;
            _harmony ??= new Harmony(Guid);
            TryPatch("Economy", () => EconomyEffects.Patch(_harmony));
            TryPatch("Damage", () => DamageHooks.Patch(_harmony));
            TryPatch("Prices", () => StatApplier.Patch(_harmony));
            TryPatch("Game", () => GamePatches.Patch(_harmony));
            TryPatch("Voyage", () => VoyageEffects.Patch(_harmony));
            TryPatch("Hunt", () => HuntEffects.Patch(_harmony));
            TryPatch("Harvest", () => HarvestEffects.Patch(_harmony));
            TryPatch("Synergy", () => SynergyEffects.Patch(_harmony));
            TryPatch("Difficulty", () => DifficultyHooks.Patch(_harmony));
            TryPatch("DraftTriggers", () => DraftTriggers.Patch(_harmony));
            _patched = true;
        }

        private void RemovePatches()
        {
            if (!_patched)
                return;
            try { _harmony?.UnpatchSelf(); }
            catch (Exception ex) { Log.LogError("[FAIL] unpatch: " + ex); }
            _patched = false;
            Log.LogInfo("[OFF] all patches removed");
        }

        public override void Load()
        {
            _instance = this;
            RogueLog.Init(Log);
            ModEnabled = Config.Bind("General", "ModEnabled", true, "mod 总开关：false 时 mod 完全不生效。可在游戏开始菜单左上角点击切换，或按 F4。");
            StartingDrafts = Config.Bind("Run", "StartingDrafts", 1, "新一局开始时获得的抽卡次数");
            DraftEveryNDawns = Config.Bind("Run", "DraftEveryNDawns", 4, "每隔几个黎明获得一次定期抽卡（v3 起默认 4；狂潮之约把这一次变成 2 次）");
            // v3: the old default was 1. A cfg written by an older version still says 1: move it to the new default once.
            var cfgRev = Config.Bind("Run", "ConfigRevision", 0, "内部标记，请勿修改（用于一次性迁移旧配置的默认值）");
            if (cfgRev.Value < 3)
            {
                if (DraftEveryNDawns.Value == 1)
                    DraftEveryNDawns.Value = 4;
                cfgRev.Value = 3;
                Config.Save();
            }
            StructureScale = Config.Bind("Visual", "StructureScale", 1f, "特殊建筑的显示缩放");
            StructureZ = Config.Bind("Visual", "StructureDepth", 0.5f, "特殊建筑相对君主的 Z 深度（越大越靠后）");
            StructureYOffset = Config.Bind("Visual", "StructureYOffset", 0f, "特殊建筑的高度偏移（浮空调负，陷地调正）");
            StructureSortingOffset = Config.Bind("Visual", "StructureSortingOffset", 0, "特殊建筑的渲染层级偏移（被场景挡住调大，挡住单位调小）");
            UiScale = Config.Bind("Visual", "UiScale", 1f, "界面缩放（在 1080p 基础上）");
            DebugHotkeys = Config.Bind("Debug", "DebugHotkeys", false, "启用调试热键（游戏中按 Insert 可随时开关，同时开关 LogDamage）：F8 额外抽卡，Shift+F8 额外一份恶魔契约，F10 在君主身旁生成弓箭手，F11 在君主脚下放烽火台，F5 只给已解锁的融合/王卡，Shift+F5 打开/关闭传承面板，Ctrl+F5 +100 传承点，F9 给出 OfferCards 里的卡，Shift+F9 立即触发兔群繁衍，Alt+F9 立即触发鹿群迁徙（需有鹿数量加成），Ctrl+Shift+F6 模拟 200 次抽卡（含各地图的兵种卡过滤统计），Ctrl+F9 重置本局，Alt+F7 备用钱袋 +50 金币（钱袋 Ⅱ 级起），Alt+F10 立刻给最近的骑士补发流派羁绊小队特殊单位（北欧狂战士 / 其他地图每队 2 或 4 名弓手），Alt+F5 / Alt+Shift+F5 王冠等级 +1 / -1（即时生效），Alt+Ctrl+F5 把生效的难度参数与血月表写入日志，Alt+Ctrl+Shift+F5 解锁全部王冠等级");
            TestArcherDamageMult = Config.Bind("Test", "ArcherDamageMultiplier", 1f, "弓箭伤害的固定倍率，独立于抽卡（3 = +200%）");
            LogDamage = Config.Bind("Debug", "LogDamage", false, "记录我方对敌人/野生动物造成的每次伤害");
            OfferCards = Config.Bind("Debug", "OfferCards", "", "按 F9 时重新读取本项，并把这些卡牌 id（逗号分隔）直接放进选项，无视前置规则");
            TeleportX = Config.Bind("Debug", "TeleportX", 0f, "按 Ctrl+F8 时重新读取本项，并把君主传送到该 x 坐标（Shift+F11 的价格日志里有各建筑的 x）");
            PurseCapBag = Config.Bind("Purse", "MainCapacityBag", 40, "【待实测】普通钱袋的物理容量（金币数，超过会从袋口掉出）。没有字段可读，这是估计值；实测值见日志 [purse] overflow，游戏内第一次溢出后会自动校准");
            PurseCapHermes = Config.Bind("Purse", "MainCapacityHermes", 60, "【待实测】赫尔墨斯钱袋的物理容量估计值（同上）");
            PurseRefillTarget = Config.Bind("Purse", "PurseRefillTarget", 0, "白天从备用钱袋补到主钱袋的目标金币数；0 = 自动（约为主钱袋容量的 90%）。补得太满会被物理挤出袋口");
            PurseRefillBelow = Config.Bind("Purse", "PurseRefillBelow", 0, "主钱袋金币少于此值时开始补袋；0 = 自动（主钱袋容量的一半）");
            Cfg = Config;
            ForceDifficultyOnPeaceful = Config.Bind("Debug", "ForceDifficultyOnPeaceful", false, "仅测试用：和平存档也应用难度管理器（不当作练习模式）。正式游玩请保持 false");
            GamepadEnabled = Config.Bind("Gamepad", "Enabled", true, "手柄支持总开关。false 时完全不读取手柄，也不会屏蔽游戏的手柄输入（键盘鼠标不受此项影响）。单击 View/Back 键进入或退出「mod 手柄模式」；契约、传承、王冠面板打开时自动进入。");
            GamepadAllowP2 = Config.Bind("Gamepad", "AllowP2", true, "true（默认）时本地双人的 2P 手柄也可以操作 mod 面板（抽卡、重抽、详情），两个手柄同时按以先按的为准；false 时只读 1P 的手柄");
            GamepadModeButton = Config.Bind("Gamepad", "ModeButton", "View", "进入/退出 mod 手柄模式的按键：View（默认，即 Back/Select/Share）、Start、L3、R3。若 Steam 控制器配置把 View 改成了别的含义，在这里换一个");
            GamepadRumble = Config.Bind("Gamepad", "Rumble", true, "进入手柄模式、选卡时的短震动反馈（手柄需支持震动）");
            // v4 K2 changed the AllowP2 default; an existing cfg still holds the old default, so flip it once.
            var padCfgVersion = Config.Bind("Gamepad", "ConfigVersion", 0, "内部用：手柄配置的迁移版本，请勿修改");
            if (padCfgVersion.Value < 1)
            {
                GamepadAllowP2.Value = true;
                padCfgVersion.Value = 1;
            }
            Practice = Config.Bind("Difficulty", "Practice", false, "练习模式：不替换难度、不应用王冠规则、不计入解锁与传承加成（存档难度为「和平」时也自动视为练习）");
            CountStepMult = Config.Bind("Difficulty", "CountStepMult", 1f, "夜晚加档（旧规则精英之夜/血月夜数量）里「一档」的倍率（1 = 原版 非常困难−困难 的差值）");
            HealthStepMult = Config.Bind("Difficulty", "HealthStepMult", 1f, "旧规则精英之夜的血量「一档」倍率（1 = 每档 +15%）；王冠血量规则改为固定点数，见 HealthBonus");
            DamageStepMult = Config.Bind("Difficulty", "DamageStepMult", 1f, "旧规则攻击力「一档」的倍率（1 = 每档 +10%，需打开 LegacyAttack）");
            RampStepMult = Config.Bind("Difficulty", "RampStepMult", 1f, "成长速度的整体倍率（1 = 每级 GrowthPerLevel；2 = 翻倍）");
            EnemyHealthMult = Config.Bind("Difficulty", "EnemyHealthMult", 1f, "全局：敌人血量倍率（叠加在王冠等级之上）");
            EnemyCountMult = Config.Bind("Difficulty", "EnemyCountMult", 1f, "全局：每波敌人数量倍率（叠加在王冠等级之上）");
            EnemyDamageMult = Config.Bind("Difficulty", "EnemyDamageMult", 1f, "全局：敌人对城墙/单位的伤害倍率（叠加在王冠等级之上）");
            ContractCostMult = Config.Bind("Difficulty", "ContractCostMult", 1f, "契约代价倍率（叠加在王冠等级的契约强度之上）");
            ContractGainMult = Config.Bind("Difficulty", "ContractGainMult", 1f, "契约好处倍率（叠加在王冠等级的契约强度之上）");
            ExtraWaveMult = Config.Bind("Difficulty", "ExtraWaveMult", 0.3f, "19 级「余波」：追加小波的数量相对原波次的比例");
            ExtraWaveDelay = Config.Bind("Difficulty", "ExtraWaveDelay", 25f, "19 级「余波」：追加小波比原波晚多少秒（游戏内时间）");
            WinOnAnyGreedDefeat = Config.Bind("Difficulty", "WinOnAnyGreedDefeat", false, "通关判定：false = 只有在最后一座岛击败贪婪（Game.DefeatGreed）才算通关并解锁下一级；true = 任何一座岛击败贪婪都算（最后一座岛的判定不准时用）");
            DifficultyConfig.Bind(Config);
            LogDifficulty = Config.Bind("Debug", "LogDifficulty", true, "输出 [difficulty] 日志（每次 AddEnemies 的数量、难度应用、血月表），用于游戏内验收");
            RogueLog.Verbose = Config.Bind("Debug", "VerboseLogging", false, "输出详细日志").Value;

            RegisterTypeInIl2Cpp.RegisterAssembly(Assembly.GetExecutingAssembly());

            if (ModEnabled.Value)
                ApplyPatches();
            else
                Log.LogInfo("[OFF] ModEnabled=false，补丁未安装（可在开始菜单左上角重新开启）");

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
