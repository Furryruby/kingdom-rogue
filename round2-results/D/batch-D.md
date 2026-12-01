# 第 2 轮 · 批次 D 结果

- **机器 / 分支：** yrli · `cursor/v0.6.0-batch-5d82`
- **日期：** 2026-11-30
- **存档：** 槽 3；战役 **VeryHard（诅咒）**；王冠 **0**；G10 在 land=0 完成槽位对照；V1 出航 **0→1**
- **备份：** `KingdomRogue-saves/20261130_125127_round2D`（仅 `global-v35`+cfg；**未含** `BepInEx/config/KingdomRogue/run_*.json`，见假失败）
- **配置：** `DebugHotkeys=true`；`LogDamage=false`；`HarvestBondChance=` / `OfferCards=` / `SetCardStacks=` 空（测完已清）；`TeleportX=0`

---

## D1 · G10 远洋舰队槽位

| 层 | 期望（AC-G10） | 实机 `slots main` / `Boat slots` | 结果 |
|---|---|---|---|
| L0 | A4 W3 K3 F0 P0 | `archer=4 worker=3 farmer=0 pikeman=0 knight=3`；`Archer 6->4` | **通过** |
| L1 | A6 | `archer=6 … knight=3`；`Archer 4->6`（extra archers 2） | **通过** |
| L2 | W4 F1；长枪 0 | `worker=4 farmer=1 pikeman=0`；`Worker 3->4, Farmer 0->1` | **通过** |
| L3 | K4 | `knight=4`；`Knight 3->4` | **通过** |
| L3+海上霸主 | A8 W5 F2 K5 | `archer=8 worker=5 farmer=2 knight=5`；`fleet mult 2.0` | **通过** |

**方法：** 修沉船→Wharf→F3 下水；`SetCardStacks` + `Ctrl+Alt+F6` 设层；`Shift+F3` / `Boat slots` 日志。摇铃：`Debug: rang boat bell`；`Ctrl+Shift+F3` 生成各兵种×8；`[embark] … summoned=True slots[Knight=0/5 Worker=2/5 Archer=0/8 Farmer=1/2]`。

**AC-G10-16 卡面：** F6 显示「大船多 2 个弓手位、1 个工人位、1 个农民位、1 个骑士位」+ 海上霸主「远洋舰队给的船位加成 ×2」；**无**「村民 / 特殊单位 / 折算」字样 → **通过**。

**未全覆盖（本批范围外或未硬做）：** AC-G10-7/11/12/13/14（出航人数到岸对照、读档、降层请下、双人）未逐条验；真实出航人数见 V1：`Sail away with Knight=3 Worker=3 Archer=4` → `Landing #1 … Knight=3 Worker=3 Archer=4`。

---

## D2 · V1 血月登岛

| 项 | 结果 |
|---|---|
| AC-V1-1 三点打表 | **通过**（见下） |
| AC-V1-2 未真熬血月夜 → 无存活/诅咒 | **通过**（`redMoons=0`；无 `Red moon survived`） |
| AC-V1-3 登岛抽卡 | **通过**（登岛后待选已选完） |

**时间线（实机字段）**
1. land=0 血月夜：`[toast] 血月升起了！` / `Nightfall (dawn 5, redMoon=True)` / `Red moon detected tonight`
2. 出航：`Sail away with Knight=3 Worker=3 Archer=4`
3. 登岛：`Land changed 0 -> 1`；`[moon] land=1 phase=day cleared RedMoonTonight reason=land-change (previous island does not count)`
4. 登岛后白天：`[stats] … land=1 night=False redMoon=False`
5. 新岛入夜：`Nightfall (dawn 5, redMoon=False)`（及随后 dawn 6/7 均为 False）

**备注：** 登岛瞬间抽卡 UI 曾短暂仍显示「血月」字样，以日志 `cleared RedMoonTonight` + `redMoon=False` 为准。本段用的是自然血月日程（reign day 对齐 vanilla 表 day 14），非 Ctrl+F11；效果与「血月当天出航」验收一致。

---

## 假失败 / 文档缺口

1. **备份缺 Rogue JSON：** 只拷 `global-v35` 无法恢复 `run_ch0_c2.json`；Ctrl+F9 后岛屿建筑在、肉鸽进度归零。
2. **背包烽火台：** 选中时 ↓/S 放下而非付钱；须 `L` 放下，且距建筑/商店 ≥1 格。
3. **VeryHard + 墙毁：** `walls=0` 时夜里出城/码头极易丢冠；本批两次丢冠后按规则重开并确认王冠 0 / VeryHard。
4. **航行图确认：** 打开地图后需切换到目标岛再确认（点击勾选或 Enter/S/↓）；干等无效。

---

## 收尾

| 交付 | 路径 |
|---|---|
| 本报告 | `batch-D.md` |
| 日志摘录 | `D-log-excerpt.txt` |
| 标记 | `D-markers.txt` |
| 截图 | `D-boat-embark.webp`、`D-F6-fleet-searuler.webp`、`D-V1-sail-bloodmoon.webp`、`D-V1-landing-day.webp`、`D-V1-dawn7-cleared.webp` |

**配置已恢复：** `LogDamage=false`，`OfferCards=` / `SetCardStacks=` / `HarvestBondChance=` 空，`TeleportX=0`，`DebugHotkeys=true`。

**下一批：** 按流程**停在 D，不开 E**。攻门补测仍记在 C，本批未硬补。
