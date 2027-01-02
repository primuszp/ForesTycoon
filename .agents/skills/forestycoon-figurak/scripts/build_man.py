"""Builds the body of one of the game's people on the skeleton of an opened figure, in place of the body it has, and saves the file.
The look is that of docs/figurak/: faceted, flat-shaded figures of a model railway, six or seven heads tall, with no eyes or mouth.
Clips and bones are not touched. Every piece is a closed shape that turns at its joint, and clothes are colours of the surface, not a
second layer, so nothing can show through in any pose. All people share the body; LOOKS says what each wears.

    blender -b man.blend --python-exit-code 1 --python build_man.py -- choker|faller [new.blend]
"""
import math, random, sys
from pathlib import Path
import bmesh, bpy
import numpy as np
from mathutils import Vector
from mathutils.bvhtree import BVHTree
sys.path.insert(0, str(Path(__file__).parent))
from figure import parts

LOOKS = {
    'choker': dict(body='#f2b81f', yoke='#f2b81f', band='#f3e8d0', zip='#3a3a3c', neck='#2f4a60', collar='#2f4a60', sleeve='#2f4a60', over='#2f4a60', forearm='#8f5833', glove='#33343b', gauntlet='#33343b',
                   trousers='#303349', shin='#303349', cuff='#3b3f58', boot='#40362f', sole='#2b2522', skin='#8f5833', beard='#8f5833', hair='#2a2322', helmet='#f5bb22', rim='#dda21a'),
    'faller': dict(body='#3b5036', yoke='#f06c16', band='#3b5036', zip='#2f4230', neck='#3b3b3a', collar='#2f4230', sleeve='#3b5036', over='#f06c16', forearm='#3b5036', glove='#c98f42', gauntlet='#d39c50',
                   trousers='#534b47', shin='#f06c16', cuff='#5f5651', boot='#403834', sole='#2b2624', skin='#e2a36c', beard='#87461f', hair='#7a3f1e', helmet='#f06c16', rim='#d95c0e',
                   muff='#4b4747', frame='#35312f', net='#c4b9ac', saw='#f06c16', grip='#35312f', bar='#9a9b9c'),
}
SHADE, REACH = .62, .14   # how dark the hollows are painted; how near a surface has to be to shade another, metres
role, *target = sys.argv[sys.argv.index('--') + 1:]; COLOURS = LOOKS[role]; NAMES = list(COLOURS); COLUMN, TALL = 8, 32; FALLER = role == 'faller'
rig, old = parts(); H = {b.name: b.head_local.copy() for b in rig.data.bones}; random.seed(7)
DROP = H['armL'].z - 1.48   # the sizes below are those of the choker's skeleton
V, W, F = [], [], []   # points, their bones, (corners, colour)

def point(p, w): V.append(Vector(p)); W.append(w); return len(V) - 1
def mixed(a, b, t): return {k: a.get(k, 0) * (1 - t) + b.get(k, 0) * t for k in {*a, *b}}
def ramp(x, a, b): return max(0., min(1., (x - a) / (b - a)))
def skin(rings, colour, ends=(True, True)):
    """Joins rings of points into a surface and closes its ends. colour: a name, or a function of ring and column."""
    n = len(rings[0]); paint = colour if callable(colour) else lambda j, k: colour
    for j in range(len(rings) - 1):
        for k in range(n): a, b = rings[j], rings[j + 1]; l = (k + 1) % n; F.append(((a[k], a[l], b[l], b[k]), paint(j, k)))
    if ends[0]: F.append((tuple(rings[0][::-1]), paint(0, 0)))
    if ends[1]: F.append((tuple(rings[-1]), paint(len(rings) - 2, 0)))
def tube(path, colour, n=6, across=Vector((0, 1, 0)), ends=(True, True), turn=.5):
    """path: (centre, radius or (radius, radius), bones); the rings stand square to the path. turn: .5 puts a flat side to the front."""
    rings, at = [], [Vector(p[0]) for p in path]
    for i, (c, r, w) in enumerate(path):
        d = (at[min(i + 1, len(at) - 1)] - at[max(i - 1, 0)]).normalized(); v = (across - d * across.dot(d)).normalized(); u = v.cross(d); ru, rv = r if isinstance(r, tuple) else (r, r)
        rings.append([point(at[i] + u * ru * math.cos(t) + v * rv * math.sin(t), w(math.sin(t)) if callable(w) else w) for k in range(n) for t in (math.tau * (k + turn) / n,)])
    skin(rings, colour, ends)
