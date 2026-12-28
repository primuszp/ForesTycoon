using System;
using System.Collections.Generic;
using System.Linq;

namespace ForesTycoon
{
    /// <summary>Every tunable number of the native rules. The order is internal only; files and saves use the names.</summary>
    internal enum Tune
    {
        VehicleTimeScale, ProcessorMass, ForwarderMass,
        ProcessorCapacity, FellingRate, ProcessorUnloadRate, FuelFelling, HarvesterSpeed,
        ForwarderCapacity, ForwarderLoadRate, ForwarderUnloadRate, ForwarderSpeed, ForwarderLoadedSpeed,
        FuelDriving, FuelDrivingLoaded, FuelCrane, DieselPrice,
        WearPerSecond, BreakdownHazard, WearFuelPenalty, WearPacePenalty,
        RepairSeconds, FieldRepairRelief, RepairBaseCost, RepairWearCost, ServicePerSecond, ServiceCostPerWear,
        AsphaltBuild, MacadamBuild, RoadRepairShare, TrailCost,
        SkidTrailOvergrowYears,
        EmptyMass, TimberDensity, Power, MaxTractiveForce, Drivetrain, Braking,
        StandstillGap, FollowingTime, FollowingAcceleration, ComfortableBraking, LateralAcceleration, DragArea,
        RollingAsphalt, RollingGravel, RollingDirt, RoughnessRolling, FuelPerKilowattHour, IdleFuelPerHour,
        TimberPriceFactor, CreditLimit,
        AsphaltWeather, AsphaltRainWeather, MacadamWeather, MacadamRainWeather,
        DirtBuild, DirtWeather, DirtRainWeather, AsphaltBufferMetres, MacadamBufferMetres, DirtBufferMetres, TrailBufferMetres,
        TruckWheelbase, TruckTrack, TruckWheelRadius, TruckMaxSteer, TruckSteerRate, TruckRearAxles, TruckAxleSpacing, TruckTrailerLayout, TruckHitchOffset, TruckDrawbarLength, TruckTrailerLength, TruckTrailerAxles, TruckTrailerAxleSpacing, TruckTrailerMaxAngle, ForwarderFrontLength, ForwarderRearLength, ForwarderTrack, ForwarderWheelRadius, ForwarderMaxSteer, ForwarderSteerRate, ForwarderFrontAxles, ForwarderRearAxles, ForwarderAxleSpacing, ProcessorFrontLength, ProcessorRearLength, ProcessorTrack, ProcessorWheelRadius, ProcessorMaxSteer, ProcessorSteerRate, ProcessorFrontAxles, ProcessorRearAxles, ProcessorAxleSpacing,
        ProcessorSteeringModel, ProcessorWheelbase,
        TruckModelWheelbase, TruckModelTrack, TruckModelWheelRadius, TruckModelHitch, TruckModelTrailerLength,
        ForwarderModelFrontLength, ForwarderModelRearLength, ForwarderModelTrack, ForwarderModelWheelRadius,
        ProcessorModelFrontLength, ProcessorModelRearLength, ProcessorModelTrack, ProcessorModelWheelRadius,
        AudioFadeSeconds, AudioWindReference, AudioRainReference, AudioWindGain, AudioRainGain,
        AudioSeasonGain, AudioThunderGain, AudioDeerGain, SeasonalForestry, ForestWorkReach, MinimumServiceCondition, PlantingCostPerHa, TendingCostPerHa,
        WindGustFactor,
        WindthrowCriticalGust,
        WindthrowSpread,
        WindthrowHazardPerHour,
        WindthrowWetSoilPenalty,
        WindAnchorageSpruce,
        WindAnchoragePine,
        WindAnchorageBroadleaf,
        FireIgnitionPerYear,
        FireSpreadMetresPerMinute,
        FireWindCoefficient,
        FireSlopeCoefficient,
        FireExtinctionMoisture,
        FireGrowthPerHour,
        FireBurnHours,
        FireRainQuench,
        FireMortality,
        ScorchFadeYears,
        FireTruckPrice,
        FireTruckSpeed,
        FireTruckWater,
        FireTruckSuppression,
        FireTruckWaterPerHour,
        FireTruckReach,
        MothGrowthRate,
        MothEnemyResponse,
        MothEnemyPersistence,
        MothDispersal,
        MothWeatherVariance,
        DefoliationThreshold,
        DefoliationHealthLoss,
        DefoliationStress,
        BeetleGrowthRate,
        BeetleEnemyResponse,
        BeetleBreedingBoost,
        BeetleKillRate,
        SnowbreakCriticalLoad,
        SnowbreakSpread,
        SnowbreakHazardPerHour,
        SnowbreakTestLoad,
        ForestryOfficeRequired,
        ForestryOfficePrice,
        ForestryOfficeForesters,
        ForestryOfficeMaxForesters,
        ForesterHirePrice,
        ForesterWagePerHour,
        ForesterReachTiles,
        ForesterSpeed,
        ForesterWorkSeconds,
        BulldozeCostPerTile,
        RailFoundationCost,
        RailSwitchCost,
        LandingBufferMetres,
        OverlandCost,
        ProcessorCutTime,
        TrainLoadedSpeed,
        TrainEmptySpeed,
        TimberSway,
        TimberSwayDamping,
        TrainCapacity,
        TrainAcceleration,
        TrainBraking,
        ProcessorHourCost, ForwarderHourCost, TruckHourCost,
        SkidderCapacity, SkidderHourCost, SkidderPrice, SkidderHandling,
        DepotPrice, ParkingPrice,
    }

