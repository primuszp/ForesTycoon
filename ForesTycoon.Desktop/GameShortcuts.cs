using OpenTK.Windowing.GraphicsLibraryFramework;

namespace ForesTycoon;

internal enum GameShortcut
{
    None, Save, Load, Pause, Inspect, Observe, Tend, Build, InspectTool, Raise, Lower, Road, RemoveRoad,
    Plant, Harvest, Mill, RepairRoad, SkidTrail, Transport, Vehicles, Forestry, Produce, Environment,
    Management, Graphics, Developer, Help, ResetCamera, Bulldoze, Info, Compartments, FollowCar, HideTrees, Development, Land, Ranking
}

internal static class GameShortcuts
{
    internal static GameShortcut Resolve(Keys key, KeyModifiers modifiers)
    {
        if ((modifiers & (KeyModifiers.Control | KeyModifiers.Super)) != 0)
            return key switch { Keys.S => GameShortcut.Save, Keys.L => GameShortcut.Load, _ => GameShortcut.None };
        return key switch {
            Keys.Space => GameShortcut.Pause,
            Keys.Escape => GameShortcut.Inspect,
            Keys.Q => GameShortcut.Observe,
            Keys.W => GameShortcut.Tend,
            Keys.R => GameShortcut.Build,
            Keys.D1 => GameShortcut.InspectTool,
            Keys.D2 => GameShortcut.Raise,
            Keys.D3 => GameShortcut.Lower,
            Keys.D4 => GameShortcut.Road,
            Keys.D5 => GameShortcut.RemoveRoad,
            Keys.D6 => GameShortcut.Plant,
            Keys.D7 => GameShortcut.Harvest,
            Keys.D8 => GameShortcut.Mill,
            Keys.D9 => GameShortcut.RepairRoad,
            Keys.D0 => GameShortcut.SkidTrail,
            Keys.T => GameShortcut.Transport,
            Keys.C => GameShortcut.FollowCar,
            Keys.V => GameShortcut.Vehicles,
            Keys.F => GameShortcut.Forestry,
            Keys.J => GameShortcut.Development,
            Keys.E => GameShortcut.Produce,
            Keys.K => GameShortcut.Environment,
            Keys.M => GameShortcut.Management,
            Keys.G => GameShortcut.Graphics,
            Keys.F12 => GameShortcut.Developer,
            Keys.F1 => GameShortcut.Help,
            Keys.Home => GameShortcut.ResetCamera,
            Keys.B => GameShortcut.Bulldoze,
            Keys.I => GameShortcut.Info,
            Keys.H => GameShortcut.HideTrees,
            Keys.P => GameShortcut.Compartments,
            Keys.N => GameShortcut.Land,
            Keys.L => GameShortcut.Ranking,
            _ => GameShortcut.None
        };
    }
}
