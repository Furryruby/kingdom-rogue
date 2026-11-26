# 验收 v4（分支 `v4-ui`：K1 / K2 / K14 / K15 / K16 暂停与负面页）

只做了编译验证（`dotnet build -c Release -p:CopyToPlugins=false`，0 错误），**未进游戏**。下面是给测试者的步骤与预期日志（`BepInEx/LogOutput.log`）。

## K1 野外塔手柄付钱
1. Insert 打开调试模式（`[pad] pay press` 诊断日志只在调试模式下输出，最多 2 秒一行）。
2. 原版图，开局先过一次抽卡（手柄自动进入 mod 模式），选完后走到野外需要付钱启用的塔，手柄按住 A / ↓ 付钱。
3. 预期：能正常投币启用；键盘 ↓ 同样正常。
4. 日志：选完卡后有 `[pad] game input restored: Player0: Default 1/1 ...`（Default 全部为开，Menu 保持游戏自己的状态）；在塔前按 A 有 `[pad] pay press (game mode): blocking=False maps=[Player0: Default n/n ...] selected=<塔名>[类型]@x price=… pay|nopay`。
   - 若仍付不了钱：看这一行。`blocking=True` 或 Default 不是全开 = mod 仍在屏蔽（附日志反馈）；`selected=none` / `nopay` = 游戏本身没有选中或不允许付（与手柄屏蔽无关，需另查该建筑）。

## K2 P2 手柄抽卡
1. 旧 cfg 第一次启动后 `[Gamepad] AllowP2` 自动变为 `true`，`ConfigVersion = 1`。
2. 本地双人，两个手柄。出卡时（或 F8）只用 P2 手柄：←→ 移焦点、A 选卡；再 F8 一次，用 P2 的 X 重抽。
3. 预期：P2 能完成选卡和重抽（重抽扣 1P 钱袋的金币，与键盘 R 相同）；两个手柄几乎同时按 A 只选 1 张。
4. 日志：P2 加入后出现 `[pad] rebuilt: 2 usable pad(s), owners=Player0(0) Player1(1) | … owner=Player0 | … owner=Player1`；`[offer] OPEN …` 后只有一条 `Picked …`。

## K14 王冠全部解锁（测试开关）
1. cfg `[Difficulty] UnlockAllCrowns = true`（或开局前按 Insert 打开调试模式），新王朝进王冠面板。
2. 预期：能选到 15 级，面板显示「测试：全部解锁　真实进度 0–N 级，不会改写」；关掉开关后面板恢复为原来的已解锁范围。
3. 日志：`[difficulty] crown=15 chosen (selectable 0-15, real unlock N, test unlock-all)`。在测试解锁的等级通关：`campaign won at crown=… (above the real unlock …): meta unchanged`。

## K15 王冠面板祝福纵向排列
- 3 个祝福上下各一行；键盘和手柄都是 ↑/↓ 选祝福、←/→ 改等级，选中行左侧金条 + ▶ + 高亮（手柄模式下另有金色焦点框），1-3 / 鼠标点击仍可用。

## K16 详情面板暂停 + 负面效果页
1. 普通游戏中按 F6：画面静止，日志 `[details] open …` 和 `Contract pause: timeScale 1 -> 0`；再按 F6：`[details] closed …`、`Contract pause released (contract resolved): timeScale=1`。
2. F8 出卡（已暂停）后开关 F6 两次：只有 `[details] open/closed … draftPending=True`，**没有** `Contract pause released`；选完卡后才释放。
3. Tab / Shift+Tab（手柄 LB/RB）在「本局强化 / 流派羁绊 / 负面效果」间切换；负面效果页显示「定期负面 / 血月诅咒：待 K8/K9 实现」和难度管理器当前等级效果（王冠 N 级、累计数值、实际倍率、规则列表）。
4. K8/K9 接入点：`Run/NegativeEffects.DescribeLines()`（返回每个负面效果一行）。

### K16 补：详情面板自动进入手柄模式
1. 插手柄、不在手柄模式时按键盘 F6：底部出现绿色「● 手柄模式」提示条，日志 `[pad] mod mode ON (details), blocking=True maps=[Player0: Default 0/n …]`；约 0.15 秒后手柄 ↑↓ 滚动、LB/RB 翻页可用，君主不动。
2. 手柄 B 或 Y（或键盘 F6）关闭详情：日志 `[pad] mod mode OFF (waiting for buttons to be released)`，松开所有手柄键后 `[pad] game input restored: Player0: Default n/n …`，之后手柄能正常移动、付钱（不会因为关闭时按着 B 而立刻付钱）。
3. 先按 View 进入手动手柄模式，再按 Y 打开、B 关闭详情：关闭后**仍留在手柄模式**（与原来一致），再按 B / View 才退出。
4. 抽卡中（已自动进手柄模式）开关详情：手柄模式不中断，选完卡才退出。
