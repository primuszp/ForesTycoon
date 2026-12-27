"""Copies the licensed harvester (processor), forwarder and log stacks (sarangok) and the depot hangar into the content
library's derived folder (FORESTYCOON_CONTENT_DIR), or without one into ForesTycoon/Assets/Licensed (git-ignored).

The purchased models must never be committed (their licence forbids redistribution). Without them the game draws
simple stand-in machines.

Usage (repo root): python tools/install_licensed_machines.py <Logging_Facility_glb/Separate_assets_glb>
"""
import os
import shutil
import sys
from pathlib import Path

if len(sys.argv) != 2:
    raise SystemExit(__doc__)
source = Path(sys.argv[1])
library = os.environ.get('FORESTYCOON_CONTENT_DIR')
dest = Path(library) / 'derived' if library else Path('ForesTycoon/Assets/Licensed')
dest.mkdir(parents=True, exist_ok=True)
# Stacks smallest to largest: the game picks one by the stacked timber volume.
files = [('harvester_vehicle_001.glb', 'harvester.glb'), ('forestry_vehicle_001.glb', 'forwarder.glb'),
         ('logs_012.glb', 'stack-1.glb'), ('logs_002.glb', 'stack-2.glb'), ('logs_001.glb', 'stack-3.glb'),
         ('logs_004.glb', 'stack-4.glb'), ('logs_005.glb', 'stack-5.glb'), ('hangar_001.glb', 'depot.glb'),
         # The crew cabin in the depot yard and the tank car of the chemicals train.
         ('cabin_002.glb', 'cabin_002.glb'), ('tank_001.glb', 'tank_001.glb'), ('tractor_001.glb', 'skidder.glb'),
         # Scenery: the sawmill yard's loader and forklift, and the road builders.
         ('wheeldozer_002.glb', 'wheeldozer_002.glb'), ('forklift_001.glb', 'forklift_001.glb'), ('bulldozer_001.glb', 'bulldozer_001.glb'),
         ('dump_truck_001.glb', 'dump_truck_001.glb'), ('road_cone_001.glb', 'road_cone_001.glb')]
# The editor reads these directly from the purchased library when available.
if not library:
    for name in ('truck_001', 'truck_002', 'truck_003', 'truck_004', 'truck_trailer_001', 'truck_trailer_004', 'log_002', 'cart_001'):
        file = name + '.glb'
        if (source / file).is_file():
            files.append((file, file))
for original, name in files:
    shutil.copyfile(source / original, dest / name)
    print(f'{original} -> {dest / name}')
