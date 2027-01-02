using System;
using System.Collections.Generic;
using System.Linq;
using ForesTycoon.Rules;

namespace ForesTycoon;

internal enum DevelopmentBranch { Felling, Haulage, Yard, Forest, Processing }

/// <summary>What the estate has to have done before an element can be opened.</summary>
internal enum DevelopmentDeed { None, Delivered, Planted, Sawn, Paper }

internal enum DevelopmentState { Open, Ready, Waiting }

/// <summary>One element of the development tree. An element without a parent is open from the start. One that opens a single vehicle or plant names it.</summary>
internal sealed record DevelopmentNode(string Id, string Name, DevelopmentBranch Branch, string Parent, DevelopmentDeed Deed, double Target, double Fee, string Text,
    FleetVehicleType? Vehicle = null, ForestIndustry? Plant = null);

/// <summary>
/// The development tree: what becomes available after what, for which deed and fee. The opening command names an element by its
/// place in this list, so new elements go to the end.
/// </summary>
internal static class DevelopmentTree
{
    internal const string Skidder = "skidder", Processor = "processor", Forwarder = "forwarder", OldTruck = "old-truck", CraneRear = "crane-rear",
        CraneTruck = "crane-truck", Semi = "semi", Railway = "railway", Depot = "depot", Yard = "yard", Asphalt = "asphalt", SecondDepot = "second-depot",
        Planting = "planting", Lodge = "lodge", Game = "game", Market = "market", Sawmill = "sawmill", TimberYard = "timber-yard", Power = "power",
        Paper = "paper", PaperChain = "paper-chain";

