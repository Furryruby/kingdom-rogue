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
- 换岛：新岛上立即生成两支卫队（旧岛的留在旧岛）。建过卫队的岛记在 `GuardLands`，**回到这样的岛时不新建**，而是认领城堡两侧最近的骑士（`back on land n, looking for its squads` + `adopted ...`），某侧找不到才立即补那一侧。验证：在 A 岛出卫队 → 去 B 岛 → 回 A 岛，A 岛城堡两侧各只有 1 支卫队。
- 补弓手：骑士生成后先把仍跟着的旧卫队弓手、再把骑士 12 格内没跟骑士的弓手编进来，只生成不足 `_maxArchers` 的差额（日志 `archers kept a, joined b nearby, spawning c`）。验证：卫队骑士阵亡、读档后等 4 天补齐，城里弓手总数不会每次 +4。
- 本分支修改之前就存在的存档：之前去过的岛不在 `GuardLands` 里，回去时仍会新建一次。

## 5. 航海

| 档 | 效果 | 验证方法 | 日志 |
|---|---|---|---|
| Ⅰ 远航补给（K30，替换「整装登岛」） | 登陆新岛：立即 +10 金币；之后 3 个黎明内（登岛当天 + 2 天，第 3 个黎明结束）所有建筑、升级、商店（招募工具）价格 -1，最低 1；**另外**此后每登陆一个新岛全局攻速永久 +4% | 凑 3 点，Ctrl+Shift+F7 模拟登岛（或真实出航），Shift+F11 `[prices]` 看价格 -1，3 个黎明后恢复 | `[bond] voyage landing on land 2: +10 coins, prices -1 until dawn 9; islands=1 -> atkspd +4%`、`[bond] voyage supply price cut ON (-1)` / `off` |
| Ⅱ 老兵名录 | 老兵每种上限 15 → 25（不变）；此后每登陆一个新岛双倍伤害概率永久 +4% | 凑 6 点后再登岛 | 同上一行末尾 `crit islands=1 -> crit +4%` |

- 岛数只在登岛时达到对应点数才计入（3 点起计攻速、6 点起计暴击），存档字段 `BondVoyageIslands/BondVoyageCritIslands`。
- 「点石成金」（所有折扣失效）时远航补给的 -1 也失效，+10 金照给。
- 远航补给的 -1 与其他折扣叠加：先算百分比折扣，再减 1（与侍从学徒的盾牌 -n 同一处）。

## 6. 丰收（`Systems/HarvestBond.cs`）

凑点数：`eco_harvest` ×3 + `harvest_soil` ×2 + `harvest_granary`。「农田每次产出金币」= 原版 `Farmland.DropCoins`（一次收获一次掷骰）。

| 档 | 效果 | 日志 |
|---|---|---|
| Ⅰ 铁剑（3 点） | 农田产金时 0.5% 概率掉一件原版盔甲 `ToolArmor`，按原版：只有侍从会捡，捡到晋升骑士 | `[bond] harvest armor dropped at x=.. (farm)` |
| Ⅱ 特殊金币（6 点） | 农田产金时另 1% 概率掉一枚特殊金币（盔甲副本，染成金色，关掉地图换皮组件）。只有骑士/侍从会捡；捡到的单位钱袋上限 +6（`payTaxesAbove` 同步 +6，不补金币）、攻击 +2、打传送门伤害 +2；侍从捡到不晋升；之后侍从晋升骑士加成带过去；被打到降级成农民时消失 | `[bond] harvest special coin #n dropped at x=..`、`[bond] special coin #n assigned to <unit> dist=..`、`[bond] harvest special coin #n picked by <unit> cap a->b atk c->d portal e->f`、`reassigned (<原因>)`、`kept on promotion`、`lost: ... demoted` |

调试键（`DebugHotkeys`）：**Ctrl+Alt+F12** 在君主脚下生成 1 枚特殊金币，**Ctrl+Alt+Shift+F12** 生成 1 件原版盔甲。调试生成不需要丰收点数。

### 6.1 重点 1：钱袋满的骑士/侍从也会去捡

