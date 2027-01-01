using System;
using OpenTK.Mathematics;

namespace ForesTycoon
{
    // A crosscut is identified by its original tree and distance from the butt, in metres.
    // Arrays are replaced on transfer so a published frame never sees half a lift.
    internal readonly record struct CutLog(ulong TreeId, float Start, float Length, TimberGrades Grades)
    {
        internal const float Metres = 5;
        internal float Volume => (float)Grades.Total.Volume;
        // Inventory uses breast-height diameter for grading. A sawn cylinder has the
        // cross-section of the actual merchantable volume, accounting for taper.
        internal float Diameter => Math.Min((float)Math.Clamp(Grades.Total.Girth / Grades.Total.Volume, .05, 1.5),
            MathF.Sqrt(4 * Volume / (MathF.PI * Length)));
        internal float Fraction => Length / Metres;

        internal static void Feed(ref CutLog[] pieces, GroundTimber stem, TimberGrades grades)
        {
            float at = stem.LengthMetres - stem.RemainingMetres;
            float saw = MathF.Round(at / Metres) * Metres;
            if (MathF.Abs(at - saw) < .0001f) at = saw;
            while (grades.Total.Volume > 0) {
                float boundary = (MathF.Floor(at / Metres) + 1) * Metres;
                double amount = Math.Min(grades.Total.Volume, (boundary - at) * stem.VolumePerMetre);
                if (grades.Total.Volume - amount < .000001) amount = grades.Total.Volume;
                float end = Math.Min(stem.LengthMetres, at + (float)amount / stem.VolumePerMetre);
                var part = grades.Share(amount, grades.Total.Volume);
                if (pieces.Length > 0 && pieces[^1] is var last && last.TreeId == stem.Tree.Id &&
                    last.Start + last.Length >= at - .001f && end - last.Start <= Metres + .0001f) {
                    pieces = (CutLog[])pieces.Clone();
                    pieces[^1] = last with { Length = Math.Min(Metres, end - last.Start), Grades = last.Grades + part };
                } else pieces = [..pieces, new(stem.Tree.Id, at, Math.Min(Metres, end - at), part)];
                if (amount >= grades.Total.Volume) break;
                grades -= part;
                at = boundary;
            }
        }

        // Also used for partial withdrawals by trucks, old orders and capacity-limited landings.
        internal static CutLog Take(ref CutLog[] pieces, int index, float amount)
        {
            var log = pieces[index];
            if (amount >= log.Volume) {
                pieces = [..pieces.AsSpan(0, index), ..pieces.AsSpan(index + 1)];
                return log;
            }
            float length = log.Length * (amount / log.Volume);
            var grades = log.Grades.Share(amount, log.Volume);
            pieces = (CutLog[])pieces.Clone();
            pieces[index] = log with { Start = log.Start + length, Length = log.Length - length, Grades = log.Grades - grades };
            return log with { Length = length, Grades = grades };
        }

        internal static float Legacy(float volume, ReadOnlySpan<CutLog> pieces)
        {
            double left = volume;
            foreach (var piece in pieces) left -= piece.Grades.Total.Volume;
            return left < .0001 ? 0 : (float)left;
        }

        internal static CutLog[] Restore(CutLog[] pieces, double volume, double value)
        {
            if (pieces == null) return [];
            TimberGrades sum = default;
            foreach (var log in pieces) {
                CheckpointGuard.Require(log.TreeId != 0 && float.IsFinite(log.Start) && log.Start >= 0 &&
                    log.Length is > 0 and <= Metres + .0001f && log.Volume > 0 && log.Diameter > 0 && log.Grades.Total.Girth > 0, "cut log");
                log.Grades.Validate(volume, value);
                sum += log.Grades;
            }
            sum.Validate(volume, value);
            // Saves from before the crosscut was clamped hold logs that rounding made a hair too long.
            return Array.ConvertAll(pieces, log => log with { Length = Math.Min(Metres, log.Length) });
        }
    }

