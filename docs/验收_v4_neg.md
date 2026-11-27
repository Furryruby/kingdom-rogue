# 验收：v4-neg（K7 取消契约 / K8 定期负面 / K9 血月诅咒 / K16 负面效果页 / 先见）

分支 `v4-neg`。日志：`BepInEx/LogOutput.log`（mod 行带 `[KingdomRogue]`）。调试热键需 cfg `Debug.DebugHotkeys = true`（或游戏内按 Insert）。
加速测试：Ctrl+F7 快速时钟；Ctrl+F11 强制血月；Ctrl+F10 刷一波敌人；Shift+F11 写 `[stats]` + `[negative]` 快照。

---

## K7 取消恶魔契约

| # | 步骤 | 预期 |
|---|---|---|
| 7.1 | 新开一局，过 3、6、9 个黎明 | 不再出现契约面板；HUD 没有「契约 N」；日志没有 `contract` 字样的抽卡（`[offer] OPEN kind=` 只有 `draft` / `heirloom`） |
| 7.2 | 新开一局，选王冠 11 级以上，登上新岛 | 不再强制获得诅咒卡；F6「本局强化」页没有「契约」「诅咒」分组 |
| 7.3 | 王冠面板 / F6「负面效果」页的难度部分 | 不再出现「契约代价 / 契约档 / 诅咒卡」；11 级显示「城墙与骑士血量 -15%」（K11 新表，见 `验收_v4_diff.md`） |
| 7.4 | cfg `Debug.OfferCards = fus_bloodhunt,fus_sappers,fus_loneking,fus_usurp,fus_plenty`，按 F9 | 5 张融合卡可选，名称为 猎血 / 工兵营 / 孤王 / 篡位 / 丰年 |
| 7.5 | 选「篡位」 | 立即获得 1 张随机王卡；日志 `Usurp: gained king_xxx (kings a/b)`；王卡已满时 `gained none` |
| 7.6 | 有「丰年」后到第 4 / 8 个黎明 | 日志 `Periodic draft +2 at dawn 8`；连续两次抽卡 |
| 7.7 | 有「工兵营」后 Shift+F11 | `[stats]` 中 `WorkerWorkTimeMult` ≤ 0.5 |
| 7.8 | 传承商店 | 原「恶魔行家」显示为「先见」，价格 20 不变；已买过的存档仍是已购买 |
| 7.9 | **旧存档迁移**：用 main 分支的一局（已签 pact_blood / pact_greed、持有 curse_leak，最好有一份未签契约在面板上）切到本分支读档 | 日志一行 `contract migration: pact_blood -> fus_bloodhunt; pact_greed -> 20 coins; curse_leak removed; open contract offer [...] discarded (+20 coins)`；屏幕提示「恶魔契约已取消…」；钱袋 +20；F6 里 猎血 出现在原契约的位置；再读一次档：`contract migration` 不再出现（只迁移一次） |
| 7.10 | 暂停仍正常：F6 打开 / 关闭 | 日志 `Contract pause: timeScale 1 -> 0`，关闭后恢复；抽卡面板打开时开关 F6，抽卡仍保持暂停 |

## K8 定期负面（N1–N8）

