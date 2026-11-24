# KingdomRogue v2 技术调研 A（只读，2026-11-24）

> 范围：I1 兔子 / I3 地图→兵种表 / H4 骑士小队特殊单位 / H6 火箭。
> 方法：ApiDump + Dis 反汇编 + UnityPy 离线读 resources.assets。工具用法见 `v2技术调研.md` 第 0 节。
> 每节末尾「结论 / 切入点 / 风险与兜底 / 需运行时验证」。临时脚本在 `research\tmpA\`。
> 游戏版本 2.4.3，Il2Cpp 互操作程序集 `BepInEx\interop\Assembly-CSharp.dll`。

---

## 1. I1 兔子

### 1.1 类与预制体（确认）

- **兔子 = `Critter : MonoBehaviour`**（没有 `Rabbit` 类；统计项叫 `Stat.HuntedBunnies`，`Critter.HandleOnDeath` 里 `Stats.Increment(0x2E=46)` 即该统计，需运行时核对）。
- `Critter` 字段（`d_critter_fields.txt`）：`walkSpeed:float(0x20)`、`recolor:Gradient`、`specialSoundEmmiters`、`specialSoundsFrequencyMinMax`、`_yieldCurrencyType:CurrencyType(0x40)`、`_damageable:Damageable(0x48)`、`_petrifiable`、`_animator`、`_animSync`、`_mover:Mover(0x70)`、`_habitat:FloatRange(0x78)`、`_habitatSet:bool(0x80)`、`_spriteFX`、`_sprite`。
- 方法：`Awake / OnEnable / OnDisable / OnDestroy / HandleOnDeath(GameObject killer) / Wander() / SpecialSoundRoutine() / OnPush(Vector2) / StartPetrifyInternal / EndPetrifyInternal / CrumbleInternal / SetAnimation(int) / RegisterWithNetworkBoss / DeregisterWithNetworkBoss`。
- 预制体组件（离线读出）：`Transform, SpriteRenderer, Animator, Rigidbody2D, Mover, Damageable, FixedTransform, Critter, SpriteRendererFX, PositionSync, AnimationSync, BiomeSpriteSwapper, BiomeAnimationSwapper, AudioEventsHelper, Petrifiable, CircleCollider2D`。**没有** Deer 那样的 `Scanner/StateMachine`，也没有 `CRPCAutoRegister/Persistent`（所以兔子不进存档，读档后由人口控制器重新刷）。
- 基础预制体 GameObject 名 `Critter`（resources.assets pid 19677 / MB 90070）。**`Critter` 组件挂在多个预制体上，不只是兔子：**

| 预制体名 | 出现 | 说明 |
|---|---|---|
| `Critter` | 所有地图（默认 `DefaultCritterSeasonList`；Bamboo/OakAndBirch/K80s 全季） | 通用小动物（兔子，按生物群系 `BiomeSpriteSwapper` 换皮） |
| `CritterVariant_squirrel_norselands` | Norse（四季）、Greece（权重 1/4） | 松鼠 |
| `CritterVariant_grouse_f/m_norselands` | Norse 夏/秋 | 松鸡 |
| `CritterVariant`（BoxCollider2D） | Dead Lands（权重 1/6） | 死域变种 |
| `Critter_Tutorial`（×10，含 level1/3/4 场景内） | 教程 | 带 Persistent/CRPCAutoRegister |

  → 判断"兔子"时建议：`go.GetComponent<Critter>() != null` 整体视为"小猎物"（所有变种都是 Critter，行为一致、同样掉 1 币）。如果一定要区分，用 `go.name.StartsWith("Critter")` 且不含 `Variant`（克隆后名字带 `(Clone)`）。**推荐不区分**。

### 1.2 数值（原版）

- `Damageable`：`initialHitPoints=1`，`damagedBy=246`（含 Arrow=2…），`destroyOnDeath=1`，`persistOnDeath=0`，`syncHP=0`。**1 血，一箭必死。**
- **掉金：`Critter.HandleOnDeath` 只掉 1 枚**：`CurrencyManagerExt.SpawnCurrency(_yieldCurrencyType, pos, rot, …)` 生成 1 个 `Droppable` → `Droppable.Drop(...)`（反汇编 `d_critter.txt` 717-842 行）。没有 `numCoinsDropped` 这种字段。对比鹿：`Deer.numCoinsDropped = 3`、`_yieldCurrencyType = 0`（Coins）。兔子的 `_yieldCurrencyType` 因 Gradient 反序列化失败未能离线读出，**预期也是 0（Coins）→ 需运行时验证**（杀一只兔子看掉的是币还是别的）。
- 因此"皮毛商人 +1 金/层 / 皮货贸易 +1 / 森林之王 ×2"= 在 `Damageable.ReceiveDamage` 后置补丁里（沿用现有 `DamageHooks.Postfix` 里的 `HuntEffects.OnWildlifeKilled`）按 `1 + bonus` 总数用 `GameAccess.DropCoin(pos, n)` 补发（原版那 1 枚照掉，补 `bonus` 枚；"×2"补 `base` 枚）。不要去改 `HandleOnDeath`。

### 1.3 生成 / 复制（参照复制鹿）

- 现有 `HuntEffects.SpawnDeer`：`GameAccess.FindAll<Deer>()` → `Object.Instantiate(source.gameObject, pos, rot, parent)`。**兔子完全同法可用**：
  - `Critter.Awake` 只做 `Require.Component`、`NetworkPostbox.AddAuthDependentObject`、`enabled = NetworkBigBoss.HasWorldAuth`；单机主机下为 true，OK。
  - `_habitat` 是**运行时**字段，不是序列化字段：`Critter+<Wander>d__23.MoveNext`（`d_critter_wander.txt`）第一次进入时若 `!_habitatSet` 就用**当前位置 ±常量**（`[1830B0BCCh]`）自动建立栖息范围 → 克隆体会在克隆处周围游荡，无需额外初始化。
  - 克隆时 `OnEnable` 会重新 `StartCoroutine(Wander)`、订阅 `Damageable.OnDeath`。✔
- **没有活兔子时的兜底**（"全图没有兔子时在流民营地附近草地生成"）：
  - 取预制体：①首选 `PopulationController`（`FindAll<PopulationController>()` 里 `useBiomeCritters==true` 的，名字 `Thicket`/`BerryBush*`）的 `prefab`（pid 19677 那个 `Critter`）；②或 `BiomeHolder.Inst.curBiomeAssets.springCritterTypes.prefab[0]`（`CritterSeasonTypes.prefab : GameObject[]`、`spawnChance : int[]`）；③`Resources.FindObjectsOfTypeAll<Critter>()` 里 `scene.IsValid()==false` 的预制体资产。
  - 实例化：原版用 `Pool.SpawnGO(prefab, pos, rot, parent)`（`PopulationController.SpawnCreature`，`d_popctl.txt` 787-934 行）。模组里直接 `Object.Instantiate(prefab, pos, Quaternion.identity)` 也可（与克隆鹿一致）；父节点取场景里 `PopulationController.transform.parent` 或现有 Critter 的 parent。位置 y 取 `spawnHeight=0.875`（人口控制器字段）上下。**需运行时验证**：空场景下直接 Instantiate 预制体 `Critter` 是否正常落地（地面 y 在 Pool 里是用 `GAPS.GetRegion` 随机 x + 预制体本地 y）。
  - 原版生成逻辑速记：`PopulationController.Update` 每 `updateInterval` 秒，目标数 = `density × 区域宽度`（`Thicket`：`density=0.225`、`updateInterval=25`、`minimumRegionSize=3`、`useBiomeCritters=1`），不足就 `SpawnCreature()`；`Forest`（鹿）：`density=0.027`、`updateInterval=10`、`minimumRegionSize=20`、`useBiomeCritters=0`。**注意：这就是鹿"上限"的天然来源，且兔子数量会被它自动补充**（所以我们加的兔子太多时不会被清理，但人口控制器的 `PopulationCount()` 只计自己 `_population` 里的，不计我们克隆的 → 不冲突）。

### 1.4 弓手会不会打兔子 / 目标筛选位置

- **会。** 弓手靠 `Archer._wildlifeScanner : Scanner`（序列化字段，`Archer+0x190`）+ `Archer._sharedWildlifeLayer`，`Archer.ShouldShootWildlife()`（`0x1804BA680`）里 `Scanner.GetClosest()` → `_shootingTarget`，射程 `ActiveArrowAttack.Range`，条件含 `Director.IsDaytime`（反汇编：夜里且教程已完成则不打）、不在编队/骑士身边/攻击模式为远程、目标 `Damageable.isDead==false`。
- 扫描器按**图层 `Wildlife`**（`Layers.Wildlife`，`Tags.Wildlife`）筛选，不看类型，所以**凡在 Wildlife 层的东西弓手都会射，鹿和 Critter 一视同仁**。`Archer.ShouldHunt()`/`ConvertToHunter()`（猎人职业，`hunterAnimator`、`borderHuntRange`）同理。`OptionalBehaviours.ArchersDoNotHunt`（挑战选项）会关闭打猎。Pikeman/Knight/Berserker/WarriorPeasant/Worker 也各有 `sharedWildlifeLayer`（Pikeman 还有 `_wildlifeScanner`），即其他兵种也能打。
- 本项目影响点：`DamageHooks.IsKingdomTarget` / `HuntEffects.IsWildlife` 目前只认 `Deer`、`Boar`；**要让兔子吃到猎人本能 ×WildlifeDamageMult（对兔子无意义，1 血）和击杀钩子，必须把 `Critter` 加进 `IsWildlife`**，否则 `OnWildlifeKilled` 不会对兔子触发（皮毛商人就失效）。

### 1.5 冬季

- 季节判定：`World.IsWinter : bool`（属性，`Managers.Inst.world.IsWinter`；也有 `Director.CurrentSeason`、`World.currentSeason : Season`）。
- 冬季控制在 **`PopulationController`**：`Update` 里 `World.IsWinter` → 使用 `winterDensityDefault / winterDensitySpecial`，否则 `density`（`d_popctl.txt` Update）。
  - 灌木丛 `Thicket`（兔子主力）：`winterDensityDefault = 0.0`、`winterDensitySpecial = 0.013`。**默认冬天没有新兔子刷出。**
  - `BerryBush`/`BerryBush_norselands`/`BerryBush_Greece`：`density=0`、`winterDensityDefault=0.01`、`winterDensitySpecial=0.15`（浆果丛冬天会刷小动物，"special" 条件见下）。
  - "special" 条件 = `PopulationController.CanSpawnWinterCritters()`：`ChallengeData.Current` 的选项位 `0x200`（= `OptionalBehaviours.BerriesSpawnWinterCritters`）为真，**或** `CampaignSaveData.GetDeityStatus(3) == 2`（某神像的祝福状态）。
  - 诺斯地图冬季表 `CritterSeasonListWinter_Norselands`：松鼠权重 1、`Critter` 权重 5。
- 已有的兔子在冬天不会被清除（没有按季节销毁的代码）。
- 结论：需求"冬天原版没有兔子时，兔群繁衍也不生成"→ 实现：`HuntEffects.SpawnRabbits` 开头 `if (Managers.Inst.world.IsWinter && !原版有特殊冬季密度) return;`；最简做法就是 `IsWinter` 直接 return（BerryBush 例外很小，可忽略；写进日志 `Rabbits skipped (winter)`）。**需运行时验证**：`GameAccess.Mgr.world.IsWinter` 在黎明回调时取值是否已切到新季节。

### 1.6 "不会被吓跑"

- **兔子（`Critter`）在原版根本没有任何"受惊逃跑"逻辑**：`Critter` 没有 `Scanner`、`StateMachine`、`RunAway`、`threatRange`；只有 `Wander()` 协程（随机选栖息范围内一点 `Mover.SetGoal`，速度 `walkSpeed=0.6` × [`Random.Range`]）。会"吓跑"的是**鹿**（`Deer.RunAway/RunAwayFrom/ShouldRunAway/threatRange=3/alertRange=5/runSpeed=2.75`）和野猪。
- 唯一"被推开"的是 `Critter.OnPush(Vector2)`（`PushablePusher.affectsWildlife`，君主骑马撞到时），它在 `Critter` 里是个几乎空的 override。
- **需求设计影响（小）**：猎兔陷阱 `hunt_snare` 的"兔子不会被吓跑"这半句**无需实现**（原版就不会跑）。如果设计者看到的"兔子跑掉"其实是兔子 `Wander` 在走/弓手射击时它刚好移动导致箭落空，那么真正有意义的是下面的"必中"。建议把卡面改为"弓手射兔子必中；兔子不再乱跑（停下来）"——后者可选：对 `Critter` 的 `Mover` 在陷阱存在时 `Mover.SetGoal` 不再更新（可 Prefix 掉 `Critter.Wander` 的 `MoveNext` 不方便，更简单：持有 snare 时给每只 Critter 的 `walkSpeed *= 0.3`（字段 `Critter.walkSpeed` 在 `Wander` 里每次循环读取 `[rdi+20h]`）。
  需要产品拍板，但技术上都可行。

### 1.7 弓手"必中"能否作用于兔子

- 射击链路：`Archer.FireArrow(int direction, bool perfectShot)`（`0x1804B47D0`）→ `ArrowAttack.FireArrow(GameObject source, GameObject target = _shootingTarget, bool isPerfectShot, bool forceHighShot, bool isBoostedShot)`（`0x1804CA490`）→ `ArrowAttack.BestShotInternal(...)`（按目标 `Collider2D.bounds` + `Rigidbody2D.linearVelocity` 以 `_maxLead` 提前量求抛物线，叠加 `_maxForceError` 随机误差）→ `ArrowAttack.FireArrowInternal(source, arrowPos, isPerfect, Vector2 shootForce)` 生成 `Arrow` 物理飞行。命中靠 `Arrow.OnTriggerEnter2D` 碰撞（`Arrow.TryDamage(Damageable)`→`Damageable.ReceiveDamage(hitDamage × (perfect ? perfectDamageMultiplier : 1), archer, _damageSource)`）。所以兔子（会动 + 体型小的 CircleCollider2D）确实会射偏。
- **推荐"必中"实现（最稳）：** Harmony Postfix `Archer.FireArrow(int direction, bool perfectShot)`：
  ```csharp
  // __instance: Archer
  var t = __instance._shootingTarget;           // Archer._shootingTarget : GameObject（私有字段 interop 暴露为属性）
  if (stats.RabbitSnare && t != null && t.GetComponent<Critter>() != null) {
      var d = t.GetComponent<Damageable>();
      if (d != null && !d.isDead)
          d.ReceiveDamage(1, __instance.gameObject, DamageSource.Arrow);   // 走 DamageHooks，击杀钩子/掉币照常
  }
  ```
  原箭仍会飞出去（视觉效果保留），落地即可。`ReceiveDamage` 里 `Damageable.IsDamagedBy(Arrow)` 对兔子成立（`damagedBy=246`）。需注意 `DamageHooks._depth` 在 Postfix 内调用 `ReceiveDamage` 时是 0 → 正常走钩子（`__0` 缩放对 1 血无影响）。
  - 备选 B：Prefix `ArrowAttack.FireArrow(GameObject source, GameObject target, …)`：若 `target` 为 Critter 且 snare → 不发射，改直接 `ReceiveDamage`（丢失箭矢视觉，不推荐）。
  - 备选 C：把 `ArrowAttack._maxForceError` 临时设 0（共享的 ScriptableObject，影响所有弓手，不推荐）。
- 弓手射击时机/`Hunt` 动画由 `Archer.Behaviour` 决定，Postfix 在 `FireArrow` 调用点发生（动画触发帧），延迟 ≈ 0；视觉上"箭未到兔子就死"。想更自然：Postfix 里用 `Il2Cpp 协程/Invoke` 延迟 0.2~0.4 s 再 `ReceiveDamage`（`MonoBehaviour.Invoke` 不能用于 Il2Cpp 委托时，用现有 `RogueDriver` 的 Update 队列即可）。**需运行时验证。**
- `Archer._shootingTarget` 在 interop 里的访问名：反汇编显示 `Archer._shootingTarget:UnityEngine.GameObject @0x1C8`；`ApiDump` 里是否可见需 `api.ps1 types Archer` 确认（`_huntingTarget`@0x1D0 也一并存在，`ShouldShootWildlife` 把 `_shootingTarget` 赋给 `_huntingTarget`）。

### 1.8 本节结论

| 项 | 结论 | 置信度 |
|---|---|---|
| 兔子类 | `Critter`（预制体 `Critter`；还有松鼠/松鸡/死域变种同类） | 高 |
| 掉金 | 原版 1 枚（`SpawnCurrency`+`Droppable.Drop`）；鹿 3 枚 | 高（币种需验证） |
| 生成 | 克隆活兔子 `Object.Instantiate`（同鹿）；无兔时取 `PopulationController.prefab`(Thicket) 或 `BiomeHolder.curBiomeAssets.*CritterTypes` | 中高 |
| 弓手 | 会打（Wildlife 层扫描器，仅白天），无类型过滤；需把 `Critter` 加入 `IsWildlife` | 高 |
| 冬季 | `World.IsWinter` + `PopulationController.winterDensity*`：Thicket 默认冬天 0 | 高 |
| 吓跑 | **兔子没有逃跑逻辑**；"不会被吓跑"无需实现 | 高 |
| 必中 | Postfix `Archer.FireArrow` 直接对 `_shootingTarget` 的 Critter 结算伤害 | 中（需验证） |

**风险与兜底**：
1. `Critter` 在 Norse/Deadlands 等图表现为松鼠/变种，文案"兔子"需改叫"小动物"或按地图换名（不改机制）。
2. `Instantiate` 克隆的 `Critter` 若在单机客机身份下 `HasWorldAuth=false` → `enabled=false` 不动；本 mod 是单机，忽略。
3. `Damageable.destroyOnDeath=1` + `Pool`：被杀的兔子会被销毁/回收，复制时只复制活的（`!isDead`）。
4. 兔子数量上限 30：用 `FindAll<Critter>()` 计数（含松鼠等），与需求一致。

**需运行时验证清单**：(a) `_yieldCurrencyType`；(b) 无兔时 `Instantiate(预制体)` 落地；(c) 黎明回调时 `World.IsWinter`；(d) Postfix 内 `Archer._shootingTarget` 访问与必中效果；(e) `HuntedBunnies` stat 是否=46。

---


---

## 2. I3 地图 → 单位静态表(催生 影流忍术 / 狂战之怒 / 英灵护佑 / 爆破专家 / 投石 / 弩机 / 长枪兵)

> 数据来源:`BiomeSpecificAssets`(raw_critter.json)、5 个 biome 的 `prefabSwapPool`(resources.assets pid 83552 Bamboo / 83557 Deadlands / 83558 Greece / 83559 K80s / 83560 Norselands)、`ShopPlanner`(pid 8799)、`LevelBlockGroup` 配置、Resources 路径表(`research\tmpA\resmgr.json`)。**以下均为静态推断,置信度见表,"运行时兜底"列为 mod 里可直接用的判定。**

### 2.1 Biomes 枚举与当前地图判定

```
enum Biomes { OakAndBirch=0, Shogun(Bamboo)=1, Deadlands=2, Norselands=3, K80sOakAndBirch=4, Greece=5 }
enum DlcType { NorseLands=0, CallOfOlympus=1, (wardrobe types...) }
```

运行时判定(任选其一,推荐 1):

1. `BiomeHolder.Inst.BiomeIndex`(`get_BiomeIndex` → int,与上面枚举一致;`Knight.TryRecruitAdditionalFollowers` 里 `cmp eax,3` 即 Norselands=3 的旁证)。
   - 静态常量:`BiomeHolder.OakAndBirchBiomeIndex / BambooBiomeIndex / DeadlandsBiomeIndex / NorselandsBiomeIndex / GreeceBiomeIndex / K80sOakAndBirchBiomeIndex`
   - `static Nullable<DlcType> BiomeHolder.BiomeIndexToDlcType(int)`:非 DLC 地图返回 null。
2. `BiomeHolder.curBiomeAssets`(`BiomeSpecificAssets`)/ `curBiomeData`(`BiomeData`,含 `GetAssetSwap<T>`);`BiomeData.Current`。
3. 存档层:`CampaignSaveData.current.BiomeIndex`(`biomeIndex` 字段)、`IslandSaveData.biome`。
4. 内容兜底(最稳,不依赖枚举):
   - `Kingdom.Pikemen`、`Kingdom.catapults : Sided<Catapult>`、`FindObjectsOfType<BombablePortal>()`、`ShopPlanner.GetShopPrefab(ShopType)` / `shopTypePrefabPairs`、`Holder.GetCharacterByTag(string)` / `tagCharacterPairs`(Holder 里有哪些角色就代表本图有什么)。

### 2.2 静态表

| 单位/建筑 | 原版 | Shogun | Dead Lands | Norse | Olympus(Greece) | 80s | 置信度 | 依据 / 运行时兜底 |
|---|---|---|---|---|---|---|---|---|
| 投石车 Catapult(`PayableWorkshop`→`catapultPrefab`/`preBuiltCatapultPrefab`) | ✔ | ✔(Workshop_bamboo) | ✔(Workshop_Deadlands) | **✘**(Workshop→`ShopNpcShield_norselands`) | ✔(Workshop_greece) | ✔ | 高 | Norse 的 prefabSwapPool 把 `Workshop` 换成盾牌 NPC 店。兜底:`Kingdom.catapults` 或 `FindObjectsOfType<Catapult>` |
| 长枪兵 Pikeman(`ShopPike`,`PayableSidedShop`) | ✔ | ✔ | ✔(ShopPike_deadlands) | **✘**(ShopPike→`ShopBerserker_norselands`) | ✔(ShopPike_greece) | ✔ | 高 | `Kingdom.Pikemen`;`Holder.GetCharacterByTag("Pikeman")` |
| 弩机塔 Tower Ballista | ✔ | ✔(_bamboo) | ✔(_deadlands) | **✘ 塔被换成 `Tower_upgrade_FireOil_norselands`**,仅剩 `Hermit House Ballista_norselands` | ✔(Tower Ballista→自身;另有 `Hermit House Ballista_greece`) | ✔ | 中高 | 隐士屋弩机:`LevelBlockGroup.HermitHouseBallista=27`(各图都有该 group,出现概率取决于 land config,**需运行时验证**)。兜底:`FindObjectsOfType<Ballista>()` |
| 炸弹 Bomb / `PayableBombLeft/Right` / `BombablePortal` | ✔ | ✔ | ✔ | ✔ | **大概率 ✘** | ✔ | 中 | 炸弹旗/炸弹依附"悬崖传送门"(`CliffLeft=20/CliffRight=21`、`SkullCliff*=58/59` 组里的 `BombablePortal`);Default/Deadlands/Norse 的 land config 均含 Cliff 组,Greece 的常规 land config 不含。兜底:`FindObjectsOfType<BombablePortal>().Length>0` 或 `PayableBombLeft/Right` 存在 |
| 忍者 Ninja(`ShopNinja`,`Ninja : Fisher`) | ✘ | **✔ 独有** | ✘ | ✘ | ✘ | ✘ | 高 | `BiomeSpecificAssets[Bamboo].uniqueCharacters=Ninja`、`uniqueShopPrefabs=ShopNinja`。`ShopType.NinjaLeft=7/NinjaRight=8`。兜底:`Holder.GetCharacterByTag("Ninja")` |
| 狂战士 Berserker | ✘ | ✘ | ✘ | **✔ 独有**(`Berserker_norselands`、`Berserker_leader_norselands`) | ✘ | ✘ | 高 | `uniqueCharacters`;店:`ShopBerserker_norselands`(替换 ShopPike)。Knight 的"额外冲锋随从"仅 `BiomeIndex==3` 启用 |
| 亡灵战士 WarriorGhost / Leader | ✘ | ✘ | ✘ | **限时召唤**(道具 `HelsHead`) | **限时召唤**(坐骑能力 `SummonGhostSteedAbility`,Cerberus Greece) | ✘ | 高 | **不是可招募的常驻单位**,见 2.4 |

### 2.3 ★ 会改变需求设计的发现

1. **Norse 没有投石车、长枪兵,弩机塔被换成火油塔**:凡依赖 Catapult/Pikeman/Ballista 的卡牌,Norse 图必须禁用或换成 Berserker 系效果。
2. **"奥林匹斯重装长枪兵"在资源里不存在独立 prefab**:`Pikeman` 只有一个 prefab(`Prefabs/Characters/Pikeman`,Greece 图通过 `BiomeData` 换皮 + `ShopPike_greece`)。奥林匹斯独有的战斗单位其实是 **WarriorGhost 系**(英灵)。需求里的"重装长枪兵"应改成 ① Pikeman(Greece 皮肤)或 ② 英灵战士(Warrior_Ghost_Leader_Greece,HP12)。
3. **英灵(Warrior Ghost)不是商店单位**,是限时召唤,且 **Norse 也有**(Hel's Head),不止奥林匹斯。"英灵护佑"卡牌只能:(a) 增强既有召唤(延长 `HelsGhost.Duration`、加 `_vanguardsToSpawn/_archersToSpawn`),或 (b) 自己 `Instantiate` 英灵 prefab 并给 `HelsGhost.Duration` 赋值。纯"商店招募"思路不成立。
4. **Bomb 在 Greece 图大概率没有**,"爆破专家"需 `BombablePortal` 判空后再出现于卡池。

### 2.4 各单位字段(影流忍术 / 狂战之怒 / 英灵护佑 / 爆破专家 可动的数值)

> prefab 序列化值(UnityPy 读取);运行时值请在 Awake 之后读。

| 单位(prefab GO pid) | 关键字段(prefab 值) | 说明 / 改法 |
|---|---|---|
| **Ninja**(22458) | `attackDamage=4`、`numStars=4`(飞镖数)、`rangedAttackRange=7`、HP(`Damageable.initialHitPoints`)=12 | 影流忍术:Postfix 改 `Ninja.attackDamage`/`numStars`/`rangedAttackRange`(字段是实例字段,在 Awake/OnEnable 后写);无 DamageSource.Ninja,伤害不经 DamageHooks 倍率,需自己改字段 |
| **Berserker**(21368) | `attackDamage=2`、`leapDamage=6`、HP=8 | 狂战之怒:改 `attackDamage`/`leapDamage`;`canBeRecruited` 控制能否被骑士征召 |
| **Berserker Leader**(21369) | `attackDamage=5`、`leapDamage=12`、HP=16、`canBeRecruited=0` | 同上 |
| **WarriorGhostLeader**(Greece 21365 / Norse 21370) | `_attackDamage=6`、`_damagePerTick=1`、`_damageTicks=3`、HP=12 | 英灵护佑:改 `_attackDamage` / `_damageTicks` |
| **WarriorGhost 弓手**(19694 Greece / 19831 Norse) | HP=1、`_shootRange` 10(Greece)/ 8(Norse);箭 = `Warrior_Ghost_*_ArrowAttack` | 改 `_shootRange`;箭伤走 `DamageSource.Arrow` |
| 召唤参数 `HelsHead`(Norse 道具) | `_ghostDuration=30`、`_vanguardsToSpawn=1`、`_archersToSpawn=4`、`_itemCooldown=35`、`_vanguardPrefab=Warrior_Ghost_Leader_norselands`、`_archerPrefab=Warrior_Ghost_norselands` | 直接改这些字段即可加强 |
| 召唤参数 `SummonGhostSteedAbility`(Greece,`Cerberus Greece`) | cooldown=30,数量同上,`_duration=0`,prefab=`Warrior_Ghost_Leader_Greece/Warrior_Ghost_Greece` | 同上 |
| 英灵寿命 | `HelsGhost.Duration`(Int32) | 谁赋值 **需运行时验证**(Postfix `HelsGhost` 的 Awake/Init 读出即可) |
| **Pikeman**(22524) | `useHitPoints=0`(无血量)、伤害来自 `DamageSource.Pike`(DamageHooks 已缩放)、`_pikeCostPerHitInFormation=3` | 已有 Pike 倍率可复用 |
| **Knight**(21371) | `_attackDamage=6`、`_maxArchers=4`、`_numAdditionalChargeFollowers` | — |
| **Bomb** | `Bomb.price=5`、`Bomb.perWorkerRollSpeed=0.45`、`perWorkerRollSpeedCave=0.35`、`Damageable.initialHitPoints=3`;**炸弹旗** `PayableBombLeft/Right.price=18`(继承 `Payable.price/priceIncrease`) | 爆破专家:降 `Bomb.price`/`PayableBomb*.price`,加滚速;爆炸伤害不在 Bomb 脚本,在爆炸 prefab(Explosion/BombablePortal),**需运行时验证**入口 |
| 投石/弩 | 伤害在 `Boulder`/`Bolt` 类,DamageHooks 已通过 `DamageSource.BoulderFriendly=4 / Bolt=64` 缩放 | 无需改字段 |

DamageSource 枚举(可作倍率挂点):Troll=1、Arrow=2、BoulderFriendly=4、BoulderEnemy=8、Knight=16、Ogre=32、Bolt=64、PlayerSteed=128、Pike=256、Fire=512、Stealer=1024、Boar=2048、Trap=4096、Crusher=8192、Fleet=16384、GreedProjectile=32768、SerpentAttack=65536。**没有 Ninja/Berserker/Ghost 来源**,这些单位的伤害加成只能改字段,或在 `DamageHooks.ResolveAttacker` 里按 attacker 的组件类型判断后加倍率(`ReceiveDamage` 的 damager 参数是 GameObject)。

### 2.5 Resources 路径(大小写不敏感,可直接 `Resources.Load`,不在任何 AssetBundle/Addressables 里)

```
Prefabs/Characters/Ninja
Prefabs/Characters/Samurai
Prefabs/Characters/Pikeman
Prefabs/Characters/Knight            (+ _greece / _norselands 变体)
Prefabs/Characters/Archer
Prefabs/Characters/Peasant
Prefabs/Characters/Norselands/Berserker_norselands
Prefabs/Characters/Norselands/Berserker_leader_norselands
Prefabs/Characters/Norselands/Warrior_Ghost_norselands
Prefabs/Characters/Norselands/Warrior_Ghost_Leader_norselands
Prefabs/Characters/Greece/Warrior_Ghost_Greece
Prefabs/Characters/Greece/Warrior_Ghost_Leader_Greece
Prefabs/Objects/Catapult   Prefabs/Objects/PrebuiltCatapult   Prefabs/Objects/Bomb
Prefabs/Buildings and Interactive/ShopNinja
Prefabs/Buildings and Interactive/Norselands/ShopBerserker_norselands
Prefabs/Buildings and Interactive/ShopPike  /ShopPike_deadlands  /Greece/ShopPike_greece
Prefabs/Buildings and Interactive/Tower Ballista (+_bamboo/_deadlands/Greece)
```

### 2.6 风险 / 兜底 / 需运行时验证

- 需运行时验证:① `BiomeHolder.Inst.BiomeIndex` 取值与枚举一致(游戏内各图 log 一次);② Norse 图是否真无投石车/弩机塔(`Holder.GetCharacterByTag` / `FindObjectsOfType`);③ Greece 图是否真无 `BombablePortal`;④ `HelsGhost.Duration` 赋值点;⑤ Ninja/Berserker 实例字段名在 Il2CppInterop 里是否带 `_` 前缀(用 `api.ps1 types Ninja` 已确认字段存在,运行时 `AccessTools.Field` 校验)。
- 兜底:卡池生成时按 "运行时内容判定"(FindObjectsOfType/Holder)而不是只看 BiomeIndex,二者取交集;无法确认的卡牌不进入卡池。

---

## 3. H4 骑士战争小队(Knight 冲锋)特殊单位

### 3.1 小队 = `Knight` + 阵型(Formation)+ 跟随单位

- **触发入口(出击)**:`PayableBorder.Pay → Knight.DoCharge`(玩家在边境旗上付费 → 骑士集结冲锋传送门)。
- `Knight.DoCharge()@0x1805B47A0`:`_shouldCharge=true`,并调用 `Knight.TryRecruitAdditionalFollowers(int amount)@0x1805B9BE0`。
- 成员:
  - `Knight._archers : HashSet<Archer>`(`AddArcher(Archer)`、`RemoveArcher`、`DisbandArchers()`、`numArchers`;`_maxArchers=4`)
  - `Knight._additionalFollowers : List<Berserker>`(仅 Norse;`_numAdditionalChargeFollowers`)
  - `Knight._currentFormation : Formation`;`Knight.TryRecruit(Formation)@0x1805B9E90`:`Formation.RegisterUnit` → 给 `_archers` 逐个 `Archer.TryRecruit(formation)` → 若非盾墙(`Formation.get_IsShieldWall`)则 `TryRecruitAdditionalFollowers(_numAdditionalChargeFollowers)`
  - 状态/协程:`Assemble()`、`Charge()`(FSM 状态)、`ShouldAssemble()/ShouldCharge()/CanCharge()`、`_chargingWithoutArchers`
- **返程/解散事件点**(都会调用 `DisbandAdditionalFollowers()@0x1805B44B0`):`Knight+<Charge>d__159.MoveNext`(冲锋协程结束)、`Knight+<MoveToPillar>d__145.MoveNext`、`Knight.OnLeaveFormation`、`Knight.OnDisable`;`Knight.StartPetrifyInternal → DisbandArchers`。

推荐 Harmony 点:
- 出发:**Postfix `Knight.DoCharge`**(此时 `_archers`、`_additionalFollowers` 已就位)。
- 回城/解散:**Prefix `Knight.DisbandAdditionalFollowers`**(此时 `_additionalFollowers` 仍可枚举,可统计战果/发奖励);自己新增的随从随之被 `Berserker.Disband(knight)` 解散 → 留在城内当守军。

### 3.2 IFormationUnit 与哪些单位能入队(★关键)

```
interface Formation.IFormationUnit {
  bool CanJoinFormation(FormationType, Side); void FormationDestroy(); Formation GetFormation();
  UnitTypes[] GetFormationUnitTypes(); void OnFormationInspire/Rush/RushEnd/Update(); void OnLeaveFormation();
  bool TryRecruit(Formation formation); }
