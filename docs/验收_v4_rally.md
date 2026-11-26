# 验收 v4：K4 流民归心（面包房式召集，分支 `v4-rally`）

## 原版流程（反汇编 GameAssembly.dll 得到）

- **Baker.CallBeggars**（OnEnable 启动的协程）：每 `callBeggarInterval` 秒一次，若 `_beggars.Count < maxBeggars` 且 `< 柜台面包数`，用 `Kingdom.GetClosestBeggar(面包房 x, b => !b.hasFoundBaker && !b.ShouldPlayerControl())` 取全图最近的流民（不限距离），调用 `beggar.ComeToBaker(this)` 并加进 `_beggars`。
- **Beggar.ComeToBaker(baker)**：`camp._beggars.Remove(this)`、`camp = null`（直接改营地列表，营地少一人后按原版再生），`_baker = baker`。`hasFoundBaker` / `ShouldGoToBaker` 都只是 `_baker != null`；`CancelMoveToBaker` 只是 `_baker = null`。
- **Beggar.Behaviour**（Haglet 状态机，标签：1 Idle、2 GrabCoin、4 Duck、8 GoToBaker、0x10 玩家控制、0x20 Inert）。全局打断：看见敌人 → Duck（任何状态）；Idle 中 `ShouldGoToBaker` → GoToBaker；Idle/GoToBaker 中 `ShouldGrabCoin` → 捡币；GoToBaker 中 `_baker` 变空 → Idle。
  - GoToBaker：`x = _baker.GetBreadPosition(this)`，`Mover.SetGoal(x, runSpeed)` 跑过去；到达后 `ShouldGoToBaker && _baker.TryEatBread(this)` 成功则吃面包、`BreadPromotionRoutine` 晋升；**失败则 `_baker = null` 回 Idle**。
  - `GetBreadPosition`：流民在 `_beggars` 里且有面包 → 对应面包的 x；否则 → 面包房自身 x。`TryEatBread`：`_breads` 为空直接返回 false。
  - Idle：有营地 → 营地 x ±4 闲逛；无营地且 `Time.time - _idleStarted > timeToCamp` 且不是 `settler` → 找最近的营地加入；无营地 → 原地 ±0.5 闲逛；`settler` → 城堡 x ±0.5~1.5。`_idleStarted` 只在 OnEnable / 读档时写。
- **存档**：`BeggarData` 存 `settler`、`despawnOnLoad`、`baker`（`PersistentLink`）；不存营地。`PersistentLink(_baker)` 要求对象带 `Persistent` 组件，否则 `IslandSaveData.GetID(null)` 会抛异常。读档后 `_idleStarted = Time.time`、营地为空，原版会在 `timeToCamp` 后自己回营地。

## 实现

- 城堡处放一个**未激活**的 `Baker`（`KingdomRogue_RallyPoint`，DontDestroyOnLoad + HideAndDontSave），Awake/OnEnable 不执行（没有 PayableShop、CallBeggars、网络注册），手动给 `_beggars`、`_breads` 空列表（OnDisable / hasBread / TryEatBread 会读）。每 1.5 秒把它挪到城堡 x。
- 召集：白天每 1.5 秒对离城堡最近的一个空闲流民（已经站在城堡 ±5.5 格内的一次全部收回，读档后用）（不在召集名单、`!hasFoundBaker`、非玩家控制、不在吃面包、非 Inert）调原版 `ComeToBaker(召集点)`，最多同时 12 名；夜里暂停新召集。**11-27（K21）改为按天计**：每层每天召 1 名（`RunState.RallyCalls/RallyDawn`，黎明重置，随本局存档），去掉 12 名上限；城堡 ±5.5 格内的流民重新收回不占当天名额。
- `Baker.GetBreadPosition` 后缀：召集点给每个流民一个固定位置（城堡 x ±3，13 档），流民用原版 GoToBaker 跑过去。到达后原版 TryEatBread 失败 → 回 Idle、无营地。
- 停留：每 1.5 秒给已召集的流民刷新 `_idleStarted`，原版 Idle 就不会去找营地，只在原地 ±0.5 闲逛。被赶远（捡币、躲避后超出 5 格）或又进了营地 → 再调一次 `ComeToBaker`（日志 `recalled`）。
- 真面包房：它的 CallBeggars 仍然可以挑走已到达的流民（`_baker` 已空），挑走后从召集名单移除（日志 `taken by bakery`），原版喂面包/晋升不受影响。正在路上的流民 `hasFoundBaker=true`，真面包房不会抢。
- 存档：`Beggar.Persistent_IBehaviour_RetrieveData` 前缀把指向召集点的 `_baker` 临时置空、后缀恢复，存档里这名流民就是「无面包房」。这个补丁没打上时整个卡不生效（日志警告），避免坏档。
- 移除卡 / 本局结束 / 没有城堡：路上的流民 `CancelMoveToBaker()`，名单清空，不再刷新 `_idleStarted`，原版在 `timeToCamp` 后让它们回最近的营地。
- 删除旧方案（`camp.RemoveBeggar` + 拦截 `Mover.SetGoal/SetGoalNoHaglet`）。