| # | 步骤 | 预期 |
|---|---|---|
| 8.1 | 新局过到第 4 个黎明 | 只有定期抽卡，没有负面（第一次在第 8 天） |
| 8.2 | 第 8 个黎明 | 定期抽卡 + 抽到 1 个负面；屏幕一次提示「定期负面：蜂拥 1/5（小怪数量 +10%）」；日志 `[negative] N1 蜂拥 -> 1/5 (day 8)`（编号/名称随机） |
| 8.3 | 第 12、16… 个黎明 | 每次再抽 1 个；已满层的不会再抽到；全部满层时日志 `[negative] periodic pool exhausted` |
| 8.4 | Shift+F8（调试） | 立即抽一个定期负面，日志 `Debug: draw periodic negative now` + `[negative] Nx ...` |
| 8.5 | N1 蜂拥：入夜刷怪 | 日志 `[difficulty] AddEnemies TrollWeak ... mult a->b ... N1x1.1`（不需要 LogDifficulty） |
| 8.6 | N2 坚皮（建议用 Shift+F8 叠满 5 层）+ LogDamage | 小怪生成时 `[negative] N2 hard skin: TrollWeak +1 hp` |
| 8.7 | N3 面具成群（11-27 起替换贪婪成群）：入夜 | `[negative] wave <名> (Regular): TrollMedium+2n -> m enemies` |
| 8.8 | N4 断弦 / N5 怠工：Shift+F11 | `[stats]` 中 `ArcherCooldownMult` = 1+0.05n、`WorkerWorkTimeMult` = 1/(1−0.1n)（与卡牌相乘） |
| 8.9 | N6 白日骚扰：白天过中午 | `[negative] N6 noon raid: 2n small trolls (n/side, 2 as vanilla portal waves) at L(portal wave), R(portal wave)`（11-27 起走原版 `SpawnWave`；某侧刷不出时退回旧做法，显示 `L@x(edge)`）；屏幕提示「白日骚扰」；同一天不重复。这批小怪白天不撤退：`Troll.ShouldRetreat` 白天对它们返回 false（携带战利品的除外），第一次压制时日志 `[negative] N6 raider TrollWeak @x: daytime retreat suppressed until nightfall`；入夜后清除标记，按普通夜怪处理，第二天黎明照常撤退。**需目测**：中午到傍晚之间它们一直朝城墙走 |
| 8.9b | 读档后白天不撤退（判断为原版行为，记录） | 夜里刷的怪在黎明自动存档里被保存，读档后白天仍留在城墙边。推测原因在原版存档（未在游戏内单独复现）：`EnemyData` 只存 `shouldRetreat`，不存 `retreatAtDawn`；黎明的撤退由 `Enemy.HandleOnDayStart` 在黎明那一刻触发，读档时黎明已经过去不会再触发，存档时还没被标记撤退的怪读回来就不会走。mod 没有任何代码改写 `shouldRetreat` / `retreatAtDawn` / `EnemyManager.Retreat`（R9 王冠猎手的标记在黎明清空，读档后也是空的；N6 标记只在当天中午到入夜之间存在；Ctrl+F10 用的是原版 `SpawnWaveImmediate`） |
| 8.10 | N7 朽墙：入夜 | `[negative] N7 wall decay: k walls lost h hp (10n% of max each, min 1 left)`；城墙血量下降但不会被打到 0 |
| 8.11 | N8 歉收：白天看农田收获 | 偶尔出现 `[negative] N8 poor harvest: farm 2 -> 1 (15%)`；产出为 1 时不再扣 |

## K9 血月诅咒（R1–R10）

| # | 步骤 | 预期 |
|---|---|---|
| 9.1 | 熬过一个血月（Ctrl+F11 强制血月，撑到天亮） | 黎明额外抽 1 个强负面：屏幕提示「血月诅咒：xx 1/n（…）」；日志 `Red moon survived` 之后 `[negative] Rx 名称 -> 1/n (day d)` |
| 9.2 | Alt+F8（调试） | 立即抽一个血月诅咒 |
| 9.3 | R1 血潮加速 + LogDamage | `[difficulty] speed ... (x1.10)`（王冠速度规则会再乘上去） |
| 9.4 | R2 凶年：过一个黎明后入夜 | K28 起：黎明日志 `[difficulty] equiv day +x (..., R2 ×1.1) -> total`；入夜 `AddEnemies ... day a->b ... equivN`（b ≈ a × 等效天数/实际天数） |
| 9.5 | R3 掠夺（K35 起改为「小怪多抢几次才回去」，取代 K23 的君主受击多掉金币）：反复 Alt+F8 直到抽到 R3（有「先见」时在二选一里选 R3），夜里在墙外让小怪打中君主、掉出金币让小怪去捡 | 小怪第 1 次捡到金币：金币直接消失，小怪**不回头**继续进攻；日志 `[negative] R3 掠夺: troll swallowed coin 1/n (TrollWeak @x, drops 1 on death)`；捡满 n 次后第 n+1 次才按原版抱着金币往回跑（无 R3 日志） |
| 9.5b | R3 打死吞过金币的小怪 | 死的位置额外蹦出 k 枚金币（k = 它吞掉的数量，若它正抱着 1 枚则原版那枚也掉）；日志 `[negative] R3 掠夺: troll died, dropped k swallowed coin(s) @x` |
| 9.5c | R3 不影响的怪和物品：偷王冠怪抓君主 / 强壮巨怪、鱿鱼捡金币 / 小怪捡宝石 | 都是原版行为，没有 R3 日志 |
| 9.5d | R3 读档：夜里有小怪抱着金币时存档再读档 | 读档后那只小怪照常抱着金币（读档恢复不被吞）；读档前已吞的数量不保留（死时不再吐出） |
| 9.5e | R3 旧存档：读一个已有 R3 层数的存档 | F6 负面页 R3 层数不变，描述为「普通小怪（含面具小怪）要抢到 n+1 枚金币才往回跑：前 n 枚被它吞掉，打死它时吐出来」；日志里不再有 `monarch hit, extra` |
| 9.6 | R4 苛税：Shift+F11 | K29 起：`[stats]` `PriceSurcharge` = 0.1n（`PriceDiscount` 不再被 R4 降低）；`[prices]` 中商店/建筑价格变高；北欧之地的盾牌不变（见 `验收_v5_econ.md`） |
| 9.7 | R5 精英化：夜里刷怪 | `[negative] R5 elite spawn: TrollWeak -> ToughTroll (10%)` |
| 9.8 | R6 血月频繁：抽到后 Alt+Ctrl+F5 | `[difficulty] bloodMoon days ... now=[...] ... R6=-2@<刷怪日>`：刷怪日之后的血月间隔每个短 2 天，最短 4 天；之前的不变；F6「距下个血月」随之变化。**季节首日不改**：算出的血月日正好是 `firstDay` / `firstDayOfSeason` 时，优先提前 1 天（不短于最短间隔），否则顺延 1 天，所以个别间隔会是 13 或 15（第二轮实测 `now=[…,98,113]` 的 15 就是 112 撞上季节首日被顺延；现已改为先尝试提前到 111）。原版血月节奏本身是固定 16 天，不是 ±1 |
| 9.9 | R7 攻城锤：血月夜 | `[negative] wave ... Crusher+n`（本岛无碾压者 prefab 时不追加） |
| 9.10 | R8 腐蚀：Shift+F11；夜里城墙挨打 + LogDamage | `[stats]` `WallCorrosion` = 0.1n；城墙受击偶尔翻倍 |
| 9.11 | R9 巨怪夜袭（11-27 起替换王冠猎手）：入夜 | 当晚第一波 `[negative] wave <名> (Regular): ToughTroll+n -> m enemies`，同一晚后续波次不再加 |
| 9.12 | R10 传送门增生：入夜第一波普通波次后 | `[negative] R10 portal waves queued: n x <波次>`，15 秒后 `[negative] R10 portal wave spawned: ... ok=True` + 提示「传送门增生」（替代「新建传送门」，见需求文档 K8/K9 实现说明） |

