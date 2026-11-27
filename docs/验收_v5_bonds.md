# 验收 v5-bonds：K33 战斗羁绊 / K30 远航补给

分支 `v5-bonds`。只编译通过（`dotnet build -c Release -p:CopyToPlugins=false`），**还没有进游戏验证**，下面每一项都待用户试玩确认。

## 通用准备

- cfg：`Debug.DebugHotkeys=true`；看双倍伤害掷骰时打开 `Debug.LogDamage=true`（`[dmg] ... bonus=xx%` 里能看到羁绊加的概率）。
- 凑点数：cfg `Debug.OfferCards` 填卡 id，按 F9 出卡，选一次 +1 层（同一张卡要多层就多按几次 F9）。3 点 = 羁绊 Ⅰ，6 点 = 羁绊 Ⅱ。建议组合：
  - 狩猎：`hunt_instinct` ×3 + `hunt_fur` ×3
  - 血月：`blood_bounty` ×3 + `blood_frenzy` ×2 + `blood_laststand`
  - 王权：`war_steed` ×2 + `eco_dice` ×3 + `eco_gems`
  - 国库：`eco_tax` ×3 + `eco_guild` ×3
  - 航海：`voy_fleet` ×3 + `voy_supply` ×3
- 达到档位时屏幕提示「流派羁绊：狩猎 Ⅰ —— 猎获」等，日志 `Synergy established: ...`。
- F6 →「流派羁绊」页：每个羁绊下面有一行灰字显示当前累计数值。
- Shift+F11 `[stats]` 会额外打印一行 `[bond] tiers hunt=.. blood=.. ... total atkspd=..%`。
- 所有攻速加成都汇总到同一行日志：`[bond] attack speed +x% (...)`（数值变化 ≥0.5% 时打印），与金库士气、难度「迟钝」相加后算进攻击间隔（弓手、骑士、忍者、狂战士、长枪兵、投石机、弩炮）。
- 所有双倍伤害概率加成直接加到 `bonus`（与卡牌、战旗等相加）。

## 1. 狩猎

| 档 | 效果 | 验证方法 | 日志 |
|---|---|---|---|
| Ⅰ 猎获（3 点） | 每杀 1 只 `Critter`（兔子 / 北欧松鸡 / 松鼠）攻速 +0.1%，每头鹿（含驼鹿）+0.3%，本局累计，上限 +100% | 凑 3 点后白天让弓手打猎；F6 灰字「兔子 n、鹿 m → 攻速 +x%」随击杀增加；存档读档后数值不变 | `[bond] hunt kills rabbit=.. deer=.. -> atkspd +x%`，`[bond] attack speed +x%` |
| Ⅱ 猎手本色（6 点） | 同一个累计值再加到双倍伤害概率 | 凑 6 点，`LogDamage` 下看任意友军命中的 `bonus=` 含该值 | `[bond] hunt kills ... -> atkspd +x% crit +x%` |

- **只在达到 3 点期间累计**（与航海「3 点起每岛」一致）；点数掉到 3 以下时暂停累计、加成也不生效，累计值保留（存 `run_*.json` 的 `BondHuntRabbits/BondHuntDeer`）。
- 原「鹿群迁徙」并入卡「鹿群」`hunt_herd`（每层 +1 鹿、鹿多掉 1 金，与原来鹿群的出鹿重复所以合并）；原「鹿王」改为卡 `hunt_stag`（进阶·史诗·唯一，前置鹿群：黎明 +3 鹿、鹿多掉 3 金，全图鹿上限 24）。验证：拿卡后 Ctrl+F7 快进到黎明，日志 `Spawned n deer by 鹿王` / `鹿群`，Shift+F11 `DeerCoinBonus`。

## 2. 血月

| 档 | 效果 | 验证方法 | 日志 |
|---|---|---|---|
| Ⅰ 嗜血 | 血月夜全体友军攻速 +50% | 凑 3 点，Ctrl+F11 强制血月，入夜 | `[bond] blood night ON (redMoon=True retaliation=False) -> atkspd +50%`；黎明 `blood night off` |
| Ⅱ 血祭 | 血月夜双倍伤害概率 +50%；每杀 1 只怪，**离击杀点最近的受损城墙**回复 1% 最大生命（向上取整，至少 1 点） | 凑 6 点，血月夜 Shift+F10 把城墙打到 1 血，Ctrl+F10 刷怪，看墙回血 | `[bond] blood kill Troll at x=.. -> wall Wall3 x=.. hp a->b/max`（每晚前 60 条） |

- 「复仇血月」= 拆传送门后原版的反击波 `EnemyManager.SpawnRetaliation`：生成时日志 `[bond] retaliation wave spawned`，从那一刻到下一个黎明都算血月夜（攻速、暴击、修墙都生效）。验证：拆一个传送门后等反击波。
- 原「猩红预兆」「血之馈赠」改为卡 `blood_omen`（基础·稀有·唯一）、`blood_gift`（进阶·史诗·唯一），效果与日志不变（`Crimson omen: +1 crown ward`、`Blood gift: +1 draft`）。

## 3. 王权

| 档 | 效果 | 验证方法 | 日志 |
|---|---|---|---|
| Ⅰ 王旗 | 任一君主 8 格内的战斗单位移速 +15%、双倍伤害概率 +25% | 凑 3 点，带着弓手 / 骑士走，看它们是否跟得更快；`LogDamage` 下君主附近单位命中 `bonus` 多 25%，远离后没有 | `[bond] crown speed Archer(Clone) 1.4 -> 1.61 (+15%, within 8 of a monarch)`（前 10 条） |
| Ⅱ 御驾亲征 | 移速改为 +25%；君主 4 格内部队每打出一次双倍（或更高）伤害，25% 概率回 1 点生命 | 凑 6 点，夜里站在战斗单位旁 | `[bond] crown heal Knight x2 hit -> coins 9->10/12`（前 30 条） |

