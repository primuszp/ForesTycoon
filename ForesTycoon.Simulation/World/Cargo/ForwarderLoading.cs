using System;
using OpenTK.Mathematics;

namespace ForesTycoon
{
    // One physical log_001: five metres long, forty centimetres in diameter.
    internal static class ForwarderLoading
    {
        internal const float LogVolume = MathF.PI * .2f * .2f * 5;
        internal const float RowPitch = 2.6f;
        internal const double Grip = .32, Release = .77;
        internal static int Count(float volume) => volume <= .0001f ? 0 : (int)Math.Ceiling((volume - .00001f) / LogVolume);
        // Round only the top piece, not the combined volume of all the logs below it.
        internal static float TopPiece(double volume) =>
            (float)Math.Clamp(volume - Math.Max(0, Count((float)volume) - 1) * (double)LogVolume, 0, LogVolume);
        internal static float LogFraction(float volume, int index) =>
            Math.Clamp(volume / LogVolume - index, 0, 1);
        /// <summary>Place of a log on the deck or in a pile. A roadside stack fills its own landing: two bays along the road, then
        /// further rows away from it (+Y); the long pile of a mill <paramref name="yard"/> only grows along.</summary>
        internal static Vector3 Slot(int index, bool cargo, bool yard = false)
        {
            index = Math.Max(0, index);
            int pile = cargo ? 0 : index / 21, row = yard ? 0 : pile / 2;
            if (!yard) pile %= 2;
            if (!cargo) index %= 21;
            int layer = 0, width = cargo ? 5 : 6;
            while (index >= width) { index -= width; layer++; width = cargo ? (layer % 2 == 0 ? 5 : 4) : Math.Max(1, 6 - layer); }
            return new Vector3(cargo ? -5.9f : pile * 5.4f, row * RowPitch - .06f + (index - (width - 1) * .5f) * .4f,
                (cargo ? 2.2f : .2f) + layer * .2f * MathF.Sqrt(3));
        }
        internal static double Duration(ForestMachine m) => m.LogCycleDuration > 0 ? m.LogCycleDuration : m.Rule("loading.cycleSeconds");
        internal static double Phase(ForestMachine m, double? workTime = null) => Math.Clamp((workTime ?? m.WorkTime) / Duration(m), 0, 1);
        internal static float AnimationPhase(ForestMachine m, double? workTime = null) =>
            AnimationPhase(Phase(m, workTime), m.LogGripPhase, m.LogReleasePhase);

        internal static float AnimationPhase(double phase, double grip, double release)
        {
            return (float)(phase <= grip ? phase / grip * Grip : phase <= release ? Grip + (phase - grip) / (release - grip) * (Release - Grip)
                : Release + (phase - release) / (1 - release) * (1 - Release));
        }

