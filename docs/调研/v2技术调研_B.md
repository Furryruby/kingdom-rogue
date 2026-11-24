# KingdomRogue v2 技术调研 B（只读调研，2026-11-24）

> 范围：`需求_v2_游戏性改动.md` H2（钱袋）、`手柄支持.md` §5（调研清单）。
> 游戏：Kingdom Two Crowns 2.4.3 / Unity 6000.0.66f2 / IL2CPP / BepInEx 6 be.793。
> 工具：ApiDump（`ApiDump_research\api.ps1`）、Dis 反汇编（`research\Dis\dis.ps1`，本文用其包装 `research\b_dis.ps1` 只去掉启动日志）、UnityPy（`research\tools\ut_read.py` + 自写脚本 `b_p3.py/b_p4.py/b_p5.py`）。
> 中间文件均为 `research\b_*`。未启动游戏、未改任何仓库代码。

---

## Q1. H2 钱袋：容量、溢出、截获、补袋、受击、存档

### 1.1 结论先行（会改变需求设计的发现）

1. **原版钱袋和赫尔墨斯钱袋没有「容量数值」字段。** `CurrencyBag` 只是显示组件；真正的数值上限是 `Wallet.TotalCapacity`，玩家预制体里是 **1000**（两种袋子一样）。到 1000 时是**拾取被拒绝**（金币留在地上）和 `SetCurrency` 夹到 1000，**不是**「从袋口掉出」。
2. **「从袋口掉出」是纯物理效果：** 每枚金币在袋里是一个带 Rigidbody2D 的 `BagCurrency` 视觉对象；堆过袋口、掉出袋子的碰撞体后，触发 `BagCurrency.OnTriggerEnter2D → CurrencyBag.CurrencyFell → Player.CoinFellFromBag → Wallet.DropCurrency`，**真的扣一枚钱并生成一枚地上金币**。所以主钱袋「容量」取决于袋子碰撞体几何和金币碰撞体大小，是个**涌现值，需运行时实测**，不是配置项。
3. 赫尔墨斯袋与普通袋几何差别不大（见 1.3 表）：开口略宽、碗略浅。**很可能「大钱袋」只是容量小幅增加，不是数量级**——需求里「钱袋 Ⅰ 大钱袋」的收益要实测后再定；备用钱袋才是真正的大容量来源。
4. 受击掉币**只动 `Wallet` 里的币**，备用袋（mod 自己的整数）天然不会被当护盾，不需要任何额外拦截（见 1.6）。
5. 最稳的存档快照点不是自己检测黎明，而是 Harmony 钩 `IslandSaveData.SerializeObjects`（游戏所有存档的唯一漏斗，见 1.7）。

### 1.2 相关类/成员完整签名（ApiDump + Dis 确认）

`Wallet : MonoBehaviour`（字段偏移来自 Dis fields）
```
0x28 Int32  payTaxesAbove
0x38 CurrencyMap<AudioEmitter> currencyPickupSound
0x40 CurrencyMap<AudioEmitter> currencyDropSound
0x50 Boolean onlyGrabPlayerCoins
0x51 Boolean showCurrencyBag
0x54 Int32  TotalCapacity            // 序列化字段；interop 里是属性，可读写
0x58 CurrencyMap<Boolean> _allowedCurrencies
0x60 CurrencyMap<Int32>   _currencyAmount
0x70 CurrencyBag _currencyBag
0x78 Player _playerRef
Int32 Coins {get;set;}  Int32 Gems {get;set;}   // set_Coins -> SetCurrency
Void  AddCurrency(CurrencyType currencyType, Int32 amountToAdd)
Void  RemoveCurrency(CurrencyType currencyType, Int32 amountToRemove)
Void  SetCurrency(CurrencyType currencyType, Int32 value)       // 夹到 [0, TotalCapacity]；随后 ShowCurrencyBag + 联机同步
Void  FastSetCurrency(CurrencyType currencyType, Int32 incCurrency) // 不刷新袋子视觉，只 UpdateCurrencyStats
Int32 GetCurrency(CurrencyType)    Boolean HasCurrency(CurrencyType)
DroppableCurrency DropCurrency(CurrencyType currencyType, PickUpPolicy policy, Boolean playSound)
DroppableCurrency DropCurrency(CurrencyType, Vector2 force, PickUpPolicy, GameObject receiver, Boolean switchToAnyPlayer, Boolean switchToNotDropper, Boolean playSound)
Boolean TryToGrabCurrency(GameObject pickupObject)     // 拾取入口，TotalCapacity 在这里挡
Boolean SuckCurrency(DroppableCurrency currency, Boolean playSound) // 吸币 + 播放 currencyPickupSound
Void  ShowCurrencyBag() / SetCurrencyBag(CurrencyBag)
Boolean HasDroppableCurrency {get}   CurrencyType FirstAvailableDroppableCurrency()
```
`CurrencyBag : MonoBehaviour`
```
static Int32 OVERFLOW_LIMIT = 300   // 仅是“视觉堆叠”阈值：SpawnCurrency 里 _currencyObjects.Count < 300 时 ResetVisuals(stack=true)，不是丢币上限
List<BagCurrency> _currencyObjects (0x60)   CurrencyMap<Int32> _currentCurrency (0x70, 视觉枚数)
Void ShowCurrency(Dictionary<CurrencyType,Int32> total)   // 钱包->袋子：与 _currentCurrency 做差，AddCurrency(滴落)/RemoveCurrency
Void AddCurrency(CurrencyType, Int32)   // 加入 _currencyToAdd 并启动 DripCurrency（每枚间隔 CurrencySpawnInterval=0.15s）
Void CurrencyFell(BagCurrency currencyObj)   // 溢出落点
```
`BagCurrency.OnTriggerEnter2D()` → `CurrencyBag.CurrencyFell`（Dis callers 确认唯一调用者）。
`Player.CoinFellFromBag(CurrencyType)`：（Dis 全文）以 `Player.overflowCoinsWaterProbability` 概率选择入水，然后
`wallet.DropCurrency(type, PickUpPolicy.Nobody(4) 或 Blocked(5, 入水), playSound:false)`；若入水则 `Droppable.DropInWater`。**用 Nobody 策略：溢出的币掉在地上谁也捡不起来**（所以原版不会陷入“掉了又捡”）。
`CurrencyBag.CurrencyFell` 只在 `Player.hasLocalAuthority(0x1F8)==true` 时才调 `CoinFellFromBag`（联机远端玩家不处理）。