    internal static readonly IReadOnlyList<DevelopmentNode> Nodes = [
        new(Skidder, "Csörlős vonszoló", DevelopmentBranch.Felling, null, DevelopmentDeed.None, 0, 0,
            "Favágóval és kötözővel dolgozik: ledöntik, csörlővel összehúzzák és a rakodóra vonszolják a fát. Olcsó, de lassabb a processzornál.", Vehicle: FleetVehicleType.Skidder),
        new(Processor, "Processzor", DevelopmentBranch.Felling, Skidder, DevelopmentDeed.Delivered, 50, 1500,
            "Egy gép kivágja, legallyazza és méretre vágja a fát. Másfélszer annyit termel, mint a vonszolós brigád. A kihordó ehhez kapcsolódik.", Vehicle: FleetVehicleType.Processor),
        new(Forwarder, "Kihordó", DevelopmentBranch.Felling, Processor, DevelopmentDeed.Delivered, 120, 1000,
            "A processzor rakásairól nagy tételekben hordja a rönköt az út mellé. Messzi vágásoknál ez a legolcsóbb.", Vehicle: FleetVehicleType.Forwarder),
        new(OldTruck, "Régi teherautó", DevelopmentBranch.Haulage, null, DevelopmentDeed.None, 0, 0,
            "Hat köbmétert visz. Daruja nincs, ezért csak rakodógépes rakodón tud megrakodni.", Vehicle: FleetVehicleType.OldTruck),
        new(CraneRear, "Hátsódarus kocsi", DevelopmentBranch.Haulage, OldTruck, DevelopmentDeed.Delivered, 20, 500,
            "Tizenkét köbmétert visz, és a saját darujával bárhol megrakodik. Új vágáshoz nem kell rakodógépet venni.", Vehicle: FleetVehicleType.CraneRear),
        new(CraneTruck, "Darus pótkocsis", DevelopmentBranch.Haulage, CraneRear, DevelopmentDeed.Delivered, 100, 1000,
            "Huszonöt köbméter egy fordulóra, saját daruval. A processzor termelését egy kocsi elviszi.", Vehicle: FleetVehicleType.Truck),
        new(Semi, "Nyerges szerelvény", DevelopmentBranch.Haulage, CraneTruck, DevelopmentDeed.Delivered, 250, 1000,
            "Huszonöt köbméter daru nélkül, olcsóbban. Nagy, állandó rakodókra való, ahol rakodógép áll.", Vehicle: FleetVehicleType.Semi),
        new(Railway, "Erdei kisvasút", DevelopmentBranch.Haulage, Semi, DevelopmentDeed.Delivered, 400, 2000,
            "Sínpálya, állomások és vonat. Nagy tömegre a legolcsóbb szállítás; az út nem kopik alatta."),
        new(Depot, "Telephely, földút", DevelopmentBranch.Yard, null, DevelopmentDeed.None, 0, 0,
            "Csarnok négy férőhellyel. Földutat, közelítőnyomot és rakodót már most építhetsz."),
        new(Yard, "Makadám, kitérő, parkoló", DevelopmentBranch.Yard, Depot, DevelopmentDeed.Delivered, 25, 300,
            "Esőben is járható út, kitérők a szembejövőknek, kitérős rakodó, és parkolónként négy új férőhely."),
        new(Asphalt, "Aszfaltút", DevelopmentBranch.Yard, Yard, DevelopmentDeed.Delivered, 150, 500,
            "Aszfalt erdei út és kétsávos közút. Drágább, de sokáig bírja a nehéz forgalmat."),
        new(SecondDepot, "2. telephely, tűzoltó", DevelopmentBranch.Yard, Yard, DevelopmentDeed.Delivered, 250, 500,
            "Újabb telephely a birtok másik felén, és tűzoltóautó az aszályos nyarakra."),
        new(Planting, "Ültetés, ápolás", DevelopmentBranch.Forest, null, DevelopmentDeed.None, 0, 0,
            "A kivágott erdő helyére újat telepítesz, és az első években ápolod. Enélkül elfogy a fa."),
        new(Lodge, "Erdészház", DevelopmentBranch.Forest, Planting, DevelopmentDeed.Planted, .5, 500,
            "Erdészek terepjáróval: felmérik a részleteket, és maguktól elvégzik a kiadott ültetést, ápolást és gyérítést."),
        new(Game, "Vadgazdálkodás", DevelopmentBranch.Forest, Lodge, DevelopmentDeed.Planted, 2, 300,
            "Magasles, etető és sózó. Az etető elvonja a szarvast a fiatalosoktól."),
        new(Market, "Eladás idegen malomnak", DevelopmentBranch.Processing, null, DevelopmentDeed.None, 0, 0,
            "A térképen álló malom megveszi a rönköt. Évente csak egy keretig fizet teljes árat, fölötte a felét."),
        new(Sawmill, "Saját fűrészüzem", DevelopmentBranch.Processing, Market, DevelopmentDeed.Delivered, 180, 1500,
            "A rönkből fűrészáru lesz, és azt adod el. Köbméterenként többet hoz, mint a nyers rönk.", Plant: ForestIndustry.Sawmill),
        new(TimberYard, "Fatelep", DevelopmentBranch.Processing, Sawmill, DevelopmentDeed.Sawn, 40, 1000,
            "Saját eladóhely a fűrészárunak: negyedével többet fizetnek érte, mint a telephelyen.", Plant: ForestIndustry.TimberMerchant),
        new(Power, "Hőerőmű, szénbánya", DevelopmentBranch.Processing, Sawmill, DevelopmentDeed.Delivered, 350, 2000,
            "A gyenge, vékony fából áram lesz. Ha kevés a tűzifa, a szénbánya pótolja.", Plant: ForestIndustry.PowerPlant),
        new(Paper, "Papírgyár", DevelopmentBranch.Processing, Power, DevelopmentDeed.Delivered, 550, 3000,
            "Papírfából papírt gyárt. Kaolinnal és vegyszerrel négyszer annyi lesz belőle.", Plant: ForestIndustry.PaperMill),
        new(PaperChain, "Nyomda, segédüzemek", DevelopmentBranch.Processing, Paper, DevelopmentDeed.Paper, 20, 1500,
            "Saját kaolinbánya és vegyiüzem a papírgyárnak, és nyomda, amely felárral veszi át a papírt."),
    ];

    private static readonly Dictionary<string, DevelopmentNode> byId = Nodes.ToDictionary(n => n.Id, StringComparer.Ordinal);

    internal static DevelopmentNode Find(string id) => id == null ? null : byId.GetValueOrDefault(id);
    internal static int IndexOf(string id) { for (int i = 0; i < Nodes.Count; i++) if (Nodes[i].Id == id) return i; return -1; }

    /// <summary>The element that makes a vehicle purchasable.</summary>
    internal static string For(FleetVehicleType type) => type == FleetVehicleType.FireTruck ? SecondDepot : Nodes.FirstOrDefault(n => n.Vehicle == type)?.Id ?? Railway;

    internal static string For(ForestIndustry kind) => kind switch {
        ForestIndustry.CoalMine => Power, ForestIndustry.KaolinPit or ForestIndustry.ChemicalWorks or ForestIndustry.PrintWorks => PaperChain,
        _ => Nodes.FirstOrDefault(n => n.Plant == kind)?.Id ?? Market };

    internal static string For(RoadPaving paving) => paving switch {
        RoadPaving.Dirt => Depot, RoadPaving.Macadam => Yard, _ => Asphalt };
}

/// <summary>An estate that started small: the money it began with, what it has opened, and its planting of all years. Null on the world means free play.</summary>
internal sealed record CareerProgress(double Funds, HashSet<string> Open)
{
    internal int PlantedTiles { get; set; }
    /// <summary>What plants that were demolished since had sold.</summary>
    internal long Sawn { get; set; }
    internal long Paper { get; set; }
}