        // Reserve at grasp, deliver at release; volume and value in the grapple are part of the save state.
        internal static bool Step(ForestMachine m, double dt, Action<float, double> receive, float freeSpace = float.PositiveInfinity)
        {
            bool unloading = m.State == ForestMachineState.Unloading;
            if (!unloading && m.WorkTime == 0 && m.LogTransferVolume == 0 && m.Rule("loading.depart", dt) >= .5) return true;
            if (m.LogCycleDuration == 0) {
                m.LogCycleDuration = m.Rule("loading.cycleSeconds", dt) * (m.TuningSource?.OutdoorWorkTimeFactor(m.Tile) ?? 1); m.WorkTime = 0;
                m.LogGripPhase = m.Rule("loading.gripPhase", dt);
                m.LogReleasePhase = Math.Max(m.LogGripPhase + .01, m.Rule("loading.releasePhase", dt));
            }
            if (m.WorkTime == 0 && (unloading ? m.Cargo <= .0001f : m.Source.Available(m.DestinationGrade) <= .0001f || m.Cargo >= m.Capacity - .0001f)) return true;
            if (m.TuningSource != null && !m.TuningSource.CanMoveTimber(m, dt)) return false;
            double before = Phase(m);
            m.WorkTime = Math.Min(m.LogCycleDuration, m.WorkTime + dt);
            if (m.LogCycleDuration - m.WorkTime < .000001) m.WorkTime = m.LogCycleDuration;
            double after = Phase(m);
            if (before < m.LogGripPhase && after >= m.LogGripPhase)
            {
                float amount = unloading ? TopPiece(m.Cargo) :
                    Math.Min(TopPiece(m.Source.StoredVolume), Math.Max(0, m.Capacity - m.Cargo));
                amount = Math.Min(amount, (float)m.Rule(unloading ? "unloading.amount" : "loading.amount", dt));
                if (unloading) {
                    m.LogTransferVolume = amount; m.LogTransferValue = m.Cargo > 0 ? m.CargoValue * amount / m.Cargo : 0;
                    m.GrappleGrades = m.Grades.Share(amount, m.Cargo);
                    m.Grades -= m.GrappleGrades;
                    m.Cargo -= amount; m.CargoValue -= m.LogTransferValue;
                } else (m.LogTransferVolume, m.LogTransferValue) = m.Source.Take(amount, m.DestinationGrade, out m.GrappleGrades);
            }
            if (before < m.LogReleasePhase && after >= m.LogReleasePhase)
            {
                if (m.LogTransferVolume > 0) m.LogContacts++;
                if (unloading && freeSpace < m.LogTransferVolume) {
                    float overflow = m.LogTransferVolume - freeSpace;
                    double overflowValue = m.LogTransferValue * overflow / m.LogTransferVolume;
                    var returned = m.GrappleGrades.Share(overflow, m.LogTransferVolume);
                    m.Grades += returned; m.GrappleGrades -= returned;
                    m.Cargo += overflow; m.CargoValue += overflowValue;
                    m.LogTransferVolume = freeSpace; m.LogTransferValue -= overflowValue;
                }
                if (unloading) receive(m.LogTransferVolume, m.LogTransferValue);
                else { m.Grades += m.GrappleGrades; m.Cargo += m.LogTransferVolume; m.CargoValue += m.LogTransferValue; }
                m.GrappleGrades = default; m.LogTransferVolume = 0; m.LogTransferValue = 0;
            }
            if (after < 1) return false;
            m.WorkTime = 0; m.LogCycleDuration = 0;
            if (unloading) return m.Cargo <= .0001f;
            // Capacity and source exhaustion complete the bounded transfer primitive; discretionary departure is authored.
            return m.Cargo >= m.Capacity - .0001f || m.Source.Available(m.DestinationGrade) <= .0001f || m.Rule("loading.depart", dt) >= .5;
        }
        internal static Vector3 Target(Vector3 pick, Vector3 drop, float phase, out float jaw, Vector3 pickUp = default, Vector3 dropUp = default)
        {
            Vector3 home = new(-4, 0, 4.45f);
            static Vector3 High(Vector3 at, Vector3 up) {
                if (up.Z < .5f) up = Vector3.UnitZ;
                return at + up * (Math.Max(4.45f - at.Z, 1) / up.Z);
            }
            Vector3 highPick = High(pick, pickUp), highDrop = High(drop, dropUp);
            float[] times = { 0, .15f, .27f, .32f, .44f, .58f, .71f, .77f, .89f, 1 };
            Vector3[] points = { home, highPick, pick, pick, highPick, highDrop, drop, drop, highDrop, home };
            float[] jaws = { 35, 35, 35, 4, 4, 4, 4, 35, 35, 35 };
            int i = 0; while (i < times.Length-2 && phase > times[i+1]) i++;
            float t = Math.Clamp((phase-times[i])/(times[i+1]-times[i]),0,1); t=t*t*(3-2*t);
            jaw = MathHelper.DegreesToRadians(jaws[i]+(jaws[i+1]-jaws[i])*t);
            return Vector3.Lerp(points[i], points[i+1], t);
        }
    }
}