enum Formation.UnitTypes { Archer=0, Knight=1, Squire=2, Pikemen=3, Bomb=4, Gap=5, Player=6, Catapult=7, Ninja=8, Worker=9, AnyShieldedUnit=10, FleetBoat=11, Total=12 }
enum Formation.FormationType { Bomb=0, PassiveShieldWall=1, ActiveShieldWall=2, PlayerFormation=3 }
class Formation : MonoBehaviour { FormationType formationType; Side side; IFormationUnit[] units; UnitTypes[] unitTypes; float[] UnitSpacing;
  List<IFormationUnit> recruitableUnits; Recruit(); StartRecruiting(); static RegisterUnit(...) }
```

- 实现 `IFormationUnit` 的:**Knight、Pikeman**(`Pikeman._currentFormation`、`FormationUnitType`={Pikemen}、`_pikeCostPerHitInFormation=3`),Archer(`TryRecruit(Formation)`)。**`Ninja` 类自身没有 IFormationUnit 实现**(虽然枚举里有 Ninja=8,可能是别处/商店使用,**需运行时验证**)。
- Pikeman 能否加入"骑士冲锋阵型"取决于 `Formation.unitTypes`(prefab 配置):`Pikemen` 通常用于盾墙(Passive/ActiveShieldWall),**骑士冲锋阵型是否含 Pikemen 需运行时验证**(dump 场景里 `Formation` 对象的 `unitTypes`)。

### 3.3 Berserker:唯一"原生可跟随骑士冲锋"的特殊单位

- `Berserker.IsAvailableForJob()`:要求 `canBeRecruited`(prefab=0 的 leader 不行,普通 berserker 可)。
- `Berserker.TryRecruit(Knight)@0x1805D1260`:检查 `side == knight.side` → 设 enemyScanner tags(`attacksPortals` 时含传送门)→ `followTarget = knight`。
- `Berserker.Disband(Knight)@0x1805CECA0`:还原 scanner tags,`followTarget=null`。
- `Berserker.FollowTargetRoutine` / `ShouldFollowTarget`(= `followTarget != null`)。
- 原版 `TryRecruitAdditionalFollowers` 仅 `BiomeHolder.BiomeIndex==3`(Norse)时执行 → **非 Norse 图原版不会拉 Berserker,但调用链本身无地图依赖**。

**可行做法(Berserker 版)**:
1. Postfix `Knight.DoCharge`;
2. `var go = Pool.SpawnOrInstantiateGO(Resources.Load<GameObject>("Prefabs/Characters/Norselands/Berserker_norselands"), pos)`(与 `UnitSpawner` 对 Peasant 的做法一致);
3. `var b = go.GetComponent<Berserker>(); b.TryRecruit(knight)`(**直接调用不需要 `canBeRecruited`**);
4. `knight._additionalFollowers.Add(b)`(Il2Cpp `List<Berserker>`);这样返程时 `DisbandAdditionalFollowers` 自动解散。

### 3.4 Ninja / Pikeman / 英灵 / 其他单位

- **Ninja**(`Ninja : Fisher`)、**英灵**(`WarriorGhost*`,自己的 `HelsGhost` 跟随体系):原版**没有"跟随骑士"的代码**,无法 `TryRecruit(knight)`。强行跟随需自己驱动 `Mover.SetGoal`,会与其 FSM(Fisher 的捕猎/钓鱼状态)冲突 → **不推荐**。
- **Pikeman**:是 `IFormationUnit`,但仅当骑士的 Formation 的 `unitTypes` 含 `Pikemen` 才可 `Formation.RegisterUnit`;需运行时验证。
- 在非匹配地图加载 Ninja/Berserker/ghost prefab:路径都在 Resources 且无 BiomeSwap 前置依赖 → **`Resources.Load` 可行**(Resources 路径表已确认);但 `Berserker.Awake` / `BiomeAnimationSwapper` / 动画 override 在不匹配地图是否能正常显示/战斗 **需运行时验证**(验证:在 Oak 图 `Instantiate` 后看 Animator 是否报错、是否能打 portal)。

### 3.5 兜底方案

- **神射手/精英弓手**:`Knight.AddArcher(Archer)`(或 `Archer.TryRecruit(formation)`)把一个 `Archer`(现有 `EliteUnits` 的 marksman)塞进 `_archers`,`_maxArchers` 上限 4(可改字段)——完全原生支持。
- 若 Berserker 外观/行为在非 Norse 图异常,则全部地图一律用弓手兜底;只在 Norse 图用 Berserker。

### 3.6 ★ 设计影响

- "骑士战争小队里加入 忍者/奥林匹斯重装长枪兵" **无法直接实现**(无原生跟随接口)。**可实现的只有 Berserker(Norse 原生;其他图需验证)与弓手**。建议需求改为:"小队特殊单位 = 狂战士(Norse)/ 神射手(其余图)"。

---

## 4. H6 火矢(FireArrowInternal)

### 4.1 FireArrowInternal 是什么

```
class ArrowAttack : ScriptableObject
  Void FireArrow(GameObject source, GameObject target, bool isPerfect, bool forceHigh, bool isBoosted)  @0x1804CA490
  → BestShotInternal(...)   // 计算抛射力(碰撞体 bounds + Rigidbody 速度预判 _maxLead / _maxForceError)
  → Void FireArrowInternal(GameObject source, Vector3 arrowPosition, bool isPerfectShot, Vector2 shootForce) @0x1804C9F40  // 实际从 Pool 取箭、设初速、挂 Arrow