`CurrencyBagHandler : MonoBehaviour`
```
CurrencyBag[] _regularBags(0x20), _hermesBags(0x28), _eggBaskets(0x30);  Boolean _isUpgrade
Void ChangeCurrencyBag(CurrencyBagType currencyBagType, Int32 playerIndex)  // 同时写 CampaignSaveData.SetCurrencyBagStatus、Stats.SetMax、Player.SetCurrencyBag
CurrencyBag GetCurrencyBagByType(CurrencyBagType, Int32 playerIndex)
CurrencyBag SetCurrencyBag(CurrencyBagType, Int32 playerIndex)
enum CurrencyBagType { Bag=0, Hermes=1, EggBasket=2 }
```
`Player`：`0xE8 wallet`、`0x120 _currencyBag`、`0x50 overflowCoinsWaterProbability`、`0x1F8 hasLocalAuthority`；`OnReceiveDamageHandler(Int32 damageMultiplier, GameObject damager, DamageSource source)`。

### 1.3 容量数据（UnityPy 离线读出，`b_wallet.json` / `b_o10.txt`）

玩家 `Wallet.TotalCapacity`（resources.assets，168 个 Wallet 组件统计）：**Player / Warrior_Ghost_Greece = 1000**；Banker 20；Farmer 15；Archer/Knight 12；Samurai 10；Peasant/Worker/Pikeman 3；乞丐 1。——玩家钱包与袋子种类无关，恒 1000（没有任何 Hermes 相关的容量字段；`ChangeCurrencyBag` 里也没有写 TotalCapacity，Dis 确认）。

袋子预制体（level2 场景里的 `CurrencyBag P1` / `CurrencyBag Hermes P1`，各有 `Collider`(实体墙, PolygonCollider2D)、`Ground`(落点触发器, PolygonCollider2D isTrigger)、`ShadeCollider`(BoxCollider2D，用途推测与赫尔墨斯“影子”交互，与溢出无关)）：

| 项 | 普通袋 Bag | 赫尔墨斯袋 Hermes |
|---|---|---|
| 袋腔口宽（y=0 处） | x∈[-0.34, 0.34]，宽 0.69 | x∈[-0.41, 0.41]，宽 0.81（+17%） |
| 袋腔底 | y=-0.5625（深 0.56） | y=-0.375（深 0.375，**更浅**） |
| 袋口以上的斜坡/喇叭口 | 至 y=0.5625，x≈±0.31 | 至 y=0.5625/0.53，x≈±0.41~0.44（更宽的喇叭） |
| `Ground` 触发器 | 袋外两侧 x∈[-3,3]、y∈[-2,0.5625] 的“口袋外”区域，两种袋一样 | 同左 |
| `ShadeCollider` BoxCollider2D size | (0.70, 0.10) | (1.00, 0.10) |
| `CurrencySpawnInterval` / `TargetPosYOffset` | 0.15 / 0.55 | 0.15 / 0.55 |

（碗形略有差别，所以赫尔墨斯袋是“口更宽、碗更浅、堆得更宽”，真实多装几枚只能实测。）
**不能确定 → 需运行时验证：** 主钱袋在首枚金币掉出时 `wallet.Coins` 等于多少（分别用 Bag 和 Hermes）。
验证方法：现有 Ctrl+Shift+F9（连续加金）+ 一个临时 Harmony Prefix 记录 `Player.CoinFellFromBag` 第一次触发时的 `Wallet.Coins`（`RogueLog.Info`）。同一 patch 在正式实现里也可以“自校准”：记录每种袋子首次溢出时的 Coins 作为 `MainCap`（见 1.5）。注意加币是 0.15s/枚滴落，要等堆稳定再看。


### 1.4 推荐切入点：截获「掉出」（Harmony）

**首选：`Player.CoinFellFromBag(CurrencyType currencyType)` Prefix**（唯一调用者是 `CurrencyBag.CurrencyFell`，签名在 Dis 中确认）。

调用时序（Dis 确认）：`CurrencyFell` 先把视觉对象从 `_currencyObjects` 移除并把 `_currentCurrency[type]--`，**然后**才调 `CoinFellFromBag`。所以 Prefix 里只要做「真实扣钱」并 return false，视觉与钱包就保持一致：

```csharp
[HarmonyPatch(typeof(Player), nameof(Player.CoinFellFromBag))]
static bool Prefix(Player __instance, CurrencyType currencyType)
{
    if (currencyType != CurrencyType.Coins) return true;
    if (__instance != GameAccess.MainPlayer()) return true;            // P2 走原版（或另做一份）
    var rs = RunManager.Run; if (rs == null || rs.PurseLevel < 2) return true;
    int cap = SpareCapacity(rs);                                       // = 倍数 × MainCap
    if (rs.SpareCoins >= cap) return true;                             // 备用袋也满 → 原版掉落
    __instance.wallet.RemoveCurrency(CurrencyType.Coins, 1);           // = SetCurrency(count-1)，视觉已先减，ShowCurrency 做差为 0，不会重复滴币
    rs.SpareCoins++;
    return false;                                                      // 跳过 Wallet.DropCurrency，不会掉币、不会入水
}
```
要点：
- **必须 `RemoveCurrency` 再 return false**；只 return false 的话钱包里仍有这枚币，视觉对象数少 1，下一次 `ShowCurrency` 做差会再滴一枚进袋、再掉出来 → 死循环。
- 原版溢出币用 `PickUpPolicy.Nobody`，不会被捡回；我们的方案直接不产生地上币。
- `hasLocalAuthority` 为 false 的联机远端玩家不会走到这里，无需处理。
- 备用袋满时 `return true` 走原版 → 物理掉币，行为与原版一致。
- 若要“夜里也进备用袋”无需判断 `Director.IsDaytime`；需求只限定「补袋」只在白天。