def half(rows, bones, colour, ends=(True, True)):
    """A shape the same on both sides. rows: the points of its left half from front to back; those with y = 0 are shared."""
    rings = []
    for row in rows:
        left = [Vector(p) for p in row]; right = [Vector((p.x, -p.y, p.z)) for p in reversed(left) if p.y]
        rings.append([point(p, bones(p) if callable(bones) else bones) for p in left + right])
    skin(rings, colour, ends)
def slab(outline, y0, y1, bones, colour):
    """A flat piece: its outline in x and z, from y0 to y1."""
    skin([[point((x, y, z), bones) for x, z in outline] for y in (y0, y1)], colour)
up = Vector((0, 0, 1))

# ---- torso: (height, front, back, half width, half the opening in front); a column for the zip and the neck of the shirt
def trunk(p):
    z = p.z - DROP; low = mixed({'hips': 1}, {'spine': 1}, ramp(z, 1.0, 1.14)); w = mixed(low, {'chest': 1}, ramp(z, 1.14, 1.30)); s = 'L' if p.y > 0 else 'R'
    return mixed(w, {'clav' + s: 1}, .5 * ramp(abs(p.y), .09, .17) * ramp(z, 1.38, 1.46))
ROWS = {'choker': [(.930, .140, -.134, .220, .007), (1.065, .126, -.118, .186, .007), (1.140, .128, -.118, .186, .007), (1.235, .138, -.120, .194, .007), (1.345, .150, -.126, .208, .042), (1.455, .134, -.126, .212, .072), (1.530, .092, -.104, .150, .076), (1.575, .060, -.064, .084, .052)],
        'faller': [(.930, .146, -.138, .226, .016), (1.040, .134, -.126, .200, .016), (1.180, .140, -.126, .204, .016), (1.315, .156, -.132, .222, .016), (1.455, .140, -.132, .222, .018), (1.532, .096, -.108, .158, .022), (1.575, .062, -.066, .088, .030)]}[role]
def torso(j, k):
    if k == 8: return 'zip' if FALLER or j < 3 else 'neck' if j < 5 else 'skin'   # between the two front edges
    if FALLER: return 'yoke' if j >= 3 else 'body'
    return 'band' if j == 1 else 'collar' if j == 6 else 'body'
half([[(f, o, z + DROP), (f * .90, max(.64 * w, o + .012), z + DROP), (.012, w, z + DROP), (b * .90, .64 * w, z + DROP), (b, 0, z + DROP)] for z, f, b, w, o in ROWS], trunk, torso)
neck = lambda p: mixed({'chest': 1}, {'neck': 1}, .6 * ramp(p.z - DROP, 1.56, 1.64)); high = .018 if FALLER else 0
half([[(x, .020 if i == 0 else y, z + DROP + dz) for i, (x, y, dz) in enumerate(((.076 * r + .016, .02, low), (.052 * r + .012, .058 * r, low * .5), (-.016, .078 * r, 0), (-.060 * r, .046 * r, .006)))]
      for z, r, low in ((1.545, 1.16, -.012 if FALLER else -.030), (1.612 + high, 1.04 if FALLER else 1.14, -.026 if FALLER else -.052), (1.606 + high, .84, -.026 if FALLER else -.050))], neck, 'collar')
tube([((.018, 0, 1.55 + DROP), .050, {'neck': 1}), ((.036, 0, 1.70 + DROP), .052, mixed({'neck': 1}, {'head': 1}, .5))], 'skin', 6, ends=(False, False))
half([[(f, y * .6, z + DROP), (.0, y, z + DROP), (b, y * .6, z + DROP)] for z, f, b, y in ((.872, .060, -.060, .080), (.925, .110, -.098, .172), (1.04, .104, -.092, .160))], {'hips': 1}, 'trousers')

# ---- head: a front edge, cheeks, sides and a flat back; sizes before HEAD_SIZE
HEAD, VISOR, first, HEAD_SIZE, X = {'head': 1}, {'visor': 1}, len(V), 1.16, .040
CHIN = .012 if FALLER else 0
def face(j, k):
    back = k in (2, 3, 4)   # of the seven columns
    if back and j >= (1 if FALLER else 2): return 'hair'
    return 'beard' if FALLER and j <= 2 else 'skin'
half([[(X + f, 0, z), (X + a, ay, z), (X + b, by, z), (X + d, dy, z)] for z, f, a, ay, b, by, d, dy in (
    (1.668 - CHIN, .074 + CHIN, .064 + CHIN, .030 + CHIN * .6, .018, .046 + CHIN * .6, -.026, .036), (1.694, .090 + CHIN, .078 + CHIN, .042 + CHIN * .5, .012, .066 + CHIN * .5, -.050, .046), (1.728, .093 + CHIN, .077 + CHIN * .8, .052, .006, .076, -.072, .054),
    (1.748, .092, .074, .054, .005, .078, -.080, .056), (1.806, .092, .078, .056, .004, .080, -.092, .058), (1.872, .086, .074, .054, .004, .078, -.090, .056))], HEAD, face)