    /// <summary>One tunable: which rule it belongs to, how it is shown and the range the game accepts.</summary>
    internal sealed record TuningSpec(Tune Key, string Rule, string Name, string Unit, double Default, double Min, double Max, bool Presentation = false)
    {
        internal string Id => Key.ToString();
    }

    /// <summary>
    /// The world's tunable numbers. Immutable: a change is a new instance, applied through a journaled command, so a
    /// replay and a checkpoint see exactly the values the game ran with. Unlisted names keep their defaults.
    /// </summary>
    internal sealed class GameTuning
    {
        internal static readonly TuningSpec[] Specs =
        {
            new(Tune.VehicleTimeScale, "time.world", "Járműidő szorzó", "×", SimulationWorld.VehicleTimeScale, 1, 20),

            new(Tune.ProcessorMass, "machine.processor", "Gép saját tömege", "kg", 18000, 1000, 100000),
            new(Tune.ForwarderMass, "machine.forwarder", "Gép saját tömege", "kg", 16000, 1000, 100000),
            new(Tune.ProcessorCapacity, "machine.processor", "Rakománykapacitás", "m³", ForestMachine.ProcessorCapacity, 0.5, 20),
            new(Tune.FellingRate, "machine.processor", "Kitermelési ráta", "m³/jármű-s", ForestryLogistics.FellingRate, 0.05, 20),
            new(Tune.ProcessorUnloadRate, "machine.processor", "Lerakodási ráta", "m³/jármű-s", ForestryLogistics.ProcessorUnloadRate, 0.05, 20),
            new(Tune.FuelFelling, "machine.processor", "Vágási üzemanyag", "l/jármű-s", ForestryLogistics.FuelFelling, 0, 10),
            new(Tune.HarvesterSpeed, "machine.processor", "Haladási sebesség", "csempe/jármű-s", ForestryLogistics.HarvesterSpeed, 0.02, 5),

            new(Tune.ForwarderCapacity, "machine.forwarder", "Rakománykapacitás", "m³", ForestMachine.ForwarderCapacity, 1, 60),
            new(Tune.ForwarderLoadRate, "machine.forwarder", "Rakodási ráta", "m³/jármű-s", ForestryLogistics.ForwarderLoadRate, 0.05, 30),
            new(Tune.ForwarderUnloadRate, "machine.forwarder", "Lerakodási ráta", "m³/jármű-s", ForestryLogistics.ForwarderUnloadRate, 0.05, 30),
            new(Tune.ForwarderSpeed, "machine.forwarder", "Üres sebesség", "csempe/jármű-s", ForestryLogistics.ForwarderSpeed, 0.02, 5),
            new(Tune.ForwarderLoadedSpeed, "machine.forwarder", "Rakott sebesség", "csempe/jármű-s", ForestryLogistics.ForwarderLoadedSpeed, 0.02, 5),

            new(Tune.FuelDriving, "machine.movement", "Üres menet üzemanyaga", "l/jármű-s", ForestryLogistics.FuelDriving, 0, 10),
            new(Tune.FuelDrivingLoaded, "machine.movement", "Rakott menet üzemanyaga", "l/jármű-s", ForestryLogistics.FuelDrivingLoaded, 0, 10),
            new(Tune.FuelCrane, "machine.movement", "Darumunka üzemanyaga", "l/jármű-s", ForestryLogistics.FuelCrane, 0, 10),
            new(Tune.DieselPrice, "economy.fuel", "Dízelár", "eFt/l", ForestryLogistics.DieselPrice, 0, 20),

            new(Tune.WearPerSecond, "upkeep.wear", "Kopási ráta", "1/jármű-s", VehicleUpkeep.WearPerSecond, 0, 0.02),
            new(Tune.BreakdownHazard, "upkeep.wear", "Meghibásodási hajlam", "1/jármű-s teljes kopásnál", VehicleUpkeep.BreakdownHazard, 0, 0.5),
            new(Tune.WearFuelPenalty, "upkeep.effects", "Többletfogyasztás teljes kopásnál", "×", VehicleUpkeep.WearFuelPenalty, 0, 5),
            new(Tune.WearPacePenalty, "upkeep.effects", "Lassulás teljes kopásnál", "arány", VehicleUpkeep.WearPacePenalty, 0, 0.9),
            new(Tune.RepairSeconds, "upkeep.repair", "Javítási idő", "jármű-s", VehicleUpkeep.RepairSeconds, 1, 1200),
            new(Tune.FieldRepairRelief, "upkeep.repair", "Kopásenyhítés", "kopás", VehicleUpkeep.FieldRepairRelief, 0, 1),
            new(Tune.RepairBaseCost, "upkeep.repair", "Alapköltség", "eFt", VehicleUpkeep.RepairBaseCost, 0, 10000),
            new(Tune.RepairWearCost, "upkeep.repair", "Kopásköltség", "eFt/teljes kopás", VehicleUpkeep.RepairWearCost, 0, 10000),
            new(Tune.ServicePerSecond, "upkeep.service", "Karbantartási ráta", "1/jármű-s", VehicleUpkeep.ServicePerSecond, 0, 1),
            new(Tune.ServiceCostPerWear, "upkeep.service", "Kopásegység ára", "eFt", VehicleUpkeep.ServiceCostPerWear, 0, 10000),

            new(Tune.AsphaltBuild, "road.build", "Aszfalt", "eFt/csempe", RoadCosts.AsphaltBuild, 0, 100000),
            new(Tune.MacadamBuild, "road.build", "Makadám", "eFt/csempe", RoadCosts.MacadamBuild, 0, 100000),
            new(Tune.RoadRepairShare, "road.repair", "Javítás az építési ár arányában", "× teljes kár", RoadCosts.RepairShare, 0, 5),
            new(Tune.TrailCost, "trail.build", "Nyomkijelölés", "eFt/csempe", RoadCosts.Trail, 0, 10000),

            new(Tune.SkidTrailOvergrowYears, "trail.age", "Benövési idő", "erdőév", TrailAgeRule.DefaultOvergrowYears, 0.1, 50),

            new(Tune.EmptyMass, "vehicle.mass", "Üres tömeg", "kg", TruckSpec.Default.EmptyMass, 2000, 60000),
            new(Tune.TimberDensity, "vehicle.mass", "Fasűrűség", "kg/m³", TruckSpec.Default.TimberDensity, 300, 1300),
            new(Tune.Power, "vehicle.motion", "Motorteljesítmény", "W", TruckSpec.Default.Power, 50000, 1000000),
            new(Tune.MaxTractiveForce, "vehicle.motion", "Legnagyobb vonóerő", "N", TruckSpec.Default.MaxTractiveForce, 10000, 600000),
            new(Tune.Drivetrain, "vehicle.motion", "Hajtáslánc hatásfoka", "1", TruckSpec.Default.Drivetrain, 0.3, 1),
            new(Tune.Braking, "vehicle.motion", "Fékező lassulás", "m/s²", TruckSpec.Default.Braking, 0.3, 10),
            new(Tune.StandstillGap, "vehicle.motion", "Állóhelyzeti rés", "m", TruckSpec.Default.StandstillGap, .1, 15),
            new(Tune.FollowingTime, "vehicle.motion", "Követési idő", "s", 1.7, .1, 10),
            new(Tune.FollowingAcceleration, "vehicle.motion", "Kívánt gyorsulás követéskor", "m/s²", .3, .05, 5),
            new(Tune.ComfortableBraking, "vehicle.motion", "Kényelmes lassulás", "m/s²", TruckSpec.Default.ComfortableBraking, .1, 10),
            new(Tune.LateralAcceleration, "vehicle.motion", "Megengedett oldalgyorsulás", "m/s²", TruckSpec.Default.LateralAcceleration, .1, 6),
            new(Tune.DragArea, "vehicle.resistance", "Légellenállási felület", "m²", TruckSpec.Default.DragArea, 0, 30),
            new(Tune.RollingAsphalt, "vehicle.resistance", "Aszfalt Crr", "1", VehicleDynamics.DefaultRollingAsphalt, 0, 0.3),
            new(Tune.RollingGravel, "vehicle.resistance", "Makadám Crr", "1", VehicleDynamics.DefaultRollingGravel, 0, 0.3),
            new(Tune.RollingDirt, "vehicle.resistance", "Föld Crr", "1", VehicleDynamics.DefaultRollingDirt, 0, 0.5),
            new(Tune.RoughnessRolling, "vehicle.resistance", "Egyenetlenség hatása", "× Crr teljes kárnál", VehicleDynamics.DefaultRoughnessRolling, 0, 10),
            new(Tune.FuelPerKilowattHour, "vehicle.fuel", "Fajlagos fogyasztás", "l/kWh", TruckSpec.Default.FuelPerKilowattHour, 0.05, 1),
            new(Tune.IdleFuelPerHour, "vehicle.fuel", "Alapjárat", "l/h", TruckSpec.Default.IdleFuelPerHour, 0, 30),

            // Economic feedback. Both are formula hooks, so the market price and the credit line can follow the balance or project stocks.
            new(Tune.TimberPriceFactor, "timber.deliver", "Faanyag piaci árszorzó", "×", 4, 0, 10),
            new(Tune.CreditLimit, "economy.balance", "Hitelkeret", "eFt", Economy.StartingCredit, 0, Economy.UnlimitedCredit),

            new(Tune.AsphaltWeather, "road.weather", "Aszfalt romlása szárazon", "állapot/erdőév", RoadWeatherRule.AsphaltBaseRate, 0, 5),
            new(Tune.AsphaltRainWeather, "road.weather", "Aszfalt romlása esőben", "állapot/erdőév/eső", RoadWeatherRule.AsphaltRainRate, 0, 20),
            new(Tune.MacadamWeather, "road.weather", "Makadám romlása szárazon", "állapot/erdőév", RoadWeatherRule.MacadamBaseRate, 0, 5),
            new(Tune.MacadamRainWeather, "road.weather", "Makadám romlása esőben", "állapot/erdőév/eső", RoadWeatherRule.MacadamRainRate, 0, 20),
            new(Tune.DirtBuild, "road.build", "Földút", "eFt/csempe", RoadCosts.DirtBuild, 0, 100000),
            new(Tune.DirtWeather, "road.weather", "Földút romlása szárazon", "állapot/erdőév", .15, 0, 5),
            new(Tune.DirtRainWeather, "road.weather", "Földút romlása esőben", "állapot/erdőév/eső", 2.4, 0, 20),
            new(Tune.AsphaltBufferMetres, "road.build", "Aszfaltút pufferzónája", "m", 50, 0, 500),
            new(Tune.MacadamBufferMetres, "road.build", "Makadámút pufferzónája", "m", 50, 0, 500),
            new(Tune.DirtBufferMetres, "road.build", "Földút pufferzónája", "m", 50, 0, 500),
            new(Tune.TrailBufferMetres, "trail.build", "Közelítőnyom pufferzónája", "m", 25, 0, 500),
            new(Tune.TruckWheelbase, "vehicle.geometry", "Tengelytáv", "m", 4, 1, 12),
            new(Tune.TruckTrack, "vehicle.geometry", "Nyomtáv", "m", 2, 1, 3),
            new(Tune.TruckWheelRadius, "vehicle.geometry", "Keréksugár", "m", 0.5, 0.2, 1.2),
            new(Tune.TruckMaxSteer, "vehicle.geometry", "Legnagyobb kerékkormányszög", "°", 40, 10, 65),
            new(Tune.TruckSteerRate, "vehicle.geometry", "Kormányzási sebesség", "°/s", 35, 1, 120),
            new(Tune.TruckRearAxles, "vehicle.geometry", "Hátsó tengelyek száma", "db", 2, 1, 3),
            new(Tune.TruckAxleSpacing, "vehicle.geometry", "Hátsó tengelyosztás", "m", 1.3, 0.5, 2),
            new(Tune.TruckTrailerLayout, "vehicle.geometry", "Pótkocsi kialakítása", "típus", 1, 0, 2),
            new(Tune.TruckHitchOffset, "vehicle.geometry", "Vonóhorog helye a hátsó tengelycsoporthoz képest", "m", -1.5, -5, 2),
            new(Tune.TruckDrawbarLength, "vehicle.geometry", "Vonórúd hossza", "m", 2.5, 0.5, 8),
            new(Tune.TruckTrailerLength, "vehicle.geometry", "Pótkocsi tengelytáv / királycsap–tengelycsoport", "m", 6, 1, 16),
            new(Tune.TruckTrailerAxles, "vehicle.geometry", "Pótkocsi hátsó tengelyei", "db", 2, 1, 3),
            new(Tune.TruckTrailerAxleSpacing, "vehicle.geometry", "Pótkocsi tengelyosztás", "m", 1.3, 0.5, 2),
            new(Tune.TruckTrailerMaxAngle, "vehicle.geometry", "Passzív csukló szöghatára", "°", 75, 20, 85),
            new(Tune.ForwarderFrontLength, "machine.geometry.forwarder", "Első tengelycsoport–csukló", "m", 2.2, 0.5, 10),
            new(Tune.ForwarderRearLength, "machine.geometry.forwarder", "Csukló–hátsó tengelycsoport", "m", 4.8, 0.5, 12),
            new(Tune.ForwarderTrack, "machine.geometry.forwarder", "Nyomtáv", "m", 2.5, 1, 3.5),
            new(Tune.ForwarderWheelRadius, "machine.geometry.forwarder", "Keréksugár", "m", 0.7, 0.2, 1.2),
            new(Tune.ForwarderMaxSteer, "machine.geometry.forwarder", "Legnagyobb csuklószög", "°", 42, 10, 60),
            new(Tune.ForwarderSteerRate, "machine.geometry.forwarder", "Csuklókormányzás sebessége", "°/s", 30, 1, 120),
            new(Tune.ForwarderFrontAxles, "machine.geometry.forwarder", "Első tengelyek száma", "db", 2, 1, 3),
            new(Tune.ForwarderRearAxles, "machine.geometry.forwarder", "Hátsó tengelyek száma", "db", 2, 1, 3),
            new(Tune.ForwarderAxleSpacing, "machine.geometry.forwarder", "Bogi tengelyosztás", "m", 1.4, 0.5, 2.5),
            new(Tune.ProcessorFrontLength, "machine.geometry.processor", "Első tengelycsoport–csukló", "m", 2.8, 0.5, 10),
            new(Tune.ProcessorRearLength, "machine.geometry.processor", "Csukló–hátsó tengelycsoport", "m", 3.2, 0.5, 12),
            new(Tune.ProcessorTrack, "machine.geometry.processor", "Nyomtáv", "m", 2.5, 1, 3.5),
            new(Tune.ProcessorWheelRadius, "machine.geometry.processor", "Keréksugár", "m", 0.7, 0.2, 1.2),
            new(Tune.ProcessorMaxSteer, "machine.geometry.processor", "Legnagyobb csuklószög", "°", 42, 10, 60),
            new(Tune.ProcessorSteerRate, "machine.geometry.processor", "Csuklókormányzás sebessége", "°/s", 30, 1, 120),
            new(Tune.ProcessorFrontAxles, "machine.geometry.processor", "Első tengelyek száma", "db", 1, 1, 3),
            new(Tune.ProcessorRearAxles, "machine.geometry.processor", "Hátsó tengelyek száma", "db", 1, 1, 3),
            new(Tune.ProcessorAxleSpacing, "machine.geometry.processor", "Bogi tengelyosztás", "m", 1.4, 0.5, 2.5),
            new(Tune.ProcessorSteeringModel, "machine.geometry.processor", "Processzor kormányzási rendszere", "típus", 0, 0, 1),
            new(Tune.ProcessorWheelbase, "machine.geometry.processor", "Tengelytáv kerékkormányzásnál", "m", 3.2326, 1, 12),
            // What the mesh depicts in physical metres. Presentation only: a binding never changes a planned path.
            new(Tune.TruckModelWheelbase, "vehicle.modelBinding", "Teherautó-modell: ábrázolt tengelytáv", "m", 4, 1, 12),
            new(Tune.TruckModelTrack, "vehicle.modelBinding", "Teherautó-modell: ábrázolt nyomtáv", "m", 2, 1, 3),
            new(Tune.TruckModelWheelRadius, "vehicle.modelBinding", "Teherautó-modell: ábrázolt keréksugár", "m", 0.5, 0.2, 1.2),
            new(Tune.TruckModelHitch, "vehicle.modelBinding", "Teherautó-modell: ábrázolt vonóhorog", "m", -1.5, -5, 2),
            new(Tune.TruckModelTrailerLength, "vehicle.modelBinding", "Teherautó-modell: ábrázolt pótkocsihossz", "m", 6, 1, 16),
            new(Tune.ForwarderModelFrontLength, "vehicle.modelBinding", "Forwarder-modell: első tengelycsoport–csukló", "m", 2.2, 0.5, 10),
            new(Tune.ForwarderModelRearLength, "vehicle.modelBinding", "Forwarder-modell: csukló–hátsó tengelycsoport", "m", 4.8, 0.5, 12),
            new(Tune.ForwarderModelTrack, "vehicle.modelBinding", "Forwarder-modell: ábrázolt nyomtáv", "m", 2.5, 1, 3.5),
            new(Tune.ForwarderModelWheelRadius, "vehicle.modelBinding", "Forwarder-modell: ábrázolt keréksugár", "m", 0.7, 0.2, 1.2),
            new(Tune.ProcessorModelFrontLength, "vehicle.modelBinding", "Processzormodell: első tengelycsoport–csukló", "m", 2.8, 0.5, 10),
            new(Tune.ProcessorModelRearLength, "vehicle.modelBinding", "Processzormodell: csukló–hátsó tengelycsoport", "m", 3.2, 0.5, 12),
            new(Tune.ProcessorModelTrack, "vehicle.modelBinding", "Processzormodell: ábrázolt nyomtáv", "m", 2.5, 1, 3.5),
            new(Tune.ProcessorModelWheelRadius, "vehicle.modelBinding", "Processzormodell: ábrázolt keréksugár", "m", 0.7, 0.2, 1.2),
            new(Tune.AudioFadeSeconds, "audio.ambience", "Hangátmenet időállandója", "valós s", 1.5, 0.01, 30, true),
            new(Tune.AudioWindReference, "audio.ambience", "Szél teljes hangerőnél", "m/s", 15, 0.1, 100, true),
            new(Tune.AudioRainReference, "audio.ambience", "Eső teljes hangerőnél", "mm/h", 12, 0.1, 200, true),
            new(Tune.AudioWindGain, "audio.ambience", "Szélhang szintje", "arány", 0.45, 0, 1, true),
            new(Tune.AudioRainGain, "audio.ambience", "Esőhang szintje", "arány", 0.55, 0, 1, true),
            new(Tune.AudioSeasonGain, "audio.ambience", "Évszak hangjának szintje", "arány", 0.3, 0, 1, true),
            new(Tune.AudioThunderGain, "audio.ambience", "Mennydörgés szintje", "arány", 0.65, 0, 1, true),
            new(Tune.AudioDeerGain, "audio.ambience", "Szarvashang szintje", "arány", 0.35, 0, 1, true),
            new(Tune.SeasonalForestry, "forest.plant", "Idényhez kötött telepítés és fakitermelés", "0/1", 1, 0, 1),
            new(Tune.ForestWorkReach, "forest.plant", "Erdőművelés hatótávolsága a hálózattól (0 = szabad játék)", "csempe", 0, 0, 12),
            new(Tune.MinimumServiceCondition, "forest.plant", "Művelés és tűzoltás minimális útállapota", "arány", 0, 0, 1),
            new(Tune.PlantingCostPerHa, "forest.plant", "Telepítés munkadíjjal és csemetével", "eFt/ha", 1000, 0, 100000),
            new(Tune.TendingCostPerHa, "forest.tend", "Ápolás munkadíja", "eFt/ha", 150, 0, 100000),
            // Natural disturbances: docs/termeszeti-katasztrofak.hu.md gives the sources of every default.
            new(Tune.WindGustFactor, "disaster.windthrow", "Széllökés-tényező (lökés / átlagszél)", "×", 2, 1, 3),
            new(Tune.WindthrowCriticalGust, "disaster.windthrow", "Kritikus széllökés H/D=80-as, közepes gyökerezésű fára", "m/s", 30, 5, 80),
            new(Tune.WindthrowSpread, "disaster.windthrow", "A kidőlési görbe szórása", "m/s", 3, 0.5, 20),
            new(Tune.WindthrowHazardPerHour, "disaster.windthrow", "Kidőlési hazárd a kritikus szélnél", "1/óra", 0.2, 0, 10),
            new(Tune.WindthrowWetSoilPenalty, "disaster.windthrow", "Ázott talaj gyengíti a lehorgonyzást", "arány", 0.25, 0, 0.9),
            new(Tune.WindAnchorageSpruce, "disaster.windthrow", "Gyökérzet: lucfenyő (sekély)", "×", 0.8, 0.2, 2),
            new(Tune.WindAnchoragePine, "disaster.windthrow", "Gyökérzet: fenyők (karógyökér)", "×", 1.05, 0.2, 2),
            new(Tune.WindAnchorageBroadleaf, "disaster.windthrow", "Gyökérzet: lomblevelűek", "×", 1.15, 0.2, 2),
            new(Tune.FireIgnitionPerYear, "disaster.fire", "Gyulladás évente, teljesen száraz erdőben", "db/év", 0.8, 0, 100),
            new(Tune.FireSpreadMetresPerMinute, "disaster.fire", "Terjedési sebesség szélcsendben, sík terepen", "m/perc", 1.5, 0, 200),
            new(Tune.FireWindCoefficient, "disaster.fire", "Széltényező (exponenciális)", "1/(m/s)", 0.12, 0, 1),
            new(Tune.FireSlopeCoefficient, "disaster.fire", "Lejtőtényező (tan² szorzója)", "×", 5.3, 0, 50),
            new(Tune.FireExtinctionMoisture, "disaster.fire", "Kioltási nedvesség", "arány", 0.35, 0.05, 1),
            new(Tune.FireGrowthPerHour, "disaster.fire", "A tűz felerősödése", "1/óra", 0.6, 0, 20),
            new(Tune.FireBurnHours, "disaster.fire", "Egy csempe leégése teljes intenzitáson", "óra", 1, 0.1, 200),
            new(Tune.FireRainQuench, "disaster.fire", "Az eső oltóhatása", "1/mm", 0.12, 0, 10),
            new(Tune.FireMortality, "disaster.fire", "A leégett csempén elpusztuló fák aránya", "arány", 0.9, 0, 1),
            new(Tune.ScorchFadeYears, "disaster.fire", "Az égett talaj begyógyulása", "év", 4, 0.1, 50),
            new(Tune.FireTruckPrice, "vehicle.fireTruck", "Tűzoltóautó ára", "eFt", 6000, 0, 10000000),
            new(Tune.FireTruckSpeed, "vehicle.fireTruck", "Haladási sebesség", "csempe/jármű-s", 1.2, 0.05, 10),
            new(Tune.FireTruckWater, "vehicle.fireTruck", "Víztartály", "m³", 8, 0.5, 100),
            new(Tune.FireTruckSuppression, "vehicle.fireTruck", "Oltási teljesítmény", "intenzitás/óra", 4, 0, 100),
            new(Tune.FireTruckWaterPerHour, "vehicle.fireTruck", "Vízfelhasználás oltás közben", "m³/óra", 6, 0.1, 100),
            new(Tune.FireTruckReach, "vehicle.fireTruck", "Sugár hatótávja", "csempe", 3, 0, 10),
            new(Tune.MothGrowthRate, "disaster.insects", "Gyapjaslepke szaporodási ráta (r)", "1/év", 2, 0, 10),
            new(Tune.MothEnemyResponse, "disaster.insects", "Természetes ellenségek válasza (c)", "×", 5, 0, 50),
            new(Tune.MothEnemyPersistence, "disaster.insects", "Ellenségek megmaradása évről évre (s)", "arány", 0.7, 0, 0.99),
            new(Tune.MothDispersal, "disaster.insects", "Szétterjedés a szomszéd csempékre", "arány", 0.08, 0, 0.5),
            new(Tune.MothWeatherVariance, "disaster.insects", "Évjárathatás szórása", "log", 0.3, 0, 3),
            new(Tune.DefoliationThreshold, "disaster.insects", "Tarrágás sűrűsége", "relatív", 0.4, 0.01, 10),
            new(Tune.DefoliationHealthLoss, "disaster.insects", "Egészségvesztés teljes tarrágásnál", "arány", 0.35, 0, 1),
            new(Tune.DefoliationStress, "disaster.insects", "Stresszév teljes tarrágásnál", "év", 1, 0, 10),
            new(Tune.BeetleGrowthRate, "disaster.insects", "Betűzőszú szaporodási ráta", "1/év", 1.4, 0, 10),
            new(Tune.BeetleEnemyResponse, "disaster.insects", "Betűzőszú: ellenségek válasza", "×", 3, 0, 50),
            new(Tune.BeetleBreedingBoost, "disaster.insects", "Széldöntött lucfa szaporítóanyag-hatása", "1/év", 3, 0, 20),
            new(Tune.BeetleKillRate, "disaster.insects", "Betűzőszú: elpusztult lucok aránya tetőzéskor", "arány", 0.35, 0, 1),
            // Snow break after Peltola et al. (1999): crown snow load against stem slenderness, like windthrow.
            new(Tune.SnowbreakCriticalLoad, "disaster.snowbreak", "Kritikus hóteher H/D=80-as fenyőkoronán", "kg/m²", 40, 5, 200),
            new(Tune.SnowbreakSpread, "disaster.snowbreak", "A hótörési görbe szórása", "kg/m²", 10, 1, 50),
            new(Tune.SnowbreakHazardPerHour, "disaster.snowbreak", "Hótörési hazárd a kritikus tehernél", "1/óra", 0.2, 0, 10),
            new(Tune.SnowbreakTestLoad, "disaster.snowbreak", "Teszt-hóteher (teszt-gomb)", "kg/m²", 35, 0, 300),
            // Forestry office: docs/superpowers/specs/2026-12-16-forestry-office-design.md
            new(Tune.ForestryOfficeRequired, "forest.office", "Erdészeti munka csak erdész kiszállásával", "0/1", 0, 0, 1),
            new(Tune.ForestryOfficePrice, "forest.office", "Erdészet építési ára", "eFt", 4000, 0, 10000000),
            new(Tune.ForestryOfficeForesters, "forest.office", "Kezdő erdészlétszám", "fő", 2, 0, 10),
            new(Tune.ForestryOfficeMaxForesters, "forest.office", "Legnagyobb erdészlétszám", "fő", 5, 1, 20),
            new(Tune.ForesterHirePrice, "forest.office", "Erdész felvétele terepjáróval", "eFt", 1200, 0, 10000000),
            new(Tune.ForesterWagePerHour, "forest.office", "Erdész bére", "eFt/jármű-óra", 6, 0, 100000),
            new(Tune.ForesterReachTiles, "forest.office", "Erdészet hatótávja az úthálózaton", "csempe", 80, 1, 1000),
            new(Tune.ForesterSpeed, "forest.office", "Terepjáró haladási sebessége", "csempe/jármű-s", 1.6, 0.05, 10),
            new(Tune.ForesterWorkSeconds, "forest.office", "Erdészi munka a helyszínen", "jármű-s", 60, 0, 36000),
            new(Tune.BulldozeCostPerTile, "road.build", "Buldózer bontás", "eFt/csempe", 40, 0, 100000),
            // OpenTTD charges a foundation where a track cannot sit on the ground; roads follow the ground and need none.
            new(Tune.RailFoundationCost, "road.build", "Vasúti alapozás (töltés)", "eFt/csempe", 150, 0, 100000),
            // Each branch leaves its trunk line through one switch.
            new(Tune.RailSwitchCost, "road.build", "Vasúti váltó", "eFt/db", 400, 0, 100000),
            // Like a road's buffer zone, a landing's opens ground machines may cross off the network, slowly.
            new(Tune.LandingBufferMetres, "road.build", "Rakodó pufferzónája", "m", 50, 0, 500),
            new(Tune.OverlandCost, "trail.build", "Terepi mozgás lassulása a pufferzónában", "×", 3, 1, 20),
            new(Tune.ProcessorCutTime, "machine.processor", "Megfogás és vágás ideje", "jármű-s", 2.2, 0.5, 20),
            new(Tune.TrainLoadedSpeed, "vehicle.train", "Rakott sebesség", "csempe/jármű-s", 0.65, 0.05, 5),
            new(Tune.TrainEmptySpeed, "vehicle.train", "Üres sebesség", "csempe/jármű-s", 0.8, 0.05, 5),
            // How far a held log swings behind the crane tip and how soon it settles, in real crane seconds.
            new(Tune.TimberSway, "machine.logTransfer", "Rönk kilengése a markolóban", "×", 1, 0, 3, true),
            new(Tune.TimberSwayDamping, "machine.logTransfer", "Kilengés csillapodása", "1/s", 0.8, 0.05, 5, true),
            new(Tune.TrainCapacity, "vehicle.train", "Teherbírás", "m³", 45, 4, 200),
            new(Tune.TrainAcceleration, "vehicle.train", "Gyorsulás üresen", "csempe/jármű-s²", 0.16, 0.01, 5),
            new(Tune.TrainBraking, "vehicle.train", "Lassulás üresen", "csempe/jármű-s²", 0.2, 0.01, 5),
            // Operator and depreciation while the machine is out on a job, on top of fuel and repairs.
            new(Tune.ProcessorHourCost, "economy.machineTime", "Processzor gépideje", "eFt/jármű-s", 0.3, 0, 5),
            new(Tune.ForwarderHourCost, "economy.machineTime", "Forwarder gépideje", "eFt/jármű-s", 0.2, 0, 5),
            new(Tune.TruckHourCost, "economy.machineTime", "Teherautó gépideje", "eFt/jármű-s", 0.15, 0, 5),
            // The skidding tractor is the forwarder's cheap small relative. Measured turns are 1.9–3.4 m³, two to four stems
            // (Balkan and Polish time studies), and it grabs its bunch in one go where the forwarder lifts piece by piece:
            // quick at the pile, costly over distance.
            new(Tune.SkidderCapacity, "machine.forwarder", "Vonszoló: egy vonszolt rakomány", "m³", ForestMachine.SkidderCapacity, 1, 60),
            new(Tune.SkidderHourCost, "economy.machineTime", "Vonszoló gépideje", "eFt/jármű-s", 0.1, 0, 5),
            new(Tune.SkidderPrice, "fleet.depot", "Vonszoló traktor ára", "eFt", 3000, 0, 10000000),
            new(Tune.SkidderHandling, "machine.forwarder", "Vonszoló: a rakodás gyorsasága a forwarderéhez képest", "szorzó", 4d / 3, 0.2, 10),
            new(Tune.DepotPrice, "fleet.depot", "További telephely építési ára", "eFt", 4000, 0, 10000000),
            new(Tune.ParkingPrice, "fleet.depot", "Parkoló építési ára", "eFt", 1500, 0, 10000000),
        };

