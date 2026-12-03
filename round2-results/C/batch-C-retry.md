# 第 2 轮 · 批次 C 补测结果

- **机器 / 分支：** yrli · `cursor/v0.6.0-batch-5d82`
- **日期：** 2026-11-30
- **存档：** 槽 3 北欧 VeryHard；本段与 A 补测共用会话，主要 **land=1**
- **备份：** `KingdomRogue-saves/20261130_171725_retryAC`
- **配置：** 测完 `LogDamage=false`，`OfferCards=` / `GrantNegatives=` 空，`DebugHotkeys=true`

---

## G7 · 攻门波次（baseline + N9/N10/N11）

| 项 | 结果 |
|---|---|
| Regular/Dock 门 + Border `pay` + 骑士队 | **未达成**（未完成出航换岛；本岛沿用批次 C 结论：Border 常 `nopay`、无 `portal baseline`） |
| 无负面 baseline | **未测** |
| N9×1 / N10×1 / N11 样本对照 | **未测**（发卡通路批次 C 已验；本段未开战） |

**规则执行：** 缺门时本应出航下一岛；本段出航两次受阻（WaitingForPassengers 软锁 / F2 未再触发），故 G7 攻门实战仍挂起。

**可复用证据（批次 C）：** `round2-results/C/batch-C.md`（F6 N9–N11 文案通过；攻门前置卡住）。

---

## V3 · 鹿 + 攻门命中

| 项 | 结果 |
|---|---|
| 必中卡 / `war_trueaim` | **未在本段重发**（批次 C 已持有并验兔） |
| 鹿 `[aim] Deer hit=1` | **未测**（land=1 曾见 `deer=3~4`，但未开 `LogDamage`、未发必中本段） |
| 攻门门/守门怪 `[aim] hit=1` | **跳过**（无合格门，同 G7） |

**可复用证据（批次 C）：** 兔 `[aim] target=Rabbit hit=1` **57/57**；鹿/攻门命中仍缺。

---

## 与 A 补测交叉备注

- 宝石热键 **Ctrl+Alt+Shift+F9** 已在同会话验证（`Debug: +3 gems`）——G2/神像床可用。
- land=1 有鹿数量，适合下次补 V3 鹿；攻门仍需有 Regular/Dock 门的岛。

---

## 收尾

| 交付 | 路径 |
|---|---|
| 本报告 | `round2-results/C/batch-C-retry.md` |
| 标记 | `C-retry-markers.txt`（与 A 共用关键热键证据） |

**下一批：** A1 需先解决树付款落点/工人空闲；A2 必须在 **land=0**（或确认有弓神像的岛）用宝石点亮；G7/V3 攻门先换有门岛。出航：**君主留在船** → 铃 → **F2**（`DebugSail`）→ 立刻 ↓ 开图勾岛。

---

## 续跑 · 2026-11-30 晚

- **同会话：** 与 A 续跑共用；主要在 **land=2**（出航误登；重置后仍 land=2）。
- **配置收尾：** `LogDamage=false`，`OfferCards=` / `GrantNegatives=` 空，`DebugHotkeys=true`。

### V3 · 鹿 + 攻门命中（续）

| 项 | 结果 |
|---|---|
| F9 `war_trueaim` / `PerfectAim` | **通过** |
| `LogDamage=true` 期间 | 兔 `[aim] … Rabbit hit=1` 多条；**鹿 `[aim] arrow target=Deer hit=1` ×2** |
| Alt+F9 刷鹿 | **通过**（`鹿王：1 头鹿来到了森林`；`Spawned 1 deer by 鹿王`） |
| 攻门门/守门怪 `[aim] hit=1` | **未测**（未开战） |

**结论：** 鹿必中样本已拿到（≥1，实为 2）；攻门命中仍缺。

### G7 · 攻门波次（续）

| 项 | 结果 |
|---|---|
| 本岛门前置 | **有**：`portal baseline` → `Regular@92` / `@-134` / `@208` / `@-60` / `@-194`，**`Dock@260`**；城堡两侧 `Border_norselands`（曾见 `nopay`/`pay`） |
| 骑士 / Border 付钱开战 | **未完成**（优先 A2 出航修船卡住；未入夜 Ctrl+F10 / Border 付费开战） |
| baseline + N9/N10/N11 | **未测** |