def nose(*ps): i = [point((X + x, y, z), HEAD) for x, y, z in ps]; [F.append((c, 'skin')) for c in ((i[0], i[2], i[1]), (i[0], i[1], i[3]), (i[1], i[2], i[3]), (i[0], i[3], i[2]))]
nose((.088, 0, 1.806), (.119, 0, 1.764), (.084, .017, 1.752), (.084, -.017, 1.752))
if not FALLER:
    for s in (1, -1): half_ear = [(X - .018, 1.800), (X + .010, 1.804), (X + .008, 1.752), (X - .008, 1.748)]; slab(half_ear, s * .070, s * .091, HEAD, 'skin')
# the helmet: a rim with a peak, and a crown in three steps
def cap(z, f, b, w, peak=0., dip=0.): return [(X + f + peak, 0, z - dip), (X + f * .80 + peak * .75, w * .56, z - dip * .7), (X + .004, w, z), (X + b * .80, w * .66, z), (X + b, 0, z)]
half([cap(1.832, .090, -.096, .080), cap(1.824, .128, -.134, .112, .034, .008), cap(1.838, .128, -.134, .112, .034, .008), cap(1.843, .114, -.122, .102), cap(1.892, .106, -.114, .094), cap(1.930, .070, -.076, .062)], HEAD,
     lambda j, k: 'rim' if j < 2 else 'helmet')
slab([(X + .108, 1.884), (X + .066, 1.934), (X, 1.944), (X - .072, 1.934), (X - .116, 1.884)], -.016, .016, HEAD, 'helmet')
if FALLER:
    for s in (1, -1):
        muff = [(X + .006 + .042 * math.cos(a), 1.776 + .050 * math.sin(a)) for a in (math.tau * (k + .5) / 6 for k in range(6))]
        slab(muff, s * .076, s * .122, HEAD, 'muff'); slab([(X - .010, 1.80), (X + .022, 1.80), (X + .018, 1.872), (X - .006, 1.872)], s * .092, s * .116, HEAD, 'frame')
    # the net hangs before the face at rest; the clips swing it up when there is nothing to cut
    bend = [(.040, .118), (.062, .110), (.136, .040), (.136, -.040), (.062, -.110), (.040, -.118)]
    for out, flip in ((0, 1), (-.007, -1)):
        grid = [[point((X + x * (1 + out * 6) + lean, y * (1 + out * 6), z), VISOR) for x, y in bend] for z, lean in ((1.806, 0), (1.786, .004), (1.680, .010), (1.660, .010))]
        for j in range(3):
            for k in range(5): a, b, c, d = grid[j][k], grid[j][k + 1], grid[j + 1][k + 1], grid[j + 1][k]; F.append(((a, b, c, d)[::flip], 'net' if j == 1 and 0 < k < 4 else 'frame'))
pivot = Vector((H['neck'].x, 0, 1.668))   # down onto the collar: the bones were set for a taller neck
for i in range(first, len(V)): V[i] = pivot + (V[i] - pivot) * HEAD_SIZE + Vector((.0, 0, DROP - .038))

