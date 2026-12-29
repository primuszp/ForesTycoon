using System;
using System.Linq;
using ImGuiNET;

namespace ForesTycoon;

/// <summary>The forestry offices: foresters and their cars, the waiting work and hiring.</summary>
internal static class ForestryOfficePanel
{
    private static readonly System.Numerics.Vector4 Unreachable = new(.95f, .45f, .38f, 1);

    internal static void Draw(SimulationWorld world, Action<Forester> focus = null)
    {
        var l = world.Logistics;
        if (l == null) return;
        if (l.Offices.Count == 0) {
            PlainText.Wrapped(l.SupervisionActive
                ? "A birtokon nincs erdészet. Részletmunkát csak erdészi kiszállással lehet kiadni: építs erdészetet út mellé."
                : "Erdészet nélkül a részletmunka azonnal indul. Az első erdészettől kezdve minden munkát erdész készít elő a helyszínen.");
            return;
        }
        double year = world.Forest.ForestYear;
        PlainText.Disabled($"Bér {world.Tuning[Tune.ForesterWagePerHour]:0.#} eFt/óra/fő · hatótáv {world.Tuning[Tune.ForesterReachTiles]:0} csempe úton");
        foreach (var office in l.Offices) {
            ImGui.PushID(office.Id);
            var queue = l.QueueOf(office).ToArray();
            int busy = office.Foresters.Count(f => f.Phase != ForesterPhase.Parked);
            if (ImGui.TreeNodeEx($"{office.Name} · {office.Foresters.Count} erdész · {busy} terepen · {queue.Length} vár###office", ImGuiTreeNodeFlags.DefaultOpen)) {
                foreach (var forester in office.Foresters) {
                    string where = forester.Job == null ? "" : " · " + forester.Job.Describe(l);
                    string state = forester.Phase switch {
                        ForesterPhase.Driving when forester.ShuttleOffice > 0 && forester.Job == null => forester.Passing is { Obstacle: < 0 }
                            ? "Előzés" : $"Úti cél · {forester.ShuttleOffice}. erdészet",
                        ForesterPhase.Working when forester.ShuttleOffice > 0 && forester.Job == null => "Pihenő a másik erdészetnél",
                        ForesterPhase.Driving => "Úton a részlethez",
                        ForesterPhase.Working => $"Dolgozik a helyszínen · {Math.Max(0, forester.WorkLeft):0} s",
                        ForesterPhase.Returning => forester.Path.Length == 0 ? "Nem talál hazautat" : "Hazafelé",
                        _ => "Az erdészetben"
                    };
                    ImGui.PushID(forester.Id);
                    ImGui.TextUnformatted($"Erdész #{forester.Id} · {state}{where}");
                    if (focus != null && forester.Phase != ForesterPhase.Parked) {
                        ImGui.SameLine();
                        if (ImGui.SmallButton("Követés")) focus(forester);
                    }
                    ImGui.PopID();
                }
                if (queue.Length > 0) {
                    double wait = l.AverageWait(office, year) * 12;
                    PlainText.Colored(wait >= 2 ? HudTheme.AmberAccent : HudTheme.Muted, $"Sorban {queue.Length} munka · átlagosan {wait:0.#} hónapja vár");
                    foreach (var job in queue.Take(6)) {
                        PlainText.Bullet(job.Describe(l));
                        if (job.Problem != null) { ImGui.SameLine(); PlainText.Colored(HudTheme.AmberAccent, job.Problem); }
                    }
                    if (queue.Length > 6) PlainText.Disabled($"… és még {queue.Length - 6}");
                }
                bool full = !l.CanHire(office);
                ImGui.BeginDisabled(full);
                if (ImGui.SmallButton(full ? "A létszám betelt" : $"Erdész felvétele · {world.Tuning[Tune.ForesterHirePrice]:N0} eFt")) world.QueueHireForester(office.Id);
                ImGui.EndDisabled();
                ImGui.TreePop();
            }
            ImGui.PopID();
        }
    }

    /// <summary>The access line of a compartment sheet, coloured by state.</summary>
    internal static void DrawAccess(SimulationWorld world, ForestCompartment parcel)
    {
        var l = world.Logistics;
        var access = l.AccessOf(parcel);
        if (access.Entrance < 0) {
            HudTheme.IconText(GameIcon.Office, "Nincs út a részlethez · munkát csak út vagy közelítőnyom mellett lehet kiadni", Unreachable);
            return;
        }
        if (!l.SupervisionActive) return;
        var colour = access.Link switch {
            CompartmentLink.Connected => new System.Numerics.Vector4(.55f, .85f, .5f, 1),
            CompartmentLink.TooFar => HudTheme.AmberAccent,
            _ => Unreachable
        };
        HudTheme.IconText(GameIcon.Office, ForestryLogistics.AccessText(access, l), colour);
        int waiting = l.ForesterJobs.Count(j => j.Compartment == parcel.Number) +
            l.Foresters.Count(f => f.Job?.Compartment == parcel.Number);
        if (waiting > 0) PlainText.Disabled($"{waiting} erdészi munka vár vagy folyik ezen a részleten.");
    }
}