原版骑士不去捡（满级骑士 `_needsArmor=0`，`CanPickupDroppable` 返回 false），钱袋满也不捡金币。mod 不靠原版认领，自己派单：选中的单位直接 `Knight.SetDroppableTarget(币)`，原版 `ShouldGrabArmor` 只看 `_targetArmor != null`，`GrabArmor` 状态只看目标是否还在/已被捡（反汇编确认，不查 `_needsArmor`、钱袋、`Kingdom.isSafe`），于是走过去；碰到时 `Knight.OnTriggerEnter2D` prefix 接管（加成、跳过晋升、销毁币）。`CanPickupDroppable` postfix：特殊金币只对被派的那个单位返回 true，原版 `DroppableRegistrar` 不会再派第二个侍从。走到 1.2 格内也直接算捡到（防止碰撞没触发）。

步骤：
1. 白天，在城堡附近确认有一名骑士（或侍从）钱袋是满的（Shift+F11 无直接显示，可看 `[knight] ... purse cap` 或直接往它脚下丢钱到它不再捡）。
2. 君主站在骑士旁边按 Ctrl+Alt+F12。
3. 期望：0.5 秒内 `assigned to Knight... dist=.. (knight, coins 12/12 ...)`，骑士走过去，`picked by ... cap 12->18 atk 6->8 portal 2->4`，屏幕提示「特殊金币：骑士钱袋上限 +6、攻击 +2」。之后骑士白天会自己去捡地上的金币把钱袋补到 18。
4. 侍从同理：`cap 6->12 atk 4->6 portal 1->3`，**不晋升**（外观仍是侍从）。

### 6.2 重点 2：远距离派单

不用原版 7 格扫描：币生成后每 0.5 秒检查，选**全图最近的空闲骑士/侍从**（排除出征冲锋中、撤退中、玩家操控、编队中、被召上船的）。一件币同一时间只派一人；一个单位同一时间只接一件。重派条件：单位不可用 / 目标被换掉 / 超时（20 秒 + 2 × 距离 ÷ 步行速度）/ 12 秒没有靠近 0.5 格以上（6 秒时先直接给 Mover 设一次目标）。重派时优先换一个没试过的单位。夜里只派城墙内（最外侧城墙之间）的币，墙外的等天亮；夜里墙外已派的会被收回（`reassigned (night outside the walls)`）。

步骤：
1. 白天，让骑士钱袋满并待在城堡附近。
2. 君主骑马走到离所有骑士/侍从 **30 格以外**（看 `kingX` 与骑士位置，或者走到城墙外很远），按 Ctrl+Alt+F12。
3. 期望：`assigned to Knight... dist=3x`，骑士离开城堡走过去，捡到后 `picked by`。
4. 超时/卡住：把骑士派去出征（战旗冲锋）后再生成，应 `reassigned (unit busy or gone)` 改派另一个单位；没有其他单位时一直等，回城后重新派。
5. 夜里墙外生成：不派单，天亮后才 `assigned`。

### 6.3 侍从捡币后晋升，加成带过去

1. 找一名侍从（城堡买盾牌，农民捡盾变侍从），站在旁边按 Ctrl+Alt+F12，等 `picked by Squire... cap 6->12 atk 4->6 portal 1->3`。
2. 按 Ctrl+Alt+Shift+F12 在侍从旁边生成一件原版盔甲，侍从按原版去捡、晋升骑士。
3. 期望：`kept on promotion Squire... -> Knight...: cap 18 atk 8 portal 4`；Shift+F11 后再看 `[knight] Knight... purse cap .. -> 18`。
4. 晋升后的骑士被打到降级：`lost: Knight... demoted`，本岛持有数 -1（F6 灰字「持有特殊金币 n 枚」）。

### 6.4 其他人不能捡

君主不捡工具；农民的工具表没有 `Armor`；工人/弓手/狂战士只认自己的 tag；敌人拾取策略设为 Nobody（`CurrentEnemyPolicy` 和 `_originalEnemyPolicy`）。验证：君主、农民从币上走过不消失；夜里让贪婪怪经过城墙外的币，币不被偷。

### 6.5 读档

