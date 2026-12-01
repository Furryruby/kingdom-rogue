# 第 2 轮 · 批次 E 结果

- **机器 / 分支：** yrli · `cursor/v0.6.0-batch-5d82`
- **日期：** 2026-11-30
- **存档：** 槽 3；战役 **VeryHard（诅咒）**；王冠 **0**；land=1；黎明 8→9 测完
- **备份：** `KingdomRogue-saves/20261130_133407_round2E`
- **配置：** `DebugHotkeys=true`；`LogDamage=false`；`AllowP2=true`；`OfferCards=` / `HarvestBondChance=` / `SetCardStacks=` 测完已清；`TeleportX=0`

---

## 硬前置 · 物理 2P

| 项 | 结果 |
|---|---|
| 设备 | 1× Xbox 360 手柄（Rewired **P1:XInput**）+ 键盘接 2P |
| 接入 | 局内按 **`J`** →「检测到额外的控制器 —— 进入分屏模式吗？」→ 选「进入分屏模式」→ 2P 选君主再按 **`J` 开始** |
| 证据 | 水平分屏；两位君主同图；黎明 9 `[difficulty] equiv day +1.3 (coop ×1.3, …)` |

**未阻塞。** 第 1 次按 `J` 即出分屏提示并成功进 2P。

---

## E1 · B1/B2 双人钱袋

| AC | 结果 | 证据 |
|---|---|---|
| AC-B1-1 钱袋≥Ⅰ 双方 Hermes | **通过** | `SetCardStacks=eco_hermes:1,eco_interest:1,eco_morale:1,eco_windfall:1` + Ctrl+Alt+F6 → `econ=8 purseLevel=2`；`[purse] player=0 bag Bag->Hermes reason=purse level 1`；`player=1 … Bag->Hermes reason=purse level 1`；HUD「钱袋 II · 备用 …/60」 |
| AC-B1-2 中途加入 `reason=p2 joined` | **未覆盖** | 先接 2P、后升钱袋；双方均为 `purse level 1`，未走 `p2 joined` 分支 |
| AC-B1-5 共用备用池 | **部分通过** | P1 溢出：`[purse] overflow player=0 -> spare …/60`（最高见 38/60）；**无** `player=1` 溢出（2P 全程 `coins2P=0`；`Ctrl+Shift+F9` 只 `GiveCoins(MainPlayer)`） |
| AC-B2 抽卡操作 | **部分通过** | F8 出卡；R 重抽；键盘选 `eco_guild`（`Picked … via=keyboard`）。`[pad] panel input owners=[P1:XInput Gamepad]`；Rewired `Player1:` 映射空。本机无第二手柄，**未**做「只用 2P 手柄」严格 AC-B2-1 |

---

## E2 · G9 合计×½

| AC | 结果 | 证据 |
|---|---|---|
| AC-G9 morale | **通过**（2P 金币为 0 的合算形态） | `[morale] coop coins=50+0 gems=0+0 -> +25%`；`65+0 -> +33%`（合计×½，上限 60% 未触） |
| AC-G9 bank | **通过** | Dawn 9：`[bank] interest coop base=65+0 rate=8%x0.5 -> 2 (cap 4)`；HUD 国库 2；toast「皇家银行：+2 利息存进国库」 |
| AC-G9-11 卡面/F6 文案 | **通过** | F6：皇家银行 / 金库士气 / 赫尔墨斯等行含「双人：两人合计 ×½」 |

未单独造「20+20」「0+40」金币分配；`coins+0` 已覆盖「两人合计再 ×½」公式（等价 AC-G9-2 形态）。

---

## E3 · B3 确认框 / 先见

| AC | 结果 | 证据 |
|---|---|---|
| 先见面板（双人局） | **通过** | Alt+F8：`[negative] 先见 panel OPEN options=R5,R6`；面板开着时 ↓/S 未关面板；键盘 `2` → `先见 picked R6 via=keyboard` |
| 无先见「已生效」确认框 | **本床未测** | 传承已购先见（`foresight=True`）；未卸先见硬测 confirm |
| 2P 手柄关面板 | **未测** | 仅一物理手柄挂 P1；键盘 2P 可关先见/抽卡 |

---

## 假失败 / 文档缺口

1. **接本地 2P：** 局内按 **`J`**（键鼠+手柄 / 双键盘）；或暂停菜单 Co-op。不是只插手柄干等。
2. **Rewired `Player1:` 映射可为空：** 键盘 `J` 接上的 2P 在游戏里有效（分屏、第二君主），但 `[pad] panel input owners` 往往只有 `P1:XInput`；测「只用 2P 手柄」需要**第二物理手柄**。
3. **调试 +50 金只给 MainPlayer：** 无法直接给 2P 灌钱；测 2P 溢出备用需 2P 自己捡币或第二手柄丢币。
4. **VeryHard + `walls=0`：** 双人仍可能在城外过夜；尽量传送进城，丢冠=失败重开。

---

## 收尾

| 交付 | 路径 |
|---|---|
| 本报告 | `round2-results/E/batch-E.md` |
| 日志摘录 | `E-log-excerpt.txt` |
| 标记 | `E-markers.txt` |
| 截图 | `E-2p-active.webp`、`E-purse-II-splitscreen.webp`、`E-F6-coop-half.webp` |

**配置已恢复：** `LogDamage=false`，`OfferCards=` / `SetCardStacks=` / `HarvestBondChance=` 空，`TeleportX=0`，`DebugHotkeys=true`，`AllowP2=true`。

**下一批：** 按流程**停在 E，不开 F**。
