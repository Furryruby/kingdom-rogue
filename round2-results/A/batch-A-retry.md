# 第 2 轮 · 批次 A 补测结果

- **机器 / 分支：** yrli · `cursor/v0.6.0-batch-5d82`
- **日期：** 2026-11-30
- **存档：** 槽 3 北欧；战役 **VeryHard（诅咒）**；本段主要在 **land=1**（F 备份开局岛；`visited=[1]`）。用户确认 **land=0 有弓神像**，本段未能稳定登到 land=0。
- **备份：** `KingdomRogue-saves/20261130_171725_retryAC`（开测前）；中途为恢复可玩王国曾暂用 `20261130_134843_round2F` 的 `global-v35`（retryAC 仍保留）
- **配置：** `DebugHotkeys=true`；测完 `OfferCards=` / `LogDamage=false` / `GrantNegatives=` / `VerboseLogging=false`

---

## A1 · 伐木 `[lumber]`

| 项 | 结果 |
|---|---|
| F9 `harvest_lumber` ×2 | **通路 OK**（`LumberCoins=2`，`econPoints=4`，picks 含双层伐木） |
| 工人 ≥1 | **有**（`workers=3`） |
| 贴树标记 → `[near]` 树 `nopay` | **部分**：多棵树曾显示 `nopay`；贴 `pay` 树连按 ↓/S 后仍常保持 `pay active=True`（付款优先被附近塔/宝石箱抢走） |
| 砍倒后 `[lumber] tree@…` | **未达成**（全日志 **0** 条 `[lumber]`；`WorkableTree.OnJobFinish` 钩已加载，但无完工） |
| 1 层 extra 比例 / 2 层 extra=1 | **未测到样本** |

**卡点（同一前置多次）**
1. 贴树付款难落到树上（旁有 `Tower`/`GemBankChest` 等同屏 Payable）。
2. 已 `nopay` 的树长时间无工人砍倒 → 无 `TreeJobFinish` → 无 `[lumber]`。
3. `ForceComplete` 多次 `found 15 construction … completed 0`，工人可能被未完成建造占满。

**证据：** `A-retry-markers.txt` / `A-retry-log-excerpt.txt`；stats `LumberCoins=2`。

---

## A2 · 神像 `stack=1.5`

| 项 | 结果 |
|---|---|
| F9 `build_bless_archer` | **通过**（`BlessArcher=True`；`Picked build_bless_archer`） |
| Ctrl+Alt+Shift+F9 +3 宝石 | **通过**（日志 `Debug: +3 gems`；`gems1P=3`） |
| `[bless] … stack=1.0`（card=on statue=off） | **未见到日志行**（`BlessingStack` 补丁 `[OK]`，但整段无任何 `[bless]` 行；疑 `FindAll<Statue>` 在 Tick 内静默失败） |
| 付宝石+金币点亮 → 下一黎明 `stack=1.5` | **未达成** |
| land=0 弓神像 | **本段未登 land=0**；land=1 全图取样 `[near]` **未见 Statue Payable**（城堡旁石像头仍当装饰） |

**出航尝试**
1. 首次：`Sail away with Knight=2 Worker=3 Archer=3` 后卡 `WaitingForPassengers` / 日数 splash（君主被传送离开船）→ 优雅关窗恢复。
2. 恢复后再 F2 出航：船槽为空、未再打出 `Sail away with`（需白天、君主留在船、先铃再 **F2**=`DebugSail`）。

**结论：** 宝石热键已实机验证；神像 1.5 仍缺「在有弓神像的岛上点亮」。按用户说明应优先 **land=0**，勿再写「land0 无神像」。

---

## A3 · V2 `to=entity`

| 项 | 结果 |
|---|---|
| 双侧完整墙 + 墙间击杀 | **未测**（`[walls] n=0` 尽管肉眼可见墙体；优先被 A1/A2/出航卡住） |
| `blood_bounty` ×3 + `LogDamage` | **未开测** |

---

## 收尾

| 交付 | 路径 |
|---|---|
| 本报告 | `round2-results/A/batch-A-retry.md` |
| 标记 / 摘录 | `A-retry-markers.txt`、`A-retry-log-excerpt.txt` |

**配置已恢复：** `LogDamage=false`，`OfferCards=` / `GrantNegatives=` 空，`DebugHotkeys=true`。

---

## 续跑 · 2026-11-30 晚

- **会话：** 上一轮存档继续 → F2 出航成功 `Sail away with Knight=3 Worker=3 Archer=4` → 岛图勾选后实际 **`Land changed 1 -> 2`**（目标 land=0 未中）；随后误触 `Ctrl+F9` 本局 abandoned，同岛 land=2 新王朝重开（`visited=[2]`）。
- **配置收尾：** `OfferCards=` / `GrantNegatives=` 空，`LogDamage=false`，`TeleportX=0`，`DebugHotkeys=true`。

### A2 · 神像 1.5（续）

| 项 | 结果 |
|---|---|
| F9 `build_bless_archer` | **通过**（重开后重发；`BlessArcher=True`） |
| `[bless] … stack=1.0`（card=on statue=off） | **见到**（land=2：`[bless] Archer card=on statue=off stack=1.0`；重置瞬间曾 `stack=0.0`） |
| 付宝石+金币点亮 → 黎明 `stack=1.5` | **未达成** |
| land=0 弓神像 | **仍未登上 land=0** |
| land=2 神像搜索 | 城堡 `kingX=-6` 的 `[near]`/`[prices]` **无 Statue Payable**；肉眼可见石像头/盾墙图腾（`ActiveShieldWallTotem`），**勿当弓神像**。本岛未找到可付费点亮的弓神像坐标。 |
| 再出航回 land=0 | **卡住×3**：沉船 `Wreck@52 price=10 pay active=True`，袋内有金（`+50` 后 `coins≈40`）但 S/按住↓ **付不上**；`F3` 报「没有可下水的码头」。跳过。 |

