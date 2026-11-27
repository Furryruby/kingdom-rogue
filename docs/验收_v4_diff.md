# 验收：v4-diff（K10/K11 难度管理器 15 级表重做）

分支 `v4-diff`。日志：`BepInEx/LogOutput.log`（mod 行带 `[KingdomRogue]`，本节只看 `[difficulty]`）。调试热键需 cfg `Debug.DebugHotkeys = true`（或游戏内按 Insert）。
难度规则只在**非和平**存档生效（和平 = 练习模式；测和平存档要临时开 `Debug.ForceDifficultyOnPeaceful=true`）。

## 0. 准备：选到 15 级

1. cfg `[Difficulty] UnlockAllCrowns = true`（或打开调试模式 Insert）。不改写真实解锁进度。
2. 为了不必熬 5 天，测试时可把 `[Difficulty] ActivateAfterDay` 改成 `0`（开局即生效）；验 J8 时改回 `5`。
3. 新存档（或 Ctrl+F9 重置本局）→ 传承面板确认 → 王冠面板：标题旁显示「测试：全部解锁」，→ 键一直按到 15。
4. 面板检查：
   - 「本级新增」：`疲兵 Ⅱ + 脆墙 Ⅱ + 巢穴 Ⅱ——战斗单位移动速度 −20%（…）；城墙与骑士血量 −30%（…）；炸山洞时小怪 40% 换成强力怪、10% 换成最强一档`。
   - 「累计」：`怪物成长 ×1.60　农田金币 −30%　拾金消失 15%　攻速 −20%　价格 +2　小怪血量 +2　农田产出 −30%　单位移速 −20%　城墙/骑士血量 −30%　巢穴 强力怪 40%/最强 10%　开局惩罚 2 项`。
   - 规则列表（最新在前）不再出现 兽潮 / 物价 +% / 血月临近 / 拮据 / 疾行 / 「（空）」；4、5、9、10 级标「【大】」。
   - 开局惩罚 2 项，形如「提前生效·漏财：拾取金币时 15% 概率消失（…）——开局即生效，不等第 6 天」。6 级及以下显示「本级没有开局惩罚（7 级起 1 项，14 级起 2 项）」。
   - 祝福「熟悉地形」写「第一个血月之前，友军 20% 概率造成双倍伤害」。
5. 确认后日志：
   - `[difficulty] crown=15 chosen (...); blessing=...; penalties=[wall_hp,coin_vanish]; start effects: 惩罚·提前生效·脆墙; 惩罚·提前生效·漏财; 祝福·...`
   - `[difficulty] effects L15 (chosen, active=True, inForce=False, dawn 0): growth x1.60; farm_gold T2 0.3 [from day 6] | coin_vanish T3 0.15 [on (start penalty)] | ... | cave T2 0.4 [from day 6]`（ActivateAfterDay=0 时全部 `[on]`）。
6. Alt+Ctrl+F5 / Shift+F11：`[difficulty] crown=15 effective=...` 之后一行 `now: growth x.. farmGold -.. coinVanish .. attackSpeed -.. price +.. hp +.. farmSpeed -.. unitSpeed x.. wallHp x.. cave strong .. top ..`，再一行 `effects L15 (...)`。

## 1. 逐项（每项第一次真正生效时有一行 `[difficulty] first <id> (tier N[, start penalty]): ...`，每局每项只记一次）

