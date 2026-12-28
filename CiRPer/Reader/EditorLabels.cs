namespace CrpInspector;

internal sealed partial class Package
{
    // CS1 1.21.2-f5. Only built-in components follow the game's inheritance chain.
    private static string ParentAI(string type) => type switch
    {
        "CargoPlaneAI" or "PassengerPlaneAI" => "AircraftAI",
        "AirportAuxBuildingAI" or "AirportEntranceAI" => "AirportBuildingAI",
        "BirdAI" or "LivestockAI" or "PetAI" or "RescueAnimalAI" or "WildlifeAI" => "AnimalAI",
        "RaceBicycleAI" => "BicycleAI",
        "PassengerBlimpAI" => "BlimpAI",
        "CableCarPylonAI" or "CommonBuildingAI" or "DecorationBuildingAI" or "IntersectionAI" or
            "MonorailPylonAI" or "OutsideConnectionAI" or "PowerPoleAI" or "RaceStartGantryAI" or
            "WaterJunctionAI" or "WildlifeSpawnPointAI" => "BuildingAI",
        "CableCarAI" => "CableCarBaseAI",
        "UniqueFacultyAI" => "CampusBuildingAI",
        "AmbulanceAI" or "BankVanAI" or "BusAI" or "CargoTruckAI" or "DisasterResponseVehicleAI" or
            "FireTruckAI" or "GarbageTruckAI" or "HearseAI" or "MaintenanceTruckAI" or
            "ParkMaintenanceVehicleAI" or "PassengerCarAI" or "PoliceCarAI" or "PostVanAI" or "RaceCarAI" or
            "SnowTruckAI" or "TaxiAI" or "TrolleybusAI" or "WaterTruckAI" => "CarAI",
        "TrolleybusTrailerAI" => "CarTrailerAI",
        "AirportCargoGateAI" or "CargoHarborAI" or "WarehouseStationAI" => "CargoStationAI",
        "AnimalAI" or "HumanAI" => "CitizenAI",
        "GameStoreAI" => "CommercialBuildingAI",
        "DummyBuildingAI" or "PlayerBuildingAI" or "PrivateBuildingAI" => "CommonBuildingAI",
        "ConcourseAI" => "ConcourseBaseAI",
        "CableCarStationAI" or "TransportStationAI" => "DepotAI",
        "EarthquakeAI" or "FloodBaseAI" or "ForestFireAI" or "MeteorStrikeAI" or "SinkholeAI" or
            "StructureCollapseAI" or "StructureFireAI" or "WeatherDisasterAI" => "DisasterAI",
        "ExtractingDummyAI" => "DummyBuildingAI",
        "AcademicYearAI" or "ConcertAI" or "HotelAdvertisementAI" or "RaceEventAI" or "RocketLaunchAI" or
            "SportMatchAI" => "EventAI",
        "FishingBoatAI" or "PassengerFerryAI" => "FerryAI",
        "GenericFloodAI" or "TsunamiAI" => "FloodBaseAI",
        "AmbulanceCopterAI" or "DisasterResponseCopterAI" or "FireCopterAI" or "PoliceCopterAI" => "HelicopterAI",
        "MedicalCenterAI" => "HospitalAI",
        "PrisonerAI" or "RaceCitizenAI" or "RaceObserverAI" or "ResidentAI" or "ServicePersonAI" or
            "TouristAI" => "HumanAI",
        "LivestockExtractorAI" => "IndustrialExtractorAI",
        "AuxiliaryBuildingAI" or "ExtractingFacilityAI" or "ProcessingFacilityAI" => "IndustryBuildingAI",
        "AirplaneInvestmentAI" or "DeathCareSectorAI" or "FuelCompanyAI" or "HealthCareSectorAI" or
            "IndustrySectorAI" or "RandomRiskInvestmentAI" or "ShipInvestmentAI" or "TrafficJellyAI" or
            "VeryLegitCompanyAI" => "InvestmentAI",
        "UltimateRecyclingPlantAI" => "LandfillSiteAI",
        "MetroTrackAI" or "MetroTrackBridgeAI" or "MetroTrackTunnelAI" => "MetroTrackBaseAI",
        "AirlineHeadquartersAI" or "AnimalMonumentAI" or "ChirpwickCastleAI" or "CountdownAI" or
            "FestivalAreaAI" or "InternationalTradeBuildingAI" or "MuseumAI" or "PrivateAirportAI" or
            "StockExchangeAI" or "VarsitySportsArenaAI" => "MonumentAI",
        "DecorationWallAI" or "PlayerNetAI" or "SupportCableAI" or "TransportLineAI" => "NetAI",
        "EdenProjectAI" => "ParkAI",
        "IceCreamStandAI" => "ParkBuildingAI",
        "MetroTrainAI" => "PassengerTrainAI",
        "AirportBuildingAI" or "BankOfficeAI" or "CargoStationAI" or "CemeteryAI" or "ChildcareAI" or
            "DepotAI" or "DisasterResponseBuildingAI" or "DoomsdayVaultAI" or "EarthquakeSensorAI" or
            "EldercareAI" or "FireStationAI" or "FirewatchTowerAI" or "FishFarmAI" or "FishingHarborAI" or
            "HadronColliderAI" or "HeatingPlantAI" or "HelicopterDepotAI" or "HospitalAI" or "HotelAI" or
            "IndustryBuildingAI" or "LandfillSiteAI" or "LibraryAI" or "MainCampusBuildingAI" or
            "MainIndustryBuildingAI" or "MaintenanceDepotAI" or "MarketAI" or "MonumentAI" or "ParkAI" or
            "ParkBuildingAI" or "ParkGateAI" or "PoliceStationAI" or "PostOfficeAI" or "PowerPlantAI" or
            "RaceBuildingAI" or "RaceObserverPostAI" or "RadioMastAI" or "SaunaAI" or "SchoolAI" or
            "ServicePointAI" or "ShelterAI" or "SnowDumpAI" or "SpaceElevatorAI" or "SpaceRadarAI" or
            "TaxiStandAI" or "TollBoothAI" or "TourBuildingAI" or "TsunamiBuoyAI" or "WarehouseAI" or
            "WaterCleanerAI" or "WaterFacilityAI" or "WeatherRadarAI" => "PlayerBuildingAI",
        "CableCarPathAI" or "CanalAI" or "CargoPathAI" or "ConcourseBaseAI" or "FlightPathAI" or
            "FloodWallAI" or "MetroTrackBaseAI" or "PedestrianBridgeAI" or "PedestrianPathAI" or
            "PedestrianTunnelAI" or "PedestrianWayAI" or "PowerLineAI" or "QuayAI" or "RoadBaseAI" or
            "RunwayAI" or "ShipDockAI" or "ShipPathAI" or "TaxiwayAI" or "TrainTrackBaseAI" or
            "TransportPathAI" or "WaterPipeAI" => "PlayerNetAI",
        "DamPowerHouseAI" or "FusionPowerPlantAI" or "SolarPowerPlantAI" or "WindTurbineAI" => "PowerPlantAI",
        "CommercialBuildingAI" or "IndustrialBuildingAI" or "IndustrialExtractorAI" or
            "OfficeBuildingAI" or "ResidentialBuildingAI" => "PrivateBuildingAI",
        "UniqueFactoryAI" => "ProcessingFacilityAI",
        "PitStopAI" or "RaceEndBuildingAI" or "RaceStandAI" or "RaceStartBuildingAI" => "RaceBuildingAI",
        "ParadePerformerAI" => "RaceCitizenAI",
        "BicycleRaceAI" or "FootRaceAI" or "MotorRaceAI" or "ParadeAI" => "RaceEventAI",
        "RaceMarshalAI" => "RaceObserverAI",
        "PitLaneAI" => "RaceRoadAI",
        "ChirpCoinAI" or "HealthCareSectorRandomAI" => "RandomRiskInvestmentAI",
        "JoggerAI" => "ResidentAI",
        "AlleyAI" or "PedestrianZoneRoadAI" or "RaceRoadAI" => "RoadAI",
        "DamAI" or "RoadAI" or "RoadBridgeAI" or "RoadTunnelAI" => "RoadBaseAI",
        "PedestrianZoneBridgeAI" or "RaceRoadBridgeAI" => "RoadBridgeAI",
        "RaceRoadTunnelAI" => "RoadTunnelAI",
        "AirportAreaRunwayAI" => "RunwayAI",
        "CampusBuildingAI" => "SchoolAI",
        "FiremanAI" or "HearseDriverAI" or "MascotAI" or "ParamedicAI" or "ParkWorkerAI" or
            "PoliceOfficerAI" or "RescueWorkerAI" or "TogaPartygoerAI" or "VarsityMascotAI" => "ServicePersonAI",
        "CargoShipAI" or "PassengerShipAI" => "ShipAI",
        "FishingPathAI" => "ShipPathAI",
        "VarsitySportsMatchAI" => "SportMatchAI",
        "AirportAreaTaxiwayAI" => "TaxiwayAI",
        "ChirperTourAI" => "TourBuildingAI",
        "CargoTrainAI" or "PassengerTrainAI" => "TrainAI",
        "MonorailTrackAI" or "TrainTrackAI" or "TrainTrackBridgeAI" or "TrainTrackTunnelAI" => "TrainTrackBaseAI",
        "TramAI" => "TramBaseAI",
        "TourLineAI" => "TransportLineAI",
        "AirportGateAI" or "HarborAI" => "TransportStationAI",
        "AircraftAI" or "BalloonAI" or "BicycleAI" or "BlimpAI" or "CableCarBaseAI" or "CarAI" or
            "CarTrailerAI" or "FerryAI" or "HelicopterAI" or "HelicopterDanglingAI" or "MeteorAI" or
            "ParadeFloatAI" or "PassengerHelicopterAI" or "PrivatePlaneAI" or "RocketAI" or "ShipAI" or
            "TrainAI" or "TramBaseAI" or "VortexAI" => "VehicleAI",
        "ThunderStormAI" or "TornadoAI" => "WeatherDisasterAI",
        _ => null
    };