## K16 负面效果页

| # | 步骤 | 预期 |
|---|---|---|
| 16.1 | 抽到负面后按 F6 → Tab 到「负面效果」 | 分组「定期负面（每 4 天）」「血月诅咒」：编号、名称、`层数/上限`、当前总效果、「获得于第 x 天」；新抽到的标「新」 |
| 16.2 | 同页底部 | 「下一次定期负面：第 N 天黎明」；「距下个血月还有 k 天」（今晚是血月时显示「今晚就是血月」） |
| 16.3 | 关闭 F6 再打开 | 「新」标记消失；HUD「负面 N（新）」变成「负面 N」 |
| 16.4 | 新抽到负面时 | 屏幕只提示一次（`[toast] 定期负面：…` / `[toast] 血月诅咒：…` 各一行） |
| 16.5 | 难度部分 | 仍列出王冠等级效果 |

## 先见（传承商店）

| # | 步骤 | 预期 |
|---|---|---|
| F.1 | 传承商店买「先见」（或 Ctrl+F5 加点后买），Shift+F8 | 弹出二选一面板，游戏暂停（`Contract pause: timeScale 1 -> 0`）；日志 `[negative] 先见 choice (periodic, debug hotkey): N3 贪婪成群 / N7 朽墙` 与 `[negative] 先见 panel OPEN options=N3,N7` |
| F.2 | 按 1 或 2 / 点击卡片 / 手柄 ←→ + A | `[negative] 先见 picked N3 (declined N7)` + `[negative] N3 贪婪成群 -> 1/3 (day d)`；暂停解除 |
| F.3 | 面板刚出现 0.6 秒内按 A / 点击 | 无效（防误触） |
| F.4 | 先见面板打开时存档退出再读档 | 面板仍在（选项相同）；`[negative] restored ... choice=[N3,N7]` |
| F.5 | 同一黎明同时有定期负面和血月诅咒 | 第二个排队：`draw queued behind the open 先见 choice`，选完第一个后立刻弹第二个 |
| F.6 | 只剩 1 个未满层的负面 | 不弹面板，直接获得 |
| F.7 | 同一黎明还有定期抽卡 | 先选负面（抽卡面板等先见选完后才出现） |

## 存档

| # | 步骤 | 预期 |
|---|---|---|
| S.1 | 有若干负面后存档退出、重进 | `[negative] restored negatives=[N1x2,R4x1] choice=[] queue=[] nextPeriodic=… bloodIn=…`；F6 层数与获得天数不变；`[stats]` 数值不变 |
| S.2 | 打开 `BepInEx/config/KingdomRogue/run_<存档>.json` | 有 `Negatives`（Id + Day）、`NegativeChoice`、`NegativeQueue`、`NegativeNew`、`NoonRaidDawn`、`BloodRushAnchor`、`BloodRushLand` |