# ---- arms and legs: half-turning helper bones in the bends
for s in 'LR':
    side = 1 if s == 'L' else -1; arm, fore, hand = H['arm' + s], H['fore' + s], H['hand' + s]; A, E, B = {'arm' + s: 1}, {'elbow' + s: 1}, {'fore' + s: 1}
    u, v = (fore - arm).normalized(), (hand - fore).normalized(); inward = Vector((0, -side * .014, 0)); at = lambda t: fore.lerp(hand, t)
    if FALLER:   # an orange half sleeve over the green one
        tube([(arm - u * .050 + inward, .044, A), (arm - u * .014 + inward, .080, A), (arm.lerp(fore, .28) + inward * .6, .083, A), (arm.lerp(fore, .56), .086, A), (arm.lerp(fore, .57), .060, A)], 'over', ends=(True, False))
        tube([(arm.lerp(fore, .50), .058, A), (fore - u * .045, .063, A), (fore, .063, E), (fore + v * .045, .066, B), (at(.50), .060, B), (at(.84), .050, B)], 'sleeve', ends=(False, False))
        gauntlet = [(at(.70), .040, B), (at(.71), .066, B), (at(.92), .054, B)]
    else:        # sleeves rolled up over bare forearms
        tube([(arm - u * .050 + inward, .040, A), (arm - u * .014 + inward, .074, A), (arm.lerp(fore, .32) + inward * .6, .074, A), (arm.lerp(fore, .70), .064, A), (fore - u * .030, .062, A), (fore, .061, E), (fore + v * .040, .064, B), (at(.34), .060, B)], 'sleeve', ends=(True, False))
        tube([(at(.30), .050, B), (at(.31), .072, B), (at(.50), .070, B), (at(.51), .046, B)], 'collar', ends=(False, False)); tube([(at(.45), .046, B), (at(.90), .037, B)], 'forearm', ends=(False, False))
        gauntlet = [(at(.80), .034, B), (at(.81), .053, B), (at(.93), .045, B)]
    thumb, fin, idx = ([H[f'{f}{i}{s}'] for i in (1, 2, 3)] for f in ('thb', 'fin', 'idx')); mid = [(a + b) / 2 for a, b in zip(fin, idx)]
    wide = (idx[0] - fin[0]).normalized(); G = {'hand' + s: 1}; tip = mid[2] + (mid[2] - mid[1]).normalized() * .034
    def finger(i): return lambda y: {f'{"idx" if y > 0 else "fin"}{i}{s}': 1}
    tube(gauntlet + [(hand, .042, {'wrist' + s: 1})], 'gauntlet', 6, wide, (False, False))
    tube([(hand - v * .012, (.034, .040), {'wrist' + s: 1}), (hand.lerp(mid[0], .45), (.033, .055), G), (mid[0], (.031, .056), finger(1)), (mid[1], (.027, .051), finger(2)), (tip, (.017, .036), finger(3))], 'glove', 6, wide, (False, True))
    tube([(hand.lerp(thumb[0], .4), .018, G), (thumb[0], .024, {'thb1' + s: 1}), (thumb[2], .020, {'thb2' + s: 1}), (thumb[2] + (thumb[2] - thumb[1]).normalized() * .026, .011, {'thb3' + s: 1})], 'glove', 4, ends=(False, True))

    leg, shin, foot, toe = (H[b + s] for b in ('leg', 'shin', 'foot', 'toe')); A, E, B, G, T = ({b + s: 1} for b in ('leg', 'knee', 'shin', 'foot', 'toe')); u, v = (shin - leg).normalized(), (foot - shin).normalized()
    down = lambda t: shin.lerp(foot, t); bulky = 1.06 if FALLER else 1.
    tube([(leg - u * .060, .046 * bulky, A), (leg - u * .020, .084 * bulky, A), (leg.lerp(shin, .25), .099 * bulky, A), (leg.lerp(shin, .62), .091 * bulky, A), (shin - u * .055, .082 * bulky, A), (shin, .084 * bulky, E), (shin + v * .055, .080 * bulky, B),
          (down(.42) + Vector((-.010, 0, 0)), .085 * bulky, B), (down(.74), .080 * bulky, B)], lambda j, k: 'shin' if j >= 6 and k == 2 else 'trousers', ends=(True, False))
    tube([(down(.66), .070, B), (down(.67), .099 * bulky, B), (down(.90), .096 * bulky, B), (down(.91), .058, B)], 'cuff', ends=(False, False))
    along = Vector((toe.x - foot.x, toe.y - foot.y, 0)).normalized(); out = Vector((-along.y, along.x, 0)); base = Vector((foot.x, foot.y, 0))
    def tread(x): return mixed(G, T, ramp(x, .125, .165))
    tube([(base + up * .215, .058, B), (base + up * .160, .066, mixed(B, G, .5)), (base + up * .095, .068, G)], 'boot', 6, ends=(False, False))
    skin([[point(base + along * x + out * (w * y) + up * (.026 + (h - .026) * z), tread(x)) for y, z in ((-1, 0), (1, 0), (1, .60), (.60, 1), (-.60, 1), (-1, .60))]
          for x, h, w in ((-.086, .110, .050), (-.030, .134, .066), (.055, .134, .068), (.120, .104, .070), (.205, .088, .070), (.252, .060, .050))], 'boot')
    edge = [(-.092, -.052), (-.092, .052), (.050, .071), (.205, .075), (.258, .052), (.258, -.052), (.205, -.075), (.050, -.071)][::-1]
    skin([[point(base + along * x + out * y + up * z, tread(x)) for x, y in edge] for z in (.001, .030)], 'sole')