**兜底 A（IL2CPP 内联/Harmony 失败时）：** 改 patch 上游 `CurrencyBag.CurrencyFell(BagCurrency)` Prefix（同样的逻辑，需自己 `_currentCurrency[type]--` 与 `_currencyObjects.Remove`，较繁琐），或 patch `BagCurrency.OnTriggerEnter2D()`。
**兜底 B（主动式，不依赖 patch）：** 在 `RogueDriver` 每帧检查：`wallet.Coins > MainCap*0.95` 时把超出部分 `RemoveCurrency` 并加到备用；需要 `MainCap`（见 1.3 的实测）。缺点：视觉上币仍在袋里堆着，需要 `FastSetCurrency` 或等待 `ShowCurrency` 差额移除（`RemoveCurrency` 会让袋里视觉币“被吸走”）。

**`MainCap` 自校准：** 同一 Prefix 里记录「首次触发时的 `wallet.Coins`」作为本局当前袋型（`wallet._currencyBag.name` 含 "Hermes"/普通）的 `ObservedMainCap`，持久化到 meta；这样补袋阈值（一半）不用硬编码。在没有校准值之前用保守默认（需实测后写死，例如 Bag≈?、Hermes≈?）。**需运行时验证。**

### 1.5 从备用袋补币到主袋（不触发溢出、播放拾取音效）

- **加币 API：** `wallet.AddCurrency(CurrencyType.Coins, n)`（= `SetCurrency(cur+n)`，夹到 `TotalCapacity=1000`；Dis 确认）。它会 `ShowCurrencyBag` → `CurrencyBag.ShowCurrency` 做差 → `AddCurrency` → `DripCurrency` 协程**每枚间隔 0.15s** 滴一枚视觉币进袋（补 60 枚要 9 秒的动画；钱包数值是立即的）。
- **不触发溢出：** 溢出只发生在“视觉堆过袋口”。补币的目标值要低于袋子的物理容量：推荐目标 `min(spare, 0.9*MainCap - wallet.Coins)`，且一次不超过 ~20 枚/批、批间隔 ≥ 滴落时长，否则物理抖动会把币挤出袋口（被 1.4 的 Prefix 又捡回备用袋，形成「补→掉→补」循环，只是视觉上闪烁，数值不丢，但很难看）。需求里“补到满”应改为“补到 90% 容量”或“补到上次溢出点的 90%”。
- **更省事的替代：** 白天补袋的触发条件用 `wallet.Coins < 0.5*MainCap`，补到 `0.9*MainCap`，并设 2~3 秒冷却。
- **拾取音效：** `Wallet.currencyPickupSound`（`CurrencyMap<AudioEmitter>`，0x38）在 `SuckCurrency` 里被 `AudioEmitter.Play(Vector3 position, ...)` 播放（Dis 行 273~317）。mod 里：`wallet.currencyPickupSound[CurrencyType.Coins]?.Play(wallet.transform.position, false)`（`Play(Vector3, Boolean setNotSpatial)` 重载）。`CurrencyMap<T>` 的索引器在 interop 里是否可直接用**需运行时验证**（`CurrencyMap<T>` 是泛型包装；失败则用 `GameAccess.FindAll<AudioEmitter>` 按名字找，或用 `wallet.currencyDropSound` 同法）。滴落每枚币本身无单独音效，所以补袋只会有这一声。
- 备选“无动画瞬补”：`wallet.FastSetCurrency(Coins, n)`（只改数值+统计，不刷新袋子视觉），随后袋子视觉会在下一次 `SetCurrency/ShowCurrencyBag` 时补差；不推荐，容易让视觉与数值短暂不一致。

### 1.6 君主受击掉币（备用袋不当护盾）

`Player.OnReceiveDamageHandler(Int32 damageMultiplier, GameObject damager, DamageSource source)`（Dis 确认）：
1. 先 `Wallet.get_HasDroppableCurrency`（只看钱包里“可掉落且进袋”的币）；
2. 有则循环 `Wallet.FirstAvailableDroppableCurrency()` + 随机力 + `Wallet.DropCurrency(type, Vector2 force, …)`（7 参重载，必要时入水），联机时 `Player.SendCurrencyDroppedFromDamage` / 对端 `RecvCurrencyDroppedFromDamage → Wallet.RemoveCurrency`；
3. 没有可掉落的币 → `Player.LoseCrown`（掉王冠）。

结论：**受击完全只读写 `Wallet`，备用袋是 mod 自己的整数，天然不会被扣，也不会让 `HasDroppableCurrency` 为真，所以主袋空 + 备用有币时受击仍掉王冠，满足需求。无需任何 patch。**
夜里不补袋：补袋逻辑里 `Director.IsDaytime`（`Director.get_IsDaytime()`，mod 里已有 `director.IsDaytime`）为 false 时直接跳过即可。其他会扣钱包的路径（`Player.Update`/`UpdatePayState` 付款、`PayTaxes`、`OnSailAwayHandler`、`OnGameLossHandler`、`TransferImportantCurrencies`）同样不会碰备用袋——注意**出海/失败结算**（`Wallet.OnSailAwayHandler`/`OnGameLossHandler`）原版会处理钱包里的币，备用袋要由 mod 自己决定（保留/清零）。

### 1.7 存档字段与「黎明存档」时机

