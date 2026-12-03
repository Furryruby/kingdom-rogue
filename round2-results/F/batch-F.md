# 第 2 轮 · 批次 F 结果

- **机器 / 分支：** yrli · `cursor/v0.6.0-batch-5d82`
- **日期：** 2026-11-30
- **存档：** 槽 3；战役 **VeryHard（诅咒）**；测 ALL-1 持卡局王冠 **16**（G8）；收尾 Ctrl+F9 后王冠 **0**
- **备份：** `KingdomRogue-saves/20261130_134843_round2F`
- **配置：** `DebugHotkeys=true`；`LogDamage=false`；`OfferCards=` / `HarvestBondChance=` / `SetCardStacks=` **测完已清**

---

## F1 · AC-ALL-1 五种进入

持卡准备：`SetCardStacks` + `Ctrl+Alt+F6` → 丰年、伐木 2、市集 2、弓神像祝福、2 融合、经济/国库套件等；`GrantNegatives` N9–N11。基线见 `F-baseline.txt`。

| 进入 | 结果 | 证据 |
|---|---|---|
| 读档，同一座岛 | **通过** | 存档退出再进：`Run loaded … picks=18 dawns=12`；`[synergy] 国库=10✔ 丰收=15✔✔ …`；无误弹「羁绊失效」 |
| 乘船到（另一）岛 | **通过** | `Sail away with Worker=3` → ↓ 开航行图 → 右切岛 → 勾选确认 → `Land changed 1 -> 0 (new=False, visited=[0,1])`；`Landing #3`；登岛后 synergy 仍 国库=10 / 丰收=15 / 箭雨=5 / 铁壁=8（`F-after-sail.txt`、`F-ALL1-sail-land0.png`） |
| 读档，另一座岛 | **通过** | 在 land=0 回菜单再「继续」：`land=0`；synergy 不变（`F-ALL1-reload-land0.txt`） |
| 新开一局 | **通过** | `Ctrl+F9` → `Run abandoned`；`dawn=0 picks=0`；`[synergy] … 全部 0 / purseLevel=0`（`F-ALL1-newrun.txt`）；传承+王冠面板可正常确认开局 |
| 回主菜单后再开新局 | **通过** | Esc 回主菜单 →「继续游戏」→ 再 `Ctrl+F9`；HUD「黎明 0 / 强化 0」；再次进入传承「新王朝开始」空局 |

**备注：** 乘船段目标岛为已访问的 land=0（`new=False`），验收点是换岛后点数/羁绊/钱袋不丢、无重复发奖；本床 `visited=[0,1]` 已无未访问岛可测 `new=True`。

---

## F2 · 中文字体最长条

| 截图 | 内容 |
|---|---|
| `F-F6-negatives-long.png` | F6 负面页最长中文（含 N9–N11 等） |
| `F-F6-picks-plenty-market.png` | F6 已选：丰年 / 丰收集市等 |
| `F-F6-bonds-G5.png` | F6 羁绊页 5/11 与钱袋档 |
| `F-negatives-toast-long.webp` | 负面 toast 长句 |

肉眼：卡面/F6/负面最长条**未见裁切**。

---

## F3 · G4 / G5 / G8 文案补截

| 项 | 结果 | 证据 |
|---|---|---|
| G4 丰收集市 / G3 伐木卡面 | **通过** | `F-G4-market-G3-lumber-cards.png` |
| G5 羁绊 5/11、钱袋 8/16/24/32 说明 | **通过** | `F-F6-bonds-G5.png` |
| G8 王冠 16 HUD | **通过** | `F-G8-crown16-hud.png` |
| G8 F6 王冠 16 效果 | **通过** | `F-G8-F6-crown16-effects.png` |
| G8 丰年「每 5 天」@ 王冠 16 | **通过** | `F-G8-plenty-every5.png`；日志 `Periodic draft +2 at dawn 15 (every 5)` |

---

## 假失败 / 文档缺口

1. **航行图必须手动勾岛（已写入前置 §1/§6/§9）：** 出航后干等无效；↓ 开图 → 左右选**另一岛** → 勾选/Enter/S。本批自动化下 **鼠标点勾选** 比纯键盘确认更稳。
2. **模拟登岛不能代替选岛：** 中途 `Ctrl+Shift+F7` 曾导致 XXVI 航行 splash 软锁（Esc 难出菜单）；需优雅退出重开。前置已写「模拟登岛不代替选岛」。
3. **F2 SailAway 可能仍报 `WaitingForPassengers`：** 以日志 `Sail away with …` 为准；出现后再立刻 ↓ 开图。
4. 未开发布包批次 G；未硬补 A/C 缺门/缺神像。

---

## 收尾

| 交付 | 路径 |
|---|---|
| 本报告 | `round2-results/F/batch-F.md` |
| 日志摘录 | `F-log-excerpt.txt`、`F-baseline.txt`、`F-after-sail.txt`、`F-ALL1-*.txt` |
| 截图 | `F-F6-*`、`F-G4-*`、`F-G8-*`、`F-ALL1-sail-land0.png` 等 |

**配置已恢复：** `LogDamage=false`，`OfferCards=` / `SetCardStacks=` / `HarvestBondChance=` 空，`DebugHotkeys=true`。

**下一批：** 按流程**停在 F，不开 G**。
