namespace ForesTycoon;

/// <summary>What the first-steps card reads from the estate each frame.</summary>
internal readonly record struct FirstStepsFacts(int ConnectedCompartments, int StartConnected, int PlantedTiles, bool ThinningApproved,
    bool HaulOrdered, double Delivered, bool Saved);

/// <summary>The six first steps on the forest-year estate. The card leads; it forbids nothing.</summary>
internal static class FirstSteps
{
    internal const int Count = 6;

    internal static readonly (string Title, string Hint, string Action)[] Steps = [
        ("Kösd be az elzárt részletet", "Építs közelítőnyomot a gépudvar hálózatától az elzárt erdőrészletig.", "Mutasd"),
        ("Telepíts a Malomréti tisztáson", "Jelöld ki az üres területet, és ültesd be, amíg tart a telepítési idény.", "Mutasd"),
        ("Hagyd jóvá a gyérítést a Hegyalji tölgyesben", "Nézd át a gyérítési tervet, és hagyd jóvá.", "Mutasd"),
        ("Indíts faanyagfuvart", "Válaszd ki a sarangot és a fogadóüzemet. Kisvasúttal és teherautóval is szállíthatsz.", "Mutasd"),
        ("Várd meg az első köbméter átvételét", "Gyorsítsd az időt a bal alsó gombokkal, amíg a fa az üzembe ér.", "Gyorsítás"),
        ("Mentsd el a játékot", "Esc → Mentés: három helyre menthetsz. A gyorsmentés: Ctrl+S.", "Mentés"),
    ];

    private static double Value(SimulationWorld world, string metric)
    {
        try { return world.MissionValue(metric); } catch (System.ArithmeticException) { return 0; }
    }

    internal static int Connected(SimulationWorld world) => (int)Value(world, "world.connectedCompartments");

    /// <summary>The facts as the world shows them now; the card remembers a step once it was true.</summary>
    internal static FirstStepsFacts Read(SimulationWorld world, int startConnected, bool saved)
    {
        var logistics = world.Logistics;
        return new(Connected(world), startConnected, Value(world, "world.annualPlantedHectares") > 0 ? 1 : 0,
            logistics.OwnSites.Exists(site => site.Thinning),
            logistics.OwnMachines.Exists(machine => logistics.HaulInService(machine.Haul)) || System.Linq.Enumerable.Any(logistics.Railways, line => line.Cargo > 0),
            world.DeliveredTimber, saved);
    }

    /// <summary>
    /// The steps whose fact has been true at some time, one bit each. The facts pass (planted hectares reset on March 1, a thinning
    /// site lasts until the work is done), so a step done early has to be remembered until the earlier ones are done.
    /// </summary>
    internal static int Seen(int seenBefore, FirstStepsFacts facts) => seenBefore
        | (facts.ConnectedCompartments > facts.StartConnected ? 1 : 0) | (facts.PlantedTiles > 0 ? 2 : 0) | (facts.ThinningApproved ? 4 : 0)
        // Delivered timber was hauled, whether or not a haul is in service this frame.
        | (facts.HaulOrdered || facts.Delivered >= 1 ? 8 : 0) | (facts.Delivered >= 1 ? 16 : 0) | (facts.Saved ? 32 : 0);

    /// <summary>The steps done, in order: the card never skips ahead.</summary>
    internal static int Done(int seen)
    {
        int done = 0;
        while (done < Count && (seen >> done & 1) != 0) done++;
        return done;
    }
}