- 战斗单位判定与难度 K11「疲兵」同一套（`DifficultyHooks.IsFighter`：弓手、骑士、长枪兵、忍者、狂战士）。
- 移速在游戏设定速度时（`Mover.SetGoal/SetSpeed`）判断距离：单位设定速度后走出 8 格，会保持到它下次改速度。
- 「回 1 点生命」：有血量的单位 hp +1（不超过 `initialHitPoints`）；**骑士 / 侍从没有血量，血量就是钱袋金币**（见 `docs/调研/骑士血量与铁匠铺调研.md`），改为钱袋 +1 枚（不超过上限）。
- 原「王室恩赏」（每新岛重抽 +1）与卡「命运骰子」效果完全相同，并入为命运骰子第 3 层（`eco_dice` 2 → 3 层）；原「王冠威仪」改为卡 `crown_majesty`（进阶·史诗·唯一，王卡上限 +1）。

## 4. 国库（新增羁绊，计国库点数；钱袋等级照旧按国库+丰收+狩猎）

| 档 | 效果 | 验证方法 | 日志 |
|---|---|---|---|
| Ⅰ 军饷 | 每天黎明先 `TreasuryBank.TrySpend(5)`；失败再从君主钱袋扣 5（P1 不够看 P2）；都不足当天不生效。付清的当天（到下个黎明）全体战斗单位攻速 +30% | 凑 3 点，Ctrl+F7 快进到黎明，看钱袋 -5 和提示；Ctrl+Shift+F8 清空钱袋后再到黎明，应提示不足 | `[bond] treasury pay 5 from purse (bank now 0) -> atkspd +30% until next dawn` / `[bond] treasury pay 5 failed (bank 0, purse 2) -> no attack speed today` |
| Ⅱ 王室卫队 | 城堡左右各常驻 1 支骑士小队：骑士（钱袋补满）+ 骑士 `_maxArchers` 名随从弓手（原版 4）；骑士阵亡（被打到降级成农民）后 4 个黎明补齐 | 凑 6 点，1~2 秒内城堡两侧各出现骑士 + 弓手；Shift+F10 / 刷怪让骑士阵亡，F6 灰字「左：第 N 个黎明补齐」；读档后卫队不重复生成 | `[bond] royal guard left: knight requested at x=..`、`[bond] royal guard left: Knight(Clone) ready ... archers kept 0, spawning 4`、`[bond] royal guard left: knight lost at dawn 7 -> back at dawn 11`、读档 `adopted ... after load` |

- **本分支的 `TreasuryBank` 是桩**（`TrySpend` 恒 false、`Balance` 0），所以测试时一定走钱袋；合并 v5-econ 后以那边的实现为准，再测一次「国库够 5 金时从国库扣」。
- 换岛：新岛上立即重新生成两支卫队（旧岛的留在旧岛）。

## 5. 航海

| 档 | 效果 | 验证方法 | 日志 |
|---|---|---|---|
| Ⅰ 远航补给（K30，替换「整装登岛」） | 登陆新岛：立即 +10 金币；之后 3 个黎明内（登岛当天 + 2 天，第 3 个黎明结束）所有建筑、升级、商店（招募工具）价格 -1，最低 1；**另外**此后每登陆一个新岛全局攻速永久 +4% | 凑 3 点，Ctrl+Shift+F7 模拟登岛（或真实出航），Shift+F11 `[prices]` 看价格 -1，3 个黎明后恢复 | `[bond] voyage landing on land 2: +10 coins, prices -1 until dawn 9; islands=1 -> atkspd +4%`、`[bond] voyage supply price cut ON (-1)` / `off` |
| Ⅱ 老兵名录 | 老兵每种上限 15 → 25（不变）；此后每登陆一个新岛双倍伤害概率永久 +4% | 凑 6 点后再登岛 | 同上一行末尾 `crit islands=1 -> crit +4%` |

- 岛数只在登岛时达到对应点数才计入（3 点起计攻速、6 点起计暴击），存档字段 `BondVoyageIslands/BondVoyageCritIslands`。
- 「点石成金」（所有折扣失效）时远航补给的 -1 也失效，+10 金照给。
- 远航补给的 -1 与其他折扣叠加：先算百分比折扣，再减 1（与侍从学徒的盾牌 -n 同一处）。

## 6. 丰收

3 点特殊金币 / 6 点铁剑暂不实现。F6 羁绊页显示一行「丰收 n 点　羁绊即将推出（点数仍计入钱袋）」，达到 3/6 点不会弹「羁绊建立」提示。

## 7. 铁壁、骑士、箭雨、攻城

未改动，回归检查：羁绊页文案、`Synergy established` 提示与之前一致。

## 8. 旧存档

- 羁绊由卡的点数实时推导，读旧档时按新规则静默重算（`[synergy] initial ...`，不弹提示）。
- 改成卡的旧羁绊（猩红预兆、血之馈赠、王冠威仪、鹿王、王室恩赏、鹿群迁徙）不会自动获得；整装登岛已删除。
- 新字段旧档里没有，默认 0（累计从 0 开始，军饷未付，卫队在达到 6 点后立即生成）。
- 验证：读一个之前有王权 6 点的存档，王卡上限应回到「基础 + 传承」（日志 `kingCap=`），F6 王权显示「王旗 / 御驾亲征」。