- **钱包金币的存档：** `Player.Persistent_IBehaviour_RetrieveData()` / `Player.Persistent_IBehaviour_ApplyData(Object)`；读档时 `ApplyData → Wallet.SetCurrency`（夹到 1000）。（`Dis callers Wallet SetCurrency` 列表里有 `Player.Persistent.IBehaviour.ApplyData`、`CampaignSaveData.ApplyCarryForwardCurrency`。）
- **钱袋类型存档：** `CampaignSaveData.unlockedCurrencyBagType`，由 `CurrencyBagHandler.ChangeCurrencyBag` 里 `CampaignSaveData.get_current().SetCurrencyBagStatus(...)` 写入；读取用 `CampaignSaveData.GetCurrencyBagStatus`（现有 `ApplyPurse` 已处理还原，见 `VoyageEffects.cs`）。
- **存档漏斗：** `static Void IslandSaveData.SerializeObjects(Nullable<Int32> land)`；Dis callers：仅 `Game+<_Run>d__124.MoveNext` 与 `Game+<SaveGameWithFailurePromptRoutine>d__126.MoveNext` 调用，内部再调 `IslandSaveData.Save(int campaign, int land, int challengeId)`。`Game.TriggerSave()` 的调用者是 `CliffPortalState.BombPaid`（传送门炸弹付费）和 DebugTools；`Game.get_CanSave()` 控制是否允许存档。没有找到更高层的“黎明”调用者（`saveGameWithFailurePrompt` 是 IHaglet 委托，Dis callers 追不到），所以**不能断言游戏只在黎明存档**——至少还有传送门炸弹/调试存档这类触发点，需运行时验证。
- **推荐：** Harmony Prefix `IslandSaveData.SerializeObjects`：在其中把 `RunState.SpareCoinsAtSave = RunState.SpareCoins` 并同步写 `RunStore`（和游戏写钱包币是同一时刻，不变量最强：读档后“钱包币 + 备用币”和存档时刻一致）。这比“自己检测黎明 + 快照”更稳（覆盖手动存、传送门存、退出时存）。
  读档：`RunManager` 载入 `RunState` 后用 `SpareCoinsAtSave` 覆盖 `SpareCoins`。
  需求文档里的名字 `SpareCoinsAtDawn` 建议改叫 `SpareCoinsAtSave`（或保留名字但语义改为“最近一次游戏存档时的备用币数”）。
- **验证方法：** 在该 Prefix 里 `RogueLog.Info($"SerializeObjects day={Director.CurrentIslandDays} isDay={Director.IsDaytime} coins={wallet.Coins} spare=...")`，玩一个昼夜循环 + 手动退出，看触发时机；确认“只在黎明触发”则需求文字可保留。
- **其他注意：** `Wallet.TotalCapacity=1000` 对读档的夹值：备用袋不受它约束；若主袋存档币>1000 不可能出现。
- **联机/双人：** `Player P2` 有独立 Wallet 与独立 `CurrencyBag P2`；需求若只做 P1，则 Prefix 里按 `__instance == MainPlayer` 过滤，P2 保持原版掉币。

### 1.8 Q1 汇总：风险与兜底

| 风险 | 兜底 |
|---|---|
| 主袋物理容量未知（没有字段），Hermes 可能只比普通袋多几枚 | 先实测（1.3）；用自校准 `ObservedMainCap`；需求里钱袋Ⅰ的描述改为“袋口更宽”，容量收益以实测为准 |
| `CoinFellFromBag` 被内联/Harmony 失败 | 兜底 A（patch `CurrencyFell`）或兜底 B（主动式） |
| 补币把袋子挤爆 → 补/漏循环 | 补到 90%、批量与冷却、`ObservedMainCap` |
| 补币动画 0.15s/枚 | 分批；或接受数值立即、视觉缓慢 |
| 双人/联机 | 只处理本机主玩家，其他走原版 |
| 存档时机不确定 | Prefix `SerializeObjects` 即存即照，运行时日志验证 |

---

## Q2. 手柄支持（`手柄支持.md` §5 调研清单逐条）

数据来源：UnityPy 读出场景 level0 里的 `Rewired Input Manager`（`b_rwim.json`，已按 Rewired 的 `_userData` 完整解析：12 个 action、全部手柄/键盘默认映射、ConfigVars）；`Rewired_Core.dll` 的 interop 签名（`research\b_api_rw.ps1`，即 ApiDump 把 `APIDUMP_DLL` 指向 Rewired_Core）；Dis 反汇编游戏代码；Rewired 官方文档（https://guavaman.com/projects/rewired/docs/ ）。

### 2.0 结论先行（会改变需求设计的发现）

1. **按键占用比需求稿假设的多得多：** 手柄默认映射里 `A/B/十字键下` = **Pay（付钱/丢币）**；`X/Y/LB/RB/十字键上` = **ActivateRulerAbility（统治者技能）**；`LT/RT` = Gallop（冲刺）；`Start` = 暂停菜单；`View(Back)/L3/R3` = **Debug**；左/右摇杆、十字键 = 移动。**唯一完全没绑定的只有 Guide 键**（`center3`，常被 Steam/Xbox Game Bar 抢）以及 `actionBottomRow3/actionTopRow3`（Xbox 手柄上物理不存在）。
   - `手柄支持.md` §3 里「按住 RB + 十字键 切背包 / RB + A 放建筑」**会和原版冲突**：十字键左右会让君主移动、A 会付钱、RB 会触发 4 个 DLC 统治者（Alfred/Miriam/Gebel/Zangetsu）的技能。**必须靠「禁用手柄映射」才能成立**，不能靠“避开占用键”（见 2.3）。
2. **`View/Back`（`center1`）虽然绑了 `Debug`，但实际无害：** `DebugTools.Update` 里 `Debug` 动作要在时间窗内**连按 7 次**才会 `OpenButtonPressed`（正式版阈值 7；Dis 确认，编辑器/DebugBuild 才是 1 次）。所以可以把 View/Back 当作“进入/退出 mod 焦点”的单键开关，误触不会弹调试菜单（仅疯狂连按 7 下会弹）。
3. **推荐把交互模型改成「单键进入 mod 模式」，而不是「按住修饰键 + 其它键」：** View/Back 单击进入“mod 模式”（禁用游戏手柄映射，君主停住），模式内十字键/A/B/X/Y/LB/RB 全部归 mod；再按 View/B 退出并恢复映射。背包放建筑也走这个模式（短暂停住君主放下后退出）。
4. **手柄原始读取用 Rewired「Gamepad 模板」元素**（`Controller.GetTemplate<IGamepadTemplate>()` / `Templates`），它直接读设备、与 Player 的 Action 映射是否启用无关，所以**禁用游戏映射后 mod 仍能读到**；并且 Xbox/DualShock4/DualSense/Switch/Steam 模拟手柄都被同一份模板归一化，按钮名统一。
5. **Rewired 更新循环为 `Update`，且 Rewired 一律用自己的 unscaled 时间**（官方 FAQ 明文：「Rewired always uses its own unscaled time calculation for all input」），所以 `Time.timeScale = 0`（契约暂停）时照常读得到手柄；只要在 MonoBehaviour 的 `Update` 里读（不要在 `OnGUI` 里读：`OnGUI` 每帧多次调用，`justPressed` 会重复为真），现有 legacy 面板在暂停下读键盘的做法同样适用。
6. **游戏本身不调用 Steam Input API**（`Steamworks.SteamInput` 无任何调用者；仅 `SteamManager.Awake → SteamAPI.Init`）。Steam 只会通过「控制器配置」把手柄虚拟成另一个设备，Rewired 会把它当 Xbox 360 / Steam Controller 模拟手柄看待；用户在 Steam 里自定义的按键重映射 mod 无法感知（见 2.6）。键盘/鼠标快捷键必须保留作为兜底。