        private static readonly Dictionary<string, TuningSpec> byId = Specs.ToDictionary(s => s.Id, StringComparer.Ordinal);
        private static readonly string[] behaviorKeys = Specs.Select(s => "tuning." + s.Id).ToArray();
        internal static readonly GameTuning Default = ReadAuthoredDefaults();
        private static GameTuning ReadAuthoredDefaults()
        {
            var authored = RuleProject.CreateDefault().Tuning;
            var values = Specs.Select(s => authored.TryGetValue(s.Id, out double value) && double.IsFinite(value) && value >= s.Min && value <= s.Max
                ? value : throw new InvalidOperationException("Hiányzó vagy hibás projektparaméter: " + s.Id)).ToArray();
            return new(values);
        }

        static GameTuning()
        {
            // Every key has exactly one spec, in enum order, so the array can be indexed by the key.
            for (int i = 0; i < Specs.Length; i++)
                if ((int)Specs[i].Key != i) throw new InvalidOperationException("Tuning specs out of order: " + Specs[i].Key);
            if (Specs.Length != Enum.GetValues<Tune>().Length) throw new InvalidOperationException("Tuning spec missing.");
        }

        private readonly double[] values;
        private readonly IBehaviorPolicy behaviors;
        private readonly VehicleRuleProgram vehicleRules;
        internal VehicleRuleProgram VehicleRules => vehicleRules ?? VehicleRuleProgram.Default;
        private GameTuning(double[] values, IBehaviorPolicy behaviors = null, VehicleRuleProgram vehicleRules = null) { this.values = values; this.behaviors = behaviors; this.vehicleRules = vehicleRules; Truck = BuildTruck(); }
        internal GameTuning WithBehaviors(IBehaviorPolicy policy, VehicleRuleProgram vehicleRules = null) => new(values, policy, vehicleRules);