- 特殊金币不进游戏存档（`Persistent.DontPersistInstance`）。地上未捡的币记在 `run_*.json` 的 `HarvestGround`（岛 + x），读档/回到该岛 3 秒后在原位置重新生成（`special coin(s) on the ground restored`）。
- 骑士没有稳定 id，存档也不存上限：每岛持有数记在 `HarvestHeld`，读档 3 秒后重新分配——**存档里金币超过正常上限的单位优先**（超出多少就给几枚），剩下的依次给骑士（先骑士后侍从、离城堡近的先），日志 `[bond] harvest restore after load: land n held m -> Knight@x x1 cap 18 ...`。分配完成前不会把超上限的金币截掉。
- 验证：骑士捡币后补钱到 18，存档退出再读，应分配回这名骑士（金币 18 > 12）。

### 6.6 风险 / 未验证

- 派单依赖 FSM 在当前状态下会检查 `ShouldGrabArmor`；若某些状态（如守墙）不检查，就靠「卡住 → 直接设 Mover 目标 → 重派」兜底，需实测。
- 金色是 SpriteRenderer 染色；如果盔甲的 Animator 改颜色可能被覆盖。
- 骑士乘船去别的岛时持有数仍记在原岛，到新岛后加成丢失。
- 读档后如果持有者当时金币没超过正常上限，可能分给另一名骑士。

## 6b. K11 修正：脆墙对骑士改为钱袋上限

- 原实现改 `hitPoints`，骑士 `useHitPoints=0` 根本不用它，无效。现在 11/15 级（×0.85 / ×0.7）缩小骑士/侍从钱袋上限：骑士 12 → 10 / 8，侍从 6 → 5 / 4，上野武士 10 → 8 / 7，最低 2；`payTaxesAbove` 同步。神像祝福后的上限（骑士 15、侍从 9）也按比例：15 → 13 / 10（`Mathf.RoundToInt`，.5 取偶）。城墙部分不变。
- 计算：原版上限 = 祝福中 ? `_statueBuffMaxCoins` : `_statueBuffMaxCoins` − 3（所有预制体都差 3，见调研 1.1）；比例缩减作用在原版上限上，特殊金币的 +6 另加（11 级骑士持 1 枚 = 10 + 6 = 16）。
- 施加时机：每 1.5 秒 + `Knight.OnEnable` / `ActivateStatueBuff` / `DeactivateBuff` / 晋升 / 降级。金币多于上限时截到上限（读档后重新分配特殊金币之前不截）。
- 日志：`[difficulty] first WallHp: Knight(Clone) purse 12 -> 10 (x0.85)`、`[knight] Knight(Clone) purse cap 12 -> 10 (vanilla 12, x0.85, special +0)`、`[knight] ... coins 12 -> 10 (over the purse cap)`。
- 验证：王冠 11 级开局，有骑士后 Shift+F11 看上面的日志；王冠面板文字为「城墙血量与骑士/侍从钱袋上限 −15%」。
- 排查其他按 hp 处理骑士的地方：王者之剑（每晚第一次将被击倒时回满）原来判断 `hitPoints`，对侍从（hp 0）会白白挡掉每晚第一下、对骑士几乎不触发；改为「这一下之后金币 ≤ 1」时补满钱袋并挡掉这一下（`Undying knight ... purse 2 -> 12/12`）。王权回血已按钱袋 +1。其余加血/回血（夜幕加固、永恒城墙、血祭、城墙回复）只作用于城墙，狂战士有真实血量不受影响。

## 7. 铁壁、骑士、箭雨、攻城

未改动，回归检查：羁绊页文案、`Synergy established` 提示与之前一致。

## 8. 旧存档

- 羁绊由卡的点数实时推导，读旧档时按新规则静默重算（`[synergy] initial ...`，不弹提示）。
- 改成卡的旧羁绊（猩红预兆、血之馈赠、王冠威仪、鹿王、王室恩赏、鹿群迁徙）不会自动获得；整装登岛已删除。
- 新字段旧档里没有，默认 0（累计从 0 开始，军饷未付，卫队在达到 6 点后立即生成）；`HarvestHeld` / `HarvestGround` / `GuardLands` 默认为空。
- 验证：读一个之前有王权 6 点的存档，王卡上限应回到「基础 + 传承」（日志 `kingCap=`），F6 王权显示「王旗 / 御驾亲征」。
