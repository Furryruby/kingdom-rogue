namespace KingdomRogue.Data
{
    /// <summary>
    /// Aggregated effect values for the current run. Rebuilt from scratch whenever the picks change,
    /// so every field must start at its neutral value.
    /// </summary>
    internal sealed class RogueStats
    {
        // Economy
        public float CoinBonusChance;
        /// <summary>金币士气：主钱袋金币提高全体攻速（StatApplier.MoraleBonus）。</summary>
        public bool CoinMorale;
        /// <summary>旧字段，读档时不再由金库士气写入。</summary>
        public bool TreasuryMorale;
        public float InterestPct;
        public int InterestCap;
        public float InterestCapMult = 1f;
        public int FarmYieldBonus;
        public float PriceDiscount;
        /// <summary>建筑大师：全体攻击频率 +30%。</summary>
        public float ArchitectAttackPct;
        /// <summary>森林之王：狩猎羁绊数值和上限倍率，默认 1。</summary>
        public float HuntBondMult = 1f;
        /// <summary>永恒城墙：夜里每秒回复最大生命的比例。</summary>
        public float WallRegenPctPerSecond;
        /// <summary>王朝传承：按已摧毁传送门加全体攻速。</summary>
        public bool PortalAttackSpeed;
        /// <summary>Percentage price increases (R4 苛税), kept apart from discounts because Norse Lands shields skip them (K29).</summary>
        public float PriceSurcharge;
        public int GemEveryNDawns;
        public int BeggarsPerDawn;
        /// <summary>流民归心: vagrants called to the castle per day (one per stack), where they wait to be hired (HarvestEffects).</summary>
        public int BeggarRallyPerDay;
        public int ExtraDraftChoices;
        /// <summary>Extra reroll charges granted on every new island (crown bond, 命运丝线, 命运骰子); the base 3 is RunManager.BaseRerollsPerIsland.</summary>
        public int RerollsPerIsland;

        // Hunt
        public float WildlifeDamageMult = 1f;
        public int WildlifeDamageBonus;
        // Rabbits (small critters): common hunt cards act on these.
        public int RabbitsPerDawn;
        /// <summary>猎场开辟：1 层兔鹿合计 +4，2 层 +8。</summary>
        public int QuarryStacks;
        /// <summary>战利品架：每天固定 5 金。攻速加成存在本局存档里，每天 +1%，到 10% 停止。</summary>
        public bool TrophyRack;
        /// <summary>王室敕令：每次重抽少收的金币，1 层 1 枚，2 层 2 枚。</summary>
        public int EdictDiscount;
        /// <summary>传令官：君主 10 格内友军移速 +15%，白天黑夜都算。</summary>
        public bool PageAura;
        public bool RabbitDoubling;
        /// <summary>Chance that a rabbit drops one extra coin; each full 1.0 is a guaranteed extra coin, the remainder is the chance for one more.</summary>
        public float RabbitExtraCoinChance;
        public float RabbitCoinMult = 1f;
        public bool RabbitSnare;
        // Deer: only fusion/king cards add coins; the dawn count and +coins also come from the hunt bond (H3, see SynergyEffects).
        public int DeerPerDawn = 0;
        public int DeerCoinBonus;
        public float DeerCoinMult = 1f;
        public float HuntRangeMult = 1f;
        public float GemShardChance;
        public bool FurTrade;
        /// <summary>猎手训练: night cooldown cut per wildlife kill of that archer today (first HuntEffects.TrainingKills kills).</summary>
        public float HunterTrainingPct;
        /// <summary>鹿群: deer cloned at dawn, up to HuntEffects.MaxHerdDeer alive.</summary>
        public int DeerHerdPerDawn;

        // Combat. K6: the "...Mult" damage fields are 1 + Σ(+X%) − Σ(−X%) (cards add/subtract, never multiply); DamageHooks turns the part
        // above 1 into a double-damage chance and the part below 1 into a halve/block chance. The true multipliers are FireDamageMult,
        // MarksmanDamageMult, CritMult, RoyalArtilleryMult and the "...X" fields.
        public float ArrowDamageMult = 1f;
        /// <summary>兵工厂: ×N on catapult, ballista and pikeman damage.</summary>
        public float EngineerDamageX = 1f;
        /// <summary>猎手之眼: ×N on archer damage to wildlife.</summary>
        public float WildlifeDamageX = 1f;
        public float ArcherCooldownMult = 1f;
        public float ArcherRangeMult = 1f;
        public float KnightDamageMult = 1f;
        public float KnightCooldownMult = 1f;
        public float SiegeDamageMult = 1f;
        /// <summary>长矛兵双倍伤害层（重型弩矢、老兵长枪兵）。弩炮走 <see cref="SiegeDamageMult"/>。</summary>
        public float PikeDamageMult = 1f;
        /// <summary>兵工厂给长矛兵的独立伤害倍率。投石机和弩炮走 <see cref="EngineerDamageX"/>。</summary>
        public float PikeArsenalX = 1f;
        /// <summary>铁血王国：全体伤害的独立倍率区，与双倍概率、暴击相乘。</summary>
        public float IronKingdomMult = 1f;
        /// <summary>岛志：每座记过的岛 +5% 攻速，同时 +5% 双倍伤害概率。最多 6 座。</summary>
        public bool IslandLog;
        public float IslandLogBonus;
        /// <summary>旧档字段。海图室已移出卡池，不再参与抽卡权重。</summary>
        public bool ChartRoom;
        public bool BloodMail;
        public bool BloodRampart;
        public bool HuntDrive;
        /// <summary>协同施工：其他工时减免封顶之后，再把工时乘 2/3。</summary>
        public bool WorkerCrew;
        /// <summary>千仓万箱：每个黎明直接给的金币，不进农田产量。</summary>
        public int FarmFlatDaily;
        public float FireDamageMult = 1f;
        public float GlobalOutgoingMult = 1f;
        public float UnitDamageTakenMult = 1f;
        public float WallDamageTakenMult = 1f;
        public float SteedSpeedMult = 1f;
        public float SteedStaminaMult = 1f;
        public int CrownWardPerNight;

        // Special units
        public int MarksmanEvery;
        public float MarksmanDamageMult = 2f;
        public float MarksmanRangeMult = 1f;
        /// <summary>每级每座岛最多晋升 4 人。0 = 没拿这张卡，计数挂钩立刻返回。</summary>
        public int ArcherElite;
        public int HuntElite;
        public int WorkerElite;
        public int FarmerElite;
        public int KnightElite;
        public bool InvincibleDog;
        public bool InvincibleHermit;
        public bool Paladins;
        public float PaladinDamageTakenMult = 0.5f;
        public int MilitiaAttackBonus;
        /// <summary>农民和工人的移动速度加成。民兵训练、全民皆兵写入。0.15 表示 +15%。</summary>
        public float CivilianMovePct;
        public float WorkerWorkTimeMult = 1f;
        public float CivilianDamageTakenMult = 1f;

        // Building
        public bool StoneTech;
        public bool IronTech;
        public bool BlessArcher;
        public bool BlessKnight;
        public bool BlessWorker;
        public bool BlessFarmer;
        public float StructurePowerMult = 1f;
        public float BannerRadiusMult = 1f;
        public bool BannerDoubleOnPaladin;
        public int MintBonusCoins;

        // Fusion-only effects
        public bool SniperSquad;
        public float ArrowKillCoinChance;
        public float KnightKillCoinChance;
        public float WallDamagePerFarmland;
        public float FireArrowChance;

        // Harvest / economy extras
        public int ExtraFarmlandsPerFarmhouse;
        /// <summary>伐木: extra coins on every tree a worker chops down.</summary>
        public int LumberCoins;
        /// <summary>丰收集市 stacks (0–2). Shop caps are applied at runtime, not baked into the vanilla save.</summary>
        public int ShopStockStacks;
        /// <summary>勤勉农夫: farmers keep farming at night and never flee.</summary>
        public bool TirelessFarmers;
        public float FarmYieldMult = 1f;
        public int WinterCoinsPerFarmland;
        public int DawnCoinsPerFarmland;
        public int DawnCoinsPerStrongWall;
        public int PeasantsPerDawn;
        public float ShopDiscount;
        public float CastleDiscount;
        public int ShieldPriceCut;
        public bool NoDiscounts;
        public float GoldTouchChance;
        public bool LegacyDouble;

        // Archery / siege extras
        public bool PerfectAim;
        public float CritChance;
        public float CritMult = 3f;
        public float WallsideCooldownMult = 1f;
        public float KnightArcherDamageMult = 1f;
        public float NightArcherCooldownMult = 1f;
        public float CatapultDamageMult = 1f;
        public float PikePerThreeFarmers;
        public float RoyalArtilleryMult = 1f;

        // Map-bound siege cards (I3)
        public float NinjaDamageMult = 1f;
        public float NinjaTakenMult = 1f;
        public float BerserkerDamageMult = 1f;
        public float BerserkerHpMult = 1f;
        /// <summary>守城工事: price cut for the catapult workshop / oil barrels / pike shop / ballista tower upgrade.</summary>
        public float SiegePriceCut;
        /// <summary>守城工事: catapult crank rate and ballista reload speed bonus.</summary>
        public float SiegeReloadPct;

        // Bulwark / knight / crown extras
        public int WallRegenPerTick;
        public bool WallThorns;
        /// <summary>铁壁 5 点：城墙每次挨打反弹的伤害。和荆棘墙的 1 点相加。</summary>
        public int WallThornBonus;
        /// <summary>铁壁 5 点：箭塔上的弓手攻速 +30%，只在塔上。</summary>
        public bool TowerArcherHaste;
        public bool WallUndying;
        /// <summary>永恒城墙：城墙最大生命 × 这个数。</summary>
        public float WallLifeMult = 1f;
        /// <summary>王者之剑：骑士钱袋上限 × 这个数。骑士的生命是钱袋。</summary>
        public float KnightLifeMult = 1f;
        /// <summary>融合王卡：城墙和骑士每天第一次倒下时回到一半生命。</summary>
        public bool DailyRevive;
        /// <summary>箭雨+狩猎：每支箭有这么高的概率再射一支，不花钱。</summary>
        public float ExtraArrowChance;
        /// <summary>国库+王权：有允许的金币时再射一支，并扣 1 枚。</summary>
        public bool PaidExtraArrow;
        /// <summary>丰收+航海：难民营按概率刷出带工具的人。</summary>
        public bool CampTools;
        /// <summary>冲锋列队：小队攻速、移速。</summary>
        public float SquadAtkPct;
        public float SquadMovePct;
        /// <summary>齐射列队：小队弓手攻速。</summary>
        public float SquadShootPct;
        public float WallDamageTakenNightMult = 1f;
        public float KnightPortalDamageMult = 1f;
        public float KnightTakenMult = 1f;
        public int KnightThorns;
        public float KnightThornsMult = 1f;
        public float KnightShieldWallPct;
        public float SquadKnightTakenMult = 1f;
        public float SquadArcherPortalMult = 1f;
        public bool KnightUndying;
        public bool MartyrKnights;
        public bool CrownSacrifice;
        public bool DestinyChild;
        public float SteedForestBoost;
        public float SteedRestMult = 1f;
        public int GemShardsPerGem = 5;

        // Blood
        public float NightKillCoinChance;
        public float RedMoonDamageMult = 1f;
        public bool LastStand;
        public bool SacrificeFire;
        public bool BloodPact;
        public float NightOutgoingMult = 1f;
        public float DayOutgoingMult = 1f;
        public float NightIncomingMult = 1f;
        public int RedMoonDawnCoinsPerFarmland;

        // Voyage
        public int BoatExtraFarmers;
        public int BoatExtraWorkers;
        public int BoatExtraKnights;
        // J2 远洋舰队: 弓手 / 村民 / 特殊单位 slots. Peasants and special units cannot board (no Embarkee), so VoyageEffects folds them into archers.
        public int BoatExtraArchers;
        public int BoatExtraPeasants;
        /// <summary>航海羁绊第二档或海上霸主：跟着骑士的弓手不受船上弓手坑数量限制。</summary>
        public bool SquadArchersUncapped;
        public int BoatExtraSpecials;
        /// <summary>海上霸主: multiplies only the fleet bonus (slots = vanilla + bonus x mult).</summary>
        public float BoatFleetMult = 1f;
        public float WharfWorkMult = 1f;
        public int ExtraBoatParts;
        public int LandingCoinsPerPassenger;
        public float LandingTradePct;
        /// <summary>顺风: the first day after a landing, units move at double speed and the monarch at +30%.</summary>
        public bool ShoreRush;
        /// <summary>猎物丰登: wildlife coins +50% for the first 3 days after a landing.</summary>
        public bool ShoreHunt;
        /// <summary>登陆饷: 15 coins at each of the next 3 dawns after the arrival day.</summary>
        public bool ShorePay;
        public int MigrantsPerFarmer;
        public float VeteranArcherPct;
        public float VeteranKnightPct;
        public float VeteranWorkerPct;
        public float VeteranPikemanPct;
        public bool VeteranFarmers;
        public bool HermesPurse;
        /// <summary>登陆战: the first 3 days after returning to an island already visited (RunState.LandingBattleLeft).</summary>
        public bool LandingBattle;
        /// <summary>远洋商路: periodic drafts get RunState.SeaRouteBonus extra choices.</summary>
        public bool SeaRoute;

        // ───────────── School bonds (H1–H4, H6) — all derived from the held cards in SynergyEffects.Apply ─────────────
        /// <summary>School points (index = (int)School). Derived from the picks, never saved.</summary>
        public int[] SchoolPoints = new int[(int)School.Random + 1];
        /// <summary>Treasury + Harvest + Hunt points together (one shared line that upgrades the purse).</summary>
        public int EconPoints;
        /// <summary>0..4: 大钱袋 / 双钱袋 / 三钱袋 / 金库 (economy points, plus +1 per 赫尔墨斯钱袋 card, max 4).</summary>
        public int PurseLevel;
        /// <summary>Squad specials per knight squad: 0 / 1 (3 points) / 2 (6 points).</summary>
        public int SquadSpecials;
        /// <summary>Squad specials share half of the knight's damage reduction and thorns (knight 6 points).</summary>
        public bool SquadShare;
        public bool MasonSong;
        public bool NightFortify;
        /// <summary>Extra damage for the engineering units that exist on this map: +20% (3 points), +50% (6 points).</summary>
        public float EngineerBonus;
        public bool FlameShot;
        public int CrownKingCapBonus;
        /// <summary>猩红预兆 / 血之馈赠 cards (former blood bond).</summary>
        public bool CrimsonOmen;
        public bool BloodGift;
        /// <summary>Veterans per kind: 15, or 25 with the voyage bond (6 points).</summary>
        public int VeteranCap = 15;
        /// <summary>Bond tier per school (index = (int)School): 0, 1 (3 points), 2 (6 points). Read by BondEffects.</summary>
        public int[] BondTiers = new int[(int)School.Random + 1];
        /// <summary>奇思妙想：当天的四个修正正在生效。</summary>
        public bool Whim;

        // K7 fusions (former contract boons)
        /// <summary>孤王: the first hit on an ally near the monarch each night opens a short shield.</summary>
        public bool LoneKing;
        /// <summary>Drafts given by the periodic draft (every DraftEveryNDawns dawns, default 4). 丰年已删除，保持 1。</summary>
        public int DraftsPerDawn = 1;

        // K8/K9 negative effects (NegativeEffects.Apply)
        /// <summary>R8 腐蚀: chance that a hit on a wall deals double damage (added on its own, not netted against the wall block chances).</summary>
        public float WallCorrosion;
    }
}
