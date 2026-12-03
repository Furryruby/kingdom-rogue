# 第 2 轮 · 批次 C 结果

- **机器 / 分支：** yrli · `cursor/v0.6.0-batch-5d82`
- **日期：** 2026-11-30
- **存档：** 槽 3 北欧 `land=0`；战役 **VeryHard（诅咒）**；王冠 **0**（难度表未叠王冠档）；黎明约 8
- **备份：** `KingdomRogue-saves/20261130_123354_round2C`
- **配置：** `DebugHotkeys=true`；测 V3 时临时 `LogDamage=true`，收尾已关；`HarvestBondChance=` 空；`OfferCards=` 空（测完清空）；`GrantNegatives` 测完清空

---

## C1 · G7 守门负面 N9–N11

| 项 | 结果 |
|---|---|
| AC-G7-11 F6 / 名称层数文案 | **通过**（N9 门庭若市 / N10 门隙 / N11 门卫厚皮 各 1/5，数值按层显示） |
| AC-G7-10 池内可抽到 N11 | **部分通过**（先见二选一出现 `N8/N11`，选中 N11；未把 10 项池抽干） |
| GrantNegatives → N9/N10 | **通路 OK**（`Ctrl+Alt+F8`；日志 `N10 … -> 1/5`、`N9 … -> 1/5`） |
| AC-G7-0~8 攻门波次日志 | **未达成（前置卡住，停）** |

**攻门前置卡点（同一问题 3 次后停）**
1. 东侧 `Border@67 price=4` 白天/夜里均为 **`nopay`**（骑士=2 + Alt+F10 狂战士仍不可付）。
2. 西侧 `Wall4@-67` 不在 `[walls] intact`（仅东墙 `@66`）；西侧无 Border。
3. 全图扫描 + `N10` 已持有期间：**从未**出现 `[negative] portal baseline` / `N10 cooldown` / `N9 wave=` —— 与 `PortalGuard` 只作用于 **Regular/Dock** 且需 `defenseSpawnCooldown>0` 一致 → **本岛当前无可测普通/码头门**（疑已毁或仅剩 Cliff）。

**证据**
- 截图：`C-F6-negatives-N9N10N11.webp`
- 日志：`C-log-excerpt.txt`；标记：`C-markers.txt`

**备注**
- 战役仍为 VeryHard；`portalDefense=1.75`、`portalHp+60`。未动槽 1/2，未开航海批次 D。
- 要补 AC-G7-0~8：需换有 **完好 Regular/Dock 门** 的岛/新局，再出征。

---

## C2 · V3 必中之誓

| 项 | 结果 |
|---|---|
| AC-V3-1 无必中基线（≥30 箭） | **部分**（`LogDamage` 下北欧松鼠/松鸡大量命中击杀；**无** `[aim]`——代码仅在 `PerfectAim/RabbitSnare` 时打 `[aim]`） |
| AC-V3-2 有必中后兔/鹿 100% | **兔：通过**（`[aim] target=Rabbit hit=1` **57/57**）；**鹿：未观察到**（`Deer` aim=0） |
| AC-V3-3 攻门命中 | **跳过**（无普通门可攻，同上） |
| AC-V3-4 神像暴击 | **未测**（本岛无可用弓神像；属 A 补测床） |

**证据**
```
Picked war_trueaim (箭雨/进阶) via=keyboard
[aim] arrow target=Rabbit hit=1   # ×57，miss=0
[aim] arrow target=Troll … hit=0  # 非兔/鹿/门，强制命中不生效（符合实现）
```
- 截图：`C-F6-trueaim-held.webp`（F6 持有必中之誓）

**假失败 / 文档缺口**
- 基线无 `[aim]`：属实现限制，不是操作失败；应用 `LogDamage` 的 Critter/Rabbit killed 作对照。
- 北欧「兔」日志名常为 `CritterVariant_squirrel_*`，击杀仍走 `Rabbit killed`；`[aim]` 归类为 `Rabbit`。
- 鹿需另找可射目标；本段白天窗口未出 `Deer` aim 行。

---

## 收尾

| 交付 | 路径 |
|---|---|
| 本报告 | `batch-C.md` |
| 日志摘录 | `C-log-excerpt.txt` |
| 截图 | `C-F6-negatives-N9N10N11.webp`、`C-F6-trueaim-held.webp` |
| 标记 | `C-markers.txt` |

**配置已恢复：** `LogDamage=false`，`OfferCards=` / `GrantNegatives=` / `HarvestBondChance=` 空，`DebugHotkeys=true`。

**下一批：** 按流程停在 C，**不开 D/E**。补测 G7 攻门 / V3 鹿与攻门命中需先解决「有 Regular/Dock 门」的测试床。