    // CustomizablePropertyAttribute on top-level fields understood by Native.
    private static (string Label, string Group, int Order) Setting(string owner, string key, string wire)
        => (key, wire) switch
    {
        ("m_UnlockMilestone", "CombinedMilestone") when owner is "NetInfo" => ("Unlock Milestone", "Properties", 0),
        ("m_UnlockMilestone", "ManualMilestone" or "MilestoneInfo") when owner is "NetInfo" => ("Unlock Milestone", "Properties", 0),
        ("m_colors", "CitizenColors") when owner is "JoggerAI" or "RaceCitizenAI" or "ParadeGroupInfo" =>
            ("Colors", "", owner == "ParadeGroupInfo" ? 10 : owner == "RaceCitizenAI" ? 3 : 0),
        ("m_colorSets", "CitizenColors+ColorSet[]") when owner == "CitizenColors" => ("Color Sets", "", 1),
        ("m_vehicle", "ParadeGroupInfo+Vehicle") when owner == "ParadeGroupInfo" => ("Vehicle", "", 11),
        ("m_variations", "CitizenInfo[]") when owner == "ParadePerformerAI" => ("Variations", "", 11),
        ("m_leftAngleLimit", "System.Single") when owner == "ViewpointMarkerConfig" => ("Left Angle Limit", "Viewpoint Marker", 1),
        ("m_rightAngleLimit", "System.Single") when owner == "ViewpointMarkerConfig" => ("Right Angle Limit", "Viewpoint Marker", 2),
        ("m_upAngleLimit", "System.Single") when owner == "ViewpointMarkerConfig" => ("Up Angle Limit", "Viewpoint Marker", 3),
        ("m_downAngleLimit", "System.Single") when owner == "ViewpointMarkerConfig" => ("Down Angle Limit", "Viewpoint Marker", 4),
        ("m_defaultZoom", "System.Single") when owner == "ViewpointMarkerConfig" => ("Default Zoom", "Viewpoint Marker", 5),
        ("m_accumulateSnow", "System.Boolean") when owner is "NetAI fields" or "RoadBaseAI" =>
            ("Accumulate Snow", "Properties", 2),
        ("m_agePhase", "Citizen+AgePhase") when owner is "CitizenInfo" => ("Age phase", "", -1),
        ("m_allowTraffic", "System.Boolean") when owner is "NetAI fields" or "RaceRoadAI" or "RaceRoadBridgeAI" or "RaceRoadTunnelAI" =>
            ("Allow Traffic", "Properties", 0),
        ("m_allowedPolicies", "DistrictPolicies+Policies[]") when owner is "BuildingAI fields" or "RaceStartBuildingAI" =>
            ("Allowed Policies", "Race Start Building", 3),
        ("m_alwaysActive", "System.Boolean") when owner is "PropInfo" => ("Always active", "Effects", 0),
        ("m_ambulanceCount", "System.Int32") when owner is "BuildingAI fields" or "HospitalAI" => ("Ambulance Count", "", 0),
        ("m_animalCount", "System.Int32") when owner is "AnimalMonumentAI" or "BuildingAI fields" or "LandfillSiteAI" or "WarehouseAI" =>
            ("Animal Count", "", 0),
        ("m_attractivenessAccumulation", "System.Int32") when owner is "AirportBuildingAI" or "BuildingAI fields" or "MarketAI" or "MonumentAI" or
            "RaceBuildingAI" => ("Attractiveness Accumulation", "", 0),
        ("m_attractivenessRadius", "System.Single") when owner is "AirportBuildingAI" or "BuildingAI fields" or "RaceBuildingAI" =>
            ("Attractiveness Radius", "", 0),
        ("m_autoRemove", "System.Boolean") when owner is "NetInfo" => ("Auto Remove", "Properties", 28),
        ("m_availableIn", "ItemClass+Availability") when owner is "BuildingInfo" => ("Availability", "Building general", 0),
        ("m_availableIn", "ItemClass+Availability") when owner is "PropInfo" => ("Availability", "Prop general", 0),
        ("m_availableIn", "ItemClass+Availability") when owner is "TreeInfo" => ("Availability", "Tree general", 0),
        ("m_barrierProp", "PropInfo") when owner is "EventAI fields" or "RaceEventAI" => ("Barrier Prop", "", 1),
        ("m_billboardTexture", "UnityEngine.Texture2D") when owner is "EventAI fields" or "RaceEventAI" =>
            ("Billboard Texture", "", 1),
        ("m_billboardTexture", "UnityEngine.Texture2D") when owner is "RaceTeamInfo" => ("Billboard Texture", "", 4),
        ("m_blockWater", "System.Boolean") when owner is "NetInfo" => ("Block Water", "Properties", 27),
        ("m_boatCount", "System.Int32") when owner is "BuildingAI fields" or "FishingHarborAI" => ("Boat Count", "", 0),
        ("m_boatSpawnInterval", "System.UInt32") when owner is "BuildingAI fields" or "FishingHarborAI" =>
            ("Boat Spawn Interval", "", 0),
        ("m_bollardStep", "System.Single") when owner is "NetAI fields" or "PedestrianZoneBridgeAI" or "PedestrianZoneRoadAI" =>
            ("Bollard Step", "Properties", 4),
        ("m_bridgePillarInfo", "BuildingInfo") when owner is "MonorailTrackAI" => ("Default pillar", "Properties", 100),
        ("m_bridgePillarInfo", "BuildingInfo") when owner is "MetroTrackBridgeAI" or "PedestrianBridgeAI" or "RoadBridgeAI" or "TrainTrackBridgeAI" =>
            ("Pillar", "Properties", 100),
        ("m_bridgePillarInfo2", "BuildingInfo") when owner is "MonorailTrackAI" or "NetAI fields" =>
            ("Corner pillar", "Properties", 101),
        ("m_bridgePillarInfo3", "BuildingInfo") when owner is "MonorailTrackAI" or "NetAI fields" =>
            ("Intersection pillar", "Properties", 102),
        ("m_bridgePillarOffset", "System.Single") when owner is "MetroTrackBridgeAI" or "MonorailTrackAI" or "NetAI fields" or "PedestrianBridgeAI" or
            "RoadBridgeAI" or "TrainTrackBridgeAI" => ("Bridge Pillar Offset", "Properties", 1),
        ("m_buildHeight", "System.Single") when owner is "NetInfo" => ("Build Height", "Properties", 10),
        ("m_buildingFlags", "Building+Flags2") when owner is "EventAI fields" or "RaceEventAI" => ("Building Flags", "", 1),
        ("m_burialRate", "System.Int32") when owner is "BuildingAI fields" or "CemeteryAI" => ("Burial Rate", "", 0),
        ("m_businessAttractiveness", "System.Int32") when owner is "BuildingAI fields" or "HotelAI" =>
            ("Business Attractiveness", "Hotel", 8),
        ("m_canCollide", "System.Boolean") when owner is "NetInfo" => ("Can Collide", "Properties", 26),
        ("m_canCrossLanes", "System.Boolean") when owner is "NetInfo" => ("Can Cross Lanes", "Properties", 25),
        ("m_canModify", "System.Boolean") when owner is "MetroTrackTunnelAI" or "PedestrianTunnelAI" or "RoadTunnelAI" or "TrainTrackTunnelAI" =>
            ("Can Modify", "Properties", 0),
        ("m_canModify", "System.Boolean") when owner is "MetroTrackBridgeAI" or "MonorailTrackAI" or "NetAI fields" or "RoadBridgeAI" or
            "TrainTrackBridgeAI" => ("Can Modify", "Properties", 4),
        ("m_capacity", "System.Int32") when owner is "BuildingAI fields" or "ShelterAI" => ("Shelter Capacity", "", 0),
        ("m_cargoCapacity", "System.Int32") when owner is "CargoTrainAI" or "CargoTruckAI" => ("Cargo Capacity", "", 0),
        ("m_cargoCapacity", "System.Int32") when owner is "CargoPlaneAI" or "CargoShipAI" or "GarbageTruckAI" or "SnowTruckAI" or "WaterTruckAI" =>
            ("Cargo capacity", "", 0),
        ("m_cargoTrafficLimit", "System.UInt32") when owner is "BuildingAI fields" or "ServicePointAI" =>
            ("Cargo trucks limit", "Service Point", 0),
        ("m_cashCapacity", "System.Int32") when owner is "BankVanAI" or "VehicleAI fields" => ("Cash capacity", "", 0),
        ("m_cashCollectingAccumulation", "System.Int32") when owner is "BankOfficeAI" or "BuildingAI fields" =>
            ("Cash Collecting Accumulation", "", 0),
        ("m_cashCollectingRadius", "System.Single") when owner is "BankOfficeAI" or "BuildingAI fields" =>
            ("Cash Collecting Radius", "", 0),
        ("m_centerAreaWidth", "System.Single") when owner is "NetAI fields" or "RoadBaseAI" =>
            ("Center Area Width", "Properties", 5),
        ("m_circular", "System.Boolean") when owner is "BuildingInfo" => ("Circular", "Building general", 0),
        ("m_citizenAngle", "System.Single") when owner is "BuildingAI fields" or "RaceObserverPostAI" =>
            ("Observer Angle", "Race Observer Post", 2),
        ("m_citizenPosition", "UnityEngine.Vector3") when owner is "BuildingAI fields" or "RaceObserverPostAI" =>
            ("Observer Position", "Race Observer Post", 1),
        ("m_citizenPrefab", "CitizenInfo") when owner is "BuildingAI fields" or "RaceObserverPostAI" =>
            ("Observer Prefab", "Race Observer Post", 0),
        ("m_class", "ItemClass") when owner is "TreeInfo" => ("Class", "Tree general", 0),
        ("m_cleaningRate", "System.Int32") when owner is "BuildingAI fields" or "WaterCleanerAI" =>
            ("Cleaning Rate", "Water", 0),
        ("m_clipSegmentEnds", "System.Boolean") when owner is "NetInfo" => ("Clip Segment Ends", "Properties", 20),
        ("m_clipTerrain", "System.Boolean") when owner is "NetInfo" => ("Clip Terrain", "Properties", 17),
        ("m_collectRadius", "System.Single") when owner is "BuildingAI fields" or "LandfillSiteAI" or "SnowDumpAI" =>
            ("Collect Radius", "", 0),
        ("m_collectingVanCount", "System.Int32") when owner is "BankOfficeAI" or "BuildingAI fields" =>
            ("Collecting Van Count", "", 0),
        ("m_connectGroup", "NetInfo+ConnectGroup") when owner is "NetInfo" => ("Connect Group", "Properties", 29),
        ("m_constructionCost", "System.Int32") when owner is "BuildingAI fields" or "PlayerBuildingAI" =>
            ("Construction Cost", "Gameplay common", 0),
        ("m_constructionCost", "System.Int32") when owner is "DecorationWallAI" or "NetAI fields" or "PlayerNetAI" =>
            ("Construction Cost", "Properties", 0),
        ("m_constructionTime", "System.Int32") when owner is "BuildingAI fields" or "PrivateBuildingAI" =>
            ("Construction Time", "", 0),
        ("m_corpseCapacity", "System.Int32") when owner is "HearseAI" or "VehicleAI fields" => ("Capacity", "", 0),
        ("m_corpseCapacity", "System.Int32") when owner is "BuildingAI fields" or "CemeteryAI" => ("Corpse Capacity", "", 0),
        ("m_createGravel", "System.Boolean") when owner is "NetInfo" => ("Create Gravel", "Properties", 13),
        ("m_createPavement", "System.Boolean") when owner is "NetInfo" => ("Create Pavement", "Properties", 12),
        ("m_createRuining", "System.Boolean") when owner is "NetInfo" => ("Create Ruining", "Properties", 14),
        ("m_createRuining", "System.Boolean") when owner is "PropInfo" => ("Create ruining", "Prop general", 0),
        ("m_createRuining", "System.Boolean") when owner is "TreeInfo" => ("Create ruining", "Variation", 0),
        ("m_crimeCapacity", "System.Int32") when owner is "PoliceCarAI" or "PoliceCopterAI" or "VehicleAI fields" =>
            ("Crime capacity", "", 0),
        ("m_criminalCapacity", "System.Int32") when owner is "PoliceCarAI" or "VehicleAI fields" => ("Criminal capacity", "", 0),
        ("m_curingRate", "System.Int32") when owner is "BuildingAI fields" or "HospitalAI" => ("Curing Rate", "", 0),
        ("m_deathCareAccumulation", "System.Int32") when owner is "BuildingAI fields" or "CemeteryAI" =>
            ("Deathcare Accumulation", "", 0),
        ("m_deathCareRadius", "System.Single") when owner is "BuildingAI fields" or "CemeteryAI" => ("Deathcare Radius", "", 0),
        ("m_decalTextureA", "UnityEngine.Texture2D") when owner is "RaceTeamInfo" => ("Decal Texture A", "Race Team", 2),
        ("m_decalTextureD", "UnityEngine.Texture2D") when owner is "RaceTeamInfo" => ("Decal Texture D", "Race Team", 3),
        ("m_deliveryCategories", "DistrictPark+DeliveryCategories") when owner is "BuildingAI fields" or "ServicePointAI" =>
            ("Delivery category", "Service Point", 0),
        ("m_detectionRange", "System.Single") when owner is "BuildingAI fields" or "EarthquakeSensorAI" =>
            ("Detection Range", "", 0),
        ("m_disasterCoverageAccumulation", "System.Int32") when owner is "BuildingAI fields" or "ShelterAI" =>
            ("Disaster Coverage Accumulation", "", 0),
        ("m_doubleLength", "System.Boolean") when owner is "MetroTrackBridgeAI" or "MonorailTrackAI" or "NetAI fields" or "RoadBridgeAI" or
            "TrainTrackBridgeAI" => ("Double Length", "Properties", 3),
        ("m_driverNames", "System.String[]") when owner is "RaceTeamInfo" => ("Driver Names", "Race Team", 13),
        ("m_educationAccumulation", "System.Int32") when owner is "BuildingAI fields" or "SchoolAI" =>
            ("Education Accumulation", "", 0),
        ("m_educationRadius", "System.Single") when owner is "BuildingAI fields" or "HadronColliderAI" or "SchoolAI" =>
            ("Education Radius", "", 0),
        ("m_efficiency", "System.Int32") when owner is "DisasterResponseCopterAI" or "DisasterResponseVehicleAI" or "VehicleAI fields" =>
            ("Efficiency", "", 0),
        ("m_electricityConsumption", "System.Int32") when owner is "BuildingAI fields" or "PlayerBuildingAI" =>
            ("Electricity Consumption", "Electricity", 0),
        ("m_electricityProduction", "System.Int32") when owner is "BuildingAI fields" or "LandfillSiteAI" =>
            ("Electricity Production", "", 0),
        ("m_electricityProduction", "System.Int32") when owner is "PowerPlantAI" => ("Electricity Production", "Electricity", 0),
        ("m_electricityStockpileAmount", "System.Int32") when owner is "BuildingAI fields" or "ShelterAI" =>
            ("Electricity Stockpile Size", "Electricity", 0),
        ("m_electricityStockpileRate", "System.Int32") when owner is "BuildingAI fields" or "ShelterAI" =>
            ("Electricity Stockpile Rate", "Electricity", 0),
        ("m_elevationCost", "System.Int32") when owner is "MetroTrackBridgeAI" or "MonorailTrackAI" or "PedestrianBridgeAI" or "RoadBridgeAI" or
            "TrainTrackBridgeAI" => ("Elevation Cost", "Properties", 0),
        ("m_elevationCost", "System.Int32") when owner is "DamAI" or "NetAI fields" => ("Elevation Cost", "Properties", 2),
        ("m_enableBendingNodes", "System.Boolean") when owner is "NetInfo" => ("Enable Bending Nodes", "Properties", 24),
        ("m_enableBendingSegments", "System.Boolean") when owner is "NetInfo" => ("Enable Bending Segments", "Properties", 23),
        ("m_enableZoning", "System.Boolean") when owner is "NetAI fields" or "RoadAI" => ("Enable Zoning", "Properties", 0),
        ("m_enterAndExitBollard", "PropInfo") when owner is "NetAI fields" or "PedestrianZoneBridgeAI" or "PedestrianZoneRoadAI" =>
            ("Enter&Exit Bollard", "Properties", 3),
        ("m_enterBollard", "PropInfo") when owner is "NetAI fields" or "PedestrianZoneBridgeAI" or "PedestrianZoneRoadAI" =>
            ("Enter Bollard", "Properties", 1),
        ("m_entertainmentAccumulation", "System.Int32") when owner is "BuildingAI fields" or "LibraryAI" or "MarketAI" or "MonumentAI" or "ParkAI" or
            "ParkBuildingAI" or "ParkGateAI" or "RaceBuildingAI" or "TourBuildingAI" => ("Entertainment Accumulation", "", 0),
        ("m_entertainmentRadius", "System.Single") when owner is "BuildingAI fields" or "LibraryAI" or "MarketAI" or "MonumentAI" or "ParkAI" or
            "ParkBuildingAI" or "ParkGateAI" or "RaceBuildingAI" or "TourBuildingAI" => ("Entertainment Radius", "", 0),
        ("m_evacuationBusCount", "System.Int32") when owner is "BuildingAI fields" or "ShelterAI" =>
            ("Evacuation Bus Count", "", 0),
        ("m_evacuationRange", "System.Single") when owner is "BuildingAI fields" or "ShelterAI" => ("Evacuation Range", "", 0),
        ("m_eventRouteFlagsProhibited", "EventRouteData+Flags") when owner is "BuildingAI fields" or "RaceObserverPostAI" =>
            ("Event Route Flags Prohibited", "Race Observer Post", 4),
        ("m_eventRouteFlagsRequired", "EventRouteData+Flags") when owner is "BuildingAI fields" or "RaceObserverPostAI" =>
            ("Event Route Flags Required", "Race Observer Post", 3),
        ("m_eventTags", "System.String[]") when owner is "EventAI fields" or "RaceEventAI" => ("Event Tags", "", 1),
        ("m_eventTagsForbidden", "System.String[]") when owner is "RaceBicycleAI" or "VehicleAI fields" =>
            ("Event Tags Forbidden", "", 0),
        ("m_eventTagsForbidden", "System.String[]") when owner is "CitizenAI fields" or "RaceCarAI" or "RaceCitizenAI" =>
            ("Event Tags Forbidden", "", 2),
        ("m_eventTagsForbidden", "System.String[]") when owner is "ParadeGroupInfo" => ("Event Tags Forbidden", "", 8),
        ("m_eventTagsForbidden", "System.String[]") when owner is "RaceTeamInfo" => ("Event Tags Forbidden", "Race Team", 10),
        ("m_eventTagsRequired", "System.String[]") when owner is "RaceBicycleAI" or "VehicleAI fields" =>
            ("Event Tags Required", "", 0),
        ("m_eventTagsRequired", "System.String[]") when owner is "CitizenAI fields" or "RaceCarAI" or "RaceCitizenAI" =>
            ("Event Tags Required", "", 1),
        ("m_eventTagsRequired", "System.String[]") when owner is "ParadeGroupInfo" => ("Event Tags Required", "", 7),
        ("m_eventTagsRequired", "System.String[]") when owner is "RaceTeamInfo" => ("Event Tags Required", "Race Team", 9),
        ("m_eventTiers", "RaceEventAI+RaceTier") when owner is "RaceBicycleAI" or "VehicleAI fields" => ("Event Tiers", "", 0),
        ("m_eventTiers", "RaceEventAI+RaceTier") when owner is "ParadeGroupInfo" => ("Event Tiers", "", 2),
        ("m_eventTiers", "RaceEventAI+RaceTier") when owner is "CitizenAI fields" or "RaceCitizenAI" => ("Event Tiers", "", 4),
        ("m_eventTiers", "RaceEventAI+RaceTier") when owner is "RaceCarAI" => ("Event Tiers", "", 5),
        ("m_eventTiers", "RaceEventAI+RaceTier") when owner is "RaceTeamInfo" => ("Tiers", "Race Team", 12),
        ("m_exitBollard", "PropInfo") when owner is "NetAI fields" or "PedestrianZoneBridgeAI" or "PedestrianZoneRoadAI" =>
            ("Exit Bollard", "Properties", 2),
        ("m_expandFrontYard", "System.Boolean") when owner is "BuildingInfo" => ("Expand front yard", "Building general", 0),
        ("m_extractRadius", "System.Single") when owner is "BuildingAI fields" or "ExtractingFacilityAI" =>
            ("Extraction Range", "", 0),
        ("m_extractRate", "System.Int32") when owner is "BuildingAI fields" or "ExtractingFacilityAI" =>
            ("Extraction Rate", "", 0),
        ("m_extractionPositions", "UnityEngine.Vector3[]") when owner is "BuildingAI fields" or "FishFarmAI" =>
            ("Position", "Extraction positions", 0),
        ("m_fenceOffsetLeft", "System.Single") when owner is "NetAI fields" or "RoadAI" => ("Left Fence Offset", "", 1),
        ("m_fenceOffsetRight", "System.Single") when owner is "NetAI fields" or "RoadAI" => ("Right Fence Offset", "", 2),
        ("m_fireDepartmentAccumulation", "System.Int32") when owner is "BuildingAI fields" or "FireStationAI" =>
            ("Fire Department Accumulation", "", 0),
        ("m_fireDepartmentRadius", "System.Single") when owner is "BuildingAI fields" or "FireStationAI" =>
            ("Fire Department Radius", "", 0),
        ("m_fireFightingCapacity", "System.Int32") when owner is "FireCopterAI" or "VehicleAI fields" =>
            ("Firefighting capacity", "", 0),
        ("m_fireFightingRate", "System.Int32") when owner is "FireCopterAI" or "FireTruckAI" or "VehicleAI fields" =>
            ("Firefighting rate", "", 0),
        ("m_fireHazard", "System.Int32") when owner is "BuildingAI fields" or "PlayerBuildingAI" =>
            ("Fire Hazard", "Gameplay common", 0),
        ("m_fireTolerance", "System.Int32") when owner is "BuildingAI fields" or "PlayerBuildingAI" =>
            ("Fire Tolerance", "Gameplay common", 0),
        ("m_fireTruckCount", "System.Int32") when owner is "BuildingAI fields" or "FireStationAI" => ("Fire Truck Count", "", 0),
        ("m_firewatchRadius", "System.Single") when owner is "BuildingAI fields" or "FirewatchTowerAI" =>
            ("Firewatch Radius", "", 0),
        ("m_flatJunctions", "System.Boolean") when owner is "NetInfo" => ("Flat Junctions", "Properties", 19),
        ("m_flattenFullArea", "System.Boolean") when owner is "BuildingInfo" => ("Flatten full area", "Building general", 0),
        ("m_flattenTerrain", "System.Boolean") when owner is "NetInfo" => ("Flatten Terrain", "Properties", 15),
        ("m_flattenTerrain", "System.Boolean") when owner is "BuildingInfo" => ("Flatten terrain", "Building general", 0),
        ("m_followTerrain", "System.Boolean") when owner is "NetInfo" => ("Follow Terrain", "Properties", 18),
        ("m_garbageAccumulation", "System.Int32") when owner is "BuildingAI fields" or "PlayerBuildingAI" =>
            ("Garbage Accumulation", "Gameplay common", 0),
        ("m_garbageCapacity", "System.Int32") when owner is "BuildingAI fields" or "LandfillSiteAI" =>
            ("Garbage Capacity", "", 0),
        ("m_garbageConsumption", "System.Int32") when owner is "BuildingAI fields" or "LandfillSiteAI" =>
            ("Garbage Consumption", "", 0),
        ("m_garbageTrafficLimit", "System.UInt32") when owner is "BuildingAI fields" or "ServicePointAI" =>
            ("Garbage trucks limit", "Service Point", 0),
        ("m_garbageTruckCount", "System.Int32") when owner is "BuildingAI fields" or "LandfillSiteAI" =>
            ("Garbage Truck Count", "", 0),
        ("m_gender", "Citizen+Gender") when owner is "CitizenInfo" => ("Gender", "", -2),
        ("m_goodsConsumptionRate", "System.Int32") when owner is "BuildingAI fields" or "ShelterAI" =>
            ("Goods Consumption Rate", "", 0),
        ("m_goodsStockpileAmount", "System.Int32") when owner is "BuildingAI fields" or "ShelterAI" =>
            ("Goods Stockpile Size", "", 0),
        ("m_graveCount", "System.Int32") when owner is "BuildingAI fields" or "CemeteryAI" => ("Grave Count", "", 0),
        ("m_groupSpacing", "System.Single") when owner is "EventAI fields" or "ParadeAI" => ("Group Spacing", "Parade", 1),
        ("m_halfWidth", "System.Single") when owner is "NetInfo" => ("Half Width", "Properties", 1),
        ("m_healthCareAccumulation", "System.Int32") when owner is "BuildingAI fields" or "ChildcareAI" or "EldercareAI" or "HospitalAI" or "MarketAI" or
            "SaunaAI" => ("Healthcare Accumulation", "", 0),
        ("m_healthCareRadius", "System.Single") when owner is "BuildingAI fields" or "ChildcareAI" or "EldercareAI" or "HospitalAI" or "MarketAI" or
            "SaunaAI" => ("Healthcare Radius", "", 0),
        ("m_hearseCount", "System.Int32") when owner is "BuildingAI fields" or "CemeteryAI" => ("Hearse Count", "", 0),
        ("m_heatingProduction", "System.Int32") when owner is "BuildingAI fields" or "HeatingPlantAI" =>
            ("Heat Production", "Heating", 0),
        ("m_helicopterCount", "System.Int32") when owner is "BuildingAI fields" or "DisasterResponseBuildingAI" or "HelicopterDepotAI" =>
            ("Helicopter Count", "", 0),
        ("m_highwayRules", "System.Boolean") when owner is "NetAI fields" or "RoadBaseAI" => ("Highway Rules", "Properties", 1),
        ("m_idleVariations", "System.Int32") when owner is "CitizenAI fields" or "ParadePerformerAI" =>
            ("Idle Variations", "", 12),
        ("m_ignoreAtIntersections", "System.Boolean") when owner is "NetAI fields" or "RaceRoadAI" =>
            ("Ignore at Intersections", "Properties", 1),
        ("m_innerGroup", "System.Boolean") when owner is "ParadeGroupInfo" => ("Inner Group", "", 4),
        ("m_inputRate1", "System.Int32") when owner is "BuildingAI fields" or "ProcessingFacilityAI" =>
            ("Input Resource Rate 1", "", 0),
        ("m_inputRate2", "System.Int32") when owner is "BuildingAI fields" or "ProcessingFacilityAI" =>
            ("Input Resource Rate 2", "", 0),
        ("m_inputRate3", "System.Int32") when owner is "BuildingAI fields" or "ProcessingFacilityAI" =>
            ("Input Resource Rate 3", "", 0),
        ("m_inputRate4", "System.Int32") when owner is "BuildingAI fields" or "ProcessingFacilityAI" =>
            ("Input Resource Rate 4", "", 0),
        ("m_jailCapacity", "System.Int32") when owner is "BuildingAI fields" or "PoliceStationAI" => ("Jail Capacity", "", 0),
        ("m_lanes", "NetInfo+Lane[]") when owner is "NetInfo" => ("Lanes", "", 32),
        ("m_leadingGroup", "System.Boolean") when owner is "ParadeGroupInfo" => ("Leading Group", "", 3),
        ("m_length", "System.Single") when owner is "ParadeGroupInfo" => ("Length", "", 1),
        ("m_libraryAccumulation", "System.Int32") when owner is "BuildingAI fields" or "LibraryAI" =>
            ("Library Accumulation", "", 0),
        ("m_libraryRadius", "System.Single") when owner is "BuildingAI fields" or "LibraryAI" => ("Library Radius", "", 0),
        ("m_lightPositions", "UnityEngine.Vector3[]") when owner is "VehicleInfo" => ("Position", "Lights", 0),
        ("m_loopEventRoute", "System.Boolean") when owner is "BuildingAI fields" or "RaceStartBuildingAI" =>
            ("Loop Event Route", "Race Start Building", 0),
        ("m_lowerTerrain", "System.Boolean") when owner is "NetInfo" => ("Lower Terrain", "Properties", 16),
        ("m_mailCapacity", "System.Int32") when owner is "BuildingAI fields" or "PostOfficeAI" => ("Mail Capacity", "", 0),
        ("m_mailCapacity", "System.Int32") when owner is "PostVanAI" or "VehicleAI fields" => ("Mail capacity", "", 0),
        ("m_mainBuilding", "System.Boolean") when owner is "BuildingAI fields" or "ServicePointAI" =>
            ("Main Building", "Service Point", 0),
        ("m_mainGate", "System.Boolean") when owner is "BuildingAI fields" or "ParkGateAI" => ("Main Gate", "", 0),
        ("m_maintenanceCapacity", "System.Int32") when owner is "MaintenanceTruckAI" or "ParkMaintenanceVehicleAI" or "VehicleAI fields" =>
            ("Maintenance capacity", "", 0),
        ("m_maintenanceCost", "System.Int32") when owner is "BuildingAI fields" or "PlayerBuildingAI" =>
            ("Maintenance Cost", "Gameplay common", 0),
        ("m_maintenanceCost", "System.Int32") when owner is "NetAI fields" or "PlayerNetAI" =>
            ("Maintenance Cost", "Properties", 1),
        ("m_maintenanceRadius", "System.Single") when owner is "BuildingAI fields" or "MaintenanceDepotAI" =>
            ("Maintenance Radius", "", 0),
        ("m_maintenanceTruckCount", "System.Int32") when owner is "BuildingAI fields" or "MaintenanceDepotAI" =>
            ("Maintenance Truck Count", "", 0),
        ("m_materialProduction", "System.Int32") when owner is "BuildingAI fields" or "LandfillSiteAI" =>
            ("Material Production", "", 0),
        ("m_maxBrightness", "System.Single") when owner is "TreeInfo" => ("Max brightness", "Variation", 0),
        ("m_maxBuildAngle", "System.Single") when owner is "NetInfo" => ("Max Build Angle", "Properties", 7),
        ("m_maxHeight", "System.Single") when owner is "NetInfo" => ("Max Height", "Properties", 5),
        ("m_maxNewGuestsPerDay", "System.Int32") when owner is "BuildingAI fields" or "HotelAI" =>
            ("Max new guests per day", "Hotel", 4),
        ("m_maxRoadScale", "System.Single") when owner is "TreeInfo" => ("Max road scale", "Variation", 0),
        ("m_maxRoomCost", "System.Int32") when owner is "BuildingAI fields" or "HotelAI" => ("max room cost", "Hotel", 3),
        ("m_maxScale", "System.Single") when owner is "PropInfo" => ("Max scale", "Prop general", 0),
        ("m_maxScale", "System.Single") when owner is "TreeInfo" => ("Max scale", "Variation", 0),
        ("m_maxSlope", "System.Single") when owner is "NetInfo" => ("Max Slope", "Properties", 6),
        ("m_maxSpeed", "System.Single") when owner is "VehicleInfo" => ("Max speed", "", 0),
        ("m_maxTurnAngle", "System.Single") when owner is "NetInfo" => ("Max Turn Angle", "Properties", 8),
        ("m_maxWaterDistance", "System.Single") when owner is "BuildingAI fields" or "WaterCleanerAI" or "WaterFacilityAI" =>
            ("Max Water Distance", "Water", 0),
        ("m_maximumVisitors", "System.Int32") when owner is "BuildingAI fields" or "RaceStartBuildingAI" =>
            ("Maximum Visitors", "Race Start Building", 1),
        ("m_middlePillarInfo", "BuildingInfo") when owner is "MetroTrackBridgeAI" or "MonorailTrackAI" or "NetAI fields" or "RoadBridgeAI" or
            "TrainTrackBridgeAI" => ("Middle pillar", "Properties", 103),
        ("m_middlePillarOffset", "System.Single") when owner is "MetroTrackBridgeAI" or "MonorailTrackAI" or "NetAI fields" or "RoadBridgeAI" or
            "TrainTrackBridgeAI" => ("Middle Pillar Offset", "Properties", 2),
        ("m_minBrightness", "System.Single") when owner is "TreeInfo" => ("Min brightness", "Variation", 0),
        ("m_minCornerOffset", "System.Single") when owner is "NetInfo" => ("Min Corner Offset", "Properties", 9),
        ("m_minHeight", "System.Single") when owner is "NetInfo" => ("Min Height", "Properties", 4),
        ("m_minRoadScale", "System.Single") when owner is "TreeInfo" => ("Min road scale", "Variation", 0),
        ("m_minRoomCost", "System.Int32") when owner is "BuildingAI fields" or "HotelAI" => ("Min room cost", "Hotel", 2),
        ("m_minScale", "System.Single") when owner is "PropInfo" => ("Min scale", "Prop general", 0),
        ("m_minScale", "System.Single") when owner is "TreeInfo" => ("Min scale", "Variation", 0),
        ("m_monumentLevel", "System.Int32") when owner is "BuildingAI fields" or "MonumentAI" => ("Monument Level", "", 0),
        ("m_natureAttractiveness", "System.Int32") when owner is "BuildingAI fields" or "HotelAI" =>
            ("Nature Attractiveness", "Hotel", 9),
        ("m_nodeBuilding", "BuildingInfo") when owner is "DamAI" or "NetAI fields" => ("Node Building", "Properties", 102),
        ("m_nodeFlags", "NetNode+Flags2") when owner is "EventAI fields" or "RaceEventAI" => ("Node Flags", "", 1),
        ("m_nodes", "NetInfo+Node[]") when owner is "NetInfo" => ("Nodes", "", 34),
        ("m_noiseAccumulation", "System.Int32") when owner is "DepotAI" or "DisasterResponseBuildingAI" or "HadronColliderAI" or "HelicopterDepotAI" or
            "MonumentAI" or "PoliceStationAI" or "SpaceElevatorAI" or "TaxiStandAI" => ("Noise Accumulation", "", 0),
        ("m_noiseAccumulation", "System.Int32") when owner is "AirportBuildingAI" or "BankOfficeAI" or "BuildingAI fields" or "FishFarmAI" or
            "FishingHarborAI" or "HeatingPlantAI" or "HotelAI" or "IndustryBuildingAI" or
            "LandfillSiteAI" or "MainCampusBuildingAI" or "MainIndustryBuildingAI" or "MarketAI" or
            "PostOfficeAI" or "PowerPlantAI" or "RaceBuildingAI" or "SaunaAI" or "ServicePointAI" or
            "SnowDumpAI" or "TollBoothAI" or "WarehouseAI" or "WaterCleanerAI" or "WaterFacilityAI" =>
            ("Noise Accumulation", "Pollution", 0),
        ("m_noiseAccumulation", "System.Int32") when owner is "MetroTrackBaseAI" or "NetAI fields" or "TrainTrackBaseAI" =>
            ("Noise Accumulation", "Properties", 0),
        ("m_noiseAccumulation", "System.Int32") when owner is "RoadBaseAI" => ("Noise Accumulation", "Properties", 3),
        ("m_noiseLevel", "System.Int32") when owner is "RaceCarAI" or "VehicleAI fields" => ("Noise", "", 6),
        ("m_noiseRadius", "System.Single") when owner is "DepotAI" or "DisasterResponseBuildingAI" or "HadronColliderAI" or "HelicopterDepotAI" or
            "MonumentAI" or "PoliceStationAI" or "SpaceElevatorAI" or "TaxiStandAI" => ("Noise Radius", "", 0),
        ("m_noiseRadius", "System.Single") when owner is "AirportBuildingAI" or "BankOfficeAI" or "BuildingAI fields" or "FishFarmAI" or
            "FishingHarborAI" or "HeatingPlantAI" or "HotelAI" or "IndustryBuildingAI" or
            "LandfillSiteAI" or "MainCampusBuildingAI" or "MainIndustryBuildingAI" or "MarketAI" or
            "PostOfficeAI" or "PowerPlantAI" or "RaceBuildingAI" or "SaunaAI" or "ServicePointAI" or
            "SnowDumpAI" or "TollBoothAI" or "WarehouseAI" or "WaterCleanerAI" or "WaterFacilityAI" =>
            ("Noise Radius", "Pollution", 0),
        ("m_noiseRadius", "System.Single") when owner is "MetroTrackBaseAI" or "NetAI fields" or "TrainTrackBaseAI" =>
            ("Noise Radius", "Properties", 1),
        ("m_noiseRadius", "System.Single") when owner is "RoadBaseAI" => ("Noise Radius", "Properties", 4),
        ("m_offsetX", "System.Single") when owner is "TrolleybusAI" or "TrolleybusTrailerAI" or "VehicleAI fields" =>
            ("Poles X Offset", "", 0),
        ("m_offsetY", "System.Single") when owner is "TrolleybusAI" or "TrolleybusTrailerAI" or "VehicleAI fields" =>
            ("Poles Y Position", "", 0),
        ("m_offsetZ", "System.Single") when owner is "TrolleybusAI" or "TrolleybusTrailerAI" or "VehicleAI fields" =>
            ("Poles Z Offset", "", 0),
        ("m_onlySameConnectionGroup", "System.Boolean") when owner is "NetInfo" =>
            ("Only same connection group", "Properties", 30),
        ("m_outletPollution", "System.Int32") when owner is "BuildingAI fields" or "WaterFacilityAI" =>
            ("Outlet Pollution", "Pollution", 0),
        ("m_outputRate", "System.Int32") when owner is "BuildingAI fields" or "ExtractingFacilityAI" or "ProcessingFacilityAI" =>
            ("Output Resource Rate", "", 0),
        ("m_outputVehicleCount", "System.Int32") when owner is "ExtractingFacilityAI" or "FishingHarborAI" or "ProcessingFacilityAI" =>
            ("Output Vehicle Count", "", 0),
        ("m_outputVehicleCount", "System.Int32") when owner is "FishFarmAI" => ("Vehicle Count", "", 0),
        ("m_paradeSpeed", "System.Single") when owner is "EventAI fields" or "ParadeAI" => ("Parade Speed", "Parade", 2),
        ("m_passengerCapacity", "System.Int32") when owner is "BusAI" or "CableCarAI" or "PassengerBlimpAI" or "PassengerFerryAI" or
            "PassengerHelicopterAI" or "PassengerPlaneAI" or "PassengerShipAI" or "TaxiAI" or
            "TrolleybusAI" => ("Passenger capacity", "", 0),
        ("m_passengerCapacity", "System.Int32") when owner is "PassengerTrainAI" or "TramAI" => ("PassengerCapacity", "", 0),
        ("m_patientCapacity", "System.Int32") when owner is "BuildingAI fields" or "ChildcareAI" or "EldercareAI" or "HospitalAI" =>
            ("Patient Capacity", "", 0),
        ("m_patientCapacity", "System.Int32") when owner is "AmbulanceAI" or "AmbulanceCopterAI" or "VehicleAI fields" =>
            ("Patient capacity", "", 0),
        ("m_pavementWidth", "System.Single") when owner is "NetInfo" => ("Pavement Width", "Properties", 2),
        ("m_performers", "ParadeGroupInfo+Performer[]") when owner is "ParadeGroupInfo" => ("Performers", "", 12),
        ("m_poleLength", "System.Single") when owner is "TrolleybusAI" or "TrolleybusTrailerAI" or "VehicleAI fields" =>
            ("Poles length", "", 0),
        ("m_policeCarCount", "System.Int32") when owner is "BuildingAI fields" or "PoliceStationAI" =>
            ("Police Car Count", "", 0),
        ("m_policeDepartmentAccumulation", "System.Int32") when owner is "BuildingAI fields" or "PoliceStationAI" =>
            ("Police Department Accumulation", "", 0),
        ("m_policeDepartmentRadius", "System.Single") when owner is "BuildingAI fields" or "PoliceStationAI" =>
            ("Police Department Radius", "", 0),
        ("m_pollutionAccumulation", "System.Int32") when owner is "BuildingAI fields" or "HeatingPlantAI" or "IndustryBuildingAI" or "LandfillSiteAI" or
            "PowerPlantAI" or "SnowDumpAI" or "WarehouseAI" => ("Pollution Accumulation", "Pollution", 0),
        ("m_pollutionRadius", "System.Single") when owner is "BuildingAI fields" or "HeatingPlantAI" or "IndustryBuildingAI" or "LandfillSiteAI" or
            "PowerPlantAI" or "SnowDumpAI" or "WarehouseAI" => ("Pollution Radius", "Pollution", 0),
        ("m_postTruckCount", "System.Int32") when owner is "BuildingAI fields" or "PostOfficeAI" => ("Post Truck Count", "", 0),
        ("m_postVanCount", "System.Int32") when owner is "BuildingAI fields" or "PostOfficeAI" => ("Post Van Count", "", 0),
        ("m_powerHouse", "BuildingInfo") when owner is "DamAI" or "NetAI fields" => ("Power House", "Properties", 101),
        ("m_powerHouseOffsetBottom", "System.Single") when owner is "DamAI" or "NetAI fields" =>
            ("Power House Offset Bottom", "Properties", 0),
        ("m_powerHouseOffsetTop", "System.Single") when owner is "DamAI" or "NetAI fields" =>
            ("Power House Offset Top", "Properties", 1),
        ("m_powerPoleInfo", "BuildingInfo") when owner is "NetAI fields" or "PowerLineAI" => ("Power Pole", "Properties", 101),
        ("m_primaryColor", "UnityEngine.Color32") when owner is "RaceTeamInfo" => ("Primary Color", "Race Team", 5),
        ("m_productionCycleDuration", "System.Int32") when owner is "BuildingAI fields" or "FishFarmAI" =>
            ("Production cycle duration", "", 0),
        ("m_productionRate", "System.Int32") when owner is "BuildingAI fields" or "FishFarmAI" => ("Production Rate", "", 0),
        ("m_pumpingRate", "System.Int32") when owner is "VehicleAI fields" or "WaterTruckAI" => ("Pumping rate", "", 0),
        ("m_pumpingVehicles", "System.Int32") when owner is "BuildingAI fields" or "WaterFacilityAI" =>
            ("Pumping Vehicles", "Water", 0),
        ("m_quaternaryColor", "UnityEngine.Color32") when owner is "RaceTeamInfo" => ("Quaternary Color", "Race Team", 8),
        ("m_raceTeamTags", "System.String[]") when owner is "RaceTeamInfo" => ("Race Team Tags", "Race Team", 11),
        ("m_raceTeamTagsForbidden", "System.String[]") when owner is "RaceCarAI" or "VehicleAI fields" =>
            ("Race Team Tags Forbidden", "", 4),
        ("m_raceTeamTagsRequired", "System.String[]") when owner is "RaceCarAI" or "VehicleAI fields" =>
            ("Race Team Tags Required", "", 3),
        ("m_randomizeColors", "System.Boolean") when owner is "ParadeGroupInfo" => ("Randomize Colors", "", 6),
        ("m_reduceLeaveCityProbability", "System.Single") when owner is "BuildingAI fields" or "HotelAI" =>
            ("Reduce Leave City Probability in Times", "Hotel", 5),
        ("m_resourceCapacity", "System.Int32") when owner is "BuildingAI fields" or "HeatingPlantAI" or "PowerPlantAI" =>
            ("Resource Capacity", "", 0),
        ("m_resourceConsumption", "System.Int32") when owner is "BuildingAI fields" or "HeatingPlantAI" or "PowerPlantAI" =>
            ("Resource Consumption", "", 0),
        ("m_rooms", "System.Int32") when owner is "BuildingAI fields" or "HotelAI" => ("Guests", "Hotel", 1),
        ("m_seagulls", "System.Boolean") when owner is "BuildingAI fields" or "ParkAI" => ("Seagulls", "", 0),
        ("m_secondaryColor", "UnityEngine.Color32") when owner is "RaceTeamInfo" => ("Secondary Color", "Race Team", 6),
        ("m_segmentFlags", "NetSegment+Flags2") when owner is "EventAI fields" or "RaceEventAI" => ("Segment Flags", "", 1),
        ("m_segmentLength", "System.Single") when owner is "NetInfo" => ("Segment Length", "Properties", 3),
        ("m_segments", "NetInfo+Segment[]") when owner is "NetInfo" => ("Segments", "", 33),
        ("m_sentenceWeeks", "System.Int32") when owner is "BuildingAI fields" or "PoliceStationAI" =>
            ("Average Sentence Length", "", 0),
        ("m_serviceAccumulation", "System.Int32") when owner is "BuildingAI fields" or "PostOfficeAI" =>
            ("Service Accumulation", "", 0),
        ("m_serviceRadius", "System.Single") when owner is "BuildingAI fields" or "PostOfficeAI" => ("Service Radius", "", 0),
        ("m_sewageAccumulation", "System.Int32") when owner is "BuildingAI fields" or "PlayerBuildingAI" =>
            ("Sewage Accumulation", "Water", 0),
        ("m_sewageOutlet", "System.Int32") when owner is "BuildingAI fields" or "WaterFacilityAI" =>
            ("Sewage Outlet", "Water", 0),
        ("m_sewageStorage", "System.Int32") when owner is "BuildingAI fields" or "WaterFacilityAI" =>
            ("Sewage Storage", "Water", 0),
        ("m_shoppingAttractiveness", "System.Int32") when owner is "BuildingAI fields" or "HotelAI" =>
            ("Shopping Attractiveness", "Hotel", 7),
        ("m_sightseeingAccumulation", "System.Int32") when owner is "NetAI fields" or "RaceRoadAI" =>
            ("Sightseeing Accumulation", "Properties", 2),
        ("m_sightseeingAttractiveness", "System.Int32") when owner is "BuildingAI fields" or "HotelAI" =>
            ("Sightseeing Attractiveness", "Hotel", 6),
        ("m_sightseeingRadius", "System.Single") when owner is "NetAI fields" or "RaceRoadAI" =>
            ("Sightseeing Radius", "Properties", 3),
        ("m_snowCapacity", "System.Int32") when owner is "BuildingAI fields" or "SnowDumpAI" => ("Snow Capacity", "", 0),
        ("m_snowConsumption", "System.Int32") when owner is "BuildingAI fields" or "SnowDumpAI" => ("Snow Consumption", "", 0),
        ("m_snowTruckCount", "System.Int32") when owner is "BuildingAI fields" or "SnowDumpAI" => ("Snow Plow Count", "", 0),
        ("m_sortingRate", "System.Int32") when owner is "BuildingAI fields" or "PostOfficeAI" => ("Sorting Rate", "", 0),
        ("m_spawnPoints", "BuildingAI+SpawnPoint[]") when owner is "BuildingAI fields" or "ServicePointAI" =>
            ("Spawn Points", "Service Point", 0),
        ("m_stars", "HotelAI+HotelStars") when owner is "BuildingAI fields" or "HotelAI" => ("Starts", "Hotel", 0),
        ("m_startSegmentPrefab", "NetInfo") when owner is "BuildingAI fields" or "RaceStartBuildingAI" =>
            ("Start Segment Prefab", "Race Start Building", 2),
        ("m_staticBollard", "PropInfo") when owner is "NetAI fields" or "PedestrianZoneBridgeAI" or "PedestrianZoneRoadAI" =>
            ("Static Bollard", "Properties", 0),
        ("m_storageBufferSize", "System.Int32") when owner is "BuildingAI fields" or "FishFarmAI" or "FishingHarborAI" =>
            ("Storage Buffer Size", "", 0),
        ("m_storageCapacity", "System.Int32") when owner is "BuildingAI fields" or "WarehouseAI" => ("Storage Capacity", "", 0),
        ("m_storageType", "TransferManager+TransferReason") when owner is "BuildingAI fields" or "WarehouseAI" =>
            ("Storage Type", "", 0),
        ("m_straightSegmentEnds", "System.Boolean") when owner is "NetInfo" => ("Straight Segment Ends", "Properties", 22),
        ("m_studentCount", "System.Int32") when owner is "BuildingAI fields" or "SchoolAI" => ("Student Count", "", 0),
        ("m_surfaceLevel", "System.Single") when owner is "NetInfo" => ("Surface Level", "Properties", 11),
        ("m_tags", "System.String[]") when owner is "NetInfo" => ("Tags", "", 31),
        ("m_teamLogo", "UnityEngine.Texture2D") when owner is "RaceTeamInfo" => ("Team Logo", "Race Team", 1),
        ("m_tertiaryColor", "UnityEngine.Color32") when owner is "RaceTeamInfo" => ("Tertiary Color", "Race Team", 7),
        ("m_tiers", "RaceEventAI+TierInfo[]") when owner is "EventAI fields" or "RaceEventAI" => ("Tier", "", 1),
        ("m_trafficLights", "System.Boolean") when owner is "NetAI fields" or "RoadBaseAI" =>
            ("Traffic Lights", "Properties", 0),
        ("m_trailingGroup", "System.Boolean") when owner is "ParadeGroupInfo" => ("Trailing Group", "", 5),
        ("m_transmitterPower", "System.Int32") when owner is "BuildingAI fields" or "RadioMastAI" => ("Signal Strength", "", 0),
        ("m_truckCount", "System.Int32") when owner is "BuildingAI fields" or "WarehouseAI" => ("Truck Count", "", 0),
        ("m_twistSegmentEnds", "System.Boolean") when owner is "NetInfo" => ("Twist Segment Ends", "Properties", 21),
        ("m_uniqueTags", "System.String[]") when owner is "ParadeGroupInfo" => ("Unique Tags", "", 9),
        ("m_unspawnPoints", "BuildingAI+SpawnPoint[]") when owner is "BuildingAI fields" or "ServicePointAI" =>
            ("Unspawn Points", "Service Point", 0),
        ("m_useColorVariations", "System.Boolean") when owner is "BuildingInfo" =>
            ("Use color variations", "Building general", -1),
        ("m_useColorVariations", "System.Boolean") when owner is "PropInfo" => ("Use color variations", "Prop general", 0),
        ("m_useColorVariations", "System.Boolean") when owner is "VehicleInfo" => ("Use color variations", "Vehicle general", 0),
        ("m_useGroundWater", "System.Boolean") when owner is "BuildingAI fields" or "WaterFacilityAI" =>
            ("Use Ground Water", "Water", 0),
        ("m_vehicleCount", "System.Int32") when owner is "BuildingAI fields" or "DisasterResponseBuildingAI" =>
            ("Vehicle Count", "", 0),
        ("m_vehicleRadius", "System.Single") when owner is "BuildingAI fields" or "WaterFacilityAI" =>
            ("Vehicle Radius", "Water", 0),
        ("m_visitPlaceCount", "System.Int32") when owner is "BuildingAI fields" or "MarketAI" =>
            ("Visit place count", "Visitors", 3),
        ("m_visitPlaceCount0", "System.Int32") when owner is "SaunaAI" => ("Low Wealth", "Visitors", 0),
        ("m_visitPlaceCount0", "System.Int32") when owner is "AirportBuildingAI" or "HotelAI" or "MonumentAI" or "ParkAI" or "ParkBuildingAI" or
            "RaceBuildingAI" or "TourBuildingAI" => ("Low Wealth Tourists", "Tourists", 0),
        ("m_visitPlaceCount1", "System.Int32") when owner is "SaunaAI" => ("Medium Wealth", "Visitors", 1),
        ("m_visitPlaceCount1", "System.Int32") when owner is "AirportBuildingAI" or "HotelAI" or "MonumentAI" or "ParkAI" or "ParkBuildingAI" or
            "RaceBuildingAI" or "TourBuildingAI" => ("Medium Wealth Tourists", "Tourists", 1),
        ("m_visitPlaceCount2", "System.Int32") when owner is "SaunaAI" => ("High Wealth", "Visitors", 2),
        ("m_visitPlaceCount2", "System.Int32") when owner is "AirportBuildingAI" or "HotelAI" or "MonumentAI" or "ParkAI" or "ParkBuildingAI" or
            "RaceBuildingAI" or "TourBuildingAI" => ("High Wealth Tourists", "Tourists", 2),
        ("m_visitorCount", "System.Int32") when owner is "BuildingAI fields" or "LibraryAI" => ("Visitor Count", "", 0),
        ("m_walkVariations", "System.Int32") when owner is "CitizenAI fields" or "ParadePerformerAI" =>
            ("Walk Variations", "", 13),
        ("m_waterBlockOffset", "System.Single") when owner is "CanalAI" or "FloodWallAI" or "NetAI fields" =>
            ("Water Block Offset", "Properties", 0),
        ("m_waterConsumption", "System.Int32") when owner is "BuildingAI fields" or "PlayerBuildingAI" =>
            ("Water Consumption", "Water", 0),
        ("m_waterIntake", "System.Int32") when owner is "BuildingAI fields" or "WaterFacilityAI" => ("Water Intake", "Water", 0),
        ("m_waterOutlet", "System.Int32") when owner is "BuildingAI fields" or "WaterFacilityAI" => ("Water Outlet", "Water", 0),
        ("m_waterStockpileAmount", "System.Int32") when owner is "BuildingAI fields" or "ShelterAI" =>
            ("Water/Sewage Stockpile Size", "Water", 0),
        ("m_waterStockpileRate", "System.Int32") when owner is "BuildingAI fields" or "ShelterAI" =>
            ("Water/Sewage Stockpile Rate", "Water", 0),
        ("m_waterStorage", "System.Int32") when owner is "BuildingAI fields" or "WaterFacilityAI" =>
            ("Water Storage", "Water", 0),
        ("m_width", "System.Single") when owner is "ParadeGroupInfo" => ("Width", "", 0),
        ("m_workPlaceCount0", "System.Int32") when owner is "AirportBuildingAI" or "BankOfficeAI" or "BuildingAI fields" or "CemeteryAI" or
            "ChildcareAI" or "DepotAI" or "DisasterResponseBuildingAI" or "DoomsdayVaultAI" or
            "EarthquakeSensorAI" or "EldercareAI" or "FireStationAI" or "FirewatchTowerAI" or
            "FishFarmAI" or "FishingHarborAI" or "HadronColliderAI" or "HeatingPlantAI" or
            "HelicopterDepotAI" or "HospitalAI" or "HotelAI" or "IndustryBuildingAI" or
            "LandfillSiteAI" or "LibraryAI" or "MainCampusBuildingAI" or "MainIndustryBuildingAI" or
            "MaintenanceDepotAI" or "MarketAI" or "MonumentAI" or "PoliceStationAI" or
            "PostOfficeAI" or "PowerPlantAI" or "RaceBuildingAI" or "RadioMastAI" or "SaunaAI" or
            "SchoolAI" or "ShelterAI" or "SnowDumpAI" or "SpaceElevatorAI" or "SpaceRadarAI" or
            "WarehouseAI" or "WaterCleanerAI" or "WaterFacilityAI" or "WeatherRadarAI" => ("Uneducated Workers", "Workers", 0),
        ("m_workPlaceCount1", "System.Int32") when owner is "AirportBuildingAI" or "BankOfficeAI" or "BuildingAI fields" or "CemeteryAI" or
            "ChildcareAI" or "DepotAI" or "DisasterResponseBuildingAI" or "DoomsdayVaultAI" or
            "EarthquakeSensorAI" or "EldercareAI" or "FireStationAI" or "FirewatchTowerAI" or
            "FishFarmAI" or "FishingHarborAI" or "HadronColliderAI" or "HeatingPlantAI" or
            "HelicopterDepotAI" or "HospitalAI" or "HotelAI" or "IndustryBuildingAI" or
            "LandfillSiteAI" or "LibraryAI" or "MainCampusBuildingAI" or "MainIndustryBuildingAI" or
            "MaintenanceDepotAI" or "MarketAI" or "MonumentAI" or "PoliceStationAI" or
            "PostOfficeAI" or "PowerPlantAI" or "RaceBuildingAI" or "RadioMastAI" or "SaunaAI" or
            "SchoolAI" or "ShelterAI" or "SnowDumpAI" or "SpaceElevatorAI" or "SpaceRadarAI" or
            "WarehouseAI" or "WaterCleanerAI" or "WaterFacilityAI" or "WeatherRadarAI" => ("Educated Workers", "Workers", 1),
        ("m_workPlaceCount2", "System.Int32") when owner is "AirportBuildingAI" or "BankOfficeAI" or "BuildingAI fields" or "CemeteryAI" or
            "ChildcareAI" or "DepotAI" or "DisasterResponseBuildingAI" or "DoomsdayVaultAI" or
            "EarthquakeSensorAI" or "EldercareAI" or "FireStationAI" or "FirewatchTowerAI" or
            "FishFarmAI" or "FishingHarborAI" or "HadronColliderAI" or "HeatingPlantAI" or
            "HelicopterDepotAI" or "HospitalAI" or "HotelAI" or "IndustryBuildingAI" or
            "LandfillSiteAI" or "LibraryAI" or "MainCampusBuildingAI" or "MainIndustryBuildingAI" or
            "MaintenanceDepotAI" or "MarketAI" or "MonumentAI" or "PoliceStationAI" or
            "PostOfficeAI" or "PowerPlantAI" or "RaceBuildingAI" or "RadioMastAI" or "SaunaAI" or
            "SchoolAI" or "ShelterAI" or "SnowDumpAI" or "SpaceElevatorAI" or "SpaceRadarAI" or
            "WarehouseAI" or "WaterCleanerAI" or "WaterFacilityAI" or "WeatherRadarAI" =>
            ("Well Educated Workers", "Workers", 2),
        ("m_workPlaceCount3", "System.Int32") when owner is "AirportBuildingAI" or "BankOfficeAI" or "BuildingAI fields" or "CemeteryAI" or
            "ChildcareAI" or "DepotAI" or "DisasterResponseBuildingAI" or "DoomsdayVaultAI" or
            "EarthquakeSensorAI" or "EldercareAI" or "FireStationAI" or "FirewatchTowerAI" or
            "FishFarmAI" or "FishingHarborAI" or "HadronColliderAI" or "HeatingPlantAI" or
            "HelicopterDepotAI" or "HospitalAI" or "HotelAI" or "IndustryBuildingAI" or
            "LandfillSiteAI" or "LibraryAI" or "MainCampusBuildingAI" or "MainIndustryBuildingAI" or
            "MaintenanceDepotAI" or "MarketAI" or "MonumentAI" or "PoliceStationAI" or
            "PostOfficeAI" or "PowerPlantAI" or "RaceBuildingAI" or "RadioMastAI" or "SaunaAI" or
            "SchoolAI" or "ShelterAI" or "SnowDumpAI" or "SpaceElevatorAI" or "SpaceRadarAI" or
            "WarehouseAI" or "WaterCleanerAI" or "WaterFacilityAI" or "WeatherRadarAI" =>
            ("Highly Educated Workers", "Workers", 3),
        _ => default
    };