### 2.1 游戏如何使用 Rewired（调研项 1）

- **输入管理器：** 场景 level0 的 `Rewired Input Manager`（`Rewired.InputManager`，DontDestroyOnLoad）。**没有 Addressables/AssetBundle，设置全在这个组件里。**
- **配置（ConfigVars，UnityPy 读出）：** `updateLoop=1`（只在 Update 轮询）、`alwaysUseUnityInput=0`（不走 Unity 旧输入，**印证 `手柄支持.md` §4 的怀疑：不要用 `Input.GetKey(KeyCode.JoystickButtonN)`**）、`useXInput=1`、`platformVars_windowsStandalone`：`useWindowsGamingInput=0`、`joystickRefreshRate=240`、`ignoreInputWhenAppNotInFocus=1`、`useEnhancedDeviceSupport=1`、`useSteamControllerSupport=1`；`autoAssignJoysticks=1`、`assignJoysticksToPlayingPlayersOnly=1`、`distributeJoysticksEvenly=1`、`maxJoysticksPerPlayer=100`、`reassignJoystickToPreviousOwnerOnReconnect=0`。
- **Rewired 玩家（用户数据）：** `System`（id 9999999，排除自动分配）、`Player0`、`Player1`（串行化 `_id` 为 1 和 2；游戏代码里实际取玩家用 `ReInput.players.GetPlayer(0)`，见 `Menu.SetMenuInput`/`Menu.ToggleMenuInputLayout` 反汇编）。**运行时 id/名字对应关系需验证：** 用现有 `KeyBindingCheck` 同样的方式遍历 `ReInput.players.AllPlayers`，日志输出 `p.id / p.name / p.controllers.joystickCount`，P1 取 `GetPlayer(0)`，P2 取 `GetPlayer(1)`。
  - Player0 默认手柄映射：Default 类别启用；`Menu` 与 `Menu.PS4-JP` 类别默认**禁用**，由游戏 `Menu.SetMenuInput(bool)`/`ToggleMenuInputLayout(bool)`（`Player.controllers.maps.SetMapsEnabled(state, "Menu")`）在打开原版菜单时开关。
  - Player0 另外自动挂 `Touch`/`Switch` 自定义控制器；Player1 只有 Default 类别。
  - `controllerMapLayoutManager` 规则只有 `Switch`（Joy-Con/掌机用 layout 1），`controllerMapEnabler` 规则为空。
- **游戏读输入的位置（Dis callers `Rewired.Player.GetButton*/GetAxis*`）：** 君主移动/付钱 `Player.IControllable.ReceiveInput(Rewired.Player)`（`IControllable.ReceiveInput(Player rewiredPlayer)`，`Knight.IControllable.ReceiveInput` 同理）；暂停 `Game.CheckForPause(Rewired.Player, Int32)`（`GetButtonDown(5)`＝Start → `Game.TryShowMenu`）；统治者技能 `RulerAbility.Update`/`GebelRulerAbility.Update`；滑翔坐骑 `GlideMovementSteedAbility.Update`；菜单/UI `Menu.Update`、`Menu.GetCancelButtonDown`、`RewiredStandaloneInputModule`；调试 `DebugTools.Update`。游戏自己有个静态包装 `Input.GetButton/GetButtonDown/GetAxis/...`（内部转 Rewired）。**动作都是按数字 id 读取的**（如 `GetButtonDown(5)`、`GetButtonDown(10)`），不是按名字。

### 2.2 全部 Action（12 个）与默认手柄映射（调研项 1 的核心答案）

Action（`_userData.actions`，id / 名字 / 类型 [0=轴,1=按钮]）：

| id | 名字 | 类型 | 说明 |
|---|---|---|---|
| 0 | Horizontal | 轴 | 左右移动 |
| 3 | Vertical | 轴 | 上下（UI/坐骑滑翔等） |
| 1 | Pay | 按钮 | 付钱 / 丢币 |
| 2 | Gallop | 按钮 | 冲刺（行为 `Gallop`：双击 0.6s） |
| 4 | Submit | 按钮 | 确认 |
| 6 | Cancel | 按钮 | 取消 |
| 5 | Start | 按钮 | 暂停菜单 |
| 10 | Debug | 按钮 | 调试菜单（需连按 7 次） |
| 13 | AccelerationZ | 轴 | 陀螺（移动端/Siri Remote 用，PC 无关） |
| 19 | ActivateRulerAbility | 按钮 | 统治者技能 |
| 22 | MenuPrevTab | 按钮 | 菜单上一页（仅 `Menu` 类别） |
| 23 | MenuNextTab | 按钮 | 菜单下一页（仅 `Menu` 类别） |