        internal double BaseValue(Tune key) => values[(int)key];
        internal double this[Tune key] => Specs[(int)key].Presentation ? values[(int)key] : behaviors?.Evaluate(new(behaviorKeys[(int)key], "world", 0, values[(int)key])) ?? values[(int)key];
        internal float F(Tune key) => (float)this[key];
        internal static TuningSpec Spec(string id) => byId.TryGetValue(id, out var spec) ? spec : null;
        internal static TuningSpec Spec(Tune key) => Specs[(int)key];

        /// <summary>The truck physics built from the tunables, shared by every vehicle of the world.</summary>
        internal TruckSpec Truck { get; private set; }
        internal TruckSpec SampleTruck() => Truck = BuildTruck();
        internal void RestoreTruck(TruckSpec state) => Truck = state with { Rules = vehicleRules, Geometry = state.Geometry ?? VehicleGeometryProfiles.Truck(this), ModelBinding = VehicleGeometryProfiles.TruckBinding(this) };
        private TruckSpec BuildTruck() => new(F(Tune.EmptyMass), F(Tune.Power), F(Tune.MaxTractiveForce), F(Tune.DragArea), F(Tune.Drivetrain),
            F(Tune.TimberDensity), F(Tune.FuelPerKilowattHour), F(Tune.IdleFuelPerHour), F(Tune.Braking))
        {
            StandstillGap = F(Tune.StandstillGap), FollowingTime = F(Tune.FollowingTime), FollowingAcceleration = F(Tune.FollowingAcceleration),
            ComfortableBraking = Math.Min(F(Tune.ComfortableBraking), F(Tune.Braking)), LateralAcceleration = F(Tune.LateralAcceleration),
            RollingAsphalt = F(Tune.RollingAsphalt), RollingGravel = F(Tune.RollingGravel), RollingDirt = F(Tune.RollingDirt),
            RoughnessRolling = F(Tune.RoughnessRolling), Rules = vehicleRules, Geometry = VehicleGeometryProfiles.Truck(this),
            ModelBinding = VehicleGeometryProfiles.TruckBinding(this)
        };

