---
name: kingdom-rogue-dev
description: 管理《王国：两位君主》肉鸽 mod（KingdomRogue）的开发、游戏内测试和进度记录。在开发、构建、测试 KingdomRogue，操控游戏验证改动，或更新开发进度文档时使用。
---

# KingdomRogue 开发管理

## 开发规则

0. **机器分工**：旧电脑（Windows，用户名 RUBY，游戏装在 `C:\Program Files (x86)\Steam\...`）**永远只做文档**：写需求、更新 `docs/`、推送 Git，不改代码、不编译、不启动或操控游戏。代码实现与游戏内测试只在另一台开发机进行。两边都先 `git pull` 再工作，改完立即推送到 `github`（[Furryruby/kingdom-rogue](https://github.com/Furryruby/kingdom-rogue)）。待实现需求见 `docs/需求_v2_游戏性改动.md`、`docs/难度管理器.md`、`docs/手柄支持.md`。

1. **测试难度**：如果没有需要对怪物要进行测试就选和平难度（Peaceful），否则选择简单难度（Easy）。
2. **跳过开场**：每次进入新存档时，先往左边跑一个屏幕左右（按住左方向键），跳过最开始的开始环节，再开始测试。
3. **卡住三次就停**：如果在一个地方卡住三次以上，先暂停开发，去查找相关游戏内容和 mod 做法（游戏机制、攻略、interop API、其他 BepInEx mod 的实现），进行深度思考，再开始后续的改动。
4. **维护进度文档**：每完成一个功能、修复一个问题或做出设计决定，都更新 [开发进度](C:/Users/RUBY/Desktop/KingdomMod/KingdomRogue/docs/开发进度.md)：已实现内容、测试结论、已知问题、下一步。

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

## 测试流程

1. 改代码，`CopyToPlugins=false` 先编译通过。
2. 关游戏，正式构建部署，启动游戏。
3. 进入测试存档（新存档按规则 1、2），用调试热键快速制造测试条件。
4. 读日志确认补丁加载和行为，必要时截图。
5. 用户可能同时在操作游戏：发按键或重启游戏前先截图确认状态。
6. 更新进度文档。

### 原版条件速查（制造测试条件用）
- **农舍 / 农民**：主基地（城堡）升级 4~5 次，并且城墙向外扩张至少两层后，才会出现农舍，之后可在农舍买农民。要测农民相关卡（如勤勉农夫），先走完这个流程，别在领地外的农舍上硬付钱。
- **流民归心**：拿卡后直接观察一段时间，看营地的流民是否自己跑回基地（城堡附近）即可。