Gamepad 模板元素 id（`HardwareJoystickTemplateMap` 读出，**权威**）：0 leftStickX、1 leftStickY、2 rightStickX、3 rightStickY、4 actionBottomRow1（A/✕）、5 actionBottomRow2（B/○）、6 actionBottomRow3、7 actionTopRow1（X/□）、8 actionTopRow2（Y/△）、9 actionTopRow3、10 leftShoulder1（LB/L1）、11 leftShoulder2（LT/L2，轴）、12 rightShoulder1（RB/R1）、13 rightShoulder2（RT/R2，轴）、14 center1（View/Back/Share/−）、15 center2（Menu/Start/Options/+）、16 center3（Guide/PS）、17 leftStickButton、18 rightStickButton、19 dPadUp、20 dPadRight、21 dPadDown、22 dPadLeft、23/24/25 复合（左摇杆/右摇杆/十字键）。Gamepad 模板覆盖 175 个硬件映射中的 90 个（含 Xbox 360/One、DualShock 4、DualSense、Switch Pro/Joy-Con、Steam Controller (emulated)、Stadia 等）。

**Default 类别（游戏进行中）里 Gamepad 模板的映射（场景数据逐条读出）：**

| 手柄键 | 动作 | 备注 |
|---|---|---|
| 左摇杆 X/Y、右摇杆 X/Y | Horizontal / Vertical | 两个摇杆都能移动 |
| 十字键 左/右 | Horizontal | |
| 十字键 上 | Vertical(+) **和 ActivateRulerAbility** | |
| 十字键 下 | Vertical(−) **和 Pay** | |
| **A**（Bottom1） | **Submit + Pay** | |
| **B**（Bottom2） | **Cancel + Pay** | |
| **X**（Top1）/ **Y**（Top2） | ActivateRulerAbility | 4 个 DLC 统治者有技能：Alfred、Miriam、Gebel、Zangetsu（`*RulerAbility` 类）；普通君主按了无效果 |
| **LB** / **RB** | ActivateRulerAbility（Default） / **MenuPrevTab / MenuNextTab（Menu 类别）** | |
| LT / RT | Gallop | |
| **Start** | Start（暂停菜单） | |
| **View/Back**、**L3**、**R3** | Debug | 连按 7 次才开调试菜单 |
| Guide（Center3） | 无 | 通常被 Steam/Game Bar 抢 |
| Bottom3 / Top3 | 无 | Xbox 手柄上没有这两个键 |

