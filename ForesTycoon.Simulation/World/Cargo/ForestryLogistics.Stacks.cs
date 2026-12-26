using System;
using System.Collections.Generic;
using System.Linq;

namespace ForesTycoon
{
    /// <summary>
    /// A stack (sarang) of round logs on a tile the player chose: where the processor carries what it fells, and the
    /// source or destination of forwarder and truck orders. It knows its volume and the value of the wood in it.
    /// </summary>
    internal sealed class TimberStack
    {
        internal int Id;
        internal int Tile;
        // Keep sub-step withdrawals precise even when the landing holds thousands of cubic metres.
        internal double StoredVolume;
        internal float Volume { get => (float)StoredVolume; set => StoredVolume = value; }
        // Zero denotes an unrestricted legacy landing. The operating limit controls incoming vehicle deliveries.
        internal int Capacity;
        internal TimberGrades Grades;
        internal float FreeSpace => Capacity == 0 ? float.PositiveInfinity : Math.Max(0, Capacity - Volume);
        /// <summary>Sawmill value of the wood in the stack, thousand forints.</summary>
        internal double Value;
        internal double UnitValue => Volume > 1e-6f ? Value / Volume : 0;

        internal CutLog[] Pieces = [];
        internal CutLog? LastPiece => Pieces.Length > 0 ? Pieces[^1] : null;
        internal int TopIndex(ForestIndustry? kind) => kind == null ? Pieces.Length - 1 :
            Array.FindLastIndex(Pieces, p => p.Grades.Select(kind).Total.Volume > 0);
        internal CutLog? Top(ForestIndustry? kind) => TopIndex(kind) is >= 0 and var i ? Pieces[i] : null;

        internal (OpenTK.Mathematics.Vector3 Slot, int Index) Seat(CutLog piece, int index = -1)
        {
            var rack = new LogRack(false, legacy: CutLog.Legacy(Volume, Pieces));
            var slot = rack.Seat(Pieces.AsSpan(0, index < 0 ? Pieces.Length : Math.Min(index, Pieces.Length)), piece);
            return (slot, rack.Bay * 21);
        }

        internal void Add(float volume, double value, TimberGrades grades = default, CutLog? piece = null)
        {
            StoredVolume += volume;
            Value += value;
            Grades += grades;
            if (piece is { } log) Pieces = [..Pieces, log];
        }

        /// <summary>Takes up to <paramref name="request"/> m³ with its share of the value.</summary>
        internal (float Volume, double Value) Take(float request)
        {
            return Take(request, null, out _);
        }

        internal float Available(ForestIndustry? kind) => kind == null ? Volume :
            Math.Clamp((float)(Volume - Grades.Total.Volume + Grades.Select(kind).Total.Volume), 0, Volume);

        internal (float Volume, double Value) Take(float request, ForestIndustry? kind, out TimberGrades moved)
        {
            return Take(request, kind, out moved, out _);
        }

        internal (float Volume, double Value) Take(float request, ForestIndustry? kind, out TimberGrades moved, out CutLog? picked)
        {
            picked = null;
            moved = default;
            float total = 0;
            double price = 0;
            while (request > 0 && TopIndex(kind) is >= 0 and var index) {
                float amount = Math.Min(request, Pieces[index].Volume);
                if (amount <= 0) break;
                var log = CutLog.Take(ref Pieces, index, amount);
                picked = log;
                moved += log.Grades;
                Grades -= log.Grades;
                total += amount;
                price += log.Grades.Total.Value;
                StoredVolume = Math.Max(0, StoredVolume - amount);
                Value = Math.Max(0, Value - log.Grades.Total.Value);
                request -= amount;
            }
            // The final physical log can exhaust the order before the bulk
            // withdrawal below. Discard round-off in the now empty inventory.
            if (StoredVolume == 0) { Grades = default; Value = 0; return (total, price); }
            var eligible = Grades.Select(kind);
            float available = Available(kind);
            float take = Math.Clamp(request, 0, available);
            if (take == 0) return (total, price);
            var share = eligible.Share(take, available);
            moved += share;
            double availableValue = Math.Clamp(Value - Grades.Total.Value + eligible.Total.Value, 0, Value);
            double value = take >= available ? availableValue : availableValue * take / available;
            Grades -= share;
            StoredVolume = take >= Volume ? 0 : StoredVolume - take;
            Value -= value;
            if (Volume <= 0) { Grades = default; Value = 0; }
            return (total + take, price + value);
        }
    }

    internal sealed partial class ForestryLogistics
    {
        internal readonly List<TimberStack> Stacks = new();
        private int nextStackId = 1;
        /// <summary>Money earned at the sawmills, thousand forints.</summary>
        internal double Income;
        /// <summary>Running costs of the fleet (fuel, repairs, service), thousand forints.</summary>
        internal double RunningCosts;
        /// <summary>Diesel price, thousand forints per litre.</summary>
        internal const double DieselPrice = 0.62;

        /// <summary>Sawmill price of round wood by species, thousand forints per m³.</summary>
        internal static double TimberPrice(ForestSpecies species) => ForestSpeciesBook.TimberPrice(species) ?? BuiltinTimberPrice(species);
        internal static double BuiltinTimberPrice(ForestSpecies species) => species switch
        {
            ForestSpecies.Oak => 55, ForestSpecies.SessileOak => 50, ForestSpecies.TurkeyOak => 28,
            ForestSpecies.Ash => 40, ForestSpecies.Maple => 38, ForestSpecies.Beech => 35,
            ForestSpecies.Larch => 34, ForestSpecies.Spruce => 32, ForestSpecies.Fir => 30, ForestSpecies.Pine => 28,
            ForestSpecies.Birch => 22,
            _ => 8
        };