**下一批建议：** 留在 **land=2** 即可开战（勿再强求换岛）；白天修好船再议 land=0 神像。出航勾岛必须鼠标确认目标岛，避免再进错岛。

---

## 续跑2 · 2026-11-30 晚

- **同会话：** 与 A 续跑2 共用；意图留 land=2 攻门，但 **丢冠/重启后读档落到 land=0**（land=2 的 Regular/Dock 门床未再用上）。
- **配置收尾：** `LogDamage=false`，`OfferCards=` / `GrantNegatives=` 空，`DebugHotkeys=true`。

### G7 · 攻门波次（续2）

| 项 | 结果 |
|---|---|
| land=2 门床（续跑1 已记） | **未复用**（本段实际在 land=0） |
| land=0 Border | **有**：西 `Border@-16 price=4 pay`；东 `@4` 常 `nopay`；骑士≥7 |
| Border 付钱 | **部分**：曾见 `coins 39→35`（贴边付费），但同屏 Wall/Tower 也可抢付款；**未见** 守门波次日志 |
| 无负面 / 有负面攻门日志 | **未达成**：整段 **0** 条 `portal baseline` / `N9 wave` / `N10 cooldown` / `N11 hp` |
| GrantNegatives N9/N10/N11 | **通路 OK**：`N9/N10/N11 -> 1/5`；`negatives=[N9x1,N10x1,N11x1]` |
| 卡点 | land=0 疑无可测 Regular/Dock 门（或骑士未真正顶门）；补金热键再次 `manual reset` 打断 |

**结论：** G7 发卡/Grant 通路仍 OK；**攻门数量/冷却/血量对照样本仍缺**。下轮应 **回 land=2（或确认有 Regular/Dock 的岛）**，白天 Border 付钱后跟到门，再 Grant 对照；**禁止** 用 `Ctrl+Shift+F9` 以外不可靠组合补金（本机 SendKeys 易吞成 Ctrl+F9）。

### V3 · 攻门命中（续2）

| 项 | 结果 |
|---|---|
| `war_trueaim` / PerfectAim | **有**（本段重发） |
| 鹿/兔 `[aim] hit=1` | 续跑1 已有；本段兔多条 `hit=1` |
| 门/守门怪 `[aim] hit=1` | **未测**（无攻门波） |

**证据：** `C-retry2-markers.txt`。

---

## 续跑3 · 2026-11-30 晚

- **同会话：** 与 A 续跑3 共用；**已回 land=2**（`Land changed 0 -> 2`，`visited=[0,2]`；重置后一度 `visited=[2]`）。
- **配置收尾：** `OfferCards=` / `GrantNegatives=` 空，`LogDamage=false`，`TeleportX=0`，`DebugHotkeys=true`。
- **补金：** 优先 `tools\Coins.ps1`；确认 `Debug: +50 coins`。仍偶发 `Run abandoned`。

### G7 · 攻门波次（续3）— **部分通过**

| 项 | 结果 |
|---|---|
| 回 land=2 | **通过**（沉船 HoldKey-S 付成 Wharf → F3 船 → F2；鼠标勾岛） |
| Regular/Dock 门床 | **通过**：`portal baseline … Regular@92/@-134/@-60/@208` + **`Dock@260`** |
| GrantNegatives N9/N10/N11 | **通过**：`N9/N10/N11 -> 1/5`；`negatives=[N9x1,N10x1,N11x1]` |
| N10 对照 | **通过**：`N10 cooldown 8->6.8`（相对 baseline cooldown=8） |
| Border 付钱出征 | **通过**：东 `Border@4` 付后变 `nopay`；骑士≥11 |
| N9 `wave=… count a->b` | **未出**（攻门实战×3 仍 0 条） |
| N11 `hp+1` | **未出**（同上） |

**结论：** baseline + N10 层对照 + 发卡/Grant 已齐；**N9 波次数量 / N11 厚皮实战日志仍缺**（门前有战斗与 Troll，但未打出 `SpawnDefenseWave` 缩放日志）。记卡点后收下一批。

### V3 · 攻门命中（续3）— **通过（Portal）**

| 项 | 结果 |
|---|---|
| `war_trueaim` | **有** |
| 攻门 `[aim] … Portal hit=1` | **通过**（同岛 Regular@92 一带多条；鹿/兔 hit=1 亦有） |

**证据：** `C-retry3-markers.txt`（与 A 共用关键行）。

---
