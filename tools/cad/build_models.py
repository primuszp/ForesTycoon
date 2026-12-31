"""The game's own small models, made with OpenCascade (build123d) and stored as GLB; the game only assembles them.

    D:/Programming/OpenCascade/.venv/Scripts/python.exe tools/cad/build_models.py [name ...]

Frame: X forward (along the fence or track), Y left, Z up. Track parts are drawn in hundredths of a tile and stored in
tiles, everything else in metres. Proportions follow the artists' library: a 1.7 m fence post, a 4.5 m car, a 16 m engine.
So do the look and the detail: every colour is a shade of that library's palette, cylinders have 6-16 flat sides, and
a model has about as many triangles as its bought counterpart (car 2400, lorry 3800, wagon 1100, locomotive 2200).
The base movements of the machines come from animate_models.py, as glTF clips in the same file.
Writes ForesTycoon/Assets/Models/<name>.glb and, for CAD programs, tools/cad/step/<name>.step;
both are copied to own/ of the content library when FORESTYCOON_CONTENT_DIR is set.
"""
import json, math, os, re, shutil, struct, sys, zlib
from pathlib import Path
import numpy as np
import animate_models
from build123d import (Axis, Box, Color, Compound, Cone, Location, Plane, Polygon, Pos, RegularPolygon, Rot, Sphere, chamfer, export_step, extrude, fillet, loft)

ROOT = Path(__file__).resolve().parents[2]
OUT, STEP = ROOT / 'ForesTycoon/Assets/Models', Path(__file__).parent / 'step'

def box(x0, x1, y0, y1, z0, z1, edge=0.0):
    s = Pos((x0 + x1) / 2, (y0 + y1) / 2, (z0 + z1) / 2) * Box(x1 - x0, y1 - y0, z1 - z0)
    return chamfer(s.edges(), edge) if edge else s

def bar(a, b, w, h=None):
    """A square bar from a to b."""
    a, b = np.array(a, float), np.array(b, float); d = b - a; n = float(np.linalg.norm(d))
    up = (0, 0, 1) if abs(d[2]) < .9 * n else (1, 0, 0)
    y = np.cross(up, d / n)
    return Plane(tuple((a + b) / 2), x_dir=tuple(d / n), z_dir=tuple(np.cross(d / n, y / np.linalg.norm(y)))) * Box(n, w, h or w)

def Cylinder(r, h, n=10):
    """A round bar with n flat sides about Z, centred: the low-poly look of the artists' library."""
    return Pos(0, 0, -h / 2) * extrude(RegularPolygon(r, n), h)
def rod(x, y, z0, z1, r, n=10): return Pos(x, y, (z0 + z1) / 2) * Cylinder(r, z1 - z0, n)
def across(x, y, z, r, w, n=10): return Pos(x, y, z) * Rot(90, 0, 0) * Cylinder(r, w, n)
def tyre(r, w, bore, edge, n=16):
    """A tyre about Y with bevelled shoulders; n is a multiple of 4, so a corner always stands on the ground."""
    ring = lambda k, z: Pos(0, 0, z) * RegularPolygon(k, n)
    return Rot(90, 0, 0) * (loft([ring(r - edge, -w / 2), ring(r, edge - w / 2), ring(r, w / 2 - edge), ring(r - edge, w / 2)], ruled=True) - Cylinder(bore, 2 * w, n))
def prism(points, y0, y1):
    """A side profile (x, z) pushed across the model."""
    return extrude(Plane((0, y1, 0), x_dir=(1, 0, 0), z_dir=(0, -1, 0)) * Polygon(*points, align=None), y1 - y0)
def slab(corners, t):
    """A flat pane through four corners, t thick, centred on them."""
    p = [np.array(c, float) for c in corners]; x = (p[1] - p[0]) / np.linalg.norm(p[1] - p[0]); n = np.cross(x, p[3] - p[0]); n /= np.linalg.norm(n); y = np.cross(n, x)
    flat = [(float(np.dot(q - p[0], x)), float(np.dot(q - p[0], y))) for q in p]
    return extrude(Plane(tuple(p[0] - n * t / 2), x_dir=tuple(x), z_dir=tuple(n)) * Polygon(*flat, align=None), t)
def loft_box(low, high):
    """A block between two level rectangles (x0, x1, y0, y1, z)."""
    face = lambda r: Plane((0, 0, r[4])) * Polygon((r[0], r[2]), (r[1], r[2]), (r[1], r[3]), (r[0], r[3]), align=None)
    return loft([face(low), face(high)])
def ring(points, x0, x1):
    """A cross-section (y, z) pushed along the model."""
    return extrude(Plane((x0, 0, 0), x_dir=(0, 1, 0), z_dir=(1, 0, 0)) * Polygon(*points, align=None), x1 - x0)

def gable_wall(y0, y1, foot, eave, ridge, x0, x1, eave1=None):
    """The gable triangle right up to the sheets: its sides follow the roof lines from the eaves (y, z) to the ridge, so no light shows under the roof."""
    at = lambda y, e: e[1] + (ridge[1] - e[1]) * (y - e[0]) / (ridge[0] - e[0]); eave1 = eave1 or (2 * ridge[0] - eave[0], eave[1])
    return ring([(y0, foot), (y1, foot), (y1, at(y1, eave1)), ridge, (y0, at(y0, eave))], x0, x1)
def corrugated(eave, ridge, x0, x1, pitch=.6, h=.11):
    """A corrugated sheet laid on one roof slope, from the eave (y, z) to the ridge."""
    n = round((x1 - x0) / pitch); step = (x1 - x0) / n; rise = np.array([0, *ridge], float) - np.array([0, *eave], float)
    wave = [(x0 + (i + k) * step, z) for i in range(n) for k, z in ((0, .02), (.3, h), (.7, h))] + [(x1, .02)]
    length = float(np.linalg.norm(rise)); up = tuple(rise / length); flip = 1 if np.cross(up, (1, 0, 0))[2] > 0 else -1  # heights point out of the roof
    points = [(x, flip * z) for x, z in wave + [(x1, -.06), (x0, -.06)]]
    return extrude(Plane((0, *eave), x_dir=(1, 0, 0), z_dir=up) * Polygon(*points, align=None), length, dir=up)
def ridge_cap(x0, x1, y, z, left, right, colour, h=.22, w=None):
    """The bent sheet over a ridge at (y, z): it closes the notches where two ribbed slopes meet. left and right are the slopes' tangents, h the height of the ribs, w the reach down each slope."""
    w = w or max(.3, 2.2 * h); c = lambda m, k: k * h * math.hypot(1, m); a, b = c(left, .45), c(right, .45); t = max(.03, .28 * h)
    under = [(y - w, z - left * w + a), (y, z + max(a, b)), (y + w, z - right * w + b)]
    top = [(y + w, z - right * w + c(right, 1) + t), (y, z + max(c(left, 1), c(right, 1)) + t), (y - w, z - left * w + c(left, 1) + t)]
    return [(ring(under + top, x0, x1), colour)]
def window(x, y, z0, z1, w, side=-1, bars=1):
    """A white-framed window in a wall that faces along Y (side -1 or 1)."""
    pane = lambda a, b, c, d, t: box(a, b, *sorted((y - side * .1, y + side * t)), c, d)
    return [(pane(x - w, x + w, z0, z1, .06), WHITE), (pane(x - w + .13, x + w - .13, z0 + .13, z1 - .13, .09), GLASS)] + [
        (pane(x - w + 2 * w * (i + 1) / (bars + 1) - .04, x - w + 2 * w * (i + 1) / (bars + 1) + .04, z0 + .13, z1 - .13, .12), WHITE) for i in range(bars)]
def gutter(x0, x1, y, z, ground, side):
    """A half-round gutter under the eave with a downpipe at both ends, on the wall side."""
    return [box(x0, x1, y - .1, y + .1, z - .1, z + .08)] + [rod(x, y - side * .02, ground, z, .07, 6) for x in (x0 + .25, x1 - .25)]

LARCH, LARCH_DARK, CUT = '#8c6a48', '#66462b', '#fec19b'
IRON, IRON_LIGHT, STEEL, BRASS = '#535353', '#676767', '#b4b4b4', '#ffb300'
RED, WHITE, BLACK = '#e53935', '#f3f3f3', '#353535'
# The model shader (OpenGlModelSurface.modelMaterial) tells the material by its colour. Loose goods are earthy greys, or it would draw
# wood grain in a heap of chips and a varnish on coal; timber is a warm brown, so that it gets its fibres.
COAL, CHIPS, BARK, SPOIL, LOG_END = '#2e2926', '#d9c3b0', '#584d47', ('#4d453e', '#5b524a'), '#dca06c'
GLASS, RUBBER, GREEN, STONE = '#607d8b', '#535353', '#388e3c', '#929292'

# --- Game fence, metres -----------------------------------------------------------------------------------------------
def fence_post():  # split larch, eight-sided
    return {'post': [(Pos(0, 0, -.25) * extrude(RegularPolygon(.1, 8), 2.5), LARCH), (Pos(0, 0, 2.25) * extrude(RegularPolygon(.08, 8), .04), CUT)]}

WIRES = (.1, .4, .8, 1.3, 1.9)
def fence_panel():  # one metre long: the fencing algorithm stretches it from post to post
    wire = [box(0, 1, -.02, .02, z - .02, z + .02) for z in WIRES]
    stays = [box(x - .004, x + .004, -.015, .015, WIRES[0], WIRES[-1]) for x in np.linspace(.1, .9, 5)]
    return {'mesh': [(s, '#929292') for s in wire + stays], 'rail': [(box(0, 1, -.045, .045, 1.98, 2.07), LARCH)]}

def fence_fallen():  # a panel pushed over by game, one metre long
    parts = [box(0, 1, .1 + z * .9 - .02, .1 + z * .9 + .02, .05 + .05 * (i % 2), .09 + .05 * (i % 2)) for i, z in enumerate(WIRES)]
    return {'mesh': [(p, '#929292') for p in parts], 'rail': [(bar((0, 0, 2.0), (.42, .5, .1), .09), LARCH), (bar((.5, 1.7, .08), (1, 2.0, .06), .09), LARCH)]}

# --- Track parts, hundredths of a tile --------------------------------------------------------------------------------
GAUGE = 8.5
def rail_sleeper():  # laid by the thousand: a bevelled timber and two tie plates, nothing more
    timber = prism([(-2.3, -5.2), (2.3, -5.2), (2.3, -2.7), (1.7, -2.1), (-1.7, -2.1), (-2.3, -2.7)], -15.2, 15.2)
    return {'timber': [(timber, WHITE)],  # the game tints the timber and cuts it to length
            'plates': [(box(-2, 2, s * GAUGE - 3, s * GAUGE + 3, -2.15, -1.9), IRON) for s in (-1, 1)]}

def rail_distance_post():
    return {'post': [(box(-.8, .8, -.8, .8, -7, 4.6), WHITE), (chamfer(box(-.95, .95, -.95, .95, 4.6, 6.4).edges().group_by(Axis.Z)[-1], .6), BLACK)]}

def processor_saw():
    # Pivot at the drive sprocket. Chain follows the rounded bar in the cutting plane.
    def bar_plate(r, h):
        return Box(760, 2*r, h).moved(Pos(380,0,0)) + Cylinder(r, h) + Pos(760,0,0)*Cylinder(r, h)
    return {'saw': [(bar_plate(80, 14) - bar_plate(69, 24), IRON), (bar_plate(69, 10), STEEL),
                    (rod(0, 0, 5, 65, 56), IRON_LIGHT), (rod(0, 0, 65, 86, 28, 8), BRASS)]}

def rail_barrier(span=1):
    # Metric equipment in mm. +Y faces the approaching driver, +X reaches the centreline.
    post = [(box(-230, 230, -230, 230, -450, 90, 18), STONE),
            (box(-135, 135, -130, 130, 90, 126, 8), IRON),
            (rod(0, 0, 126, 3330, 61, 8), WHITE), (box(-185, 185, -170, 170, 620, 1230, 30), IRON_LIGHT),
            (box(-146, 146, 170, 185, 670, 1180, 5), STEEL), (across(0, -215, 1050, 105, 90, 8), IRON),
            (prism([(-508, 2390), (0, 1550), (508, 2390)], 65, 138), WHITE),
            (prism([(-470, 2369), (0, 1594), (470, 2369)], 138, 150), BLACK)]
    for x, z in [(-212, 2200), (212, 2200), (0, 1860)]:
        post += [(across(x, 170, z, 133, 40), IRON),
                 (across(x, 200, z, 118, 20), BLACK)]
        post.append((prism([(x-105, z+20), (x-60, z+100), (x+60, z+100), (x+105, z+20), (x+125, z+20), (x+70, z+118), (x-70, z+118), (x-125, z+20)], 190, 274), BLACK))
    for sign in (-1, 1):
        centre = Pos(0, 85 + 24 * sign, 3010) * Rot(0, sign * 37, 0)
        post += [(centre * Box(1470, 24, 195), RED), (centre * Pos(0, 16, 0) * Box(1380, 8, 118), WHITE)]
        for y in (-95, 95): post.append((box(99*sign-15, 99*sign+15, y-15, y+15, 126, 150), STEEL))
    # Unit span. Only its length changes to match the road.
    arm = [(box(-104*span, 0, -55, 55, -65, 65, 5), IRON), (box(-150*span, -104*span, -82, 82, -102, 102, 10), IRON_LIGHT)]
    for i in range(10):
        a, b = 100 * i * span, 100 * (i+1) * span
        h = 75 - 3*i
        arm.append((prism([(a,-h),(b,3-h),(b,h-3),(a,h)], -42, 42), RED if i%2 else WHITE))
    lamp = [(across(0, 0, 0, 114, 42), WHITE)]
    return {'post': post, 'arm': arm, 'lamp': lamp}

def rail_crossing(half=500, stop=1000):
    # One metre wide interlocking deck module. X parallel to the rails. Z=0 at rail head.
    deck = [(box(-half, half, -1350, 1350, -430, -202), '#535353')]
    for start, end in [(-1350,-826),(-540,540),(826,1350)]:
        deck.append((box(3-half, half-3, start, end, -202, 0), '#676767'))
        for x in (102-half,half-102):
            deck.append((rod(x, (start+end)/2, 0, 3, 29, 6), IRON))
    # Leave an actual flange channel beside the running face of each rail.
    for sign in (-1,1):
        deck.append((box(-half, half, sign*578-37, sign*578+37, -202, -112), BLACK))
        # The rail head meets the existing rail mesh exactly at the edge of the road.
        rail = prism([(-104,-202),(104,-202),(104,-182),(26,-151),(26,-63),(101,-45),
                      (101,0),(-101,0),(-101,-45),(-26,-63),(-26,-151),(-104,-182)], -half, half)
        deck.append((Pos(0, sign*717.5, 0) * Rot(0,0,90) * rail, STEEL))
    # Same vertical alignment as WorldScale.CrossingRise, including flat end tangents.
    for sign in (-1, 1):
        profile = []
        for i in range(11):
            t = i / 10
            profile.append((1350 + 5050*t, -700*t*t*(3-2*t)))
        ramp = prism([(1350,-820),(6400,-820)] + profile[::-1], -half, half)
        deck.append((Rot(0,0,90*sign)*ramp, '#787879'))
        deck.append((box(-half,half,sign*1330-18,sign*1330+18,0,4), IRON))
    # Raised painted strip along the asphalt edge on each sloping approach.
    stripe = prism(profile + [(d,z+9) for d,z in reversed(profile)], -75, 75)
    return {'deck': deck, 'stop': [(box(0,stop,-140,140,0,10), WHITE)],
            'edge': [(Rot(0,0,90*sign)*stripe, WHITE) for sign in (-1,1)]}

def crossing_assembly():
    """Closed two-lane crossing as installed, millimetres, rail head at Z=0."""
    parts, gate = [], rail_barrier(4.63)
    def mount(node, shapes, at):
        for shape, colour in shapes:
            solid = at * shape
            assert solid.is_valid, (node, colour)
            solid.color, solid.label = Color(colour), node
            parts.append(solid)
    def height(y):
        t = (y-1350)/5050
        return -700*t*t*(3-2*t)
    pitch = math.degrees(math.atan((height(5260)-height(5540))/280))
    deck = rail_crossing(4350/9, 3000)
    for i in range(-4, 5):
        mount('deck', deck['deck'], Pos(i*8700/9, 0, 0))
    for yaw in (0, 180):
        end = Rot(0, 0, yaw)
        mount('edge', deck['edge'], end*Pos(3096, 0, 0))
        mount('stop', deck['stop'], end*Pos(0, -5400, height(5400)+8)*Rot(pitch, 0, 0))
        base = end*Pos(4710, -3600, height(3600))*Rot(0, 0, 180)
        mount('post', gate['post'], base)
        mount('arm', gate['arm'], base*Pos(0, -300, 1050))
        for i in (-1, 0, 1):
            mount('lamp', [(gate['lamp'][0][0], RED if i == 1 else BLACK)], base*Pos(212*i, 231, 2200 if i else 1860))
    assembly = Compound(children=parts, label='rail-crossing-assembly')
    assert assembly.is_valid and all(s.volume > 0 for s in assembly.solids())
    path = STEP / 'rail-crossing-assembly.step'
    export_step(assembly, str(path))
    if library := os.environ.get('FORESTYCOON_CONTENT_DIR'):
        shutil.copyfile(path, Path(library) / 'own' / 'step' / path.name)

def rail_point_machine():
    case = [(chamfer(box(-3, 3, -4.5, 4.5, -2.1, 3).edges().group_by(Axis.Z)[-1], .8), '#676767'), (box(-2, 2, -3, 3, 3, 3.5), IRON),
            (rod(0, 3.2, 3, 8.5, .45, 6), IRON_LIGHT), (Pos(0, 3.2, 8.6) * Sphere(1), WHITE)]
    return {'case': case, 'rod': [(box(-.6, .6, 0, 1, -.5, .2), STEEL)]}  # the rod is one hundredth long, stretched to the blades

def rail_stop():
    return {'stop': [(box(-1, 1, -1, 1, 0, 29), IRON), (bar((-7, 0, 1), (0, 0, 17), 1.2), IRON), (box(-7, 7, .9, 1.9, 19.6, 28.6, .3), RED), (box(-5.5, 5.5, 1.8, 2.2, 23, 25), WHITE)]}

def rail_platform():
    planks = [(box(-40.5 + i * 4.05 + .12, -40.5 + (i + 1) * 4.05 - .12, -12 + .3 * (i % 3 == 1), 12 - .3 * (i % 4 == 2), -3.4, .06), ('#a9784f', '#97805f', '#a9784f', '#8c6a48')[(i * 7) % 4]) for i in range(20)]
    edge = [(box(-40.5, 40.5, -12.2, -10.9, -2.8, .3), BRASS), (box(-40.5, 40.5, -10.2, -9.6, 0, .16), WHITE), (box(-40.5, 40.5, 11.2, 12.1, -2.6, .22), '#66462b')]
    return {'deck': planks + edge, 'foot': [(box(-39, 39, -10.8, 10.8, -1, 0), '#66462b')]}  # the foot is stretched down to the ground
def rail_shed():
    parts = [(box(-29.3, 29.3, -8.7, 8.7, 0, 1.4), STONE), (box(-29, 29, -8.4, 8.4, 0, 12), '#dddfe0')]
    parts += [(ring([(-10.5, 11.2), (0, 17.7), (10.5, 11.2), (10.5, 11.8), (0, 18.6), (-10.5, 11.8)], -31.5, 31.5), WHITE)]
    parts += [(corrugated((s * 10.5, 11.8), (0, 18.65), -31.6, 31.6, 2.6, .45), '#0e6a4a') for s in (-1, 1)] + ridge_cap(-32.2, 32.2, 0, 18.65, 6.85 / 10.5, 6.85 / 10.5, '#0b523a', .45, 1.7)
    parts += [(gable_wall(-8.4, 8.4, 11.9, (-10.5, 11.5), (0, 18), -28.9, 28.9), '#9ad4bf')]
    parts += [(box(-9, 9, -8.8, -8, 0, 11.2), WHITE), (box(-8.4, 8.4, -8.95, -8, 0, 10.6), '#9ad4bf'), (box(-.4, .4, -9.15, -8.4, 0, 10.6), IRON)]
    # Goods door of planks on its rail, windows with sills, a lamp and a board over the door, vents in the gables, round downpipes.
    parts += [(box(x - .12, x + .12, -9.1, -8.8, .3, 10.3), '#7fbfa9') for x in np.linspace(-7.6, 7.6, 11) if abs(x) > .6] + [(box(-8.4, 8.4, -9.12, -8.8, z, z + .7), '#7fbfa9') for z in (1.2, 9)] + [(box(-13, 13, -9.3, -8.6, 10.7, 11.1), IRON)] + [(box(t * 1.2 - .25, t * 1.2 + .25, -9.35, -8.8, 4.6, 6.2), BRASS) for t in (-1, 1)]
    for x in (-19, 19):
        for y in (-1, 1):
            face = lambda a, b, c, d, t: box(a, b, *sorted((y * 8.2, y * (8.4 + t))), c, d)
            parts += [(face(x - 4, x + 4, 4.2, 9.2, .4), WHITE), (face(x - 3.4, x + 3.4, 4.8, 8.6, .5), GLASS), (face(x - 4.5, x + 4.5, 3.7, 4.3, 1.1), STONE)] + [(face(x + q - .2, x + q + .2, 4.8, 8.6, .7), WHITE) for q in (-1.7, 0, 1.7)] + [(face(x - 3.4, x + 3.4, 6.5, 6.85, .65), WHITE)]
    for t in (-1, 1): parts += [(box(*sorted((t * 28.8, t * 29.4)), -2.6, 2.6, 12.2, 15.2), WHITE)] + [(box(*sorted((t * 28.8, t * 29.6)), -2.2, 2.2, z, z + .35), IRON_LIGHT) for z in (12.6, 13.3, 14, 14.7)] + [(box(*sorted((t * 28.8, t * 29.25)), -3.4, 3.4, 5, 9), WHITE), (box(*sorted((t * 28.8, t * 29.4)), -2.9, 2.9, 5.5, 8.5), GLASS), (box(*sorted((t * 28.8, t * 29.55)), -.2, .2, 5.5, 8.5), WHITE), (box(*sorted((t * 28.8, t * 29.9)), -3.8, 3.8, 4.5, 5.05), STONE)]
    parts += [(box(-4.4, 4.4, -10.9, -10.4, 11.9, 14.3), WHITE), (box(-4, 4, -11, -10.6, 12.2, 14), '#1e7ee5')] + [(box(x - .2, x + .2, -10.7, -10.2, 11.2, 12), IRON) for x in (-3.4, 3.4)] + [(box(x - .5, x + .5, -9.8, -8.3, 9.7, 10.2), IRON) for x in (-11.5, 11.5)] + [(box(x - .8, x + .8, -10.6, -9.2, 9.1, 9.75), '#ffb300') for x in (-11.5, 11.5)]
    for t in (-1, 1):
        parts += [(box(-31.4, 31.4, t * 10.75 - .4, t * 10.75 + .4, 10.8, 11.6), IRON_LIGHT)]
        for x in (-28.4, 28.4): parts += [(bar((x, t * 10.75, 11), (x, t * 8.8, 9), .5), IRON_LIGHT), (rod(x, t * 8.8, 0, 9.2, .3, 6), IRON_LIGHT)]
    return {'shed': parts}

# --- Rolling stock, hundredths of a tile; the rail heads are at Z = 0 --------------------------------------------------
WHEEL = 5.2
def wheelset():
    parts = [(across(0, 0, 0, .9, 2 * GAUGE, 8), IRON)]
    for s in (-1, 1):
        parts += [(across(0, s * GAUGE, 0, WHEEL, 2.2, 18), IRON), (across(0, s * (GAUGE - 1.4), 0, WHEEL + .7, .6, 18), IRON), (across(0, s * (GAUGE + 1.12), 0, WHEEL * .8, .12, 18), STEEL),
                  (across(0, s * (GAUGE + 1.3), 0, 2.4, .8, 10), STEEL)]
    return parts
AXLE = 5.35
def bogie():
    """A freight bogie, in three colours because each is a draw call: pressed side frames, coil springs over the bolster, axle boxes with their lids, brake shoes."""
    frame = []
    for s in (-1, 1):
        y = s * (GAUGE + 3.1); q = lambda a, b: sorted((y + s * a, y + s * b))
        frame.append((prism([(-9.6, 5), (-8.4, 3.6), (-3.4, 3.6), (-2.2, 2.2), (2.2, 2.2), (3.4, 3.6), (8.4, 3.6), (9.6, 5), (9, 7.6), (-9, 7.6)], y - .9, y + .9), IRON))
        frame += [(prism([(-8.6, 5.2), (-2.6, 5.2), (-1.8, 3), (1.8, 3), (2.6, 5.2), (8.6, 5.2), (8.4, 6.9), (-8.4, 6.9)], *q(.8, 1.15)), IRON_LIGHT)]
        for x in (-AXLE, AXLE): frame += [(box(x - 1.7, x + 1.7, *q(0, 1.6), 3.4, 7, .3), IRON_LIGHT), (across(x, y + s * 1.7, WHEEL, 1.05, .5, 10), STEEL), (box(x - 2.1, x + 2.1, *q(-.2, 1.3), 6.9, 7.8), IRON)]
        for x in (-1.35, 1.35): frame += [(rod(x, y + s * 1.7, 3.1, 6.4, .55, 6), IRON)] + [(rod(x, y + s * 1.7, z, z + .5, .95, 6), STEEL) for z in (3.3, 4.5, 5.7)]
        frame += [(box(-2.6, 2.6, *q(.6, 2.7), 2.5, 3.1), IRON), (box(-2.6, 2.6, *q(.6, 2.7), 6.2, 6.8), IRON)] + [(bar((e * 10.9, s * GAUGE, 3.6), (e * 10.6, s * GAUGE, 7.6), .9, 1.6), IRON) for e in (-1, 1)] + [(bar((e * 10.7, s * GAUGE, 7.2), (e * 8.6, s * (GAUGE + 2.6), 7.2), .6), IRON) for e in (-1, 1)]
    return frame + [(box(-2.4, 2.4, -GAUGE - 3, GAUGE + 3, 5.4, 9), IRON)]
def buffers(half, z=11.2, hook=True):
    """Buffers with sleeve and head at both ends, the hook, air hoses and lamps on the beam."""
    parts = []
    for e in (-1, 1):
        for s in (-1, 1): parts += [(Pos(e * (half + .5), s * 9, z) * Rot(0, 90, 0) * Cylinder(1.35, 1.6, 10), IRON), (Pos(e * (half + 1.5), s * 9, z) * Rot(0, 90, 0) * Cylinder(.8, 1.2, 8), STEEL), (Pos(e * (half + 2.2), s * 9, z) * Rot(0, 90, 0) * Cylinder(2, .5, 14), IRON_LIGHT)]
        parts += [(box(*sorted((e * half, e * (half + 1.7))), -.6, .6, z - .7, z + .7), IRON), (bar((e * (half + 1.5), 0, z + .4), (e * (half + 1.5), 0, z - 3), .7), STEEL)] + [(bar((e * (half + .2), y, z), (e * (half + 1.2), y, z - 3.2), .45), DARK) for y in (-3.4, 3.4)]
    return parts
def car(body, pivot):
    """The body with its running gear: the game turns 'bogie*' about its pivot and rolls 'wheelset*' about its axle."""
    nodes = {'body': body}
    for i, x in enumerate((pivot, -pivot)):
        nodes[f'bogie{i}'] = (bogie(), (x, 0, 0))
        for k, a in enumerate((AXLE, -AXLE)): nodes[f'wheelset{i}{k}'] = (wheelset(), (x + a, 0, WHEEL))
    return nodes

def rail_engine():
    """The shunting engine: long and short hood round a glazed cab, louvres, railings, steps, headlamps, exhaust."""
    red, deep, cream, belt = '#e53935', '#b71c1c', '#f3f3f3', BRASS
    def hood(a, b, h):
        q = box(a, b, -11.4, 11.4, 14.8, h); return chamfer([e for e in q.edges() if e.center().Z > h - .1 or abs(abs(e.center().Y) - 11.4) < .1 and abs(e.center().Z - (14.8 + h) / 2) < .1], 1.2)
    body = [(box(-36, 36, -14.3, 14.3, 9.2, 13.1, .5), IRON), (box(-36.2, 36.2, -14.9, 14.9, 13.1, 14.8), belt), (hood(-34.5, -12.6, 27), red), (hood(10.1, 35.8, 25), red),
            (box(-13, 10.5, -14.6, 14.6, 14.8, 28.5, .4), red), (box(-13.08, 10.58, -14.68, 14.68, 26.4, 27.5), cream), (box(-12.4, 9.9, -14.3, 14.3, 28.3, 37), GLASS)]
    # Cab: posts, window frames, a visored roof with its hatch and horns, doors with their handles.
    for x in (-13, -2, 9.3): body += [(box(x, x + 1.2, s * 14.1 - .5, s * 14.1 + .5, 28.3, 37), red) for s in (-1, 1)]
    for y in (-14.4, -.6, 13.2): body += [(box(x, x + .8, y, y + 1.2, 28.3, 37), red) for x in (-13, 9.7)]
    body += [(box(-13.1, 10.6, s * 14.3 - .45, s * 14.3 + .45, z, z + .7), DARK) for s in (-1, 1) for z in (28.4, 36.2)] + [(box(x - .2, x + .5, -14.4, 14.4, z, z + .7), DARK) for x in (-12.9, 10.1) for z in (28.4, 36.2)]
    body += [(ring([(-16.4, 37), (16.4, 37), (16.2, 38), (12.5, 39.6), (5, 40.6), (-5, 40.6), (-12.5, 39.6), (-16.2, 38)], -14.8, 12.8), cream), (ring([(-16.6, 36.7), (16.6, 36.7), (16.6, 37.2), (-16.6, 37.2)], -15, 13), '#cfd8dc'), (box(-5, 1, -3.5, 3.5, 40.3, 41.4, .4), HUB)] + [(Pos(12.4, y, 41) * Rot(0, 90, 0) * Cone(.5, 1.1, 3.2), BRASS) for y in (-4, 4)] + [(box(10.8, 12.4, y - .4, y + .4, 40, 41), IRON) for y in (-4, 4)]
    for s in (-1, 1):
        q = lambda a, b: sorted((s * a, s * b))
        body += [(box(3.2, 9, *q(14.4, 14.85), 15.4, 28.1), deep), (box(3.8, 8.4, *q(14.4, 15.0), 16, 26), red), (box(4, 5, *q(14.8, 15.4), 21, 21.7), STEEL)] + [(bar((x, s * 15.2, 16), (x, s * 15.2, 30), .45), belt) for x in (2.6, 9.6)] + [(box(x - .2, x + .2, *q(14.2, 15.2), z, z + .4), belt) for x in (2.6, 9.6) for z in (16, 28.6)] + [(box(-9.5, -2.5, *q(14.4, 14.8), 19.4, 22.6), cream)]
        # Hood doors, hinges and louvres.
        for x0, n, top, w in ((14, 4, 23.2, 4.9), (-33, 4, 25.2, 4.8)):
            for i in range(n):
                a = x0 + i * w; body += [(box(a, a + w - .5, *q(11.2, 11.62), 15.6, top), deep), (box(a + .25, a + w - .75, *q(11.2, 11.72), 15.9, top - .3), red)] + [(box(a + .8, a + w - 1.3, *q(11.4, 11.95), z, z + .45), DARK) for z in np.arange(18.6, top - 1.2, .95)] + [(box(a + w - 1.1, a + w - .8, *q(11.4, 12.05), 17, 18), STEEL)]
        for a, b in ((13, 34.5), (-34.5, -14.6)):
            for z in (18.4, 22): body.append((bar((a, s * 14.2, z), (b, s * 14.2, z), .45), belt))
            body += [(bar((x, s * 14.2, 14.8), (x, s * 14.2, 22), .5), belt) for x in np.linspace(a, b, 4)]
        body += [(box(-19.9 + 26 * k, -14.1 + 26 * k, *q(14.6, 16), z, z + .6), HUB) for k in (0, 1) for z in (3.2, 5.6, 8)] + [(box(x + 26 * k, x + .6 + 26 * k, *q(14.2, 14.8), 3.2, 10), IRON) for k in (0, 1) for x in (-20, -14.6)]
        for e, z in ((1, 21), (-1, 22.6)):
            x = 35.8 if e > 0 else -34.5; body += [(Pos(x + e * .4, s * 7.6, z) * Rot(0, 90, 0) * Cylinder(2, 1.2, 14), belt), (Pos(x + e * .9, s * 7.6, z) * Rot(0, 90, 0) * Cylinder(1.5, .7, 14), WHITE), (Pos(x + e * .3, s * 7.6, z - 4) * Rot(0, 90, 0) * Cylinder(.9, .9, 10), RED)]
        body += [(chamfer(box(-9.5, 9.5, *q(6.5, 12.6), 3.6, 9.2).edges().filter_by(Axis.X), 1.1), IRON_LIGHT)] + [(chamfer(box(x - .5, x + .5, *q(6.3, 12.8), 3.4, 9.3).edges().filter_by(Axis.X), 1.1), IRON) for x in (-5.5, 5.5)] + [(across(0, s * 12.8, 7.4, .9, .8, 8), BRASS)]
    # Radiator grilles in both noses, hood top with its fan, exhaust, beam ends in hazard paint.
    body += [(box(35.6, 36.1, -5, 5, 15.8, 23.4), DARK), (box(-34.8, -34.3, -5, 5, 15.8, 25.2), DARK)] + [(box(35.7, 36.4, -5.2, 5.2, z, z + .5), HUB) for z in np.arange(16.3, 23, 1)] + [(box(-35.1, -34.5, -5.2, 5.2, z, z + .5), HUB) for z in np.arange(16.3, 24.8, 1)]
    body += [(rod(-25, 0, 26.8, 28, 6, 18), IRON), (rod(-25, 0, 27.4, 28.2, 5.2, 18), DARK), (rod(-25, 0, 27.6, 28.5, 1.2, 10), HUB)] + [(bar((-25 - 5 * math.cos(a), -5 * math.sin(a), 28.15), (-25 + 5 * math.cos(a), 5 * math.sin(a), 28.15), .9, .25), HUB) for a in np.arange(3) * math.pi / 3] + [(box(-17.6, -14.6, -7, 7, 26.8, 27.7, .3), deep)]
    body += [(rod(24.6, 0, 24.8, 26, 3, 14), IRON), (rod(24.6, 0, 25, 33.5, 2.1, 14), IRON), (rod(24.6, 0, 33.3, 34.5, 2.6, 14), IRON_LIGHT), (rod(24.6, 0, 34.2, 34.6, 1.7, 14), BLACK), (box(14, 19, -5, 5, 24.8, 25.7, .3), deep), (box(29, 33.5, -4, 4, 24.8, 25.6, .3), deep)]
    for e in (-1, 1): body += stripes(e * 36, -13.8, 13.8, 9.8, 12.6, e, 14) + [(prism([(e * 34.6, 1.6), (e * 36.6, 1.6), (e * 36, 9.4), (e * 34.6, 9.4)] if e > 0 else [(-36.6, 1.6), (-34.6, 1.6), (-34.6, 9.4), (-36, 9.4)], -12.4, 12.4), IRON)]
    return car(body + buffers(36), 24)
def rail_wagon():
    """The stake wagon for logs: a ribbed frame under a plank deck, trussed below, tapered stakes in pockets, a brake wheel at one end."""
    tones, body = ('#8c6a48', '#79664b', '#97805f'), [(box(-35.8, 35.8, -3.4, 3.4, 8.6, 13.1), IRON)] + [(box(x - .6, x + .6, -13.4, 13.4, 9.6, 13.1), IRON) for x in np.linspace(-28, 28, 7)]
    for e in (-1, 1): body += [(box(*sorted((e * 34, e * 35.9)), -14.3, 14.3, 9.6, 14.7, .25), IRON_LIGHT)] + [(box(*sorted((e * 35.5, e * 36.3)), y - .5, y + .5, 10, 14.3), IRON) for y in (-12, -5.4, 5.4, 12)]
    for s in (-1, 1):
        q = lambda a, b: sorted((s * a, s * b))
        body += [(box(-35.7, 35.7, *q(13.3, 14.4), 10.4, 14.7), IRON), (box(-36, 36, *q(13.2, 15.1), 14.1, 14.85), IRON_LIGHT), (box(-36, 36, *q(13.2, 15.1), 10.2, 10.9), IRON_LIGHT)] + [(box(x - .35, x + .35, *q(14.2, 15), 10.6, 14.4), IRON_LIGHT) for x in np.linspace(-31, 31, 9)]
        body += [(bar((-15, s * 12.9, 10.4), (-6, s * 12.9, 5.4), .8), IRON), (bar((-6, s * 12.9, 5.4), (6, s * 12.9, 5.4), .8), IRON), (bar((6, s * 12.9, 5.4), (15, s * 12.9, 10.4), .8), IRON)] + [(bar((x, s * 12.9, 5.4), (x, s * 12.9, 10.4), .8), IRON) for x in (-6, 6)]
        body += [(box(-4.4, 4.4, *q(14.9, 15.3), 11.1, 13.9), WHITE), (box(-3.6, 3.6, *q(15.2, 15.45), 11.9, 13.1), DARK)]
        for e in (-1, 1):
            x = e * 21.5
            body += [(loft_box((x - 1.5, x + 1.5, *q(13.4, 15.2), 12), (x - 1, x + 1, *q(13.7, 14.8), 39.2)), IRON), (box(x - 2, x + 2, *q(13, 15.8), 9.8, 17.4, .3), IRON_LIGHT), (box(x - 1.5, x + 1.5, *q(13.1, 15.4), 36.3, 39, .3), BRASS), (box(x - .9, x + .9, *q(13.6, 14.9), 38.9, 39.6), DARK), (bar((x, s * 13.2, 16.6), (x, s * 10.6, 14.9), .8), IRON)]
            body += [(box(e * 33 - 1.4, e * 33 + 1.4, *q(14.6, 16), z, z + .5), IRON_LIGHT) for z in (4.8, 7.6)] + [(box(e * 33 + k * 1.4 - .25, e * 33 + k * 1.4 + .25, *q(14.3, 14.9), 4.8, 10.6), IRON) for k in (-1, 1)]
    body += [(box(-34 + i * 3.4 + .14, -34 + (i + 1) * 3.4 - .14, -13.2, 13.2, 13.1, 14.8 + .12 * (i % 3 == 0)), tones[(i * 5) % 3]) for i in range(20)] + [(box(x - .7, x + .7, -12.8, 12.8, 14.6, 16.4, .2), tones[0]) for x in (-21.5, 0, 21.5)]
    body += [(across(0, 0, 6.6, 2.1, 9, 12).rotate(Axis.Z, 90), IRON_LIGHT), (bar((4.5, 0, 6.6), (12, 0, 7.6), .6), STEEL), (rod(-37.1, 9.8, 12, 23, .45, 6), IRON), (box(-37.3, -35.6, 9.3, 10.3, 14, 15), IRON)] + [(Pos(-37.1, 9.8, 23) * (Cylinder(2.6, .5, 14) - Cylinder(2.0, 1, 14)), BRASS)] + [(bar((-37.1 - 2.2 * math.cos(a), 9.8 - 2.2 * math.sin(a), 23), (-37.1 + 2.2 * math.cos(a), 9.8 + 2.2 * math.sin(a), 23), .4), BRASS) for a in (.4, .4 + math.pi / 2)]
    return car(body + buffers(35.8), 22)
# --- Buildings, tiles times ten (the lodge) or metres -------------------------------------------------------------------
def forestry_office():
    log, dark, roof, trim = '#a9784f', '#8c6a48', '#2e7d32', '#f3f3f3'
    parts = [(box(-6.2, 6.2, -3.6, 3.6, 0, .8, .1), STONE)]
    for i in range(7):  # round logs with crossed corners
        z = 1.05 + i * .5
        parts += [(Pos(0, s * 3.2, z) * Rot(0, 90, 0) * Cylinder(.27, 12.4, 10), log if i % 2 else dark) for s in (-1, 1)]
        parts += [(across(s * 5.7, 0, z + .02, .27, 7, 10), dark if i % 2 else log) for s in (-1, 1)]
    parts.append((box(-5.6, 5.6, -3.1, 3.1, .8, 4.3), dark))
    parts += [(Pos(e * 6.2, s * 3.2, 1.05 + i * .5) * Rot(0, 90, 0) * Cylinder(.2, .06, 8), CUT) for i in range(7) for s in (-1, 1) for e in (-1, 1)] + [(across(e * 5.7, s * 3.5, 1.07 + i * .5, .2, .06, 8), CUT) for i in range(7) for s in (-1, 1) for e in (-1, 1)]
    # Windows in the back and in both gables, each with its shutters.
    for x in (-3.3, 0, 3.3): parts += glazing(('y', 1), 3.42, x - .85, x + .85, 1.9, 3.35, 2, False) + [(box(x + t * 1.2 - .25, x + t * 1.2 + .25, 3.3, 3.52, 1.9, 3.35), roof) for t in (-1, 1)]
    for t in (-1, 1): parts += glazing(('x', t), t * 5.92, *((.3, 1.9) if t > 0 else (-1.9, -.3)), 1.9, 3.3, 2, False) + [(box(*sorted((t * 5.8, t * 6.02)), v - .22, v + .22, 1.9, 3.3), roof) for v in (t * 1.1 - 1.1, t * 1.1 + 1.1)] + glazing(('x', t), t * 5.72, -.5, .5, 4.6, 5.4, 1, False)
    parts.append((gable_wall(-3.2, 3.2, 4, (-4.5, 3.85), (0, 6.45), -5.7, 5.7), log))
    parts.append((ring([(-4.5, 3.75), (0, 6.35), (4.5, 3.75), (4.5, 4.05), (0, 6.75), (-4.5, 4.05)], -6.7, 6.7), roof))
    parts += [(ring([(-4.5, 3.7), (0, 6.3), (4.5, 3.7), (4.5, 4.12), (0, 6.82), (-4.5, 4.12)], x - .1, x + .1), trim) for x in (-6.7, 6.7)]
    parts += [(box(3, 4, .5, 1.5, 4.6, 7.4), '#985741'), (box(2.85, 4.15, .35, 1.65, 7.3, 7.55), STONE), (box(2.86, 4.14, .36, 1.64, 5.7, 6.45), '#7b8f9a')] + [(box(2.96, 4.04, .46, 1.54, z, z + .07), '#7d4634') for z in (6.6, 6.85, 7.1)] + [(rod(x, 1, 7.5, 8.05, .2, 10), '#985741') for x in (3.27, 3.73)]
    parts += [(box(-.7, .7, -3.6, -3.3, .8, 3.3), '#573b25'), (box(-.85, .85, -3.55, -3.3, .8, 3.5), trim), (box(-.45, .45, -3.63, -3.3, 2.2, 3.05), GLASS), (box(-.03, .03, -3.66, -3.3, 2.2, 3.05), '#573b25'), (box(-.5, .5, -3.64, -3.3, 1.1, 1.9), '#66462b'), (box(.5, .62, -3.7, -3.3, 1.9, 2.05), BRASS)]
    for x in (-3.5, 3.5):
        parts += [(box(x - 1.05, x + 1.05, -3.58, -3.3, 1.9, 3.5), trim), (box(x - .9, x + .9, -3.64, -3.3, 2.05, 3.35), GLASS), (box(x - .05, x + .05, -3.68, -3.3, 2.05, 3.35), trim)]
        parts += [(box(x + s * 1.35 - .27, x + s * 1.35 + .27, -3.6, -3.35, 1.9, 3.5), roof) for s in (-1, 1)]
        parts += [(box(x - 1, x + 1, -3.95, -3.5, 1.55, 1.85), dark), (box(x - .9, x + .9, -3.9, -3.55, 1.85, 2.05), '#ef5350')]
    parts += [(box(-1.9, 1.9, -5, -3.5, .3, .8), CUT), (ring([(-5.3, 3.2), (-3.4, 3.9), (-3.4, 4.1), (-5.3, 3.4)], -2.1, 2.1), roof)]
    parts += [(box(x - .12, x + .12, -5, -4.76, .8, 3.35), log) for x in (-1.7, 1.7)] + [(box(x - .07, x + .07, -4.8, -3.4, z, z + .12), log) for x in (-1.7, 1.7) for z in (1.2, 1.65)] + [(bar((x, -4.88, 2.7), (x - .5 * (1 if x > 0 else -1), -4.88, 3.25), .12), log) for x in (-1.7, 1.7)] + [(box(-1.9 + .42 * k, -1.52 + .42 * k, -5.02, -3.5, .78, .83), ('#fec19b', '#fba67d')[k % 2]) for k in range(9)] + [(box(-1.1, 1.1, -5.5, -5, 0, .4), STONE)]
    parts += [(box(-9.5, 9.5, -13.5, -4.5, 0, .2), '#b7a9a4'), (rod(8.15, -9.05, 0, 9, .14, 6), WHITE), (box(8.3, 10.5, -9.1, -9, 7.2, 8.6), '#4caf50')]
    for s in (-1, 1):  # shingle courses and the ridge board
        for i in range(1, 8):
            y, z = s * (4.5 - i * .5625), 4.05 + i * .3375
            parts.append((bar((-6.75, y, z), (6.75, y, z), .1), '#1b5e20'))
    parts += ridge_cap(-6.55, 6.55, 0, 6.72, .6, .6, '#1b5e20', .06, .34) + [(box(-6.6, 6.6, t * 4.62 - .1, t * 4.62 + .1, 3.72, 3.9), '#7b8f9a') for t in (-1, 1)] + [(bar((x, t * 4.6, 3.75), (x, t * 3.62, 3.3), .1), '#7b8f9a') for x in (-6.05, 6.05) for t in (-1, 1)] + [(rod(x, t * 3.62, 0, 3.32, .06, 6), '#7b8f9a') for x in (-6.05, 6.05) for t in (-1, 1)]
    parts += [(Pos(-6.75, 1.1 + k * .42 + (r % 2) * .21, 1.0 + r * .36) * Rot(0, 90, 0) * Cylinder(.2, .9, 6), CUT if (r + k) % 3 else log) for r in range(4) for k in range(6 - r % 2)]  # firewood under the gable
    parts += [(rod(8.15, -9.05, 9, 9.25, .24), BRASS), (box(1.0, 1.25, -3.75, -3.4, 2.75, 3.15), BRASS)]
    parts += [(rod(x, -5.3, .2, 1.1, .1, 6), log) for x in (-5.4, -4.2, -3)] + [(bar((-5.4, -5.3, z), (-3, -5.3, z), .12), log) for z in (.65, 1.0)]
    parts += [(box(3.2, 5, -5.7, -5.2, .62, .74), CUT), (box(3.3, 3.45, -5.65, -5.25, .2, .62), dark), (box(4.75, 4.9, -5.65, -5.25, .2, .62), dark)]
    return {'lodge': parts}

def depot_shed():
    wall, roof = '#b4b4b4', '#985741'
    parts = [(box(-8.6, 8.6, -4.1, 4.1, 0, .3), STONE), (box(-8.4, 8.4, -4, 4, .3, 3.9), wall), (ring([(-4, 3.9), (4, 3.9), (0, 5.4)], -8.4, 8.4), wall)]
    parts.append((ring([(-4.6, 3.65), (0, 5.4), (4.6, 3.65), (4.6, 3.95), (0, 5.75), (-4.6, 3.95)], -8.9, 8.9), roof))
    for x in (-5, 0, 5):
        parts += [(box(x - 1.9, x + 1.9, -4.1, -3.9, 0, 3.3), '#f3f3f3'), (box(x - 1.65, x + 1.65, -4.16, -3.9, 0, 3.05), '#535353')]
        parts += [(box(x - 1.65, x + 1.65, -4.2, -4.1, z, z + .05), IRON_LIGHT) for z in np.arange(.4, 3, .42)] + [(box(x + q - .3, x + q + .3, -4.21, -4.1, 1.95, 2.25), WHITE) for q in (-1.1, 0, 1.1)] + [(box(x + q - .24, x + q + .24, -4.23, -4.1, 2.0, 2.2), GLASS) for q in (-1.1, 0, 1.1)] + [(box(x - .2, x + .2, -4.26, -4.1, .55, .63), BRASS)]
    parts += [(box(s * 8.42 - t, s * 8.42 + t, y0, y1, z0, z1), c) for s in (-1, 1) for t, y0, y1, z0, z1, c in ((.05, -1.75, 1.75, 1.65, 3.15, WHITE), (.08, -1.6, 1.6, 1.8, 3, GLASS), (.11, -.05, .05, 1.8, 3, WHITE))]
    dark = '#74502f'
    for s in (-1, 1):
        parts += [(corrugated((s * 4.6, 3.95), (0, 5.73), -8.93, 8.93), roof)]
    parts += ridge_cap(-9.02, 9.02, 0, 5.73, 1.78 / 4.6, 1.78 / 4.6, dark, .11, .42) + eaves(-8.4, 8.4, -4, 4, 4.0, .62) + verge(-8.92, 8.92, (-4.6, 3.95), (0, 5.73), (4.6, 3.95), dark)
    # Pilasters, back windows, a side door, cowls and a vent on the roof, louvres in the gables, a tap and a bin by the wall.
    parts += [(box(x - .16, x + .16, *sorted((t * 3.95, t * 4.08)), .3, 3.7), '#9e9e9e') for t in (-1, 1) for x in (-7.6, -2.5, 2.5, 7.6)] + [q for x in (-5, 0, 5) for q in glazing(('y', 1), 4, x - 1.2, x + 1.2, 1.9, 3.1, 3, False)] + door(('x', 1), 8.4, 2.3, 3.2, 2.5, '#535353')
    parts += [q for x in (-6.6, 6.6) for q in cowl(x, 1.6, 5.15, .2, .55)] + [(box(-1.1, 1.1, 1.1, 2.3, 4.9, 5.75, .06), PALE)] + [(box(-1.12, 1.12, 1.08, 2.32, z, z + .06), IRON) for z in (5.3, 5.45, 5.6)]
    for t in (-1, 1): parts += [(box(*sorted((t * 8.38, t * 8.46)), -.6, .6, 4.1, 4.7), WHITE)] + [(box(*sorted((t * 8.38, t * 8.52)), -.5, .5, z, z + .06), IRON_LIGHT) for z in (4.2, 4.35, 4.5)]
    for x in (-5, 0, 5):  # a lamp over each door, a skylight in the roof, protective kerbs
        parts += [(box(x - .22, x + .22, -4.45, -3.95, 3.36, 3.52), BRASS), (ring([(-3.3, 4.38), (-2, 4.89), (-2, 5.2), (-3.3, 4.69)], x + 1.4, x + 2.8), GLASS)]
        parts += [(box(x + s * 2.05 - .1, x + s * 2.05 + .1, -4.45, -4.2, 0, .9), BRASS) for s in (-1, 1)]
    return {'shed': parts}

def stack_stake():
    return {'stake': [(chamfer(rod(0, 0, -.2, 1.45, .08, 8).edges().group_by(Axis.Z)[-1], .03), '#8c6a48'), (rod(0, 0, 1.4, 1.7, .1, 8), '#fb8c00')]}

def harvest_stake():  # a sawn stake with a painted band round the felling site; one unit wide, stretched to size
    return {'stake': [(chamfer(box(-1, 1, -1, 1, 0, 1).edges().group_by(Axis.Z)[-1], .12), '#ebebeb')], 'band': [(box(-1.15, 1.15, -1.15, 1.15, .62, .82), '#e53935')]}

def power_plant():
    brick, slate, plaster, concrete = '#e67b56', '#7b8f9a', '#dbdbdb', '#b4b4b4'
    parts = [(box(-9.1, 9.1, -8.8, 8.8, 0, .3), '#b7a9a4'), (box(-7.8, .5, -2, 5.8, .3, 6.2), brick), (ring([(-2, 6.2), (5.8, 6.2), (1.9, 7.6)], -7.8, .5), brick)]
    parts += [(ring([(-2.5, 6), (1.9, 7.6), (6.3, 6), (6.3, 6.3), (1.9, 7.95), (-2.5, 6.3)], -8.2, .9), slate), *lantern(-5.4, -1.9, 1.9, 7.4, 8.4, half=.7)]
    parts += [(box(.5, 6.2, -.5, 5, .3, 3.6), plaster), (ring([(-.9, 3.6), (5.4, 3.6), (2.25, 4.6)], .5, 6.5), slate)]
    for x in (-7.8, -5.1, -2.4, .05): parts.append((box(x, x + .4, -2.25, -1.9, .3, 6.2), '#985741'))
    for x in (-6.4, -3.7): parts += window(x, -2, 2.9, 5.1, .75) + [(box(x - .9, x + .9, -2.2, -1.9, 2.6, 2.9), concrete)]
    for x in (1.7, 3.4, 5.1): parts += window(x, -.5, 1.5, 2.8, .55)
    parts += gate(('y', -1), -2, -4.8, -3, 2.0, '#535353', False) + door(('x', 1), 6.2, 1.8, 2.8, 2.4)
    parts += [q for x in (-6, -3.6, -1.3) for q in glazing(('y', 1), 5.8, x - .8, x + .8, 2.2, 4.8, 2)] + [q for y in (.2, 3.6) for q in glazing(('x', -1), -7.8, y - .8, y + .8, 2.2, 4.8, 2)] + [q for x in (1.6, 4.9) for q in glazing(('y', 1), 5, x - .6, x + .6, 1.6, 2.9, 1)]
    parts += [(wall(side, at, u - .2, u + .2, .3, 6.1, .12), '#985741') for side, at, us in ((('y', 1), 5.8, (-7.55, -4.8, -2.4, .25)), (('x', -1), -7.8, (-1.8, 1.9, 5.6))) for u in us] + [(box(-7.95, .65, -2.15, 5.95, .3, .8), concrete), (box(.4, 6.35, -.65, 5.15, .3, .7), concrete)]
    parts += [(lathe([(.95, .3), (.62, 15.5)], 16, 4.2, 7)[0], '#985741'), (box(2.95, 5.45, 5.75, 8.25, .3, 1.1), '#985741'), (box(2.85, 5.55, 5.65, 8.35, .3, .5), concrete)] + [(rod(4.2, 7, z, z + .12, .98 - z * .0215, 16), IRON) for z in (2.8, 5, 7.2, 9.4)]
    parts += [(rod(4.2, 7, z, z + .55, r, 16), c) for z, r, c in ((11.4, .8, WHITE), (13, .76, WHITE), (15.3, .72, '#353535'))]
    parts += [(q, '#fba67d') for q in round_heap(2.9, 2.6, -4, -5.6)] + [(q, '#fec19b') for q in round_heap(1.7, 1.5, -7, -6.6)]
    parts += [*conveyor((-1.05, -6.6, .95), (-1.05, -2.3, 4.6), .7, IRON_LIGHT, .4, chute=False), (box(-1.75, -.35, -2.7, -1.9, 3.5, 5.3), IRON_LIGHT), (box(-1.9, -.2, -2.85, -1.9, 5.3, 5.5), slate)] + [(bar((-1.05 + t * .55, -4.4, .3), (-1.05 + t * .25, -4.4, 2.45), .2), IRON_LIGHT) for t in (-1, 1)] + []
    parts += [(across(2.4, -4.4, 1.7, 1.1, 4.4, 18), '#dbdbdb'), (across(2.4, -4.4, 1.7, .8, 4.8, 18), '#b4b4b4'), (box(1.8, 3, -6.1, -5.6, .3, 1.2), concrete), (box(1.8, 3, -3.2, -2.7, .3, 1.2), concrete)]
    parts += [(bar((4.2, 6.2, 3), (4.2, 4.6, 3), .7), IRON_LIGHT)]
    for eave, x0, x1, r in (((-2.5, 6.32), -8.1, .8, (1.9, 7.97)), ((6.3, 6.32), -8.1, .8, (1.9, 7.97)), ((-.9, 3.62), .7, 6.4, (2.25, 4.62)), ((5.4, 3.62), .7, 6.4, (2.25, 4.62))):
        parts.append((corrugated(eave, r, x0 - .1, x1 + .1), slate))
    parts += ridge_cap(-8.3, 1.0, 1.9, 7.97, 1.65 / 4.4, 1.65 / 4.4, '#4d5a61', .11, .42) + ridge_cap(.6, 6.62, 2.25, 4.62, 1 / 3.15, 1 / 3.15, '#4d5a61', .11, .36)
    parts += [(p, IRON_LIGHT) for p in gutter(-8.1, .8, -2.52, 6.1, .3, -1)]
    parts += [(box(x - .62, x + .62, -2.12, -1.95, 3.96, 4.04), WHITE) for x in (-6.4, -3.7)]
    parts += [(bar((4.2 + s * .22, 5.93 + .02 * 1, 1.2), (4.2 + s * .22, 6.28, 14.8), .07), IRON) for s in (-1, 1)] + [(box(3.98, 4.42, 5.95 + (z - 1.2) * .0243 - .04, 5.95 + (z - 1.2) * .0243 + .04, z, z + .06), IRON) for z in np.arange(1.6, 14.6, .8)]  # the climbing irons
    parts += [(across(2.4, y, 1.7, 1.13, .14, 18), IRON_LIGHT) for y in (-5.9, -4.4, -2.9)] + [(rod(2.4, -4.4, 2.7, 3.3, .3), IRON_LIGHT)]
    parts += [(box(-1.55, -.55, -4.45, -4.35, 1.2, 1.35), IRON)]
    parts += [(Pos(-6, 4.4, 7.6) * Cylinder(.35, 1.6, 8), IRON_LIGHT), (Pos(-6, 4.4, 8.5) * Cone(.55, .1, .35), IRON)]
    return {'plant': parts}

def paper_mill():
    plaster, slate, low = '#dbdbdb', '#7b8f9a', '#b0bec5'
    parts = [(box(-9.1, 9.1, -8.8, 8.8, 0, .3), '#b7a9a4'), (box(-8.2, 3.8, -1, 6, .3, 4.6), plaster), (ring([(-1, 4.6), (6, 4.6), (2.5, 6.1)], -8.2, 3.8), plaster)]
    parts += [(ring([(-1.5, 4.4), (2.5, 6.1), (6.5, 4.4), (6.5, 4.7), (2.5, 6.45), (-1.5, 4.7)], -8.6, 4.2), slate)]
    parts += [(box(x - .7, x + .7, 1.9, 3.1, 6, 7, .06), '#929292') for x in (-6.4, -2.2, 2)] + [(rod(x, 2.5, 6.95, 7.12, .45, 12), IRON) for x in (-6.4, -2.2, 2)]
    parts += [(box(-8.2, -1, -6.2, -1, .3, 2.8), low), (ring([(-6.6, 2.7), (-3.6, 3.7), (-.8, 2.7), (-.8, 3), (-3.6, 4), (-6.6, 3)], -8.5, -.7), slate), (ring([(-6.2, 2.8), (-1, 2.8), (-3.6, 3.7)], -8.2, -1), low)]
    for x in (-6.6, -3.8, -1, 1.8): parts += window(x, -1, 3.05 if x < -.5 else 1.8, 4, .75)
    for x in (-6.9, -4.6, -2.3): parts += gate(('y', -1), -6.2, x - .8, x + .8, 2.0, '#676767', False)[:-2] + [(box(x - 1, x + 1, -7, -6.2, .3, .75), '#b4b4b4')] + [(box(x + t * .8 - .1, x + t * .8 + .1, -7.08, -6.98, .4, .72), DARK) for t in (-1, 1)]
    for x in (2, 4.6):
        parts += [(rod(x, -4.2, .3, 7.5, 1.1, 18), '#dbdbdb'), (lathe([(1.14, 7.5), (.3, 8.2)], 18, x, -4.2)[0], '#929292')] + [(rod(x, -4.2, z, z + .12, 1.15, 18), IRON_LIGHT) for z in (1.4, 2.6, 3.8, 5, 6.2)]
    parts += [(box(1.6, 5, -4.5, -3.9, 8, 8.25), IRON_LIGHT), (bar((3.3, -4.2, 8), (3.3, 0, 4.4), .4), IRON_LIGHT), (rod(6.2, 5.2, .3, 10.8, .6, 16), '#b4b4b4'), (rod(6.2, 5.2, 9, 9.8, .64, 16), '#fb8c00'), (rod(6.2, 5.2, .3, .8, .9, 16), CONCRETE), (rod(6.2, 5.2, 10.7, 10.9, .45, 12), BLACK)] + [(rod(6.2, 5.2, z, z + .12, .66, 16), IRON_LIGHT) for z in (3, 5.4, 7.8, 10.5)] + climb(6.2, 5.2, .8, 9, 0, .6)
    parts += [(rod(6.6, -.6, .3, 2.6, 1.5, 18), '#90a4ae'), (rod(6.6, -.6, 2.6, 2.75, 1.58, 18), IRON_LIGHT), (rod(6.6, -.6, 1.3, 1.42, 1.54, 18), STEEL), (rod(6.6, -.6, 2.7, 3.2, .3, 10), HUB)]
    parts += [q for x in (-6.4, -3.6, -.8, 2) for q in glazing(('y', 1), 6, x - .9, x + .9, 2, 3.7, 2)] + glazing(('x', -1), -8.2, .6, 4.4, 2, 3.7, 4) + [(box(-8.35, 3.95, -1.15, 6.15, .3, .8), CONCRETE)] + ribs(('x', -1), -8.2, -6, -1.4, .8, 2.7, .9) + eaves(-8.2, 3.8, -1, 6, 4.75, .5)[5:]
    for eave, x0, x1, r in (((-1.5, 4.72), -8.5, 4.1, (2.5, 6.47)), ((6.5, 4.72), -8.5, 4.1, (2.5, 6.47)), ((-6.6, 3.02), -8.4, -.8, (-3.6, 4.02)), ((-.8, 3.02), -8.4, -.8, (-3.6, 4.02))):
        parts.append((corrugated(eave, r, x0 - .1, x1 + .1), slate))
    parts += ridge_cap(-8.7, 4.3, 2.5, 6.47, 1.75 / 4, 1.75 / 4, '#4d5a61', .11, .42) + ridge_cap(-8.6, -.6, -3.6, 4.02, 1 / 3, 1 / 2.8, '#4d5a61', .11, .36)
    parts += [(p, IRON_LIGHT) for p in gutter(-8.4, -.8, -6.62, 2.8, .3, -1)]
    parts += [(box(x - .5, x + .5, 1.86, 3.14, z, z + .07), IRON) for x in (-6.4, -2.2, 2) for z in (6.3, 6.55, 6.8)]  # louvres
    for x in (2, 4.6):  # ladders up the towers
        parts += [(box(x + s * .22 - .035, x + s * .22 + .035, -5.5, -5.42, .3, 7.6), IRON) for s in (-1, 1)] + [(box(x - .22, x + .22, -5.5, -5.42, z, z + .06), IRON) for z in np.arange(.7, 7.5, .6)]
    parts += [(bar((5.6, -4.2, 1), (6.6, -2, 1), .3), IRON_LIGHT), (box(6.45, 6.75, -2.15, -1.85, .3, 1.15), IRON_LIGHT)]
    parts += [(Pos(x, y, .79) * Rot(0, 90, 0) * Cylinder(.5, 1.1, 14), WHITE) for x, y in ((-7.6, -8), (-6.3, -8), (-5, -8))] + [(Pos(-6.95, -8, 1.6) * Rot(0, 90, 0) * Cylinder(.5, 1.1, 14), WHITE)]  # rolls of paper waiting
    parts += [*gate(('x', 1), 3.8, 1.7, 3.5, 2.6, '#535353')]
    return {'plant': parts}

# --- Heavy industry, metres: X right, Y back, the gate at -Y; larger than life where that makes the trade readable ------
CONCRETE, PALE, CLAD, ASPHALT = '#b4b4b4', '#dbdbdb', '#b0bec5', '#6e6a62'
def lathe(profile, n=20, x=0, y=0):
    """A round shell from (radius, z) rings with n flat sides."""
    rings = [Pos(x, y, z) * RegularPolygon(r, n) for r, z in profile]
    return [loft([a, b], ruled=True) for a, b in zip(rings, rings[1:])]
def wall(side, at, u0, u1, z0, z1, t=.12, back=.3):
    """A flat piece on a wall: side 'x' or 'y' with the sign it faces, at the wall's plane, from u0 to u1 along it."""
    a, b = sorted((at - side[1] * back, at + side[1] * t))
    return box(a, b, u0, u1, z0, z1) if side[0] == 'x' else box(u0, u1, a, b, z0, z1)
def glazing(side, at, u0, u1, z0, z1, bays, rail=True):
    """A white-framed band of windows: posts between the bays, thin bars in them, a sill below."""
    f = lambda a, b, c, d, t, colour: (wall(side, at, a, b, c, d, t), colour)
    parts = [f(u0, u1, z0, z1, .12, WHITE), f(u0 + .16, u1 - .16, z0 + .16, z1 - .16, .15, GLASS), f(u0 - .12, u1 + .12, z0 - .14, z0 + .02, .3, STEEL)]
    edges = np.linspace(u0, u1, bays + 1); middle = [z0 + (z1 - z0) * k for k in ((1 / 3, 2 / 3) if z1 - z0 > 2.2 else (.5,))]
    parts += [f(u - .065, u + .065, z0 + .16, z1 - .16, .23, WHITE) for u in edges[1:-1]] + [f(u - .03, u + .03, z0 + .16, z1 - .16, .19, WHITE) for u in (edges[1:] + edges[:-1]) / 2 if u1 - u0 > 1.05 * bays]
    return parts + ([f(u0 + .16, u1 - .16, z - .03, z + .03, .19, WHITE) for z in middle] if rail else [])
def ribs(side, at, u0, u1, z0, z1, step=2.0, colour=PALE):
    """A clad wall: standing seams with two folds of the sheet between them."""
    n = round((u1 - u0) / step); seams = np.linspace(u0, u1, n + 1); d = (u1 - u0) / n
    return [(wall(side, at, u - .09, u + .09, z0, z1, .16), colour) for u in seams] + [(wall(side, at, u + d * k - .05, u + d * k + .05, z0, z1, .07), CLAD) for u in seams[:-1] for k in (1 / 3, 2 / 3)]
def gate(side, at, u0, u1, h, colour=ASPHALT, light=True):
    """A roller gate in a white frame: slats, a drum box above, a lamp and two bollards."""
    slats = [(wall(side, at, u0, u1, z, z + .06, .22), IRON) for z in np.arange(.75, h - .15, .5)]
    return [(wall(side, at, u0 - .22, u1 + .22, .3, h + .22, .12), WHITE), (wall(side, at, u0, u1, .3, h, .18), colour)] + slats + [(wall(side, at, u0 - .1, u1 + .1, h - .1, h + .42, .42), STEEL)] + [(wall(side, at, (u0 + u1) / 2 - .25, (u0 + u1) / 2 + .25, h + .4, h + .6, .5), '#ffb300')] * light + [(wall(side, at + side[1] * .75, u - .1, u + .1, .2, 1.25, .1, .1), '#ffb300') for u in (u0 - .45, u1 + .45)]
def door(side, at, u0, u1, h=2.6, colour='#985741', light=True):
    """A door for people: frame, leaf with its pane and handle, a step and a lamp, which a canopy leaves no room for."""
    f = lambda a, b, c, d, t, k: (wall(side, at, a, b, c, d, t), k); m = (u0 + u1) / 2
    return [f(u0 - .12, u1 + .12, .3, h + .12, .3, WHITE), f(u0, u1, .3, h, .34, colour), f(u0 + .22, u1 - .22, h - 1.15, h - .25, .37, GLASS), f(u1 - .24, u1 - .12, 1.3, 1.42, .43, STEEL), f(u0 - .3, u1 + .3, .2, .42, 1.0, CONCRETE)] + [f(m - .12, m + .12, h + .3, h + .5, .42, '#ffb300')] * light
def handrail(x0, x1, y0, y1, z, h=1.1, colour='#ffb300'):
    """A rail round a flat roof or platform: top rail, knee rail, posts and a kick board."""
    c = [(x0, y0), (x1, y0), (x1, y1), (x0, y1)]; parts = []
    for level, k, paint in ((h, .05, colour), (h * .52, .035, colour), (.12, .08, IRON)):
        t = min(k, .05)
        parts += [(box(x0 - t, x1 + t, v - t, v + t, z + level - k, z + level + k), paint) for v in (y0, y1)] + [(box(u - t, u + t, y0, y1, z + level - k, z + level + k), paint) for u in (x0, x1)]
    for (ax, ay), (bx, by) in zip(c, c[1:] + c[:1]):
        n = max(1, round(math.hypot(bx - ax, by - ay) / 2.2)); p = lambda i: (ax + (bx - ax) * i / n, ay + (by - ay) * i / n)
        parts += [(box(p(i)[0] - .045, p(i)[0] + .045, p(i)[1] - .045, p(i)[1] + .045, z, z + h), colour) for i in range(n)]
    return parts
def flat_roof(x0, x1, y0, y1, z0, z1):
    """A roof slab with a raised edge round it and the joints of its sheets."""
    e, t = .22, .26; n = max(1, round((x1 - x0) / 3.2))
    o = .04; edge = [(box(x0 - o, x1 + o, *sorted((v - k * o, v + k * t)), z1 - .14, z1 + e), '#7a766e') for v, k in ((y0, 1), (y1, -1))] + [(box(*sorted((u - k * o, u + k * t)), y0 + t, y1 - t, z1 - .14, z1 + e), '#7a766e') for u, k in ((x0, 1), (x1, -1))]
    return [(box(x0, x1, y0, y1, z0, z1), ASPHALT)] + edge + [(box(u - .05, u + .05, y0 + t, y1 - t, z1 - .02, z1 + .035), '#7a766e') for u in np.linspace(x0, x1, n + 1)[1:-1]]
def climb(x, y, z0, z1, turn=0, r=0, colour='#ffb300', cage=True, ties=None):
    """A caged ladder on a round wall: r is the wall's radius round (x, y), turn the side it is on in degrees, ties the heights of its brackets."""
    a = math.radians(turn); out = np.array([math.cos(a), math.sin(a), 0]); along = np.array([-out[1], out[0], 0]); c = np.array([x, y, 0]) + out * (r + .22); p = lambda s, o, z: tuple(c + along * s + out * o + (0, 0, z))
    brackets = np.linspace(z0 + .6, z1 - .6, max(2, round((z1 - z0) / 5))) if ties is None else ties
    parts = [(bar(p(s, 0, z0), p(s, 0, z1), .07), colour) for s in (-.25, .25)] + [(bar(p(-.25, 0, z), p(.25, 0, z), .05), colour) for z in np.arange(z0 + .4, z1, .55)] + [(bar(p(-.25, 0, z), p(.25, 0, z), .08), colour) for z in brackets] + [(bar(p(e, -.24 - r * .04, z), p(e, 0, z), .06, .06), colour) for z in brackets for e in (-.25, .25)]
    if cage and z1 - z0 > 5:
        hoops = np.linspace(z0 + 2.4, z1, max(2, round((z1 - z0 - 2.4) / 2) + 1)); q = [(-.32, 0), (-.34, .5), (0, .72), (.34, .5), (.32, 0)]
        parts += [(bar(p(*u, z), p(*v, z), .06), colour) for z in hoops for u, v in zip(q, q[1:])] + [(bar(p(*u, hoops[0]), p(*u, hoops[-1]), .05), colour) for u in q[1:4]]
    return parts
def pipeline(points, r, colour, n=10, joint=4.5):
    """A round main along points: elbows at its corners, flanges at the ends and along the way."""
    p = [np.array(q, float) for q in points]; parts = [(tube(a, b, r, n), colour) for a, b in zip(p, p[1:])] + [(Pos(*q) * Sphere(r * 1.12, arc_size2=90), colour) for q in p[1:-1]]
    for a, b in zip(p, p[1:]):
        d = b - a; l = float(np.linalg.norm(d)); d = d / l
        for k in np.linspace(min(.12, l * .2), l - min(.12, l * .2), max(2, round(l / joint) + 1)): parts.append((tube(a + d * (k - .06), a + d * (k + .06), r * 1.28, n), STEEL))
    return parts
def crawler(x, y, half, R, w, frame='#ffb300', z=.2, wheels=5, shoes=None):
    """One crawler track along X: a rounded belt with its shoes, sprocket and idler, road wheels under a side frame, two return rollers."""
    c = z + R; t = .16; arc = lambda q, n=9: [(x + k * half + q * math.sin(a), c - q * math.cos(a)) for k, lo in ((1, 0), (-1, math.pi)) for a in np.linspace(lo, lo + math.pi, n)]
    parts = [(prism(arc(R - .1), y - w / 2, y + w / 2) - prism(arc(R - .1 - t), y - w, y + w), DARK)]
    length = 4 * half + 2 * math.pi * R; n = shoes or 2 * round(length / .56 / 2); step = length / n
    for i in range(n):  # a shoe is a plate with one grouser
        u = (i + .5) * step; run = 2 * half; bend = math.pi * R
        if u < run: p, a = (x - half + u, c - R), 0
        elif u < run + bend: q = (u - run) / R; p, a = (x + half + R * math.sin(q), c - R * math.cos(q)), q
        elif u < 2 * run + bend: p, a = (x + half - (u - run - bend), c + R), math.pi
        else: q = (u - 2 * run - bend) / R; p, a = (x - half - R * math.sin(q), c + R * math.cos(q)), math.pi + q
        place = Pos(p[0], y, p[1]) * Rot(0, -math.degrees(a), 0)
        parts += [(place * Pos(0, 0, .06) * Box(step * .84, w + .12, .1), IRON), (place * Pos(step * .22, 0, .0) * Box(.09, w + .12, .1), DARK)]
    disc = lambda u, v, q, k, colour, m=16: (across(u, y, v, q, k, m), colour)
    for k in (-1, 1):
        e = x + k * half; parts += [disc(e, c, R - .28, w * .74, IRON_LIGHT, 20), disc(e, c, R * .62, w * .84, frame), disc(e, c, R * .3, w * .96, HUB, 12)]
        parts += [(across(e + R * .46 * math.cos(a), y, c + R * .46 * math.sin(a), R * .07, w * .9, 6), DARK) for a in np.arange(6) * math.pi / 3]
    q = min(R * .46, half * .92 / wheels)
    for u in np.linspace(x - half + R * .62, x + half - R * .62, wheels): parts += [disc(u, z + .26 + q, q, w * .74, IRON_LIGHT), disc(u, z + .26 + q, q * .62, w * .8, DARK), disc(u, z + .26 + q, q * .36, w * .9, HUB, 8)]
    parts += [disc(u, c + R - .26 - R * .16, R * .16, w * .74, IRON_LIGHT, 10) for u in (x - half * .4, x + half * .4)]
    f = chamfer(box(x - half * .8, x + half * .8, y - w * .43, y + w * .43, c - R * .12, c + R * .36).edges().filter_by(Axis.Y), R * .16)
    return parts + [(f, frame), (box(x - half * .5, x + half * .5, y - w * .46, y + w * .46, c, c + R * .24), DARK)] + [(box(u - .07, u + .07, y - w * .34, y + w * .34, c + R * .3, c + R - .5), frame) for u in (x - half * .4, x + half * .4)]
def conveyor(a, b, w, colour, h=.7, legs=(), chute=True):
    """An open belt conveyor from a to b (points on its belt): lattice sides, belt over idlers, drums at both ends, a hood over the head at b."""
    a, b = np.array(a, float), np.array(b, float); d = b - a; l = float(np.linalg.norm(d)); flat = np.array([d[0], d[1], 0]) / math.hypot(d[0], d[1]); off = np.array([-flat[1], flat[0], 0])
    p = lambda k, side, z: tuple(a + d * k + off * side * w / 2 + (0, 0, z)); n = max(2, round(l / (h * 1.5))); parts = []
    for e in (-1, 1):
        parts += [(bar(p(0, e, z), p(1, e, z), .14), colour) for z in (-.06, -h)] + [(bar(p(i / n, e, -.06 if i % 2 else -h), p((i + 1) / n, e, -h if i % 2 else -.06), .09), colour) for i in range(n)]
        parts += [(bar(p(k, e, -h), p(k, e, -.06), .12), colour) for k in (0, 1)]
    parts += [(bar(p(i / n, -1, -h), p(i / n, 1, -h), .09), colour) for i in range(n + 1)] + [(bar(p(0, 0, .06), p(1, 0, .06), w * .8, .07), DARK), (bar(p(0, 0, -.3), p(1, 0, -.3), w * .8, .05), DARK)]
    parts += [(tube(p(k, -.96, -.03), p(k, .96, -.03), .07, 6), HUB) for k in np.linspace(.08, .92, max(2, round(l / 1.4)))] + [(tube(p(k, -1.12, -.12), p(k, 1.12, -.12), .2, 12), IRON) for k in (0, 1)]
    if chute: parts += [(bar(p(1 - .5 / l, 0, .38), p(1 + .45 / l, 0, .38), w * 1.02, .6), colour), (bar(p(1 + .24 / l, 0, -.05), p(1 + .24 / l, 0, -h - .5), w * .7, .42), IRON)]
    for k in legs:
        low = (a + d * k)[2] - h; foot = lambda e, z: tuple(np.append((a + d * k + off * e * (w / 2 + low * .1 * (1 - z / low)))[:2], z)); m = low * .5
        parts += [(bar(foot(e, .2), foot(e, low + .05), .2), IRON) for e in (-1, 1)] + [(bar(foot(-1, m), foot(1, m), .14), IRON), (bar(foot(-1, .5), foot(1, m), .11), IRON), (bar(foot(-1, m), foot(1, low), .11), IRON)] + [(Pos(*foot(e, .2)[:2], .34) * Box(.6, .6, .28), CONCRETE) for e in (-1, 1)]
    return parts
def vent(x, y, z, k=.9):
    """A roof ventilator: a louvred box on its curb with a fan on top."""
    parts = [(box(x - k - .1, x + k + .1, y - k - .1, y + k + .1, z - .06, z + .16), IRON), (box(x - k, x + k, y - k, y + k, z + .1, z + 1, .07), PALE), (rod(x, y, z + .95, z + 1.2, k * .68, 14), STEEL), (rod(x, y, z + 1.1, z + 1.23, k * .56, 14), IRON), (rod(x, y, z + 1.1, z + 1.3, k * .16, 8), STEEL)]
    for side, at, m in ((('y', -1), y - k, x), (('y', 1), y + k, x), (('x', -1), x - k, y), (('x', 1), x + k, y)): parts += [(wall(side, at, m - k * .72, m + k * .72, z + .3, z + .85, .02), IRON)] + [(wall(side, at, m - k * .72, m + k * .72, q, q + .06, .06), STEEL) for q in (z + .38, z + .54, z + .7)]
    return parts
def cowl(x, y, z, r, h):
    """A round exhaust on a roof: flashing, pipe, rain cap on its stays."""
    return [(rod(x, y, z - .1, z + .16, r * 1.35, 14), IRON), (rod(x, y, z, z + h, r, 14), STEEL), (rod(x, y, z + h * .55, z + h * .55 + .1, r * 1.08, 14), HUB), (rod(x, y, z + h - .02, z + h + .16, r * .6, 10), IRON), (lathe([(r * 1.4, z + h + .12), (r * 1.4, z + h + .24), (r * .3, z + h + .5)], 14, x, y)[0], IRON), (lathe([(r * 1.4, z + h + .24), (r * .3, z + h + .5)], 14, x, y)[0], IRON)]
def girder(x0, x1, y0, y1, z0, z1, colour, dark, step=1.6):
    """A crane girder along Y: flanges, web stiffeners and the rail on top."""
    m = (x0 + x1) / 2
    return [(box(x0 + .06, x1 - .06, y0, y1, z0, z1), colour), (box(x0, x1, y0 - .02, y1 + .02, z0 - .02, z0 + .12), colour), (box(x0, x1, y0 - .02, y1 + .02, z1 - .12, z1 + .02), colour), (box(m - .07, m + .07, y0 + .3, y1 - .3, z1, z1 + .12), IRON)] + [(box(x0 + .02, x1 - .02, v - .04, v + .04, z0 + .05, z1 - .05), dark) for v in np.linspace(y0 + .4, y1 - .4, round((y1 - y0) / step) + 1)]
def vessel(profile, colours, x, y, n=18): return [(q, c) for q, c in zip(lathe(profile, n, x, y), colours)]
def belt(x0, x1, y0, y1, z0, z1, t, colour):
    """A coloured band all round a building, closed at the corners."""
    return [(box(x0 - t, x1 + t, y0 - t, y1 + t, z0, z1), colour)]
def gallery(a, b, w=2.6, h=2.6, colour=CLAD, legs=(.33, .67)):
    """A covered conveyor bridge between two walls: a and b lie in the walls' planes, on its middle line. Its ends are cut plumb and stand in a frame, so
    the walls must face along it and reach past the frame, .45 m to the sides and .8 m above the roof. legs are the places of the trestles, 0 to 1."""
    a, b = np.array(a, float), np.array(b, float); d = b - a; run = math.hypot(d[0], d[1]); flat = np.array([d[0], d[1], 0]) / run; off = np.array([-flat[1], flat[0], 0])
    m = d[2] / run; k = math.hypot(1, m); half = h / 2 * k; z = lambda u: a[2] + m * u
    def side(points, width):  # a side view (metres along the bridge, height) pushed across it
        o = a + off * width / 2; return extrude(Plane((o[0], o[1], 0), x_dir=tuple(flat), z_dir=tuple(-off)) * Polygon(*points, align=None), width)
    band = lambda u0, u1, low, high: [(u0, z(u0) + low), (u1, z(u1) + low), (u1, z(u1) + high), (u0, z(u0) + high)]
    parts = [(side(band(-.2, run + .2, -half, half), w), colour), (side(band(-.2, run + .2, half - .05, half + .28 * k), w + .5), ASPHALT), (side(band(.9, run - .9, 0, .7 * k), w + .12), GLASS)]
    # Window posts and frame, standing seams of the walls and the roof, a cable tray under the belly.
    bays = np.linspace(.9, run - .9, max(2, round((run - 1.8) / 1.3)) + 1)
    parts += [(side(band(u - .06, u + .06, -.02, .72 * k), w + .2), WHITE) for u in bays] + [(side(band(.84, run - .84, q - .05 * k, q + .05 * k), w + .22), WHITE) for q in (0, .7 * k)]
    parts += [(side(band(u - .05, u + .05, -half + .02, -.1), w + .12), PALE) for u in bays] + [(side(band(u - .06, u + .06, half, half + .36 * k), w + .56), '#7a766e') for u in bays[::2]] + [(side(band(.6, run - .6, -half - .16, -half + .02), w * .5), IRON)]
    for u0, u1 in ((-.25, .4), (run - .4, run + .25)): parts.append((side([(u0, min(z(u0), z(u1)) - half - .3), (u1, min(z(u0), z(u1)) - half - .3), (u1, max(z(u0), z(u1)) + half + .28 * k + .3), (u0, max(z(u0), z(u1)) + half + .28 * k + .3)], w + .9), PALE))
    for t in legs:
        p = a + d * t; low = p[2] - half
        for s in (-1, 1):
            foot, head = p + off * s * (w * .5 + p[2] * .04), p + off * s * w * .4
            parts += [(bar((foot[0], foot[1], .2), (head[0], head[1], low + .3), .4), IRON), (Pos(foot[0], foot[1], .4) * Box(1, 1, .4), CONCRETE)]
        at = lambda e, q: tuple(np.append(p[:2] + off[:2] * e * (w * .5 + p[2] * .04 + (w * .4 - w * .5 - p[2] * .04) * (q - .2) / (low + .1)), q)); levels = np.linspace(.9, low - .3, max(2, round(low / 3.4)) + 1)
        for q, top in zip(levels, levels[1:]): parts += [(bar(at(-1, top), at(1, top), .2), IRON), (bar(at(-1, q), at(1, top), .16), IRON), (bar(at(1, q), at(-1, top), .16), IRON)]
    return parts
def cooling_tower(x, y, r=10, h=36, n=28):
    """A natural-draught tower: hyperbolic shell on slanted legs above its basin, open at the top."""
    k = lambda z: math.sqrt(1 + ((z - h * .74) / (h * .52)) ** 2) * r * .565
    levels = [4.2] + [h * f for f in (.2, .31, .42, .53, .64, .74, .82, .9, 1)]; neck = levels[-2]
    parts = [(q, PALE) for q in lathe([(k(z), z) for z in levels], n, x, y)[:-1]]
    top, lid = lathe([(k(neck), neck), (k(h), h)], n, x, y)[0], h - 3.2
    mouth = Pos(x, y, lid) * extrude(RegularPolygon(k(h) - .75, n), 5); disc = lambda q, z, t: Pos(x, y, z) * extrude(RegularPolygon(q, n), t)
    parts += [(top - mouth, PALE), (disc(k(h) - .7, lid, .12), IRON), (Pos(x, y, h - .1) * (extrude(RegularPolygon(k(h) + .3, n), .5) - extrude(RegularPolygon(k(h) - .75, n), .5)), WHITE)]
    parts += [(disc(k(4.2) + .3, 4.0, .55), CONCRETE), (disc(k(h * .9) + .12, h * .9 - .2, .4), CONCRETE), (disc(k(1) - 1.2, 1.2, 2.9), IRON)]
    parts += [(disc(k(0) + .7, .2, .5), CONCRETE), (disc(k(0) + .6, .2, 1.0) - disc(k(0) + .2, .8, 1), CONCRETE), (disc(k(0) + .25, .8, .25), '#4fc3f7')]
    at = lambda i, rr, z: (x + rr * math.cos(2 * math.pi * i / n), y + rr * math.sin(2 * math.pi * i / n), z)
    for i in range(0, n, 2): parts += [(bar(at(i + 1, k(1.5), 1.0), at(i + 1 + e, k(4.2) - .25, 4.4), .42), CONCRETE) for e in (-1, 1)]
    # A stair of rungs follows the shell up to the rim; red lamps stand on it.
    turn = -math.pi / 2; p = lambda e, z: (x + (k(z) + .22) * math.cos(turn) + e * .28, y + (k(z) + .22) * math.sin(turn), z); steps = np.linspace(4.6, h, 13)
    parts += [(bar(p(e, a), p(e, b), .09), IRON) for e in (-1, 1) for a, b in zip(steps, steps[1:])] + [(bar(p(-1, z), p(1, z), .07), IRON) for z in np.arange(5, h, 1.0)]
    return parts + [(Pos(*at(i, k(h), h + .65)) * Box(.4, .4, .5), '#ff5722') for i in range(0, n, 7)]
def stack(x, y, h, r0, r1, bands=7, n=20, base=CONCRETE):
    """A chimney with aviation bands and two platforms, a caged ladder up its side and a lined mouth."""
    z = np.linspace(h * .3, h, bands + 1); rad = lambda q: r0 + (r1 - r0) * q / h; disc = lambda q, a, t: Pos(x, y, a) * extrude(RegularPolygon(q, n), t)
    parts = [(lathe([(r0, .2), (rad(z[0]), z[0])], n, x, y)[0], base), (disc(r0 * 1.12, .2, .7), CONCRETE), (box(x - .7, x + .7, y - r0 - .12, y, .9, 3.3), IRON)]
    parts += [(lathe([(rad(a), a), (rad(b), b)], n, x, y)[0], RED if i % 2 == 0 else WHITE) for i, (a, b) in enumerate(zip(z, z[1:]))]
    parts += [(disc(rad(q) + .07, q - .12, .24), CONCRETE) for q in np.linspace(h * .07, h * .3, 4)]
    for q in (h * .62, h - 2.2):
        ring = lambda i, k=.9: (x + (rad(q) + k) * math.cos(2 * math.pi * i / n), y + (rad(q) + k) * math.sin(2 * math.pi * i / n))
        parts += [(disc(rad(q) + 1.0, q, .16), IRON)] + [(bar((*ring(i, 0), q - .8), (*ring(i), q), .12), IRON) for i in range(0, n, 2)] + [(bar((*ring(i), q + .16), (*ring(i), q + 1.2), .08), '#ffb300') for i in range(0, n, 2)]
        parts += [(bar((*ring(i), q + g), (*ring(i + 1), q + g), .08), '#ffb300') for i in range(n) for g in (.65, 1.2)]
    lean = [np.array([x + rad(q) + .2, y, q]) for q in (1, h - 2.2)]; run = lean[1] - lean[0]
    parts += [(bar(tuple(lean[0] + (0, e, 0)), tuple(lean[1] + (0, e, 0)), .08), IRON) for e in (-.25, .25)] + [(bar(tuple(lean[0] + run * k + (0, -.25, 0)), tuple(lean[0] + run * k + (0, .25, 0)), .06), IRON) for k in np.arange(.5, h - 3.4, .8) / (h - 3.2)]
    return parts + [(disc(r1 + .12, h - .5, .3), CONCRETE), (disc(r1 * .82, h - .05, .12), BLACK)]
def pylon(x, y, h=19, arms=((11.5, 4.2), (15, 3.2))):
    """A lattice mast of the power line, its arms along X: four legs meet in one peak, a frame ties them at every arm."""
    foot, waist, neck = 1.7, .5, arms[-1][0] + .9
    k = lambda z: foot + (waist - foot) * z / neck
    corner = lambda s, t, z: (x + s * k(z), y + t * k(z), z)
    parts = [(bar(corner(s, t, .2), corner(s, t, neck), .26), IRON_LIGHT) for s in (-1, 1) for t in (-1, 1)]
    parts += [(bar(corner(s, t, neck - .1), (x + s * .05, y + t * .05, h), .22), IRON_LIGHT) for s in (-1, 1) for t in (-1, 1)] + [(box(x - .22, x + .22, y - .22, y + .22, h - .45, h + .15), IRON_LIGHT)]
    levels = [.4, 4.5, 8.2] + [a[0] for a in arms] + [neck]
    for z in levels[1:]:
        parts += [(bar(corner(-1, t, z), corner(1, t, z), .2), IRON_LIGHT) for t in (-1, 1)] + [(bar(corner(s, -1, z), corner(s, 1, z), .2), IRON_LIGHT) for s in (-1, 1)]
    for a, b in zip(levels, levels[1:-1]):
        parts += [(bar(corner(-1, t, a), corner(1, t, b), .16), IRON_LIGHT) for t in (-1, 1)] + [(bar(corner(s, 1, a), corner(s, -1, b), .16), IRON_LIGHT) for s in (-1, 1)]
    for z, w in arms:
        for t in (-1, 1): parts += [(bar(corner(s, t, z), (x + s * w, y + t * .08, z), .2), IRON_LIGHT) for s in (-1, 1)]
        parts += [(bar((x + s * k(z + .9), y, z + .9), (x + s * w, y, z + .05), .16), IRON_LIGHT) for s in (-1, 1)] + [(bar((x - k(z + .9), y, z + .9), (x + k(z + .9), y, z + .9), .16), IRON_LIGHT)]
        parts += [(rod(x + s * (w - .15), y, z - 1.3, z + .05, .22, 6), '#985741') for s in (-1, 1)]
    return parts
def transformer(x, y):
    """A power transformer: tank, cooling fins, conservator, ribbed bushings and its cabinet."""
    parts = [(box(x - 1.7, x + 1.7, y - 1.1, y + 1.1, .5, 3.1, .12), '#90a4ae'), (box(x - 2, x + 2, y - 1.4, y + 1.4, .2, .5), CONCRETE), (box(x - 1.78, x + 1.78, y - 1.18, y + 1.18, 2.85, 3.0), '#7b8f9a')]
    parts += [(box(x - 1.5 + i * .31, x - 1.38 + i * .31, y + s * 1.1 - .5, y + s * 1.1 + .5, .8, 2.75), '#7b8f9a') for i in range(10) for s in (-1, 1)]
    for i in (-1, 0, 1): parts += [(rod(x + i, y - .2, 3.0, 4.6, .1, 6), '#985741')] + [(rod(x + i, y - .2, 3.15 + k * .26, 3.27 + k * .26, .23, 8), '#985741') for k in range(5)] + [(rod(x + i, y - .2, 4.55, 4.8, .06, 6), STEEL)]
    parts += [(Pos(x, y + .75, 3.6) * Rot(0, 90, 0) * Cylinder(.35, 2.4, 12), '#7b8f9a')] + [(box(x + i * .8 - .12, x + i * .8 + .12, y + .55, y + .95, 3, 3.5), '#7b8f9a') for i in (-1, 1)]
    return parts + [(box(x + 1.7, x + 2.0, y - .5, y + .5, 1, 2.3), PALE), (box(x + 1.98, x + 2.03, y - .35, y + .35, 1.5, 2.1), '#ffb300')]
def plot(half):
    """The four corner stones of a square plot. The game lays the yard and plants the hedge or fence round it; the stones hold the
    plant at its size and place in the plot. Plants are drawn standing at .2 and written standing on the ground."""
    return [(box(x * half - (x > 0) * .5, x * half + (x < 0) * .5, y * half - (y > 0) * .5, y * half + (y < 0) * .5, .2, .27), CONCRETE) for x in (-1, 1) for y in (-1, 1)]
def lodge(x, y, accent):
    """The gatekeeper's box. No barrier: in the game the plot is open along its road."""
    parts = [(box(x - 1.45, x + 1.45, y - 1.45, y + 1.45, .2, .4), CONCRETE), (box(x - 1.3, x + 1.3, y - 1.3, y + 1.3, .4, 3), PALE), (box(x - 1.7, x + 1.7, y - 1.7, y + 1.7, 3, 3.22), accent), (box(x - 1.5, x + 1.5, y - 1.5, y + 1.5, 3.2, 3.36), WHITE), (box(x - 1.38, x + 1.38, y - 1.38, y + 1.38, 1.4, 1.5), accent)]
    for side, at, m in ((('y', -1), y - 1.3, x), (('y', 1), y + 1.3, x), (('x', -1), x - 1.3, y)): parts += glazing(side, at, m - 1.05, m + 1.05, 1.62, 2.75, 2, False)
    return parts + door(('x', 1), x + 1.3, y - .5, y + .5, 2.5, accent) + [(box(x - .5, x + .4, y - .4, y + .4, 3.34, 3.75), STEEL), (rod(x + .9, y + .9, 3.3, 5, .04, 5), IRON)]
def roll(x, y, z, r, w, axis='y', paper=WHITE):
    """A roll of paper with its core showing, lying along an axis or standing."""
    turn = {'y': Rot(90, 0, 0), 'x': Rot(0, 90, 0), 'z': Rot(0, 0, 0)}[axis]
    return [(Pos(x, y, z) * turn * Cylinder(r, w, 20), paper), (Pos(x, y, z) * turn * Cylinder(r * .97, w * .34, 20), PALE), (Pos(x, y, z) * turn * Cylinder(r * .62, w + .08, 16), PALE), (Pos(x, y, z) * turn * Cylinder(r * .22, w + .16, 8), '#a9784f')]
def log_pile(x, y, length, r, rows, base=.25):
    """Round timber along X, stacked; the ends show fresh wood."""
    parts = []
    for k in range(rows):
        n = rows + 2 - k
        for i in range(n):
            v, z = y + (i - (n - 1) / 2) * 2 * r, base + r + k * r * 1.74; q = r * (.88 + .12 * ((i * 7 + k * 3) % 4) / 3)
            shift = .25 * ((i * 5 + k) % 3 - 1)
            parts += [(Pos(x + shift, v, z) * Rot(0, 90, 0) * Cylinder(q, length, 10), ('#74502f', '#8c6a48', '#66462b')[(i + 2 * k) % 3]), (Pos(x + shift, v, z) * Rot(0, 90, 0) * Cylinder(q * .82, length + .08, 8), LOG_END)]
    return parts
def lumber(x, y, l, w, packs, base=.3):
    """Packs of sawn boards on bearers, tied with straps, in tones of fresh wood."""
    parts, z, n = [], base, 5
    for k in range(packs):
        parts += [(box(x + u * l - .1, x + u * l + .1, y - w / 2, y + w / 2, z, z + .18), '#74502f') for u in (-.36, 0, .36)]; z += .18
        for i in range(4):
            for j in range(n):
                e = .04 * ((i * 3 + j * 5 + k) % 4); v = y - w / 2 + j * w / n
                parts.append((box(x - l / 2 + e, x + l / 2 - .12 + e, v, v + w / n - .035, z + i * .225, z + i * .225 + .2), ('#fec19b', '#fba67d', '#ffcc80')[(i + 2 * j + k) % 3]))
        z += .88; parts += [(box(x + u * l - .04, x + u * l + .04, y - w / 2 - .025, y + w / 2 + .025, z - .88, z + .015), IRON) for u in (-.25, .25)]
    return parts
def heap(points, h, x=0, y=0, k=.3):
    """A loose pile: a polygon drawn up to a ridge in uneven slopes."""
    p = [np.array(q, float) for q in points]; c = np.mean(p, axis=0)
    while len(p) < 14: p = [q for a, b in zip(p, p[1:] + p[:1]) for q in (a, (a + b) / 2)]
    level = lambda t, z, i: Pos(x, y, z) * Polygon(*[tuple(c + (q - c) * t * (1 + (i > 0) * .07 * math.sin(2.4 * j + 1.9 * i))) for j, q in enumerate(p)], align=None)
    faces = [level(t, z, i) for i, (t, z) in enumerate(((1, .25), (.8 + .2 * k, h * .3), (.52 + .5 * k, h * .62), (.24 + .76 * k, h * .88), (k * .75, h)))]
    return [loft([a, b], ruled=True) for a, b in zip(faces, faces[1:])]
def power_station():
    """The large coal-fired station on a 4x4 plot: cooling towers, boiler house, banded stack, coal yard and power line."""
    accent, deep = '#fb8c00', '#e65100'
    body = [*plot(29.5), (box(-29.5, 13.5, -15.6, -10.4, .2, .3), ASPHALT)]
    body += cooling_tower(-18.6, 17.6, 9.6, 38) + cooling_tower(-18.6, -1.4, 8.4, 33)
    # Boiler house: the tallest block, with the bunker bay beside it.
    x0, x1, y0, y1, top = -5.5, 9.5, 4, 18, 35
    body += [(box(x0, x1, y0, y1, .2, top), CLAD), (box(x0 - .25, x1 + .25, y0 - .25, y1 + .25, .2, 2.4), CONCRETE), *flat_roof(x0 - .35, x1 + .35, y0 - .35, y1 + .35, top, top + .9)]
    for side, at, a, b in ((('y', -1), y0, x0, x1), (('y', 1), y1, x0, x1), (('x', 1), x1, y0, y1), (('x', -1), x0, y0, y1)):
        body += ribs(side, at, a + .2, b - .2, 2.4, top, 2.1)
    body += belt(x0, x1, y0, y1, 25.4, 29.2, .26, accent) + belt(x0, x1, y0, y1, 24.4, 25, .26, deep)
    for at, side in ((y0, ('y', -1)), (y1, ('y', 1))): body += glazing(side, at - side[1] * -.2, x0 + 6, x0 + 9, 15.6, 33.4, 1, False) + [(wall(side, at, x0 + 6.2, x0 + 8.8, z, z + .3, .5), WHITE) for z in np.arange(18, 33, 2.6)]
    body += handrail(x0 + .2, x1 - .2, y0 + .2, y1 - .2, top + .9)
    body += [(box(-3.6, 1.4, 8, 15, top + .8, top + 4.2), PALE), *flat_roof(-3.9, 1.7, 7.7, 15.3, top + 4.2, top + 4.7)] + [p for q in (8, 11, 14) for p in cowl(5.2, q, top + .9, .7, 2.3)] + vent(-1.1, 11.5, top + 4.7, 1.1) + ribs(('y', -1), 8, -3.5, 1.3, top + .9, top + 4.2, 1.2) + ribs(('x', 1), 1.4, 8.1, 14.9, top + .9, top + 4.2, 1.36)
    # Turbine hall across the front, a long window band under a shallow roof.
    hx0, hx1, hy0, hy1, eave = -8.5, 13.5, -9.6, 4, 12
    body += [(box(hx0, hx1, hy0, hy1, .2, eave), PALE), (box(hx0 - .2, hx1 + .2, hy0 - .2, hy1 + .2, .2, 1.6), CONCRETE), (gable_wall(hy0, hy1, eave - .1, (hy0 - .7, eave - .1), ((hy0 + hy1) / 2, eave + 2.95), hx0, hx1, (hy1 + .1, eave - .1)), PALE)]
    mid = (hy0 + hy1) / 2
    body += [(corrugated((hy0 - .7, eave - .1), (mid, eave + 2.95), hx0 - .6, hx1 + .6, 1.3, .24), '#7b8f9a'), (corrugated((hy1 + .1, eave - .1), (mid, eave + 2.95), hx0 - .6, hx1 + .6, 1.3, .24), '#7b8f9a')] + ridge_cap(hx0 - .75, hx1 + .75, mid, eave + 2.95, 3.05 / (mid - hy0 + .7), 3.05 / (hy1 + .1 - mid), '#5f6f78', .24, .8)
    body += lantern(hx0 + 1.6, hx1 - 1.6, mid, eave + 2.3, eave + 4.1, half=1.2) + eaves(hx0, hx1, hy0, hy0 + 1, eave + .04)[:5]
    body += glazing(('y', -1), hy0, hx0 + 1, hx1 - 1, 6.4, 9.6, 9) + [(wall(('y', -1), hy0, hx0 - .1, hx1 + .1, 10.4, 11.4, .2), accent)] + gate(('y', -1), hy0, -.3, 4.3, 5, accent)
    body += gate(('x', 1), hx1, -5.2, -.8, 6, accent) + glazing(('x', 1), hx1, -8.4, 2.6, 8, 10.4, 4) + door(('y', -1), hy0 - .18, -6.6, -5.3, 2.7) + door(('y', -1), hy0 - .18, 9.4, 10.7, 2.7)
    body += [p for u in (-4.5, 2.5, 9.5) for p in cowl(u, mid, eave + 4.5, .55, 1.0)]
    # Flue-gas path: precipitator on hoppers, ducts, stack.
    body += [(box(-4.6, 6.6, 20.2, 27.4, 7.4, 16.6), CLAD), *flat_roof(-4.9, 6.9, 19.9, 27.7, 16.6, 17.2)] + ribs(('y', 1), 27.4, -4.4, 6.4, 7.4, 16.6, 2.16) + ribs(('x', -1), -4.6, 20.4, 27.2, 7.4, 16.6, 2.26)
    for u in (-2.7, 1, 4.7): body += [(loft_box((u - .5, u + .5, v - .5, v + .5, 3.6), (u - 1.75, u + 1.75, v - 1.7, v + 1.7, 7.5)), CONCRETE) for v in (22, 25.6)]
    body += [(box(u - .25, u + .25, v - .25, v + .25, .2, 7.5), IRON) for u in (-4.3, -.85, 2.85, 6.3) for v in (20.5, 27.1)]
    body += [(box(-2, 4, 17.8, 20.4, 10.4, 15), CONCRETE), (bar((6.4, 23.8, 11), (14.2, 23.8, 11), 3.4, 4), CONCRETE)] + handrail(-4.6, 6.6, 20.2, 27.4, 17.2)
    body += stack(16, 23.8, 60, 3.3, 2.1)
    # Coal: transfer tower, bridge across to the bunker bay, reclaimer over the yard.
    tx0, tx1, ty0, ty1, head = 20.4, 26, 10.4, 16, 19.6
    body += [(box(tx0, tx1, ty0, ty1, .2, head), CLAD), (box(tx0 - .2, tx1 + .2, ty0 - .2, ty1 + .2, .2, 1.4), CONCRETE), *flat_roof(tx0 - .3, tx1 + .3, ty0 - .3, ty1 + .3, head, head + .6)] + belt(tx0, tx1, ty0, ty1, 9.2, 10.8, .26, accent)
    for side, at, p, q in ((('y', -1), ty0, tx0, tx1), (('y', 1), ty1, tx0, tx1), (('x', 1), tx1, ty0, ty1), (('x', -1), tx0, ty0, ty1)): body += ribs(side, at, p + .15, q - .15, 10.8, head, 1.75)
    body += glazing(('x', 1), tx1, 11.4, 15, 3, 5, 3) + gate(('y', -1), ty0, 21.7, 24.7, 4) + handrail(tx0, tx1, ty0, ty1, head + .6)
    body += gallery((tx0, 13.2, 16.4), (11.8, 13.2, 23.2), legs=(.5,))
    body += [(box(9, 11.8, 10.2, 16.2, 20.2, 29.8), CLAD), *flat_roof(9, 12.1, 9.9, 16.5, 29.8, 30.4)] + ribs(('y', -1), 10.2, 9.9, 11.65, 20.2, 29.8, 1.75) + ribs(('y', 1), 16.2, 9.9, 11.65, 20.2, 29.8, 1.75)
    body += [(box(17.2, 29, y - .35, y + .35, .2, .55), IRON) for y in (-13.6, 8.6)]
    gx = 22.9
    body += [(box(u - .35, u + .35, v - .35, v + .35, .5, 11), accent) for u in (17.5, 28.4) for v in (-3.4, .6)] + [(box(16.6, 29.3, -2.2, -.6, 10.6, 12.4), accent), (box(16.5, 29.4, -2.32, -.48, 10.55, 10.75), deep), (box(16.5, 29.4, -2.32, -.48, 12.25, 12.45), deep), (box(gx - 1.4, gx + 1.4, -3, .2, 12.45, 14.4, .1), WHITE), (box(gx - 1.55, gx + 1.55, -3.15, .35, 14.4, 14.6), deep)] + glazing(('y', -1), -3, gx - 1.2, gx + 1.2, 12.9, 14.1, 2, False) + glazing(('x', -1), gx - 1.4, -2.7, -.1, 12.9, 14.1, 2, False) + glazing(('x', 1), gx + 1.4, -2.7, -.1, 12.9, 14.1, 2, False) + [(box(q - .05, q + .05, -2.26, -.54, 10.7, 12.3), deep) for q in np.linspace(17, 28.9, 9)] + [(bar((u, -3.4, 4.8), (u, .6, 4.8), .4), accent) for u in (17.5, 28.4)] + [(bar((u, -3.4, .9), (u, .6, 4.7), .24), deep) for u in (17.5, 28.4)] + handrail(gx + 1.7, 29.2, -2.1, -.7, 12.45) + climb(28.4, -3.75, 1.3, 11.5, -90, 0, cage=False)
    body += [(box(u - .6, u + .6, -4, 1.2, .5, 1.3), IRON) for u in (17.5, 28.4)] + [(rod(gx + s * .5, -1.4, 7.2, 10.7, .09, 4), BLACK) for s in (-1, 1)] + [(loft_box((gx - .6, gx + .6, -2, -.8, 5.6), (gx - 1.5, gx + 1.5, -2.6, -.2, 7.3)), IRON)]
    # Switchyard and line out, bottom right.
    body += [(box(14.6, 29, -28.8, -16.4, .2, .34), CONCRETE)] + [p for u in (17.6, 22.2, 26.8) for p in transformer(u, -18.8)]
    body += [(box(u - .2, u + .2, -22.4, -22, .3, 8), IRON_LIGHT) for u in (15.4, 21.8, 28.2)] + [(box(15.2, 28.4, -22.45, -21.95, 7.6, 8.2), IRON_LIGHT)] + [(rod(u, -22.2, 6.5, 7.7, .2, 6), '#985741') for u in (17.2, 19.4, 24, 26.2)]
    body += pylon(21.8, -26.4, 21, ((12.5, 4.6), (16.6, 3.4)))
    body += [(bar((u, -22.2, 6.7), (21.8 + s * w, -26.4, z), .1), BLACK) for u, s, w, z in ((17.2, -1, 4.3, 11.3), (26.2, 1, 4.3, 11.3), (19.4, -1, 3.1, 15.4), (24, 1, 3.1, 15.4))]
    # Offices and control room by the gate, tanks and the cooling mains.
    body += [(box(-17.5, -4.5, -26, -18.4, .2, 7), PALE), *flat_roof(-17.8, -4.2, -26.3, -18.1, 7, 7.6), *belt(-17.5, -4.5, -26, -18.4, 3.5, 4.2, .16, accent)]
    body += glazing(('y', -1), -26, -16.8, -9, 1.2, 3.1, 5, False) + glazing(('y', -1), -26, -16.8, -5.2, 4.5, 6.5, 8, False) + glazing(('x', 1), -4.5, -25.2, -19.2, 4.5, 6.5, 4, False)
    body += [*door(('y', -1), -26, -7.8, -5.8, 2.9, light=False), (box(-8.4, -5.2, -27.6, -25.9, 3, 3.3), accent)] + vent(-14.5, -22.4, 7.6) + vent(-9, -22.4, 7.6) + glazing(('y', 1), -18.4, -16.8, -5.2, 4.5, 6.5, 8, False) + glazing(('x', -1), -17.5, -25.2, -19.2, 4.5, 6.5, 4, False)
    for u, rr, hh in ((-25.6, 2.8, 8), (-21.2, 1.3, 11)):
        body += [(rod(u, -22, .2, hh, rr, 22), WHITE), (rod(u, -22, .2, .5, rr + .3, 22), CONCRETE), (lathe([(rr * 1.02, hh), (.3, hh + rr * .3)], 22, u, -22)[0], '#90a4ae'), (rod(u, -22, hh * .55, hh * .55 + .5, rr + .05, 22), accent), (rod(u, -22, hh + rr * .2, hh + rr * .3 + .4, .3, 10), IRON)] + [(rod(u, -22, q, q + .1, rr + .04, 22), STEEL) for q in (hh * .25, hh * .8)] + disc_rail(u, -22, hh - .75, rr + .75, 18) + climb(u, -22, .5, hh + .4, -90, rr)
    body += [p for q in (-3.2, -1) for p in pipeline([(-10.4, q, 1.7), (-8.3, q, 1.7)], .5, '#1e7ee5', 12)] + pipeline([(-10.4, -4, 1.7), (-10.4, 14, 1.7)], .58, '#1e7ee5', 14) + [(box(-10.8, -10, q - .2, q + .2, .2, 1.3), CONCRETE) for q in (-2.1, 2, 6, 10, 13.4)]
    yard = [(4.9, -8.8), (4.6, 8.6), (1.5, 10.6), (-3.6, 10), (-4.9, 6), (-4.6, -7), (-2.4, -10.6), (2.6, -10.4)]
    coal = [(s, COAL) for s in heap(yard, 5.6, 22.9, -2.4, .34)]
    lights = [(Pos(16 + 2.6 * c, 23.8 + 2.6 * s_, 58.2) * Box(.6, .6, .6), '#ff5722') for c, s_ in ((1, 0), (-1, 0), (0, 1), (0, -1))]
    return {'plant': body, 'stock': coal, 'light': lights}

def paper_factory():
    """The integrated paper mill on a 3x3 plot: digester tower, chip bridge, machine hall, clarifier and giant rolls at the dock."""
    accent, deep = '#1e7ee5', '#0d3fa1'
    body = [*plot(22), (box(-6.6, -1.2, -22, -6, .2, .3), ASPHALT), (box(-20.3, 10, -10.3, -6, .2, .31), ASPHALT)]
    # Machine hall: long and low, one paper machine under one ridge.
    x0, x1, y0, y1, eave = -20.5, 11.5, 4, 18, 11
    mid = (y0 + y1) / 2
    body += [(box(x0, x1, y0, y1, .2, eave), WHITE), (box(x0 - .2, x1 + .2, y0 - .2, y1 + .2, .2, 1.4), CONCRETE), (gable_wall(y0, y1, eave, (y0 - .7, eave - .1), (mid, eave + 3.3), x0, x1), WHITE)]
    body += [(corrugated((v, eave - .1), (mid, eave + 3.3), x0 - .6, x1 + .6, 1.3, .24), '#7b8f9a') for v in (y0 - .7, y1 + .7)] + ridge_cap(x0 - .75, x1 + .75, mid, eave + 3.3, 3.4 / (mid - y0 + .7), 3.4 / (mid - y0 + .7), '#5f6f78', .24, .8)
    body += lantern(x0 + 1.5, x1 - 1.5, mid, eave + 2.6, eave + 4.7, half=1.3) + eaves(x0, x1, y0, y1, eave + .04)
    for u in (-15, -7, 1, 8): body += cowl(u, mid, eave + 5.1, .75, 1.5)
    body += belt(x0, x1, y0, y1, 8.9, 10.3, .2, accent) + belt(x0, x1, y0, y1, 8.3, 8.6, .2, deep)
    body += glazing(('y', 1), y1, x0 + 1, x1 - 1, 4.6, 7.4, 13) + glazing(('x', -1), x0, y0 + 1, y1 - 1, 4.6, 7.4, 5) + glazing(('y', -1), y0, -2.4, 10.6, 4.6, 7.4, 6) + gate(('y', -1), y0, 3, 6.6, 3.9, accent)
    # Finishing store with its loading dock.
    body += [(box(x0, -3.6, -6, 4, .2, 7.4), PALE), *flat_roof(x0 - .3, -3.3, -6.3, 4.1, 7.4, 8), *belt(x0, -3.6, -6, 3.7, 5.7, 6.8, .2, accent), (box(x0, -3.6, -7.8, -6, .2, 1.34), CONCRETE)]
    for u in (-17.8, -12, -6.2): body += gate(('y', -1), -6, u - 1.6, u + 1.6, 4.5, '#7b8f9a', False) + [(box(u - 2, u + 2, -8, -6, 5, 5.3), accent)]
    body += [p for u in (-16.5, -11.5) for p in vent(u, -1, 8)] + roof_plant(-7, -1, 8.1, 2.6) + glazing(('x', -1), x0, -5, 2.6, 2.6, 4.6, 5, False) + door(('x', 1), -3.6, -5.2, -3.9, 2.9, accent)
    # Pulp line: digester, washer, their platforms and the mains into the hall.
    dx, dy = 17.2, 12.4
    body += [(q, c) for q, c in zip(lathe([(2.0, 3.4), (2.9, 6), (2.9, 14), (2.5, 16), (2.5, 29.5), (1.0, 32)], 20, dx, dy), ('#90a4ae', PALE, '#90a4ae', PALE, '#90a4ae'))]
    body += [(bar((dx + a * 2.3, dy + b * 2.3, .2), (dx + a * 2.1, dy + b * 2.1, 6.4), .5), IRON) for a in (-1, 1) for b in (-1, 1)]
    body += [(rod(dx, dy, z, z + .5, rr, 20), accent) for z, rr in ((9.4, 3.0), (21.2, 2.6), (26.4, 2.6))] + [(rod(dx, dy, 31.8, 34.6, .5, 12), IRON), (rod(dx, dy, 34.4, 34.75, .7, 12), IRON)] + [(rod(dx, dy, z, z + .14, rr, 20), STEEL) for z, rr in ((7.4, 2.98), (12, 2.98), (18.6, 2.58), (24, 2.58))]
    for z in (13.6, 28.6): body += [(box(dx - 3.9, dx + 3.9, dy - 3.9, dy + 3.9, z, z + .3), IRON)] + handrail(dx - 3.8, dx + 3.8, dy - 3.8, dy + 3.8, z + .3)
    body += [(box(dx + a * 3.6 - .22, dx + a * 3.6 + .22, dy + b * 3.6 - .22, dy + b * 3.6 + .22, .2, 28.7), IRON_LIGHT) for a in (-1, 1) for b in (-1, 1)]
    body += [(bar((dx - 3.6 * a, dy - 3.6, z), (dx + 3.6 * a, dy - 3.6, z + 6.6), .22), IRON_LIGHT) for a, z in ((1, .4), (-1, 7), (1, 14), (-1, 21))] + [(bar((dx + 3.6, dy - 3.6 * a, z), (dx + 3.6, dy + 3.6 * a, z + 6.6), .22), IRON_LIGHT) for a, z in ((1, .4), (-1, 7), (1, 14), (-1, 21))]
    body += [(rod(16.9, 4.4, .2, 12, 2.6, 20), WHITE), (rod(16.9, 4.4, .2, .6, 2.85, 20), CONCRETE), (lathe([(2.66, 12), (.4, 13.2)], 20, 16.9, 4.4)[0], '#90a4ae'), (rod(16.9, 4.4, 8, 8.8, 2.66, 20), accent), (rod(16.9, 4.4, 13, 13.6, .4, 10), IRON)] + [(rod(16.9, 4.4, z, z + .12, 2.65, 20), STEEL) for z in (3, 5.5, 10.6)] + climb(16.9, 4.4, .6, 12.6, 0, 2.6)
    body += [p for z in (3, 4.1) for p in pipeline([(11.3, 5.8, z), (14.6, 5.2, z)], .3, '#1e7ee5')] + pipeline([(11.3, 12.6, 7.8), (14.6, 12.5, 7.8)], .4, '#1e7ee5')
    body += stack(4.5, 20.3, 38, 1.5, 1.0, 5, 10)
    # Wood: chipper house, chip bridge, chip heap.
    body += [(box(14.2, 21, -16.9, -10.5, .2, 6.6), CLAD), *flat_roof(13.9, 21.3, -17.2, -10.2, 6.6, 7.2), *belt(14.2, 21, -16.9, -10.5, 4.8, 5.8, .2, accent), (box(14.05, 21.15, -17.05, -10.35, .2, .9), CONCRETE), *ribs(('y', -1), -16.9, 14.4, 20.8, .9, 6.6, 1.6), *ribs(('x', 1), 21, -16.7, -10.7, .9, 6.6, 1.5), *ribs(('y', 1), -10.5, 14.4, 20.8, .9, 6.6, 1.6), *glazing(('y', -1), -16.9, 15.4, 19.8, 2.4, 3.8, 4, False), (wall(('x', -1), 14.2, -15.5, -11.9, .4, 3.6, .22), IRON)]
    # The chips ride from a house on the chipper's roof into one on the digester's top platform.
    body += [(box(dx - 1.9, dx + 1.9, -14.4, -10.6, 7.1, 12), CLAD), *flat_roof(dx - 2.2, dx + 2.2, -14.7, -10.3, 12, 12.5), (box(dx - 1.8, dx + 1.8, 8.4, 11.4, 28.8, 33.4), CLAD), *flat_roof(dx - 2.1, dx + 2.1, 8.1, 11.7, 33.4, 33.9)]
    for t in (-1, 1): body += ribs(('x', t), dx + t * 1.9, -14.2, -10.8, 7.1, 12, 1.13) + ribs(('x', t), dx + t * 1.8, 8.6, 11.2, 28.8, 33.4, 1.3)
    body += ribs(('y', -1), -14.4, dx - 1.75, dx + 1.75, 7.1, 12, 1.16) + gallery((dx, -10.6, 9.3), (dx, 8.4, 30.6), 2, 2, legs=(.59,))
    body += [*conveyor((14.3, -13.7, 2.3), (9.4, -13.7, 1.5), 2.2, '#43a047', .5, chute=False)] + [(box(u - .12, u + .12, -13.7 + s * 1.1 - .12, -13.7 + s * 1.1 + .12, .2, 1.05 + (u - 9.4) * .16), '#2e7d32') for s in (-1, 1) for u in (9.9, 13)]
    # Clarifier.
    cx, cy = -15.6, -16.2
    body += [(Pos(cx, cy, .2) * (extrude(RegularPolygon(5.2, 20), 1.7) - Pos(0, 0, .9) * extrude(RegularPolygon(4.75, 20), 2)), CONCRETE), (Pos(cx, cy, 1.1) * extrude(RegularPolygon(4.8, 20), .35), '#4fc3f7'), (rod(cx, cy, 1, 2.6, .8, 8), CONCRETE)]
    rake = [(box(cx - 5.3, cx + 5.3, cy - .4, cy + .4, 2.2, 2.45), IRON)] + [(bar((cx - 5.3, cy + s * .38, 3.2), (cx + 5.3, cy + s * .38, 3.2), .12), '#ffb300') for s in (-1, 1)] + [(box(cx + u - .06, cx + u + .06, cy + s * .38 - .06, cy + s * .38 + .06, 2.4, 3.2), '#ffb300') for u in (-5.2, -2.6, 2.6, 5.2) for s in (-1, 1)]
    # The product, larger than life.
    rolls = []
    for i in range(4): rolls += roll(-.4 + i * 3.1, -2.2, 1.75, 1.5, 4.2)
    for i in range(3): rolls += roll(1.15 + i * 3.1, -2.2, 1.75 + 2.62, 1.5, 4.2)
    for u, v in ((-9.6, -9.2), (-14.4, -9.4)): rolls += roll(u, v, 1.4, 1.1, 2.1, 'z') + [(box(u - 1.2, u + 1.2, v - 1.2, v + 1.2, .3, .5), '#74502f')]
    chips = [(q, CHIPS) for q in heap([(4.6 * math.cos(t) * (1 + .1 * math.sin(3 * t)), 3.9 * math.sin(t)) for t in np.linspace(0, 2 * math.pi, 11)[:-1]], 5.2, 15, -5.6, .16)]
    body += lodge(-8.2, -20.2, accent)
    return {'plant': body, 'rake': turning(rake, (cx, cy, 2.2)), 'rolls': rolls, 'chips': chips, 'logs': log_pile(5.4, -13.7, 7.4, .55, 4)}

# The game stacks a wood-using plant's stock along the right half of its front: x > -2.6 m, 2 to 5 m inside the edge of the plot. Plants keep that strip bare.
def sawmill():
    """The sawmill on a 2x2 plot: logs going in, a saw bench under the open shed, boards coming out."""
    brick, trim, roof, green = '#e67b56', WHITE, '#985741', '#43a047'
    body = [*plot(14.8), (box(-14, -10, -14.8, -4.6, .2, .3), ASPHALT), (box(3, 7.8, -11, -1.5, .2, .3), ASPHALT)]
    x0, x1, y0, y1, eave = -13.6, 4.6, 2, 13.6, 7.6
    mid = (y0 + y1) / 2
    body += [(box(x0, x1, y0, y1, .2, eave), brick), (box(x0 - .15, x1 + .15, y0 - .15, y1 + .15, .2, 1.1), CONCRETE), (gable_wall(y0, y1, eave, (y0 - .8, eave - .15), (mid, eave + 4.3), x0, x1), brick)]
    body += [(corrugated((v, eave - .15), (mid, eave + 4.3), x0 - .7, x1 + .7, 1.0, .2), roof) for v in (y0 - .8, y1 + .8)] + ridge_cap(x0 - .85, x1 + .85, mid, eave + 4.3, 4.45 / (mid - y0 + .8), 4.45 / (mid - y0 + .8), '#74502f', .2, .7)
    for u in (x0 - .7, x1 + .7): body += [(bar((u, v, eave - .35), (u, mid, eave + 4.05), .22, .5), trim) for v in (y0 - .8, y1 + .8)]
    body += [(wall(side, at, c - .22, c + .22, .3, eave + (4 if c == mid else 0), .14), trim) for side, at, cs in ((('y', 1), y1, (x0 + .2, -7.5, -1.5, x1 - .2)), (('x', -1), x0, (y0 + .2, mid, y1 - .2)), (('x', 1), x1, (y0 + .2, y1 - .2))) for c in cs]
    body += glazing(('y', 1), y1, -12.6, -8.4, 3, 5.6, 3) + glazing(('y', 1), y1, -6.6, -2.4, 3, 5.6, 3) + glazing(('x', -1), x0, 3.4, 6.8, 3, 5.6, 2) + glazing(('x', -1), x0, 8.8, 12.2, 3, 5.6, 2) + glazing(('x', 1), x1, 8.6, 12.4, 3, 5.6, 3)
    # Loft dormer in the front slope; the cross-cut saw stands at the open edge of the sorting table.
    body += [(box(-7.3, -1.9, 1.7, mid, eave, 11.2), brick), (corrugated((1.2, 11.2), (mid, 11.35), -7.6, -1.6, .75, .15), roof), (box(-7.68, -1.52, 1.1, 1.25, 10.92, 11.42), trim), (box(-7.45, -1.75, 1.6, 2.4, 8.0, 8.2), trim)] + [(wall(('y', -1), 1.7, u, u + .26, 7.9, 11.2, .12), trim) for u in (-7.37, -2.09)] + glazing(('y', -1), 1.7, -6.9, -2.3, 8.5, 10.7, 4)
    bx, by, bz, br = -3.8, -2.7, 1.8, 1.15
    body += [(box(bx - .5, bx + .5, by + .3, by + 1.3, 1.5, 2.3), '#ffb300')]
    spin = lambda q: Pos(bx, by, bz) * Rot(90, 0, 0) * q
    teeth = 18; pts = []
    for i in range(teeth):
        a = 2 * math.pi * i / teeth; pts += [(br * math.cos(a), br * math.sin(a)), (br * .85 * math.cos(a + .06), br * .85 * math.sin(a + .06)), (br * .87 * math.cos(a + .2), br * .87 * math.sin(a + .2))]
    blade = [(spin(Pos(0, 0, -.18) * extrude(Polygon(*pts, align=None), .36)), PALE), (spin(Cylinder(br * .62, .46, 18)), '#b4b4b4'), (spin(Cylinder(br * .3, .62, 12)), RED), (spin(Cylinder(br * .1, .8, 8)), IRON)]
    # Sorting shed in front: open, boards on the green chain.
    body += [(box(u - .22, u + .22, -4.2, -3.8, .2, 5), '#74502f') for u in (-13.2, -7.6, -2)] + [(box(-13.6, 2.2, -4.25, -3.75, 4.7, 5.1), '#74502f'), (box(1.6, 2, -4.2, -3.8, .2, 5), '#74502f')]
    body += [(corrugated((-4.9, 4.9), (2.1, 6.9), -14.1, 2.7, 1.0, .2), roof)]
    body += [(box(-12.8, 1.4, -3.2, .8, 1.1, 1.5), green)] + [(box(u - .15, u + .15, v - .15, v + .15, .2, 1.2), '#2e7d32') for u in (-12.4, -6, 1) for v in (-3, .6)]
    body += [(box(-12.2 + i * 2.3, -11.5 + i * 2.3, -2.9, .5, 1.5, 1.72), (CUT, '#fba67d')[i % 2]) for i in range(6)] + [(wall(('y', -1), y0, -13, 1.4, .4, 3.6, .1), IRON)]
    # Log infeed: a raised trough into the end wall.
    a, b = (14.2, 5.2, 1.5), (4.4, 5.2, 3.7)
    body += [(wall(('x', 1), x1, 3.4, 7, 2.4, 6.2, .15), trim), (wall(('x', 1), x1, 3.75, 6.65, 2.7, 5.9, .2), IRON), (bar(a, b, 2.4, .35), green)]
    body += [(bar((14.2, 5.2 + s * 1.25, 2.0), (4.8, 5.2 + s * 1.25, 4.1), .22, 1.0), '#2e7d32') for s in (-1, 1)] + [(box(u - .2, u + .2, 5.2 + s * 1.1 - .2, 5.2 + s * 1.1 + .2, .2, 1.4 + (14.2 - u) * .2245), '#2e7d32') for u in (13.6, 10.4, 7.2) for s in (-1, 1)]
    for t, l in ((.06, .36), (.5, .42)):
        p, q = [np.array(a) + (np.array(b) - np.array(a)) * w + np.array([0, 0, .72]) for w in (t, t + l)]; d = q - p
        for k, c, e in ((.55, '#74502f', 0), (.45, LOG_END, .01)): body.append((Plane(tuple((p + q) / 2), z_dir=tuple(d / np.linalg.norm(d))) * Cylinder(k, float(np.linalg.norm(d)) * (1 + e), 8), c))
    # Sawdust: cyclone, silo, duct from the hall, heap at its foot.
    sx, sy = 10.6, -.2
    body += vessel([(.5, 3.2), (2.3, 5.4), (2.3, 11.4), (.4, 12.9)], ('#90a4ae', PALE, '#90a4ae'), sx, sy) + [(rod(sx, sy, z, z + .4, 2.36, 18), '#fb8c00') for z in (6.4, 10.2)] + [(rod(sx, sy, z, z + .1, 2.35, 18), STEEL) for z in (5.45, 7.7, 8.9, 11.3)] + climb(sx, sy, .2, 11.6, 0, 2.3, ties=(5.8, 8.3, 11))
    body += [(bar((sx + s * 1.9, sy + t * 1.9, .2), (sx + s * 1.5, sy + t * 1.5, 5.8), .34), IRON) for s in (-1, 1) for t in (-1, 1)]
    body += [(tube((sx, sy, 13.5), (2.4, 5.4, 13.1), .38, 8), '#90a4ae'), (rod(2.4, 5.4, 9, 13.1, .38, 8), '#90a4ae'), (rod(2.4, 5.4, 12.6, 13.6, .5, 8), '#7b8f9a'), (box(1.8, 3, 4.8, 6, 9, 10.95), IRON_LIGHT), *cowl(sx, sy, 12.6, .72, 1.7)]
    dust = [(q, CHIPS) for q in heap([(2.1 * math.cos(t), 1.9 * math.sin(t)) for t in np.linspace(0, 2 * math.pi, 10)[:-1]], 2.3, sx, sy, .14)]
    # Drying kilns.
    body += [(box(8, 14.4, -11.2, -3.2, .2, 5), PALE), *flat_roof(7.8, 14.6, -11.4, -3, 5, 5.5), (box(7.88, 14.52, -11.32, -3.08, .2, .8), CONCRETE), *ribs(('y', -1), -11.2, 8.2, 14.2, .8, 4.1, 1.5), *ribs(('x', 1), 14.4, -11, -3.4, .8, 4.1, 1.52), *ribs(('y', 1), -3.2, 8.2, 14.2, .8, 4.1, 1.5)] + belt(8, 14.4, -11.2, -3.2, 4.1, 4.7, .15, green)
    for v in (-9.8, -7.2, -4.6): body += [(wall(('x', -1), 8, v - 1.05, v + 1.05, .3, 3.8, .16), green), (wall(('x', -1), 8, v - .08, v + .08, .3, 3.8, .24), trim), *cowl(11.2, v, 5.55, .55, .9), (wall(('x', -1), 8, v - .5, v - .4, 1.6, 2.3, .28), STEEL), (wall(('x', -1), 8, v + .4, v + .5, 1.6, 2.3, .28), STEEL)]
    boards = lumber(-6.6, -12.8, 5, 2.4, 3) + lumber(-6.6, -9.8, 5, 2.4, 2) + lumber(-6.6, -6.8, 5, 2.4, 3) + lumber(-.7, -9.8, 5, 2.4, 1) + lumber(-.7, -6.8, 5, 2.4, 2)
    return {'plant': body, 'blade': turning(blade, (bx, by, bz)), 'boards': boards, 'dust': dust, 'logs': log_pile(10, 11, 7.6, .55, 4)}

def turning(parts, at):
    """A node the game can turn: its parts drawn in place, stored about the pivot at."""
    return [(Pos(*(-k for k in at)) * shape, colour) for shape, colour in parts], at
def disc_rail(x, y, z, r, n=14):
    """A round platform with its yellow rail."""
    at = lambda i: (x + (r - .1) * math.cos(2 * math.pi * i / n), y + (r - .1) * math.sin(2 * math.pi * i / n))
    return [(Pos(x, y, z) * extrude(RegularPolygon(r, n), .2), IRON)] + [(bar((*at(i), z + g), (*at(i + 1), z + g), .08), '#ffb300') for i in range(n) for g in (.7, 1.2)] + [(bar((*at(i), z + .2), (*at(i), z + 1.2), .08), '#ffb300') for i in range(0, n, 2)]
def block(x0, x1, y0, y1, h, colour, accent):
    """A flat-roofed building: plinth, body, coloured band between two mouldings, roof."""
    return [(box(x0, x1, y0, y1, .2, h), colour), (box(x0 - .15, x1 + .15, y0 - .15, y1 + .15, .2, 1), CONCRETE), *flat_roof(x0 - .3, x1 + .3, y0 - .3, y1 + .3, h, h + .6), (box(x0 - .14, x1 + .14, y0 - .14, y1 + .14, h - 1.25, h - .45), accent),
            *((box(x0 - .22, x1 + .22, y0 - .22, y1 + .22, z, z + .12), STEEL) for z in (h - 1.35, h - .47)), *((rod(u, v, .3, h, .09, 6), IRON) for u, v in ((x0 + .45, y0 - .16), (x1 - .45, y1 + .16)))]
CAPS = {'#7b8f9a': '#5f6f78', '#985741': '#7d4634', '#e57373': '#c62828'}  # a ridge is a shade darker than its roof
def eaves(x0, x1, y0, y1, z, reach=.7):
    """Gutters under both eaves of a hall and its four downpipes."""
    parts = []
    for v, e in ((y0, -1), (y1, 1)):
        g = v + e * (reach + .1); parts += [(box(x0 - .55, x1 + .55, g - .11, g + .11, z - .3, z - .1), STEEL)]
        for u in (x0 + .12, x1 - .12): parts += [(bar((u, g, z - .25), (u, v + e * .16, z - .85), .12), STEEL), (rod(u, v + e * .16, .3, z - .8, .075, 6), STEEL)]
    return parts
def verge(x0, x1, eave, ridge, eave1, colour):
    """Boards along the sloping edges of a gable roof, both ends."""
    return [(bar((u, *(np.array(e) + (0, -.12))), (u, *(np.array(ridge) + (0, -.12))), .1, .3), colour) for u in (x0, x1) for e in (eave, eave1)]
def gable(x0, x1, y0, y1, eave, rise, colour, roof):
    """A hall with its ridge along X under a corrugated roof, with gutters, verges and two rows of rooflights."""
    mid = (y0 + y1) / 2; low, top = eave - .12, eave + rise + .28; m = (top - low) / (mid - y0 + .7); parts = [(box(x0, x1, y0, y1, .2, eave), colour), (box(x0 - .14, x1 + .14, y0 - .14, y1 + .14, .2, 1.1), CONCRETE), (gable_wall(y0, y1, eave, (y0 - .7, low), (mid, top), x0, x1), colour)]
    parts += [(corrugated((v, low), (mid, top), x0 - .6, x1 + .6, .7, .14), roof) for v in (y0 - .7, y1 + .7)] + ridge_cap(x0 - .75, x1 + .75, mid, top, m, m, CAPS.get(roof, '#5f6f78'), .14, .6)
    return parts + eaves(x0, x1, y0, y1, low + .14) + verge(x0 - .6, x1 + .6, (y0 - .7, low), (mid, top), (y1 + .7, low), CAPS.get(roof, '#5f6f78')) + [(box(x0 - .1, x1 + .1, y0 - .1, y1 + .1, eave - .55, eave - .32), STEEL)]
def round_heap(r, h, x, y, n=16, k=.16):
    return heap([(r * math.cos(t) * (1 + .08 * math.sin(3 * t)), r * .92 * math.sin(t)) for t in np.linspace(0, 2 * math.pi, max(n, 14) + 1)[:-1]], h, x, y, k)
def coal_mine():
    """The colliery on a 3x3 plot: red headframe with two spoked wheels, brick winding house, loading bunker, spoil tip, coal train."""
    accent, brick, dark, steel = '#ffb300', '#e67b56', '#985741', RED
    body = [*plot(22), (box(4, 9, -22, 1, .2, .3), ASPHALT)]
    # Bank hall round the shaft, and the headframe standing through its roof.
    hx, hy, top = -6, 6.5, 27
    body += [(box(-11.5, -.5, 1.5, 11.5, .2, 12.5), brick), (box(-11.65, -.35, 1.35, 11.65, .2, 1.2), CONCRETE), *flat_roof(-11.9, -.1, 1.1, 11.9, 12.5, 13.2)]
    for side, at, a, b in ((('y', -1), 1.5, -11.5, -.5), (('y', 1), 11.5, -11.5, -.5), (('x', -1), -11.5, 1.5, 11.5), (('x', 1), -.5, 1.5, 11.5)):
        body += [(wall(side, at, u - .3, u + .3, 1.2, 12.5, .18), dark) for u in np.linspace(a + .15, b - .15, 4)] + []
    body += [(box(-11.72, -.28, 1.28, 11.72, z, z + .3), dark) for z in (4.4, 10.6)] + vent(-9.6, 9.6, 13.2) + belt(-11.5, -.5, 1.5, 11.5, 11.2, 12, .26, WHITE) + glazing(('y', 1), 11.5, -7.4, -4.6, 3, 9.6, 2) + glazing(('x', 1), -.5, 5.2, 7.8, 5, 10, 2) + gate(('y', -1), 1.5, -3.2, -1.1, 4, accent)
    leg = lambda s, t, z: (hx + s * (3.1 - 1.2 * z / top), hy + t * (3.3 - .9 * z / top), z)
    body += [(bar(leg(s, t, 12.6), leg(s, t, top), .6), steel) for s in (-1, 1) for t in (-1, 1)]
    levels = (13.4, 18, 22.5, top - .4)
    for z in levels[1:]: body += [(bar(leg(-1, t, z), leg(1, t, z), .4), steel) for t in (-1, 1)] + [(bar(leg(s, -1, z), leg(s, 1, z), .4), steel) for s in (-1, 1)]
    for i, (a, b) in enumerate(zip(levels, levels[1:])):
        q = (-1) ** i; body += [(bar(leg(-q, t, a), leg(q, t, b), .3), steel) for t in (-1, 1)] + [(bar(leg(s, -q, a), leg(s, q, b), .3), steel) for s in (-1, 1)]
    body += [(box(hx - 4.4, hx + 4.4, hy - 3.7, hy + 3.7, top, top + .4), IRON)] + handrail(hx - 4.3, hx + 4.3, hy - 3.6, hy + 3.6, top + .4)
    # Raking legs towards the winding house: they take the pull of the ropes.
    for t in (-1, 1): body += [(bar((hx + 2, hy + t * 2.6, top), (9.2, hy + t * 4.4, .2), .75), steel), (box(8.2, 10.2, hy + t * 4.4 - 1, hy + t * 4.4 + 1, .2, .9), CONCRETE)]
    rake = lambda t, f: (hx + 2 + 13.2 * f, hy + t * (2.6 + 1.8 * f), top + (.2 - top) * f)
    for f in (.2, .42, .64): body += [(bar(rake(-1, f), rake(1, f), .4), steel)]
    for i, (a, b) in enumerate(((.2, .42), (.42, .64), (.64, .9))): body += [(bar(rake((-1) ** i, a), rake(-(-1) ** i, b), .3), steel)]
    # Two winding wheels on one axle, each its own node.
    wz, wr, nodes = top + 4.6, 3.7, {}
    for i, t in enumerate((-1, 1)):
        y = hy + t * 1.5; rim = Pos(hx, y, wz) * Rot(90, 0, 0) * (Cylinder(wr, .6, 28) - Cylinder(wr - .5, 1, 28)); at = lambda a, q: (hx + q * math.cos(a), y, wz + q * math.sin(a))
        groove = Pos(hx, y, wz) * Rot(90, 0, 0) * (Cylinder(wr + .14, .14, 28) - Cylinder(wr - .1, 1, 28))
        nodes[f'wheel{i}'] = turning([(rim, IRON), (across(hx, y, wz, .75, .9, 16), accent), (across(hx, y, wz, .42, 1.1, 10), DARK)] + [(Pos(0, k, 0) * groove, steel) for k in (-.26, .26)] + [(bar(at(a, .5), at(a + .12 * (-1) ** j, wr - .35), .2), steel) for j, a in enumerate(np.arange(12) * math.pi / 6)], (hx, y, wz))
        body += [(bar((hx + .8, y, wz + wr - .1), (11.6, y, 7.6), .14), BLACK), (bar((hx - wr + .1, y, wz), (hx - wr + 1.2, y, 13), .14), BLACK)]
    body += [(across(hx, hy, wz, .28, 5.6, 8), IRON)] + [(bar((hx + s * 2.6, hy + t * 2.7, top + .3), (hx, hy + t * 2.7, wz - .1), .5), steel) for s in (-1, 1) for t in (-1, 1)]
    # Winding house.
    body += gable(11, 20.6, 1.5, 11.5, 8.4, 3.4, brick, '#7b8f9a') + [(wall(('x', -1), 11, 3.9, 9.1, 5.6, 8.6, .12), WHITE), (wall(('x', -1), 11, 4.3, 8.7, 5.9, 8.3, .18), IRON)]
    for side, at, us in ((('y', -1), 1.5, (12.9, 15.8, 18.7)), (('y', 1), 11.5, (12.9, 15.8, 18.7)), (('x', 1), 20.6, (4, 6.5, 9))):
        for u in us: body += glazing(side, at, u - .95, u + .95, 2.4, 6.6, 2)
    # Boiler house and its brick stack.
    body += gable(3, 14, 14.6, 20.6, 5.6, 2.4, brick, '#7b8f9a') + glazing(('y', 1), 20.6, 4, 13, 2, 4.4, 6) + glazing(('x', -1), 3, 15.6, 19.6, 2, 4.4, 3)
    body += brick_stack(17.6, 17.6, 26.4) + [(bar((13.8, 17.6, 2.6), (16.4, 17.6, 2.6), 1.6), dark)] + [q for u in (5.5, 8.5, 11.5) for q in cowl(u, 17.6, 7.9, .45, 1.1)]
    # Loading bunker over the track, fed by the bridge, feeding the heap.
    bx0, bx1, by0, by1 = -15.8, -7.4, -19, -10.2
    body += [(box(bx0, bx1, by0, by1, 6.6, 16), CLAD), *flat_roof(bx0 - .3, bx1 + .3, by0 - .3, by1 + .3, 16, 16.6)]
    for side, at, a, b in ((('y', -1), by0, bx0, bx1), (('y', 1), by1, bx0, bx1), (('x', 1), bx1, by0, by1), (('x', -1), bx0, by0, by1)): body += ribs(side, at, a + .2, b - .2, 6.6, 16, 2)
    body += belt(bx0, bx1, by0, by1, 12.6, 14.8, .26, accent)
    body += [(box(u - .3, u + .3, v - .3, v + .3, .2, 6.7), IRON) for u in (bx0 + .4, bx1 - .4) for v in (by0 + .4, by1 - .4)] + [(loft_box((u - .7, u + .7, -15.3, -13.9, 4.2), (u - 1.9, u + 1.9, -17.4, -11.8, 6.7)), IRON_LIGHT) for u in (-13.7, -9.5)]
    body += handrail(bx0, bx1, by0, by1, 16.6) + gallery((-9.6, 1.5, 9.2), (-9.6, by1, 13), 2.2, 2.2)
    body += [(wall(('x', 1), bx1, -12.9, -10.5, 9.4, 11.6, .2), IRON), *conveyor((-7.7, -11.9, 10.2), (-3.1, -6.6, 9.6), 1.1, accent, legs=(.55,))]
    # Pithead baths and offices.
    body += block(11, 20.4, -12, -4, 7, brick, WHITE) + glazing(('y', -1), -12, 11.8, 19.6, 3.8, 5.4, 6, False) + glazing(('y', -1), -12, 14.6, 19.6, 1.3, 3, 4, False) + glazing(('x', 1), 20.4, -11.2, -4.8, 3.8, 5.4, 5, False)
    body += [*door(('y', -1), -12, 12, 13.8, 3, light=False), (box(11.5, 14.3, -13.5, -11.9, 3.1, 3.4), accent), *roof_plant(15.2, -8, 7.7)] + glazing(('y', 1), -4, 11.8, 19.6, 3.8, 5.4, 6, False) + glazing(('x', -1), 11, -11.2, -4.8, 3.8, 5.4, 5, False)
    # Track and the train.
    body += [(box(-21, 2.9, -14.6 + s * .72 - .09, -14.6 + s * .72 + .09, .3, .5), IRON) for s in (-1, 1)] + [(box(u - .16, u + .16, -15.8, -13.4, .2, .34), LARCH_DARK) for u in np.arange(-20.6, 2.9, 1.3)] + [(box(2.7, 3.2, -15.7, -13.5, .3, 1.7), RED)]
    train = []
    for u in (-17.9, -13.7, -9.5, -5.3):
        train += [(loft_box((u - 1.3, u + 1.3, -15.3, -13.9, 1), (u - 1.75, u + 1.75, -15.9, -13.3, 2.7)), '#7b8f9a'), (loft_box((u - 1.5, u + 1.5, -15.65, -13.55, 2.6), (u - .7, u + .7, -15, -14.2, 3.5)), COAL), (box(u - 2, u + 2, -14.8, -14.4, .85, 1.1), IRON), (loft_box((u - 1.72, u + 1.72, -15.88, -13.32, 2.45), (u - 1.86, u + 1.86, -16, -13.2, 2.72)) - loft_box((u - 1.6, u + 1.6, -15.76, -13.44, 2.4), (u - 1.66, u + 1.66, -15.82, -13.38, 2.8)), '#5f6f78')] + [(bar((u + e, -14.6 + t * .72, 1.0), (u + e * 1.25, -14.6 + t * 1.33, 2.6), .12), '#5f6f78') for e in (-.8, 0, .8) for t in (-1, 1)]
        train += [(across(u + e, -14.6 + s * .72, .92, q, w, 14), c) for q, w, c in ((.42, .26, IRON), (.26, .32, HUB)) for e in (-.95, .95) for s in (-1, 1)]
    train += [(box(-2.9, 1.5, -15.7, -13.5, .9, 1.2), IRON), (box(-.75, 1.45, -15.45, -13.75, 1.15, 2.5, .14), accent)] + [(Pos(0, -14.6, 0) * q, c) for q, c in cabin(-2.8, -.7, -1.05, 1.05, 1.15, 2.9, SUN, .1, .9)]
    train += [p for t in (-1, 1) for p in grille(-.4, 1.1, -14.6 + t * .85, t, 1.35, 2.2, 5)] + [(rod(.7, -14.6, 2.4, 3.3, .13, 10), HUB), (box(1.42, 1.6, -15.5, -13.7, .95, 1.35), DARK), (box(-3.4, -2.8, -14.8, -14.4, .9, 1.2), IRON)] + lamp(1.45, -15.1, 2.05) + lamp(1.45, -14.1, 2.05) + stripes(1.6, -15.5, -13.7, 1.0, 1.3, 1, 8) + [(across(u, -14.6 + s * .72, .98, q, w, 14), c) for q, w, c in ((.48, .26, IRON), (.3, .34, HUB)) for u in (-2, .6) for s in (-1, 1)]
    tip = [(q, c) for q, c in zip(heap([(math.copysign(abs(math.cos(t)) ** .7, math.cos(t)) * (7 + .4 * math.sin(5 * t)), .8 + math.copysign(abs(math.sin(t)) ** .7, math.sin(t)) * (4.7 + .3 * math.sin(4 * t))) for t in np.linspace(.1, 2 * math.pi + .1, 21)[:-1]], 10.5, -13.6, 15.8, .2), (*SPOIL, *SPOIL))]
    body += tip + lodge(11.2, -20, accent)
    return {'plant': body, **nodes, 'stock': [(q, COAL) for q in round_heap(5, 6.4, -2.9, -6.2)], 'train': train}

def lantern(x0, x1, mid, z0, z1, roof='#7b8f9a', half=1.0):
    """A vented lantern on a ridge: louvres on both sides under its own small roof."""
    parts = [(box(x0, x1, mid - half, mid + half, z0, z1), PALE), (ring([(mid - half - .4, z1), (mid + half + .4, z1), (mid + half + .4, z1 + .12), (mid, z1 + .55), (mid - half - .4, z1 + .12)], x0 - .4, x1 + .4), roof)]
    n = max(2, round((x1 - x0) / 2)); u = np.linspace(x0, x1, n + 1)
    for e in (-1, 1):
        for a, b in zip(u, u[1:]): parts += [(wall(('y', e), mid + e * half, a + .2, b - .2, z1 - 1.0, z1 - .18, .03), IRON)] + [(wall(('y', e), mid + e * half, a + .2, b - .2, z, z + .07, .1), STEEL) for z in np.arange(z1 - .95, z1 - .2, .2)]
    return parts
def brick_hall(x0, x1, y0, y1, eave, rise, sides, brick='#e67b56', dark='#985741'):
    """A brick hall with pilasters, string courses and tall windows under lintels, a grey roof with a vented lantern on its ridge."""
    parts = gable(x0, x1, y0, y1, eave, rise, brick, '#7b8f9a'); mid, top = (y0 + y1) / 2, eave + rise
    parts += lantern(x0 + 1.6, x1 - 1.6, mid, top - .4, top + 1.4)
    for side, at, a, b, n in ((('y', -1), y0, x0, x1, sides[0]), (('y', 1), y1, x0, x1, sides[1]), (('x', 1), x1, y0, y1, sides[2]), (('x', -1), x0, y0, y1, sides[3])):
        u = np.linspace(a, b, n + 1)
        for q in u:
            l, h, up = max(a + .02, q - .3), min(b - .02, q + .3), eave - .2 + (rise * (1 - (abs(q - mid) + .3) / (mid - y0)) if side[0] == 'x' and a < q < b else 0)
            parts += [(wall(side, at, l, h, 1.1, up, .2), dark), (wall(side, at, l - .06, h + .06, 1.1, 1.6, .28), CONCRETE), (wall(side, at, l - .06, h + .06, min(up, eave) - .5, min(up, eave) - .25, .28), CONCRETE)]
        for q in (u[1:] + u[:-1]) / 2: parts += glazing(side, at, q - .95, q + .95, 2.4, eave - 1.8, 2) + [(wall(side, at, q - 1.15, q + 1.15, eave - 1.8, eave - 1.42, .17), dark), (wall(side, at, q - .16, q + .16, eave - 1.85, eave - 1.32, .24), CONCRETE)]
    return parts
def brick_stack(x, y, h, r=1.9, brick='#e67b56', dark='#985741', n=16):
    """A round brick chimney on its square foot: iron hoops, a corbelled crown and rungs up the side."""
    rad = lambda z: r * (1 - .28 * z / (h * .91)); disc = lambda q, a, t: Pos(x, y, a) * extrude(RegularPolygon(q, n), t); f = r + .35
    parts = [(q, c) for q, c in zip(lathe([(r, 1.6), (rad(h * .34), h * .34), (rad(h * .9), h * .9)], n, x, y), (dark, brick))]
    parts += [(box(x - f, x + f, y - f, y + f, .2, 1.7), dark), (box(x - f - .15, x + f + .15, y - f - .15, y + f + .15, .2, .6), CONCRETE), (box(x - .55, x + .55, y - f - .1, y, .6, 1.5), IRON)]
    parts += [(disc(r * (.76 + .06 * i), h * .9 + i * .45, .5), (dark, brick, dark)[i]) for i in range(3)] + [(disc(r * .9, h * .9 + 1.3, h * .1 - 1.3), WHITE), (disc(r * .7, h - .05, .12), BLACK), (disc(rad(h * .655) + .06, h * .64, h * .03), WHITE)]
    parts += [(disc(rad(z) + .05, z - .07, .14), IRON) for z in np.arange(4, h * .88, 3.2)]
    return parts + [(box(x - .3, x + .3, y - rad(z) - .16, y - rad(z) * .96, z - .04, z + .04), IRON) for z in np.arange(2.2, h * .9, .75)]
def kaolin_quarry():
    """The kaolin pit on a 3x3 plot: a giant bucket-wheel excavator cutting white terraces, brick washing house and turquoise basins."""
    yellow, clay, shade = '#ffb300', WHITE, '#d7ccc8'
    body = [*plot(22), (box(3, 7.6, -22, -2, .2, .3), ASPHALT)]
    # Terraces climb to the back left corner; every bench has a white tread over a creamy face.
    corner = np.array([-21.3, 21.3]); front = [(-21.3, -5.4), (-14.6, -6.2), (-10, -2.6), (-8.4, 3.4), (-9.2, 9.6), (-5.4, 13.6), (2, 15.2), (8.6, 14.8), (13, 17.4), (13.4, 21.3)]
    # Outer edges stay on the plot line, the front draws back bench by bench, never evenly.
    bench = lambda q, z: Pos(0, 0, z) * Polygon(*[tuple(corner + (np.array(p) - corner) * (1 - q * (1 + .18 * math.sin(2.3 * i)))) for i, p in enumerate(front)], tuple(corner), align=None)
    for i, (q, h) in enumerate(((0, 3.4), (.2, 3.2), (.4, 3), (.6, 2.6))):
        z = .2 + (0, 3.4, 6.6, 9.6)[i]
        body += [(loft([bench(q, z), bench(q + .05, z + h - .45)], ruled=True), shade if i % 2 == 0 else '#bcaaa4'), (loft([bench(q + .03, z + h - .45), bench(q + .04, z + h)], ruled=True), clay)]
    body += [(q, clay) for u, v, r_, h in ((-10.6, -4.6, 1.8, 1.6), (-6.6, 7.2, 2, 1.7), (-4.4, 11.2, 1.7, 1.3)) for q in round_heap(r_, h, u, v, 8)]
    # The excavator, side on to the road: crawlers, slewing deck, mast, wheel boom, counterweight, stays.
    ex, ey, deck = 3.6, 7.4, 5.2
    for t in (-1, 1): body += crawler(ex, ey + t * 3.3, 2.5, 1.12, 1.7)
    # Undercarriage: a box beam across both tracks, the slewing ring with its bolts, steps.
    body += [(chamfer(box(ex - 1.5, ex + 1.5, ey - 2.42, ey + 2.42, 1.0, 2.1).edges().filter_by(Axis.Y), .3), yellow), (loft_box((ex - 1.9, ex + 1.9, ey - 1.9, ey + 1.9, 2), (ex - 1.6, ex + 1.6, ey - 1.6, ey + 1.6, 3.5)), IRON_LIGHT), (rod(ex, ey, 3.4, 3.75, 2.5, 24), IRON), (rod(ex, ey, 3.7, 4.1, 2.15, 24), STEEL), (rod(ex, ey, 4.05, 4.45, 2.6, 24), IRON)]
    body += [(rod(ex + 2.33 * math.cos(q), ey + 2.33 * math.sin(q), 3.7, 3.86, .08, 6), DARK) for q in np.arange(16) * math.pi / 8]
    top = [(box(ex - 3.6, ex + 4.4, ey - 2.2, ey + 2.2, 4.4, deck, .1), yellow), (box(ex - 3.66, ex + 4.46, ey - 2.26, ey + 2.26, 4.62, 4.8), IRON)] + handrail(ex - 3.5, ex + 4.3, ey - 2.1, ey + 2.1, deck, 1) + climb(ex + 4.4, ey + .9, 1.9, deck + 1, 0, 0, cage=False, ties=(4.72,))
    # Machinery house: louvres, doors, seams, two exhausts and a fan on the roof.
    hx0, hx1, hz = ex - .6, ex + 3.9, deck + 2.8
    top += [(box(hx0, hx1, ey - 1.7, ey + 1.7, deck, hz, .1), WHITE), (box(hx0 - .15, hx1 + .15, ey - 1.85, ey + 1.85, hz, hz + .22, .07), IRON), (box(hx0 - .03, hx1 + .03, ey - 1.73, ey + 1.73, deck + .1, deck + .5), yellow)]
    for t in (-1, 1): top += grille(hx0 + .4, hx0 + 1.9, ey + t * 1.7, t, deck + .9, hz - .3, 7, HUB) + [(wall(('y', t), ey + t * 1.7, u - .025, u + .025, deck + .5, hz - .1, .04), '#bdbdbd') for u in (hx0 + .2, hx0 + 2.1, hx0 + 3.2)] + [(wall(('y', t), ey + t * 1.7, hx0 + 2.3, hx0 + 3.05, deck + .55, hz - .4, .06), '#dbdbdb'), (wall(('y', t), ey + t * 1.7, hx0 + 2.45, hx0 + 2.9, hz - 1.15, hz - .6, .08), GLASS), (wall(('y', t), ey + t * 1.7, hx0 + 2.88, hx0 + 2.96, deck + 1.3, deck + 1.5, .12), DARK), (wall(('y', t), ey + t * 1.7, hx0 + 3.35, hx0 + 4.3, hz - 1.3, hz - .6, .06), WHITE), (wall(('y', t), ey + t * 1.7, hx0 + 3.42, hx0 + 4.23, hz - 1.23, hz - .67, .08), GLASS)]
    top += [(rod(hx1 - .7, ey + t * .9, hz + .1, hz + 1.5, .16, 10), HUB) for t in (-1, 1)] + [(rod(hx1 - .7, ey + t * .9, hz + 1.4, hz + 1.52, .2, 10), DARK) for t in (-1, 1)] + [(box(hx0 + .4, hx0 + 1.9, ey - .8, ey + .8, hz + .2, hz + .65, .06), PALE), (rod(hx0 + 1.15, ey, hz + .6, hz + .8, .55, 14), IRON), (rod(hx0 + 1.15, ey, hz + .7, hz + .86, .14, 8), HUB)]
    head = (ex + .4, 17.4); wx, wz, wr = -7.6, 7.2, 3.5; tail = (ex + 13.2, 10.2)
    for t in (-1, 1):
        y = ey + t * 1.5
        top += [(bar((u, ey + t * 1.98, deck - .4), (head[0] + (.25 if u > ex else -.25), ey + t * .8, head[1]), .42), yellow) for u in (ex - 2.6, ex + 3.6)]
        rung = lambda k, u: (u + (head[0] - u) * k, ey + t * (1.98 - 1.18 * k), deck - .4 + (head[1] - deck + .4) * k)
        top += [(bar(rung(k, ex - 2.6), rung(k, ex + 3.6), .2), yellow) for k in (.5, .68, .84)] + [(bar(rung(a, ex - 2.6 if i % 2 else ex + 3.6), rung(b, ex + 3.6 if i % 2 else ex - 2.6), .14), yellow) for i, (a, b) in enumerate(((.33, .5), (.5, .68), (.68, .84)))]
        top += [(bar((ex - 2.4, y, deck - .3), (wx - .3, y, wz), .42), yellow), (bar((ex - 2.4, y, deck + 2.6), (wx + 4.4, y, wz + 1.2), .3), yellow), (bar((wx + 4.6, y, wz + 1.2), (wx, y, wz), .32), yellow), (bar((ex - 2.6, y, deck - .2), (ex - 2.4, y, deck + 2.7), .32), yellow)]
        lo, up = (lambda f: (ex - 2.8 + (wx + 2.5 - ex) * f, deck + .2 + (wz - deck - .2) * f)), (lambda f: (ex - 2.4 + (wx + 6.8 - ex) * f, deck + 2.6 + (wz - deck - 1.4) * f))
        for i in range(8):
            a, b = i / 8, (i + 1) / 8; top.append((bar((up(a)[0], y, up(a)[1]), (lo(b)[0], y, lo(b)[1]), .16), yellow)); top.append((bar((up(b)[0], y, up(b)[1]), (lo(b)[0], y, lo(b)[1]), .13), yellow)) if i < 7 else None
        top += [(bar((ex + 3.2, ey + t * 1.4, deck + 2.7), (tail[0], y, tail[1]), .38), yellow), (bar((ex + 3.4, ey + t * 1.4, deck + .3), (tail[0] - 2.4, y, tail[1] - 1), .32), yellow)]
        hi, un = (lambda f: (ex + 3.2 + (tail[0] - ex - 3.2) * f, deck + 2.7 + (tail[1] - deck - 2.7) * f)), (lambda f: (ex + 3.4 + (tail[0] - 2.4 - ex - 3.4) * f, deck + .3 + (tail[1] - 1.3 - deck) * f))
        for i in range(1, 6): top += [(bar((hi(i / 6)[0], y, hi(i / 6)[1]), (un(i / 6)[0], y, un(i / 6)[1]), .13), yellow), (bar((hi(i / 6)[0], y, hi(i / 6)[1]), (un((i + 1) / 6)[0], y, un((i + 1) / 6)[1]), .16), yellow)]
        top += [(bar((head[0], ey + t * .8 + q, head[1] + .1), (wx + 3.4, y + q, wz + 1.2), .07), BLACK) for q in (-.14, .14)] + [(bar((head[0], ey + t * .8 + q, head[1] + .1), (tail[0] - .6, y + q, tail[1]), .07), BLACK) for q in (-.14, .14)]
        top += [(across(head[0], ey + t * .8, head[1] + .1, .55, .5, 16), IRON), (across(head[0], ey + t * .8, head[1] + .1, .4, .62, 14), yellow), (across(head[0], ey + t * .8, head[1] + .1, .14, .72, 8), HUB)]
    top += [(bar((up(k)[0], ey - 1.5, up(k)[1]), (up(k)[0], ey + 1.5, up(k)[1]), .18), yellow) for k in (.02, .25, .5, .75, .97)] + [(bar((hi(k)[0], ey - 1.5, hi(k)[1]), (hi(k)[0], ey + 1.5, hi(k)[1]), .16), yellow) for k in (.3, .55, .8)]
    # The boom's belt on its rollers, a mast top with a lamp, a ribbed counterweight.
    top += [(bar((ex - 2, ey, deck + .6), (wx + 1.8, ey, wz + .2), 1.5, .12), DARK), (bar((ex - 2, ey, deck + .4), (wx + 1.8, ey, wz), 1.2, .14), IRON)] + [(across(ex - 2 + (wx + 3.8 - ex) * k, ey, deck + .38 + (wz - deck - .4) * k, .12, 2.9, 8), HUB) for k in np.linspace(.06, .94, 6)]
    top += [(box(head[0] - .3, head[0] + .3, ey - .6, ey + .6, head[1] - .25, head[1] + .35), IRON), (rod(head[0], ey, head[1] + .3, head[1] + 1.5, .06, 6), IRON), (box(head[0] - .16, head[0] + .16, ey - .16, ey + .16, head[1] + 1.45, head[1] + 1.8), '#ff5722')]
    cw = (tail[0] - 3, tail[0] + .6, tail[1] - 1.8, tail[1] + 1.2); top += [(box(cw[0], cw[1], ey - 2, ey + 2, cw[2], cw[3], .22), FLAME[0])] + [(box(cw[0] + .55 + i * .83 - .07, cw[0] + .55 + i * .83 + .07, ey - 2.07, ey + 2.07, cw[2] + .3, cw[3] - .3), FLAME[1]) for i in range(4)] + stripes(cw[1], ey - 1.6, ey + 1.6, cw[2] + .3, cw[2] + .8, 1, 8) + [(box(u - .1, u + .1, v - .22, v + .22, cw[3] - .05, cw[3] + .3), DARK) for u in (cw[0] + .6, cw[1] - .6) for v in (ey - 1.2, ey + 1.2)] + lamp(cw[1], ey + 1.2, cw[3] - .5) + lamp(cw[1], ey - 1.2, cw[3] - .5)
    # Operator's cab at the root of the boom, looking at the wheel.
    top += [(Pos(ex - 4.1, ey - 2.6, 0) * Rot(0, 0, 180) * q, c) for q, c in cabin(-1.3, 1.3, -.85, .85, deck + .5, 2.5, ('#ffb300', '#ff8f00', '#ffca28'))] + [(box(ex - 5.2, ex - 2.8, ey - 3.3, ey - 1.8, deck + .2, deck + .55), IRON), (bar((ex - 3.2, ey - 2.4, 4.6), (ex - 4.6, ey - 2.6, deck + .3), .3), IRON)]
    # The wheel: a round rim on spokes, twelve open buckets with teeth.
    axle = lambda q, w, n=24: Pos(wx, ey, wz) * Rot(90, 0, 0) * Cylinder(q, w, n); at = lambda a, q: (wx + q * math.cos(a), ey, wz + q * math.sin(a))
    wheel = [(axle(wr - .5, 1.3) - axle(wr - 1.0, 2), FLAME[0]), (axle(wr - .42, .3) - axle(wr - .9, 2), FLAME[1]), (axle(1.0, 1.7, 16), IRON), (axle(.72, 2.0, 16), yellow), (axle(.36, 3.3, 12), HUB)] + [(bar(at(a, .7), at(a, wr - .8), .5, .26), FLAME[0]) for a in np.arange(8) * math.pi / 4]
    wheel += [(across(wx + .85 * math.cos(a), ey, wz + .85 * math.sin(a), .07, 1.86, 6), DARK) for a in np.arange(8) * math.pi / 4 + .2]
    for a in np.arange(12) * math.pi / 6 + .2:
        P_ = lambda q, d: (wx + q * math.cos(a + d), wz + q * math.sin(a + d)); out = [P_(wr - .56, -.14), P_(wr + .72, -.17), P_(wr + .74, -.09), P_(wr + .45, .1), P_(wr - .1, .2), P_(wr - .56, .2)]; void = [P_(wr - .4, -.4), P_(wr + .64, -.4), P_(wr + .62, -.1), P_(wr + .36, .06), P_(wr - .1, .13), P_(wr - .4, .13)]
        wheel.append((prism(out, ey - .9, ey + .9) - prism(void, ey - .78, ey + .78), IRON))
        tip, root = P_(wr + .98, -.2), P_(wr + .6, -.145); wheel += [(bar((root[0], ey + v, root[1]), (tip[0], ey + v, tip[1]), .14, .1), STEEL) for v in (-.7, -.23, .23, .7)]
    # The excavator's belt drops the clay into a feed hopper; a short bridge lifts it into the washing house.
    u0, u1, um = 9.65, 12.45, 11.05
    body += [*conveyor((ex + 2.4, ey - 1.75, 6.2), (um - .2, 3.75, 8.0), .9, yellow, .5), (loft_box((um - .7, um + .7, 3, 4.4, 5.5), (um - 1.3, um + 1.3, 2.4, 5, 6.7)), yellow)]
    body += [(box(u0, u1, 2.2, 5, .2, 5.3), CLAD), (box(u0 - .15, u1 + .15, 2.05, 5.15, .2, 1), CONCRETE), *flat_roof(u0 - .25, u1 + .25, 1.95, 5.25, 5.3, 5.7)] + ribs(('x', 1), u1, 2.35, 4.85, 1, 5.3, 1.25) + ribs(('x', -1), u0, 2.35, 4.85, 1, 5.3, 1.25) + ribs(('y', 1), 5, u0 + .15, u1 - .15, 1, 5.3, 1.25)
    body += brick_hall(9.8, 20.6, -13.4, -4.2, 8, 3.2, (4, 4, 3, 3)) + brick_stack(18.4, -1, 25)
    body += [(box(u0, u1, -4.6, -1.4, .2, 9), CLAD), (box(u0 - .15, u1 + .15, -4.4, -1.25, .2, 1.1), CONCRETE), *flat_roof(u0 - .3, u1 + .3, -4.8, -1.1, 9, 9.5)] + ribs(('x', 1), u1, -2.75, -1.55, 1.1, 9, 1.2) + ribs(('x', -1), u0, -2.75, -1.55, 1.1, 9, 1.2)
    body += gallery((um, 2.2, 3.4), (um, -1.4, 6.6), 1.5, 1.6, legs=())
    # Clay finished and heaped under a stacker.
    body += [(wall(('x', -1), 9.8, -12.9, -11.1, 6.3, 7.7, .2), IRON), *conveyor((9.9, -12, 6.9), (-2.2, -12, 8.6), 1.2, yellow, legs=(.3, .68))]
    stock = [(q, clay) for q in round_heap(4.6, 5.8, -2.6, -12.6)]
    # Settling basins, from milky to clear.
    for u, water in ((-18.4, '#b2ebf2'), (-12.4, '#4dd0e1')):
        body += [(box(u - 2.8, u + 2.8, -19.6, -9, .2, 1.3) - box(u - 2.35, u + 2.35, -19.15, -9.45, .7, 2), CONCRETE), (box(u - 2.4, u + 2.4, -19.2, -9.4, .5, 1), water), (box(u - 2.9, u + 2.9, -14.7, -13.9, 1.3, 1.5), IRON)] + [(bar((u - 2.9, v, 2.4), (u + 2.9, v, 2.4), .12), yellow) for v in (-14.65, -13.95)] + [(box(u + k - .06, u + k + .06, v - .06, v + .06, 1.4, 2.4), yellow) for k in (-2.8, 0, 2.8) for v in (-14.65, -13.95)]
    body += lodge(9.6, -20, yellow)
    return {'plant': body + top, 'wheel': turning(wheel, (wx, ey, wz)), 'stock': stock}

def chemical_works():
    """The chemical works on a 3x3 plot: a brick tower, reactors in a steel frame, gas spheres and treatment basins."""
    green, light, brick, dark = '#43a047', '#9ccc65', '#e67b56', '#985741'
    body = [*plot(22), (box(-6.6, -1.8, -22, 4, .2, .3), ASPHALT), (box(-1.8, 8, -3.4, 1, .2, .3), ASPHALT)]
    # Brick works with its tower.
    body += brick_hall(8.4, 20.6, 4.4, 15.4, 9.6, 3.6, (4, 4, 3, 3)) + brick_stack(17.6, 18.8, 31, 2)
    tx0, tx1, ty0, ty1, th = -.6, 8.6, 3.4, 12.6, 17
    body += [(box(tx0, tx1, ty0, ty1, .2, th), brick), (box(tx0 - .14, tx1 + .14, ty0 - .14, ty1 + .14, .2, 1.2), CONCRETE), (box(tx0 - .4, tx1 + .4, ty0 - .4, ty1 + .4, th, th + .8), WHITE)]
    for side, at, a, b in ((('y', -1), ty0, tx0, tx1), (('y', 1), ty1, tx0, tx1), (('x', -1), tx0, ty0, ty1), (('x', 1), tx1, ty0, ty1)):
        low = 10.6 if side == ('x', 1) else 6.4
        body += [(wall(side, at, q - .35, q + .35, 1.2, th, .22), dark) for q in (a + .38, (a + b) / 2, b - .38)] + [p for q in ((3 * a + b) / 4 + .1, (a + 3 * b) / 4 - .1)[:1 if side == ('x', 1) else 2] for z0, z1 in ((low, 10), (11.2, 14.6)) if z1 > low + 1 for p in glazing(side, at, q - 1.2, q + 1.2, max(z0, low), z1, 2)] + [(wall(side, at, a - .1, b + .1, 15.2, 16.2, .28), green)]
    body += gate(('y', -1), ty0, .4, 3.4, 4.4, green)
    fz = th + .8
    body += roof_plant(2.6, 9.4, fz) + handrail(tx0 - .2, tx1 + .2, ty0 - .2, ty1 + .2, fz)
    body += [(q, c) for q, c in zip(lathe([(1.3, fz + .5), (1.3, fz + 4), (.3, fz + 4.8)], 18, 6.2, 6), (CLAD, '#90a4ae'))] + [(rod(6.2, 6, fz - .1, fz + .5, 1.45, 18), IRON), (rod(6.2, 6, fz + 2.6, fz + 3.1, 1.36, 18), green)] + pipeline([(6.2, 6, fz + 1.0), (3.2, 8.7, fz + 1.0)], .22, '#90a4ae', 8) + climb(6.2, 6, fz, fz + 4.2, -45, 1.3, cage=False)
    # Reactors standing in an open steel frame.
    gx, gy, fl = (-20, -14.4, -8.8), (7.4, 13, 18.6), (6.4, 12.4, 18.4)
    body += [(box(gx[0] - .6, gx[2] + .6, gy[0] - .6, gy[2] + .6, .2, .7), CONCRETE)] + [(box(u - .32, u + .32, v - .32, v + .32, .6, fl[2]), green) for u in gx for v in gy]
    for z in fl:
        body += [(box(gx[0] - .5, gx[2] + .5, gy[0] - .5, gy[2] + .5, z, z + .35), IRON)] + handrail(gx[0] - .4, gx[2] + .4, gy[0] - .4, gy[2] + .4, z + .35)
    for k, (a, b) in enumerate(zip((.7,) + fl, fl)):
        for v in (gy[0], gy[2]): body.append((bar((gx[k % 2], v, a), (gx[k % 2 + 1], v, b), .3), green))
        for u in (gx[0], gx[2]): body.append((bar((u, gy[(k + 1) % 2], a), (u, gy[(k + 1) % 2 + 1], b), .3), green))
    for u, v, r_, h in ((-17.2, 10.2, 1.9, 25), (-11.6, 10.2, 1.9, 22), (-17.2, 15.8, 1.6, 29), (-11.6, 15.8, 1.9, 24)):
        body += [(q, c) for q, c in zip(lathe([(r_ * .5, 2), (r_, 3.4), (r_, h), (r_ * .35, h + 1.5)], 18, u, v), ('#90a4ae', WHITE, '#90a4ae'))] + [(rod(u, v, h - 2.2, h - 1.2, r_ + .05, 18), green), (rod(u, v, h + 1.3, h + 2.2, .3, 10), IRON), (rod(u, v, h + 2.1, h + 2.35, .46, 10), STEEL)] + [(rod(u, v, z, z + .14, r_ + .06, 18), STEEL) for z in (4.6, 8.6, 10.6, 14.6, 16.6, h - .3)] + [(box(u - .34, u + .34, v - r_ - .12, v, z, z + .9, .06), IRON) for z in (8.9, 14.9)]
        body += [(box(u + a * r_ * .6 - .15, u + a * r_ * .6 + .15, v + b * r_ * .6 - .15, v + b * r_ * .6 + .15, .6, 3.6), IRON) for a in (-1, 1) for b in (-1, 1)]
    # Pipe bridge from the frame to the tower.
    for v, c in ((8.6, light), (9.8, WHITE), (11, light)): body += pipeline([(-8.7, v, 14.2), (-.5, v, 14.2)], .38, c, 12, 2.6) + [(box(q - .1, q + .1, v - .5, v + .5, 13.65, 13.95), IRON) for q in (-7, -4.5, -2)]
    body += [(box(-8.6, -.4, 7.8, 11.8, 13.2, 13.7), IRON)] + [(bar((-4.6, v, .2), (-4.6, v, 13.3), .5), IRON) for v in (8, 11.6)] + [(bar((-4.6, 8, 4), (-4.6, 11.6, 9), .25), IRON)]
    # Gas spheres.
    for v in (-2.4, -14.4):
        u, rr, cz = -15, 4.8, 7; prof = [(rr * math.cos(a), cz + rr * math.sin(a)) for a in np.radians([-80, -60, -40, -20, 0, 20, 40, 60, 80])]
        body += [(q, WHITE) for q in lathe(prof, 22, u, v)] + [(rod(u, v, cz - .35, cz + .35, rr + .06, 22), green)] + disc_rail(u, v, cz + rr - .1, 1.9) + [(rod(u, v, cz + rr, cz + rr + 1.3, .4, 8), RED)]
        at = lambda i, q: (u + q * math.cos(math.pi * i / 3.5), v + q * math.sin(math.pi * i / 3.5))
        body += [(bar((*at(i, rr + .1), .2), (*at(i, rr - .1), cz + .3), .5), IRON) for i in range(7)] + [(bar((*at(i + g, rr + .1), 1), (*at(i + 1 - g, rr), 5.6), .14), IRON) for i in range(7) for g in (0, 1)] + [(Pos(*at(i, rr + .1), .4) * Box(1, 1, .5), CONCRETE) for i in range(7)] + climb(u, v, .2, 7.8, -90, rr + .1, ties=(6.8, 7.2))
    body += pipeline([(-15, -14.4, 2.6), (-15, -14.4, 1.3), (-15, 5.6, 1.3), (-15, 5.6, 5), (-15, 8.6, 5)], .28, light) + pipeline([(-15, -2.4, 1.3), (-15, -2.4, 2.6)], .28, light) + [(box(-15.35, -14.65, v - .15, v + .15, .2, 1.05), CONCRETE) for v in (-11, -7.5, -4.6, 1.2)]
    # Treatment basins full of green, and the laboratory.
    rakes = {}
    for u in (5.2, 14.8):
        v = -8.6; body += [(Pos(u, v, .2) * (extrude(RegularPolygon(4.3, 24), 1.6) - Pos(0, 0, .8) * extrude(RegularPolygon(3.85, 24), 2)), CONCRETE), (Pos(u, v, 1) * extrude(RegularPolygon(3.9, 24), .4), '#80cbc4'), (rod(u, v, 1, 2.4, .6, 8), CONCRETE)]
        rakes[f'rake{int(u > 9)}'] = turning([(box(u - .35, u + .35, v, v + 4.5, 2, 2.25), IRON)] + [(bar((u + s_ * .32, v, 3.1), (u + s_ * .32, v + 4.4, 3.1), .12), '#ffb300') for s_ in (-1, 1)] + [(box(u + s_ * .32 - .06, u + s_ * .32 + .06, v + q - .06, v + q + .06, 2.2, 3.1), '#ffb300') for s_ in (-1, 1) for q in (.1, 2.2, 4.3)], (u, v, 2))
    body += pipeline([(9.3, -8.6, .9), (10.7, -8.6, .9)], .3, light)
    body += block(6.6, 20.4, -20.4, -14.4, 5.8, brick, WHITE) + glazing(('y', -1), -20.4, 10, 19.8, 1.8, 4, 6, False) + [*door(('y', -1), -20.4, 7.4, 9.2, 2.9, light=False), (box(7, 9.6, -21.4, -20.3, 3, 3.3), green)] + glazing(('x', 1), 20.4, -19.6, -15.2, 1.8, 4, 3, False)
    body += vent(11, -17.4, 6.4) + vent(16.4, -17.4, 6.4) + glazing(('y', 1), -14.4, 7.4, 19.8, 1.8, 4, 8, False)
    drums = [(rod(4.8 + (i % 4) * 1.15, 2.4 - (i // 4) * 1.15, a, b, q, 12), k or c) for i, c in enumerate((green, green, WHITE, green, WHITE, green, green)) for a, b, q, k in ((.3, 1.9, .47, 0), (.3, .38, .5, HUB), (.8, .88, .5, HUB), (1.32, 1.4, .5, HUB), (1.84, 1.93, .5, HUB))]
    body += lodge(.6, -20, green)
    return {'plant': body, 'drums': drums, **rakes}

def roof_plant(x, y, z, w=3, fans=2):
    """Ventilation on a flat roof: a unit on its frame with louvres and fans, a duct and two flues."""
    parts = [(box(x - w / 2 + .1, x + w / 2 - .1, y - 1, y + 1, z - .1, z + .2), IRON), (box(x - w / 2, x + w / 2, y - 1.1, y + 1.1, z + .2, z + 1.5, .06), PALE), (box(x - w / 2 - .5, x - w / 2 + .1, y - .6, y + .6, z - .1, z + 1.1), STEEL)]
    for e in (-1, 1): parts += [(wall(('y', e), y + e * 1.1, x - w / 2 + .25, x + w / 2 - .25, z + .35, z + 1.3, .02), IRON)] + [(wall(('y', e), y + e * 1.1, x - w / 2 + .25, x + w / 2 - .25, q, q + .06, .07), STEEL) for q in np.arange(z + .42, z + 1.25, .17)]
    for i in range(fans):
        u = x + w * ((i + .5) / fans - .5); parts += [(rod(u, y, z + 1.45, z + 1.75, .62, 14), STEEL), (rod(u, y, z + 1.7, z + 1.78, .52, 14), IRON), (rod(u, y, z + 1.7, z + 1.86, .14, 8), STEEL)] + [(bar((u - .5 * math.cos(a), y - .5 * math.sin(a), z + 1.8), (u + .5 * math.cos(a), y + .5 * math.sin(a), z + 1.8), .09, .03), STEEL) for a in (.3, .3 + math.pi / 2)]
    return parts + [q for t in (0, 1) for q in ((rod(x + w / 2 + .9, y - .7 + 1.4 * t, z - .1, z + 1.9, .24, 10), '#90a4ae'), (rod(x + w / 2 + .9, y - .7 + 1.4 * t, z - .1, z + .15, .42, 10), IRON), (rod(x + w / 2 + .9, y - .7 + 1.4 * t, z + 1.86, z + 2.05, .4, 10), IRON))]
def oak_star(k):
    """The foresters' star: five lobed oak leaves joined at their stems; k is the radius of the ring round it."""
    half = [(.094, .14), (.2, .32), (.224, .41), (.188, .49), (.152, .494), (.182, .62), (.2, .71), (.152, .78), (.091, .782), (.097, .83), (.067, .91), (0, .936)]  # (across, along) one leaf, stem to tip
    points = []
    for n in range(5):
        a = -2 * math.pi * n / 5; points += [(k * (u * math.cos(a) - v * math.sin(a)), k * (u * math.sin(a) + v * math.cos(a))) for u, v in [(-u, v) for u, v in half] + half[-2::-1]]
    return Polygon(*points, align=None)
def forester_badge(x, y, z, k):
    """The foresters' star in its green ring on a white disc, facing the front."""
    face = lambda q: Pos(x, y, z) * Rot(90, 0, 0) * q
    return [(face(Cylinder(k * 1.05, .24, 20)), '#388e3c'), (face(Cylinder(k * .95, .3, 20)), WHITE), (face(extrude(oak_star(k * .97), .22, dir=(0, 0, 1))), '#388e3c')]
def timber_yard():
    """The timber merchant on a 2x2 plot: a red gantry crane over the log stacks, board racks in an open shed, a brick office."""
    brick, dark, red = '#e67b56', '#985741', RED
    body = [*plot(14.8), (box(6.2, 9.8, -14.8, -1, .2, .3), ASPHALT)]
    # Open shed along the back, racks of sawn boards in its bays.
    x0, x1, y0, y1, eave = -13.8, 4.2, 7, 13.8, 7; roof_z = lambda y: eave - .5 + 2.6 * (y - y0 + 1.2) / (y1 - y0 + 1.7)
    body += [(box(x0 + .1, x1 - .1, y1 - .4, y1 - .05, .2, eave + 1.7), dark)] + [(ring([(y0 + .6, .2), (y1, .2), (y1, roof_z(y1)), (y0 + .6, roof_z(y0 + .6))], u, u + .4), dark) for u in (x0, x1 - .4)] + [(wall(('y', 1), y1 - .05, u - .06, u + .06, .9, eave + 1.65, .09), '#74502f') for u in np.linspace(x0 + .5, x1 - .5, 17)] + [(wall(('x', t), at, v - .06, v + .06, .9, roof_z(v) - .1, .08), '#74502f') for t, at in ((-1, x0), (1, x1)) for v in np.linspace(y0 + .9, y1 - .3, 6)] + [(box(x0 - .1, x1 + .1, y1 - .45, y1 + .1, .2, .9), CONCRETE)]
    body += [(corrugated((y0 - 1.2, eave - .5), (y1 + .5, eave + 2.1), x0 - .5, x1 + .5, 1.1, .22), '#7b8f9a'), (box(x0, x1, y0 - .2, y0 + .2, eave - .9, eave - .35), LARCH)]
    posts = np.linspace(x0 + .3, x1 - .3, 5); boards = []
    for u in posts: body += [(box(u - .25, u + .25, y0 - .25, y0 + .25, .2, eave - .5), LARCH), (box(u - .15, u + .15, y1 - 4.6, y1 - .3, .2, eave - .6), LARCH_DARK)]
    for i, (a, b) in enumerate(zip(posts, posts[1:])):
        for k in range(3):
            z = .5 + k * 2; body.append((box(a, b, y1 - 4.5, y1 - .4, z - .2, z), LARCH_DARK))
            boards += [(box(a + .4, b - .4 - .3 * ((i + k + n) % 2), y1 - 4.7 + .1 * n, y1 - .6, z + .02 + n * .42, z + .4 + n * .42), ('#fec19b', '#ffcc80', '#fba67d')[(i + k + n) % 3]) for n in range(3 if (i + 2 * k) % 4 else 2)]
    # Brick office.
    body += block(6.6, 14, 4.6, 12, 9.4, brick, WHITE) + glazing(('y', -1), 4.6, 9.6, 13.4, 1.6, 4, 3) + glazing(('x', 1), 14, 5.6, 11, 1.6, 4, 3) + glazing(('x', 1), 14, 5.6, 11, 5.3, 7.6, 3) + glazing(('y', -1), 4.6, 7.4, 13.2, 5.3, 7.6, 4) + [*door(('y', -1), 4.6, 7.3, 9, 3.2, light=False), (box(7, 9.3, 3.3, 4.7, 3.3, 3.6), red)]
    body += roof_plant(9.6, 8.6, 10) + glazing(('y', 1), 12, 7.6, 13, 5.3, 7.6, 4) + glazing(('y', 1), 12, 7.6, 13, 1.6, 4, 4)
    # Crane rails and the gantry, a node that runs along X.
    ya, yb = -12.6, 4.4
    body += [(box(-14, 4.6, v - .5, v + .5, .2, .4), CONCRETE) for v in (ya, yb)] + [(box(-14, 4.6, v - .12, v + .12, .4, .62), IRON) for v in (ya, yb)] + [(box(u - .3, u + .3, v - .5, v + .5, .4, 1.5), '#ffb300') for u in (-14, 4.6) for v in (ya, yb)]
    gx, top = -4.6, 12.4; crane = []
    for v in (ya, yb):
        crane += [(box(gx - 2.9, gx + 2.9, v - .45, v + .45, .85, 1.7), IRON)] + [(across(gx + t, v, .95, .42, .5, 14), IRON_LIGHT) for t in (-2.2, 2.2)] + [(across(gx + t, v, .95, .2, 1.0, 8), HUB) for t in (-2.2, 2.2)] + motor(gx + .2, v, 1.95, .24, .8) + [(bar((gx + t * 1.95, v, 5.4), (gx - t * 1.2, v, top - .4), .22), FLAME[1]) for t in (-1, 1)] + [(box(gx + t * 2.9 - .1, gx + t * 2.9 + .1, v - .3, v + .3, 1, 1.5), DARK) for t in (-1, 1)] + [(bar((gx + t * 2.5, v, 1.6), (gx + t * 1.1, v, top), .6), red) for t in (-1, 1)] + [(bar((gx - 2, v, 5.4), (gx + 2, v, 5.4), .4), red)]
    crane += [p for t in (-1, 1) for p in girder(gx + t * 1.1 - .32, gx + t * 1.1 + .32, ya - 1.6, yb + 1.6, top, top + 1.3, red, FLAME[1])] + [(bar((gx - 2.5 + e + 1.4 * k, ya - .42, 1.6 + (top - 1.6) * k), (gx - 2.5 + e + 1.4 * (k + 1 / 6), ya - .42, 1.6 + (top - 1.6) * (k + 1 / 6)), .08), '#ffb300') for e in (-.24, .24) for k in np.arange(6) / 6] + [(bar((gx - 2.74 + 1.4 * k, ya - .42, 1.6 + (top - 1.6) * k), (gx - 2.26 + 1.4 * k, ya - .42, 1.6 + (top - 1.6) * k), .06), '#ffb300') for k in np.arange(.03, 1, .05)] + [(box(gx - 2.55 + 1.4 * k, gx - 2.45 + 1.4 * k, ya - .45, ya - .2, 1.55 + (top - 1.6) * k, 1.65 + (top - 1.6) * k), '#ffb300') for k in (.08, .33, .58, .83)] + [(box(gx - 1.2, gx + 1.2, v - .3, v + .3, top + .2, top + .9), red) for v in (ya - 1.2, yb + 1.2)]
    ty = -5.4
    crane += [(box(gx - 1.6, gx + 1.6, ty - 1.3, ty + 1.3, top + 1.5, top + 1.8), '#ffb300'), (box(gx - 1.35, gx + .35, ty - 1.1, ty + .1, top + 1.75, top + 2.75, .1), '#ffb300'), (across(gx, ty + .7, top + 2.15, .38, 1.0, 14), IRON), (tube((gx - 1.2, ty + .7, top + 2.15), (gx + 1.2, ty + .7, top + 2.15), .3, 12), STEEL)] + motor(gx + .95, ty - .55, top + 2.1, .27, .8, 'y') + [(across(gx + a, ty + b, top + 1.5, .18, .3, 10), DARK) for a in (-1.1, 1.1) for b in (-1, 1)] + [(wall(('y', t), ty - (1.1 if t < 0 else -.1), gx - 1.2, gx + .2, top + q, top + q + .07, .03), '#ff8f00') for t in (-1, 1) for q in (2.0, 2.2, 2.4)]
    crane += [(box(gx + a - .07, gx + a + .07, ya + b - .07, ya + b + .07, top - 2.5, top - .1), WHITE) for a in (-.9, 0, .9) for b in (.7, 2.7)] + [(box(gx + a - .07, gx + a + .07, ya + 1.63, ya + 1.77, top - 2.5, top - .1), WHITE) for a in (-.9, .9)] + [(box(gx - .9, gx + .9, ya + .7, ya + 2.7, top - 2.5, top - .1), GLASS), (box(gx - 1.1, gx + 1.1, ya + .5, ya + 2.9, top - .3, top), WHITE), (box(gx - 1, gx + 1, ya + .6, ya + 2.8, top - 2.9, top - 2.5), red)]
    crane += [(rod(gx + a, ty + b, 8.6, top + 1.4, .07, 4), BLACK) for a in (-.5, .5) for b in (-.4, .4)] + [(box(gx - .9, gx + .9, ty - .6, ty + .6, 7.9, 8.7), '#ffb300')]
    for a in (-.7, .7): crane += [(bar((gx + a, ty + t * .3, 8), (gx + a, ty + t * 1.35, 6.9), .28), IRON) for t in (-1, 1)] + [(bar((gx + a, ty + t * 1.35, 7), (gx + a, ty + t * .75, 5.6), .26), IRON) for t in (-1, 1)]
    for v, z, c in ((-.5, 6.35, '#74502f'), (.52, 6.35, '#8c6a48'), (0, 7.2, '#66462b')): crane += [(Pos(gx, ty + v, z) * Rot(0, 90, 0) * Cylinder(.5, 7, 10), c), (Pos(gx, ty + v, z) * Rot(0, 90, 0) * Cylinder(.4, 7.08, 8), LOG_END)]
    logs = log_pile(-9.6, -8.2, 7.4, .55, 4) + log_pile(-9.6, -.2, 7.4, .55, 3) + log_pile(.4, -8.2, 7, .5, 3)
    boards += lumber(.4, -.4, 5, 2.4, 2) + lumber(.4, 2.6, 5, 2.2, 1) + lumber(12.2, -3.4, 3.4, 2.4, 3) + lumber(12.2, -7, 3.4, 2.4, 2)
    body += lodge(12, -12.8, red)
    return {'plant': body, 'crane': crane, 'logs': logs, 'boards': boards}

def print_works():
    """The printing house on a 2x2 plot: a saw-tooth brick hall, an office block, four ink tanks banded in the printer's colours."""
    brick, dark, ink = '#e67b56', '#985741', ('#03a9f4', '#e91e63', '#ffeb3b', '#212121')
    body = [*plot(14.8), (box(3, 7, -14.8, -9.2, .2, .3), ASPHALT), (box(-13, 7, -9.2, -5, .2, .3), ASPHALT)]
    # Press hall: four saw teeth, their glass to the left, sheet metal to the right.
    x0, x1, y0, y1, eave, n = -13.6, 4.4, -1, 13.4, 7.6, 4; step = (x1 - x0) / n
    body += [(box(x0, x1, y0, y1, .2, eave), brick), (box(x0 - .14, x1 + .14, y0 - .14, y1 + .14, .2, 1.1), CONCRETE)]
    for i in range(n):
        a = x0 + i * step; b = a + step
        body += [(prism([(a, eave), (b, eave), (a + .5, eave + 3.2)], y0, y1), brick), (bar((a + .33, (y0 + y1) / 2, eave + 3.33), (b + .06, (y0 + y1) / 2, eave + .15), y1 - y0 + .8, .3), '#7b8f9a')] + [(bar((a + .4, v, eave + 3.3), (b + .03, v, eave + .2), .1, .42), '#5f6f78') for v in np.linspace(y0 - .3, y1 + .3, 13)] + [(box(b - .22, b + .06, y0 - .3, y1 + .3, eave - .05, eave + .14), STEEL)] + [(bar((a + .07 + .4 * q / 3.2, y0 + .5, eave + q), (a + .07 + .4 * q / 3.2, y1 - .5, eave + q), .14), WHITE) for q in (.42, 2.86)] + [(bar((a + .1, y0 + .7 + (y1 - y0 - 1.4) * k / 10, eave + .4), (a + .43, y0 + .7 + (y1 - y0 - 1.4) * k / 10, eave + 2.86), .16 if k % 2 == 0 else .07, .46), WHITE) for k in range(11)]
        body += [(bar((a + .1, y0 + .7 + (y1 - y0 - 1.4) * (k + .5) / 5, eave + .5), (a + .4, y0 + .7 + (y1 - y0 - 1.4) * (k + .5) / 5, eave + 2.7), 2.3, .3), GLASS) for k in range(5)]
    for u in np.linspace(x0, x1, n + 1): body += [(wall(side, at, max(x0 + .02, u - .3), min(x1 - .02, u + .3), 1.1, eave - .4, .2), dark) for side, at in ((('y', -1), y0), (('y', 1), y1))]
    body += [(wall(side, at, x0 - .1, x1 + .1, eave - .75, eave - .2, .26), WHITE) for side, at in ((('y', -1), y0), (('y', 1), y1))] + [(wall(('x', -1), x0, y0 - .1, y1 + .1, eave - .75, eave - .2, .26), WHITE)]
    for i in range(n):
        m = x0 + (i + .5) * step; body += glazing(('y', 1), y1, m - 1.5, m + 1.5, 2.2, 5.8, 3) + (glazing(('y', -1), y0, m - 1.5, m + 1.5, 2.2, 5.8, 3) if i % 2 else gate(('y', -1), y0, m - 1.5, m + 1.5, 4.6, '#1e7ee5'))
    body += glazing(('x', -1), x0, .4, 12, 2.2, 5.8, 6) + glazing(('x', -1), 4.4, 3.2, 9.2, 11.1, 12.9, 4, False)
    # Office tower with the house colours on its cornice.
    tx0, tx1, ty0, ty1, th = 4.4, 13.6, 1.6, 10.8, 13.4
    body += [(box(tx0, tx1, ty0, ty1, .2, th), brick), (box(tx0 - .14, tx1 + .14, ty0 - .14, ty1 + .14, .2, 1.1), CONCRETE), (box(tx0 - .4, tx1 + .4, ty0 - .4, ty1 + .4, th, th + .7), WHITE)]
    for side, at, a, b in ((('y', -1), ty0, tx0, tx1), (('y', 1), ty1, tx0, tx1), (('x', 1), tx1, ty0, ty1)):
        body += [(wall(side, at, q - .3, q + .3, 1.1, th, .2), dark) for q in (a + .33, b - .33)]
        for z in (2, 5.8, 9.6): body += glazing(side, at, a + 1.2, b - 1.2, z, z + 2.5, 4) if z > 2 or side[0] == 'x' else []
    body += [*door(('y', -1), ty0, 8, 10, 3.2, light=False), (box(7.4, 10.6, .1, 1.7, 3.4, 3.7), '#1e7ee5')] + glazing(('y', -1), ty0, 5.4, 7.2, 1.6, 4, 1) + glazing(('y', -1), ty0, 10.9, 12.7, 1.6, 4, 1)
    body += roof_plant(8.2, 7, th + .7, 4) + handrail(tx0 - .2, tx1 + .2, ty0 - .2, ty1 + .2, th + .7)
    body += [(wall(('y', -1), ty0 - .4, 5.3 + i * .95, 6.1 + i * .95, th + .05, th + .65, .1), c) for i, c in enumerate(ink)]
    # Ink silos: cyan, magenta, yellow, black.
    # Their pipes run over the roofs of the silos and into the brickwork between two rows of windows.
    for i, c in enumerate(ink):
        u, v = 10.2 + 2.9 * (i % 2), -9.6 + 2.9 * (i // 2)
        body += [(q, k) for q, k in zip(lathe([(.5, 1.5), (1.25, 2.7), (1.25, 7.2), (.4, 8.2)], 18, u, v), ('#90a4ae', WHITE, '#90a4ae'))] + [(rod(u, v, 4.9, 6.3, 1.29, 18), c)] + [(rod(u, v, z, z + .1, 1.3, 18), STEEL) for z in (2.75, 4.2, 7.0)] + [(bar((u + a * .95, v + b * .95, .2), (u + a * .85, v + b * .85, 3.2), .22), IRON) for a in (-1, 1) for b in (-1, 1)] + [*pipeline([(u, v, 8), (u, v, 9.13 - .4 * (i // 2)), (u, -4.9, 9.13 - .4 * (i // 2))], .12, c, 8, 6)]
    body += [(box(9.6, 13.7, -5, -4.4, 8.5, 9.35, .06), IRON_LIGHT), (box(11.35, 11.85, -4.95, -4.45, .2, 8.7), IRON), (box(11.1, 12.1, -5.2, -4.2, .2, .5), CONCRETE)] + pipeline([(11.6, -4.6, 8.95), (11.6, 1.7, 8.95)], .24, IRON_LIGHT, 10, 2.2)
    rolls = [p for i in range(3) for p in roll(-12 + i * 2.7, -11.8, 1.55, 1.3, 3.2)] + [p for i in range(2) for p in roll(-10.65 + i * 2.7, -11.8, 1.55 + 2.26, 1.3, 3.2)]
    papers = [(box(u - .8, u + .8, v - .8, v + .8, .3, .5), '#74502f') for u, v in ((-3.2, -11), (-1, -11), (-3.2, -13), (-1, -13))]
    for k, (u, v) in enumerate(((-3.2, -11), (-1, -11), (-3.2, -13), (-1, -13))): papers += [(box(u - .7, u + .7, v - .7, v + .7, .5 + z * .5, .94 + z * .5), WHITE if (z + k) % 2 else '#cfd8dc') for z in range(2 + k % 3)]
    body += lodge(9, -13, '#1e7ee5')
    return {'plant': body, 'rolls': rolls, 'papers': papers}

def forestry_lodge():
    """The forestry office on a 2x2 plot: the log house with the forester's badge on its gable, a fire lookout, parking bays and the nursery beds."""
    roof = '#2e7d32'
    body = [*plot(14.8), (box(-9.7, -6.1, -14.8, -11.4, .2, .3), ASPHALT), (box(-5.2, -1.6, -11.4, 1.4, .2, .3), ASPHALT)]
    hx, hy = -3.4, 6.6
    body += [(Pos(hx, hy, .2) * q, c) for q, c in forestry_office()['lodge'] if q.bounding_box().min.Y > -5.8]  # without its apron and flag
    # A cross gable over the porch carries the forester's badge; the same star marks the board at the gate.
    gy = hy - 5.1; peak, low, w = 6.9, 4.1, 2.5
    body += [(prism([(hx - w + .4, low), (hx + w - .4, low), (hx, peak - .45)], gy + .35, hy), CUT)]
    body += [(bar((hx + t * (w + .15), (gy + hy) / 2, low - .1), (hx - t * .06, (gy + hy) / 2, peak), hy - gy, .24), roof) for t in (-1, 1)] + [(bar((hx + t * (w + .2), gy + .02 * t, low - .12), (hx - t * .06, gy + .02 * t, peak + .02), .14, .36), WHITE) for t in (-1, 1)]
    body += [(box(hx + t * 1.7 - .12, hx + t * 1.7 + .12, gy + .3, gy + .54, .9, low + .3), LARCH) for t in (-1, 1)] + forester_badge(hx, gy + .3, 4.98, .9)
    body += [(box(u - .13, u + .13, -13.1, -12.85, .2, 3.1), LARCH) for u in (-4.6, -.8)] + [(box(-4.9, -.5, -13.2, -12.75, 1.3, 2.8), LARCH_DARK), (box(-2.9, -.9, -13.26, -13, 2.1, 2.45), CUT), (box(-2.9, -1.4, -13.26, -13, 1.6, 1.85), CUT)] + forester_badge(-3.9, -13.2, 2.05, .66)
    # Fire lookout.
    wx, wy, fl = 9.4, 7.4, 15.4; k = lambda z: 2.9 - 1.1 * z / fl; leg = lambda s_, t, z: (wx + s_ * k(z), wy + t * k(z), z)
    body += [(bar(leg(a, b, .2), leg(a, b, fl), .5), LARCH) for a in (-1, 1) for b in (-1, 1)] + [(box(wx + a * k(0) - .5, wx + a * k(0) + .5, wy + b * k(0) - .5, wy + b * k(0) + .5, .2, .7), CONCRETE) for a in (-1, 1) for b in (-1, 1)]
    zs = (.9, 5.4, 10, fl - .3)
    for i, (a, b) in enumerate(zip(zs, zs[1:])):
        q = (-1) ** i
        body += [(bar(leg(-q, t, a), leg(q, t, b), .3), LARCH_DARK) for t in (-1, 1)] + [(bar(leg(t, -q, a), leg(t, q, b), .3), LARCH_DARK) for t in (-1, 1)] + [(bar(leg(-1, t, b), leg(1, t, b), .36), LARCH) for t in (-1, 1)] + [(bar(leg(t, -1, b), leg(t, 1, b), .36), LARCH) for t in (-1, 1)]
    body += [(box(wx - 3.1, wx + 3.1, wy - 3.1, wy + 3.1, fl, fl + .35), LARCH_DARK)] + handrail(wx - 3, wx + 3, wy - 3, wy + 3, fl + .35, 1.1, LARCH)
    body += [(box(wx - 2, wx + 2, wy - 2, wy + 2, fl + .3, fl + 1.5), '#a9784f'), (box(wx - 1.85, wx + 1.85, wy - 1.85, wy + 1.85, fl + 1.5, fl + 3), GLASS), (box(wx - 2, wx + 2, wy - 2, wy + 2, fl + 3, fl + 3.4), '#a9784f')] + [(box(wx + a * 1.85 - .15, wx + a * 1.85 + .15, wy + b * 1.85 - .15, wy + b * 1.85 + .15, fl + 1.4, fl + 3.1), LARCH) for a in (-1, 1) for b in (-1, 1)]
    body += [(loft_box((wx - 2.9, wx + 2.9, wy - 2.9, wy + 2.9, fl + 3.4), (wx - .15, wx + .15, wy - .15, wy + .15, fl + 5.8)), roof), *((loft_box((wx - q - .17, wx + q + .17, wy - q - .17, wy + q + .17, z - .1), (wx - q + .05, wx + q - .05, wy - q + .05, wy + q - .05, z + .1)), '#388e3c') for z, q in ((fl + 3.45 + .4 * n, 2.9 - (.05 + .4 * n) * 2.75 / 2.4) for n in range(6))), *((bar((wx + a * 2.93, wy + b * 2.93, fl + 3.42), (wx, wy, fl + 5.86), .16), '#1b5e20') for a in (-1, 1) for b in (-1, 1)), *((box(wx + a - .06, wx + a + .06, wy + t * 1.9 - .06, wy + t * 1.9 + .06, fl + 1.45, fl + 3.05), LARCH) for a in (-.65, .65) for t in (-1, 1)), *((box(wx + t * 1.9 - .06, wx + t * 1.9 + .06, wy + a - .06, wy + a + .06, fl + 1.45, fl + 3.05), LARCH) for a in (-.65, .65) for t in (-1, 1)), *((box(wx - 2.06, wx + 2.06, wy - 2.06, wy + 2.06, z, z + .1), '#8c6a48') for z in (fl + .7, fl + 1.1, fl + 1.42)), (rod(wx, wy, fl + 5.6, fl + 8.6, .1, 6), WHITE)]
    # Ladder in two flights up the front.
    for t in (-.45, .45): body.append((bar((wx + t, wy - k(0) - .5, .2), (wx + t, wy - k(fl) - .35, fl + .2), .16), CUT))
    body += [(box(wx - .5, wx + .5, wy - k(z) - .5 + .15 * z / fl - .08, wy - k(z) - .5 + .15 * z / fl + .08, z - .07, z + .07), CUT) for z in np.arange(.8, fl, .9)]
    # Parking for the foresters' cars: three bays beside the drive, centred at (-10.7, -9.6), (-10.7, -6.2) and (-10.7, -2.8), noses to -X.
    body += [(box(-13.7, -5.2, -11.4, -1, .2, .3), ASPHALT)] + [(box(-13.5, -8, v - .07, v + .07, .29, .33), WHITE) for v in (-11.3, -7.9, -4.5, -1.1)] + [(box(-13.45, -13.15, v - .9, v + .9, .29, .5), LARCH) for v in (-9.6, -6.2, -2.8)]
    body += [(box(-14.06, -13.94, -.5, -.38, .2, 3), IRON_LIGHT), (box(-14.45, -13.55, -.56, -.46, 2.1, 3), '#1e7ee5'), (box(-14.2, -14.07, -.62, -.5, 2.25, 2.85), WHITE), (box(-14.1, -13.8, -.62, -.5, 2.72, 2.85), WHITE), (box(-14.1, -13.8, -.62, -.5, 2.45, 2.58), WHITE), (box(-13.88, -13.76, -.62, -.5, 2.5, 2.8), WHITE)]
    # Nursery beds, left bare: the engine plants all trees, seedlings too.
    for v in (-12.2, -9.2, -6.2, -3.2):
        body += [(box(1.2, 13.4, v - .95, v + .95, .2, .6), SOIL)] + [(box(1, 13.6, v + t - .1, v + t + .1, .2, .75), LARCH) for t in (-1.05, 1.05)] + [(box(u - .1, u + .1, v - 1.1, v + 1.1, .2, .7), LARCH) for u in (1.1, 13.5)]
        body += [(box(1.4, 13.2, v + t - .16, v + t + .16, .55, .7), '#74502f') for t in (-.5, .5)]
    flag = [(box(wx + .1, wx + 3, wy - .05, wy + .05, fl + 6.7, fl + 8.5), WHITE), (Pos(wx + 1.55, wy + .09, fl + 7.6) * Rot(90, 0, 0) * extrude(oak_star(.85), .18, dir=(0, 0, 1)), '#388e3c')]
    return {'plant': body, 'flag': turning(flag, (wx, wy, fl))}

def timber_gable(x0, x1, y0, y1, base, eave, rise, roof='#5f6f78', course='#4d5a61'):
    """A boarded timber house on a stone base, its ridge along X, shingles in courses."""
    wood, batten, mid = '#a9784f', '#8c6a48', (y0 + y1) / 2; over = 1; slope = rise / (mid - y0); low = eave - over * slope
    parts = [(box(x0 - .2, x1 + .2, y0 - .2, y1 + .2, .2, base), STONE), (box(x0, x1, y0, y1, base, eave), wood), (gable_wall(y0, y1, eave, (y0 - over, low + .15), (mid, eave + rise + .15), x0, x1), wood)]
    parts += [(wall(side, at, u - .1, u + .1, base, eave - .05, .09), batten) for side, at, a, b in ((('y', -1), y0, x0, x1), (('y', 1), y1, x0, x1), (('x', -1), x0, y0, y1), (('x', 1), x1, y0, y1)) for u in np.linspace(a + .12, b - .12, max(2, round((b - a) / 1.1)))]
    parts += [(ring([(y0 - over, low + .05), (mid, eave + rise + .05), (y1 + over, low + .05), (y1 + over, low + .4), (mid, eave + rise + .45), (y0 - over, low + .4)], x0 - .8, x1 + .8), roof)]
    n = 7
    parts += [(bar((x0 - .85, mid + t * (mid - y0 + over) * k / n, eave + rise + .47 - (rise + over * slope) * k / n), (x1 + .85, mid + t * (mid - y0 + over) * k / n, eave + rise + .47 - (rise + over * slope) * k / n), .14), course) for t in (-1, 1) for k in range(1, n)]
    return parts + ridge_cap(x0 - .92, x1 + .92, mid, eave + rise + .47, slope, slope, course, .06, .6)

def water_sawmill():
    """The estate's water-powered sawmill on a 2x2 plot: an overshot wheel under its flume, a boarded mill, a frame saw in the open bay."""
    wood, dark, wet, water = '#8c6a48', '#66462b', '#573b25', '#4fc3f7'
    body = [*plot(14.8), (box(-6, -2.2, -14.8, -1.6, .2, .3), '#a58a68'), (box(-2.2, 10, -4.8, -1.6, .2, .3), '#a58a68'), (box(6.4, 10, 3.4, 5.4, .2, .3), '#a58a68')]
    body += timber_gable(-12.6, 2.4, 4.2, 12.4, 1.7, 7, 3.9)
    body += [q for u in (-11, -1.2) for q in glazing(('y', -1), 4.2, u - .9, u + .9, 3.6, 5.8, 2)] + [q for u in (-10, -5, 0) for q in glazing(('y', 1), 12.4, u - .9, u + .9, 3.6, 5.8, 2)] + glazing(('x', -1), -12.6, 5.6, 7.4, 3.6, 5.8, 2) + glazing(('x', -1), -12.6, 9.2, 11, 3.6, 5.8, 2) + glazing(('x', -1), -12.6, 7.5, 9.1, 8, 9.4, 2, False)
    # The wheel, its axle along Y, and the race it empties into.
    wx, wy, wz, wr = -6, 2.1, 3.9, 3.2; at = lambda a, r_, y: (wx + r_ * math.cos(a), y, wz + r_ * math.sin(a)); wheel = [(across(wx, wy, wz, .34, 3.2, 8), IRON), (across(wx, wy, wz, .62, 1.7, 10), wet)]
    for t in (-1, 1):
        y = wy + t * .78; wheel += [(Pos(wx, y, wz) * Rot(90, 0, 0) * (Cylinder(wr, .16, 24) - Cylinder(wr - .45, 1, 24)), wood)] + [(bar(at(a, .4, y), at(a, wr - .3, y), .2), wood) for a in np.arange(8) * math.pi / 4]
    for a in np.arange(16) * math.pi / 8: wheel.append((bar(at(a, wr - .52, wy), at(a + .13, wr + .04, wy), 1.42, .1), wet))
    body += [(box(wx - .5, wx + .5, .02, .74, .3, wz - .3), STONE), (box(wx - .4, wx + .4, .15, .65, wz - .35, wz + .4), dark)]
    x0, x1 = -10.6, 14.6
    body += [(box(x0, x1, y - .3, y + .3, .2, 1), STONE) for y in (.4, 3.6)] + [(box(x0 - .5, x0 + .1, .04, 3.96, .2, 1.4), STONE), (box(x0 + .1, x1, .7, 3.3, .22, .6), water)]
    # Flume on trestles, bringing water over the top of the wheel.
    fz = 7.3
    body += [(box(-14.6, -5.6, wy - .75, wy + .75, fz, fz + .16), wood), (box(-14.6, -5.7, wy - .6, wy + .6, fz + .12, fz + .5), water)] + [(box(-14.6, -5.6, wy + t * .7 - .08, wy + t * .7 + .08, fz + .1, fz + .8), wood) for t in (-1, 1)] + [(box(-5.75, -5.45, wy - .55, wy + .55, 6.9, fz + .4), '#b3e5fc')]
    for u in (-14, -10.9): body += [(bar((u, wy + t * 1.3, .2), (u, wy + t * .55, fz), .3), dark) for t in (-1, 1)] + [(box(u - .15, u + .15, wy - 1.1, wy + 1.1, z, z + .25), dark) for z in (3.2, fz - .25)]
    body += [(bar((-14, wy - .8, 3.4), (-10.9, wy - .65, fz - .3), .2), dark)]
    # Plank bridge over the tail race.
    body += [(box(6.2, 10.2, y - .2, y + .2, .95, 1.2), dark) for y in (.4, 3.6)] + [(box(6.3 + i * .49, 6.74 + i * .49, -.3, 4.3, 1.2, 1.36), wood) for i in range(8)]
    body += [(ring([(-1.7, .25), (-.3, .25), (-.3, 1.3)], 6.4, 10), '#a58a68'), (ring([(4.3, .25), (5.7, .25), (4.3, 1.3)], 6.4, 10), '#a58a68')] + [(box(u - .1, u + .1, y - .1, y + .1, 1.2, 2.3), dark) for u in (6.3, 10.1) for y in (-.1, 2, 4.1)] + [(box(u - .08, u + .08, -.2, 4.2, 2.2, 2.36), dark) for u in (6.3, 10.1)]
    # Open saw bay against the gable, the frame saw and its log carriage.
    body += [(box(u - .2, u + .2, v - .2, v + .2, .2, 5.6), wood) for u in (7.6, 13.4) for v in (6, 12)] + [(box(2.4, 13.8, v - .18, v + .18, 5.4, 5.8), wood) for v in (6, 12)] + [(ring([(5, 5.5), (9, 7.6), (13, 5.5), (13, 5.8), (9, 7.95), (5, 5.8)], 2.3, 14.3), '#5f6f78'), *((bar((2.35, 9 + t * q, 7.95 - q * .5375 + .02), (14.36, 9 + t * q, 7.95 - q * .5375 + .02), .13), '#4d5a61') for t in (-1, 1) for q in (.9, 1.7, 2.5, 3.3)), *ridge_cap(2.4, 14.42, 9, 7.95, .5375, .5375, '#4d5a61', .06, .5), *((bar((u, v, 4.4), (u + e * .9, v, 5.45), .2), dark) for u, e in ((7.6, 1), (7.6, -1), (13.4, -1)) for v in (6, 12)), (ring([(5.9, 5.75), (12.1, 5.75), (9, 7.5)], 13.5, 13.7), '#a9784f')]
    body += [(box(4.6, 5.2, v - .25, v + .25, .2, 4.9), IRON) for v in (7.7, 10.3)] + [(box(4.5, 5.3, 7.4, 10.6, 4.5, 5), IRON), (box(4.7, 5.1, 7.9, 10.1, 3.4, 3.7), RED), (box(4.7, 5.1, 7.9, 10.1, .9, 1.2), RED)] + [(box(4.85, 4.95, 8.4 + i * .4, 8.44 + i * .4, 1.1, 3.5), STEEL) for i in range(4)]
    body += [(box(2.6, 13.6, 9 + t * .7 - .08, 9 + t * .7 + .08, .22, .42), IRON) for t in (-1, 1)] + [(box(u - .12, u + .12, 7.9, 10.1, .2, .3), dark) for u in np.arange(3.2, 13.6, 1.3)]
    saw = [(box(5.6, 12.4, 9 + t * .7 - .12, 9 + t * .7 + .12, .62, .9), dark) for t in (-1, 1)] + [(box(u - .2, u + .2, 8.1, 9.9, .85, 1.15), dark) for u in (6.4, 9, 11.6)] + [(across(u, 9 + t * .7, .6, .2, .2, 8), IRON) for u in (6.4, 11.6) for t in (-1, 1)]
    saw += [(Pos(8.9, 9, 1.8) * Rot(0, 90, 0) * Cylinder(.68, 7, 8), '#74502f'), (Pos(8.9, 9, 1.8) * Rot(0, 90, 0) * Cylinder(.56, 7.08, 6), LOG_END)]
    boards = lumber(1.4, -9.6, 5, 2.2, 2) + lumber(1.4, -6.6, 4.4, 2.2, 1) + lumber(7.4, -9.6, 5, 2.2, 3)
    body += [(q, CHIPS) for q in round_heap(1.5, 1.4, 12.6, -2.6, 9)]
    return {'plant': body, 'wheel': turning(wheel, (wx, wy, wz)), 'carriage': saw, 'boards': boards, 'logs': log_pile(-10.3, -10, 7.4, .55, 4) + log_pile(-10.3, -4, 7.4, .5, 2)}

def biomass_plant():
    """The biomass heating plant on a 2x2 plot: chip bunker, conveyor, brick boiler house, steel flue, heat store and the district main."""
    brick, dark, accent, chip = '#e67b56', '#985741', '#43a047', CHIPS
    body = [*plot(14.8), (box(-6, -2, -14.8, -3.4, .2, .3), ASPHALT), (box(-13.6, 6, -3.4, 2, .2, .3), ASPHALT)]
    # Chip bunker: concrete push walls, open to the yard, steel roof above.
    x0, x1, y0, y1 = -14, -3.4, 2.6, 13.4
    body += [(box(x0, x1, y1 - .5, y1, .2, 4), CONCRETE), (box(x0, x0 + .5, y0, y1 - .5, .2, 4), CONCRETE), (box(x1 - .5, x1, y0, y1 - .5, .2, 4), CONCRETE), (box(-8.9, -8.5, y0 + 1, y1 - .5, .2, 3.4), CONCRETE)]
    body += [(box(x0 + .05, x1 - .05, y1 - .35, y1 - .1, 4, 8.26), CLAD)] + ribs(('y', 1), y1 - .1, x0 + .2, x1 - .2, 4, 8.2, 1.3) + [(wall(('x', -1), x0 + .1, v - .07, v + .07, 4, 7 + (v - y0) * .118, .1), PALE) for v in np.linspace(y0 + .3, y1 - .5, 9)] + [(wall(('x', -1), x0, v - .12, v + .12, .2, 4, .14), '#9e9e9e') for v in np.linspace(y0 + .4, y1 - .4, 5)] + [(wall(('y', 1), y1, u - .12, u + .12, .2, 4, .14), '#9e9e9e') for u in np.linspace(x0 + .4, x1 - .4, 5)] + [(ring([(y0, 4), (y1 - .2, 4), (y1 - .2, 8.25), (y0, 7.03)], u, u + .25), CLAD) for u in (x0 + .1, x1 - .35)] + [(box(u - .2, u + .2, y0 - .1, y0 + .3, .2, 7), IRON_LIGHT) for u in (x0 + .25, -8.7, x1 - .25)] + [(box(x0, x1, y0 - .15, y0 + .15, 5.9, 6.65), accent)]
    body += [(corrugated((y0 - 1, 6.9), (y1 + .4, 8.3), x0 - .4, x1 + .3, 1.1, .22), '#7b8f9a')]
    inside = lambda u0, u1, h: heap([(u0, y0 + 1.6), (u1, y0 + 1.2), (u1, y1 - .7), (u0, y1 - .7)], h, 0, 0, .35)
    stock = [(q, chip) for q in inside(-13.3, -9.1, 3.8) + inside(-8.3, -4.1, 2.8)] + [(q, chip) for q in round_heap(2.6, 2.7, -10.2, -5.4)]
    # Boiler house with the feed tower.
    body += block(-1, 8, 3.4, 13.2, 10, brick, WHITE) + [(wall(side, at, q - .3, q + .3, 1, 8.7, .2), dark) for side, at, a, b in ((('y', -1), 3.4, -1, 8), (('y', 1), 13.2, -1, 8), (('x', 1), 8, 3.4, 13.2)) for q in (a + .33, (a + b) / 2, b - .33)]
    body += gate(('y', -1), 3.4, -.1, 2.7, 4.6, accent) + glazing(('y', -1), 3.4, 4.3, 7.1, 1.8, 4.6, 2) + [q for u in (1.3, 5.7) for q in glazing(('y', -1), 3.4, u - 1.4, u + 1.4, 5.8, 8, 3) + glazing(('y', 1), 13.2, u - 1.4, u + 1.4, 3, 7.4, 3)] + [q for v in (5.8, 10.8) for q in glazing(('x', 1), 8, v - 1.5, v + 1.5, 3, 7.4, 3)]
    body += [(box(-.4, 3, 8.6, 12.4, 10.5, 14), CLAD), *flat_roof(-.7, 3.3, 8.3, 12.7, 14, 14.5)] + ribs(('y', -1), 8.6, -.3, 2.9, 10.6, 14, 1.06) + ribs(('y', 1), 12.4, -.3, 2.9, 10.6, 14, 1.06) + ribs(('x', 1), 3, 8.7, 12.3, 10.6, 14, 1.2) + roof_plant(5, 5.6, 10.6)
    # The elevator house stands through the bunker's roof in a flashing; the bridge runs level with both walls.
    body += gallery((-7.6, 10.5, 10), (-.4, 10.5, 12.3), 1.7, 1.7, legs=()) + [(box(-10.4, -7.6, 9.1, 11.9, 6.8, 11.8), CLAD), *flat_roof(-10.7, -7.3, 8.8, 12.2, 11.8, 12.3), (box(-10.55, -7.45, 8.95, 12.05, 7, 8.6), IRON_LIGHT)] + ribs(('y', -1), 9.1, -10.25, -7.75, 8.6, 11.8, 1.25) + ribs(('y', 1), 11.9, -10.25, -7.75, 8.6, 11.8, 1.25) + ribs(('x', -1), -10.4, 9.25, 11.75, 8.6, 11.8, 1.25)
    # Filter and the flue.
    body += [(box(9.4, 12.2, 9.6, 12.8, 3.4, 8.2), CLAD), (loft_box((10.4, 11.2, 10.8, 11.6, 1.6), (9.5, 12.1, 9.7, 12.7, 3.4)), CONCRETE), *flat_roof(9.2, 12.4, 9.4, 13, 8.2, 8.6), (bar((7.8, 11.2, 7.2), (9.6, 11.2, 7.2), 1.1), '#90a4ae')] + [(box(u - .14, u + .14, v - .14, v + .14, .2, 3.5), IRON) for u in (9.6, 12) for v in (9.8, 12.6)] + ribs(('x', 1), 12.2, 9.8, 12.6, 3.5, 8.2, 1) + ribs(('y', 1), 12.8, 9.5, 12.1, 3.5, 8.2, 1) + ribs(('y', -1), 9.6, 9.5, 12.1, 3.5, 8.2, 1)
    fx, fy = 13.3, 7.6
    body += [(bar((11.6, 9.8, 7.4), (fx, fy, 7.4), .8), '#90a4ae'), (rod(fx, fy, .2, .8, 1.1, 18), CONCRETE), (rod(fx, fy, .8, 22, .62, 18), PALE), (rod(fx, fy, 21.6, 22.3, .7, 18), STEEL), (rod(fx, fy, 22.1, 22.5, .5, 18), IRON)] + [(rod(fx, fy, z, z + 1.6, .65, 18), RED) for z in (15.6, 18.8)] + [(rod(fx, fy, z, z + .16, .74, 18), STEEL) for z in (4.5, 9, 18.1)] + disc_rail(fx, fy, 13.4, 1.4, 14) + climb(fx, fy, .9, 14.4, -90, .62)
    # Heat store and the district main leaving under the fence.
    tx, ty = 10.4, 2.2
    body += vessel([(2.5, .5), (2.5, 11), (.4, 12)], (WHITE, '#90a4ae'), tx, ty, 22) + [(rod(tx, ty, .2, .6, 2.8, 22), CONCRETE), (rod(tx, ty, 8.6, 9.8, 2.54, 22), accent), (rod(tx, ty, 11.9, 12.5, .3, 10), IRON)] + [(rod(tx, ty, z, z + .12, 2.54, 22), STEEL) for z in (2.4, 4.4, 6.4, 10.9)] + climb(tx, ty, .5, 11.9, -90, 2.5)
    for i, (z, c) in enumerate(((1.2, '#b4b4b4'), (1.2, '#90a4ae'))):
        u = 12.9 + i * .9; body += pipeline([(tx + 1.6, 1.35 + i * .9, z), (u, 1.35 + i * .9, z), (u, -10.6, z), (u, -10.6, .1)], .25, c) + [(tube((u, -9.2, z), (u, -8.7, z), .29, 10), (RED, '#1e7ee5')[i])]
    body += [(box(12.5, 14.2, v - .15, v + .15, .2, .97), CONCRETE) for v in (-1, -4.6, -8)]
    # Weighbridge, control room, ash skip.
    body += [(box(-5.7, -2.3, -12.6, -6, .3, .42), IRON_LIGHT), (box(-5.7, -2.3, -12.75, -12.6, .28, .5), '#ffb300'), (box(-5.7, -2.3, -6, -5.85, .28, .5), '#ffb300')]
    body += block(2.2, 10.6, -10.4, -4.8, 4.6, brick, WHITE) + glazing(('y', -1), -10.4, 4.6, 10, 1.4, 3, 5, False) + glazing(('x', -1), 2.2, -9.8, -7.4, 1.4, 3, 2, False) + [*door(('y', -1), -10.4, 2.7, 4, 2.7, light=False), (box(2.4, 4.4, -11.3, -10.3, 2.8, 3.05), accent), *vent(7, -7.6, 5.2)] + glazing(('x', 1), 10.6, -9.6, -5.6, 1.4, 3, 4, False) + glazing(('y', 1), -4.8, 3, 9.8, 1.4, 3, 6, False)
    body += [(loft_box((3.4, 6.4, -1.9, -.1, .5), (2.9, 6.9, -2.1, .1, 2)), accent), (box(2.8, 7, -2.2, .2, 2, 2.15), '#2e7d32')] + [(box(u - .15, u + .15, -1.8, -.2, .25, .55), IRON) for u in (3.8, 6)]
    return {'plant': body, 'stock': stock, 'logs': log_pile(-10.1, -11.2, 7, .5, 3)}

# --- The parts bin of all machines: bevelled panels, real rams, curved claws, glazed cabs, in the detail of the bought lorries ---
# Paint comes in three shades (base, dark, light) as in that library; frames are #676767, tyres #535353, hubs #929292.
FRAME, HUB, DARK = '#676767', '#929292', '#353535'
LEAF, SUN, SKY, FLAME = ('#43a047', '#388e3c', '#66bb6a'), ('#ffb300', '#ff8f00', '#ffca28'), ('#1e88e5', '#1565c0', '#42a5f5'), ('#e53935', '#c62828', '#ef5350')
def tube(a, b, r, n=6):
    """A round bar from a to b."""
    a, b = np.array(a, float), np.array(b, float); d = b - a
    return extrude(Plane(tuple(a), z_dir=tuple(d / np.linalg.norm(d))) * RegularPolygon(r, n), float(np.linalg.norm(d)))
def pipe(points, r=.025, n=5): return [tube(a, b, r, n) for a, b in zip(points, points[1:])]
def ram(a, b, r=.08, out=.45):
    """A hydraulic cylinder from a to b: barrel, gland, bright rod and an eye at both ends."""
    a, b = np.array(a, float), np.array(b, float); at = lambda k: tuple(a + (b - a) * k); k = 1 - out
    return [(tube(at(.02), at(k), r, 8), FRAME), (tube(at(k - .04), at(k + .02), r * 1.22, 8), DARK), (tube(at(k), at(.98), r * .5, 6), '#dbdbdb')] + [(across(*p, r * 1.15, r * 2.3, 8), HUB) for p in (a, b)]
def plate(points, y0, y1, e=.04):
    """A side profile (x, z) with its long edges bevelled."""
    s = prism(points, y0, y1); return chamfer(s.faces().filter_by(Axis.Y).edges(), e) if e else s
def limb(path, half, w, y=0, e=.03):
    """A welded box beam along the (x, z) path; half its height at every point, w wide."""
    p = [np.array(q, float) for q in path]; t = [(b - a) / np.linalg.norm(b - a) for a, b in zip(p, p[1:])]; t = [t[0], *[(a + b) / np.linalg.norm(a + b) for a, b in zip(t, t[1:])], t[-1]]
    n = [np.array([-u[1], u[0]]) for u in t]
    return plate([tuple(q - k * h) for q, k, h in zip(p, n, half)] + [tuple(q + k * h) for q, k, h in reversed(list(zip(p, n, half)))], y - w / 2, y + w / 2, e)
def arm(path, half, w, paint, y=0):
    """A limb with a proud lighter web on both sides, pins at its ends."""
    p = [np.array(q, float) for q in path]; inner = [p[0] + (p[1] - p[0]) * .22, *p[1:-1], p[-1] + (p[-2] - p[-1]) * .18]
    parts = [(limb(path, half, w, y), paint[0]), (limb(inner, [h * .5 for h in ((half[0] + half[1]) / 2, *half[1:-1], (half[-1] + half[-2]) / 2)], w + .03, y, .01), paint[2])]
    return parts + [(across(q[0], y, q[1], h * .72, w + .1, 10), FRAME) for q, h in ((p[0], half[0]), (p[-1], half[-1]))] + [(across(q[0], y, q[1], h * .36, w + .15, 6), HUB) for q, h in ((p[0], half[0]), (p[-1], half[-1]))]
def grille(x0, x1, y, s, z0, z1, n=5, frame=FRAME):
    """A louvred opening in a side wall at y that faces s."""
    f = lambda a, b, c, d, t: box(a, b, *sorted((y - s * .04, y + s * t)), c, d)
    return [(f(x0, x1, z0, z1, .012), DARK)] + [(f(x0 + .03, x1 - .03, z, z + (z1 - z0) / n * .45, .035), frame) for z in np.linspace(z0, z1, n, endpoint=False) + (z1 - z0) / n * .28]
def stripes(x, y0, y1, z0, z1, s, n=6):
    """Hazard stripes on a face across the model at x that faces s."""
    w = (y1 - y0) / n; return [(box(*sorted((x - s * .03, x + s * .012)), y0 + i * w, y0 + (i + 1) * w, z0, z1), '#ffc107' if i % 2 else DARK) for i in range(n)]
def lamp(x, y, z, s=1, w=.16, h=.12): return [(box(*sorted((x - s * .1, x + s * .02)), y - w / 2 - .02, y + w / 2 + .02, z - h / 2 - .02, z + h / 2 + .02, .015), DARK), (box(*sorted((x, x + s * .035)), y - w / 2, y + w / 2, z - h / 2, z + h / 2), '#fff9c4')]
def beacon(x, y, z): return [(rod(x, y, z - .02, z + .05, .09, 8), DARK), (lathe([(.075, z + .05), (.05, z + .2)], 8, x, y)[0], '#ffb300')]
def cabin(x0, x1, y0, y1, z0, h, paint, lean=.12, sill=.5):
    """An operator's cab: sill, glass between real posts, visored roof, lamps, wiper, mirror and door handle."""
    a, b = z0 + sill, z0 + h; xa, xb = x0 + .05, x1 - lean
    parts = [(box(x0, x1, y0, y1, z0, a, .045), paint[0]), (loft_box((x0 + .05, x1 - .05, y0 + .05, y1 - .05, a - .05), (xa + .05, xb - .05, y0 + .08, y1 - .08, b)), GLASS)]
    low, top = [(x0 + .05, x1 - .05), (xa + .05, xb - .05)]; c = lambda t: (low[0] + (top[0] - low[0]) * t, low[1] + (top[1] - low[1]) * t)
    parts += [(bar((x, q, a - .06), (u, q + (.03 if q < (y0 + y1) / 2 else -.03), b), .09), paint[0]) for q in (y0 + .05, y1 - .05) for x, u in zip(low, top)]
    m = (low[0] + low[1]) / 2 - .12; parts += [(bar((m, q, a - .06), (m, q + (.03 if q < (y0 + y1) / 2 else -.03), b), .07), DARK) for q in (y0 + .05, y1 - .05)]
    parts += [(box(x0 + .02, x1 - .02, y0 + .02, y1 - .02, a - .03, a + .03), DARK), (box(xa - .06, xb + .14, y0 - .03, y1 + .03, b - .05, b + .1, .05), paint[2]), (box(xa + .1, xb - .15, y0 + .15, y1 - .15, b + .08, b + .14, .025), paint[0])]
    for q in (y0 + .14, y1 - .14): parts += lamp(xb + .13, q, b + .03) + lamp(xa - .05, q, b + .03, -1)
    parts += [(tube((x1 - .02, (y0 + y1) / 2 - .2, a + .06), (x1 - .01 - (lean - .05) * .6, (y0 + y1) / 2 + .1, a + (b - a) * .6), .018, 5), DARK)]
    for s, q in ((-1, y0), (1, y1)): parts += [(box(m + .1, m + .26, *sorted((q - s * .03, q + s * .03)), a - .16, a - .1), DARK)] + [(p, DARK) for p in pipe([(x1 - .1, q, a + .1), (x1 + .06, q + s * .2, a + .35), (x1 + .06, q + s * .2, a + .75)], .018)] + [(box(x1 + .02, x1 + .09, *sorted((q + s * .11, q + s * .29)), a + .32, a + .68, .02), DARK)]
    return parts
def ladder(x, y, s, z0, z1, w=.4, n=3, colour=FRAME):
    """Side steps on the face y that faces s."""
    return [(box(x + k * w / 2 - .025, x + k * w / 2 + .025, *sorted((y, y + s * .05)), z0, z1), colour) for k in (-1, 1)] + [(box(x - w / 2 - .02, x + w / 2 + .02, *sorted((y, y + s * .17)), z, z + .04), HUB) for z in np.linspace(z0, z1 - .15, n)]
def motor(x, y, z, r=.3, length=.8, axis='x', colour=SKY[0]):
    """An electric motor on its feet: ribbed housing, fan cowl, shaft and terminal box."""
    turn = Rot(0, 90, 0) if axis == 'x' else Rot(90, 0, 0); q = lambda s: Pos(x, y, z) * turn * s
    ribs = [(q(Pos(0, 0, k) * Cylinder(r, length * .06, 12)), colour) for k in np.linspace(-length * .3, length * .3, 5)]
    feet = [box(x - length * .3, x + length * .3, y + s * r * .75 - .06, y + s * r * .75 + .06, z - r - .06, z - r * .3) if axis == 'x' else box(x + s * r * .75 - .06, x + s * r * .75 + .06, y - length * .3, y + length * .3, z - r - .06, z - r * .3) for s in (-1, 1)]
    return ribs + [(q(Cylinder(r * .9, length * .8, 12)), colour), (q(Pos(0, 0, -length * .43) * Cylinder(r * .97, length * .14, 12)), DARK), (q(Pos(0, 0, length * .5) * Cylinder(r * .2, length * .3, 8)), HUB), (box(x - .13, x + .13, y - .13, y + .13, z + r * .8, z + r * 1.25, .02), FRAME)] + [(f, FRAME) for f in feet]
def fuel_tank(x0, x1, y0, y1, z0, z1, colour=HUB):
    """A rounded tank along X with its straps and filler."""
    body = chamfer(box(x0, x1, y0, y1, z0, z1).edges().filter_by(Axis.X), (z1 - z0) * .24); d = (x1 - x0) * .24; s = 1 if y0 + y1 > 0 else -1
    strap = lambda x: chamfer(box(x - .035, x + .035, y0 - .025, y1 + .025, z0 - .025, z1 + .025).edges().filter_by(Axis.X), (z1 - z0) * .25)
    return [(chamfer(body.faces().filter_by(Axis.X).edges(), .035), colour)] + [(strap((x0 + x1) / 2 + k * d), IRON) for k in (-1, 1)] + [(across((x0 + x1) / 2, s * max(abs(y0), abs(y1)), (z0 + z1) / 2 + .1, .07, .12, 8), IRON)]
def big_wheel(s, R, w, rim, lugs=14):
    """An off-road wheel with chevron lugs and a dished rim facing s."""
    parts = [(tyre(R * .95, w * .94, R * .56, R * .1), RUBBER), (across(0, 0, 0, R * .575, w * .6, 14), rim), (across(0, s * w * .3, 0, R * .36, .06, 12), FRAME), (across(0, s * w * .36, 0, R * .2, .12, 8), HUB)]
    for i in range(lugs):
        for k in (-1, 1):
            t = 2 * math.pi * (i + (k > 0) * .5) / lugs; u = t + .16; q = lambda a, y: (R * .955 * math.cos(a), y, R * .955 * math.sin(a))
            parts.append((bar(q(t, k * w * .02), q(u, k * w * .44), R * .1, R * .09), RUBBER))
    return parts
def timber(length, r=.24, axis='x', k=0):
    """One log about its centre: bark, a paler bark patch, fresh ends with their heart."""
    turn = Rot(0, 90, 0) if axis == 'x' else Rot(90, 0, 0)
    return [(turn * Cylinder(r, length, 10), ('#74502f', '#8c6a48', '#66462b')[k % 3]), (turn * Cylinder(r * .86, length + .04, 10), LOG_END), (turn * Cylinder(r * .3, length + .06, 6), '#a9784f')]
def bare_log(length, r=.24):
    """A debarked log along X about its centre."""
    return [(Rot(0, 90, 0) * Cylinder(r, length, 10), '#fba67d'), (Rot(0, 90, 0) * Cylinder(r * .86, length + .04, 10), CUT)]
def crumbs(start, step, n, size, colour=CHIPS):
    """n lumps on a belt or in the air, step apart: moved on by one step they look the same again, so the flow loops."""
    return [(Pos(*(np.array(start) + np.array(step) * i)) * Rot(20, 30, 40) * Box(size, size, size * .8), colour) for i in range(n)]
def claw(s, k, paint):
    """One half of a log grapple about its pivot: two curved tines, their ties; s is the side. The tines of one half pass between
    those of the other, as on real log grapples, so the claws can close round a single log."""
    side = lambda x: ring([(s * v * k, w * k) for v, w in animate_models.TINE][::s], x - .05 * k, x + .05 * k); at = .26 if s > 0 else .13
    tie = lambda v, w, t: (tube((-(at + .04) * k, s * v * k, w * k), ((at + .04) * k, s * v * k, w * k), t * k, 8), paint[1])
    return [(side(x * k), paint[0]) for x in (-at, at)] + [tie(.36, -.24, .05), tie(.45, -.5, .055), (tube((-.33 * k, 0, 0), (.33 * k, 0, 0), .075 * k, 8), HUB)]
ORANGE = ('#ff5722', '#e64a19', '#ff7043')
def held_log(at, k, length, r=.225, n=1):
    """The logs in the claws, a node each: they have no size at rest and show while a clip carries them, one or the whole bundle."""
    return {'log' + ('' if i == 0 else f'_{i + 1}'): (timber(length, r, 'x', i), (at[0], at[1], at[2] - 1.2 * k)) for i in range(n)}
def log_grapple(at, k=1.0, paint=ORANGE):
    """The rotator with its two claws; the claws turn about X at their own pivots."""
    x, y, z = at; q = lambda v: v * k
    head = [(rod(0, 0, q(-.34), .02, q(.085), 8), FRAME), (box(q(-.13), q(.13), q(-.1), q(.1), q(-.2), q(-.05), q(.02)), HUB), (rod(0, 0, q(-.55), q(-.3), q(.2), 12), FRAME), (rod(0, 0, q(-.6), q(-.54), q(.24), 12), DARK), (chamfer(box(q(-.34), q(.34), q(-.36), q(.36), q(-.82), q(-.6)).edges().filter_by(Axis.X), q(.07)), paint[0]), (box(q(-.2), q(.2), q(-.37), q(.37), q(-.76), q(-.66)), paint[2])]
    head += [(tube((0, q(-.34), q(-.9)), (0, q(.34), q(-.9)), q(.06), 8), HUB)] + [(p, DARK) for s in (-1, 1) for p in pipe([(q(s * .1), q(.08), q(-.1)), (q(s * .3), q(.2), q(-.35)), (q(s * .2), q(.2), q(-.6))], q(.025))]
    return {'grapple': (head, at)} | {'claw_' + ('l' if s > 0 else 'r'): (claw(s, k, paint), (x, y + s * q(.28), z - q(.74))) for s in (-1, 1)}
PALETTE = [c for c in dict.fromkeys(re.findall(r'#[0-9a-f]{6}(?=\b)', Path(__file__).read_text(encoding='utf-8')))]
# --- Haulage, metres: X forward, Y left, the ground at Z = 0 ------------------------------------------------------------
# Node names follow TruckParts and TexturedTruckModel: body, wheel_front_*, wheel_rear_*, trailer, trailer_wheel_*, cargo_* bottom-up.
TYRE = .56
def road_wheel(s, dual=False):
    """A wheel about its own centre, its face towards side s: single tyres dished out, twin tyres dished in."""
    w = .62 if dual else .36
    parts = [(tyre(TYRE, w, .32, .055, 16), RUBBER), (across(0, 0, 0, .33, w * .5, 14), FRAME)] + ([(across(0, s * .2, 0, .15, .2, 10), HUB)] if dual else [(lathe([(.25, 0), (.17, .1)], 10)[0].rotate(Axis.X, -90 * s).moved(Pos(0, s * w * .22, 0)), HUB)])
    at = s * (.31 if dual else w * .22 + .1)
    face = s * (.275 if dual else w * .25 + .012)
    return parts + [(across(0, at, 0, .08, .06, 8), FRAME), (across(0, s * (w / 2 - .02), 0, .335, .03, 16) - across(0, 0, 0, .3, 2, 16), HUB)] + [(across(.21 * math.cos(q), face, .21 * math.sin(q), .03, .09 if dual else .03, 4), DARK) for q in np.arange(6) * math.pi / 3]
def axle(name, x, dual=False, y=1.04):
    return {f'{name}_{"l" if s > 0 else "r"}': (road_wheel(s, dual), (x, s * (y - .1 if dual else y), TYRE)) for s in (-1, 1)}
def fender(x, z=TYRE, r=.68):
    """Plastic mudguards over a pair of wheels."""
    return [((across(x, s * .95, z, r, .62, 14) - across(x, s * .95, z, r - .05, .8, 14)) & box(x - r, x + r, -2, 2, z + .18, 3), FRAME) for s in (-1, 1)] + [(box(x - .03, x + .03, *sorted((s * .5, s * .68)), z + r - .12, z + r - .04), IRON) for s in (-1, 1)]
def truck_cab(front, colour, light, sleeper=False):
    """A cab-over cab, two metres deep, with its bumper, lamps, mirrors and steps."""
    W, f = 1.25, front; back = f - (2.3 if sleeper else 1.9)
    shell = prism([(back, .98), (f - .06, .98), (f, 1.3), (f - .03, 1.95), (f - .3, 3.18), (back, 3.24)], -W, W)
    shell = chamfer([e for e in shell.edges() if e.center().X > f - .35 and abs(abs(e.center().Y) - W) < 1e-6 and e.center().Z > 1], .12) - across(f - 1.32, 0, TYRE, .72, 4, 12)
    at = lambda z: f - .03 - .27 * (z - 1.95) / 1.23
    pane = lambda w, z0, z1, d: slab([(at(z0) + d, -w, z0), (at(z0) + d, w, z0), (at(z1) + d, w * .96, z1), (at(z1) + d, -w * .96, z1)], .06)
    parts = [(shell, colour), (loft_box((back, f - .3, -W + .02, W - .02, 3.17), (back + .1, f - .75, -W + .2, W - .2, 3.5)), light), (pane(1.12, 1.98, 3.02, .0), BLACK), (pane(1.03, 2.07, 2.94, .03), GLASS)]
    parts += [(bar((at(2.1) + .06, y, 2.1), (at(2.35) + .06, y + .5, 2.35), .035), BLACK) for y in (-.75, .1)] + [(box(f - .42, f - .08, -1.08, 1.08, 3.09, 3.19, .025), BLACK)] + [(box(f - .4, f - .3, y - .07, y + .07, 3.2, 3.26, .015), '#ffca28') for y in (-.8, 0, .8)]
    parts += [(box(f - .1, f + .02, -.95, .95, z, z + .13), BLACK) for z in (1.34, 1.55)] + [(box(f - .1, f + .015, -.28, .28, 1.76, 1.86), STEEL)]
    parts += [(chamfer(box(f - .5, f + .1, -W - .02, W + .02, .42, .98).edges().filter_by(Axis.Z).group_by(Axis.X)[-1], .14), light), (box(f - .1, f + .13, -.5, .5, .5, .78, .02), BLACK), (box(f + .12, f + .145, -.26, .26, .62, .74), WHITE)] + [(box(f + .11, f + .145, -.48, .48, z, z + .03), FRAME) for z in (.53, .58)]
    for s in (-1, 1):
        q = lambda y0, y1: sorted((s * y0, s * y1))
        parts += [(box(f - .1, f + .12, *q(.62, 1.06), .62, .88), BLACK), (box(f - .1, f + .14, *q(.8, 1.03), .66, .84), '#fff9c4'), (box(f - .1, f + .14, *q(.65, .76), .66, .84), '#ffb300')]
        flank = lambda pts, d: prism(pts, *sorted((s * (W - .05), s * (W + d))))
        parts += [(chamfer((d := prism([(f - 1.54, 1.36), (f - .7, 1.36), (f - .2, 1.62), (f - .16, 1.95), (f - .38, 3.0), (f - 1.54, 3.04)], *sorted((s * (W - .05), s * (W + .022))))).faces().sort_by(Axis.Y)[-1 if s > 0 else 0].edges(), .02), colour)]
        parts += [(flank([(f - 1.5, 2.02), (f - .24, 2.02), (f - .43, 2.95), (f - 1.5, 2.95)], .034), BLACK), (flank([(f - 1.43, 2.09), (f - .34, 2.09), (f - .5, 2.88), (f - 1.43, 2.88)], .048), GLASS)]
        parts += [(flank([(x - .012, 1.32), (x + .012, 1.32), (x + .012, 3.0), (x - .012, 3.0)], .012), BLACK) for x in (f - 1.58,)] + [(flank([(f - 1.48, 1.8), (f - 1.26, 1.8), (f - 1.26, 1.86), (f - 1.48, 1.86)], .06), BLACK)]
        parts += [(box(f - .32, f - .14, *q(W + .1, W + .31), 2.32, 2.84, .03), BLACK), (box(f - .3, f - .15, *q(W + .11, W + .3), 2.06, 2.27, .025), BLACK), (box(f - .33, f - .31, *q(W + .13, W + .28), 2.37, 2.79), HUB), (bar((f - .3, s * (W - .05), 2.72), (f - .22, s * (W + .2), 2.72), .05), BLACK), (bar((f - .3, s * (W - .05), 2.3), (f - .22, s * (W + .2), 2.3), .05), BLACK)]
        parts += [(box(f - .56, f - .16, *q(W - .3, W + .03), .5, .58, .012), HUB), (box(f - 1.5, f - 1.92 if not sleeper else f - 2.2, *q(W - .2, W + .015), 1.0, 1.24) if False else box(f - .02, f + .115, *q(.3, .56), .84, .93), DARK), (tube((f - 1.57, s * (W + .05), 1.5), (f - 1.57, s * (W + .05), 2.3), .02, 5), HUB), (box(f - .12, f + .135, *q(.72, .98), .47, .57, .015), '#fff9c4'), (box(f - .9, f - .78, *q(W + .01, W + .035), 1.26, 1.33), '#ffb300'), (box(back + .02, back + .3, *q(W - .14, W + .012), 1.05, 3.1), light)]
    parts += [(box(back - .035, back + .02, -.85, .85, 2.3, 2.95), BLACK), (box(back - .05, back + .02, -.78, .78, 2.37, 2.88), GLASS)] + [(box(back - .03, back + .02, y - .03, y + .03, 1.1, 2.2), light) for y in (-1.0, -.5, 0, .5, 1.0)] + [(box(back - .1, back + .05, y - .07, y + .07, .9, 1.08), IRON) for y in (-.5, .5)] + [(tube((back - .03, y, 1.0), (back - .03, y, 1.75), .035, 6), c) for y, c in ((-.2, RED), (-.08, '#ffb300'), (.04, '#1e7ee5'))]
    return parts + [(box(back + .3, back + 1, -.4, .4, 3.47, 3.57, .03), colour)] + beacon(back + .45, .78, 3.48) + beacon(back + .45, -.78, 3.48) + ([(plate([(back + .06, 3.3), (back + 1.55, 3.3), (back + 1.1, 3.62), (back + .45, 3.92), (back + .06, 3.95)], -.98, .98, .09), light)] if False else [])
def truck_frame(rear, front, tanks=None):
    """Two rails with crossmembers, fuel tank and battery box, tail bar with its lamps."""
    parts = [(box(rear, front, s * .43 - .07, s * .43 + .07, .74, 1.0), FRAME) for s in (-1, 1)] + [(box(x - .06, x + .06, -.4, .4, .78, .94), FRAME) for x in np.arange(rear + .4, front - .3, 1.2)]
    parts += [(box(rear - .06, rear + .1, -1.2, 1.2, .56, .74, .02), FRAME)] + [(box(rear - .1, rear, s * 1.02 - .16, s * 1.02 + .16, .58, .72), RED) for s in (-1, 1)] + [(box(rear - .1, rear, s * .74 - .08, s * .74 + .08, .58, .72), '#ffb300') for s in (-1, 1)]
    parts += [(tube((rear + .8, 0, TYRE + .1), (front - .9, 0, .82), .06, 8), IRON), (rod(front - .8, 0, .5, .95, .24, 8), FRAME), (box(rear - .1, rear - .05, -.27, .27, .59, .71), WHITE)] + [(box(x - .03, x + .03, s * .505 - .02, s * .505 + .02, .82, .94), HUB) for s in (-1, 1) for x in np.arange(rear + .5, front - .6, .6)]
    if tanks:
        parts += fuel_tank(tanks - .6, tanks + .6, .54, 1.17, .4, .98) + [(box(tanks - .55, tanks + .1, -1.14, -.46, .42, .92, .04), FRAME), (box(tanks - .5, tanks + .05, -1.155, -1.13, .48, .86, .01), HUB)] + [(across(tanks + .4, -.98, .72 - .24 * k, .115, .34, 10), STEEL) for k in (0, 1)] + [(box(tanks + .3, tanks + .5, -.86, -.5, .5, .84), IRON)]
    return parts
def bunk(x, z, w=1.2, h=1.9, colour='#ff5722'):
    """A crossbeam with its two tapered stakes."""
    parts = [(box(x - .09, x + .09, -w, w, z, z + .14, .015), colour), (box(x - .05, x + .05, -w * .8, w * .8, z + .12, z + .145), HUB)]
    for s in (-1, 1): parts += [(loft_box((x - .08, x + .08, *sorted((s * (w - .06), s * (w + .05))), z + .04), (x - .05, x + .05, *sorted((s * (w), s * (w + .08))), z + h)), colour), (box(x - .1, x + .1, *sorted((s * (w - .075), s * (w + .065))), z - .02, z + .3, .015), IRON), (box(x - .06, x + .06, *sorted((s * (w - .01), s * (w + .09))), z + h - .02, z + h + .05), HUB)]
    return parts
def log_nodes(x, z, length, w=1.14, r=.225, rows=4, first=0):
    """The load of one bay, a node a log, bottom-up; the ends show fresh wood."""
    nodes, k = {}, first; n = int(w / r + 1e-6)
    for row in range(rows):
        m = n - row % 2
        for i in range(m):
            q, shift = r * (.9 + .1 * ((i * 7 + row * 3) % 4) / 3), .12 * ((i * 5 + row) % 3 - 1)
            nodes[f'cargo_{k:02d}'] = ([(Rot(0, 90, 0) * Cylinder(q, length, 10), ('#74502f', '#8c6a48', '#66462b')[(i + 2 * row) % 3]), (Rot(0, 90, 0) * Cylinder(q * .86, length + .05, 8), LOG_END)], (x + shift, (i - (m - 1) / 2) * 2 * r, z + r + row * r * 1.74)); k += 1
    return nodes
def trailer_bed(rear, front, xs, floor=1.36, wide=1.25):
    """Rails, axles' guards, side guards, landing legs and lamps of a semi-trailer; the kingpin is 1.2 m behind its nose."""
    parts = [(box(rear + .1, front - .1, s * .5 - .08, s * .5 + .08, floor - .34, floor - .04), FRAME) for s in (-1, 1)] + [q for x in xs for q in fender(x, r=.62)] + [(rod(front - 1.2, 0, floor - .5, floor - .3, .06, 8), STEEL), (box(front - 2, front - .5, -.75, .75, floor - .3, floor - .24), IRON)]
    legs = front - 3.1
    parts += [(box(legs - .08, legs + .08, s * .72 - .08, s * .72 + .08, .3, floor - .1), HUB) for s in (-1, 1)] + [(box(legs - .16, legs + .16, s * .72 - .16, s * .72 + .16, .24, .3), IRON) for s in (-1, 1)]
    parts += [(box(max(xs) + .9, legs - .4, s * wide - .05, s * wide - .01, z, z + .1), STEEL) for s in (-1, 1) for z in (.52, .84)] + [(box(x - .04, x + .04, s * wide - .1, s * wide - .04, .5, floor - .1), IRON) for s in (-1, 1) for x in (max(xs) + 1.1, legs - .6)]
    parts += [(box(rear + .02, rear + .1, s * .5 - .06, s * .5 + .06, .7, floor - .2), FRAME) for s in (-1, 1)] + [(box(rear + .02, rear + .3, s * .5 - .06, s * .5 + .06, floor - .34, floor - .06), FRAME) for s in (-1, 1)]  # the lamp bar's hangers
    parts += [(box(x - .035, x + .035, .06 - wide, wide - .06, floor - .22, floor - .12), IRON) for x in (max(xs) + 1.1, legs - .6)] + [(box(legs - .07, legs + .07, -.74, .74, floor - .3, floor - .16), FRAME)]
    parts += [(box(x - .035, x + .035, *sorted((s * .3, s * (wide - .005))), floor - .29, floor - .23), IRON) for s in (-1, 1) for x in np.linspace(max(xs) + 1.3, front - .8, 4)]
    m = (max(xs) + legs) / 2; parts += [(Pos(m + d, 0, floor - .62) * Rot(90, 0, 0) * Cylinder(.17, 1.3, 12), HUB) for d in (-.25, .25)] + [(box(m - .5, m + .5, y - .03, y + .03, floor - .5, floor - .3), IRON) for y in (-.4, .4)] + [(box(min(xs) - .72, min(xs) - .69, s * .95 - .3, s * .95 + .3, .28, floor - .45), DARK) for s in (-1, 1)] + [(box(x - .06, x + .06, s * wide - .035, s * wide + .012, floor - .3, floor - .22), '#ffb300') for s in (-1, 1) for x in np.linspace(max(xs) + 1.3, front - .8, 4)]
    parts += [(box(rear - .06, rear - .03, -.3, .3, .58, .7), WHITE), (box(min(xs) - .74, min(xs) - .67, -1.22, 1.22, floor - .5, floor - .42), IRON)]
    return parts + [(box(rear - .04, rear + .1, -1.22, 1.22, .55, .74, .02), FRAME)] + [(box(rear - .08, rear, s * 1.02 - .17, s * 1.02 + .17, .57, .72), RED) for s in (-1, 1)] + [(box(rear - .08, rear, s * .72 - .08, s * .72 + .08, .57, .72), '#ffb300') for s in (-1, 1)]
SEMI, SEMI_AXLES = (-6.3, 6.3), (-5.2, -3.9, -2.6)
def semi(parts, cargo=None):
    """A semi-trailer: everything fixed in 'trailer' about the kingpin, six wheels, the load."""
    pin = SEMI[1] - 1.2; nodes = {'trailer': turning(trailer_bed(*SEMI, SEMI_AXLES) + parts, (pin, 0, 1.0))}
    for i, x in enumerate(SEMI_AXLES): nodes |= axle(f'trailer_wheel_{i}', x)
    return nodes | (cargo or {})

def truck_light():
    """The light dropside truck: 4x2, five tonnes, boards, seedlings and fencing."""
    body = truck_cab(3.3, '#7cb342', '#9ccc65') + truck_frame(-3.3, 3.0, .15) + fender(-1.9)
    x0, x1, z = -3.35, 1.2, 1.12
    body += [(box(x0, x1, -1.22, 1.22, z, z + .12), LARCH)] + [(box(x - .06, x + .06, -1.1, 1.1, 1.0, z), IRON) for x in (-3.1, -2, -.9, .2, 1)]
    body += [(box(x0, x1, s * 1.22 - .035, s * 1.22 + .035, z, z + .52), '#7cb342') for s in (-1, 1)] + [(box(x0 - .035, x0 + .035, -1.18, 1.18, z, z + .52), '#7cb342'), (box(x1 - .05, x1 + .05, -1.22, 1.22, z, z + 1.3), '#7cb342')]
    body += [(box(x - .05, x + .05, s * 1.26 - .04, s * 1.26 + .04, z - .04, z + .56), IRON) for s in (-1, 1) for x in (x0 + .08, -1.05, x1 - .08)] + [(box(x0 + .1, x1 - .1, s * 1.265 - .01, s * 1.265 + .01, z + .22, z + .3), '#9ccc65') for s in (-1, 1)]
    nodes = {'body': body} | axle('wheel_front', 1.98) | axle('wheel_rear', -1.9, True)
    for k in range(6):  # boards on two pallets, seedlings in crates on the other four: small plants, for they travel in crowds
        load = [(box(-.6, .6, v - .05, v + .05, 0, .13), LARCH) for v in (-.42, 0, .42)]
        if k in (2, 3): load += [(box(-.68 + .02 * ((i + j) % 2), .68, -.52 + j * .26, -.28 + j * .26, .13 + i * .14, .255 + i * .14), ('#fec19b', '#ffcc80', '#fba67d')[(i + k + 2 * j) % 3]) for i in range(4) for j in range(4)] + [(box(u - .03, u + .03, -.535, .535, .12, .7), DARK) for u in (-.4, .4)]
        else: load += [(box(-.62, .62, -.5, .5, .13, .42), '#66462b'), (box(-.66, .66, -.54, .54, .2, .27), LARCH), (box(-.66, .66, -.54, .54, .33, .4), LARCH)] + [q for i in range(4) for v in (-.24, .24) for q in ((lathe([(.13, .41), (.02, .78 + .06 * ((i + k) % 3))], 6, -.45 + i * .3, v)[0], ('#388e3c', '#66bb6a', '', '', '#2e7d32', '#8bc34a')[k]),)]
        nodes[f'cargo_{k}'] = (load, (-2.6 + (k // 2) * 1.45, -.58 + 1.16 * (k % 2), z + .13))
    return nodes

def crane_parts(x, z, fold=0):
    """The loading crane folded back over its own load, the grapple parked behind it: column, boom, stick, grapple; every joint turns about Y but the column."""
    red = '#e53935'; b0, s0, g0 = (x, 0, z + 1.8), (x - 3.2, 0, z + 2.3), (x - 6.85, 0, z + 1.95)
    column = [(rod(0, 0, -.1, .25, .34, 10), IRON), (box(-.2, .2, -.2, .2, .2, 1.8), red), (box(-.45, .1, .35, .85, .9, 1.0), IRON), (box(-.62, -.5, .35, .85, 1, 1.5), IRON), (bar((-.1, .2, .9), (-.2, .6, .95), .08), IRON), (bar((.18, 0, .5), (-.75, 0, 1.95), .12), STEEL)]
    d, e = (np.array(q) - np.array(o) for q, o in ((s0, b0), (g0, s0))); f = lambda v: (v[0], v[2]); red3 = FLAME
    boom = arm([(0, 0), (d[0] * .5, d[2] * .5 + .1), f(d)], [.15, .19, .13], .24, red3) + ram((-.25, 0, -.55), (d[0] * .42, 0, d[2] * .42 - .12), .07) + [(p, DARK) for q in (-.05, .05) for p in pipe([(-.1, q, .22), (d[0] * .5, q, d[2] * .5 + .34), (d[0] * .92, q, d[2] * .92 + .2)], .022)]
    stick = arm([(0, 0), (e[0] * .35, e[2] * .35 + .05), (e[0] * .72, e[2] * .72)], [.13, .15, .1], .19, red3) + [(bar(tuple(e * .6), tuple(e), .11), '#dbdbdb'), (across(*e, .1, .24, 8), HUB)] + ram((e[0] * .12, 0, e[2] * .12 + .24), (e[0] * .7, 0, e[2] * .7 + .19), .045)
    return {'crane': (column, (x, 0, z)), 'boom': (boom, b0), 'stick': (stick, s0)} | log_grapple(g0, .74, (RED, '#c62828', '#ef5350')) | held_log(g0, .74, 5.2, n=2)
def truck_crane():
    """The forest log truck: 6x6 rigid with its own loading crane, 15 cubic metres; a drawbar coupling at the tail."""
    body = truck_cab(4.7, '#388e3c', '#66bb6a') + truck_frame(-4.5, 4.4, 1.5) + fender(-2.0) + fender(-3.35)
    body += [(box(1.9, 2.5, -.6, .6, .95, 1.12), IRON), (box(1.55, 1.68, -1.2, 1.2, 1.0, 3.0), IRON), (box(1.5, 1.73, -1.22, 1.22, 2.92, 3.04), IRON)] + [(box(1.57, 1.66, -1.1, 1.1, z, z + .08), '#66bb6a') for z in np.arange(1.3, 2.9, .32)] + [(box(2.12, 2.28, *sorted((s * .5, s * 1.24)), .98, 1.1), '#ffb300') for s in (-1, 1)]
    for x in (.9, -.7, -2.3, -3.9): body += bunk(x, 1.0, colour='#ffb300')
    body += [(box(-4.75, -4.45, -.18, .18, .62, .86), IRON_LIGHT), (across(-4.75, 0, .74, .12, .1, 8), STEEL)]
    return {'body': body} | axle('wheel_front', 3.38) | axle('wheel_rear_1', -2.0, True) | axle('wheel_rear_2', -3.35, True) | {'outrigger_' + ('l' if s > 0 else 'r'): ([(box(-.09, .09, -.09, .09, -.3, .3), '#ffb300'), (rod(0, 0, -.5, -.25, .06, 8), STEEL), (rod(0, 0, -.56, -.48, .17, 8), IRON)], (2.2, s * 1.33, 1.05)) for s in (-1, 1)} | crane_parts(2.2, 1.12) | log_nodes(-1.5, 1.14, 5.2)
def truck_crane_rear():
    """The modern self-loading log truck, 8x4, 18 cubic metres: the crane stands at the tail with its own cabin.
    Moving nodes: 'crane' turns, 'cabin' rides up the column, 'boom', 'stick' and 'grapple' turn about Y, 'outrigger_*' slide down."""
    dark, trim, orange = '#35435e', '#465475', '#ff5722'
    body = truck_cab(5.0, dark, trim) + truck_frame(-5.3, 4.7, 1.75) + [q for x in (-1.0, -2.4, -3.8) for q in fender(x)]
    body += [(q, orange) for s in (-1, 1) for q in ((across(3.68, s * 1.24, TYRE, .84, .1, 14) - across(3.68, s * 1.24, TYRE, .72, .3, 14)) & box(2, 5, -2, 2, .56, 3),)]
    body += [(box(-.2, 2.75, s * 1.16 - .05, s * 1.16 + .05, .4, .95), dark) for s in (-1, 1)] + [(box(x - .05, x + .05, s * 1.22 - .02, s * 1.22 + .02, .66, .74), '#ffb300') for s in (-1, 1) for x in (.4, 1.6)]
    # Aluminium headboard with a mesh top, then the bunks.
    body += [(box(2.62, 2.7, -1.22, 1.22, .98, 3.45), '#cfd8dc'), (box(2.56, 2.74, -1.27, 1.27, 3.4, 3.5), STEEL)] + [(box(2.58, 2.72, y - .05, y + .05, .98, 3.45), STEEL) for y in (-1.2, -.4, .4, 1.2)] + [(box(2.59, 2.64, -1.2, 1.2, z, z + .03), STEEL) for z in np.arange(1.3, 3.1, .3)] + [(box(2.59, 2.64, -1.1, 1.1, 3.12, 3.34), IRON)]
    for x in (1.3, .1, -1.7, -3.1): body += bunk(x, 1.0, h=2.0, colour=orange)
    # Crane stand with the outrigger beams, tail lamps, hitch.
    cx = -4.75
    body += [(box(cx - .5, cx + .5, -.62, .62, .86, 1.22), dark), (box(cx - .22, cx + .22, -1.24, 1.24, .92, 1.16), IRON), (rod(cx, 0, 1.2, 1.34, .42, 12), IRON), (box(-5.36, -5.28, -1.2, 1.2, .3, .56), dark), (box(-5.42, -5.3, -.2, .2, .78, 1.0), IRON_LIGHT)] + [(box(-4.2, -3.98, s * .98 - .2, s * .98 + .2, 1.1, 1.3), '#ffb300') for s in (-1, 1)]
    nodes = {'body': body} | axle('wheel_front', 3.68) | {k: v for i, x in enumerate((-1.0, -2.4, -3.8)) for k, v in axle(f'wheel_rear_{i}', x, True).items()}
    for s in (-1, 1):
        nodes['outrigger_' + ('l' if s > 0 else 'r')] = ([(box(-.11, .11, -.11, .11, -.38, .3), dark), (rod(0, 0, -.62, -.3, .07, 10), STEEL), (rod(0, 0, -.68, -.6, .2, 10), IRON)], (cx, s * 1.3, 1.1))
    # Column, cabin behind it, boom folded forward over the load, grapple parked before the headboard.
    z0 = 1.34; b0, s0, g0 = (cx + .25, 0, 3.3), (-1.2, 0, 4.0), (2.2, 0, 3.55)
    column = [(box(-.2, .22, -.24, .24, 0, 1.9), dark), (box(-.27, -.18, -.3, .3, .15, 1.95), IRON), (box(.05, .42, -.17, .17, 1.72, 2.12), dark), (bar((.3, 0, .35), (.95, 0, 1.72), .15), IRON), (box(-.1, .2, .24, .5, .5, 1.1), IRON)] + [(bar((-.1, s * .3, .1), (-.2, s * .34, 1.5), .08), orange) for s in (-1, 1)]
    cabin = loft_box((-1.0, 0, -.56, .56, .28), (-1.12, .06, -.62, .62, .62)), box(-1.12, .06, -.62, .62, .6, 1.9)
    cab_parts = [(cabin[0], dark), (chamfer(cabin[1].edges().filter_by(Axis.Z), .16), dark), (loft_box((-1.1, .04, -.6, .6, 1.88), (-.95, -.15, -.42, .42, 2.05)), '#eceff1'), (box(.0, .085, -.4, .4, .78, 1.8), GLASS), (box(-1.02, .06, -.5, .5, .2, .3), IRON_LIGHT)]
    cab_parts += [(box(-.85, -.15, *sorted((s * .5, s * .645)), .85, 1.78), GLASS) for s in (-1, 1)] + [(box(-.5, -.45, *sorted((s * .5, s * .66)), .66, 1.84), dark) for s in (-1, 1)] + [(rod(-.1, s * .5, 1.9, 2.06, .07, 8), '#fff9c4') for s in (-1, 1)]
    d, e = np.array(s0) - np.array(b0), np.array(g0) - np.array(s0); u = lambda v, k, h=0: tuple(np.array(v) * k + np.array([0, 0, h]))
    f, slate = (lambda v: (v[0], v[2])), (dark, trim, '#53648c')
    boom = arm([(0, 0), (d[0] * .5, d[2] * .5 + .12), f(d)], [.17, .22, .14], .25, slate) + ram((.32, 0, -.6), (d[0] * .4, 0, d[2] * .4 - .14), .08) + [(limb([(d[0] * .3, d[2] * .3 + .3), (d[0] * .7, d[2] * .7 + .36)], [.06, .06], .13, 0, .015), orange)] + [(p, DARK) for q in (-.09, .09) for p in pipe([(-.05, q, .24), (d[0] * .5, q, d[2] * .5 + .39), (d[0] * .95, q, d[2] * .95 + .2)], .022)]
    stick = arm([(0, 0), (e[0] * .35, e[2] * .35 + .06), (e[0] * .7, e[2] * .7)], [.14, .17, .12], .2, slate) + [(bar(tuple(e * .6), tuple(e), .13), '#dbdbdb'), (across(*e, .1, .26, 8), HUB), (box(e[0] * .3, e[0] * .42, -.112, .112, e[2] * .36 - .06, e[2] * .36 + .09), '#ffb300')] + ram((e[0] * .1, 0, e[2] * .1 + .26), (e[0] * .68, 0, e[2] * .68 + .2), .05)
    return nodes | {'crane': (column, (cx, 0, z0)), 'cabin': (cab_parts, (cx - .28, 0, 1.5)), 'boom': (boom, b0), 'stick': (stick, s0)} | log_grapple(g0, .76) | held_log(g0, .76, 5.0, n=2) | log_nodes(-.95, 1.14, 5.0, rows=5)
def trailer_log():
    """The drawbar trailer for the forest log truck: 15 cubic metres; its front axle steers with the drawbar."""
    body = [(box(-3.4, 2.7, s * .43 - .07, s * .43 + .07, .98, 1.2), IRON) for s in (-1, 1)] + [(box(x - .06, x + .06, -.4, .4, 1.0, 1.16), IRON) for x in (-3.2, -1.6, 0, 1.6, 2.6)] + [q for x in (-2.0,) for q in fender(x)]
    body += [(box(-3.46, -3.3, -1.2, 1.2, .58, .76), IRON), (box(-3.4, -3.28, -.5, .5, .7, 1), IRON)] + [(box(-3.5, -3.4, s * 1.02 - .16, s * 1.02 + .16, .6, .74), RED) for s in (-1, 1)] + [(rod(1.7, 0, .9, 1.02, .5, 12), IRON_LIGHT)]
    for x in (2.4, .8, -.8, -2.4): body += bunk(x, 1.2, colour='#ffb300')
    dolly = [(box(1.3, 2.1, -.5, .5, .74, .92), IRON)] + [(bar((2.0, s * .42, .8), (4.2, 0, .74), .12), IRON) for s in (-1, 1)] + [(box(4.1, 4.45, -.08, .08, .68, .8), STEEL)] + fender(1.7, r=.62)
    return {'trailer': body, 'dolly': turning(dolly, (1.7, 0, .9))} | axle('trailer_wheel_0', 1.7) | axle('trailer_wheel_1', -2.0, True) | log_nodes(0, 1.34, 5.4)

def truck_tractor():
    """The 6x4 tractor for all semi-trailers."""
    body = truck_cab(3.5, '#fb8c00', '#ffa726', True) + truck_frame(-3.4, 3.2, .35) + fender(-1.25, r=.62) + fender(-2.6, r=.62) + [(box(-2.7, -1.1, -.55, .55, .99, 1.03), IRON), (rod(-1.92, 0, 1.0, 1.06, .5, 12) - box(-2.6, -1.92, -.09, .09, .9, 1.3), IRON_LIGHT)]
    body += [(box(.92, 1.2, s * .85 - .12, s * .85 + .12, 1.0, 2.9), IRON) for s in (-1, 1)] + [(rod(.98, .62, 1.0, 3.5, .09, 8), STEEL)] + [(box(.96, 1.2, .59, .65, q, q + .08), IRON) for q in (1.5, 2.7)] + [(box(.45, .68, -.45, .45, .92, 1.05), IRON), (bar((1.2, -.3, 1.75), (.58, -.1, 1.0), .05), RED), (bar((1.2, .1, 1.75), (.58, .15, 1.0), .05), '#1e7ee5')]
    return {'body': body} | axle('wheel_front', 2.18) | axle('wheel_rear_1', -1.25, True) | axle('wheel_rear_2', -2.6, True)
def semi_log():
    """Log semi-trailer, 30 cubic metres in two bays, a node a log, both bays filling together from the bottom."""
    parts = [(box(-6.3, 6.3, s * 1.1 - .12, s * 1.1 + .12, 1.24, 1.36), IRON_LIGHT) for s in (-1, 1)] + [(box(x - .06, x + .06, -1.1, 1.1, 1.2, 1.34), IRON) for x in np.arange(-6.1, 6.3, 1.1)]
    parts += [(box(6.1, 6.24, -1.22, 1.22, 1.3, 3.2), '#ff5722'), (box(6.06, 6.28, -1.24, 1.24, 3.12, 3.26), '#e64a19')] + [(box(6.05, 6.12, -1.05, 1.05, z, z + .1), '#e64a19') for z in (1.7, 2.15, 2.6)]
    return semi(parts + [q for x in (4.9, 2.9, .7, -.7, -2.9, -5.1) for q in bunk(x, 1.34, h=1.95)], dict(sorted((log_nodes(2.8, 1.485, 5.2, rows=3) | log_nodes(-2.9, 1.485, 5.2, rows=3, first=14)).items(), key=lambda n: int(n[0][6:]) % 14)))
def semi_chip():
    """Walking-floor trailer for chips and sawdust: tall ribbed sides, open top, 90 loose cubic metres."""
    x0, x1, z0, z1 = -6.3, 6.25, 1.36, 3.95; green, pale = '#43a047', '#f3f3f3'
    parts = [(box(x0 + .02, x1 - .02, -1.25, 1.25, z0 - .06, z0 + .06), IRON_LIGHT)] + [(box(x0, x1, s * 1.22 - .04, s * 1.22 + .04, z0, z1), pale) for s in (-1, 1)] + [(box(x1 - .08, x1, -1.2, 1.2, z0, z1), pale), (box(x0, x0 + .08, -1.2, 1.2, z0, z1), pale)]
    parts += [(box(x - .05, x + .05, s * 1.27 - .035, s * 1.27 + .035, z0, z1), PALE) for s in (-1, 1) for x in np.linspace(x0 + .05, x1 - .05, 13)] + [(box(x0 - .02, x1 + .02, s * 1.26 - .07, s * 1.26 + .07, z, z + .14), green) for s in (-1, 1) for z in (z0 - .06, z1 - .06)]
    parts += [(box(x0 - .03, x0 + .1, s * .6 - .56, s * .6 + .56, z0 + .1, z1 - .1), PALE) for s in (-1, 1)] + [(box(x0 - .07, x0, s * .12 - .03, s * .12 + .03, z0 + .1, z1 - .1), IRON) for s in (-1, 1)] + [(box(x1 - .04, x1 + .06, -1.24, 1.24, z1 - .06, z1 + .08), green)]
    parts += [(bar((x1 + .06, y, z0), (x1 + .06, y, z1), .05), IRON) for y in (.6, .95)] + [(box(x1 + .02, x1 + .09, .6, .95, z, z + .05), IRON) for z in np.arange(1.7, 3.8, .35)]
    parts += [(box(x0 - .06, x0 + .02, s * 1.16 - .06, s * 1.16 + .06, z, z + .22), IRON) for s in (-1, 1) for z in (1.6, 2.5, 3.4)] + [(box(x0 - .1, x0 - .02, s * .12 - .1, s * .12 + .1, z, z + .08), STEEL) for s in (-1, 1) for z in (1.9, 3.2)] + [(tube((x0 + .1, 1.36, z1 + .1), (x1 - .1, 1.36, z1 + .1), .09, 8), '#2e7d32')] + [(box(x - .04, x + .04, 1.27, 1.45, z1 - .1, z1 + .02), IRON) for x in np.linspace(x0 + .4, x1 - .4, 6)]
    layer = lambda a, b, c: [(loft_box((x0 + .1, x1 - .1, -1.17, 1.17, a), (x0 + .1 + c, x1 - .1 - c, -1.17 + c * .5, 1.17 - c * .5, b)), CHIPS)]
    return semi(parts, {'cargo_0': layer(z0 + .06, 2.2, 0), 'cargo_1': layer(2.2, 3.1, 0), 'cargo_2': layer(3.1, 3.8, 0), 'cargo_3': layer(3.8, 4.2, 1.1)})
def semi_tank():
    """Tank trailer for chemicals, 25 cubic metres."""
    ring_ = lambda k, x: Plane((x, 0, 2.35), x_dir=(0, 1, 0), z_dir=(1, 0, 0)) * RegularPolygon(1.12 * k, 22)
    shell = [(.55, -6.25), (1, -5.95), (1, 5.8), (.55, 6.1)]
    parts = [(loft([ring_(a[0], a[1]), ring_(b[0], b[1])], ruled=True), c) for a, b, c in zip(shell, shell[1:], ('#90a4ae', WHITE, '#90a4ae'))] + [(loft([ring_(1.02, x - .07), ring_(1.02, x + .07)], ruled=True), STEEL) for x in (-5.6, -3.2, -.8, 1.6, 4, 5.5)] + [(loft([ring_(1.01, -.55), ring_(1.01, 1.35)], ruled=True), '#fb8c00')]
    parts += [(box(-6, 6, s * .55 - .14, s * .55 + .14, 1.3, 1.62), IRON) for s in (-1, 1)] + [(box(-5.5, 5.3, -.32, .32, 3.44, 3.5), IRON)] + [(bar((-5.5, s * .32, 3.95), (5.3, s * .32, 3.95), .05), '#ffb300') for s in (-1,)] + [(box(x - .025, x + .025, -.345, -.295, 3.45, 3.95), '#ffb300') for x in np.linspace(-5.4, 5.2, 7)]
    parts += [(rod(x, 0, 3.45, 3.68, .28, 14), STEEL) for x in (-3.8, 0, 3.6)] + [(rod(x, 0, 3.66, 3.74, .33, 14), HUB) for x in (-3.8, 0, 3.6)] + [(box(x - .05, x + .05, -.4, .4, 3.72, 3.78), IRON) for x in (-3.8, 0, 3.6)] + [(bar((-6.34, y, .9), (-6.3, y, 3.5), .05), IRON) for y in (.5, .85)] + [(box(-6.36, -6.29, .5, .85, z, z + .05), IRON) for z in np.arange(1.1, 3.4, .35)] + [(bar((-6.3, y, 3.4), (-5.4, y, 3.46), .05), IRON) for y in (.5, .85)]
    parts += [(box(-6.34, -6.26, -.75, -.15, 1.5, 1.95), '#ff5722'), (box(-1.9, -.7, .95, 1.2, .55, 1.15), IRON_LIGHT)] + [(across(x, 1.2, .85, .09, .14, 8), RED) for x in (-1.65, -1.3, -.95)]
    return semi(parts)
def semi_flat():
    """Flatbed for sawn timber and paper, 25 tonnes: headboard, stakes and straps."""
    x0, x1, z = -6.3, 6.3, 1.36
    parts = [(box(x0, x1, -1.25, 1.25, z - .1, z), LARCH), (box(x0, x1, -1.27, -1.2, z - .16, z + .02), '#1e7ee5'), (box(x0, x1, 1.2, 1.27, z - .16, z + .02), '#1e7ee5'), (box(x1 - .1, x1, -1.25, 1.25, z, z + 1.5), '#1e7ee5')] + [(box(x1 - .14, x1 + .03, y - .05, y + .05, z - .1, z + 1.56), STEEL) for y in (-1.18, -.4, .4, 1.18)]
    parts += [(box(x - .04, x + .04, s * 1.28 - .03, s * 1.28 + .03, z - .14, z + .08), IRON) for s in (-1, 1) for x in np.linspace(-5.8, 5.6, 9)]
    nodes = {}
    for k in range(8):
        i, row = k % 4, k // 4; tones = ('#fec19b', '#ffcc80', '#fba67d')
        pack = [(box(-1.38 + .04 * ((n + j) % 3), 1.38 - .05 * ((n + k + j) % 2), -1.12 + j * .448, -1.12 + j * .448 + .43, .12 + n * .22, .325 + n * .22), tones[(n + k + 2 * j) % 3]) for n in range(4) for j in range(5)] + [(box(u - .06, u + .06, -1.12, 1.12, 0, .12), LARCH) for u in (-.9, .9)] + [(box(u - .03, u + .03, -1.14, 1.14, .1, 1.02), IRON) for u in (-.7, .7)]
        nodes[f'cargo_{k}'] = (pack, (-4.6 + i * 2.95, 0, z + row * 1.03))
    return semi(parts, nodes)
def semi_tipper():
    """Tipping trailer for coal and kaolin, 26 tonnes: 'tipper' turns about its rear hinge, 'gate' hangs from the top of its open end.
    While a clip empties it, 'bulk' and its upper face 'slope' stand for the load, 'pour' and 'spray' for what falls and 'heap' for the pile behind."""
    x0, x1, z0, z1 = -6.2, 5.7, 1.4, 2.85; steel, rib = '#c62828', '#b71c1c'; hinge = (-6.0, 0, 1.4)
    tub = [(box(x0, x1, -1.1, 1.1, z0, z0 + .1), steel)] + [(loft_box((x0, x1, *sorted((s * 1.05, s * 1.14)), z0), (x0, x1 + .25, *sorted((s * 1.15, s * 1.24)), z1)), steel) for s in (-1, 1)] + [(prism([(x1 - .1, z0), (x1, z0), (x1 + .25, z1 + .15), (x1 + .15, z1 + .15)], -1.12, 1.12), steel)]
    gate = [(box(x0 - .05, x0 + .03, -1.12, 1.12, z0 + .02, z1 - .02), rib), (tube((x0, -1.3, z1 + .05), (x0, 1.3, z1 + .05), .05, 8), HUB)] + [(box(x0 - .1, x0 - .04, y - .05, y + .05, z0 + .05, z1 + .05), steel) for y in (-.95, -.32, .32, .95)] + [(box(x0 - .1, x0 - .04, -1.12, 1.12, z, z + .1), steel) for z in (z0 + .1, z1 - .2)]
    tub += [(bar((x, s * 1.15, z0 + .05), (x, s * 1.26, z1), .12), rib) for s in (-1, 1) for x in np.linspace(x0 + .3, x1, 8)] + [(box(x0, x1 + .3, s * 1.24 - .07, s * 1.24 + .07, z1 - .06, z1 + .08), rib) for s in (-1, 1)]
    # The front ram is a node of its own, standing on its foot: the tipping clip leans it and draws it out.
    lift = turning([(rod(4.9, 0, .95, 1.42, .13, 10), '#dbdbdb')], (4.9, 0, .95)); ram = [(box(4.6, 5.3, -.5, .5, .9, 1.1), IRON), (box(-6.15, -5.85, -.6, .6, 1.1, 1.38), IRON)]
    layer = lambda a, b, c: [(loft_box((x0 + .1, x1 - .02, -1.04, 1.04, a), (x0 + .1 + c, x1 - .02 - c, -1.08 + c * .6, 1.08 - c * .6, b)), COAL)]
    load = {f'cargo_{k}': turning(layer(*h), hinge) for k, h in enumerate(((z0 + .1, 2, 0), (2, 2.6, 0), (2.6, 3.15, .9)))}; rng = np.random.default_rng(5); lip = (-6.15, 0, 1.25)
    lump = lambda x, y, z, k: (Pos(x, y, z) * Rot(*rng.uniform(0, 90, 3)) * Box(k, k, k * .8), ('#26211e', COAL, '#3a332d')[int(rng.integers(3))])
    # Five rows of lumps down the outer face of the fall, one row apart: animate_models.py moves them on by a row, over and over.
    fall = [lump(-6.88 - .21 * i + dx, y + dy, 1.95 - .39 * i, k) for y, dx, dy, k in zip(np.linspace(-.92, .92, 8), rng.uniform(-.06, .06, 8), rng.uniform(-.07, .07, 8), rng.uniform(.16, .3, 8)) for i in range(5)]
    pile = [(Pos(0, 0, -.25) * q, COAL) for q in round_heap(2.5, 2.0, 0, 0, 13)] + [lump(2.5 * u * math.cos(t), 2.3 * u * math.sin(t), float(np.interp(u, (.16, .6, 1), (1.75, .95, 0))), k) for t, u, k in zip(rng.uniform(0, 6.28, 44), rng.uniform(.2, .96, 44), rng.uniform(.14, .32, 44))]
    crown = [(Pos(x, y, 3.13) * Rot(*rng.uniform(-35, 35, 3)) * Box(1.9 * k, k, k * .8), '#26211e') for x, y, k in zip(rng.uniform(x0 + 1.2, x1 - 1.1, 26), rng.uniform(-.5, .5, 26), rng.uniform(.14, .28, 26))]  # drawn long: 'bulk' is pushed together as it runs out
    slope = [(prism([(0, 0), (2.1, 0), (0, 1.5)], -1.03, 1.03), COAL)] + [lump(2.1 * u, y, 1.5 * (1 - u), k) for u, y, k in zip(rng.uniform(.05, .95, 26), rng.uniform(-.9, .9, 26), rng.uniform(.14, .32, 26))]
    return semi(ram, {'ram': lift, 'tipper': turning(tub, hinge), 'gate': turning(gate, (x0, 0, z1 + .05)), 'bulk': turning([p for k in load for p in ((Pos(*hinge) * q, c) for q, c in load[k][0])] + crown, (x0 + .1, 0, z0 + .1)), 'slope': (slope, (x0 + .1, 0, z0 + .1)),
                      'pour': turning([(prism([(-6.14, 1.26), (-6.86, 1.95), (-7.9, 0), (-6.7, 0)], -1.0, 1.0), COAL)], lip), 'spray': turning(fall, lip), 'heap': (pile, (-8.4, 0, 0))} | load)

def semi_tipper_kaolin():
    """The same trailer under kaolin."""
    white = {COAL: '#ece5d8', '#26211e': '#d8cfbf', '#3a332d': '#f3f3f3'}
    paint = lambda parts: [(shape, white.get(colour, colour)) for shape, colour in parts]
    return {name: (paint(part[0]), part[1]) if isinstance(part, tuple) else paint(part) for name, part in semi_tipper().items()}

# --- Reforestation: planting stock is a trade good, counted in crates and pallets ----------------------------------------
# One outline a species, along +X from the stem, one unit long: it is the leaf of the plant and the emblem on its crate.
def mirrored(half): return half + [(x, -y) for x, y in half[-2:0:-1]]
LEAVES = {
    'oak': mirrored([(0, 0), (.16, .05), (.2, .17), (.3, .19), (.35, .09), (.41, .24), (.55, .27), (.61, .12), (.66, .2), (.8, .21), (.85, .09), (.97, .09), (1, 0)]),
    'beech': mirrored([(0, 0), (.14, .06), (.34, .27), (.56, .29), (.8, .14), (1, 0)]),
    'maple': mirrored([(0, 0), (.24, .05), (.16, .34), (.34, .3), (.46, .55), (.58, .36), (.62, .2), (.8, .2), (1, 0)]),
    'birch': mirrored([(0, 0), (.2, .05), (.26, .32), (.5, .26), (1, 0)]),
    'ash': mirrored([(0, 0), (.16, .03), (.2, .3), (.34, .3), (.32, .04), (.48, .04), (.52, .28), (.66, .28), (.64, .04), (.76, .1), (1, 0)]),
    'spruce': [(0, -.07), (.16, -.07), (.16, -.34), (.46, -.14), (.42, -.25), (.72, -.09), (.68, -.17), (1, 0), (.68, .17), (.72, .09), (.42, .25), (.46, .14), (.16, .34), (.16, .07), (0, .07)],
    'pine': [(0, -.05), (.3, -.05), (.62, -.42), (.68, -.36), (.42, 0), (.95, -.16), (1, -.09), (.5, .03), (1, .15), (.95, .22), (.42, .08), (.68, .42), (.62, .48), (.3, .1), (0, .1)],
    'larch': [(.5 + (.5 if k % 2 == 0 else .15) * math.cos(math.pi * k / 7), (.5 if k % 2 == 0 else .15) * math.sin(math.pi * k / 7)) for k in range(14)],
    'fir': [(0, -.05), (.12, -.05), (.12, -.3), (.24, -.3), (.24, -.05), (.4, -.05), (.4, -.26), (.52, -.26), (.52, -.05), (.68, -.05), (.68, -.19), (.8, -.19), (.8, -.05), (1, -.05), (1, .05), (.8, .05), (.8, .19), (.68, .19), (.68, .05), (.52, .05), (.52, .26), (.4, .26), (.4, .05), (.24, .05), (.24, .3), (.12, .3), (.12, .05), (0, .05)]}
FOLIAGE = {'oak': ('#558b2f', '#689f38'), 'beech': ('#7cb342', '#8bc34a'), 'maple': ('#8bc34a', '#ff8a65'), 'birch': ('#aed581', '#9ccc65'), 'ash': ('#689f38', '#7cb342'),
           'spruce': ('#2e7d32', '#388e3c'), 'pine': ('#66bb6a', '#81c784'), 'larch': ('#c5e1a5', '#aed581'), 'fir': ('#1f6b45', '#2a7d53')}
def seedling(x, y, z, species, h=.45, k=0):
    """One plant of planting stock, schematic: the leaf shape of a broadleaf, the habit of a conifer."""
    a, b = FOLIAGE[species]; top = lambda q, r0, r1, dz: (Pos(x, y, z + h * q) * extrude(RegularPolygon(h * r0, 6), h * dz, taper=math.degrees(math.atan((r0 - r1) * .8660254 / dz))))
    stem = lambda c, to=.95: (rod(x, y, z, z + h * to, .013, 5), c)
    if species == 'spruce': return [stem(LARCH_DARK, .3)] + [(top(q, r0, .04, .34), (a, b)[n % 2]) for n, (q, r0) in enumerate(((.14, .3), (.38, .23), (.62, .16)))]
    if species == 'fir': return [stem(LARCH, 1)] + [(top(q, r0, r0 * .55, .1), (a, b)[n % 2]) for n, (q, r0) in enumerate(((.16, .34), (.36, .27), (.56, .2), (.76, .12)))]
    if species == 'larch': return [stem('#a9784f', 1.05)] + [(top(q, r0, r0 * .3, .12), (a, b)[n % 2]) for n, (q, r0) in enumerate(((.2, .22), (.42, .18), (.64, .13), (.84, .08)))]
    if species == 'pine':  # whorls of long needles reaching up
        return [stem('#a58a68', .8)] + [(bar((x, y, z + h * q), (x + h * l * math.cos(t), y + h * l * math.sin(t), z + h * (q + u)), .024), (a, b)[n % 2]) for q, l, u in ((.25, .27, .2), (.52, .22, .26), (.78, .1, .28)) for n in range(6) for t in (n * math.pi / 3 + q * 4 + k,)]
    size = h * {'oak': .46, 'beech': .42, 'maple': .44, 'birch': .3, 'ash': .56}[species]; count = {'birch': 8, 'ash': 5}.get(species, 6)
    outline = Polygon(*[(size * u, size * v) for u, v in LEAVES[species]], align=None)
    return [stem({'birch': '#d7ccc8', 'ash': '#bcaaa4'}.get(species, LARCH))] + [(Pos(x, y, z + h * (.32 + .66 * n / count)) * Rot(0, 0, 137.5 * n + 40 * k) * Rot(0, -28 if n < count - 1 else -62, 0) * extrude(outline, .012, dir=(0, 0, 1)), b if n % 3 == 2 else a) for n in range(count)]
def seedling_crate(species):
    """A crate of planting stock, 1 by .7 metres: six drawn plants stand for the many, its boards carry the species' leaf."""
    parts = [(box(-.5, .5, -.36, .36, 0, .04), LARCH)] + [(box(-.5, .5, s * .36 - .018, s * .36 + .018, z, z + .1), CUT) for s in (-1, 1) for z in (.05, .18)] + [(box(s * .5 - .018, s * .5 + .018, -.34, .34, z, z + .1), CUT) for s in (-1, 1) for z in (.05, .18)] + [(box(a * .455 - .03, a * .455 + .03, b * .315 - .03, b * .315 + .03, .03, .31), LARCH) for a in (-1, 1) for b in (-1, 1)] + [(box(-.46, .46, -.32, .32, .04, .22), SOIL)]
    icon = extrude(Polygon(*[(.2 * u - .1, .2 * v) for u, v in LEAVES[species]], align=None), .012, dir=(0, 0, 1))
    for s in (-1, 1): parts += [(box(-.17, .17, *sorted((s * .37, s * .39)), .045, .285), WHITE), (Pos(0, s * .388, .165) * Rot(0, 0, 0 if s < 0 else 180) * Rot(90, 0, 0) * icon, FOLIAGE[species][0])]
    return parts + [q for i in range(3) for j in range(2) for q in seedling(-.3 + i * .3, -.16 + j * .32, .21, species, .46 + .05 * ((i + 2 * j) % 3), 2 * i + j)]
def seedlings(species): return lambda: {'crate': seedling_crate(species)}
def seedling_bundle():
    """Bare-rooted oaks tied in a bundle of fifty, roots in wet sacking."""
    parts = [(loft([Pos(0, 0, 0) * RegularPolygon(.09, 8), Pos(0, 0, .2) * RegularPolygon(.13, 8)], ruled=True), '#a58a68'), (loft([Pos(0, 0, .2) * RegularPolygon(.13, 8), Pos(0, 0, .27) * RegularPolygon(.075, 8)], ruled=True), '#bcaaa4'), (rod(0, 0, .25, .29, .085, 8), '#1e7ee5')]
    return {'bundle': parts + [q for i in range(5) for q in seedling(.05 * math.cos(i * 1.57) * (i > 0), .05 * math.sin(i * 1.57) * (i > 0), .26, 'oak', .45 + .05 * (i % 3), i)]}
PALLET = ('oak', 'beech', 'maple', 'birch', 'spruce', 'pine', 'larch', 'fir')
def seedling_pallet():
    """The transport unit: a racked pallet of eight crates, a node a crate named by its species, so it empties as planting goes on."""
    base = [(box(-1.04, 1.04, y - .06, y + .06, .02, .12), LARCH) for y in (-.72, 0, .72)] + [(box(x - .08, x + .08, -.8, .8, .12, .15), CUT) for x in np.linspace(-.96, .96, 8)]
    base += [(box(a * 1.05 - .03, a * 1.05 + .03, b * .8 - .03, b * .8 + .03, .02, 1.02), STEEL) for a in (-1, 1) for b in (-1, 1)] + [(box(-1.05, 1.05, b * .8 - .025, b * .8 + .025, .94, 1), STEEL) for b in (-1, 1)] + [(box(x - .025, x + .025, -.79, .79, .95, .99), STEEL) for x in (-1.05, -.52, 0, .52, 1.05)]
    return {'pallet': base} | {f'crate_{k}_{name}': (seedling_crate(name), (-.52 + 1.04 * (k % 2), -.385 + .77 * (k // 2 % 2), .15 + .86 * (k // 4))) for k, name in enumerate(PALLET)}
def tree_shelter():
    """A planted spot: the stake and the tube against browsing; the plant itself is the engine's."""
    # A plantation holds hundreds: a six-sided tube and a stake, nothing that is not seen from above.
    tube = Pos(0, 0, .02) * (extrude(RegularPolygon(.09, 6), 1.2) - Pos(0, 0, .05) * extrude(RegularPolygon(.072, 6), 1.3))
    return {'shelter': [(tube, '#c5e1a5'), (box(.085, .135, -.025, .025, -.2, 1.42), LARCH)]}

# --- Game management: high seats and feeding ------------------------------------------------------------------------------
def seat_ladder(x, z, y0=.0, w=.3, lean=1.0, foot=None):
    """A ladder leaning along X up to the platform edge at (x, z)."""
    a, b = np.array([x + lean, y0, -.05]), np.array([x, y0, z + .7]); n = max(3, round(z / .36)); at = lambda i: a + (b - a) * (z + .1) / (z + .75) * i / n
    return [(bar(tuple(a + [0, s * w, 0]), tuple(b + [0, s * w, 0]), .09), LARCH) for s in (-1, 1)] + [(bar(tuple(at(i) - [0, w + .05, 0]), tuple(at(i) + [0, w + .05, 0]), .07), CUT) for i in range(1, n + 1)]
def high_seat_open():
    """The open ladder seat leaned on two legs: a bench, a rest for the rifle, no roof."""
    z = 3.0; parts = seat_ladder(.75, z, 0, .42, 1.3)
    parts += [(bar((-1.15, s * .75, -.1), (-.35, s * .5, z + 1.0), .11), LARCH_DARK) for s in (-1, 1)] + [(bar((-.92, -.68, .9), (-.6, .58, 2.2), .07), LARCH), (bar((-.92, .68, .9), (-.6, -.58, 2.2), .07), LARCH), *((bar((-.9, s * .67, 1.2), (1.58, s * .42, 1.3), .07), LARCH) for s in (-1, 1))]
    parts += [(box(-.55 + i * .19, -.39 + i * .19, -.6, .6, z, z + .06), CUT) for i in range(7)] + [(box(-.6, .85, s * .56 - .05, s * .56 + .05, z - .11, z), LARCH) for s in (-1, 1)]
    parts += [(box(-.5, -.18, -.55, .55, z + .45, z + .5), CUT), (box(-.52, -.47, -.55, .55, z + .75, z + .95), CUT)] + [(box(-.4, -.32, s * .5 - .04, s * .5 + .04, z, z + .46), LARCH) for s in (-1, 1)]
    return {'seat': parts + [(bar((-.42, s * .56, z + .92), (.72, s * .56, z + .92), .08), LARCH) for s in (-1, 1)] + [(bar((.72, -.62, z + .98), (.72, .62, z + .98), .09), LARCH)] + [(box(.67, .76, s * .5 - .05, s * .5 + .05, z, z + .96), LARCH) for s in (-1, 1)]}
def high_seat_closed():
    """The closed high seat on four braced legs: boarded cabin with shooting slots, felt roof, ladder with handrail."""
    z, h = 4.0, 1.95; k = lambda q: 1.25 - .47 * q / z; leg = lambda a, b, q: (a * k(q), b * k(q), q)
    parts = [(bar(leg(a, b, -.1), leg(a, b, z), .15), LARCH_DARK) for a in (-1, 1) for b in (-1, 1)]
    for i, (q0, q1) in enumerate(((.5, 2.1), (2.1, 3.8))):
        t = (-1) ** i
        parts += [(bar(leg(-t, b, q0), leg(t, b, q1), .09), LARCH) for b in (-1, 1)] + [(bar(leg(a, -t, q0), leg(a, t, q1), .09), LARCH) for a in (-1, 1)] + [(bar(leg(-1, b, q1), leg(1, b, q1), .1), LARCH) for b in (-1, 1)] + [(bar(leg(a, -1, q1), leg(a, 1, q1), .1), LARCH) for a in (-1, 1)]
    w = .85
    parts += [(box(-w - .1, w + .75, -w - .08, w + .08, z, z + .09), CUT)]
    shell = box(-w, w, -w, w, z + .09, z + h) - box(-w + .06, w - .06, -w + .06, w - .06, z + .1, z + h - .02)
    for cutter in (box(-w - 1, w - .1, -.55, .55, z + 1.12, z + 1.5), box(-.55, .4, -w - 1, w + 1, z + 1.12, z + 1.5), box(0, w + 1, -.32, .32, z + .09, z + 1.75)): shell -= cutter
    parts += [(shell, '#a9784f')] + [(box(x - .025, x + .025, *sorted((s * w, s * (w + .03))), z + .09, z + h), LARCH) for s in (-1, 1) for x in (-.83, -.6, .45, .65, .83)] + [(box(-w - .03, -w, y - .025, y + .025, z + .09, z + h), LARCH) for y in (-.83, -.6, .6, .83)]
    parts += [(box(-.58, .43, *sorted((s * w, s * (w + .12))), z + 1.06, z + 1.12), CUT) for s in (-1, 1)] + [(box(-w - .12, -w, -.58, .58, z + 1.06, z + 1.12), CUT), (box(-.55, -.2, -.82, .82, z + .5, z + .55), CUT)]
    parts += [(loft_box((-w - .22, w + .3, -w - .2, w + .2, z + h), (-w - .22, w + .3, -w - .2, w + .2, z + h + .07)), IRON), (prism([(-w - .2, z + h), (w + .28, z + h), (w + .28, z + h + .22), (-w - .2, z + h + .08)], -w - .18, w + .18), IRON), (prism([(-w - .25, z + h + .05), (w + .34, z + h + .2), (w + .34, z + h + .27), (-w - .25, z + h + .12)], -w - .22, w + .22), '#558b2f')]
    parts += seat_ladder(w + .72, z, 0, .3, 1.5) + [(bar((w + .7, s * .82, z + .95), (w - .05, s * .82, z + .95), .06), LARCH) for s in (-1, 1)] + [(box(w + .66, w + .73, s * .82 - .035, s * .82 + .035, z, z + .98), LARCH) for s in (-1, 1)]
    return {'seat': parts}
def high_seat_mobile():
    """The mobile hide on a trailer: a low closed cabin a car can tow to another clearing."""
    z = 1.75; parts = [(box(-1.1, 1.1, s * .55 - .05, s * .55 + .05, .5, .6), IRON) for s in (-1, 1)] + [(bar((1.0, s * .5, .55), (2.3, 0, .5), .08), IRON) for s in (-1, 1)] + [(box(2.2, 2.5, -.05, .05, .46, .55), STEEL), (box(-.08, .08, -.85, .85, .28, .4), IRON)]
    parts += [(bar((a * .95, b * .5, .55), (a * .75, b * .7, z), .1), IRON) for a in (-1, 1) for b in (-1, 1)] + [(rod(a * 1.05, b * .55, 0, .55, .04, 6), IRON) for a in (-1, 1) for b in (-1, 1)] + [(box(a * 1.05 - .12, a * 1.05 + .12, b * .55 - .12, b * .55 + .12, 0, .04), IRON) for a in (-1, 1) for b in (-1, 1)]
    w, h = .85, 1.9; shell = box(-w, w, -w, w, z, z + h) - box(-w + .06, w - .06, -w + .06, w - .06, z + .08, z + h - .05)
    for cutter in (box(-w - 1, w + 1, -.5, .5, z + 1.1, z + 1.5), box(-.5, .5, -w - 1, w - .2, z + 1.1, z + 1.5)): shell -= cutter
    parts += [(shell, '#689f38'), (box(-.36, .36, w, w + .03, z + .1, z + 1.75), '#558b2f'), (box(.2, .28, w + .02, w + .06, z + .85, z + .95), STEEL), (prism([(-w - .15, z + h), (w + .15, z + h), (w + .1, z + h + .12), (0, z + h + .26), (-w - .1, z + h + .12)], -w - .15, w + .15), IRON)]
    parts += [(bar((t * (w + .1), v, z + h + .14), (0, v, z + h + .28), .05, .04), HUB) for t in (-1, 1) for v in np.linspace(-w, w, 6)] + [(box(-.05, .05, -w - .16, w + .16, z + h + .24, z + h + .29), HUB)]
    trim = '#8bc34a'; parts += [(box(a * w - .05, a * w + .05, b * w - .05, b * w + .05, z, z + h), '#558b2f') for a in (-1, 1) for b in (-1, 1)] + [(box(-w - .02, w + .02, -w - .02, w + .02, z + q, z + q + .06), '#558b2f') for q in (0, .55)]
    for t in (-1, 1): parts += [(box(*sorted((t * (w - .02), t * (w + .04))), -.56, .56, z + q, z + q + .06), trim) for q in (1.05, 1.49)] + [(box(*sorted((t * (w - .02), t * (w + .04))), v - .03, v + .03, z + 1.11, z + 1.49), trim) for v in (-.53, .53)]
    parts += [(box(-.56, .56, -w - .04, .02 - w, z + q, z + q + .06), trim) for q in (1.05, 1.49)] + [(box(v - .03, v + .03, -w - .04, .02 - w, z + 1.11, z + 1.49), trim) for v in (-.53, .53)] + [(box(-.4, -.32, w + .02, w + .05, z + q, z + q + .1), STEEL) for q in (.3, 1.4)]
    parts += [(bar((s * .28, w + .75, .0), (s * .28, w + .06, z + .1), .06), CUT) for s in (-1, 1)] + [(bar((-.32, w + .75 - .69 * q, (z + .1) * q), (.32, w + .75 - .69 * q, (z + .1) * q), .06), CUT) for q in np.arange(.15, 1, .17)]
    wheel = lambda s: ([(tyre(.33, .18, .19, .03, 12), RUBBER), (across(0, 0, 0, .2, .12, 10), STEEL), (across(0, s * .07, 0, .07, .04, 6), IRON_LIGHT)], (0, s * .92, .33))
    return {'seat': parts, 'wheel_l': wheel(1), 'wheel_r': wheel(-1)}
def deer_feeder():
    """The winter hay rack with its roof and trough; 'hay' shrinks as the deer feed."""
    parts = [(box(a * 1.3 - .07, a * 1.3 + .07, b * .55 - .07, b * .55 + .07, -.1, 2.04), LARCH_DARK) for a in (-1, 1) for b in (-1, 1)] + [(box(-1.4, 1.4, b * .55 - .05, b * .55 + .05, 1.93, 2.06), LARCH) for b in (-1, 1)] + [(box(a * 1.3 - .05, a * 1.3 + .05, -.55, .55, .24, .32), LARCH) for a in (-1, 1)]
    parts += [(ring([(-1.0, 1.72), (0, 2.42), (1.0, 1.72), (1.0, 1.8), (0, 2.52), (-1.0, 1.8)], -1.65, 1.65), '#66462b')] + [(bar((-1.68, s * .33 * q, 2.52 - .24 * q), (1.68, s * .33 * q, 2.52 - .24 * q), .06), '#573b25') for s, q in ((1, 0), (-1, 1), (1, 1), (-1, 2), (1, 2))]
    parts += [(bar((x, s * .1, .72), (x, s * .52, 1.5), .045), CUT) for x in np.linspace(-1.2, 1.2, 9) for s in (-1, 1)] + [(box(-1.3, 1.3, s * .52 - .035, s * .52 + .035, 1.46, 1.54), LARCH) for s in (-1, 1)] + [(box(-1.3, 1.3, -.12, .12, .66, .74), LARCH)]
    parts += [(box(-1.25, 1.25, -.35, .35, .3, .36), LARCH)] + [(box(-1.25, 1.25, s * .35 - .025, s * .35 + .025, .3, .52), LARCH) for s in (-1, 1)] + [(box(s * 1.25 - .025, s * 1.25 + .025, -.35, .35, .3, .52), LARCH) for s in (-1, 1)]
    hay = [(ring([(-.06, .76), (.06, .76), (.42, 1.42), (.3, 1.66), (-.3, 1.66), (-.42, 1.42)], -1.22, 1.22), '#dce775')]
    return {'rack': parts, 'hay': turning(hay, (0, 0, .76))}
def salt_lick():
    """A salt stone on a debarked post, where deer gather."""
    return {'lick': [(Pos(0, 0, -.2) * extrude(RegularPolygon(.11, 8), 1.5), CUT), (Pos(0, 0, -.2) * extrude(RegularPolygon(.13, 8), .45), LARCH_DARK), (box(-.17, .17, -.17, .17, 1.3, 1.36), LARCH), (loft_box((-.14, .14, -.13, .13, 1.36), (-.09, .1, -.08, .09, 1.62)), '#fce4ec')]}

# --- Handling and processing, metres: one machine for every hand-over between the stump and the finished goods ------------
# Every turning part has its axle along Y, the only axis ModelParts rolls about; slewing parts turn about Z, claws about X.
def handler(z, paint, reach=1.0, diesel=True, held=(5.0, .225, 3)):
    """The slewing half of a log handler: 'upper' turns about Z, 'cabin' lifts, 'boom', 'stick' and 'grapple' turn about Y."""
    y = -.3; b0 = (.45, y, z + .75); s0 = (b0[0] + 3.9 * reach, y, b0[2] + 3.5 * reach); g0 = (s0[0] + 2.0 * reach, y, s0[2] - 3.1 * reach)
    upper = [(rod(0, 0, -.13, -.03, .92, 16), FRAME), (rod(0, 0, -.05, .06, .8, 16), IRON), (box(-2.4, 1.05, -1.22, 1.22, .04, .2, .035), FRAME)]
    upper += [(plate([(-2.2, .19), (-.42, .19), (-.42, 1.5), (-1.95, 1.5), (-2.2, 1.28)], -1.19, 1.19, .08), paint[0]), (box(-1.85, -.65, -.8, .8, 1.46, 1.58, .04), paint[2])] + [(box(x, x + .1, -.62, .62, 1.57, 1.605), DARK) for x in np.arange(-1.7, -.8, .2)]
    weight = extrude(Plane((0, 0, .1)) * Polygon((-2.18, -1.21), (-2.18, 1.21), (-2.6, 1.12), (-2.84, .72), (-2.84, -.72), (-2.6, -1.12), align=None), 1.12)
    upper += [(chamfer(weight.faces().filter_by(Axis.Z).edges(), .06), paint[1])] + stripes(-2.84, -.63, .63, .3, .5, -1) + [(box(-2.86, -2.8, -.3, .3, .68, .9), paint[2])]
    for s in (-1, 1):
        upper += grille(-2.0, -1.32, s * 1.19, s, .62, 1.18) + [(box(-1.2, -.55, *sorted((s * 1.17, s * 1.215)), .38, 1.3, .012), paint[0]), (box(-1.1, -.98, *sorted((s * 1.2, s * 1.245)), .8, .86), DARK), (box(-2.1, -.5, *sorted((s * 1.18, s * 1.205)), .25, .33), paint[2])]
        upper += [(plate([(-.3, .17), (.92, .17), (.78, .95), (.45, 1.06), (.1, .75)], y + s * .31 - .05, y + s * .31 + .05, .015), paint[0])] + lamp(-2.84, s * .85, .75, -1, .2, .1)[:1] + [(box(-2.62, -2.58, s * .95 - .09, s * .95 + .09, .7, .8), RED)]
        upper += [(p, '#ffb300') for p in pipe([(-1.9, s * 1.08, 1.45), (-1.9, s * 1.08, 1.92), (-.55, s * 1.08, 1.92), (-.55, s * 1.08, 1.45)], .025)]
    upper += [(across(.45, y, .75, .13, .8, 10), HUB), (box(-.3, .95, .4, 1.18, .19, .3, .03), IRON), (box(-.38, .3, -1.15, -.75, .19, .8, .04), FRAME), (rod(-.05, -.95, .79, .87, .08, 8), DARK)]
    if diesel: upper += [(rod(-1.35, .96, 1.45, 1.75, .11, 10), FRAME), (rod(-1.35, .96, 1.7, 2.05, .06, 8), HUB), (tube((-1.35, .96, 2.02), (-1.5, .96, 2.16), .06, 8), HUB)]
    else: upper += [(box(-1.3, -.5, .45, 1.0, 1.45, 1.8, .04), FRAME), (box(-1.2, -.6, 1.0, 1.03, 1.52, 1.72), '#ffc107')]
    cab = cabin(-.68, .66, -.44, .44, 0, 1.72, paint, .1, .42) + beacon(-.35, .2, 1.84) + [(box(-.6, .55, -.38, .38, -.08, .02), FRAME)] + ladder(-.35, .44, 1, -.02, .4, .34, 2)
    b, e = np.array([3.9, 3.5]) * reach, np.array([2.0, -3.1]) * reach; knee = b * .52 + np.array([-.24, .32]) * reach
    boom = arm([(0, 0), tuple(knee * .5), tuple(knee), tuple(b)], [.2, .25, .3, .17], .34, paint) + [(across(*(knee[0], 0, knee[1]), .13, .42, 10), HUB)]
    boom += [q for s in (-1, 1) for q in ram((.52, s * .3, -.42), (knee[0] * .72 + .12, s * .3, knee[1] * .72 - .1), .085)] + ram((knee[0] + .1, 0, knee[1] + .42), (b[0] - .02, 0, b[1] + .36), .075) + [(plate([(knee[0] - .15, knee[1] + .2), (knee[0] + .3, knee[1] + .3), (knee[0] + .12, knee[1] + .52)], -.07, .07, .01), paint[1])]
    boom += [(p, DARK) for s in (-.08, .08) for p in pipe([(-.35, s, .1), (-.1, s, .42), tuple(np.insert(knee * .55 + np.array([-.3, .2]), 1, s)), tuple(np.insert(knee + np.array([-.27, .16]), 1, s))], .03)] + lamp(knee[0] + .32, .26, knee[1] - .02)
    tail = -e / np.linalg.norm(e) * .42
    stick = arm([tuple(tail), (0, 0), tuple(e * .45), tuple(e)], [.11, .19, .16, .11], .26, (paint[2], paint[1], paint[0])) + [(across(0, 0, 0, .13, .5, 10), HUB)] + [(p, DARK) for s in (-.07, .07) for p in pipe([tuple(np.insert(e * k + np.array([-.2, -.1]), 1, s)) for k in (.05, .5, .93)], .028)]
    return {'upper': (upper, (0, 0, z)), 'cabin': (cab, (.3, .7, z + .32)), 'boom': (boom, b0), 'stick': (stick, s0)} | log_grapple(g0, .95) | held_log(g0, .95, *held)
def loader_landing():
    """The wheeled log handler of the forest landing: it loads every truck that has no crane of its own."""
    p = LEAF; R = .58
    body = [(plate([(-2.35, .74), (2.35, .74), (2.35, 1.0), (1.5, 1.2), (-1.5, 1.2), (-2.35, 1.0)], -.5, .5, .05), FRAME), (rod(0, 0, 1.1, 1.3, .82, 16), IRON)]
    for x in (-1.35, 1.35): body += [(tube((x, -.9, R), (x, .9, R), .13, 8), IRON), (box(x - .24, x + .24, -.26, .26, R - .24, R + .26, .08), FRAME)]
    for t in (-1, 1):
        body += [(box(t * 2.3 - .2, t * 2.3 + .2, -.95, .95, .74, 1.08, .04), p[0]), (box(t * 2.3 - .13, t * 2.3 + .13, -1.22, 1.22, .81, 1.01, .02), HUB)] + stripes(t * 2.5, -.6, .6, .82, .98, t) + [q for s in (-1, 1) for q in lamp(t * 2.5, s * .78, .92, t, .14, .1)]
    for s in (-1, 1): body += [(box(-.62, .62, *sorted((s * .52, s * 1.12)), .62, 1.06, .05), p[0]), (box(-.5, .5, *sorted((s * 1.1, s * 1.135)), .7, .96, .01), p[2]), (box(-.06, .06, *sorted((s * 1.12, s * 1.16)), .8, .85), DARK)] + ladder(0, s * 1.12, s, .3, .66, .5, 2)
    nodes = {'body': body}
    for name, x in (('front', 1.35), ('rear', -1.35)):
        for s in (-1, 1): nodes[f'wheel_{name}_' + ('l' if s > 0 else 'r')] = (big_wheel(s, R, .5, p[2], 9), (x, s * .96, R))
    for i, (a, b) in enumerate(((1, 1), (1, -1), (-1, 1), (-1, -1))): nodes[f'outrigger_{i}'] = ([(box(-.13, .13, -.12, .12, -.3, .36, .03), p[0]), (rod(0, 0, -.52, -.28, .075, 8), '#dbdbdb'), (lathe([(.26, -.62), (.2, -.52)], 10)[0], FRAME), (box(-.1, .1, -.09, .09, .34, .42, .02), DARK)], (a * 2.3, b * 1.32, .98))
    return nodes | handler(1.42, p)
def loader_pedestal():
    """The electric unloading crane of a mill, on its column over the log yard."""
    p = SUN; flange = lambda z, r: (rod(0, 0, z - .07, z + .07, r, 16), FRAME)
    body = [(box(-1.6, 1.6, -1.6, 1.6, 0, .35, .06), CONCRETE), (rod(0, 0, .3, .45, 1.2, 16), FRAME), (rod(0, 0, .4, 4.0, .68, 16), p[0]), flange(2.2, .78), flange(3.98, 1.0), (rod(0, 0, 3.0, 3.25, .7, 16), DARK), (rod(0, 0, 1.3, 1.55, .7, 16), DARK)]
    for i in range(8):
        t = i * math.pi / 4 + .2; c, s = math.cos(t), math.sin(t); body += [(Rot(0, 0, math.degrees(t)) * prism([(.62, .42), (1.12, .42), (1.12, .52), (.68, 1.15), (.62, 1.15)], -.03, .03), p[1]), (rod(1.08 * c + .0, 1.08 * s, .44, .56, .05, 6), HUB)]
    body += [(box(-1.42, -.86, .72, 1.36, .34, 1.75, .04), '#dbdbdb'), (box(-1.36, -.92, .7, .73, .5, 1.6), HUB), (box(-1.0, -.95, .68, .72, 1.0, 1.12), DARK), (box(-1.25, -1.1, .685, .72, 1.3, 1.45), '#ffc107')] + [(q, DARK) for q in pipe([(-1.1, .9, 1.7), (-.75, .55, 2.1), (-.62, .45, 3.9)], .04)]
    body += [(tube((-.86, y, .4), (-.86, y, 4.7), .03, 6), '#ffb300') for y in (-.28, .28)] + [(tube((-.86, -.28, z), (-.86, .28, z), .022, 5), HUB) for z in np.arange(.6, 3.9, .33)] + [(box(-.88, -.62, y - .03, y + .03, z, z + .06), FRAME) for y in (-.28, .28) for z in (1.0, 2.7)]
    return {'body': body} | handler(4.22, p, 1.25, False, (5.0, .24, 1))

def wheel_loader(tool, cargo):
    """An articulated wheel loader: 'front' steers about Z, 'arm' and 'tool' turn about Y."""
    p, R = SUN, .8
    arch = lambda x, s: ((across(x, s * 1.13, R, 1.02, .66, 16) - across(x, s * 1.13, R, .94, .9, 16)) & box(x - 1.1, x + 1.1, -2, 2, R + .42, 3), DARK)
    body = [(plate([(-3.25, .62), (-.2, .62), (-.2, 1.2), (-3.25, 1.2)], -.52, .52, .04), FRAME), (plate([(-3.3, 1.18), (-1.05, 1.18), (-1.05, 2.12), (-2.75, 2.02), (-3.2, 1.85)], -.86, .86, .09), p[0]), (box(-3.62, -3.22, -1.1, 1.1, .66, 1.42, .09), DARK), (box(-3.34, -3.22, -.58, .58, 1.42, 1.84), DARK)]
    body += [(box(-3.37, -3.26, -.54, .54, z, z + .045), HUB) for z in np.arange(1.47, 1.82, .09)] + [(box(-2.6, -1.4, -.5, .5, 2.02, 2.12, .03), p[2]), (rod(-2.15, .3, 2.05, 2.42, .1, 10), FRAME), (rod(-2.15, .3, 2.4, 2.72, .055, 8), HUB), (tube((-2.15, .3, 2.7), (-2.3, .3, 2.84), .055, 8), HUB), (rod(-1.5, -.3, 2.05, 2.35, .09, 10), DARK), (rod(-1.5, -.3, 2.33, 2.45, .13, 10), DARK)]
    for s in (-1, 1):
        body += grille(-2.95, -2.2, s * .86, s, 1.42, 1.82) + [(box(-2.05, -1.2, *sorted((s * .84, s * .885)), 1.3, 1.98, .012), p[0]), (box(-1.95, -1.83, *sorted((s * .87, s * .91)), 1.62, 1.68), DARK), arch(-1.6, s), (box(-3.64, -3.58, s * .85 - .1, s * .85 + .1, 1.1, 1.22), RED)] + ladder(-.42, s * .9, s, .42, 1.15, .5, 3, DARK) + [(box(-.8, .02, *sorted((s * .5, s * .92)), 1.12, 1.22, .03), DARK)] + [(q, '#ffb300') for q in pipe([(-1.0, s * .9, 1.25), (-1.0, s * .98, 2.2), (-.95, s * .9, 2.3)], .025)]
        body += ram((-.5, s * .38, .92), (.55, s * .38, .92), .06)
    body += [(q, c) for q, c in cabin(-1.06, .12, -.74, .74, 1.2, 1.98, p, .14, .52)] + beacon(-.75, .35, 3.3) + stripes(-3.62, -.7, .7, .78, .94, -1)
    front = [(plate([(-.02, -.38), (2.0, -.38), (2.0, .1), (1.1, .25), (.95, 1.35), (.55, 1.35), (.35, .3), (-.02, .2)], -.46, .46, .05), FRAME), (rod(0, 0, -.42, .3, .16, 10), HUB), (across(.75, 0, 1.15, .13, 1.2, 10), HUB)]
    for s in (-1, 1): front += [(q, c) for q, c in ((Pos(0, 0, -1) * arch(1.6, s)[0], DARK),)] + ram((.72, s * .3, .3), (2.0, s * .34, .42), .085) + [(bar((.85, s * .4, .61), (1.05, s * .95, .61), .07), FRAME)] + [(q, DARK) for q in pipe([(.9, s * .4, 1.3), (1.2, s * .98, 1.55), (1.2, s * .98, 1.72)], .028)] + lamp(1.25, s * .98, 1.8, 1, .2, .15)
    a0, t0 = (.85, 0, 2.15), (3.15, 0, .85)
    arms = [q for s in (-1, 1) for q in arm([(0, 0), (.95, -.12), (1.55, -.55), (2.3, -1.3)], [.15, .21, .2, .13], .15, p, s * .52)] + [(tube((1.3, -.5, -.42), (1.3, .5, -.42), .12, 10), p[1]), (limb([(1.15, .28), (1.45, -.25), (1.75, -.8)], [.09, .13, .09], .14, 0, .02), p[2])] + ram((.12, 0, .12), (1.15, 0, .26), .085) + [(bar((1.75, 0, -.8), (2.32, 0, -.9), .1), p[1])]
    nodes = {'body': body, 'front': (front, (0, 0, 1.0)), 'arm': (arms, a0), 'tool': (tool, t0)}
    for name, x in (('front', 1.6), ('rear', -1.6)):
        for s in (-1, 1): nodes[f'wheel_{name}_' + ('l' if s > 0 else 'r')] = (big_wheel(s, R, .6, p[2], 11), (x, s * 1.13, R))
    return nodes | cargo
def loader_log():
    """The wheel loader with a log fork: it empties trucks at the sawmill and feeds the log deck; 'clamp' closes from above."""
    c = ORANGE; tool = [(tube((.1, -1.2, z), (.1, 1.2, z), .075, 8), c[1]) for z in (-.38, .2, .78)] + [(plate([(-.08, -.4), (.16, -.4), (.16, .85), (.02, .85)], y - .05, y + .05, .012), c[0]) for y in (-1.1, -.55, .55, 1.1)] + [(plate([(-.12, -.18), (.1, -.3), (.1, .5), (-.12, .2)], s * .5 - .11, s * .5 + .11, .015), c[1]) for s in (-1, 1)]
    tool += [(plate([(.1, -.52), (1.5, -.5), (1.72, -.44), (1.5, -.42), (.24, -.36), (.18, .1), (.08, .1)], y - .06, y + .06, .015), FRAME) for y in (-.95, -.32, .32, .95)]
    clamp = [(limb([(0, 0), (.5, .3), (1.0, .22), (1.42, -.2), (1.5, -.42)], [.07, .09, .09, .07, .03], .1, y, .015), c[0]) for y in (-.6, .6)] + [(tube((.5, -.62, .3), (.5, .62, .3), .06, 8), c[1]), (tube((1.1, -.62, .14), (1.1, .62, .14), .05, 8), c[1]), (across(0, 0, 0, .08, 1.5, 8), HUB)] + ram((-.02, 0, -.3), (.5, 0, .22), .06)
    logs = {f'cargo_{k}': (timber(4.6, .23, 'y', k), (3.58 + (k % 3) * .47 + .235 * (k // 3), .1 * (k % 2), .68 + .4 * (k // 3))) for k in range(5)}
    return wheel_loader(tool, {'clamp': (clamp, (3.27, 0, 1.66))} | logs)
def loader_bucket():
    """The same loader with a light-goods bucket for chips, sawdust, coal and kaolin."""
    c = ORANGE; shell = [(.05, -.55), (1.2, -.62), (1.38, -.6), (1.2, -.52), (.4, -.44), (.17, -.1), (.17, .25), (.32, .78), (.18, .82), (.02, .3), (.0, -.3)]
    tool = [(prism(shell, -1.4, 1.4), c[0])] + [(plate([(.05, -.55), (1.3, -.62), (1.05, .05), (.34, .8), (.18, .82), (.02, .3), (.0, -.3)], *sorted((s * 1.38, s * 1.46)), .015), c[1]) for s in (-1, 1)] + [(prism([(1.15, -.66), (1.62, -.62), (1.62, -.59), (1.15, -.56)], y - .07, y + .07), HUB) for y in np.linspace(-1.25, 1.25, 7)]
    tool += [(plate([(-.12, -.25), (.06, -.4), (.06, .5), (-.12, .2)], y - .05, y + .05, .012), c[1]) for y in (-.62, -.42, .42, .62)] + [(box(.14, .36, -1.4, 1.4, .8, .86), c[2])]
    heap_ = loft([Plane((0, 0, -.42)) * Polygon((.3, -1.36), (1.1, -1.36), (1.1, 1.36), (.3, 1.36), align=None), Plane((0, 0, .1)) * Polygon((.18, -1.37), (1.0, -1.37), (1.0, 1.37), (.18, 1.37), align=None), Plane((0, 0, .62)) * Polygon((.24, -1.2), (.62, -1.2), (.62, 1.2), (.24, 1.2), align=None), Plane((0, 0, 1.0)) * Polygon((.34, -.6), (.46, -.6), (.46, .6), (.34, .6), align=None)], ruled=True)
    return wheel_loader(tool, {'cargo_0': ([(heap_, CHIPS)], (3.15, 0, .85))})

def chipper_mobile():
    """The forest chipper on its trailer: energy wood goes in at the tail, 'chute' slews and throws chips over the trailer's side."""
    p = FLAME
    body = [(box(-3.6, 3.05, s * .5 - .07, s * .5 + .07, .8, 1.02, .02), FRAME) for s in (-1, 1)] + [(bar((2.9, s * .5, .92), (4.55, s * .06, .72), .13), FRAME) for s in (-1, 1)] + [(box(x - .06, x + .06, -.45, .45, .84, .98), FRAME) for x in (-3.4, -2.2, .4, 1.6, 2.9)]
    body += [(box(4.45, 4.72, -.12, .12, .64, .8, .03), HUB), (rod(4.86, 0, .69, .75, .13, 10), HUB), (rod(3.7, 0, .24, 1.25, .06, 8), HUB), (across(3.7, 0, .15, .15, .1, 10), RUBBER), (tube((3.7, 0, 1.22), (3.9, 0, 1.22), .025, 5), DARK)] + fender(-.35, r=.64) + fender(-1.6, r=.64) + fuel_tank(1.0, 2.2, -1.05, -.6, .42, .86)
    body += [(plate([(.56, 1.02), (3.0, 1.02), (3.0, 2.2), (2.75, 2.5), (.56, 2.5)], -1.05, 1.05, .1), p[0]), (box(.8, 2.6, -.7, .7, 2.46, 2.58, .04), p[2])] + [(box(x, x + .1, -.55, .55, 2.57, 2.605), DARK) for x in np.arange(.95, 1.9, .2)] + [(rod(2.3, -.45, 2.5, 2.85, .11, 10), FRAME), (rod(2.3, -.45, 2.8, 3.2, .06, 8), HUB), (tube((2.3, -.45, 3.17), (2.45, -.45, 3.3), .06, 8), HUB)]
    for s in (-1, 1):
        body += grille(1.75, 2.75, s * 1.05, s, 1.42, 2.05, 6) + [(box(.75, 1.6, *sorted((s * 1.03, s * 1.08)), 1.3, 2.3, .012), p[0]), (box(1.42, 1.54, *sorted((s * 1.06, s * 1.11)), 1.75, 1.82), DARK), (box(.6, 2.96, *sorted((s * 1.03, s * 1.065)), 1.1, 1.24), p[1])]
        body += [(box(3.0, 3.03, s * .8 - .1, s * .8 + .1, 1.2, 1.3), '#ffc107')]
    # Rotor housing with its bolted hatch, control box and service step.
    body += [(plate([(-1.7, 1.02), (.5, 1.02), (.5, 2.72), (-.85, 2.72), (-1.45, 2.5), (-1.7, 2.1)], -.92, .92, .07), p[1]), (box(-1.76, -1.64, -.72, .72, 1.28, 2.3, .03), FRAME), (box(-1.79, -1.7, -.62, .62, 1.36, 2.22), DARK), (rod(-.25, 0, 2.68, 2.93, .44, 14), FRAME)] + [(box(*sorted((-.25 + .5 * math.cos(t) - .05, -.25 + .5 * math.cos(t) + .05)), .5 * math.sin(t) - .05, .5 * math.sin(t) + .05, 2.68, 2.8), HUB) for t in np.arange(8) * math.pi / 4]
    for s in (-1, 1): body += [(across(-.65, s * .93, 1.85, .52, .08, 14), p[0]), (across(-.65, s * .98, 1.85, .2, .1, 10), FRAME), (across(-.65, s * 1.04, 1.85, .08, .06, 6), HUB)] + [(box(.12, .4, *sorted((s * .9, s * .97)), 1.2, 1.36), '#ffc107')] + ladder(.1, s * .92, s, .55, 1.05, .45, 2)
    body += [(box(-1.35, -1.0, .9, 1.12, 2.0, 2.5, .03), '#dbdbdb'), (box(-1.29, -1.06, 1.11, 1.135, 2.25, 2.42), DARK)] + [(box(-1.28 + i * .08, -1.24 + i * .08, 1.11, 1.14, 2.08, 2.14), ('#e53935', '#43a047', '#ffc107')[i]) for i in range(3)]
    # Infeed table with a chain floor and ribbed wings.
    body += [(box(-4.9, -1.7, -.74, .74, 1.1, 1.24, .02), FRAME)] + [(box(-4.85, -1.75, y - .03, y + .03, 1.24, 1.28), DARK) for y in (-.4, 0, .4)] + [(box(-4.8 + i * .36, -4.74 + i * .36, -.6, .6, 1.26, 1.32), HUB) for i in range(9)] + [(across(-4.86, 0, 1.17, .13, 1.4, 10), HUB)]
    for s in (-1, 1): body += [(loft_box((-4.9, -1.75, *sorted((s * .7, s * .77)), 1.12), (-4.8, -1.75, *sorted((s * .92, s * .99)), 1.9)), p[0])] + [(bar((x, s * .8, 1.15), (x, s * 1.02, 1.9), .07), p[1]) for x in (-4.6, -3.7, -2.8, -1.95)] + [(tube((-4.82, s * .96, 1.92), (-1.75, s * .96, 1.92), .04, 6), p[2])] + ram((-3.2, s * .48, .9), (-4.3, s * .55, 1.12), .05) + [(box(-4.98, -4.9, s * .6 - .13, s * .6 + .13, .92, 1.04), RED)]
    roller = lambda r: [(across(0, 0, 0, r, 1.24, 10), FRAME)] + [(plate([(r * .9, -.035), (r * 1.3, 0), (r * .9, .035)], -.6, .6, 0).rotate(Axis.Y, a), HUB) for a in np.arange(0, 360, 45)]
    nodes = {'body': body} | axle('wheel_0', -.35) | axle('wheel_1', -1.6) | {'roller': (roller(.24), (-1.92, 0, 1.98))}
    nodes['chute'] = ([(rod(0, 0, 0, .14, .42, 14), HUB), (rod(0, 0, .1, .34, .33, 12), FRAME), (box(-.23, .23, -.2, .22, .3, 1.7, .03), p[0]), (limb([(0, 0), (.45, .55), (1.05, .85), (2.1, .82)], [.2, .2, .18, .15], .42, 0, .03).rotate(Axis.Z, 90).moved(Pos(0, 0, 1.6)), p[0]), (bar((0, 2.05, 2.5), (0, 2.6, 2.28), .4, .06), p[1])] + [(box(-.26, .26, -.23, .25, z, z + .07), p[1]) for z in (.7, 1.3)] + [(tube((0, .3, 1.0), (0, 1.0, 2.2), .05, 8), HUB), (tube((0, 1.7, 2.62), (0, 2.35, 2.5), .03, 6), HUB)], (-.25, 0, 2.9))
    nodes['spray'] = (crumbs((0, 2.68, 2.0), (0, .1, -.3), 5, .15), (-.25, 0, 2.9))
    return nodes | {f'cargo_{k}': (timber(3.4, .15, 'x', k), (-3.5 + .15 * (k % 2), -.34 + .34 * k, 1.47)) for k in range(3)}

def weighbridge():
    """Where every load is received: the measuring gantry over the whole lane at its entrance, so that cranes work free of it, and the clerk's hut on the verge; 'light_red' and 'light_green' switch."""
    arch, wide, verge = -8.5, 1.9, 1.95  # a rig swings out by 2.4 m where it turns in
    body = [(box(-8, 8, -1.7, 1.7, .05, .3), FRAME), (ring([(-1.9, .02), (1.9, .02), (1.9, .2), (-1.9, .2)], -8.1, 8.1), CONCRETE)] + [(prism([(s * 7.99, .04), (s * 9.8, .04), (s * 7.99, .29)] if s > 0 else [(-9.8, .04), (-7.99, .04), (-7.99, .29)], -1.7, 1.7), CONCRETE) for s in (-1, 1)] + [(box(x + .06, x + 1.94, s * .84 - .74, s * .84 + .74, .29, .335, .012), HUB) for x in np.arange(-8, 8, 2) for s in (-1, 1)]
    body += [(box(-8, 8, *sorted((s * 1.72, s * 1.9)), .2, .345), '#ffb300') for s in (-1, 1)]
    for s in (-1, 1): body += [(q.moved(Pos(arch, s * wide, 0)), c) for q, c in [(box(-.2, .2, s * 2.35 - .18, s * 2.35 + .18, .3, 5.0, .03), FRAME), (box(-.4, .4, s * 2.35 - .4, s * 2.35 + .4, .05, .32, .04), CONCRETE)] + [(box(-.14, .14, s * 2.13 - .07, s * 2.13 + .05, z, z + .32, .02), DARK) for z in (1.2, 2.2, 3.2, 4.2)] + [(box(-.09, .09, *sorted((s * 2.03, s * 2.08)), z + .06, z + .26), '#4fc3f7') for z in (1.2, 2.2, 3.2, 4.2)] + [(bar((0, s * 2.3, 4.4), (0, s * 1.6, 5.0), .12), FRAME)]]
    body += [(q.moved(Pos(arch, 0, 0)), c) for q, c in [(box(-.26, .26, -4.5, 4.5, 4.95, 5.3, .03), FRAME), (box(-.32, .32, -1.3, 1.3, 5.02, 5.62, .03), DARK)] + [(box(*sorted((s * .3, s * .335)), y - .16, y + .16, 5.14, 5.5), '#ffc107') for s in (-1, 1) for y in (-.9, -.45, 0, .45, .9)]]
    body += [(q.moved(Pos(0, verge, 0)), c) for q, c in [(box(-1.7, 1.7, 3.1, 5.9, .02, .3), CONCRETE), (box(-1.6, 1.6, 3.2, 5.8, .28, 3.0), '#e67b56'), (box(-1.66, 1.66, 3.14, 5.86, .3, .75), '#c75f3d'), (box(-1.95, 1.95, 2.8, 6.15, 2.95, 3.15, .03), WHITE), *flat_roof(-1.85, 1.85, 2.9, 6.05, 3.13, 3.28)] + glazing(('y', 1), 5.8, -.9, .9, 1.2, 2.5, 2, False) + [(wall(side, at, u - .12, u + .12, .75, 2.95, .05), '#c75f3d') for side, at, us in ((('y', 1), 5.8, (-1.45, 1.45)), (('y', -1), 3.2, (-1.45, 1.5)), (('x', 1), 1.6, (3.35, 5.65)), (('x', -1), -1.6, (3.35, 5.65))) for u in us] + [(wall(('y', -1), 3.2, .95, 1.2, 2.62, 2.74, .2), '#ffb300')] + glazing(('y', -1), 3.2, -1.25, .5, 1.2, 2.5, 2, False) + [(wall(('y', -1), 3.2, .7, 1.45, .28, 2.5, .08), WHITE), (wall(('y', -1), 3.2, .78, 1.37, .3, 2.42, .12), '#8c6a48'), (wall(('y', -1), 3.2, .9, 1.25, 1.5, 2.2, .15), GLASS), (wall(('y', -1), 3.2, .82, .9, 1.25, 1.32, .2), DARK)] + glazing(('x', 1), 1.6, 3.8, 5.2, 1.2, 2.5, 2, False) + glazing(('x', -1), -1.6, 3.8, 5.2, 1.2, 2.5, 2, False) + [(box(-1.0, -.4, 5.0, 5.5, 3.3, 3.62, .03), HUB), (box(.7, 1.45, 2.75, 3.15, .02, .2), CONCRETE), (rod(1.45, 5.7, .3, 3.0, .05, 6), HUB)]]
    body += [(rod(11.4, 4.2, .05, 3.3, .07, 8), FRAME), (box(11.24, 11.52, 4.04, 4.36, 2.4, 3.3, .03), DARK)] + [(box(11.08, 11.28, 4.08, 4.32, z, z + .04), DARK) for z in (2.78, 3.2)]
    disc = lambda c: [(Rot(0, 90, 0) * Cylinder(.13, .36, 12), c)]  # seen from both sides
    return {'body': body, 'light_red': (disc(RED), (11.38, 4.2, 3.05)), 'light_green': (disc('#43a047'), (11.38, 4.2, 2.63))}

def log_deck():
    """The infeed deck of a mill: crane or loader lays the logs across its chains, they walk along +X to the machine; a node a log."""
    p = LEAF; z = lambda x: 1.15 + .12 * (x + 3.5); body = []
    for y in (-2, 0, 2):
        body += [(limb([(-3.65, z(-3.65) - .22), (3.65, z(3.65) - .22)], [.2, .2], .2, y, .02), p[0]), (bar((-3.6, y, z(-3.6) + .0), (3.6, y, z(3.6) + .0), .11, .07), DARK)] + [(prism([(x - .1, z(x) + .02), (x + .06, z(x) + .02), (x + .02, z(x) + .17), (x - .04, z(x) + .17)], y - .05, y + .05), HUB) for x in np.arange(-3.3, 3.5, .82)]
        body += [(across(x, y, z(x) - .13, .2, .15, 10), HUB) for x in (-3.68, 3.68)] + [(limb([(-3.6, z(-3.6) - .1), (-3.95, z(-3.6) + .5), (-4.15, z(-3.6) + 1.1)], [.1, .09, .05], .14, y, .015), '#ffb300')]
        for x in (-3.1, 0, 3.1): body += [(box(x - .11, x + .11, y - .11, y + .11, .1, z(x) - .35, .02), p[1]), (box(x - .24, x + .24, y - .24, y + .24, .04, .12), FRAME)]
        for a, b in ((-3.1, 0), (0, 3.1)): body += [(bar((a, y, .3), (b, y, z(b) - .5), .09), p[1])]
    body += [(box(x - .07, x + .07, -2, 2, .5, .68), p[1]) for x in (-3.1, 0, 3.1)] + [(tube((3.68, -2.15, z(3.68) - .13), (3.68, 2.75, z(3.68) - .13), .06, 8), HUB), (box(3.4, 3.96, 2.35, 2.75, z(3.68) - .45, z(3.68) + .15, .05), SKY[1])] + motor(3.68, 3.15, z(3.68) - .13, .24, .7, 'y')
    # Walkway along the deck.
    body += [(box(-3.7, 3.7, -3.55, -2.75, .78, .86), HUB)] + [(box(x - .05, x + .05, y - .05, y + .05, .04, .8), FRAME) for x in (-3.6, 0, 3.6) for y in (-3.5, -2.8)] + [(q, '#ffb300') for q in [tube((-3.65, -3.5, h), (3.65, -3.5, h), .03, 6) for h in (1.35, 1.85)] + [tube((x, -3.5, .8), (x, -3.5, 1.86), .03, 6) for x in np.linspace(-3.65, 3.65, 5)]] + [(box(3.72 + i * .22, 3.96 + i * .22, -3.5, -2.8, .62 - i * .24, .68 - i * .24), HUB) for i in range(3)] + [(bar((3.62, y, .8), (4.32, y, .04), .05, .12), FRAME) for y in (-3.48, -2.82)]
    return {'body': body} | {f'cargo_{k}': (timber(5.0, .24, 'y', k), (2.9 - k * .82, .12 * (k % 3 - 1), z(2.9 - k * .82) + .29)) for k in range(8)}
def debarker():
    """The debarking drum: logs tumble through along Y while 'drum' turns; bark falls on the belt below."""
    r, L, c, p, g = 1.55, 8.0, 3.0, SKY, LEAF; rot = Rot(90, 0, 0); hoop = lambda y, a, w, n=20: Pos(0, y, 0) * rot * (Cylinder(r + a, w, n) - Cylinder(r - .02, 1, n))
    drum = [(rot * (Cylinder(r, L, 20) - Cylinder(r - .12, L + 1, 20)), '#dbdbdb')] + [(hoop(y, .17, .32), FRAME) for y in (-2.7, 2.7)] + [(hoop(y, .1, .12), HUB) for y in (-3.92, -1.3, 1.3, 3.92)] + [(hoop(0, .13, .26), '#ff8f00')]
    for i in range(20): t = math.pi * i / 10; drum.append((bar(((r + .1) * math.cos(t), -.11, (r + .1) * math.sin(t)), ((r + .1) * math.cos(t), .11, (r + .1) * math.sin(t)), .14, .16), '#ffb300'))
    for i in range(10): t = math.pi * (i + .25) / 5; q = lambda y: ((r + .01) * math.cos(t), y, (r + .01) * math.sin(t)); drum += [(bar(q(a), q(b), .07, .07), HUB) for a, b in ((-3.8, -2.9), (-2.5, -.25), (.25, 2.5), (2.9, 3.8))]
    body = [(box(-2.1, 2.1, y - .5, y + .5, .03, .7, .05), CONCRETE) for y in (-2.7, 2.7)]
    for s in (-1, 1):
        for y in (-2.7, 2.7): body += [(across(s * 1.05, y, 1.34, .3, .36, 12), HUB), (across(s * 1.05, y, 1.34, .1, .8, 8), IRON)] + [(plate([(s * 1.05 - .32, .7), (s * 1.05 + .32, .7), (s * 1.05 + .14, 1.48), (s * 1.05 - .14, 1.48)], y + t * .3 - .05, y + t * .3 + .05, .012), p[0]) for t in (-1, 1)]
    body += [(box(1.75, 3.0, -.7, .7, .03, .5, .04), CONCRETE), (box(1.7, 2.2, -.36, .36, .5, 1.95, .05), p[1]), (across(1.86, 0, 1.75, .3, .3, 12), '#ff8f00')] + motor(2.65, 0, .92, .36, 1.0, 'y')
    # Fixed hoods at both ends, each on its own frame.
    for s in (-1, 1):
        y = s * 4.18; body += [(plate([(-1.75, c - .55), (1.75, c - .55), (1.95, c + .6), (1.3, c + 1.75), (-1.3, c + 1.75), (-1.95, c + .6)] if s < 0 else [(-1.95, c + .1), (1.95, c + .1), (1.95, c + .6), (1.3, c + 1.75), (-1.3, c + 1.75), (-1.95, c + .6)], y - .11, y + .11, .03), p[0])] + [(box(t * 1.78 - .09, t * 1.78 + .09, y - .09, y + .09, .03, c + .4), FRAME) for t in (-1, 1)] + [(box(t * 1.78 - .2, t * 1.78 + .2, y - .2, y + .2, .03, .12), FRAME) for t in (-1, 1)] + [(box(-1.2, 1.2, y + s * .1 - .03, y + s * .1 + .03, c + .8, c + 1.05), p[2])]
        far, a, b = (11.0, 1.84, 1.84) if s < 0 else (6.4, 1.6, 1.85)  # heights of the trough floor at its far end and at the drum
        body += [(bar((0, s * far, a), (0, s * 3.85, b), 1.9, .12), HUB)] + [(tube((-.92, s * v, a + (b - a) * (far - v) / (far - 3.85) + .08), (.92, s * v, a + (b - a) * (far - v) / (far - 3.85) + .08), .08, 8), IRON) for v in np.arange(5.0, far, .75)]
        for t in (-1, 1):  # the wall towards the log deck is only a sill, so logs roll over it
            h = .1 if s < 0 and t < 0 else .7
            body += [(bar((t * 1.0, s * far, a + h / 2 - .02), (t * 1.0, s * 4.32, b + h / 2 - .02), .1, h), g[0]), (bar((t * 1.0, s * far, a + h), (t * 1.0, s * 4.32, b + h), .16, .08), g[2])]
            body += [(box(t * .9 - .08, t * .9 + .08, s * v - .08, s * v + .08, .03, a + (b - a) * (far - v) / (far - 3.85) - .04), FRAME) for v in ((6.0, 8.2, 10.6) if s < 0 else (6.0,))]
        body += [(box(-.9, .9, s * v - .05, s * v + .05, .9, 1.02), FRAME) for v in ((6.0, 8.2, 10.6) if s < 0 else (6.0,))]
    # The bark belt.
    body += [(bar((-.5, 0, .62), (-4.7, 0, 2.05), .8, .08), DARK)] + [(bar((-.5, t * .46, .66), (-4.7, t * .46, 2.09), .08, .26), g[0]) for t in (-1, 1)] + [(across(-4.72, 0, 2.05, .15, 1.0, 10), HUB)] + [(bar((-3.7, t * .75, .03), (-3.7, t * .46, 1.65), .1), FRAME) for t in (-1, 1)] + [(box(-3.74, -3.66, -.62, .62, .8, .9), FRAME)]
    logs = {f'cargo_{k}': (timber(5.0, .22, 'y', k), (-.5 + .5 * k, -7.9, 2.2)) for k in range(3)}
    return {'body': body, 'drum': (drum, (0, 0, c)), 'belt': crumbs((-.9, 0, .96), (-.9, 0, .307), 4, .24, LARCH_DARK), 'bare': ([(Rot(0, 0, 90) * q, col) for q, col in bare_log(5.0, .22)], (0, 0, 1.85)), 'bark': [(q, BARK) for q in round_heap(1.6, 1.6, -5.5, 0, 10)]} | logs
def chipper_station():
    """The stationary chipper: logs in along +X, 'flywheel' turns, the belt throws chips on the heap; 'chips' is the stock."""
    p, g = SKY, LEAF
    body = [(box(-2.0, 2.4, -2.2, 2.1, .03, .5, .05), CONCRETE), (plate([(-1.45, .5), (1.45, .5), (1.6, 1.4), (1.45, 2.5), (.8, 3.2), (-.5, 3.3), (-1.3, 2.9), (-1.6, 2.0)], -.8, .8, .08), p[0]), (plate([(-1.0, .9), (1.0, .9), (1.15, 1.9), (.6, 2.7), (-.6, 2.7), (-1.15, 1.9)], -.86, -.76, .02), p[1])] + [(across(1.02 * math.cos(t), -.86, 1.82 + .85 * math.sin(t), .055, .1, 6), HUB) for t in np.arange(8) * math.pi / 4 + .3]
    body += [(box(-.35, .35, -.5, .5, 3.15, 3.4, .04), FRAME), (across(0, -.92, 1.85, .28, .22, 12), FRAME), (across(0, -1.04, 1.85, .1, .1, 8), HUB)] + motor(.2, -1.5, .98, .42, 1.3) + [(box(1.05, 1.35, -1.75, -.5, .5, 2.1, .04), '#ffb300')]
    # Infeed trough with driven rollers and a feed hood.
    body += [(box(-6.2, -1.5, -.6, .6, 1.62, 1.74), FRAME)] + [(box(-6.2, -1.5, *sorted((s * .62, s * .7)), 1.6, 2.4, .02), g[0]) for s in (-1, 1)] + [(tube((-6.2, s * .66, 2.42), (-1.5, s * .66, 2.42), .06, 6), g[2]) for s in (-1, 1)] + [(box(x - .05, x + .05, *sorted((s * .69, s * .77)), 1.6, 2.38), g[1]) for x in (-5.9, -4.7, -3.5, -2.3) for s in (-1, 1)] + [(across(-5.95 + i * .56, 0, 1.86, .12, 1.18, 8), HUB) for i in range(8)]
    body += [(box(x - .09, x + .09, *sorted((s * .47, s * .63)), .05, 1.62), FRAME) for x in (-5.7, -3.6) for s in (-1, 1)] + [(box(x - .2, x + .2, *sorted((s * .38, s * .74)), .03, .1), FRAME) for x in (-5.7, -3.6) for s in (-1, 1)] + [(bar((-5.7, s * .55, .3), (-3.6, s * .55, 1.5), .08), FRAME) for s in (-1, 1)] + [(box(-2.1, -1.4, -.74, .74, 2.35, 3.0, .05), p[1])] + [(box(-2.13, -2.07, y - .05, y + .05, 1.95, 2.4), DARK) for y in (-.45, -.22, 0, .22, .45)] + motor(-4.65, 1.15, 1.75, .2, .6, 'y')
    # Trussed chip belt.
    a, b = np.array([1.1, .85]), np.array([7.0, 5.4]); at = lambda k, u=0: tuple(a + (b - a) * k + np.array([-.61, .79]) * u)
    lift = lambda k, s, u: (at(k, u)[0], s * .5, at(k, u)[1])
    body += [(bar((a[0], 0, a[1]), (b[0], 0, b[1]), .8, .09), DARK)] + [(bar(lift(0, s, u), lift(1, s, u), .08, .1), g[0]) for s in (-1, 1) for u in (-.24, .24)] + [(bar(lift(k / 8, s, -.24 if k % 2 else .24), lift((k + 1) / 8, s, .24 if k % 2 else -.24), .05), g[1]) for s in (-1, 1) for k in range(8)] + [(across(b[0], 0, b[1], .24, .9, 12), HUB)]
    body += [(bar((4.9, s * 1.0, .03), (4.9, s * .5, 3.55), .15), FRAME) for s in (-1, 1)] + [(bar((4.9, -.86, 1.0), (4.9, .72, 2.0), .08), FRAME), (box(4.83, 4.97, -.72, .72, 1.95, 2.07), FRAME)] + [(box(4.65, 5.15, s * 1.0 - .22, s * 1.0 + .22, .02, .12), CONCRETE) for s in (-1, 1)] + motor(6.6, .95, 5.35, .18, .5, 'y') + [(box(6.35, 6.85, .46, 1.2, 5.04, 5.12), FRAME)] + [(plate([(6.75, 5.0), (7.5, 5.0), (7.5, 5.75), (7.2, 6.0), (6.75, 6.0)], -.58, .58, .05), p[0])] + [(box(1.0, 1.5, .5, 1.5, .5, 1.9, .03), '#dbdbdb'), (box(1.48, 1.52, .6, 1.4, .7, 1.75), HUB), (box(1.5, 1.54, 1.2, 1.3, 1.3, 1.45), '#e53935')]
    fly = [(across(0, 0, 0, 1.0, .24, 20), FRAME), (across(0, .08, 0, .82, .14, 20), '#ffb300'), (across(0, .14, 0, .66, .08, 20), FRAME), (across(0, .2, 0, .24, .16, 10), HUB)] + [(bar((.2 * math.cos(t), .17, .2 * math.sin(t)), (.74 * math.cos(t), .17, .74 * math.sin(t)), .12, .1), '#ffb300') for t in np.arange(6) * math.pi / 3]
    return {'body': body, 'flywheel': (fly, (0, .98, 1.85)), 'chips': [(q, CHIPS) for q in round_heap(3.3, 4.3, 8.4, 0, 14)], 'belt': crumbs((1.6, 0, 1.36), (.74, 0, .571), 7, .2), 'spray': crumbs((7.55, 0, 5.3), (.17, 0, -.26), 4, .18), 'cargo_0': (bare_log(5.0, .22), (-3.95, 0, 2.2))}
def saw_line():
    """The band-saw line: 'carriage' runs the log through the blade between 'wheel_top' and 'wheel_bottom', boards leave on the rollers."""
    g, by, wr, wz = LEAF, -.2, .56, (3.4, .72)  # the cut lies in the plane y = by, the log passes between the two wheels
    body = [(box(-7.5, 7.5, -1.6, 2.6, .02, .14), CONCRETE)] + [(box(-7.4, 7.4, -1.06, -.32, .13, .54, .04), CONCRETE)] + [(box(-7.2, 7.2, y - .05, y + .05, .62, .72), HUB) for y in (-.88, -.48)] + [(box(x - .07, x + .07, -1.02, -.36, .53, .63), FRAME) for x in np.arange(-7, 7.1, 1)] + [(box(x - .1, x + .1, -1.0, -.38, .53, 1.05, .03), '#ffb300') for x in (-7.25, 7.25)] + [(box(-7.4, -7.3, -.9, -.5, .14, .4), '#ffb300'), (box(-1.2, .9, -3.7, -1.5, .02, .13), CONCRETE)] + [q for x in (-6.2, -4.4, -2.6) for q in ((bar((x, -.25, 1.2), (x, 1.7, 1.86), .14, .16), g[0]), (bar((x, -.25, 1.29), (x, 1.7, 1.95), .07, .05), DARK), (box(x - .07, x + .07, 1.45, 1.59, .12, 1.76), g[1]), (box(x - .06, x + .06, .3, .42, .12, 1.36), g[1]))]
    # The band runs over two wheels whose axles lie along the track: one strand cuts, the other climbs back beyond the boards.
    body += [(plate([(-.55, .14), (.55, .14), (.5, 4.3), (.35, 4.5), (-.35, 4.5), (-.5, 4.3)], 1.05, 1.75, .06), g[0]), (box(-.95, .95, .95, 1.85, .13, .45, .05), g[1]), (box(-.36, .36, 1.73, 1.79, 1.2, 3.4, .015), g[2])] + [(tube((.13, by + wr, z), (.21, by + wr, z), wr + .12, 20), g[1]) for z in wz] + [(box(.12, .36, by + wr - .14, 1.1, z - .14, z + .14, .02), FRAME) for z in wz]
    body += [(box(-.1, .1, y - .012, y + .012, wz[1], wz[0]), '#eceff1') for y in (by, by + 2 * wr)] + [(box(-.15, .11, by - .07, by + .07, z, z + .2, .02), '#ffb300') for z in (1.06, 2.34)] + [(box(.1, .26, by - .05, 1.1, z + .02, z + .18, .02), g[0]) for z in (1.06, 2.34)] + motor(1.05, 2.1, .62, .34, .9, 'y') + [(box(.5, 1.25, 1.53, 1.67, .3, 1.35, .03), '#ffb300')]
    # Sawdust pipe, operator's booth, switchboard.
    body += [(q, HUB) for q in (tube((0, 1.65, .5), (0, 2.2, .6), .17, 10), tube((0, 2.2, .52), (0, 2.2, 4.6), .17, 10), tube((0, 2.2, 4.5), (0, 3.1, 5.0), .17, 10))] + [(q, c) for q, c in cabin(-.9, .6, -3.5, -2.2, .14, 2.4, (WHITE, '#dbdbdb', SKY[0]), .06, .9)] + [(box(2.2, 3.0, 1.9, 2.4, .14, 2.0, .03), '#dbdbdb'), (box(2.28, 2.92, 1.88, 1.91, .3, 1.85), HUB), (box(2.8, 2.86, 1.85, 1.9, 1.0, 1.15), DARK), (box(2.4, 2.55, 1.86, 1.9, 1.5, 1.65), '#ffc107')]
    # Roller table for the boards.
    body += [(limb([(1.4, .86), (7.3, .86)], [.11, .11], .12, y, .015), g[0]) for y in (-.12, 1.08)] + [(across(1.7 + i * .6, .48, .96, .1, 1.1, 8), HUB) for i in range(10)] + [(box(x - .08, x + .08, y - .08, y + .08, .12, .8), g[1]) for x in (1.7, 4.3, 7) for y in (-.12, 1.08)] + [(box(x - .05, x + .05, -.12, 1.08, .3, .4), g[1]) for x in (1.7, 4.3, 7)] + [(box(7.25, 7.35, -.14, 1.1, .85, 1.35, .02), '#ffb300')] + motor(4.3, 1.5, .62, .17, .5, 'y')
    wheel = [((across(0, 0, 0, wr, .16, 20) - across(0, 0, 0, wr - .11, .4, 20)), HUB), (across(0, 0, 0, .15, .26, 10), RED), (across(0, .05, 0, wr - .06, .04, 20), FRAME)] + [(bar((.1 * math.cos(t), -.03, .1 * math.sin(t)), ((wr - .08) * math.cos(t), -.03, (wr - .08) * math.sin(t)), .11, .08), HUB) for t in np.arange(5) * 2 * math.pi / 5]
    wheel = [(q.rotate(Axis.Z, 90), c) for q, c in wheel]
    teeth = [q for k in range(13) for q in ((prism([(-.095, .8 + k * .2), (-.095, .92 + k * .2), (-.16, .8 + k * .2)], by - .014, by + .014), '#b0b0b0'), (box(-.095, .095, by - .016, by + .016, .84 + k * .2, .88 + k * .2), HUB))]
    carriage = [(box(-2.5, 2.5, -1.0, -.34, -.1, .08, .02), FRAME), (box(-2.5, 2.5, -1.2, -1.02, -.05, .3, .02), g[1])]
    knees = [(plate([(x - .12, .05), (x + .12, .05), (x + .09, 1.15), (x - .09, 1.15)], -1.2, -1.0, .015), g[0]) for x in (-1.9, 0, 1.9)]
    carriage += [(box(x - .09, x + .09, -1.05, -.32, .07, .22, .02), '#ffb300') for x in (-1.9, 0, 1.9)]
    knees += [q for x in (-1.9, 0, 1.9) for q in ((bar((x, -1.05, 1.1), (x, -.7, .9), .09), '#ffb300'), (box(x - .07, x + .07, -1.38, -1.18, .5, .8, .02), FRAME))]
    carriage += [(across(x, y, -.23, .13, .1, 10), HUB) for x in (-2, 2) for y in (-.88, -.48)] + [(tube((-2.4, -1.28, .15), (2.4, -1.28, .15), .04, 6), '#dbdbdb')]
    # The log comes apart along animate_models.CUTS: 'cant_k' is what is left after cut k, 'board_k' the piece it takes off, laid on
    # its bark side. Together they are the log before the cut; 'kerf' is the open cut behind the blade. At rest only the log shows.
    cuts = (.38, *animate_models.CUTS); at = (-4.4, -.45, 1.68)
    def piece(a, b): return [(p, c) for q, c in timber(5.0, .38) if (p := q & box(-3, 3, a, b, -1, 1)) and p.volume > 1e-6] + [(box(-2.5, 2.5, c - .012, c + .012, -math.sqrt(.36 ** 2 - c * c), math.sqrt(.36 ** 2 - c * c)), CUT) for c in (a, b) if abs(c) < .36]
    boards, z = {}, 1.07
    for k, (b, a) in enumerate(zip(cuts, cuts[1:])): boards[f'board_{k}'] = ([(Rot(-90, 0, 0) * Pos(0, -(a + b) / 2, 0) * q, c) for q, c in piece(a, b)], (4.6, .48, z + (b - a) / 2)); z += b - a
    return {'body': body, 'wheel_top': (wheel, (0, by + wr, wz[0])), 'wheel_bottom': (wheel, (0, by + wr, wz[1])), 'blade': (teeth, (0, 0, 0)), 'spray': (crumbs((.06, by + .03, 1.3), (.09, .05, -.14), 5, .07), (0, 0, 0)),
            'carriage': (carriage, (-4.4, 0, 1.08)), 'knees': (knees, (-4.4, 0, 1.08)), 'cargo_0': (timber(5.0, .38), at), 'kerf': ([(box(-1, 0, -.013, .013, -1, 1), '#4e342e')], (at[0] + 2.525, by, at[2]))} | {f'cant_{k}': (piece(-.38, c), at) for k, c in enumerate(cuts[1:])} | boards

def forklift(clamp=False):
    """The yard forklift: 'mast' tilts about Y, 'forks' slide up; with a roll clamp for paper."""
    p = SKY if clamp else ('#ff8f00', '#ef6c00', '#ffb300'); r = .36
    arch = lambda x: across(x, 0, r, .44, 2, 12)
    shell = plate([(-1.3, .34), (.78, .34), (.78, .78), (.55, .98), (-.3, .98), (-.38, 1.2), (-1.3, 1.2)], -.56, .56, .04)
    weight = extrude(Plane((0, 0, .3)) * Polygon((-1.05, -.57), (-1.05, .57), (-1.4, .57), (-1.58, .36), (-1.58, -.36), (-1.4, -.57), align=None), .88)
    body = [(shell - arch(.45) - arch(-1.0), p[0]), (chamfer(weight.faces().filter_by(Axis.Z).edges(), .05) - arch(-1.0), FRAME), (box(-.95, .65, -.4, .4, .3, .5), IRON), (box(-1.2, -.45, -.42, .42, 1.18, 1.26, .03), p[1])] + stripes(-1.58, -.3, .3, .5, .64, -1, 4) + [(box(-1.6, -1.55, s * .3 - .05, s * .3 + .05, .85, .97), RED) for s in (-1, 1)] + [(box(-1.6, -1.55, -.16, .16, .82, 1.0), DARK)]
    body += [(box(-.38, .1, -.27, .27, .97, 1.1, .035), DARK), (plate([(-.42, 1.05), (-.28, 1.05), (-.4, 1.62), (-.52, 1.62)], -.26, .26, .03), DARK), (tube((.62, 0, .95), (.38, 0, 1.36), .04, 6), DARK), (Pos(.37, 0, 1.38) * Rot(0, -30, 0) * (Cylinder(.18, .035, 12) - Cylinder(.14, 1, 12)), DARK), (Pos(.37, 0, 1.38) * Rot(0, -30, 0) * Box(.04, .3, .03), DARK), (box(.45, .72, -.45, .45, .93, 1.06, .03), p[1])] + [(tube((.52, y, 1.0), (.45, y, 1.24), .015, 5), HUB) for y in (-.32, -.25, -.18)]
    if clamp: body += [(box(-1.1, -.55, -.35, .35, 1.25, 1.32, .02), '#43a047')]
    else: body += [(across(-1.0, 0, 1.44, .16, .8, 10), '#dbdbdb'), (across(-1.0, -.44, 1.44, .07, .1, 8), HUB)] + [(box(-1.05, -.95, y - .03, y + .03, 1.24, 1.61), FRAME) for y in (-.2, .2)]
    for s in (-1, 1):
        body += [(bar((.62, s * .49, .92), (.34, s * .46, 2.16), .07), DARK), (bar((-1.18, s * .49, 1.15), (-.95, s * .46, 2.16), .07), DARK), (box(-.98, .4, s * .47 - .035, s * .47 + .035, 2.12, 2.2), DARK), (box(-.3, .3, *sorted((s * .5, s * .66)), .28, .33), HUB), (box(-.85, -.4, *sorted((s * .54, s * .58)), .6, 1.05, .01), p[1])] + lamp(.42, s * .36, 2.05, 1, .13, .1) + [(q, DARK) for q in pipe([(.42, s * .48, 1.75), (.5, s * .64, 1.8)], .015)] + [(box(.46, .53, *sorted((s * .58, s * .72)), 1.7, 1.9, .015), DARK)]
    body += [(box(x - .025, x + .025, -.46, .46, 2.13, 2.19), DARK) for x in np.linspace(-.93, .36, 7)] + beacon(-.7, .0, 2.2)
    mast = [(box(-.07, .05, s * .38 - .05, s * .38 + .05, -.32, 1.9, .012), FRAME) for s in (-1, 1)] + [(box(-.03, .08, s * .29 - .04, s * .29 + .04, -.3, 1.82, .01), HUB) for s in (-1, 1)] + [(box(-.08, .06, -.42, .42, z, z + .09), FRAME) for z in (-.22, .85, 1.82)] + [(rod(-.0, s * .15, -.2, .95, .045, 8), IRON) for s in (-1, 1)] + [(rod(0, s * .15, .9, 1.75, .025, 6), '#dbdbdb') for s in (-1, 1)] + [(box(.03, .05, s * .07 - .02, s * .07 + .02, -.1, 1.8), DARK) for s in (-1, 1)] + [q for s in (-1, 1) for q in ram((-.62, s * .3, .12), (-.05, s * .3, .4), .035)]
    m0, f0 = (.95, 0, .42), (1.06, 0, .12)
    if clamp:
        forks = [(box(0, .09, -.44, .44, .08, .78, .02), FRAME), (box(.08, .26, -.55, .55, .3, .54, .03), p[1])] + [(limb([(.1, .42), (.6, .42), (1.12, .42)], [.09, .1, .07], .1, s * .72, .015), p[0]) for s in (-1, 1)] + [(tube((.17, s * .5, .42), (.17, s * .77, .42), .06, 8), HUB) for s in (-1, 1)] + [(chamfer(box(.5, 1.3, *sorted((s * .61, s * .67)), .06, .8).edges().filter_by(Axis.Y), .08), DARK) for s in (-1, 1)]
        cargo = roll(.9, 0, .72, .6, 1.3, 'z')
    else:
        forks = [(box(0, .08, -.48, .48, z, z + .1, .015), FRAME) for z in (.05, .5)] + [(box(.0, .05, y - .02, y + .02, .1, 1.05), FRAME) for y in (-.45, -.22, 0, .22, .45)] + [(box(0, .06, -.48, .48, 1.0, 1.06), FRAME)] + [(plate([(.05, .0), (1.2, .0), (1.2, .015), (.3, .055), (.13, .06), (.13, .62), (.05, .62)], s * .27 - .06, s * .27 + .06, 0), '#b4b4b4') for s in (-1, 1)]
        cargo = [(box(.16, 1.14, y - .05, y + .05, .055, .15), LARCH) for y in (-1.0, 0, 1.0)] + [(box(.17 + j * .325 + .01 * (k % 2), .17 + j * .325 + .31, -1.3 + .04 * ((j + k) % 2), 1.3, .15 + k * .16, .295 + k * .16), ('#fec19b', '#ffcc80', '#fba67d')[(j + k) % 3]) for k in range(4) for j in range(3)] + [(box(.14, 1.16, y - .02, y + .02, .15, .8), DARK) for y in (-.8, .8)]
    wheel = lambda s: [(tyre(r, .22, .2, .05, 16), RUBBER), (across(0, 0, 0, .21, .14, 12), '#dbdbdb'), (across(0, s * .08, 0, .1, .08, 8), HUB)]
    return {'body': body, 'mast': (mast, m0), 'forks': (forks, f0), 'cargo_0': (cargo, f0)} | {f'wheel_{n}_' + ('l' if s > 0 else 'r'): (wheel(s), (x, s * .52, r)) for n, x in (('front', .45), ('rear', -1.0)) for s in (-1, 1)}
def semi_paper():
    """The flatbed under paper: sixteen standing rolls, a node a roll."""
    nodes = {k: v for k, v in semi_flat().items() if not k.startswith('cargo')}
    return nodes | {f'cargo_{k:02d}': ([(rod(0, 0, 0, 1.44, .6, 18), WHITE), (rod(0, 0, .6, .84, .605, 18), '#dbdbdb'), (rod(0, 0, .02, 1.46, .36, 10), '#ebebeb'), (rod(0, 0, .03, 1.48, .11, 6), '#a9784f')], (-5.3 + (k // 2) * 1.42, -.61 + 1.22 * (k % 2), 1.36)) for k in range(16)}
def tank_loader():
    """The filling gantry for tank trailers: a stair, a deck at tank height and 'arm' that slews over the manhole."""
    z, o = 3.4, ('#fb8c00', '#ef6c00', '#ffa726'); rail = lambda pts: [(q, '#ffb300') for q in pipe(pts, .03, 6)]
    body = [(box(-2.4, 2.4, -.9, 1.9, .03, .2, .04), CONCRETE)] + [(box(a * 1.9 - .09, a * 1.9 + .09, b - .09, b + .09, .18, z), FRAME) for a in (-1, 1) for b in (-.45, .65)] + [(box(a * 1.9 - .2, a * 1.9 + .2, b - .2, b + .2, .18, .25), FRAME) for a in (-1, 1) for b in (-.45, .65)] + [(box(-2.1, 2.1, -.66, .86, z, z + .06), HUB)] + [(box(-2.12, 2.12, *sorted((q - .04, q + .04)), z - .16, z + .1), FRAME) for q in (-.66, .86)] + [(bar((-1.9, .65, .5), (1.9, .65, z - .2), .08), FRAME), (bar((1.9, .65, .5), (-1.9, .65, z - .2), .08), FRAME)]
    for h in (.6, 1.1): body += rail([(-.5, -.62, z + h), (-2.06, -.62, z + h), (-2.06, .82, z + h), (2.06, .82, z + h)]) + rail([(.1, -.62, z + h), (2.06, -.62, z + h), (2.06, -.56, z + h)])
    body += [q for a, b in ((-2.06, -.62), (-.5, -.62), (.1, -.62), (2.06, -.62), (-2.06, .1), (-2.06, .82), (-.7, .82), (.7, .82), (2.06, .82)) for q in rail([(a, b, z), (a, b, z + 1.12)])]
    for s in (-.6, .22): body += [(bar((2.05, s, z - .02), (4.75, s, .1), .07, .24), FRAME)] + rail([(2.06, s, z + 1.1), (4.7, s, 1.15), (4.7, s, .2)]) + rail([(3.4, s, 1.9), (3.4, s, 2.7)])
    body += [(box(2.2 + i * .3, 2.52 + i * .3, -.57, .19, z - .24 - i * .345, z - .2 - i * .345), HUB) for i in range(9)] + [(box(4.4, 5.1, -.7, .32, .02, .12), CONCRETE)]
    body += [(rod(-1.2, .3, .2, z + 1.4, .13, 12), o[0]), (rod(-1.2, .3, z + 1.3, z + 1.42, .2, 12), HUB)] + [(rod(-1.2, .3, q, q + .08, .2, 12), HUB) for q in (1.2, 2.6)] + [(box(-1.75, .1, 1.05, 1.75, .18, .45, .03), FRAME)] + motor(-1.35, 1.4, .82, .27, .75) + [(across(-.62, 1.4, .82, .3, .3, 14), o[1]), (across(-.62, 1.22, .82, .2, .1, 10), HUB)] + [(q, o[0]) for q in (tube((-.62, 1.2, .82), (-.62, .75, .82), .1, 8), tube((-.62, .75, .82), (-1.2, .3, .82), .1, 8), tube((-.62, 1.4, 1.05), (-.62, 1.4, 1.5), .1, 8))] + [(rod(-.62, .95, .9, 1.2, .03, 6), HUB), (rod(-.62, .95, 1.18, 1.22, .16, 10), RED), (box(1.2, 1.75, 1.3, 1.6, .18, 1.7, .03), '#dbdbdb'), (box(1.28, 1.67, 1.27, 1.31, 1.1, 1.55), DARK), (box(1.34, 1.5, 1.25, 1.28, 1.25, 1.45), '#4fc3f7')]
    boom = [(rod(0, 0, -.5, .0, .09, 10), '#dbdbdb'), (rod(0, 0, -.06, .24, .19, 12), FRAME), (tube((0, 0, .1), (0, -1.45, .3), .09, 10), o[0]), (across(0, -1.5, .3, .15, .3, 10), HUB), (tube((0, -1.5, .3), (0, -2.8, .3), .08, 10), o[0]), (tube((0, -2.8, .38), (0, -2.8, -.72), .08, 10), o[0]), (rod(0, -2.8, .2, .42, .14, 10), HUB), (lathe([(.2, -.95), (.12, -.7)], 12, 0, -2.8)[0], FRAME), (rod(0, -2.8, -1.1, -.94, .09, 10), HUB), (tube((0, .1, .1), (0, .75, .1), .06, 8), HUB), (box(-.16, .16, .7, 1.0, -.06, .26, .03), o[1]), (tube((0, -.1, .16), (0, -.9, .5), .035, 6), HUB), (tube((.0, -2.8, -.4), (.3, -2.8, -.4), .02, 5), DARK)]
    return {'body': body, 'arm': (boom, (-1.2, .3, z + 1.45))}

def tip_pit():
    """Where a tipper empties: a grid over the pit in the lane, wheel guards beside it, and the drive house of the belt that runs underground. X is the way the lorry drives; its tail stands over the grid."""
    body = [(ring([(-2.1, .02), (2.1, .02), (2.1, .12), (-2.1, .12)], -3.2, 3.2), CONCRETE), (box(-2.6, 2.6, -1.6, 1.6, .1, .15), BLACK)]
    body += [(box(x - .05, x + .05, -1.6, 1.6, .13, .24), HUB) for x in np.arange(-2.4, 2.5, .4)] + [(box(-2.6, 2.6, y - .06, y + .06, .13, .25), HUB) for y in (-1.6, -.8, 0, .8, 1.6)]
    for s in (-1, 1): body += [(box(-3.1, 3.1, s * 1.9 - .13, s * 1.9 + .13, .1, .62, .05), '#ffb300')] + [(box(x - .22, x + .22, s * 1.9 - .14, s * 1.9 + .14, .2, .5), DARK) for x in (-2.4, -1.2, 0, 1.2, 2.4)]
    body += [(box(-1.7, 1.7, -5.2, -2.6, .02, .25), CONCRETE), (box(-1.5, 1.5, -5.0, -2.8, .22, 2.5), CLAD), *flat_roof(-1.7, 1.7, -5.2, -2.6, 2.45, 2.65), (box(-1.58, 1.58, -5.08, -2.72, .22, .6), CONCRETE)] + door(('x', 1), 1.5, -4.35, -3.45, 2.1, '#535353') + vent(0, -3.9, 2.65, .5) + ribs(('y', 1), -2.8, -1.4, 1.4, .6, 2.4, .7) + ribs(('y', -1), -5, -1.4, 1.4, .6, 2.4, .7) + ribs(('x', -1), -1.5, -4.9, -2.9, .6, 2.4, .66)
    return {'body': body}

def loading_chute():
    """The covered belt from a bunker to the lorry below: X is the way the lorry drives, the bunker stands 10.4 m to its right."""
    y0, y1, z0, z1 = -10.4, .5, 9.6, 6.6; at = lambda y: z0 + (z1 - z0) * (y - y0) / (y1 - y0)
    band = lambda low, high, a=y0 - .1, b=.8: [(a, at(a) + low), (b, at(b) + low), (b, at(b) + high), (a, at(a) + high)]
    body = [(ring(band(-.78, .78), -.75, .75), PALE), (ring(band(.74, .98, b=.95), -.95, .95), ASPHALT), (ring(band(-.9, -.7, y0 - .06, -.8), -.55, .55), IRON)]
    body += [(ring(band(-.5, -.25, y0 - .06, .77), *sorted((s * .7, s * .8))), '#ffb300') for s in (-1, 1)] + [(ring(band(.0, .5, y0 + .5, .2), *sorted((s * .7, s * .79))), GLASS) for s in (-1, 1)]
    seams = np.linspace(y0 + .5, .2, 10); slant = (z1 - z0) / (y1 - y0)
    for y in seams: body += [(ring([(y - .05, at(y) - .06), (y + .05, at(y) - .06), (y + .05, at(y) + .56), (y - .05, at(y) + .56)], *sorted((s * .7, s * .84))), WHITE) for s in (-1, 1)] + [(ring([(y - .04, at(y) - .76), (y + .04, at(y) - .76), (y + .04, at(y) - .2), (y - .04, at(y) - .2)], *sorted((s * .7, s * .79))), '#bdbdbd') for s in (-1, 1)]
    for y in seams[::2]: body.append((ring([(y - .05, at(y) + .8), (y + .05, at(y) + .8 + .1 * slant), (y + .05, at(y) + 1.04), (y - .05, at(y) + 1.04)], -.98, .98), '#7a766e'))
    body += [(ring(band(q, q + .06, y0 + .45, .25), *sorted((s * .7, s * .83))), WHITE) for s in (-1, 1) for q in (-.04, .48)]
    for s in (-1, 1): body += [(bar((s * 1.7, -3.6, .2), (s * .6, -3.6, at(-3.6) - .8), .34), IRON), (box(s * 1.7 - .45, s * 1.7 + .45, -4.05, -3.15, .02, .4), CONCRETE)]
    w = lambda z: 1.7 - 1.1 * (z - .2) / (at(-3.6) - 1.0); zs = (.7, 2.5, 4.2, 5.7)
    for a, b in zip(zs, zs[1:]): body += [(bar((-w(b), -3.6, b), (w(b), -3.6, b), .2), IRON), (bar((-w(a), -3.6, a), (w(b), -3.6, b), .14), IRON), (bar((w(a), -3.6, a), (-w(b), -3.6, b), .14), IRON)]
    body += [(loft_box((-.42, .42, -.42, .42, 5.3), (-.66, .66, -.66, .66, 6.3)), IRON_LIGHT), (rod(0, 0, 4.75, 5.5, .42, 18), HUB), (rod(0, 0, 4.3, 4.85, .52, 18), '#ffb300')] + [(rod(0, 0, z, z + .07, .5, 18), IRON) for z in (4.95, 5.12, 5.29)] + motor(.95, .1, 6.85, .2, .5) + [(box(.7, 1.25, -.12, .32, 6.5, 6.66), IRON)]
    return {'body': body}

def fire_truck():  # X forward, metres: 9.1 long, 2.6 wide, 3.2 to the top of the light bar
    red, light, dark, white, blind, black = RED, '#ef5350', '#b71c1c', WHITE, '#dbdbdb', BLACK
    L, W, r = 4.5, 1.27, .528
    axles = (-2.34, 2.97)
    arch = [across(x, 0, r, .66, 4, 12) for x in axles]
    def cut(shape):
        for a in arch: shape = shape - a
        return shape
    def side(s, points, d):
        """A flat piece (x, z) lying d proud of the flank."""
        return prism(points, *sorted((s * (W - .05), s * (W + d))))
    rect = lambda x0, x1, z0, z1: [(x0, z0), (x1, z0), (x1, z1), (x0, z1)]
    # Crew cab: a raked nose with cut corners under a lighter roof shell.
    cab = prism([(1.6, .62), (4.38, .62), (4.46, 1.1), (4.46, 1.55), (4.24, 2.7), (1.6, 2.7)], -W, W)
    cab = chamfer([e for e in cab.edges() if e.center().X > 4.3 and abs(abs(e.center().Y) - W) < 1e-6 and e.center().Z > .7], .1)
    body = [(cut(cab), red), (loft_box((1.6, 4.26, -W + .01, W - .01, 2.7), (1.68, 4.02, -W + .14, W - .14, 2.88)), light)]
    nose = lambda z: 4.46 - .22 * (z - 1.55) / 1.15
    pane = lambda w0, w1, z0, z1, t: slab([(nose(z0), -w0, z0), (nose(z0), w0, z0), (nose(z1), w1, z1), (nose(z1), -w1, z1)], t)
    body += [(pane(1.13, 1.08, 1.62, 2.62, .05), black), (pane(1.05, 1.0, 1.7, 2.54, .09), GLASS), (box(4.2, 4.42, -1.08, 1.08, 2.63, 2.7), black)]
    body += [(bar((4.47, y, 1.7), (4.4, y + .55, 1.95), .03), black) for y in (-.8, .15)]
    # Stepped grille and a white bumper that carries the lights.
    body += [(ring([(-.82, 1.46), (-.66, 1.24), (.66, 1.24), (.82, 1.46)], 4.4, 4.49), black), (ring([(-.8, 1.16), (-.74, 1.04), (.74, 1.04), (.8, 1.16)], 4.4, 4.48), black), (box(4.4, 4.52, -.16, .16, 1.28, 1.42), white)]
    body.append((chamfer(box(4.1, 4.55, -W - .015, W + .015, .42, .94).edges().filter_by(Axis.Z).group_by(Axis.X)[-1], .12), white))
    body += [(ring([(-.62, .8), (-.52, .56), (.52, .56), (.62, .8)], 4.4, 4.57), black), (box(4.5, 4.585, -.27, .27, .44, .55), white)]
    for s in (-1, 1):
        lamp = lambda y0, y1, z0, z1, x: box(4.4, x, *sorted((s * y0, s * y1)), z0, z1)
        body += [(lamp(.68, 1.13, .58, .86, 4.565), black), (lamp(.86, 1.1, .62, .82, 4.58), '#fff9c4'), (lamp(.71, .83, .62, .82, 4.58), BRASS)]
        # Doors: framed panes that follow the windscreen pillar, seams, handles, steps.
        front, crew = [(3.3, 1.6), (4.22, 1.6), (4.06, 2.56), (3.3, 2.56)], rect(1.95, 2.85, 1.6, 2.56)
        inner = lambda p, k=.07: [(x + (k if x < min(q[0] for q in p) + .01 else -k), z + (k if z < 2 else -k)) for x, z in p]
        for p in (front, crew): body += [(side(s, p, .015), black), (side(s, inner(p), .035), GLASS)]
        body += [(side(s, rect(x - .012, x + .012, z, 2.64), .012), dark) for x, z in ((3.08, 1.2), (1.82, .75), (4.28, 1.2))]
        body += [(side(s, rect(x, x + .2, 1.48, 1.54), .04), black) for x in (3.32, 1.97)]
        body += [(side(s, rect(1.62, 4.36, 1.22, 1.4), .018), white), (side(s, rect(1.62, 4.36, 1.13, 1.19), .018), '#ffca28')]
        body += [(box(1.75, 2.25, *sorted((s * (W - .3), s * (W + .02))), .42, .5), STEEL)]
        body += [(box(4.12, 4.28, *sorted((s * (W + .12), s * (W + .29))), 1.78, 2.4), black), (box(4.13, 4.27, *sorted((s * (W + .12), s * (W + .29))), 1.5, 1.72), black)]
        body += [(bar((4.2, s * (W - .04), z), (4.2, s * (W + .14), z), .04), black) for z in (2.3, 1.6)]
        for x in axles:  # trims follow the wheel arches, mud flaps hang behind the wheels
            trim = across(x, s * W, r, .74, .1, 12) - across(x, s * W, r, .66, .3, 12) - box(x - 2, x + 2, -W - 1, W + 1, -1, .62)
            body += [(trim, black), (box(x - .76, x - .72, *sorted((s * (W - .34), s * (W - .02))), .2, .62), RUBBER)]
    # Equipment body behind a gap: lockers with roller shutters, a skirt below them.
    body += [(box(-4.3, 4.2, -.52, .52, .46, .92), IRON), (box(1.36, 1.66, -1.05, 1.05, .8, 2.5), black)]
    body.append((cut(chamfer(box(-L, 1.42, -W, W, .94, 2.86).edges().group_by(Axis.Z)[-1], .06)), red))
    for x0, x1 in ((-1.62, 1.42), (-L, -3.06)): body.append((cut(box(x0, x1, -W + .03, W - .03, .5, .95)), red))
    for s in (-1, 1):
        for x0, x1, z0 in ((-4.36, -3.16, 1.02), (-3.04, -1.64, 1.5), (-1.52, -.14, 1.02), (-.02, 1.3, 1.02)):
            body += [(side(s, rect(x0, x1, z0, 2.62), .012), blind), (side(s, rect(x0, x1, z0, z0 + .07), .04), black)]
            body += [(side(s, rect(x0, x1, z, z + .025), .022), STEEL) for z in np.arange(z0 + .2, 2.55, .2)]
        body += [(side(s, rect(-L + .02, -3.1, 1.22, 1.4), .03), white), (side(s, rect(-1.58, 1.4, 1.22, 1.4), .03), white)]
        body += [(side(s, rect(-L + .02, -3.1, 1.13, 1.19), .03), '#ffca28'), (side(s, rect(-1.58, 1.4, 1.13, 1.19), .03), '#ffca28')]
        body += [(side(s, rect(x0, x1, .5, .56), .01), STEEL) for x0, x1 in ((-1.58, 1.38), (-L + .04, -3.1))]
        body += [(box(-L + .1, 1.34, *sorted((s * (W - .12), s * (W - .05))), 2.84, 2.98), STEEL), (side(s, rect(-L + .3, 1.2, 2.69, 2.75), .03), light)]
        body += [(box(-L - .04, -L + .05, *sorted((s * 1.02, s * 1.2)), z, z + h), c) for z, h, c in ((1.0, .22, '#d32f2f'), (1.24, .1, BRASS), (1.36, .1, white))]
    # Roof: walkway, ladder on its gallows, hose box and water cannon.
    body.append((box(-L + .15, 1.3, -W + .14, W - .14, 2.84, 2.9), IRON_LIGHT))
    body += [(bar((-4.3, y, 3.08), (1.9, y, 3.08), .07), blind) for y in (.38, .86)] + [(box(x - .025, x + .025, .38, .86, 3.055, 3.105), blind) for x in np.arange(-4.1, 1.9, .42)]
    body += [(box(x - .05, x + .05, .3, .94, 2.88, 3.05), IRON) for x in (-3.6, .7)]
    body += [(box(-4.1, -1.9, -1.0, -.35, 2.88, 3.12, .03), white), (box(-4.0, -2.0, -.36, -.33, 2.94, 3.06), STEEL)]
    body += [(rod(-.6, -.5, 2.88, 3.06, .2, 8), IRON), (box(-.72, -.48, -.6, -.4, 3.04, 3.2), IRON), (bar((-.6, -.5, 3.14), (.35, -.5, 3.24), .11), red), (bar((.33, -.5, 3.238), (.52, -.5, 3.258), .15), black)]
    # Tail: pump shutter, ladder, hazard boards, bumper.
    body += [(box(-L - .015, -L + .05, -.66, .66, 1.02, 2.5), blind), (box(-L - .04, -L + .05, -.66, .66, 1.02, 1.1), black)] + [(box(-L - .025, -L + .05, -.66, .66, z, z + .025), STEEL) for z in np.arange(1.3, 2.45, .24)]
    body += [(bar((-L - .06, y, 1.0), (-L - .06, y, 2.95), .04), blind) for y in (.76, .98)] + [(box(-L - .08, -L - .04, .76, .98, z, z + .035), blind) for z in np.arange(1.2, 2.9, .3)]
    body += [(chamfer(box(-L - .05, -L + .3, -W - .015, W + .015, .49, .86).edges().filter_by(Axis.Z).group_by(Axis.X)[0], .06), '#ffca28')]
    body += [(ring([(y, .52), (y + .16, .52), (y + .4, .84), (y + .24, .84)], -L - .065, -L + .1), red) for y in (-1.15, -.75, -.35, .05, .45)]
    wheels = {}
    for axle, x in zip(('r', 'f'), axles):
        for s in (-1, 1):
            pivot = (x, s * 1.13, r)
            wheels['wheel_' + axle + ('l' if s > 0 else 'r')] = ([(tyre(r, .32, .33, .05), RUBBER), (across(0, s * .06, 0, .34, .12, 12), STEEL), (across(0, s * .12, 0, .2, .08, 8), IRON_LIGHT), (across(0, s * .15, 0, .11, .1, 6), STEEL)], pivot)
    lamps = [(chamfer(box(3.35, 3.68, *sorted((s * .3, s * 1.0)), 2.93, 3.2).edges().group_by(Axis.Z)[-1], .06), '#1e7ee5') for s in (-1, 1)]
    lamps += [(box(-L + .02, -L + .2, *sorted((s * .98, s * 1.16)), 2.9, 3.08), '#1e7ee5') for s in (-1, 1)]
    body += [(box(3.3, 3.73, -1.04, 1.04, 2.85, 2.94), IRON)]
    return {'body': body, **wheels, 'lamp': lamps}

# --- The foresters' car, metres ---------------------------------------------------------------------------------------
def forester_car():
    paint, light, dark, trim = GREEN, '#43a047', '#1b5e20', '#535353'
    axles, r = (1.35, -1.35), .42
    wells = [across(x, 0, r, .54, 3, 12) for x in axles]
    def cut(shape):
        for w in wells: shape = shape - w
        return shape
    # Tub, bonnet and cabin are drawn as side profiles, rounded along the length, then opened for the wheels.
    tub = prism([(-2.15, .5), (-2.05, .4), (2.0, .4), (2.18, .52), (2.2, .9), (2.1, 1.08), (.95, 1.2), (.95, 1.24), (-2.15, 1.24)], -.9, .9)
    tub = chamfer([e for e in tub.edges().filter_by(lambda e: abs(abs(e.center().Y) - .9) < 1e-6) if e.center().Z > .95], .07)
    body = [(cut(tub), paint), (cut(box(-1.95, 2.0, -.72, .72, .36, .6)), BLACK)]
    cabin = loft_box((-2.08, .92, -.86, .86, 1.2), (-1.98, .5, -.72, .72, 1.96))
    body.append((cabin, light))
    body.append((box(-1.99, .5, -.71, .71, 1.95, 2.0, .02), paint))
    body += [(slab([(.9, -.72, 1.29), (.9, .72, 1.29), (.555, .64, 1.89), (.555, -.64, 1.89)], .05), GLASS), (slab([(-2.075, .62, 1.36), (-2.075, -.62, 1.36), (-1.995, -.56, 1.86), (-1.995, .56, 1.86)], .05), GLASS)]
    body += [(bar((.885, y, 1.31), (.72, y + .34, 1.33 + .27), .025), BLACK) for y in (-.6, .06)]  # wipers
    for s in (-1, 1):
        flank = lambda x, z: (x, s * (.86 - .14 * (z - 1.2) / .76), z)
        for x0, x1, x2, x3 in ((-1.92, -1.08, -1.08, -1.88), (-.98, -.22, -.22, -.98), (-.12, .72, .47, -.12)):
            body.append((slab([flank(x0, 1.31), flank(x1, 1.31), flank(x2, 1.85), flank(x3, 1.85)], .04), GLASS))
        for x in axles:  # flares follow the wheel arch
            flare = across(x, s * .92, r, .63, .12, 12) - across(x, s * .92, r, .54, .2, 12) - box(x - 1, x + 1, -2, 2, -1, .42)
            body.append((flare, trim))
            body.append((box(x - .62, x - .57, s * .82 - .11, s * .82 + .11, .26, .5), RUBBER))
        body += [(box(x - .012, x + .012, s * .9 - .01, s * .9 + .012, .56, 1.18), dark) for x in (-.74, -.17, .72)]
        body += [(box(-.74, .72, s * .905 - .012, s * .905 + .012, .74, .78), dark)]
        body += [(box(x - .09, x + .09, s * .9 - .01, s * .9 + .035, 1.06, 1.1), BLACK) for x in (-.32, .5)]
        body += [(bar((-.72, s * .96, .36), (.72, s * .96, .36), .1, .05), BLACK)] + [(bar((x, s * .7, .42), (x, s * .96, .36), .05), BLACK) for x in (-.5, .5)]
        body += [(box(.6, .76, s * 1.03 - .11, s * 1.03 + .11, 1.24, 1.44), BLACK), (bar((.68, s * .84, 1.27), (.68, s * .98, 1.3), .04), BLACK)]
        lamp = Pos(2.19, s * .62, .84) * Rot(0, 90, 0)
        body += [(lamp * Cylinder(.135, .06), BLACK), (lamp * Pos(0, 0, .03) * Cylinder(.11, .05), WHITE), (box(2.16, 2.215, s * .62 - .1, s * .62 + .1, .62, .68), '#ffb300')]
        body += [(box(-2.2, -2.13, s * .78 - .07, s * .78 + .07, .86, 1.12), RED), (box(-2.2, -2.13, s * .78 - .07, s * .78 + .07, .78, .85), '#ffb300')]
        body += [(Pos(2.33, s * .74, .55) * Rot(0, 90, 0) * Cylinder(.05, .03), '#fff9c4')]
    body += [(box(2.17, 2.215, -.45, .45, .7, .98), BLACK)] + [(box(2.2, 2.235, y - .025, y + .025, .72, .96), STEEL) for y in np.linspace(-.36, .36, 7)]
    for x0, x1 in ((2.12, 2.33), (-2.33, -2.12)):
        bumper = box(x0, x1, -.88, .88, .44, .64)
        body.append((chamfer(bumper.edges().filter_by(Axis.Z), .07), BLACK))
    body += [(box(2.32, 2.345, -.24, .24, .5, .6), WHITE), (box(-2.345, -2.32, .3, .72, .5, .6), WHITE)]
    body += [(chamfer(prism([(1.02, 1.17), (1.92, 1.07), (1.92, 1.125), (1.02, 1.225)], -.42, .42).edges().group_by(Axis.Z)[-1], .015), light)]  # bonnet bulge
    body += [(box(1.05, 1.95, s * .79 - .008, s * .79 + .008, 1.06, 1.13), dark) for s in (-1, 1)]
    # Snorkel along the windscreen pillar, roof rack with its feet, spare wheel on the tail gate.
    body += [(bar((1.2, -.9, 1.05), (.94, -.93, 1.24), .08), BLACK), (bar((.94, -.93, 1.22), (.6, -.8, 1.98), .08), BLACK), (box(.56, .72, -.86, -.74, 1.95, 2.1, .02), BLACK)]
    body += [(bar((x, -.62, 2.1), (x, .62, 2.1), .04), BLACK) for x in np.linspace(-1.8, .35, 7)] + [(bar((-1.85, s * .64, z), (.4, s * .64, z), .045), BLACK) for s in (-1, 1) for z in (2.1, 2.2)]
    body += [(bar((x, -.64, 2.2), (x, .64, 2.2), .045), BLACK) for x in (-1.85, .4)] + [(box(x - .025, x + .025, s * .64 - .025, s * .64 + .025, 1.97, 2.22), BLACK) for x in (-1.7, -.7, .3) for s in (-1, 1)]
    spare = Pos(-2.28, 0, .98) * Rot(0, 90, 0)
    body += [(spare * Cylinder(.38, .22, 12), RUBBER), (spare * Pos(0, 0, -.1) * Cylinder(.21, .06, 8), STEEL)]
    nodes = {'body': body, 'beacon': [(rod(.25, 0, 2.0, 2.26, .05, 6), BLACK), (chamfer(rod(.25, 0, 2.24, 2.44, .12, 8).edges().group_by(Axis.Z)[-1], .05), '#ffb300')]}
    lugs = [(Rot(0, a, 0) * Pos(r - .009, y, 0) * Box(.05, .1, .05), RUBBER) for k, a in enumerate(range(15, 360, 45)) for y in ((-.07, .07)[k % 2],)]
    hub = across(0, 0, 0, .25, .16, 12)  # the game rolls it on .433 m: the tread, not the rim line r
    for n, (x, y) in {'wheel_fl': (1.35, .82), 'wheel_fr': (1.35, -.82), 'wheel_rl': (-1.35, .82), 'wheel_rr': (-1.35, -.82)}.items():
        nodes[n] = ([(tyre(r + .013, .27, .25, .045), RUBBER), (hub, STEEL), (across(0, 0, 0, .09, .22, 6), IRON_LIGHT)] + lugs, (x, y, r))
    return nodes

# --- A site's roof truss, tiles: it spans Y about the middle of the wall crown ----------------------------------------
def roof_truss():
    half, rise, w = .53, .2, .022
    foot = lambda y: rise * (1 - abs(y) / half)
    parts = [(bar((0, -half, .012), (0, half, .012), w, .024), '#fec19b')]
    for s in (-1, 1):
        parts.append((bar((0, s * (half + .03), foot(half + .03) + .012), (0, 0, rise + .012), w, .026), '#fec19b'))
        parts += [(bar((0, s * .18, .02), (0, s * .34, foot(.34) + .005), w * .8, .016), LARCH), (bar((0, s * .18, .02), (0, s * .015, rise - .005), w * .8, .016), LARCH)]
        parts.append((box(-.015, .015, s * .5 - .025, s * .5 + .025, .004, .03), STEEL))  # nail plates over the joints
    return {'truss': parts + [(box(-.015, .015, -.022, .022, rise - .03, rise + .012), STEEL)]}

# --- Yards round the buildings, metres --------------------------------------------------------------------------------
def dome(r, h, x=0, y=0, turn=0):
    """A clipped shrub: eight-sided storeys, so it matches the low-poly trees."""
    rings = [(.78, 0), (1, .38), (.72, .78), (.3, 1)]
    face = lambda k, z: Pos(x, y, z * h) * Rot(0, 0, turn) * RegularPolygon(r * k, 8)
    return [loft([face(*a), face(*b)], ruled=True) for a, b in zip(rings, rings[1:])]
HEDGE, HEDGE_TOP, SOIL = '#558b2f', '#689f38', '#66462b'
def yard_post(): return {'post': [(box(-.09, .09, -.09, .09, -.2, 1.25, .02), LARCH)]}
def yard_rail():  # one metre long, stretched from post to post
    return {'rail': [(box(0, 1, -.035, .035, z, z + .14), LARCH) for z in (.45, .92)]}
def yard_hedge():  # one metre long, stretched along the kerb
    return {'hedge': [(loft_box((0, 1, -.42, .42, 0), (0, 1, -.46, .46, .9)), HEDGE), (loft_box((0, 1, -.46, .46, .9), (0, 1, -.3, .3, 1.15)), HEDGE_TOP)]}
def yard_hedge_corner():  # legs one metre long along X and Y, mitred: the hedge turns without a notch
    half, across = extrude(Plane((0, 0, -1)) * Polygon((-1, -1), (1, -1), (1, 1), align=None), 3), Plane((0, 0, 0), z_dir=(1, -1, 0))
    parts = []
    for part, colour in yard_hedge()['hedge']:
        leg = (Pos(-1, 0, 0) * part + part) & half
        parts += [(leg, colour), (leg.mirror(across), colour)]
    return {'hedge': parts}
def yard_shrub():
    low, middle, top = dome(1.6, 2.1)
    return {'shrub': [(low, HEDGE), (middle, '#689f38'), (top, HEDGE_TOP)]}
def yard_gatepost():
    return {'post': [(box(-.4, .4, -.4, .4, -.2, 1.35), '#dbdbdb'), (loft_box((-.5, .5, -.5, .5, 1.35), (-.12, .12, -.12, .12, 1.7)), '#e67b56')]}
def yard_lamp():  # the arm reaches along X, over the drive
    return {'lamp': [(box(-.2, .2, -.2, .2, 0, .3), IRON), (rod(0, 0, .3, 5.6, .07), IRON), (box(-.07, 1.3, -.05, .05, 5.5, 5.62), IRON), (box(.7, 1.45, -.14, .14, 5.38, 5.5), IRON), (box(.8, 1.35, -.1, .1, 5.32, 5.38), '#fff9c4')]}
def yard_flowers():  # a bed four metres long, centred
    parts = [(box(-2, 2, -.45, .45, 0, .12), SOIL)]
    for i in range(9):
        parts.append((Pos(-1.7 + i * .425, .16 * (-1) ** i, .3) * Rot(0, 0, 20 * i) * chamfer(Box(.42, .42, .4).edges().group_by(Axis.Z)[-1], .13), ('#ef5350', '#ffca28', '#f3f3f3')[i % 3]))
    return {'bed': parts}
def yard_log():  # a stop or divider one metre long, stretched to size
    return {'log': [(Pos(0, 0, .16) * Rot(0, 90, 0) * extrude(RegularPolygon(.17, 8), 1), '#74502f')]}

MODELS = {  # name: (maker, stored size of one drawing unit, surface tolerance in drawing units, angle tolerance in radians)
    'fence-post': (fence_post, 1, .02, 1), 'fence-panel': (fence_panel, 1, .02, 1), 'fence-fallen': (fence_fallen, 1, .02, 1),
    'stack-stake': (stack_stake, 1, .02, 1), 'harvest-stake': (harvest_stake, 1, .02, 1),
    'yard-post': (yard_post, 1, .02, 1), 'yard-rail': (yard_rail, 1, .02, 1), 'yard-hedge': (yard_hedge, 1, .02, 1), 'yard-hedge-corner': (yard_hedge_corner, 1, .02, 1), 'yard-shrub': (yard_shrub, 1, .02, 1),
    'yard-gatepost': (yard_gatepost, 1, .02, 1), 'yard-lamp': (yard_lamp, 1, .02, 1), 'yard-flowers': (yard_flowers, 1, .02, 1), 'yard-log': (yard_log, 1, .02, 1),
    'rail-sleeper': (rail_sleeper, .01, .2, 1), 'rail-distance-post': (rail_distance_post, .01, .2, 1), 'rail-barrier': (rail_barrier, .001, 1, .6),
    'processor-saw': (processor_saw, .001, 1, .6),
    'rail-crossing': (rail_crossing, .001, 1, .6),
    'rail-point-machine': (rail_point_machine, .01, .15, .8), 'rail-stop': (rail_stop, .01, .2, 1), 'rail-platform': (rail_platform, .01, .2, 1), 'rail-shed': (rail_shed, .01, .2, 1),
    'rail-engine': (rail_engine, .01, .12, .45), 'rail-wagon': (rail_wagon, .01, .12, .45),
    'forestry-office': (forestry_office, .1, .06, .9), 'depot-shed': (depot_shed, .1, .05, .9),
    'power-station': (power_station, 1, .05, .5), 'paper-factory': (paper_factory, 1, .05, .5), 'sawmill': (sawmill, 1, .05, .5),
    'coal-mine': (coal_mine, 1, .05, .5), 'kaolin-quarry': (kaolin_quarry, 1, .05, .5), 'chemical-works': (chemical_works, 1, .05, .5),
    'timber-yard': (timber_yard, 1, .05, .5), 'print-works': (print_works, 1, .05, .5), 'forestry-lodge': (forestry_lodge, 1, .05, .5),
    'water-sawmill': (water_sawmill, 1, .05, .5), 'biomass-plant': (biomass_plant, 1, .05, .5),
    'truck-light': (truck_light, 1, .02, .6), 'truck-crane': (truck_crane, 1, .02, .6), 'truck-crane-rear': (truck_crane_rear, 1, .02, .6), 'trailer-log': (trailer_log, 1, .02, .6), 'truck-tractor': (truck_tractor, 1, .02, .6),
    'semi-log': (semi_log, 1, .02, .6), 'semi-chip': (semi_chip, 1, .02, .6), 'semi-tank': (semi_tank, 1, .02, .6), 'semi-flat': (semi_flat, 1, .02, .6), 'semi-tipper': (semi_tipper, 1, .02, .6), 'semi-tipper-kaolin': (semi_tipper_kaolin, 1, .02, .6),
    **{'seedling-' + name: (seedlings(name), 1, .02, .6) for name in LEAVES}, 'seedling-bundle': (seedling_bundle, 1, .02, .6), 'seedling-pallet': (seedling_pallet, 1, .02, .6), 'tree-shelter': (tree_shelter, 1, .02, .6),
    'high-seat-open': (high_seat_open, 1, .02, .6), 'high-seat-closed': (high_seat_closed, 1, .02, .6), 'high-seat-mobile': (high_seat_mobile, 1, .02, .6), 'deer-feeder': (deer_feeder, 1, .02, .6), 'salt-lick': (salt_lick, 1, .02, .6),
    'loader-landing': (loader_landing, 1, .02, .6), 'loader-pedestal': (loader_pedestal, 1, .02, .6), 'loader-log': (loader_log, 1, .02, .6), 'loader-bucket': (loader_bucket, 1, .02, .6), 'chipper-mobile': (chipper_mobile, 1, .02, .6),
    'weighbridge': (weighbridge, 1, .02, .6), 'log-deck': (log_deck, 1, .02, .6), 'debarker': (debarker, 1, .02, .6), 'chipper-station': (chipper_station, 1, .02, .6), 'saw-line': (saw_line, 1, .02, .6),
    'semi-paper': (semi_paper, 1, .02, .6), 'tank-loader': (tank_loader, 1, .02, .6), 'tip-pit': (tip_pit, 1, .02, .6), 'loading-chute': (loading_chute, 1, .02, .6),
    'forklift': (forklift, 1, .02, .6), 'forklift-clamp': (lambda: forklift(True), 1, .02, .6),
    'power-plant': (power_plant, .1, .05, .5), 'paper-mill': (paper_mill, .1, .05, .5),
    'roof-truss': (roof_truss, 1, .002, 1), 'forester-car': (forester_car, 1, .02, .7), 'fire-truck': (fire_truck, 1, .02, .8) }

def mesh(shape, scale, tolerance, angle):
    points, faces = shape.tessellate(tolerance, angle)
    p = np.array([(v.X, v.Y, v.Z) for v in points]) * scale
    t = p[np.array(faces, int)]
    n = np.cross(t[:, 1] - t[:, 0], t[:, 2] - t[:, 0]); size = np.linalg.norm(n, axis=1); keep = size > 1e-14
    return t[keep], n[keep] / size[keep, None]

# Each moving part is one mesh with one material: its colours are cells of a palette picture that all of them share, as in the
# artists' library. That keeps crowds cheap and the colours true, for the model renderer takes plain colours for linear light and
# washes them out. ModelParts reads plain colours only, so what it draws is written that way.
PLAIN = ('fence-', 'stack-stake', 'harvest-stake', 'yard-', 'rail-', 'processor-saw', 'forestry-office', 'depot-shed', 'power-plant', 'paper-mill', 'roof-truss', 'forester-car', 'fire-truck', 'high-seat-', 'deer-feeder', 'salt-lick', 'seedling-', 'tree-shelter')
# The mouths of the chimneys, metres as drawn: (x, y, top, radius). Written as empties whose scale is the radius; the game lets smoke or steam out there
# while the plant works (BoundSceneModels.Vent).
VENTS = {'power-station': {'smoke': [(16, 23.8, 60, 2.1)], 'steam': [(-18.6, 17.6, 36.5, 5.2), (-18.6, -1.4, 31.5, 4.5)]}, 'paper-factory': {'smoke': [(4.5, 20.3, 38, 1)], 'steam': [(17.2, 12.4, 34.7, .7)]},
         'coal-mine': {'smoke': [(17.6, 17.6, 26.4, 1.3)]}, 'kaolin-quarry': {'smoke': [(18.4, -1, 25, 1.3)]}, 'chemical-works': {'smoke': [(17.6, 18.8, 31, 1.4)], 'steam': [(-17.2, 15.8, 31.3, .5)]},
         'biomass-plant': {'smoke': [(13.3, 7.6, 22.5, .6)]}, 'sawmill': {'steam': [(11.2, v, 6.9, .5) for v in (-9.8, -4.6)]}}
PLANTS = {'power-station', 'paper-factory', 'sawmill', 'coal-mine', 'kaolin-quarry', 'chemical-works', 'timber-yard', 'print-works', 'forestry-lodge', 'water-sawmill', 'biomass-plant'}
def looks_like_glass(colour):
    """The model shader (OpenGlModelSurface.modelMaterial) takes bluish greys like these for window panes and mirrors the sky in them."""
    r, g, b = (int(colour[i:i + 2], 16) / 255 for i in (1, 3, 5)); return r <= g <= b and (b - r) / max(b, .001) > .235 and g / max(b, .001) > .755
PANES = {GLASS, '#4fc3f7', '#4dd0e1', '#b2ebf2', '#b3e5fc'}  # windows, displays and water: these may shine
def palette_png(cells=16, size=4):
    assert len(PALETTE) <= cells * cells
    rgb = np.zeros((cells * cells, 3), 'u1'); rgb[:len(PALETTE)] = [[int(c[i:i + 2], 16) for i in (1, 3, 5)] for c in PALETTE]
    picture = rgb.reshape(cells, cells, 3).repeat(size, 0).repeat(size, 1)
    chunk = lambda kind, data: struct.pack('>I', len(data)) + kind + data + struct.pack('>I', zlib.crc32(kind + data))
    return b'\x89PNG\r\n\x1a\n' + chunk(b'IHDR', struct.pack('>IIBBBBB', cells * size, cells * size, 8, 2, 0, 0, 0)) + chunk(b'IDAT', zlib.compress(b''.join(b'\0' + row.tobytes() for row in picture), 9)) + chunk(b'IEND', b'')
def write(name, maker, scale, tolerance, angle):
    nodes, blob, views, accessors, gltf_nodes, meshes, colours, solids, triangles = maker(), bytearray(), [], [], [], [], [], [], 0
    painted = not name.startswith(PLAIN)
    def accessor(data, kind, component, limits=False):
        while len(blob) % 4: blob.append(0)
        views.append({'buffer': 0, 'byteOffset': len(blob), 'byteLength': data.nbytes}); blob.extend(data.tobytes())
        a = {'bufferView': len(views) - 1, 'componentType': component, 'count': len(data), 'type': kind}
        if limits: a |= {'min': data.min(0).tolist(), 'max': data.max(0).tolist()}
        accessors.append(a); return len(accessors) - 1
    for node, parts in nodes.items():
        parts, origin = parts if isinstance(parts, tuple) else (parts, (0, 0, 0))
        if name in PLANTS: origin = np.array(origin, float) - (0, 0, .2)
        groups = {}
        for shape, colour in parts:
            assert colour in PANES or not looks_like_glass(colour), (name, node, colour, 'would be drawn as glass')
            assert shape.is_valid and shape.solids() and all(s.volume > 0 and s.is_valid for s in shape.solids()), (name, node, colour)
            groups.setdefault(colour, []).append(mesh(shape, scale, tolerance, angle))
            if name in animate_models.MODELS and animate_models.unseen(node): continue  # shown only by a clip: not part of the drawing
            solid = Pos(*origin) * shape; solid.color = Color(colour); solid.label = node; solids.append(solid)
        primitives, whole = [], []
        for colour, items in groups.items():
            t = np.concatenate([i[0] for i in items]); n = np.repeat(np.concatenate([i[1] for i in items]), 3, axis=0); triangles += len(t)
            up = lambda v: np.stack([v[:, 0], v[:, 2], -v[:, 1]], 1).astype('<f4')  # glTF is Y up
            if painted:
                u, v = PALETTE.index(colour) % 16, PALETTE.index(colour) // 16
                whole.append(np.concatenate([up(t.reshape(-1, 3)), up(n), np.tile(np.array([(u + .5) / 16, (v + .5) / 16], '<f4'), (len(t) * 3, 1))], 1)); continue
            if colour not in colours: colours.append(colour)
            primitives.append({'attributes': {'POSITION': accessor(up(t.reshape(-1, 3)), 'VEC3', 5126, True), 'NORMAL': accessor(up(n), 'VEC3', 5126)},
                               'indices': accessor(np.arange(len(t) * 3, dtype='<u4'), 'SCALAR', 5125), 'material': colours.index(colour)})
        if whole:
            corners, order = np.unique(np.concatenate(whole), axis=0, return_inverse=True); corners = corners.astype('<f4')
            primitives = [{'attributes': {'POSITION': accessor(corners[:, :3], 'VEC3', 5126, True), 'NORMAL': accessor(corners[:, 3:6], 'VEC3', 5126), 'TEXCOORD_0': accessor(corners[:, 6:], 'VEC2', 5126)},
                           'indices': accessor(order.ravel().astype('<u4'), 'SCALAR', 5125), 'material': 0}]
        meshes.append({'name': node, 'primitives': primitives})
        gltf_nodes.append({'name': node, 'mesh': len(meshes) - 1, 'translation': [float(k) for k in (origin * np.ones(3) * scale)[[0, 2, 1]] * (1, 1, -1)]})
    gltf_nodes += [{'name': f'{kind}{i}', 'translation': [x, z - .2, -y], 'scale': [q] * 3} for kind, mouths in VENTS.get(name, {}).items() for i, (x, y, z, q) in enumerate(mouths)]
    materials = [{'name': c, 'pbrMetallicRoughness': {'baseColorFactor': [int(c[i:i + 2], 16) / 255 for i in (1, 3, 5)] + [1], 'metallicFactor': 0, 'roughnessFactor': .9}} for c in colours]
    picture = {}
    if painted:
        while len(blob) % 4: blob.append(0)
        png = palette_png(); views.append({'buffer': 0, 'byteOffset': len(blob), 'byteLength': len(png)}); blob.extend(png)
        materials = [{'name': 'Color', 'pbrMetallicRoughness': {'baseColorTexture': {'index': 0}, 'metallicFactor': 0, 'roughnessFactor': .9}}]
        picture = {'images': [{'bufferView': len(views) - 1, 'mimeType': 'image/png', 'name': 'palette'}], 'textures': [{'source': 0}]}
    while len(blob) % 4: blob.append(0)
    text = json.dumps(picture | {'asset': {'version': '2.0', 'generator': 'ForesTycoon tools/cad/build_models.py'}, 'scene': 0, 'scenes': [{'nodes': list(range(len(gltf_nodes)))}],
                       'nodes': gltf_nodes, 'meshes': meshes, 'materials': materials, 'accessors': accessors, 'bufferViews': views, 'buffers': [{'byteLength': len(blob)}]}, separators=(',', ':')).encode()
    text += b' ' * (-len(text) % 4)
    OUT.mkdir(parents=True, exist_ok=True); STEP.mkdir(exist_ok=True)
    (OUT / f'{name}.glb').write_bytes(struct.pack('<III', 0x46546C67, 2, 28 + len(text) + len(blob)) + struct.pack('<II', len(text), 0x4E4F534A) + text + struct.pack('<II', len(blob), 0x004E4942) + blob)
    animate_models.apply(OUT / f'{name}.glb')
    export_step(Compound(children=solids, label=name), str(STEP / f'{name}.step'))
    if library := os.environ.get('FORESTYCOON_CONTENT_DIR'):  # the game reads this copy first, so it must not fall behind
        for file, folder in ((OUT / f'{name}.glb', 'models'), (STEP / f'{name}.step', 'step')):
            (Path(library) / 'own' / folder).mkdir(parents=True, exist_ok=True); shutil.copyfile(file, Path(library) / 'own' / folder / file.name)
    if name == 'rail-crossing': crossing_assembly()
    print(f'{name}: {triangles} triangles, {(OUT / f"{name}.glb").stat().st_size // 1024} KB')

if __name__ == '__main__':
    for name in sys.argv[1:] or MODELS: write(name, *MODELS[name])