    // A row retains its support height and width as pieces are added. Replay the same
    // order for drawing, the sweep test and the head, including the next empty seat.
    internal struct LogRack(bool deck, bool processor = false, float legacy = 0)
    {
        private float used, height, bottom = legacy > 0 ? ForwarderLoading.Slot(ForwarderLoading.Count(legacy) - 1, deck).Z + .2f - (deck ? 2 : 0) : 0;
        internal int Bay { get; private set; }

        internal Vector3 Place(CutLog piece)
        {
            float width = processor ? 1.65f : deck ? 2.08f : 2.4f;
            float d = piece.Diameter;
            if (used + d > width) {
                used = 0;
                bottom += height;
                height = 0;
            }
            if (!deck && bottom + d > 1.88f) {
                Bay++;
                used = bottom = height = 0;
            }
            float y = used + (d - width) / 2;
            used += d;
            height = Math.Max(height, d);
            float z = bottom + d / 2;
            if (processor) return new(TimberHandlingPose.CarryCentre, y, z);
            if (deck) return new(-5.9f, y, 2 + z);
            return new(Bay % 2 * 5.4f, Bay / 2 * ForwarderLoading.RowPitch + y - .06f, z);
        }

        internal Vector3 Seat(ReadOnlySpan<CutLog> below, CutLog piece)
        {
            foreach (var other in below) Place(other);
            return Place(piece);
        }
    }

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
        internal const int YardLogs = 63;
        internal static Vector3 Slot(int index, bool cargo, bool yard = false)
        {
            index = Math.Max(0, index);
            int pile = cargo ? 0 : index / 21, row = yard ? 0 : pile / 2;
            // Three bays reach the edge of a plant's plot; what comes on top of them is not shown.
            if (yard) pile = Math.Min(pile, YardLogs / 21 - 1);
            else pile %= 2;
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
            if (!unloading && m.LogCycleDuration == 0 && m.Cargo > .0001f && m.Pieces.Length > 0 &&
                m.Source.Top(m.DestinationGrade) == null) return true; // Legacy bulk slots go below cut logs, never through them.
            if (!unloading && m.LogCycleDuration == 0 && m.Cargo > .0001f && m.Source.Top(m.DestinationGrade) is { } next) {
                var rack = new LogRack(true, legacy: CutLog.Legacy(m.Cargo, m.Pieces));
                if (next.Volume > m.Capacity - m.Cargo || rack.Seat(m.Pieces, next).Z + next.Diameter / 2 > 4.12f) return true;
            }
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
                float amount = unloading ? m.TopVolume :
                    Math.Min(m.Source.Top(m.DestinationGrade)?.Volume ?? TopPiece(m.Source.StoredVolume), Math.Max(0, m.Capacity - m.Cargo));
                amount = Math.Min(amount, (float)m.Rule(unloading ? "unloading.amount" : "loading.amount", dt));
                if (unloading) {
                    m.LogTransferVolume = amount;
                    m.GrapplePiece = m.TakePiece(amount);
                    m.LogTransferValue = m.GrapplePiece?.Grades.Total.Value ?? (m.Cargo > 0 ? m.CargoValue * amount / m.Cargo : 0);
                    m.GrappleGrades = m.GrapplePiece?.Grades ?? m.Grades.Share(amount, m.Cargo);
                    m.Grades -= m.GrappleGrades;
                    m.Cargo = Math.Max(0, m.Cargo - amount); m.CargoValue = Math.Max(0, m.CargoValue - m.LogTransferValue);
                } else {
                    m.PickIndex = m.Source.TopIndex(m.DestinationGrade);
                    (m.LogTransferVolume, m.LogTransferValue) = m.Source.Take(amount, m.DestinationGrade, out m.GrappleGrades, out m.GrapplePiece);
                }
            }
            if (before < m.LogReleasePhase && after >= m.LogReleasePhase)
            {
                if (m.LogTransferVolume > 0) m.LogContacts++;
                if (unloading && freeSpace < m.LogTransferVolume) {
                    float overflow = m.LogTransferVolume - freeSpace;
                    double overflowValue = m.LogTransferValue * overflow / m.LogTransferVolume;
                    var returned = m.GrappleGrades.Share(overflow, m.LogTransferVolume);
                    if (m.GrapplePiece is { } held) {
                        CutLog[] split = [held];
                        m.GrapplePiece = CutLog.Take(ref split, 0, freeSpace);
                        m.Pieces = [..m.Pieces, ..split];
                    }
                    m.Grades += returned; m.GrappleGrades -= returned;
                    m.Cargo += overflow; m.CargoValue += overflowValue;
                    m.LogTransferVolume = freeSpace; m.LogTransferValue -= overflowValue;
                }
                if (unloading) receive(m.LogTransferVolume, m.LogTransferValue);
                else {
                    if (m.GrapplePiece is { } picked) m.Pieces = [..m.Pieces, picked];
                    m.Grades += m.GrappleGrades; m.Cargo += m.LogTransferVolume; m.CargoValue += m.LogTransferValue;
                }
                m.BundleOnGround = m.Skidder && unloading && m.Cargo > .0001f;
                m.GrapplePiece = null; m.GrappleGrades = default; m.LogTransferVolume = 0; m.LogTransferValue = 0;
            }
            if (after < 1) return false;
            m.WorkTime = 0; m.LogCycleDuration = 0;
            if (unloading) return m.Cargo <= .0001f;
            // Capacity and source exhaustion complete the bounded transfer primitive; discretionary departure is authored.
            return m.Cargo >= m.Capacity - .0001f || m.Source.Available(m.DestinationGrade) <= .0001f || m.Rule("loading.depart", dt) >= .5;
        }
        // Fit to the inner edges of the original claws, 0.60 m below their common pin.
        // At rest the two tines cradle a log about 40 cm across.
        internal static float ClosedJaw(float diameter) => Math.Clamp(diameter < .4f
            ? (diameter - .4f) * 2.1f : (diameter - .4f) * .97f, -.5f, .57f);

        /// <param name="over">Height of the wood that lies between the machine and the stem.</param>
        internal static Vector3 Target(Vector3 pick, Vector3 drop, float phase, out float jaw,
            Vector3 pickUp = default, Vector3 dropUp = default, bool skidder = false, float diameter = .4f, float over = 0)
        {
            float Ease(float start, float end) => TimberHandlingPose.Ease((phase - start) / (end - start));
            const float open = .69f;
            float close = Ease(.25f, .32f) - Ease(.71f, .77f);
            jaw = open + (ClosedJaw(diameter) - open) * close;
            // Keep the butt low on the tractor. Only the forwarder has stakes to clear. The tail hangs half a metre below the middle
            // of the stem and still has to pass over the other stems of its row.
            float high = skidder ? Math.Max(1.35f, Math.Max(over, Math.Max(pick.Z, drop.Z)) + 1.1f) : 4.45f;
            Vector3 Above(Vector3 at, Vector3 up) {
                if (up.Z < .5f) up = Vector3.UnitZ;
                return at + up * (Math.Max(high - at.Z, .6f) / up.Z);
            }
            Vector3 a = Above(pick, pickUp), b = Above(drop, dropUp);
            var home = skidder ? new Vector3(-5.9f, 0, 1.4f) : new Vector3(-4, 0, 4.45f);
            if (phase < .15f) return Vector3.Lerp(home, a, Ease(0, .15f));
            if (phase < .25f) return Vector3.Lerp(a, pick, Ease(.15f, .25f));
            if (phase <= .32f) return pick;
            if (phase < .44f) return Vector3.Lerp(pick, a, Ease(.32f, .44f));
            if (phase < .58f) return Vector3.Lerp(a, b, Ease(.44f, .58f));
            if (phase < .71f) return Vector3.Lerp(b, drop, Ease(.58f, .71f));
            if (phase <= .77f) return drop;
            if (phase < .89f) return Vector3.Lerp(drop, b, Ease(.77f, .89f));
            return Vector3.Lerp(b, home, Ease(.89f, 1));
        }
    }
}
