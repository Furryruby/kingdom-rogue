# 第 2 轮 · 批次 B 结果

- **机器 / 分支：** yrli · `cursor/v0.6.0-batch-5d82`
- **日期：** 2026-11-30
- **存档：** 槽 3 北欧 `land=0`；VeryHard（诅咒）；王冠 15；农田床（农民 4 / 田 18 / 农舍×3 lv2）
- **备份：** `KingdomRogue-saves/20261130_020046_round2B`
- **配置：** `DebugHotkeys=true`，**`LogDamage=false`**（测卡顿后保持）；测 V5 时 `HarvestBondChance=1`，测完已清空
- **卡顿：** 分帧修复后复测见 `hitch-check.md` → 规律大卡减轻后恢复本批

---

## B1 · G6-8 白天干活 + 无 noon raid（AC-G6-7 / AC-G6-8）

| 项 | 结果 |
|---|---|
| 负面定期池抽干（无 N6） | **通过**（`periodic pool exhausted`） |
| ≥3 完整白天 `[work] dawn/noon/dusk` | **通过**（本段推进约黎明 35→38；农民 4/4，正午弓手可出墙） |
| 无 `noon raid` / `N6` | **通过**（本批摘录计数 0） |

**证据**
- 截图：`B1-farm-dawn38.webp`
- 日志摘录：`B-log-excerpt.txt`（`[work] dawn/noon/dusk`、`pool exhausted`、`clock speed x20→x1`）
- Shift+F11：`farmers=4 farmlands=18`；`harvest tier=2`

**备注**
- 君主加速期间保持城内；×20 后已切回 x1。
- 定期负面已满层（界面「负面 43」）；N8 歉收仍在改产量，不影响 G6 判定。

---

## B2 · V5 丰收羁绊掉落（AC-V5-1 / V5-2）

| 项 | 结果 |
|---|---|
| 丰收 Ⅰ/Ⅱ 点数 | **通过**（`丰收=14`，`harvest tier=2`） |
| `HarvestBondChance=1` 下农田自然掉落 `(farm)` | **未达成**（多日/大量 N8 `ReceiveFarming` 仍无任何 `[bond] harvest … (farm)`） |
| 调试生成盔甲 / 特殊金币 | **通路可用**（见下） |

**证据（调试通路，非农田触发）**
```
[bond] harvest armor dropped at x=0 (debug)          # Ctrl+Alt+Shift+F12
[bond] harvest special coin #1 dropped at x=0 (debug) # Ctrl+Alt+F12
[bond] harvest special coin #1 picked by Knight_norselands P1 [90] cap 8->14 atk 6->8 portal 2->4
```

**假失败 / 前置发现**
- 农田侧：`DifficultyHooks` 的 N8 打在 `Farmland.ReceiveFarming`（日志极多），但 `HarvestBond` 挂在 `Farmland.DropCoins` postfix——本局 **从未出现 `(farm)` 掉落日志**，即使 `HarvestBondChance=1`、tier=2、田在产金。
- 与 `docs/验收_v5.md` 旧结论一致：自然农田样本难出；本轮在强制 100% 下仍 0 → **更像钩子未接到实际产金路径**，不是概率问题。
- 调试热键 `Ctrl+Alt(+Shift)+F12` 可验证掉落物与骑士捡币加成；**不能替代 AC 的农田触发**。
- 测完已将 cfg `HarvestBondChance` 清空。

---

## 收尾

| 交付 | 路径 |
|---|---|
| 本报告 | `batch-B.md` |
| 卡顿复测 | `hitch-check.md` |
| 日志摘录 | `B-log-excerpt.txt` |
| 截图 | `B1-farm-dawn38.webp` |

**下一批：** C 攻门床（B 按流程可停；V5 工程债另补测）。  
**工程跟进（已改代码）：** `HarvestBond` 在 `ReceiveFarming` 耕作点回绕时触发掉落（保留 `DropCoins` 作备份并去重）。部署后需重开槽 3 新王朝再验 `[bond] harvest … (farm)`。  
**注：** 退出部署时槽 3 出现「没有皇冠就没有国王」本局结束，补测前按规则重开并再确认难度。