    private static readonly System.Collections.Generic.Dictionary<string, string[]> FlagNames = new()
    {
        ["NetInfo+LaneType"] = new string[]
        {
            "Vehicle", "Pedestrian", "Parking", "PublicTransport", "CargoVehicle", "TransportVehicle",
            "EvacuationTransport", "Tour",
        },
        ["VehicleInfo+VehicleCategoryPart1"] = new string[]
        {
            "Bicycle", "PassengerCar", "CargoTruck", "Bus", "Trolleybus", "Taxi", "PassengerPlane",
            "CargoPlane", "PrivatePlane", "PassengerCopter", "PassengerBalloon", "PassengerBlimp",
            "PassengerShip", "CargoShip", "PassengerFerry", "FishingBoat", "PassengerTrain", "CargoTrain",
            "MetroTrain", "Monorail", "Tram", "CableCar",
        },
        ["VehicleInfo+VehicleCategoryPart2"] = new string[]
        {
            "Ambulance", "Hearse", "Police", "Disaster", "FireTruck", "PostTruck", "GarbageTruck",
            "MaintenanceTruck", "ParkTruck", "SnowTruck", "VacuumTruck", "AmbulanceCopter", "FireCopter",
            "PoliceCopter", "DisasterCopter", "Rocket", "Meteor", "Vortex", "BankTruck", "RaceCar",
        },
        ["NetNode+Flags"] = new string[]
        {
            "Created", "Deleted", "Original", "Disabled", "End", "Middle", "Bend", "Junction", "Moveable",
            "Untouchable", "Outside", "Temporary", "Double", "Fixed", "OnGround", "Ambiguous", "Water",
            "Sewage", "ForbidLaneConnection", "Underground", "Transition", "LevelCrossing", "OneWayOut",
            "TrafficLights", "OneWayIn", "Heating", "Electricity", "Collapsed", "DisableOnlyMiddle",
            "AsymForward", "AsymBackward", "CustomTrafficLights",
        },
        ["NetSegment+Flags"] = new string[]
        {
            "Created", "Deleted", "Original", "Collapsed", "Invert", "Untouchable", "End", "Bend",
            "WaitingPath / CombustionBan", "PathFailed", "PathLength", "AccessFailed", "TrafficStart",
            "TrafficEnd", "CrossingStart", "CrossingEnd", "StopRight", "StopLeft", "StopRight2", "StopLeft2",
            "HeavyBan", "Blocked", "Flooded", "BikeBan", "CarBan", "AsymForward", "AsymBackward", "CustomName",
            "NameVisible1", "NameVisible2", "YieldStart", "YieldEnd",
        },
        ["NetLane+Flags"] = new string[]
        {
            "Created", "Deleted", "Inverted", "JoinedJunction", "Forward", "Left", "Right", "Merge", "Stop",
            "Stop2", "YieldStart", "YieldEnd", "StartOneWayLeft", "StartOneWayRight", "EndOneWayLeft",
            "EndOneWayRight",
        },
        ["ItemClass+Availability"] = new string[]
        {
            "Game", "MapEditor", "AssetEditor", "ThemeEditor", "ScenarioEditor", null, null, null,
        },
        ["NetInfo+ConnectGroup"] = new string[]
        {
            "NarrowTram", "WideTram", "SingleTram", "CenterTram", "DoubleTrain", "SingleTrain", "TrainStation",
            "DoubleMetro", "DoubleMonorail", "SingleMonorail", "MonorailStation", "SingleMetro", "OnewayStart",
            "OnewayEnd", "Directional", null, "PathPowerLine", "MetroStation", "NarrowTrolleybus",
            "WideTrolleybus", "SingleTrolleybus", "CenterTrolleybus", "Taxiways", "Runways", "Pedestrian",
            "Network", "LargeWideTram", "WideMonorail",
        },
        ["VehicleInfo+VehicleType"] = new string[]
        {
            "Car", "Metro", "Train", "Ship", "Plane", "Bicycle", "Tram", "Helicopter", "Meteor", "Vortex",
            "Ferry", "Monorail", "Cable Car", "Blimp", "Balloon", "Rocket", "Trolleybus", "Trolleybus Left Pole",
            "Trolleybus Right Pole", null,
        },
        ["EventManager+EventType"] = new string[]
        {
            "Football", "Concert", "Rocket Launch", "Academic Year", "Varsity Sports Match",
            "Hotel Advertisement", "Motor Race", "Bicycle Race", "Foot Race", "Parade", null, null, null, null,
            null, null, null, null, null, null, null, null, null, null, null, null, null, null, null, null, null,
            "Secondary Location",
        },
        ["NetNode+Flags2"] = new string[]
        {
            "PedestrianBollards", "PedestrianStreetTransition", "RegularRoadEnd", "OnSegmentStart",
            "OnSegmentEnd", "EventClosed", "EventActive", "EventBarriers", "EventBarrierHeavy",
            "EventBarrierLight",
        },
        ["NetSegment+Flags2"] = new string[]
        {
            "ForbidTurn", "BollardEnterStart", "BollardEnterEnd", "BollardExitStart", "BollardExitEnd",
            "ZoneNone", "ZoneLeft", "ZoneRight", "FenceLeftInvert", "FenceRightInvert", "Invertible",
            "Upgradeable", "EventClosed", "EventActive", "EventBarrierHeavy", "EventBarrierLight", "EventInvert",
        },
        ["Building+Flags2"] = new string[]
        {
            "EffectDisabled", "SpawnInitialVehicle", "SubmeshVariation1", "SubmeshVariation2",
            "SubmeshVariation3", "SubmeshVariation4", "SubmeshVariation5", "CapacityStepLow",
            "CapacityStepMedium", "CapacityStepFull", "HotelChain1", "HotelChain2", "HotelChain3", "HotelChain4",
            "HotelChain5", "HotelChain6", "HotelChain7", "EventRouteInvert", "EventRouteClosed",
            "EventRouteActive", "FitnessIncentive", "EventRouteNoAccess",
        },
        ["EventRouteData+Flags"] = new string[]
        {
            "Created", "Deleted", "Valid", null, "Dirty", "SubRoute", "Closed", "Active", "Racetrack",
            "NoEventAccess",
        },
        ["RaceEventAI+RaceTier"] = new string[]
        {
            "Tier1", "Tier2", "Tier3", "Tier4", "Tier5",
        },
        ["DistrictPark+DeliveryCategories"] = new string[]
        {
            "Cargo", "Garbage",
        },
    };

