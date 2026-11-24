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
        public float InterestPct;
        public int InterestCap;
        public float InterestCapMult = 1f;
        public int FarmYieldBonus;
        public float PriceDiscount;
        public int GemEveryNDawns;
        public int BeggarsPerDawn;
        public int ExtraDraftChoices;
        public int FreeRerollsPerDawn;

        // Hunt
        public float WildlifeDamageMult = 1f;
        // Rabbits (small critters): common hunt cards act on these.
        public int RabbitsPerDawn;
        public bool RabbitDoubling;
        public int RabbitCoinBonus;
        public float RabbitCoinMult = 1f;
        public bool RabbitSnare;
        // Deer: only fusion/king cards add coins now; the dawn count comes from the H3 bonds (not built yet).
        public int DeerPerDawn = 0;
        public int DeerCoinBonus;
        public float DeerCoinMult = 1f;
        public float HuntRangeMult = 1f;
        public float GemShardChance;

        // Combat
        public float ArrowDamageMult = 1f;
        public float ArcherCooldownMult = 1f;
        public float ArcherRangeMult = 1f;
        public float KnightDamageMult = 1f;
        public float KnightCooldownMult = 1f;
        public float SiegeDamageMult = 1f;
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
        public bool Paladins;
        public float PaladinDamageTakenMult = 0.5f;
        public int MilitiaAttackBonus;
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
        public float GhostDamageMult = 1f;
        public float GhostDurationMult = 1f;
        public float BombPriceCut;
        public float BombRollSpeedMult = 1f;

        // Bulwark / knight / crown extras
        public int WallRegenPerTick;
        public bool WallThorns;
        public bool WallUndying;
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
        public int BoatExtraPikemen;
        public int BoatExtraKnights;
        public float BoatCapacityMult = 1f;
        public float WharfWorkMult = 1f;
        public int ExtraBoatParts;
        public int LandingCoinsPerPassenger;
        public float LandingTradePct;
        public int MigrantsPerFarmer;
        public int LandingExtraDrafts;
        public float VeteranArcherPct;
        public float VeteranKnightPct;
        public float VeteranWorkerPct;
        public float VeteranPikemanPct;
        public bool VeteranFarmers;
        public bool HermesPurse;

        // Contracts
        public float ContractOutgoingMult = 1f;
        public float ContractIncomingMult = 1f;
        public int DawnCoinTax;
        public bool LoneKing;
        public bool NoRerolls;
        public int DraftsPerDawn = 1;
    }
}