| 级 | 项 | 测法 | 预期现象 / 日志 |
|---|---|---|---|
| 1 / 13 | 农田金币 −15% / −30% | 建农田、雇农民，等收获 20+ 次 | 每次收获每枚金币按概率被扣，至少留 1 枚；`first farm_gold ... yield a -> b`；cfg `Debug.LogDifficulty` 开着时每次 `economy farm a -> b` |
| 2 / 8 / 14 | 拾金消失 5% / 10% / 15% | Ctrl+F7 加速，捡农田/兔子/商人的金币几十枚；再按 ↓ 丢几枚自己的币捡回 | 捡起新币时偶尔钱袋 −1（币飞进钱袋后数字不涨）；`first coin_vanish: picked-up coin vanished (0.15), purse now n`，每次 `coin vanished on pickup`；**自己丢下 / 钱袋溢出的币捡回不会消失** |
| 3 / 12 | 我方攻速 −10% / −20% | Shift+F11 前后对比；有金库士气卡时看 `[morale]` | `first attack_speed: attack speed -0.2 (morale +0) -> cooldown x1.25`；弓手射击、骑士/长枪兵/忍者/狂战士攻击、投石机/弩炮装填都慢 1/(1−x)；与金库士气相加（士气 +20% 抵消 12 级的 −20%） |
| 4 / 9 | 价格 +1 / +2 | Shift+F11 看 `[prices]` | 每个可付费建筑/商店 `原价->新价` = 原价 +2（再算卡牌折扣，最低 1）；原价 1 的也变 3；`first price: <payable> a -> b (+2, discount 0)`；回到 0 级（Alt+Shift+F5 一路降）价格恢复 |
| 5 / 10 | 小怪血量 +1 / +2 | 夜里 Ctrl+F10 刷一波，cfg `Debug.LogDamage=true` | `first enemy_hp: TrollWeak hp 1 -> 3 (crown +2)`；只加普通小怪（TrollWeak/TrollMedium）和弓手（Archer = GreedArcher，弓手波次里的持弓小怪）；偷金怪、强力怪（ToughTroll/Ogre/Squid/Knight）、Boss、碾压者、传送门不加（N1 蜂拥、N2 坚皮同一范围） |
| 6 / 13 | 农田产出速度 −15% / −30% | 同一块农田，计时两次收获间隔（对比 0 级） | 间隔约 ×1/(1−x)；`first farm_speed: farm@x farming action skipped (0.3)` |
| 7 / 15 | 战斗单位移速 −10% / −20% | LogDamage 开着，F10 生成弓手、看骑士巡逻 | `first unit_speed: Archer(Clone) speed a -> b (x0.8)`；`[difficulty] speed ...` 只出现弓手/骑士/长枪兵/忍者/狂战士和敌人；**君主、坐骑、工人、农民、流民、平民速度不变**（骑马跑一段对比 0 级） |
| 9 / 15 | 炸山洞强力怪 25% / 40% + 10% 最强 | 炸一个山洞 | `cave spawn upgraded: TrollWeak -> ToughTroll`（15 级偶尔 `-> Crusher (top)`）；`first cave: ...` |
| 11 / 15 | 城墙与骑士血量 −15% / −30% | 建墙、雇骑士后等 1.5 秒；Shift+F10 设 1 血后看修复 | `first wall_hp: Wall <name> max HP a -> b (x0.7)`；LogDifficulty 时每座墙/每名骑士 `max HP a -> b (base a)`；修墙只修到新上限；回到 0 级时上限恢复并补回差值 |
| 每级 | 怪物成长 +4%（K31 起 +2%，K28 起逐天累计，见 `验收_v5_econ.md`） | LogDifficulty 开着，看 `AddEnemies ... day a->b` | 15 级每天累计 ×1.30（上限 250） |

## 2. J8 与开局惩罚

| # | 步骤 | 预期 |
|---|---|---|
| 2.1 | `ActivateAfterDay=5`，15 级开局 | HUD「王冠 15（第 6 天生效）」；前 5 天只有 2 项开局惩罚生效（日志 `effects ... [on (start penalty)]`，其余 `[from day 6]`）；F6「负面效果」页「尚未生效…开局惩罚已生效」，「当前实际」只列惩罚项 |
| 2.2 | 第 5 个黎明 | 日志 `crown pressure: level 15 in force from dawn 5` + `effects L15 (in force, ...)` 全部 `[on]`；屏幕「王冠的重压降临：难度 15 级生效」 |
| 2.3 | 开局祝福 | 立即生效（不受 J8 影响），与之前一致 |
| 2.4 | 读档 | 惩罚项不重抽（`PenaltyPool` 存档），不重复提示 |

## 3. F6「负面效果」页

- 难度部分：`王冠 15 级`、生效状态、`本级累计：…`、`当前实际：怪物成长 ×1.60　农田金币 −30% …`，下面 1–15 级每级一行（名称 + 本级数值），再列开局祝福和「开局惩罚：提前生效·xx（…）」。
- 不再出现 精英之夜 / 契约 / 数量倍率 / 血月间隔 / 金币收益 −% 字样；HUD 不再显示「精英之夜」。

## 4. 已删除的旧规则（回归）

- 怪物数量 +%、怪物移速 +%、血月间隔缩短、经济削减（狩猎/鹿/兔/铸币所/商人/利息）全部不再生效：15 级下兔子、鹿、铸币所、商人、利息的金币与 0 级一致（日志不再有 `economy deer` / `economy merchant`）。
- 旧 cfg 键 `CountPct / PricePct / EconomyCut / SpeedPct / BloodMoonDaysPerStep / Legacy* / CountStepMult / HealthStepMult / DamageStepMult / ExtraWaveMult / ExtraWaveDelay` 已不读取（留在 cfg 文件里无影响）。
- 血月间隔只剩血月诅咒 R6（`BloodMoonMinInterval` 仍是它的下限）；`bloodMoon days ... R6=-n@d` 日志正常。
- 重抽价格不再有「昂贵命运」+1；王卡上限、稀有卡权重不受王冠影响。

## 5. 旧存档

- 用 main 分支（旧表）的局读档：日志一行 `[difficulty] penalty migration: [pen_purse,...] -> [farm_gold,...]`，不崩；旧的一次性惩罚不会再次发放；王冠等级按新表解释。再读一次档不再出现 migration。