## 测试步骤（简单或和平难度，测试存档槽 3）

1. **召集**：cfg `Debug.OfferCards = harvest_rally`，F9 拿卡。白天日志每 1.5 秒一条
   `[rally] called Beggar(Clone)#XXXX from camp BeggarCamp@-85 at x=-83.0 -> spot 1.5 (castle 0.0, camp now 2/3, rallied 1/12)`，
   首次另有 `[rally] rally point created (inactive Baker, no shop/bread)`。流民从营地**跑**向城堡（不是走），中途不来回折返。
2. **到达停留**：每名流民到了有一条 `[rally] <名字> arrived at x=… (spot …, castle …), waiting to be hired`；之后在城堡 ±3 格内小范围闲逛，至少观察 2 分钟不回营地（无 `recalled` 刷屏）。截图城堡附近的流民群。
3. **营地再生**：召集日志里 `camp now n/max` 变少；过一会儿营地重新出现流民，新流民继续被召集，直到 `rallied 12/12` 后停止召集。
4. **雇佣**：在城堡旁扔金币，流民捡币变农民，日志 `[rally] … no longer rallied: hired or despawned (rallied 11/12)`，随后补召集一名。
5. **夜晚**：入夜后不再出现 `called`；有敌人靠近时流民照原版蹲下躲避（Ctrl+F10 刷怪验证，简单难度）；天亮后继续召集，躲避后若离位置 >5 格有 `recalled`，跑回城堡。
6. **真面包房**（有面包房的地图/岛）：买面包后，面包房仍能叫走流民去吃面包、晋升；被叫走的召集流民有 `taken by bakery@x` 日志。未召集的营地流民照原版被面包房叫走。
7. **存读档**：召集若干名（有在路上的、有已到达的）后存档退出再读档。预期：存档无报错（日志无 `GetID`/`PersistentLink` 异常）；读档后召集名单从 0 开始，读档后第一个 1.5 秒内城堡旁的流民一次性重新 `called …`，随后立刻 `arrived`，不会先跑回营地再回来。
8. **移除卡**：用调试手段移除卡或 Ctrl+F9 重置本局，日志 `[rally] released N vagrant(s) (card inactive), M were still on the way`；之后流民在原地闲逛一段时间（`timeToCamp`）后各自回最近的营地，与原版一致。
9. **登岛**：带卡乘船到新岛，新岛城堡建起后重新召集（旧岛名单在换场景后自动清掉，日志 `hired or despawned` 或直接重新 `called`）。

## 风险

- 未激活 Baker 的做法离线推断安全（只读到 `_beggars`/`_breads`/`transform`），需要游戏内确认 `AddComponent<Baker>` 在未激活物体上不触发 Awake（若触发，日志会有 PayableShop 相关报错）。
- `timeToCamp` 的具体值未知；靠每 1.5 秒刷新 `_idleStarted` 保证不回营。
- 同时最多 12 名按召集名单计；读档后名单重建，期间旧的城堡旁流民会被优先重新召集。

## 11-27 修订（K21）验证

- 卡可叠 3 层。白天日志 `[rally] call 1/n today: Beggar(Clone)#XXXX from camp … (castle …, camp now a/b, waiting k)`，每天最多 n 条 `call`；天亮后计数归零。读档时城堡旁的流民是 `[rally] re-adopted: …`，不占名额。
- 营地人数：`camp now a/b` 只数真正属于该营地、在场景里的流民。营地列表里有残留（已离开、被回收进对象池、重复、已加入别的营地）时，先出一条 `[rally] camp BeggarCamp@x: dropped N stale entries from its vagrant list (104 -> 2)` 并清掉；流民收容所黎明补人前也做同样清理。