`Menu`/`Menu.PS4-JP` 类别（原版菜单打开时启用）：LB/RB 变成上/下一页，PS4-JP 布局交换 A/B 的 Submit/Cancel。键盘（P1，layout 0）：A/D/←/→ 移动，W/↑ 技能+上，S/↓ 付钱，Shift 冲刺，Esc 暂停，Enter/Space/小键盘Enter 确认，**Tab = Debug**；P2 键盘（layout 1）：H/K 移动，J 付钱/确认，G/右Shift 冲刺，U 技能，`` ` `` 暂停。（**注意：现有 legacy 面板用 Tab 切流派，7 次连按会弹原版调试菜单，风险很小但可改。**）

### 2.3 mod 读取手柄且不抢原版动作（调研项：raw vs action；面板打开时屏蔽原版）

**方案对比：**

| 方案 | 可行性 | 结论 |
|---|---|---|
| 读 Rewired **Gamepad 模板元素**（`IGamepadTemplate`：`a/b/x/y/start/back/leftShoulder1/rightShoulder1/dPad/leftStick`；或 `GetElement(id)`） | 读设备原始值，不依赖 Action 映射，也不会“消耗”输入；各品牌手柄统一 | **推荐** |
| `Joystick.GetButton(int index)`（设备原始索引） | XInput/RawInput/DirectInput 下索引不同，PS/Switch 又不同 | 不用 |
| 新建/借用原版 Action（`Player.GetButtonDown(id)`） | Rewired 不能运行时新增 Action；借用已有 Action 会同时触发游戏行为 | 不用 |
| Unity `Input.GetKey(KeyCode.JoystickButtonN)` | `alwaysUseUnityInput=0`，Unity 手柄输入未启用，且新旧输入配置不确定 | 不用 |

**读取代码形态（需运行时验证泛型实例是否可调用）：**
```csharp
// 每个 Rewired 玩家（P1=GetPlayer(0)，AllowP2 时再加 GetPlayer(1)）
var joys = player.controllers.Joysticks;                // IList<Joystick>
for (int i = 0; i < player.controllers.joystickCount; i++) {
    var pad = joys[i].GetTemplate<IGamepadTemplate>();  // Controller.GetTemplate<T>()；Rewired 自带 Demo(GamepadTemplateUI)用到了这个实例，IL2CPP 里应存在
    if (pad == null) continue;
    bool back  = pad.center1.justPressed;               // View/Back；或 pad.back
    bool a     = pad.actionBottomRow1.justPressed;      // 或 pad.a
    float lx   = pad.leftStick.value.x;                 // IControllerTemplateThumbStick.value (Vector2)
    bool left  = pad.dPad.left.justPressed;
}
```
- **兜底（若 `GetTemplate<IGamepadTemplate>` 泛型实例缺失导致 NotSupported/崩）：** 先用非泛型重载 `Controller.GetTemplate(Guid typeGuid)`（签名已确认，传 `GamepadTemplate.typeGuid` 即 `83b427e4-086f-47f3-bb06-be266abd1ca5`，返回 `IControllerTemplate`，再 `TryCast<IGamepadTemplate>()`）；仍不行则用 `controller.Templates`（`IList<IControllerTemplate>`）找 `typeGuid == 83b427e4-086f-47f3-bb06-be266abd1ca5` 的那个，再 `template.GetElement(int id)`（返回 `IControllerTemplateElement`）+ `.TryCast<IControllerTemplateButton>()` 读 `justPressed/value`；轴用 `TryCast<IControllerTemplateAxis>().value`。元素 id 见 2.2。
- 注意 `justPressed` 在一帧内一直为真：**在 `Update` 里读取并缓存成「本帧动作」**，`OnGUI` 只读缓存；摇杆/十字键导航自己做重复（首次 0.4s、之后 0.1s，用 `Time.unscaledTime`，因为暂停时 timeScale=0）。

**面板打开（焦点模式）时屏蔽原版：**
- **方案 ①（推荐）禁用本机手柄的 Rewired 映射，并保存/恢复每张映射原来的启用状态。**
  `player.controllers.maps.GetAllMaps(ControllerType.Joystick, list)`（现有 `KeyBindingCheck` 已用同类 API 读键盘映射）→ 记录每个 `ControllerMap.enabled` → 全部置 `false`；退出时按记录恢复。**不要直接 `SetMapsEnabled(true, "Default")` 恢复**，因为游戏会自己用 `Menu.SetMenuInput` 开关 `Menu` 类别；用“记录原状态再还原”可避免把 `Menu` 类别误开（否则 LB/RB 在游戏中变成翻页）。
  禁用后：君主的 `ReceiveInput` 读到全 0 → 自然停住（不需要处理“最后一次移动指令残留”）；`Pay`/`Submit`/`Cancel`/`Start` 全部失效，所以 A 不会付钱、Start 不会弹暂停菜单。
  必须保证恢复：焦点退出、面板销毁、场景切换、`OnDestroy`、`Menu.IsMenuShown` 变真（原版菜单打开）时都要恢复，否则玩家手柄会“死掉”。建议加一个看门狗：每帧若 `!focus && 记录非空` 立刻恢复。
  联机 P2：只处理本机 `hasLocalAuthority` 的玩家；`AllowP2` 时对 `GetPlayer(1)` 同样处理。
- **方案 ② Harmony 拦截 `Player.IControllable.ReceiveInput(Rewired.Player)`**：只能拦君主移动/付钱，拦不了 Start 暂停、统治者技能（`RulerAbility.Update`）、`Menu`；而且 Prefix 直接 return false 会让上一帧的移动状态残留（君主继续走），需要自己调 `Player.ReleaseInput()`。不推荐，仅作兜底。
- **方案 ③ 吞掉特定 Action**：Rewired 没有“消耗输入”概念，不可行。
- **何时进入焦点：** 平时 `Game.state == Playing(2)` 且 `!Menu.IsMenuShown`（`static Boolean Menu.IsMenuShown`）才允许进入；暂停面板（契约/传承）自动进入，并且进入前先确认 `Game.state` 不是 `Menu(4)`（原版菜单）。
- **2 号确认（`手柄支持.md` §5 第 2 条）：** 原版暂停菜单（Start）打开时 `Menu.IsMenuShown == true`、`Game.state == Menu`；mod 面板在此状态下应不响应——用这两个条件判断即可。同时 `Game.CheckForPause` 读的是 Start 动作；焦点模式下映射被禁用，Start 不会再触发暂停，所以「焦点中想打开原版菜单」要由 mod 把 Start 当“退出焦点”处理，退出后再按一次 Start。

**按需求稿 §3 的映射调整建议：**

| 需求稿 | 冲突 | 建议 |
|---|---|---|
| View/Back 进入/退出选卡焦点 | Back 只绑 Debug（7 连按才有效） | **保留**，作为全局“mod 模式”开关 |
| 焦点内 十字键/A/X/Y/LB/RB/B | 焦点内映射已禁用，无冲突 | 保留 |
| 平时「按住 RB + 十字键」切背包 / 「RB + A」放建筑 | RB=统治者技能；十字键=移动；A=付钱 | **改为：View/Back 进入 mod 模式 → 十字键切、A 放、B 退出**（或「放置模式」同机制） |
| 契约/传承/王冠面板自动焦点 | 暂停期映射禁用即可 | 保留，注意 Start 不会弹原版暂停 |
| 震动反馈（可选） | — | `Joystick.SetVibration(float leftMotor, float rightMotor, float leftDuration, float rightDuration)`（`Joystick.supportsVibration` 为真才有效；签名已在 Rewired_Core interop 确认），**需运行时验证**手柄是否支持 |

### 2.4 IMGUI 面板的手柄导航可行方案

1. **IMGUI 自己不会响应手柄**（IMGUI 的键盘导航基于 `Event`，和 Rewired 无关；也没有可靠的把手柄事件转成 `Event.KeyboardEvent` 的办法）。要做“自定义焦点模型”：
   - `PadFocus`：每个面板在 `OnGUI` 的绘制过程里按顺序登记可交互项（按钮/卡牌的 `Rect` + 回调）；`Update` 里根据十字键/摇杆移动 `focusIndex`（可按相对位置选最近邻，也可按行列）；`A` 调用该项回调（等价于点击），`B` 触发返回回调，`X/Y/LB/RB` 映射到重抽/详情/翻页。
   - 绘制焦点高亮：`GUI.Box` 画边框（`GUI.color` 着色）覆盖在当前项 `Rect` 上；提示条文字随最后使用的设备切换（`Controller.type` / `Player.controllers.GetLastActiveController()` 判断 Keyboard/Mouse/Joystick；手柄品牌用 `Joystick.hardwareName` 判断：含 "DualShock"/"DualSense" 用 ✕○□△，含 "Switch" 用任天堂布局，否则 Xbox）。
   - 动作先在 `Update` 里读成「本帧动作队列」，`OnGUI` 绘制时只读队列，避免 `OnGUI` 多次调用导致重复触发。
   - 现有 `RogueDriver` 已经是 MonoBehaviour，**暂停期读键盘早已验证可行**，手柄同理。需求稿的统一输入层 `RogueInput`（NavLeft/NavRight/Confirm/Reroll/Back/Details/PageUp/PageDown/PackCycle/PackPlace）完全可行。
2. 鼠标/键盘：原有 IMGUI 点击不受影响（映射禁用只针对 `ControllerType.Joystick`）。
3. 注意 IMGUI 在 `Event.current.type == Layout/Repaint/MouseDown...` 时多次进入，不要在里面调用 Rewired 的 `justPressed`。

### 2.5 `Time.timeScale = 0` 时读手柄是否可行（调研项 3）

可行。依据：(a) ConfigVars `updateLoop=1`（Update 轮询，Unity 在 timeScale=0 时仍调用 `Update`）；(b) Rewired 官方 FAQ：输入一律使用 Rewired 自己的 unscaled 时间；(c) 游戏自己的暂停菜单本身就在暂停期靠 Rewired 导航（`RewiredStandaloneInputModule`/`Menu.Update`，推断，未实测）；(d) 现有 legacy 面板在暂停下读键盘已验证。**仍需运行时验证一次**：契约暂停期间 `pad.actionBottomRow1.justPressed` 是否能触发（临时日志即可）。注意 `ReInput.time.unscaledTime` 与 `Time.unscaledTime` 不同（比较 `Controller.GetLastTimeActive()` 等要用 `ReInput.time.unscaledTime`），本方案不涉及。

### 2.6 Steam Input 是否会改写手柄输入（调研项 4）

- 游戏不调用 `SteamInput` API（Dis callers 无）；Rewired 官方文档也明确“Rewired 不接触 Steam API，只消费 Steam 暴露出来的设备”。
- 实际影响来自 **Steam 客户端的控制器配置**：若玩家在 Steam 里对该手柄类型启用了 Steam Input，Steam 会隐藏真实设备，改暴露一个**虚拟手柄**（Xbox 360/Steam Controller 模拟），用户在 Steam 里的自定义按键绑定会改写按键含义（甚至把手柄变成键盘/鼠标事件）。mod 读取的是虚拟设备的 Gamepad 模板，**映射不变时行为一致**；用户自定义重绑时无法感知。
- 对策：(1) 键盘/鼠标快捷键永远保留；(2) 在 `[Gamepad]` cfg 里提供“模板元素 id 覆盖”（只改 mod 内部动作→元素 id）；(3) 日志里打印首个手柄的 `hardwareName`/`name`，出现 "Steam Controller (emulated)" 或 "Xbox 360 Controller"（实际是 PS 手柄）时提示；(4) 文档注明建议在 Steam「控制器设置」里对本游戏使用“默认”配置。需运行时验证：用 DS4 / Xbox / Switch 各一只，看 `hardwareName` 与按键是否符合预期（开发机若没有这些设备，至少验证 Xbox/XInput）。

### 2.7 需运行时验证清单（手柄）

| # | 验证项 | 方法 |
|---|---|---|
| V1 | Rewired 玩家 id/名字、手柄分配 | 日志输出 `ReInput.players.AllPlayers` 的 `id/name/isPlaying/controllers.joystickCount`；插手柄、拔手柄、热插拔 |
| V2 | `GetTemplate<IGamepadTemplate>()` 泛型可调用 | 调用一次并读 `pad.start.justPressed`；失败走 `Templates`+`GetElement` 兜底 |
| V3 | 模板读取与映射启用状态无关 | 禁用 `ControllerMap.enabled` 后看 `pad.a.justPressed` 是否仍为真 |
| V4 | 禁用手柄映射后：君主停住、A 不付钱、Start 不弹暂停；恢复后一切正常；原版菜单开关不被破坏 | 手动试；日志对比 `ControllerMap.enabled` 前后 |
| V5 | 契约暂停（timeScale=0）时读取 | 暂停面板里按 A 看日志 |
| V6 | View/Back 单击不触发调试菜单 | 单击、2 次、7 次连按各试一次 |
| V7 | 双人：2P 手柄读取与 `AllowP2` | 双手柄测试 |
| V8 | Steam Input 虚拟设备 | 开/关 Steam 控制器配置各测一次，对比 `hardwareName` |



---

## 总结：会改变需求设计的发现

1. **H2 钱袋容量不是数值：** 玩家钱包上限恒为 1000（`Wallet.TotalCapacity`），「掉出袋口」是袋子物理碰撞；赫尔墨斯袋只是口更宽碗更浅，**容量提升很可能很小，必须实测后再定「钱袋Ⅰ」的描述**。备用袋逻辑用 `Player.CoinFellFromBag` Prefix（`RemoveCurrency` + 备用++ + return false）截获，机制成立。
2. **补袋：「补到满」要改成「补到约 90% 的实测容量」**，否则补完立刻又被物理挤出。需自校准 `ObservedMainCap`。
3. **存档：`SpareCoinsAtDawn` 应改为「游戏每次存档时的快照」**：Harmony `IslandSaveData.SerializeObjects`；游戏至少还有传送门炸弹（`CliffPortalState.BombPaid → Game.TriggerSave`）这类非黎明存档点，不能断言“只在黎明存档”（需运行时日志验证）。
4. **手柄键位占用：A/B/十字键下 = 付钱；X/Y/LB/RB/十字键上 = 统治者技能（4 个 DLC 统治者）；LT/RT = 冲刺；Start = 暂停；View/L3/R3 = Debug（连按 7 次才触发）。** 需求稿「RB + 十字键 / RB + A」方案不成立，改为「View/Back 单击进入 mod 模式（禁用手柄映射）→ 十字键/A/B → 退出」。
5. **屏蔽原版的正确方法：** 记录并禁用 `ControllerType.Joystick` 的每张 `ControllerMap.enabled`，退出时按记录恢复（不要用 `SetMapsEnabled(true,"Default")`，会破坏原版对 `Menu` 类别的开关）；mod 用 Gamepad **模板元素**读取（不受映射禁用影响）。
6. **timeScale=0 可读**（Rewired 用自己的 unscaled 时间、Update 轮询），但要在 `Update` 里读并缓存，不要在 `OnGUI` 里读 `justPressed`。
7. **Steam Input：** 游戏不调用 SteamInput API；影响来自玩家在 Steam 客户端里的控制器配置（虚拟手柄 + 自定义绑定），无法感知；保留键鼠兜底、日志打印 `hardwareName`。

## 附：中间文件（均在 `research\`，前缀 `b_`）

`b_dis.ps1`（去掉 Dis 启动日志的包装）、`b_api_rw.ps1`（ApiDump 指向 Rewired_Core.dll）、`b_wallet.json` / `b_bag.json`（钱包/钱袋组件）、`b_rwim.json`（Rewired Input Manager 全量数据，约 100KB）、`b_hjtm.json`（Rewired 模板映射，0.6MB，勿全文读）、`b_hjm.json`（硬件映射，24MB，勿读）、`b_p*.py`（UnityPy 脚本）、`b_all_*.txt`（整类反汇编，部分较大）、`b_o*.txt`（各项摘要输出）。