**出航笔记：** 铃→F2→↓ 开图流程 OK；岛图应用**鼠标点右箭头切岛再点勾选**（本段点偏导致进了 land=2）。`computer_key ctrl+shift+f9` 曾被当成 `Ctrl+F9` 重置；补金币改用 `SendKeys '^+{F9}'`。

### A1 · 伐木 `[lumber]`（续）

| 项 | 结果 |
|---|---|
| `harvest_lumber` / `LumberCoins` | **有**（重开后 `LumberCoins=1`；民兵卡在场） |
| 树 `nopay` | **有**（wreck 旁 `@56–64`、`@98–116` 多棵 Birch/Spruce `nopay`；工人≥3） |
| `[lumber] tree@…` | **仍 0 条**（短等/加速/`ForceComplete found 0` 后仍无 TreeJobFinish） |

**卡点：** 树已标记且工人空闲，仍无完工日志 → 与上轮同型；本段再记一次后跳过。

### A3 · V2 `to=entity`（续）

| 项 | 结果 |
|---|---|
| `blood_bounty`×3 + 墙内击杀 | **未开测**（F9 只先拿了神像/必中；攻门与墙内样本让位给出航/神像） |

**旁证：** land=2 有完整 Border + 多门（见 C 续跑），下轮可同岛做 V2/G7。

---

## 续跑2 · 2026-11-30 晚

- **会话起点：** 续跑 land=2 存档；中途误触 `Ctrl+F9` / 丢冠后重启读档，落到 **`land=0 visited=[0]`**（城堡 Castle6、Wall3/4、骑士≥7、码头 `wharf@-108 launched=True`）。
- **配置收尾：** `OfferCards=` / `GrantNegatives=` 空，`LogDamage=false`，`TeleportX=0`，`DebugHotkeys=true`。
- **热键坑：** `SendKeys '^+{F9}'`（+50 金）本段再次被吃成 **`Run abandoned (manual reset)`**；补金后务必看 toast/`Debug: +50 coins`，勿与其它 F 键连发。

### A2 · 神像 `stack=1.5`（续2）— **通过**

| 项 | 结果 |
|---|---|
| F9 `build_bless_archer` + `war_trueaim` | **通过** |
| Ctrl+Alt+Shift+F9 +3 宝石 | **通过**（`Debug: +3 gems`；`gems1P=3`） |
| `[bless] … stack=1.0`（statue=off） | **通过**（发卡后即见） |
| land=0 弓神像位置 | **找到**：西侧森林约 **x≈-220～-230**（箭纹石碑；不在 `[prices]`/`[near]` Payable） |
| 付宝石+金币点亮 → `stack=1.5` | **通过**：`[bless] Archer card=on statue=on stack=1.5`（dawn=2，kingX≈-227） |

**证据：** `A-retry2-markers.txt`。

### A3 · V2 `to=entity`（续2）

| 项 | 结果 |
|---|---|
| `blood_bounty`×3 | **通路 OK**（`NightKillCoinChance=0.3`；picks 含三层） |
| land=0 墙 | **有** Wall3@±15、Wall4@-67/66 等（`[walls] n=0` 字段仍不可靠） |
| 墙内夜杀 `to=entity` | **未达成**：白天 Ctrl+F10 无效；等夜前又因补金热键误重置，**整段无 `to=entity`** |

**跳过原因：** 卡在「等 Nightfall + 勿再 Ctrl+F9」；墙前置够，下轮 dawn 内夜 `Ctrl+F10` 即可短做。

### A1 · 伐木（续2）

| 项 | 结果 |
|---|---|
| 本段 | **未开**（优先 A2/G7/A3；无空闲窗口） |

---

## 续跑3 · 2026-11-30 晚

- **会话：** land=0（续跑2 神像床）→ 付沉船成 Wharf → F3 造船 → 铃/F2 出航 → 鼠标勾岛 → **`Land changed 0 -> 2`**。中途多次误触 `Run abandoned`（补金/组合键）；Coins.ps1 多数次确认 `Debug: +50 coins`，仍偶发重置。
- **配置收尾：** `OfferCards=` / `GrantNegatives=` 空，`LogDamage=false`，`TeleportX=0`，`DebugHotkeys=true`。

### A3 · V2 `to=entity`（续3）

| 项 | 结果 |
|---|---|
| `blood_bounty`×3 | **通路 OK**（`NightKillCoinChance=0.3`；多次重发） |
| 双侧墙 | **有** Wall3@-15 / @3（曾 `intact=True hp=100`） |
| 入夜击杀 | **有** `night=True coinChance=30%` 多条 |
| `to=entity` | **未达成**：样本多为 **`to=purse`**（击杀点在墙外 / 西墙曾 `intact=False`；Shift+F10 破墙后仍无墙内落点） |
| 卡点×3 | ①只出 `to=purse`；②西墙被打穿；③补金热键再次 `manual reset` 打断重建 |

**跳过。** 证据：`A-retry3-markers.txt`（含 `to=purse`、无 `to=entity`）。

### A1 · 伐木 `[lumber]`（续3）

| 项 | 结果 |
|---|---|
| `harvest_lumber` / `LumberCoins` | **有**（本段最高 `LumberCoins=2`；`workers=8`） |
| 远离塔贴树 → `nopay` | **有**（约 x=75～110 森林多棵 Birch/Spruce `nopay`） |
| `[lumber] tree@…` | **仍 0**（标记+加速等待后无 TreeJobFinish） |

**跳过（同型卡点再记）。**

---
