# 第 2 轮 · 批次 B · V5 补测（钩修复后）

- **机器 / 分支：** yrli · `cursor/v0.6.0-batch-5d82`
- **日期：** 2026-11-30
- **存档：** 槽 3（`ch0_c2`）北欧 `land=0`；恢复备份 `KingdomRogue-saves/20261130_020046_round2B` 后新王朝重开
- **战役难度：** VeryHard（原版「诅咒」）；**王冠等级 0**（确认开始；非「没有皇冠就没有国王」失败态——君主头上仍有金冠）
- **DLL：** `KingdomRogue.dll` 2026-11-30 02:07（含 `ReceiveFarming` 点回绕掉落）
- **配置：** `DebugHotkeys=true`，`LogDamage=false`，测时 `HarvestBondChance=1`，**测完已清空**
- **未测：** G6（已通过）；未开批次 C

---

## 结论

| 项 | 结果 |
|---|---|
| 进槽 3 / mod 开 / 王冠仍在 | **通过**（新王朝传承→王冠 0→进局；非丢冠失败屏） |
| 丰收 tier≥2、有田/农民 | **通过**（`丰收=16` Ⅰ✔Ⅱ✔，`harvest tier=2`，`farmers=4 farmlands=22`） |
| `HarvestBondChance=1` 农田自然掉落 `(farm)` | **通过**（盔甲 + 特殊金币均带 `(farm)`） |
| 侍从/骑士捡特殊金币 | **通过**（侍从捡到，cap/atk/portal 加成） |

---

## 证据

日志摘录：`B-V5-retry-log-excerpt.txt`

```
[bond] harvest armor dropped at x=8 (farm)
[bond] harvest special coin #1 dropped at x=8 (farm)
[bond] special coin #1 assigned to Squire_norselands P2 [73] ...
[bond] harvest special coin #1 picked by Squire_norselands P2 [73] cap 6->12 atk 4->6 portal 1->3 (holds 1, coins 6)
```

前置快照（Shift+F11）：
- `[synergy] … 丰收=16(Ⅰ✔Ⅱ✔)`
- `[bond] … harvest tier=2 …`
- `[farm] farmers=4 farmlands=22 …`

操作摘要：
1. 传承确认 → 王冠 0 / 祝福先知 → 开局抽到并叠满 `harvest_market`；`Ctrl+Alt+F6` 施加 `SetCardStacks`（伐木/沃土/粮仓/勤勉等）至丰收 16 点。
2. 君主停城内；短 `Ctrl+F7` ×20 跨过白天收获窗口后立刻回 ×1。
3. 首次真正收获即出盔甲与特殊金币；侍从捡币日志如上。
4. cfg `HarvestBondChance` 已清空。

---

## 备注

- 相对 `batch-B.md` B2「未达成」：旧钩只挂 `DropCoins`（协程 postfix 可能永不跑）；本补测验证 `ReceiveFarming` 点回绕路径有效。
- 「王冠 0」是难度等级显示，不是丢冠；丢冠失败文案为「没有皇冠就没有国王」。