if FALLER:   # the saw, where the tool bone is; x along the bar, both handles where the hands of the clips are
    T = {'tool': 1}
    slab([(.088, -.085), (.325, -.085), (.345, -.020), (.318, .040), (.205, .080), (.100, .070)], -.060, .058, T, 'saw')
    for s in (-.0615, .0595):
        for z in (-.045, -.018, .009): i = [point((x, s, zz), T) for x, zz in ((.150, z), (.215, z + .004), (.215, z + .016), (.150, z + .012))]; F.append((tuple(i if s < 0 else i[::-1]), 'grip'))
    slab([(.322, -.074), (.640, -.070), (.690, -.036), (.640, -.002), (.322, .004)], -.048, -.032, T, 'bar')
    tube([((x, 0, z), .015, T) for x, z in ((.110, .048), (-.025, .034), (-.088, -.030), (-.055, -.094), (.110, -.078))], 'grip', 4)
    tube([((.255, y, z), .014, T) for y, z in ((-.060, -.060), (-.108, -.050), (-.116, .105), (-.060, .164), (.070, .164), (.126, .100), (.062, .010))], 'grip', 4, Vector((1, 0, 0)))

# ---- into the file, in place of the old body
me = bpy.data.meshes.new('man'); me.from_pydata(V, [], [f for f, _ in F])
bm = bmesh.new(); bm.from_mesh(me); colour = bm.faces.layers.int.new('colour'); bm.faces.ensure_lookup_table()
for f, (_, n) in zip(bm.faces, F): f[colour] = NAMES.index(n)
sheets = [f for f, (c, _) in zip(bm.faces, F) if W[c[0]] == VISOR]
bmesh.ops.recalc_face_normals(bm, faces=[f for f in bm.faces if f not in set(sheets)]); bmesh.ops.triangulate(bm, faces=bm.faces)
which = [f[colour] for f in bm.faces]; bm.faces.layers.int.remove(colour); bm.to_mesh(me); bm.free(); me.polygons.foreach_set('use_smooth', [False] * len(me.polygons))
def light():
    """How open each face is, from 0 deep in a hollow to 1, with a little chance: no two facets of a painted figure are quite alike."""
    tree = BVHTree.FromPolygons([v.co for v in me.vertices], [p.vertices for p in me.polygons]); n = 96; golden = math.pi * (3 - math.sqrt(5)); out = []
    rays = [Vector((math.cos(golden * i) * math.sqrt(1 - z * z), math.sin(golden * i) * math.sqrt(1 - z * z), z)) for i in range(n) for z in (1 - 2 * (i + .5) / n,)]
    for p in me.polygons:
        seen = total = 0
        for d in rays:
            w = d.dot(p.normal)
            if w > .05: hit = tree.ray_cast(p.center + p.normal * .002, d, REACH); total += w; seen += w * (1 if hit[0] is None else hit[3] / REACH)
        out.append(min(1, seen / total) * random.uniform(.86, 1))
    return out
uv = me.uv_layers.new(name='UVMap').data
for p, i, open_ in zip(me.polygons, which, light()):
    if NAMES[i] == 'net': open_ = 1   # it lets the light through
    for l in p.loop_indices: uv[l].uv = ((i + .5) / len(NAMES), .04 + .92 * open_)
wide = COLUMN * len(NAMES); image = bpy.data.images.new('man', wide, TALL); pixels = np.ones((TALL, wide, 4)); shade = (SHADE + (1 - SHADE) * np.linspace(0, 1, TALL))[:, None, None]
for i, n in enumerate(NAMES): pixels[:, i * COLUMN:(i + 1) * COLUMN, :3] = shade * np.array([int(COLOURS[n][k:k + 2], 16) / 255 for k in (1, 3, 5)])
image.pixels.foreach_set(pixels.ravel().astype(np.float32)); image.file_format = 'PNG'; image.update(); image.pack()
material = old.data.materials[0]; next(n for n in material.node_tree.nodes if n.type == 'TEX_IMAGE').image = image; me.materials.append(material)
names = [g.name for g in old.vertex_groups]; old.vertex_groups.clear(); old.data = me
groups = {n: old.vertex_groups.new(name=n) for n in names}
for i, w in enumerate(W):
    top = sorted(((x, b) for b, x in w.items() if x > .001), reverse=True)[:4]; total = sum(x for x, _ in top); assert total, 'a point that follows no bone'
    for x, b in top: (groups.get(b) or groups.setdefault(b, old.vertex_groups.new(name=b))).add([i], x / total, 'REPLACE')
bpy.ops.outliner.orphans_purge(do_local_ids=True, do_linked_ids=True, do_recursive=True)
print(f'{len(me.polygons)} triangles')
if target: bpy.ops.wm.save_as_mainfile(filepath=str(Path(target[0]).resolve()), compress=True)
else: bpy.ops.wm.save_mainfile(compress=True)