    private static string NamedValue(string type, int value) => (type, value) switch
    {
        ("NetInfo+LaneType", 0) => "None",
        ("NetInfo+LaneType", 255) => "All",
        ("NetInfo+Direction", 0) => "None",
        ("NetInfo+Direction", 1) => "Forward",
        ("NetInfo+Direction", 2) => "Backward",
        ("NetInfo+Direction", 3) => "Both",
        ("NetInfo+Direction", 12) => "Avoid",
        ("NetInfo+Direction", 7) => "AvoidBackward",
        ("NetInfo+Direction", 11) => "AvoidForward",
        ("NetInfo+Direction", 15) => "AvoidBoth",
        ("VehicleInfo+VehicleCategoryPart1", 0) => "None",
        ("VehicleInfo+VehicleCategoryPart1", -1) => "All",
        ("VehicleInfo+VehicleCategoryPart2", 0) => "None",
        ("VehicleInfo+VehicleCategoryPart2", -1) => "All",
        ("NetNode+Flags", 0) => "None",
        ("NetNode+Flags", -1) => "All",
        ("NetSegment+Flags", 0) => "None",
        ("NetSegment+Flags", -1) => "All",
        ("NetLane+Flags", 0) => "None",
        ("NetLane+Flags", -1) => "All",
        ("NetLaneProps+ColorMode", 0) => "Default",
        ("NetLaneProps+ColorMode", 1) => "StartState",
        ("NetLaneProps+ColorMode", 2) => "EndState",
        ("Citizen+AgePhase", _) => value switch
        {
            0 => "Child", 1 or 2 => "Teen", 3 or 4 or 5 => "Young", 6 or 7 or 8 or 9 => "Adult",
            10 or 11 or 12 or 13 => "Senior",
            _ => null
        },
        ("Citizen+Gender", 0) => "Male",
        ("Citizen+Gender", 1) => "Female",
        ("Citizen+SubCulture", 0) => "Generic",
        ("Citizen+SubCulture", 1) => "Hippie",
        ("Citizen+SubCulture", 2) => "Hipster",
        ("Citizen+SubCulture", 3) => "Redneck",
        ("Citizen+SubCulture", 4) => "Gangsta",
        ("HotelAI+HotelStars", 1) => "One",
        ("HotelAI+HotelStars", 2) => "Two",
        ("HotelAI+HotelStars", 3) => "Three",
        ("HotelAI+HotelStars", 4) => "Four",
        ("HotelAI+HotelStars", 5) => "Five",
        ("TransferManager+TransferReason", _) => value switch
        {
            0 => "Garbage", 1 => "Crime", 2 => "Sick", 3 => "Dead", 4 => "Worker0", 5 => "Worker1",
            6 => "Worker2", 7 => "Worker3", 8 => "Student1", 9 => "Student2", 10 => "Student3", 11 => "Fire",
            12 => "Bus", 13 => "Oil", 14 => "Ore", 15 => "Logs", 16 => "Grain", 17 => "Goods",
            18 => "Passenger Train", 19 => "Coal", 20 => "Family0", 21 => "Family1", 22 => "Family2",
            23 => "Family3", 24 => "Single0", 25 => "Single1", 26 => "Single2", 27 => "Single3",
            28 => "Partner Young", 29 => "Partner Adult", 30 => "Shopping", 31 => "Petrol", 32 => "Food",
            33 => "Leave City0", 34 => "Leave City1", 35 => "Leave City2", 36 => "Entertainment", 37 => "Lumber",
            38 => "Garbage Move", 39 => "Metro Train", 40 => "Passenger Plane", 41 => "Passenger Ship",
            42 => "Dead Move", 43 => "Dummy Car", 44 => "Dummy Train", 45 => "Dummy Ship", 46 => "Dummy Plane",
            47 => "Single0 B", 48 => "Single1 B", 49 => "Single2 B", 50 => "Single3 B", 51 => "Shopping B",
            52 => "Shopping C", 53 => "Shopping D", 54 => "Shopping E", 55 => "Shopping F", 56 => "Shopping G",
            57 => "Shopping H", 58 => "Entertainment B", 59 => "Entertainment C", 60 => "Entertainment D",
            61 => "Taxi", 62 => "Criminal Move", 63 => "Tram", 64 => "Snow", 65 => "Snow Move",
            66 => "Road Maintenance", 67 => "Sick Move", 68 => "Forest Fire", 69 => "Collapsed",
            70 => "Collapsed2", 71 => "Fire2", 72 => "Sick2", 73 => "Flood Water", 74 => "Evacuate A",
            75 => "Evacuate B", 76 => "Evacuate C", 77 => "Evacuate D", 78 => "Evacuate Vip A",
            79 => "Evacuate Vip B", 80 => "Evacuate Vip C", 81 => "Evacuate Vip D", 82 => "Ferry",
            83 => "Cable Car", 84 => "Blimp", 85 => "Monorail", 86 => "Tourist Bus", 87 => "Park Maintenance",
            88 => "Tourist A", 89 => "Tourist B", 90 => "Tourist C", 91 => "Tourist D", 92 => "Mail",
            93 => "Unsorted Mail", 94 => "Sorted Mail", 95 => "Outgoing Mail", 96 => "Incoming Mail",
            97 => "Animal Products", 98 => "Flours", 99 => "Paper", 100 => "Planed Timber", 101 => "Petroleum",
            102 => "Plastics", 103 => "Glass", 104 => "Metals", 105 => "Luxury Products",
            106 => "Garbage Transfer", 107 => "Passenger Helicopter", 108 => "Fish", 109 => "Trolleybus",
            110 => "Elder Care", 111 => "Child Care", 112 => "Intercity Bus", 113 => "Biofuel Bus", 114 => "Cash",
            119 => "Business A", 120 => "Business B", 121 => "Business C", 122 => "Business D", 123 => "Nature A",
            124 => "Nature B", 125 => "Nature C", 126 => "Nature D", 255 => "None",
            _ => null
        },
        ("ItemClass+Placement", 0) => "Manual",
        ("ItemClass+Placement", 1) => "Automatic",
        ("ItemClass+Placement", 2) => "Procedural",
        ("ItemClass+Service", _) => value switch
        {
            0 => "None", 1 => "Residential", 2 => "Commercial", 3 => "Industrial", 4 => "Natural",
            5 => "Vehicles", 6 => "Citizen", 7 => "Tourism", 8 => "Office", 9 => "Road", 10 => "Electricity",
            11 => "Water", 12 => "Beautification", 13 => "Garbage", 14 => "Health Care",
            15 => "Police Department", 16 => "Education", 17 => "Monument", 18 => "Fire Department",
            19 => "Public Transport", 20 => "Disaster", 21 => "Player Industry", 22 => "Player Education",
            23 => "Museums", 24 => "Varsity Sports", 25 => "Fishing", 26 => "Service Point", 27 => "Hotel",
            28 => "Race",
            _ => null
        },
        ("ItemClass+SubService", _) => value switch
        {
            0 => "None", 1 => "Residential Low", 2 => "Residential High", 3 => "Commercial Low",
            4 => "Commercial High", 5 => "Industrial Generic", 6 => "Industrial Forestry",
            7 => "Industrial Farming", 8 => "Industrial Oil", 9 => "Industrial Ore", 10 => "Public Transport Bus",
            11 => "Public Transport Metro", 12 => "Public Transport Train", 13 => "Public Transport Ship",
            14 => "Public Transport Plane", 15 => "Public Transport Taxi", 16 => "Public Transport Tram",
            17 => "Beautification Parks", 18 => "Commercial Leisure", 19 => "Commercial Tourist",
            20 => "Public Transport Monorail", 21 => "Public Transport Cable Car", 22 => "Office Generic",
            23 => "Office Hightech", 24 => "Commercial Eco", 25 => "Residential Low Eco",
            26 => "Residential High Eco", 27 => "Public Transport Tours", 28 => "Public Transport Post",
            29 => "Player Industry Forestry", 30 => "Player Industry Farming", 31 => "Player Industry Oil",
            32 => "Player Industry Ore", 33 => "Player Education Trade School",
            34 => "Player Education Liberal Arts", 35 => "Player Education University",
            36 => "Public Transport Trolleybus", 37 => "Public Transport Concourse",
            38 => "Residential Wall To Wall", 39 => "Commercial Wall To Wall", 40 => "Office Wall To Wall",
            41 => "Police Department Bank", 42 => "Office Financial",
            _ => null
        },
        ("BuildingInfo+PlacementMode", _) => value switch
        {
            0 => "Roadside", 1 => "Shoreline", 2 => "On water", 3 => "On ground", 4 => "On surface",
            5 => "On terrain", 6 => "Shoreline or ground", 7 => "Pathside or ground", 8 => "Concourse",
            9 => "Pit lane",
            _ => null
        },
        ("TransportInfo+TransportType", _) => value switch
        {
            0 => "Bus", 1 => "Metro", 2 => "Train", 3 => "Ship", 4 => "Airplane", 5 => "Taxi", 6 => "Tram",
            7 => "Evacuation Bus", 8 => "Monorail", 9 => "Cable Car", 10 => "Pedestrian", 11 => "Tourist Bus",
            12 => "Hot Air Balloon", 13 => "Post", 14 => "Trolleybus", 15 => "Fishing", 16 => "Helicopter",
            _ => null
        },
        ("RadioContentInfo+ContentType", 0) => "Music",
        ("RadioContentInfo+ContentType", 1) => "Blurb",
        ("RadioContentInfo+ContentType", 2) => "Talk",
        ("RadioContentInfo+ContentType", 3) => "Commercial",
        ("RadioContentInfo+ContentType", 4) => "Broadcast",
        ("ItemClass+Availability", 0) => "None",
        ("ItemClass+Availability", 254) => "All editors",
        ("ItemClass+Availability", 255) => "All",
        ("NetInfo+ConnectGroup", 0) => "None",
        ("NetInfo+ConnectGroup", 12288) => "Oneway",
        ("NetInfo+ConnectGroup", 268374015) => "AllGroups",
        ("VehicleInfo+VehicleType", 0) => "None",
        ("VehicleInfo+VehicleType", 1048575) => "All",
        ("EventManager+EventType", 960) => "RaceOrParade",
        ("NetNode+Flags2", 0) => "None",
        ("NetNode+Flags2", 864) => "EventFlags",
        ("NetSegment+Flags2", 0) => "None",
        ("NetSegment+Flags2", 192) => "ZoneBoth",
        ("NetSegment+Flags2", 255) => "All",
        ("NetSegment+Flags2", 126976) => "EventFlags",
        ("Building+Flags2", 0) => "None",
        ("Building+Flags2", 124) => "SubmeshVariation",
        ("Building+Flags2", 896) => "CapacitySteps",
        ("Building+Flags2", 130048) => "HotelChains",
        ("EventRouteData+Flags", 0) => "None",
        ("RaceEventAI+RaceTier", 31) => "All",
        ("DistrictPark+DeliveryCategories", 0) => "None",
        ("DistrictPark+DeliveryCategories", 3) => "All",
        _ => null
    };
}