class Archer : MonoBehaviour
  ArrowAttack _arrowAttack @0x30;  ArrowAttack _fireArrowAttack @0x38;  ArrowAttack ActiveArrowAttack @0x238 (property)
  Void FireArrow(int direction, bool perfectShot) @0x1804B47D0
  Void ActivateBuff(BuffData) → Active=_fireArrowAttack;  DeactivateBuff → Active=_arrowAttack
```

### 4.2 原版火箭已完整存在(外观 + 燃烧)

- 火箭 prefab:`Fire Arrow`(pid 85156)、`Fire Sling Bullet`(Greece);ArrowAttack 资产:`Archer_OakAndBirch_FireArrowAttack`(84403)、`Archer_Norselands_FireArrowAttack`(84401)、`Archer_Greece_FireArrowAttack`(84399)、`Warrior_Ghost_*_FireArrowAttack`。`Archer.Awake` 通过 `BiomeData.GetAssetSwap<ArrowAttack>` 换地图版本。
- `Arrow` 字段:`isFireArrow`(prefab 标志)、`damagePerTick=1`、`damageTicks=3`、`damageDelayOffset=0.5`、`damageDelayTime=1.5`、`hitDamage=1`、`perfectDamageMultiplier=2`。
- `Arrow.TryDamage(Damageable)@0x1804CC7B0`:`isFireArrow && target.IsDamagedBy(DamageSource.Fire 0x200)` → `Damageable.ApplyDelayedDamage(float delay=damageDelayTime, float offset=damageDelayOffset, int damage=damagePerTick, int damageTicks, GameObject damager=arrow.gameObject, DamageSource.Fire, bool repeat=true)`,再走普通命中伤害。`Damageable.EndDelayedDamage()` 可取消持续伤害。
- 燃烧伤害走 `Damageable.ReceiveDamage(..., DamageSource.Fire)`,所以项目现有 `DamageHooks.OutgoingMultiplier` 的 `FireDamageMult`(油桶/焦土/军械库)对 DoT **自动生效**。

### 4.3 推荐实现

**Harmony Prefix/Postfix on `Archer.FireArrow(int, bool)`**:
- Prefix:按概率 p(`FireArrowChance` + `fus_firerain` 的概率相加,**每箭只掷一次**)命中时,保存原 `ActiveArrowAttack`,把 `Archer._arrowAttack`(或 `ActiveArrowAttack` 对应字段)临时设为 `_fireArrowAttack`;Postfix 还原。外观与燃烧均为原版火箭。
- **`_fireArrowAttack` 可能为 null**:`Archer_norselands`(85877)和 `Archer_Soldier_norselands`(85878)的 `_fireArrowAttack = null`(基础 `Archer` 85879 两者都有)→ 必须判空;兜底:`Resources.FindObjectsOfTypeAll<ArrowAttack>()` 找 `Archer_Norselands_FireArrowAttack`。
- 现有 `FireArrowChance` 只是 `DamageHooks.Prefix`(约 76-77 行)里 `Scale(1, FireDamageMult)` 的加伤——**无燃烧、无外观**;改用上面方案时必须**删除/替换**这段,避免重复计算。
- 来源归属:`Arrow.archer`(箭对象上的字段)可用于 `ResolveAttacker`;DoT 的 damager 是**箭 GameObject**,箭被回收后归属可能失效,DamageHooks 里不要假设 damager 一直有 Archer 组件。

### 4.4 与需求的差异 / 风险

- 原版燃烧 = **3 tick × 1 伤害**,首 tick 0.5s、之后每 1.5s(≈4.5s 总长),不是需求里的"每秒 1 点 × 3 秒"。可通过自建 ArrowAttack/Arrow 复制体改 `damageTicks`/`damageDelayTime`(Instantiate 复制一份 prefab 再改字段,不要改共享资产),或在 DoT 的 `ReceiveDamage` Postfix 里缩放。
- **"同一目标不叠加仅刷新"原版无明确保证**:`ApplyDelayedDamage` 的叠加行为 **需运行时验证**(验证:连续两箭打同一只野猪,观察 DoT 总 tick 数);如需刷新,先 `target.EndDelayedDamage()` 再 `ApplyDelayedDamage`,或在 `Arrow.TryDamage` Prefix 里做。
- 火箭只对 `IsDamagedBy(Fire)` 的目标生效(`damagedBy` 掩码含 0x200):**兔子 `damagedBy=246` 不含 Fire(512)** → 火矢不会烧兔子;鹿/野猪需 **运行时验证** 掩码。
- Greece / Norse 的 `Warrior_Ghost_*_FireArrowAttack` 与 Archer 版并存,选择 ArrowAttack 时按**该 Archer 自己的** `_fireArrowAttack`,不要跨地图混用。

### 4.5 运行时验证清单

1. `_fireArrowAttack` 在 Norse 图的 Archer 上是否为 null(预期 null,`Archer_norselands`)。
2. `Archer.FireArrow` Prefix 里改 `_arrowAttack` 后 `ActiveArrowAttack`(`@0x238` 属性)是否立刻生效(它是 property,可能缓存 → 若缓存则直接改 `ActiveArrowAttack` 的后备字段)。
3. 同一目标连续被火箭命中时的 DoT 叠加行为。
4. 鹿/野猪/敌人(Greed 等)的 `damagedBy` 是否含 Fire。
5. `Arrow.archer` 在箭 `TryDamage` 时是否仍有效。