        internal bool IsDefault => Specs.All(s => values[(int)s.Key] == s.Default);

        /// <summary>Only the values that differ from the defaults, by name — what files and saves store.</summary>
        internal Dictionary<string, double> ToOverrides() =>
            Specs.Where(s => values[(int)s.Key] != s.Default).ToDictionary(s => s.Id, s => values[(int)s.Key], StringComparer.Ordinal);
        /// <summary>The project owns all values, including those currently equal to the shipped defaults.</summary>
        internal Dictionary<string, double> ToValues() => Specs.ToDictionary(s => s.Id, s => values[(int)s.Key], StringComparer.Ordinal);

        /// <summary>Defaults with the given values; unknown names, non-finite or out-of-range values are rejected.</summary>
        internal static GameTuning FromOverrides(IReadOnlyDictionary<string, double> overrides)
        {
            if (overrides == null || overrides.Count == 0) return Default;
            var next = (double[])Default.values.Clone();
            foreach (var (id, value) in overrides)
            {
                var spec = Spec(id) ?? throw new ArgumentException($"Ismeretlen hangolási paraméter: {id}.");
                if (!double.IsFinite(value) || value < spec.Min || value > spec.Max)
                    throw new ArgumentException($"{spec.Name} ({id}) a {spec.Min:G6}–{spec.Max:G6} tartományon kívül esik: {value:G6}.");
                if ((spec.Unit is "db" or "0/1" || spec.Key is Tune.TruckTrailerLayout or Tune.ProcessorSteeringModel) && value != Math.Round(value))
                    throw new ArgumentException($"{spec.Name} ({id}) csak egész szám lehet.");
                next[(int)spec.Key] = value;
            }
            return new GameTuning(next);
        }

        internal string ToJson() => System.Text.Json.JsonSerializer.Serialize(new SortedDictionary<string, double>(ToOverrides(), StringComparer.Ordinal));
        internal static GameTuning FromJson(string json) =>
            FromOverrides(System.Text.Json.JsonSerializer.Deserialize<Dictionary<string, double>>(json ?? "{}")
                ?? throw new ArgumentException("Üres hangolási dokumentum."));
    }
}