        internal TimberStack StackAt(int tile) => Stacks.Find(s => s.Tile == tile);

        /// <summary>A stack stands on open ground beside the network (or on a trail): not on a road, building, water or felling.</summary>
        internal bool CanPlaceStack(int tile) => CanPlaceStack(tile, false);

        /// <summary>A stack a truck reaches by road: an upper landing. Beside a trail only it is a forest pile, the forwarder's to clear.</summary>
        internal bool IsRoadLanding(int tile) => terrain.FindNetworkDocks([tile]).Exists(terrain.IsRoadTile);
        /// <summary>A stack only a trail reaches: the forwarder's to clear, dear for a truck.</summary>
        internal bool IsForestPile(TimberStack stack) => terrain.HasNetworkDock(stack.Tile) && !IsRoadLanding(stack.Tile);
        internal string StackName(TimberStack stack) => IsRoadLanding(stack.Tile) ? $"felső rakodó #{stack.Id}"
            : IsForestPile(stack) ? $"erdei rakás #{stack.Id}" : $"sarang #{stack.Id}";
        internal bool CanPlaceStack(int tile, bool railAccess)
        {
            if (!terrain.IsValidTileId(tile) || terrain.IsNetworkTile(tile) || terrain.IsBuildingTile(tile) || forest.HasPhysicalObjects(tile) || terrain.HasMobileObject(tile)) return false;
            // A rail station's adjacent track end stands in for the road or trail.
            return terrain.CanCarrySkidTrail(tile) && (railAccess || terrain.HasNetworkDock(tile));
        }

        /// <summary>Marks a stack site (Sarang tool). The processor carries its logs to the nearest one.</summary>
        internal bool PlaceStack(int tile, bool railAccess = false)
        {
            if (StackAt(tile) != null) { Status = "Itt már van sarang."; return false; }
            if (!CanPlaceStack(tile, railAccess)) { Status = "A sarang nyom vagy út mellé, szabad talajra kerülhet."; return false; }
            Stacks.Add(new TimberStack { Id = nextStackId++, Tile = tile });
            InvalidateOrderPreviews();
            Status = "Sarang helye kijelölve.";
            return true;
        }

        /// <summary>Removes an empty stack site nobody is working with.</summary>
        internal bool RemoveStack(int tile)
        {
            var stack = StackAt(tile);
            if (stack == null) return false;
            if (stack.Volume > 0f) { Status = "Teli sarangot nem lehet törölni: előbb szállítsd el a fát."; return false; }
            if (AllTracks.Any(line => line.From == tile)) { Status = "Ez a rakodó egy kisvasút végállomása."; return false; }
            if (Machines.Exists(m => m.Source == stack || m.Target == stack || m.Working && m.Destination == tile) || Trucks.Exists(t => t.Source == stack || t.Target == stack))
            { Status = "Ezzel a saranggal egy jármű dolgozik."; return false; }
            Stacks.Remove(stack);
            InvalidateOrderPreviews();
            return true;
        }

        /// <summary>What a mill that buys timber takes in a year at full price; null for a plant that works for the estate.</summary>
        internal double? YearlyDemand(Sawmill mill) => mill.Kind == ForestIndustry.PaperMill || mill.Works != null || mill.Trades ? null
            : Gameplay.Evaluate("industry.demand", mill.Kind == ForestIndustry.PowerPlant ? 1 : 0);

        /// <summary>
        /// Wood arriving at a destination tile: at a sawmill it is sold, elsewhere it goes on (or starts) the stack there.
        /// Returns what the delivery is worth to its carrier: the sale, the wood's value at the estate's own plant, nothing at a stack.
        /// </summary>
        private double Receive(int tile, float volume, double value, TimberGrades grades = default, CutLog? piece = null)
        {
            if (volume <= 0) return 0;
            foreach (var mill in Mills)
                if (Array.IndexOf(mill.Footprint, tile) >= 0 || mill.TileId == tile)
                {
                    if (grades.Total.MeanDiameter is > 0 and var d)
                        mill.LogDiameter = mill.LogDiameter > 0 ? (float)((mill.LogDiameter * mill.Stock + d * volume) / (mill.Stock + volume)) : d;
                    mill.Received += volume;
                    mill.Stock += volume;
                    // Pulpwood transferred into our own production earns revenue when the paper is delivered.
                    double earned = value;
                    if (YearlyDemand(mill) is double demand)
                        Income += earned = Gameplay.Evaluate("economy.sale", value, Tuning[Tune.TimberPriceFactor], volume,
                            Math.Clamp((mill.YearReceived + volume - demand) / volume, 0, 1));
                    mill.YearReceived += volume;
                    Vehicles?.ReceiveAtMill(volume);
                    return earned;
                }
            var stack = StackAt(tile);
            if (stack == null) { stack = new TimberStack { Id = nextStackId++, Tile = tile }; Stacks.Add(stack); InvalidateOrderPreviews(); }
            stack.Add(volume, value, grades, piece);
            return 0;
        }

        internal Sawmill MillAt(int tile) => Mills.Find(m => Array.IndexOf(m.Footprint, tile) >= 0);

        // A null machine kind denotes the road truck. The observer receives the actual booked amount.
        internal event Action<ForestMachineKind?, double> FleetCostBooked;
        private void BookFleetCost(ForestMachineKind? kind, double cost)
        {
            RunningCosts += cost;
            if (cost != 0) FleetCostBooked?.Invoke(kind, cost);
        }
        /// <summary>A forest machine's running cost: the company pays it, and the machine's own yearly account shows it.</summary>
        private void MachineCost(ForestMachine machine, double cost)
        {
            BookFleetCost(machine.Kind, cost);
            machine.Ledger.Cost += cost;
        }
    }
}
