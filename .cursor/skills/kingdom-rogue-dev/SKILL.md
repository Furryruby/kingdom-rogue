---
name: kingdom-rogue-dev
description: 管理《王国：两位君主》肉鸽 mod（KingdomRogue）的开发、游戏内测试和进度记录。在开发、构建、测试 KingdomRogue，操控游戏验证改动，或更新开发进度文档时使用。改属性、加 Harmony 钩子或调用 FindAll / FindObjectsByType 之前，必须遵守其中的全图搜索与帧时间规则。
---

# KingdomRogue 开发管理

## 开发规则

0. **机器分工**：旧电脑（Windows，用户名 RUBY，游戏装在 `C:\Program Files (x86)\Steam\...`）**永远只做文档**：写需求、更新 `docs/`、推送 Git，不改代码、不编译、不启动或操控游戏。代码实现与游戏内测试只在另一台开发机进行。两边都先 `git pull` 再工作，改完立即推送到 `github`（[Furryruby/kingdom-rogue](https://github.com/Furryruby/kingdom-rogue)）。待实现需求见 `docs/需求_v2_游戏性改动.md`、`docs/难度管理器.md`、`docs/手柄支持.md`。

1. **测试难度**：如果没有需要对怪物要进行测试就选和平难度（Peaceful），否则选择简单难度（Easy）。
2. **跳过开场**：每次进入新存档时，先往左边跑一个屏幕左右（按住左方向键），跳过最开始的开始环节，再开始测试。
3. **卡住三次就停**：如果在一个地方卡住三次以上，先暂停开发，去查找相关游戏内容和 mod 做法（游戏机制、攻略、interop API、其他 BepInEx mod 的实现），进行深度思考，再开始后续的改动。
4. **维护进度文档**：每完成一个功能、修复一个问题或做出设计决定，都更新 [开发进度](C:/Users/RUBY/Desktop/KingdomMod/KingdomRogue/docs/开发进度.md)：已实现内容、测试结论、已知问题、下一步。
5. **帧时间 / 全图搜索**：遵守下面「全图搜索与帧时间」一节。禁止用定时把某一类单位全部找出来再逐个重写；v0.6.0 的神像叠加曾因此在人数变多后每几秒卡一帧（2026-11-30 实机：弓手/工人一拍 40–80ms，关掉定时扫描后平时不再出现）。

## 全图搜索与帧时间

`GameAccess.FindAll<T>()` 就是 `FindObjectsByType`。一次调用的耗时随该类实例数量涨，和「找到之后做的事很少」无关。在「对每个单位」的循环里再调用一次，耗时会变成人数乘以一次全图搜索。2026-11-30 的卡顿就是 `BlessingStack.StatueOn` 在每个弓手、工人身上各找一遍神像。

### 要求

- 单位身上的 mod 数值（冷却、伤害、价格、船舱、城墙名单、神像是否点亮）只在这些时机写：该单位生成、选卡、黎明、入夜、登岛、打掉尽头传送门。实现入口是 `StatApplier.RefreshNow` / `ForceNextTick`，以及 `OnEnable` 上的 spawn hook（同一帧同一类只搜一次）。
- 神像是否点亮用 `BlessingStack` 的缓存。一次刷新开始时 `Invalidate()`，之后所有单位共用这一次查找的结果。禁止在每个单位上再找一遍。
- 数值已经等于目标值就不要写回去。
- 不在 `Update` / 每帧 `Tick` 里对会随王国变大的类型做全图搜索，例如弓手、工人、农民、骑士、敌人、农田、城墙。人变多之后，这种搜索会从感觉不到变成固定抽帧。
- 新增定时全图搜索之前，先说明为什么不能放在上面的时机里，并写明触发条件、类型、频率。条件不成立时必须完全不搜。

### 允许留下的定时搜索

这些不随弓手/工人数量翻倍，条件不成立就不跑。改它们的频率前先看这里。

| 搜索 | 条件 | 频率 |
|---|---|---|
| 门隙 `PortalGuard.TickCooldowns` | 未生效 | 每 10 秒 1 次 |
| 门隙 | 负面在生效 | 每秒 1 次；连续 10 次检测都不生效后回到 10 秒 |
| 流民归心 `HarvestEffects` | 当天名额还没用完 | 每 10 秒 1 次；名额用完后不再搜流民 |
| 特殊金币 `HarvestBond` | 地上有币 | 约每 10 秒 1 次；没有币不搜 |
| 石匠之歌 | 持有该卡 | 每秒 1 次在建工地 |
| 烽火台 | 夜里、点着的每座台 | 每 3 秒 1 次敌人 |
| 盾墙 | 城墙正在挨打且持有该卡 | 最多每 0.5 秒 1 次骑士 |

门隙最多 2 层：1 层冷却为原来的 85%，2 层为原来的 70%。不要再把下限放到 10%。

### 量级（2026-11-30 实机，约 240 帧/秒，平均一帧 4.2ms）

这条不限于全图搜索。任何改动——Harmony 前缀、每帧 Tick、界面重绘、日志、分配带来的垃圾回收——都要按这个量级估一次。

| 玩家实际感受 | 单帧耗时 |
|---|---|
| 每隔 2 秒晃一下，很明显 | 60–110ms，而且会重复 |
| 每隔数秒一小下，仍然能感到 | 40–80ms，而且会重复 |
| 偶尔很小的扰动，整体没问题 | 偶尔一帧 20–25ms；进岛时一次约 100ms |
| 平时看不出来 | mod 摊到每帧约 0.2ms，10 秒内没有 ≥35ms 的重复帧 |

40ms 是这次能感到卡顿的下限。人数一多，本来只有几毫秒的查找会涨到这一档，所以不能用「现在岛上人少、测着不卡」当成通过。

### 后续改动的预算

新改动在稳定游玩里叠进同一帧的耗时，必须显著小于会卡的那一档，留出余量：

- 平时（走路、砍树、骑马）新增的工作，叠在同一帧里不得超过 **10ms**。10ms 大约是 40ms 的四分之一。
- 这 10ms 不得随着单位变多再涨上去。第一岛不卡、第四岛会涨到 40ms 的写法，视为不合格。
- 黎明、入夜、选卡、登岛、打掉尽头传送门，允许一次到大约 **100ms**，但不得每隔几秒再来一次。
- 挂在每次移动、每次受伤、每个单位每帧都会进来的 Harmony 前缀：效果没开时必须立刻返回。里面不能做全图搜索，也不能每次调用都打日志。
- 验收标准见 `docs/验收_帧时间.md`。Reviewer 用那一份，在验收时打开 `Diagnostics.HitchLog` 看日志。

- 需要「现在场上有哪些人」时，优先用生成时登记的名单，或游戏已经维护的列表（例如 `AllPayables`）。只在名单对不上时，才在上面允许的时机里重扫一次。

## 项目速查

- 源码：`C:/Users/RUBY/Desktop/KingdomMod/KingdomRogue/src`
- 设计：`KingdomRogue/docs/肉鸽选项表.md`；进度：`KingdomRogue/docs/开发进度.md`
- 构建并部署：在 `src` 下 `dotnet build -c Release`（自动复制到 `BepInEx/plugins/KingdomRogue`）。游戏运行时 DLL 被锁，需先关游戏；只验证编译用 `-p:CopyToPlugins=false`。
- 启动游戏：`Start-Process steam://rungameid/701160`
- 日志：`BepInEx/LogOutput.log`，游戏运行时被锁，用 `cmd /c "type ..."` 读。
- 配置：`BepInEx/config/com.mod.kingdomrogue.cfg`（`Debug.DebugHotkeys`、`Debug.LogDamage`、`Test.ArcherDamageMultiplier`）。
- API 查询：`KingdomRogue/tools/ApiDump/out/ApiDump.exe find|types|members <参数>`
- 存档：`%USERPROFILE%/AppData/LocalLow/noio/KingdomTwoCrowns/Release`，动之前先备份到 `Desktop/KingdomMod/save_backups/<时间戳>`。测试用 Save Slot 3，不碰槽位 1、2。
- 按住按键（跑图用，游戏需在前台）：`KingdomRogue/tools/HoldKey.ps1 -Key left -Ms 2000`（内部用 WASD，方向键常被吞；骑马约 2 格/秒，镜头有延迟）；computer_key 只能点按，君主走不动。远距离用 Ctrl+F8 传送：先把 cfg `Debug.TeleportX` 改成目标 x（Shift+F11 的 `[prices]` 列出各建筑 x，`kingX` 是君主当前位置）。
- mod 总开关：游戏菜单（Esc 或开始菜单）左上角显示开关，点击或按 F4 切换，状态存在 cfg `General.ModEnabled`。测试时若发现 mod 没反应，先看这里是不是被关了。游戏窗口需要有焦点才收得到 Esc/F4（先点一下游戏画面空白处）。
- 完整热键表以 `docs/交接文档.md` 为准（含航海 F3 系列、难度 Alt+F5 系列、羁绊 Alt+F7/Alt+F10）。出航后要在航行画面按 ↓ 打开岛屿地图并勾选确认，船才会出发，干等无效。
- 游戏操作：方向键移动，下键确认/付钱。调试热键（需 DebugHotkeys）：F8 额外抽卡，Shift+F8 立即抽一个定期负面（K8），Alt+F8 立即抽一个血月诅咒（K9），Ctrl+F8 传送到 `TeleportX`，Ctrl+Shift+F8 清空钱袋，F10 生成弓手，Ctrl+F10 刷一波 `Regular` 敌人（要一入夜就刷，否则走到城墙前天就亮了；游戏窗口必须在前台），Shift+F10 所有城墙设为 1 血（测永恒城墙），Ctrl+Shift+F10 瞬间完成所有在建工程（`ConstructionBuildingComponent.ForceComplete`；不要用 `Scaffolding.CompleteAndRemove`，它只拆脚手架、墙会消失），F11 在君主脚下放烽火台，Shift+F11 把非默认属性/计数写入日志（`[stats]`，读档/登岛前后对比用），Ctrl+F11 强制血月，Ctrl+Shift+F11 强制升级君主 6 格内最近的可升级建筑（`PayableUpgrade.UpgradeNow`，无视区域/付费限制，用来在树林里建农舍等；之后配合 Ctrl+Shift+F10 瞬间建完），F5 只给已解锁的融合/王卡（不用 F12，那是 Steam 截图键），Shift+F5 打开/关闭传承面板，Ctrl+F5 +100 传承点，F9 给出 cfg 里 `Debug.OfferCards` 列的卡（逗号分隔 id，无视前置，最多 6 张，改 cfg 后无需重启；被替换的正常抽卡会退回待选），Shift+F9 立即触发鹿群迁徙，Ctrl+Shift+F9 +50 金币，Ctrl+Shift+F7 模拟一次登岛（把王国现有弓手/骑士/工人/农民/长枪兵当作随船人员结算航海效果和老兵），Ctrl+F9 重置本局（重新从开局抽卡，不用新存档）；F6 详情，F7 折叠抽卡面板，1-6 选卡，R 重抽（v4 起恶魔契约已取消；「先见」二选一面板按 1/2）。
- 验收按 `docs/测试标准.md` 执行，四项必查：及时生效；读档/登岛/跨黎明后仍保留；DLC 地图上也生效；生效范围（本局全局 / 本岛 / 每晚）与设计一致。

## IL2CPP 注意事项

- IMGUI 大量方法被裁剪，只用 `GUI.Label(Rect, string, GUIStyle)`；填充色用带 background 的 GUIStyle。
- 注入的 MonoBehaviour 中，参数或返回值含托管类型的方法要加 `[HideFromIl2Cpp]`。
- 世界物体排序低于君主会被雾层盖住：用君主的 sortingOrder，靠更深的 z 放在单位后面。

## 版本迭代

每次版本迭代先按 `.cursor/rules/version-workflow.mdc` 和 `docs/workflows/three-agent-harness.md` 走完 A → 用户确认 → B 实机自测 → C 独立验收。下面的步骤只是 B 在标准冻结之后的实机循环。编译通过、推送、改使用说明，都不算这一版完成。

## 测试流程

1. 改代码，`CopyToPlugins=false` 先编译通过。
2. 关游戏，正式构建部署，启动游戏。
3. 进入测试存档（新存档按规则 1、2），用调试热键快速制造测试条件。
4. 读日志确认补丁加载和行为，必要时截图。
5. 用户可能同时在操作游戏：发按键或重启游戏前先截图确认状态。
6. 更新进度文档。
7. 改动碰到每帧逻辑、Harmony 热路径或全图搜索时，按 [帧时间验收](docs/验收_帧时间.md) 留 `[hitch]` 日志给 Reviewer。平时预算是同一帧新增不超过 10ms，且不得随人数涨到 40ms。

### 原版条件速查（制造测试条件用）
- **农舍 / 农民**：主基地（城堡）升级 4~5 次，并且城墙向外扩张至少两层后，才会出现农舍，之后可在农舍买农民。要测农民相关卡（如勤勉农夫），先走完这个流程，别在领地外的农舍上硬付钱。
- **流民归心**：拿卡后直接观察一段时间，看营地的流民是否自己跑回基地（城堡附近）即可。
