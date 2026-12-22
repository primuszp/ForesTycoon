# Rail network: scale, level crossings, junctions

## Intent
City-builder grade road and rail networks. Rails must look in proportion to the
one-lane road, roads and rails must be able to cross safely, and rail must become
a network with branches and crossings that trains actually share.

## Today
- Each `RailLine` owns its own tiles; no tile is shared, joins only at free ends.
- Rails cannot enter road network tiles (planner, checkpoint guard); a tile holds
  either road or rail edges.
- Road is 0.62 tile wide; rail ballast is 0.43 tile, gauge 0.17 tile.

## Goals (in delivery order, each a working state)
1. **Scale** — rail formation (ballast + shoulders) as wide as the road (0.62 tile);
   gauge and rolling stock scale with it.
2. **Level crossing** — rail may cross a road at right angles on a straight road tile.
   The tile shows road surface and rails, barrier arms and red flashing lights on
   both sides. Barrier is down while a train is within 2 tiles; road vehicles stop
   before a lowered barrier. Trains never stop for road traffic.
3. **Network** — a new track may start or end in the middle of an existing track
   (switch) or cross it (diamond). Lines become routes over a shared rail graph:
   each service still runs landing → mill, routed over the graph. Shared track uses
   block reservation: a train only enters a tile/segment not reserved by another
   train, otherwise waits at the switch before it.

## Non-goals
- Signals as player-placed objects, timetables, multi-wagon trains, double track.
- Diagonal level crossings or crossings on road bends/junctions.

## Anti-goals
- Trains colliding or passing through each other on shared track.
- Road vehicles driving through a lowered barrier.
- Breaking existing saves' single-line railways.

## Approaches
- **Shared track with block reservation (picked by the user)** — real network,
  most work: rail graph, routing, reservation/deadlock avoidance.
- Own track per line, crossings only — much smaller, but no branches. Rejected.
- Free-roaming trains without reservation — rejected, collisions.

## Left to the builder
Exact reservation granularity (per tile vs. per segment between switches),
deadlock avoidance on single-track shared segments (reserve whole segment up to
the next switch/terminal), save format extension, visuals of switches/diamonds.
