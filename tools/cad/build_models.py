"""The game's own small models, made with OpenCascade (build123d) and stored as GLB; the game only assembles them.

    D:/Programming/OpenCascade/.venv/Scripts/python.exe tools/cad/build_models.py [name ...]

Frame: X forward (along the fence or track), Y left, Z up. Track parts are drawn in hundredths of a tile and stored in
tiles, everything else in metres. Proportions follow the artists' library: a 1.7 m fence post, a 4.5 m car, a 16 m engine.
Writes ForesTycoon/Assets/Models/<name>.glb and, for CAD programs, tools/cad/step/<name>.step;
both are copied to own/ of the content library when FORESTYCOON_CONTENT_DIR is set.
"""
import json, math, os, shutil, struct, sys
from pathlib import Path
import numpy as np
from build123d import (Axis, Box, Color, Compound, Cone, Cylinder, Location, Plane, Polygon, Pos, RegularPolygon, Rot, Sphere, chamfer, export_step, extrude, fillet, loft)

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

def rod(x, y, z0, z1, r): return Pos(x, y, (z0 + z1) / 2) * Cylinder(r, z1 - z0)
def across(x, y, z, r, w): return Pos(x, y, z) * Rot(90, 0, 0) * Cylinder(r, w)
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

def seams(eave, ridge, x0, x1, step, w=.09):
    """Standing seams of a sheet roof, up one slope from the eave (y, z) to the ridge."""
    n = round((x1 - x0) / step)
    return [bar((x0 + i * (x1 - x0) / n, *eave), (x0 + i * (x1 - x0) / n, *ridge), w) for i in range(n + 1)]
def gutter(x0, x1, y, z, ground, side):
    """A half-round gutter under the eave with a downpipe at both ends, on the wall side."""
    return [box(x0, x1, y - .1, y + .1, z - .1, z + .08)] + [rod(x, y - side * .02, ground, z, .07) for x in (x0 + .25, x1 - .25)]

LARCH, LARCH_DARK, CUT = '#7d5636', '#5f4129', '#c79c69'
IRON, IRON_LIGHT, STEEL, BRASS = '#33383a', '#5a6062', '#b9bdb6', '#eba933'
RED, WHITE, BLACK = '#ce2c24', '#f0eee6', '#1f2022'
GLASS, RUBBER, GREEN, STONE = '#6f97a8', '#222325', '#2e5c3a', '#8b867b'

# --- Game fence, metres -----------------------------------------------------------------------------------------------
def fence_post():  # split larch, eight-sided
    return {'post': [(Pos(0, 0, -.25) * extrude(RegularPolygon(.1, 8), 2.5), LARCH), (Pos(0, 0, 2.25) * extrude(RegularPolygon(.08, 8), .04), CUT)]}

WIRES = (.1, .4, .8, 1.3, 1.9)
def fence_panel():  # one metre long: the fencing algorithm stretches it from post to post
    wire = [box(0, 1, -.02, .02, z - .02, z + .02) for z in WIRES]
    stays = [box(x - .004, x + .004, -.015, .015, WIRES[0], WIRES[-1]) for x in np.linspace(.1, .9, 5)]
    return {'mesh': [(s, '#8f9189') for s in wire + stays], 'rail': [(box(0, 1, -.045, .045, 1.98, 2.07), LARCH)]}

def fence_fallen():  # a panel pushed over by game, one metre long
    parts = [box(0, 1, .1 + z * .9 - .02, .1 + z * .9 + .02, .05 + .05 * (i % 2), .09 + .05 * (i % 2)) for i, z in enumerate(WIRES)]
    return {'mesh': [(p, '#8f9189') for p in parts], 'rail': [(bar((0, 0, 2.0), (.42, .5, .1), .09), LARCH), (bar((.5, 1.7, .08), (1, 2.0, .06), .09), LARCH)]}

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
                    (rod(0, 0, 5, 65, 56), IRON_LIGHT), (rod(0, 0, 65, 86, 28), BRASS)]}

def rail_barrier(span=1):
    # Metric equipment in mm. +Y faces the approaching driver, +X reaches the centreline.
    post = [(box(-230, 230, -230, 230, -450, 90, 18), STONE),
            (box(-135, 135, -130, 130, 90, 126, 8), IRON),
            (rod(0, 0, 126, 3330, 61), WHITE), (box(-185, 185, -170, 170, 620, 1230, 30), IRON_LIGHT),
            (box(-146, 146, 170, 185, 670, 1180, 5), STEEL), (across(0, -215, 1050, 105, 90), IRON),
            (prism([(-508, 2390), (0, 1550), (508, 2390)], 65, 138), WHITE),
            (prism([(-470, 2369), (0, 1594), (470, 2369)], 138, 150), BLACK)]
    for x, z in [(-212, 2200), (212, 2200), (0, 1860)]:
        post += [(across(x, 170, z, 133, 40), IRON),
                 (across(x, 200, z, 118, 20), BLACK)]
        hood = across(x, 232, z, 130, 84) - across(x, 232, z, 119, 88)
        post.append((hood - box(x-135, x+135, 186, 370, z-140, z-15), BLACK))
    for sign in (-1, 1):
        centre = Pos(0, 85 + 24 * sign, 3010) * Rot(0, sign * 37, 0)
        post += [(centre * Box(1470, 24, 195), RED), (centre * Pos(0, 16, 0) * Box(1380, 8, 118), WHITE)]
        for y in (-95, 95): post.append((rod(99 * sign, y, 126, 150, 17), STEEL))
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
    deck = [(box(-half, half, -1350, 1350, -430, -202), '#474a49')]
    for start, end in [(-1350,-826),(-540,540),(826,1350)]:
        deck.append((box(3-half, half-3, start, end, -202, 0, 7), '#64696a'))
        for x in (102-half,half-102):
            deck.append((rod(x, (start+end)/2, 0, 3, 29), IRON))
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
        for i in range(17):
            t = i / 16
            profile.append((1350 + 5050*t, -700*t*t*(3-2*t)))
        ramp = prism([(1350,-820),(6400,-820)] + profile[::-1], -half, half)
        deck.append((Rot(0,0,90*sign)*ramp, '#767773'))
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
    case = [(chamfer(box(-3, 3, -4.5, 4.5, -2.1, 3).edges().group_by(Axis.Z)[-1], .8), '#464a46'), (box(-2, 2, -3, 3, 3, 3.5), IRON),
            (rod(0, 3.2, 3, 8.5, .45), IRON_LIGHT), (Pos(0, 3.2, 8.6) * Sphere(1), WHITE)]
    return {'case': case, 'rod': [(box(-.6, .6, 0, 1, -.5, .2), STEEL)]}  # the rod is one hundredth long, stretched to the blades

def rail_stop():
    return {'stop': [(box(-1, 1, -1, 1, 0, 29), IRON), (bar((-7, 0, 1), (0, 0, 17), 1.2), IRON), (box(-7, 7, .9, 1.9, 19.6, 28.6, .3), RED), (box(-5.5, 5.5, 1.8, 2.2, 23, 25), WHITE)]}

def rail_platform():
    planks = [(box(-40.5 + i * 8.1 + .15, -40.5 + (i + 1) * 8.1 - .15, -12, 12, -3.4, 0), '#b8a481' if i % 3 else '#a8936f') for i in range(10)]
    return {'deck': planks + [(box(-40.5, 40.5, -12.2, -10.6, -2.8, .3), BRASS)], 'foot': [(box(-39, 39, -10.8, 10.8, -1, 0), '#6e6150')]}  # the foot is stretched down to the ground

def rail_shed():
    parts = [(box(-29, 29, -8.4, 8.4, 0, 12), '#c9c19f')]
    parts += [(ring([(-10.6, 11.4), (0, 18.2), (10.6, 11.4), (10.6, 12.4), (0, 19.4), (-10.6, 12.4)], -31.5, 31.5), '#34684e')]
    parts += [(ring([(-8.4, 12), (8.4, 12), (0, 17.6)], -28.9, 28.9), '#b9b08c')]
    parts += [(box(-8.4, 8.4, -8.9, -8, 0, 10.6), '#4c4438'), (box(-.4, .4, -9.1, -8.4, 0, 10.6), IRON)]
    for x in (-19, 19):
        parts += [(box(x - 4, x + 4, -8.8, -8.2, 4.2, 9.2), WHITE), (box(x - 3.3, x + 3.3, -9, -8.4, 4.9, 8.5), GLASS)]
    return {'shed': parts}

# --- Rolling stock, hundredths of a tile; the rail heads are at Z = 0 --------------------------------------------------
WHEEL = 5.2
def wheelset():
    parts = [(across(0, 0, 0, .9, 2 * GAUGE), IRON_LIGHT)]
    for s in (-1, 1):
        windows = Compound([Rot(0, a, 0) * Pos(3, s * GAUGE, 0) * Box(1.7, 4, 1.7) for a in range(0, 360, 72)])
        parts += [(across(0, s * GAUGE, 0, WHEEL, 2.2) - windows, IRON), (across(0, s * (GAUGE - 1.4), 0, WHEEL + .7, .6), IRON),
                  (across(0, s * (GAUGE + 1.1), 0, WHEEL - .1, .3) - across(0, s * (GAUGE + 1.1), 0, WHEEL - 1, .4), STEEL), (across(0, s * (GAUGE + 1.2), 0, 1.5, .8), IRON_LIGHT)]
    return parts

AXLE = 5.35
def bogie():
    frame = []
    for s in (-1, 1):
        y = s * (GAUGE + 3.1)
        frame.append((prism([(-9.6, 5), (-8.4, 3.6), (-3.4, 3.6), (-2.2, 2.2), (2.2, 2.2), (3.4, 3.6), (8.4, 3.6), (9.6, 5), (9, 7.6), (-9, 7.6)], y - .9, y + .9), IRON))
        frame += [(box(x - 1.7, x + 1.7, min(y, y + s * 1.6), max(y, y + s * 1.6), 3.4, 7), IRON_LIGHT) for x in (-AXLE, AXLE)]
    return frame + [(box(-2.4, 2.4, -GAUGE - 3, GAUGE + 3, 5.4, 9), IRON)]

def car(body, pivot):
    """The body with its running gear: the game turns 'bogie*' about its pivot and rolls 'wheelset*' about its axle."""
    nodes = {'body': body}
    for i, x in enumerate((pivot, -pivot)):
        nodes[f'bogie{i}'] = (bogie(), (x, 0, 0))
        for k, a in enumerate((AXLE, -AXLE)): nodes[f'wheelset{i}{k}'] = (wheelset(), (x + a, 0, WHEEL))
    return nodes

def rail_engine():
    red, cream, belt = '#ce3d2b', '#eedeb5', BRASS
    body = [(box(-36, 36, -14.3, 14.3, 9.2, 13.1, .5), IRON), (box(-36.2, 36.2, -14.9, 14.9, 13.1, 14.8), belt),
            (chamfer(box(-34.5, -13, -11.4, 11.4, 14.8, 27).edges().group_by(Axis.Z)[-1], 1.2), red),
            (chamfer(box(10.5, 35.8, -11.4, 11.4, 14.8, 25).edges().group_by(Axis.Z)[-1], 1.2), red),
            (box(-13, 10.5, -14.6, 14.6, 14.8, 28.5), red), (box(-12.4, 9.9, -14.4, 14.4, 28.5, 37), GLASS),
            (ring([(-16.4, 37), (16.4, 37), (15.2, 39), (0, 40.6), (-15.2, 39)], -14.6, 12.6), cream)]
    for x in (-12.9, -2, 9.2): body += [(box(x, x + 1.2, s * 14.1 - .5, s * 14.1 + .5, 28.5, 37), red) for s in (-1, 1)]
    for y in (-13.9, -.6, 12.7): body += [(box(x, x + .8, y, y + 1.2, 28.5, 37), red) for x in (-12.8, 9.5)]
    body += [(rod(24.6, 0, 25, 33.5, 2.1), IRON), (rod(24.6, 0, 33.5, 34.6, 2.7), IRON_LIGHT)]
    body += [(box(-31.4 + i * 4, -29 + i * 4, -9, 9, 27, 27.6), IRON) for i in range(4)]
    body += [(box(13 + i * 3, 14.6 + i * 3, s * 11.5 - .3, s * 11.5 + .3, 16.5, 22.5), '#8f2a1f') for i in range(6) for s in (-1, 1)]
    for s in (-1, 1):
        body += [(Pos(36.2, s * 8, 20.6) * Rot(0, 90, 0) * Cylinder(1.9, 1.2), belt), (Pos(36.9, s * 8, 20.6) * Rot(0, 90, 0) * Cylinder(1.4, .6), WHITE)]
        body += [(Pos(e * 37.2, s * 9, 11.2) * Rot(0, 90, 0) * Cylinder(1.7, 1.2), IRON_LIGHT) for e in (-1, 1)]
        body += [(box(-20 + 26 * k, -14 + 26 * k, s * 15 - .5, s * 15 + .5, z, z + .7), IRON_LIGHT) for k in (0, 1) for z in (4.4, 7.4)]
        body += [(bar((x, s * 14, 14.8), (x, s * 14, 22), .5), belt) for x in (13, 24, 34.5)] + [(bar((13, s * 14, 22), (34.5, s * 14, 22), .5), belt)]
    body.append((box(-9, 9, -9, 9, 3.4, 9.2, .8), IRON))
    return car(body, 24)

def rail_wagon():
    wood, body = '#8f6843', [(box(-36, 36, -3.4, 3.4, 8.6, 13.1), IRON), (box(-36, -34, -14.3, 14.3, 10, 14.8), IRON_LIGHT), (box(34, 36, -14.3, 14.3, 10, 14.8), IRON_LIGHT)]
    for s in (-1, 1):
        body.append((box(-36, 36, s * 14 - .8, s * 14 + .8, 10.4, 14.8), IRON))
        body += [(Pos(e * 37.2, s * 9, 11.2) * Rot(0, 90, 0) * Cylinder(1.7, 1.2), IRON_LIGHT) for e in (-1, 1)]
        for e in (-1, 1):
            x = e * 21.5
            body += [(prism([(x - 1.7, 12), (x + 1.7, 12), (x + 1.1, 39.2), (x - 1.1, 39.2)], s * 14 - 1, s * 14 + 1), IRON), (box(x - 1.5, x + 1.5, s * 14 - 1.3, s * 14 + 1.3, 36.5, 39, .3), BRASS)]
    body += [(box(-34 + i * 6.8 + .2, -34 + (i + 1) * 6.8 - .2, -13.2, 13.2, 13.1, 14.8), wood if i % 2 else '#7e5a38') for i in range(10)]
    return car(body, 22)

# --- Buildings, tiles times ten (the lodge) or metres -------------------------------------------------------------------
def forestry_office():
    log, dark, roof, trim = '#96683e', '#7c5432', '#34603a', '#d6e2be'
    parts = [(box(-6.2, 6.2, -3.6, 3.6, 0, .8, .1), STONE)]
    for i in range(7):  # round logs with crossed corners
        z = 1.05 + i * .5
        parts += [(Pos(0, s * 3.2, z) * Rot(0, 90, 0) * Cylinder(.27, 12.4), log if i % 2 else dark) for s in (-1, 1)]
        parts += [(across(s * 5.7, 0, z + .02, .27, 7), dark if i % 2 else log) for s in (-1, 1)]
    parts.append((box(-5.6, 5.6, -3.1, 3.1, .8, 4.3), dark))
    parts.append((ring([(-3.2, 4.2), (3.2, 4.2), (0, 6.2)], -5.7, 5.7), log))
    parts.append((ring([(-4.5, 3.75), (0, 6.35), (4.5, 3.75), (4.5, 4.05), (0, 6.75), (-4.5, 4.05)], -6.7, 6.7), roof))
    parts += [(ring([(-4.5, 3.7), (0, 6.3), (4.5, 3.7), (4.5, 4.12), (0, 6.82), (-4.5, 4.12)], x - .1, x + .1), trim) for x in (-6.7, 6.7)]
    parts += [(box(3, 4, .5, 1.5, 4.6, 7.4), '#6e6862'), (box(2.85, 4.15, .35, 1.65, 7.4, 7.7), STONE)]
    parts += [(box(-.7, .7, -3.6, -3.3, .8, 3.3), '#46301e'), (box(-.85, .85, -3.55, -3.3, .8, 3.5), trim)]
    for x in (-3.5, 3.5):
        parts += [(box(x - 1.05, x + 1.05, -3.58, -3.3, 1.9, 3.5), trim), (box(x - .9, x + .9, -3.64, -3.3, 2.05, 3.35), GLASS), (box(x - .05, x + .05, -3.68, -3.3, 2.05, 3.35), trim)]
        parts += [(box(x + s * 1.35 - .27, x + s * 1.35 + .27, -3.6, -3.35, 1.9, 3.5), roof) for s in (-1, 1)]
        parts += [(box(x - 1, x + 1, -3.95, -3.5, 1.55, 1.85), dark), (box(x - .9, x + .9, -3.9, -3.55, 1.85, 2.05), '#b8453c')]
    parts += [(box(-1.9, 1.9, -5, -3.5, .3, .8), CUT), (ring([(-5.3, 3.2), (-3.4, 3.9), (-3.4, 4.1), (-5.3, 3.4)], -2.1, 2.1), roof)]
    parts += [(box(x - .12, x + .12, -5, -4.76, .8, 3.35), log) for x in (-1.7, 1.7)] + [(box(-1.1, 1.1, -5.5, -5, 0, .4), STONE)]
    parts += [(box(-9.5, 9.5, -13.5, -4.5, 0, .2), '#968d7a'), (rod(8.15, -9.05, 0, 9, .14), WHITE), (box(8.3, 10.5, -9.1, -9, 7.2, 8.6), '#3c8c46')]
    for s in (-1, 1):  # shingle courses and the ridge board
        for i in range(1, 8):
            y, z = s * (4.5 - i * .5625), 4.05 + i * .3375
            parts.append((bar((-6.75, y, z), (6.75, y, z), .1), '#2a4e30'))
    parts.append((box(-6.8, 6.8, -.16, .16, 6.68, 6.86), '#2a4e30'))
    parts += [(Pos(-6.75, 1.1 + k * .42 + (r % 2) * .21, 1.0 + r * .36) * Rot(0, 90, 0) * Cylinder(.2, .9), CUT if (r + k) % 3 else log) for r in range(4) for k in range(6 - r % 2)]  # firewood under the gable
    parts += [(rod(8.15, -9.05, 9, 9.25, .24), BRASS), (box(1.0, 1.25, -3.75, -3.6, 2.75, 3.15), BRASS)]
    parts += [(rod(x, -5.3, .2, 1.1, .1), log) for x in (-5.4, -4.2, -3)] + [(bar((-5.4, -5.3, z), (-3, -5.3, z), .12), log) for z in (.65, 1.0)]
    parts += [(box(3.2, 5, -5.7, -5.2, .62, .74), CUT), (box(3.3, 3.45, -5.65, -5.25, .2, .62), dark), (box(4.75, 4.9, -5.65, -5.25, .2, .62), dark)]
    return {'lodge': parts}

def depot_shed():
    wall, roof = '#b2b0aa', '#783e2e'
    parts = [(box(-8.6, 8.6, -4.1, 4.1, 0, .3), STONE), (box(-8.4, 8.4, -4, 4, .3, 3.9), wall), (ring([(-4, 3.9), (4, 3.9), (0, 5.4)], -8.4, 8.4), wall)]
    parts.append((ring([(-4.6, 3.65), (0, 5.4), (4.6, 3.65), (4.6, 3.95), (0, 5.75), (-4.6, 3.95)], -8.9, 8.9), roof))
    for x in (-5, 0, 5):
        parts += [(box(x - 1.9, x + 1.9, -4.1, -3.9, 0, 3.3), '#e0ddd2'), (box(x - 1.65, x + 1.65, -4.16, -3.9, 0, 3.05), '#3b3d40')]
        parts += [(box(x - 1.65, x + 1.65, -4.2, -4.1, z, z + .06), IRON_LIGHT) for z in (.75, 1.5, 2.25)]
    parts += [(box(s * 8.42 - .05, s * 8.42 + .05, -1.6, 1.6, 1.8, 3), GLASS) for s in (-1, 1)]
    dark = '#63321f'
    for s in (-1, 1):
        parts += [(p, dark) for p in seams((s * 4.6, 3.97), (0, 5.77), -8.7, 8.7, 1.16)] + [(p, IRON_LIGHT) for p in gutter(-8.8, 8.8, s * 4.62, 3.72, .1, s)]
    parts.append((box(-8.95, 8.95, -.18, .18, 5.68, 5.88), dark))
    for x in (-5, 0, 5):  # a lamp over each door, a skylight in the roof, protective kerbs
        parts += [(box(x - .22, x + .22, -4.45, -4.05, 3.36, 3.52), BRASS), (ring([(-3.3, 4.38), (-2, 4.89), (-2, 5.07), (-3.3, 4.56)], x + 1.4, x + 2.8), GLASS)]
        parts += [(box(x + s * 2.05 - .1, x + s * 2.05 + .1, -4.45, -4.2, 0, .9), BRASS) for s in (-1, 1)]
    return {'shed': parts}

def stack_stake():
    return {'stake': [(chamfer(rod(0, 0, -.2, 1.45, .08).edges().sort_by(Axis.Z)[-1], .03), '#967046'), (rod(0, 0, 1.4, 1.7, .1), '#f08c28')]}

def harvest_stake():  # a sawn stake with a painted band round the felling site; one unit wide, stretched to size
    return {'stake': [(chamfer(box(-1, 1, -1, 1, 0, 1).edges().group_by(Axis.Z)[-1], .12), '#e6e0d2')], 'band': [(box(-1.15, 1.15, -1.15, 1.15, .62, .82), '#c23a2c')]}

def power_plant():
    brick, slate, plaster, concrete = '#9e5c46', '#4d555c', '#bcb096', '#a8a49a'
    parts = [(box(-9.1, 9.1, -8.8, 8.8, 0, .3), '#968d7a'), (box(-7.8, .5, -2, 5.8, .3, 6.2), brick), (ring([(-2, 6.2), (5.8, 6.2), (1.9, 7.6)], -7.8, .5), brick)]
    parts += [(ring([(-2.5, 6), (1.9, 7.6), (6.3, 6), (6.3, 6.3), (1.9, 7.95), (-2.5, 6.3)], -8.2, .9), slate), (box(-5.4, -1.9, 1.1, 2.7, 7.4, 8.5), slate)]
    parts += [(box(.5, 6.2, -.5, 5, .3, 3.6), plaster), (ring([(-.9, 3.6), (5.4, 3.6), (2.25, 4.6)], .5, 6.5), slate)]
    for x in (-7.8, -5.1, -2.4, .1): parts.append((box(x, x + .4, -2.25, -1.9, .3, 6.2), '#87493a'))
    for x in (-6.4, -3.7, -1.05): parts += [(box(x - .75, x + .75, -2.12, -1.9, 2.9, 5.1), GLASS), (box(x - .9, x + .9, -2.2, -1.9, 2.6, 2.9), concrete)]
    for x in (1.7, 3.4, 5.1): parts.append((box(x - .5, x + .5, -.6, -.4, 1.5, 2.8), GLASS))
    parts += [(box(-5, -2.8, -2.12, -1.9, .3, 2.2), '#3b3d40'), (box(6.1, 6.32, 1.4, 3.2, .3, 2.6), '#3b3d40')]
    parts += [(Pos(4.2, 7, 7.9) * Cone(.95, .62, 15.2), '#a66850'), (rod(4.2, 7, .3, 1.2, 1.2), concrete)]
    parts += [(rod(4.2, 7, z, z + .55, r), c) for z, r, c in ((11.4, .8, WHITE), (13, .76, WHITE), (15.3, .72, '#3e3c3a'))]
    parts += [(Pos(-4, -5.6, 1.6) * Cone(3.2, .3, 2.6), '#a8804e'), (Pos(-6.6, -6.2, 1) * Cone(1.8, .2, 1.4), '#b98f5a')]
    parts += [(bar((-1.9, -5.4, .7), (-.4, -1.6, 5.6), .7, .35), IRON_LIGHT), (bar((-1.2, -3.7, .3), (-1.2, -3.7, 2.8), .22), IRON_LIGHT)]
    parts += [(across(2.4, -4.4, 1.7, 1.1, 4.4), '#c4c6c0'), (box(1.8, 3, -6.1, -5.6, .3, 1.2), concrete), (box(1.8, 3, -3.2, -2.7, .3, 1.2), concrete)]
    parts += [(bar((4.2, 6.2, 3), (4.2, 4.6, 3), .7), IRON_LIGHT)]
    for eave, x0, x1, r in (((-2.5, 6.32), -8.1, .8, (1.9, 7.97)), ((6.3, 6.32), -8.1, .8, (1.9, 7.97)), ((-.9, 3.62), .7, 6.4, (2.25, 4.62))):
        parts += [(p, '#3d444a') for p in seams(eave, r, x0, x1, .9)]
    parts += [(p, IRON_LIGHT) for p in gutter(-8.1, .8, -2.52, 6.1, .3, -1)]
    parts += [(box(x - .04, x + .04, -2.16, -1.95, 2.9, 5.1), concrete) for x in (-6.4, -3.7, -1.05)] + [(box(x - .75, x + .75, -2.16, -1.95, 3.96, 4.04), concrete) for x in (-6.4, -3.7, -1.05)]
    parts += [(bar((4.2 + s * .22, 5.93 + .02 * 1, 1.2), (4.2 + s * .22, 6.28, 14.8), .07), IRON) for s in (-1, 1)] + [(box(3.98, 4.42, 5.95 + (z - 1.2) * .0243 - .04, 5.95 + (z - 1.2) * .0243 + .04, z, z + .06), IRON) for z in np.arange(1.6, 14.6, .8)]  # the climbing irons
    parts += [(across(2.4, y, 1.7, 1.15, .14), IRON_LIGHT) for y in (-5.9, -4.4, -2.9)] + [(rod(2.4, -4.4, 2.7, 3.3, .3), IRON_LIGHT)]
    parts += [(box(-2.05, -.95, -4.05, -3.95, z, z + .08), IRON) for z in (.5, 1.5)]
    parts += [(Pos(-6, 4.4, 7.6) * Cylinder(.35, 1.6), IRON_LIGHT), (Pos(-6, 4.4, 8.5) * Cone(.55, .1, .35), IRON)]
    return {'plant': parts}

def paper_mill():
    plaster, slate, low = '#d2c8ae', '#4d555c', '#c6ba9c'
    parts = [(box(-9.1, 9.1, -8.8, 8.8, 0, .3), '#968d7a'), (box(-8.2, 3.8, -1, 6, .3, 4.6), plaster), (ring([(-1, 4.6), (6, 4.6), (2.5, 6.1)], -8.2, 3.8), plaster)]
    parts += [(ring([(-1.5, 4.4), (2.5, 6.1), (6.5, 4.4), (6.5, 4.7), (2.5, 6.45), (-1.5, 4.7)], -8.6, 4.2), slate)]
    parts += [(box(x - .7, x + .7, 1.9, 3.1, 6, 7), '#8f989a') for x in (-6.4, -2.2, 2)]
    parts += [(box(-8.2, -1, -6.2, -1, .3, 2.8), low), (ring([(-6.6, 2.7), (-3.6, 3.7), (-.8, 2.7), (-.8, 3), (-3.6, 4), (-6.6, 3)], -8.5, -.7), slate), (ring([(-6.2, 2.8), (-1, 2.8), (-3.6, 3.7)], -8.2, -1), low)]
    for x in (-6.6, -3.8, -1, 1.8): parts += [(box(x - .75, x + .75, -1.12, -.9, 2.95 if x < -.5 else 1.8, 4), GLASS)]
    for x in (-6.9, -4.6, -2.3): parts += [(box(x - .85, x + .85, -6.35, -6.1, .3, 2.2), '#52544f'), (box(x - 1, x + 1, -7, -6.2, .3, .75), '#a8a49a')]
    for x in (2, 4.6):
        parts += [(rod(x, -4.2, .3, 7.5, 1.1), '#c4c6c0'), (Pos(x, -4.2, 7.85) * Cone(1.15, .3, .7), '#969c98')] + [(rod(x, -4.2, z, z + .15, 1.18), IRON_LIGHT) for z in (2.6, 5)]
    parts += [(box(1.6, 5, -4.5, -3.9, 8, 8.25), IRON_LIGHT), (bar((3.3, -4.2, 8), (3.3, 0, 4.4), .4), IRON_LIGHT), (rod(6.2, 5.2, .3, 10.8, .6), '#b0aaa0'), (rod(6.2, 5.2, 9, 9.8, .66), '#e8862c')]
    parts += [(rod(6.6, -.6, .3, 2.6, 1.5), '#8fa3a0'), (rod(6.6, -.6, 2.6, 2.75, 1.6), IRON_LIGHT)]
    for eave, x0, x1, r in (((-1.5, 4.72), -8.5, 4.1, (2.5, 6.47)), ((6.5, 4.72), -8.5, 4.1, (2.5, 6.47)), ((-6.6, 3.02), -8.4, -.8, (-3.6, 4.02)), ((-.8, 3.02), -8.4, -.8, (-3.6, 4.02))):
        parts += [(p, '#3d444a') for p in seams(eave, r, x0, x1, .9)]
    parts += [(p, IRON_LIGHT) for p in gutter(-8.4, -.8, -6.62, 2.8, .3, -1)]
    parts += [(box(x - .5, x + .5, 1.86, 3.14, z, z + .07), IRON) for x in (-6.4, -2.2, 2) for z in (6.3, 6.55, 6.8)]  # louvres
    for x in (2, 4.6):  # ladders up the towers
        parts += [(box(x + s * .22 - .035, x + s * .22 + .035, -5.5, -5.42, .3, 7.6), IRON) for s in (-1, 1)] + [(box(x - .22, x + .22, -5.5, -5.42, z, z + .06), IRON) for z in np.arange(.7, 7.5, .6)]
    parts += [(bar((5.6, -4.2, 1), (6.6, -2, 1), .3), IRON_LIGHT), (box(6.45, 6.75, -2.15, -1.85, .3, 1.15), IRON_LIGHT)]
    parts += [(Pos(x, y, .85) * Rot(0, 90, 0) * Cylinder(.5, 1.1), WHITE) for x, y in ((-7.6, -8), (-6.3, -8), (-5, -8))] + [(Pos(-6.95, -8, 1.72) * Rot(0, 90, 0) * Cylinder(.5, 1.1), WHITE)]  # rolls of paper waiting
    parts += [(box(3.75, 3.9, 1.6, 3.6, .3, 2.9), '#3b3d40')]
    return {'plant': parts}

FIRE_TRUCK = (4.5, 1.3, 3.2)  # the game stretches one unit to these, metres
def fire_truck():  # X forward, metres
    red, white, blind = '#c4241e', '#ece8e0', '#c3c7c4'
    L, W, H = FIRE_TRUCK
    cab, roof, belt, r = L - 2.15, H * .9, H * .47, H * .165
    axles = (-L * .52, L * .66)
    arch = [across(x, 0, r, r * 1.22, 2 * W + 1) for x in axles]
    def cut(shape):
        for a in arch: shape = shape - a
        return shape
    nose = prism([(cab, r * 1.05), (L, r * 1.05), (L, belt), (L - .22, roof), (cab, roof)], -W, W)
    nose = fillet([e for e in nose.edges() if e.center().X > L - .25 and e.center().Z > r * 1.1 and abs(e.center().Y) > W - .01] + nose.edges().filter_by(Axis.Y).group_by(Axis.Z)[-1].sort_by(Axis.X)[-1:], .1)
    body = [(cut(box(-L, cab - .08, -W, W, r * 1.05, roof, .05)), red), (cut(nose), red)]
    body += [(box(-L + .1, L - .15, -W * .7, W * .7, r * .6, r * 1.3), BLACK), (box(L - .12, L + .02, -W, W, r * .75, r * 1.7, .04), white)]
    tilt = lambda z: L - .22 * (z - belt) / (roof - belt)
    body += [(prism([(tilt(belt + .08) - .1, belt + .08), (tilt(belt + .08) + .02, belt + .08), (tilt(roof - .12) + .02, roof - .12), (tilt(roof - .12) - .1, roof - .12)], -W * .88, W * .88), GLASS)]
    body += [(box(L - .06, L + .03, -W * .5, W * .5, r * 1.9, belt - .08), BLACK)] + [(Pos(L, s * W * .74, r * 2.2) * Rot(0, 90, 0) * Cylinder(R, d), c) for s in (-1, 1) for R, d, c in ((.15, .08, STEEL), (.12, .12, WHITE))]
    body += [(box(L - .04, L + .02, s * W * .9 - .06, s * W * .9 + .06, r * 1.95, r * 2.4), '#f0a030') for s in (-1, 1)] + [(box(L, L + .05, -W * .45, W * .45, z, z + .035), STEEL) for z in np.linspace(r * 2, belt - .16, 4)]
    body += [(box(L + .01, L + .04, -.3, .3, r * 1.05, r * 1.05 + .13), WHITE)] + [(bar((L - .1, y, belt + .1), (L - .2, y + .5, belt + .3), .03), BLACK) for y in (-.75, .15)]
    for s in (-1, 1):
        side = lambda x0, x1, z0, z1, d=.02: box(x0, x1, s * W - d, s * W + d, z0, z1)
        body += [(side(cab + .95, L - .3, belt + .04, roof - .14), GLASS), (side(cab + .12, cab + .82, belt + .04, roof - .14), GLASS)]
        body += [(side(cab + .875, cab + .895, r * 1.3, roof - .1, .03), '#8d1914'), (side(cab + .7, cab + .82, belt - .12, belt - .07, .05), BLACK), (side(L - .5, L - .38, belt - .12, belt - .07, .05), BLACK)]
        for x in axles:  # trims follow the wheel arches, mud flaps hang behind the wheels
            trim = across(x, s * W, r, r * 1.36, .07) - across(x, s * W, r, r * 1.22, .2) - box(x - 2, x + 2, -W - 1, W + 1, -1, r * 1.05)
            body += [(trim, BLACK), (box(x - r * 1.3, x - r * 1.3 + .04, s * (W - .2) - .17, s * (W - .2) + .17, r * .35, r * 1.1), RUBBER)]
        body += [(box(cab + .2, cab + .75, s * (W - .02) - .1, s * (W - .02) + .1, r * .62, r * .72), STEEL)]  # the step under the crew door
        n = 3; wide = (cab - .25 + L - .1) / n
        for i in range(n):  # roller shutters with their slats and bar
            x0 = -L + .12 + i * wide; low = r * 2.45 if x0 - .2 < axles[0] < x0 + wide + .2 else r * 1.35
            body += [(side(x0, x0 + wide - .1, low, roof - .2, .025), blind), (side(x0, x0 + wide - .1, low + .02, low + .08, .05), BLACK)]
            body += [(side(x0, x0 + wide - .1, z, z + .02, .035), '#979c99') for z in np.arange(low + .22, roof - .25, .16)]
        body += [(side(cab + .02, L - .02, belt - .32, belt - .2, .025), white)]
        body += [(box(L - .2, L - .08, s * (W + .16) - .1, s * (W + .16) + .1, belt + .1, belt + .5), BLACK), (bar((L - .14, s * W * .95, belt + .42), (L - .14, s * (W + .1), belt + .42), .05), BLACK)]
        body += [(box(-L - .03, -L + .03, s * W * .85 - .1, s * W * .85 + .1, r * 1.4, r * 1.4 + .3), RED), (box(-L + .1, cab - .2, s * W * .96 - .03, s * W * .96 + .03, roof, roof + .07), blind)]
        body += [(bar((-L + .15, s * .26, roof + .16), (cab + .35, s * .26, roof + .16), .07), '#d8dad4')]
    body += [(box(x - .03, x + .03, -.26, .26, roof + .13, roof + .19), '#d8dad4') for x in np.arange(-L + .35, cab + .3, .34)] + [(box(x - .05, x + .05, -.4, .4, roof, roof + .13), IRON) for x in (-L + .7, cab - .6)]
    body += [(box(-L - .025, -L + .02, -W * .72, W * .72, r * 1.35, roof - .2), blind), (rod(-L * .2, W * .62, roof, roof + .3, .12), IRON), (bar((-L * .2, W * .62, roof + .28), (-L * .2 + .75, W * .62, roof + .4), .1), RED)]
    body += [(box(cab + .78, cab + 1.02, -W * .8, W * .8, roof - .01, roof + .07), IRON)]
    wheels = {}
    for axle, x in zip(('r', 'f'), axles):
        for s in (-1, 1):
            tyre = across(x, s * (W - .17), r, r, .32) - across(x, s * (W + .02), r, r * .6, .2)
            parts = [(chamfer([e for e in tyre.edges() if abs(e.length - 2 * math.pi * r) < .01], .05), RUBBER), (across(x, s * (W - .1), r, r * .58, .1), STEEL), (across(x, s * (W - .03), r, r * .2, .12), IRON_LIGHT)]
            parts += [(across(x + r * .38 * math.cos(a), s * (W - .04), r + r * .38 * math.sin(a), .03, .06), IRON) for a in np.arange(0, 2 * math.pi, math.pi / 4)]
            pivot = (x, s * (W - .17), r)
            local = Pos(*(-c for c in pivot))
            wheels['wheel_' + axle + ('l' if s > 0 else 'r')] = ([(local * shape, colour) for shape, colour in parts], pivot)
    return {'body': body, **wheels, 'lamp': [(chamfer(box(cab + .72, cab + 1.08, s * W * .5 - .32, s * W * .5 + .32, roof + .06, H).edges().group_by(Axis.Z)[-1], .08), WHITE) for s in (-1, 1)]}

# --- The foresters' car, metres ---------------------------------------------------------------------------------------
def forester_car():
    paint, light, dark, trim = GREEN, '#38684a', '#1f3f28', '#24332a'
    axles, r = (1.35, -1.35), .42
    wells = [across(x, 0, r, .54, 3) for x in axles]
    def cut(shape):
        for w in wells: shape = shape - w
        return shape
    # Tub, bonnet and cabin are drawn as side profiles, rounded along the length, then opened for the wheels.
    tub = prism([(-2.15, .5), (-2.05, .4), (2.0, .4), (2.18, .52), (2.2, .9), (2.1, 1.08), (.95, 1.2), (.95, 1.24), (-2.15, 1.24)], -.9, .9)
    tub = fillet([e for e in tub.edges().filter_by(lambda e: abs(abs(e.center().Y) - .9) < 1e-6) if e.center().Z > .95], .07)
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
            flare = across(x, s * .92, r, .63, .12) - across(x, s * .92, r, .54, .2) - box(x - 1, x + 1, -2, 2, -1, .42)
            body.append((flare, trim))
            body.append((box(x - .62, x - .57, s * .82 - .11, s * .82 + .11, .26, .5), RUBBER))
        body += [(box(x - .012, x + .012, s * .9 - .01, s * .9 + .012, .56, 1.18), dark) for x in (-.74, -.17, .72)]
        body += [(box(-.74, .72, s * .905 - .012, s * .905 + .012, .74, .78), dark)]
        body += [(box(x - .09, x + .09, s * .9 - .01, s * .9 + .035, 1.06, 1.1), BLACK) for x in (-.32, .5)]
        body += [(bar((-.72, s * .96, .36), (.72, s * .96, .36), .1, .05), BLACK)] + [(bar((x, s * .7, .42), (x, s * .96, .36), .05), BLACK) for x in (-.5, .5)]
        body += [(fillet(box(.6, .76, s * 1.03 - .11, s * 1.03 + .11, 1.24, 1.44).edges().filter_by(Axis.Y), .04), BLACK), (bar((.68, s * .84, 1.27), (.68, s * .98, 1.3), .04), BLACK)]
        lamp = Pos(2.19, s * .62, .84) * Rot(0, 90, 0)
        body += [(lamp * Cylinder(.135, .06), BLACK), (lamp * Pos(0, 0, .03) * Cylinder(.11, .05), WHITE), (box(2.16, 2.215, s * .62 - .1, s * .62 + .1, .62, .68), '#f0a030')]
        body += [(box(-2.2, -2.13, s * .78 - .07, s * .78 + .07, .86, 1.12), RED), (box(-2.2, -2.13, s * .78 - .07, s * .78 + .07, .78, .85), '#f0a030')]
        body += [(Pos(2.33, s * .74, .55) * Rot(0, 90, 0) * Cylinder(.05, .03), '#f7ecc0')]
    body += [(box(2.17, 2.215, -.45, .45, .7, .98), BLACK)] + [(box(2.2, 2.235, y - .025, y + .025, .72, .96), STEEL) for y in np.linspace(-.36, .36, 7)]
    for x0, x1 in ((2.12, 2.33), (-2.33, -2.12)):
        bumper = box(x0, x1, -.88, .88, .44, .64)
        body.append((fillet(bumper.edges().filter_by(Axis.Z), .07), BLACK))
    body += [(box(2.32, 2.345, -.24, .24, .5, .6), WHITE), (box(-2.345, -2.32, .3, .72, .5, .6), WHITE)]
    body += [(chamfer(prism([(1.02, 1.17), (1.92, 1.07), (1.92, 1.125), (1.02, 1.225)], -.42, .42).edges().group_by(Axis.Z)[-1], .015), light)]  # bonnet bulge
    body += [(box(1.05, 1.95, s * .79 - .008, s * .79 + .008, 1.06, 1.13), dark) for s in (-1, 1)]
    # Snorkel along the windscreen pillar, roof rack with its feet, spare wheel on the tail gate.
    body += [(bar((1.2, -.9, 1.05), (.94, -.93, 1.24), .08), BLACK), (bar((.94, -.93, 1.22), (.6, -.8, 1.98), .08), BLACK), (box(.56, .72, -.86, -.74, 1.95, 2.1, .02), BLACK)]
    body += [(bar((x, -.62, 2.1), (x, .62, 2.1), .04), BLACK) for x in np.linspace(-1.8, .35, 7)] + [(bar((-1.85, s * .64, z), (.4, s * .64, z), .045), BLACK) for s in (-1, 1) for z in (2.1, 2.2)]
    body += [(bar((x, -.64, 2.2), (x, .64, 2.2), .045), BLACK) for x in (-1.85, .4)] + [(box(x - .025, x + .025, s * .64 - .025, s * .64 + .025, 1.97, 2.22), BLACK) for x in (-1.7, -.7, .3) for s in (-1, 1)]
    spare = Pos(-2.28, 0, .98) * Rot(0, 90, 0)
    body += [(spare * (chamfer(Cylinder(.38, .22).edges(), .05) - Pos(0, 0, -.1) * Cylinder(.22, .12)), RUBBER), (spare * Pos(0, 0, -.03) * Cylinder(.21, .06), STEEL)]
    nodes = {'body': body, 'beacon': [(rod(.25, 0, 2.0, 2.26, .05), BLACK), (chamfer(rod(.25, 0, 2.24, 2.44, .12).edges().group_by(Axis.Z)[-1], .05), '#f0aa28')]}
    tyre = chamfer(across(0, 0, 0, r, .27).edges(), .045) - across(0, 0, 0, .25, .3)
    lugs = [(Rot(0, a, 0) * Pos(r - .012, y, 0) * Box(.05, .1, .05), '#17181a') for k, a in enumerate(range(0, 360, 30)) for y in ((-.07, .07)[k % 2],)]
    hub = across(0, 0, 0, .25, .16) - Compound([Rot(0, a, 0) * Pos(.165, 0, 0) * Box(.075, .4, .075) for a in range(0, 360, 60)])
    for n, (x, y) in {'wheel_fl': (1.35, .82), 'wheel_fr': (1.35, -.82), 'wheel_rl': (-1.35, .82), 'wheel_rr': (-1.35, -.82)}.items():
        nodes[n] = ([(tyre, RUBBER), (hub, STEEL), (across(0, 0, 0, .07, .24), IRON_LIGHT)] + lugs, (x, y, r))
    return nodes

# --- A site's roof truss, tiles: it spans Y about the middle of the wall crown ----------------------------------------
def roof_truss():
    half, rise, w = .53, .2, .022
    foot = lambda y: rise * (1 - abs(y) / half)
    parts = [(bar((0, -half, .012), (0, half, .012), w, .024), '#b88654')]
    for s in (-1, 1):
        parts.append((bar((0, s * (half + .03), foot(half + .03) + .012), (0, 0, rise + .012), w, .026), '#b88654'))
        parts += [(bar((0, s * .18, .02), (0, s * .34, foot(.34) + .005), w * .8, .016), LARCH), (bar((0, s * .18, .02), (0, s * .015, rise - .005), w * .8, .016), LARCH)]
        parts.append((box(-.015, .015, s * .5 - .025, s * .5 + .025, .004, .03), STEEL))  # nail plates over the joints
    return {'truss': parts + [(box(-.015, .015, -.022, .022, rise - .03, rise + .012), STEEL)]}

# --- Yards round the buildings, metres --------------------------------------------------------------------------------
def dome(r, h, x=0, y=0, turn=0):
    """A clipped shrub: eight-sided storeys, so it matches the low-poly trees."""
    rings = [(.78, 0), (1, .38), (.72, .78), (.3, 1)]
    face = lambda k, z: Pos(x, y, z * h) * Rot(0, 0, turn) * RegularPolygon(r * k, 8)
    return [loft([face(*a), face(*b)], ruled=True) for a, b in zip(rings, rings[1:])]
HEDGE, HEDGE_TOP, SOIL = '#4c7636', '#5e8a40', '#5a4632'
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
    return {'shrub': [(low, HEDGE), (middle, '#557f3b'), (top, HEDGE_TOP)]}
def yard_gatepost():
    return {'post': [(box(-.4, .4, -.4, .4, -.2, 1.35), '#d4cbb6'), (loft_box((-.5, .5, -.5, .5, 1.35), (-.12, .12, -.12, .12, 1.7)), '#a84e36')]}
def yard_lamp():  # the arm reaches along X, over the drive
    return {'lamp': [(box(-.2, .2, -.2, .2, 0, .3), IRON), (rod(0, 0, .3, 5.6, .07), IRON), (box(-.07, 1.3, -.05, .05, 5.5, 5.62), IRON), (box(.7, 1.45, -.14, .14, 5.38, 5.5), IRON), (box(.8, 1.35, -.1, .1, 5.32, 5.38), '#ffeeb4')]}
def yard_flowers():  # a bed four metres long, centred
    parts = [(box(-2, 2, -.45, .45, 0, .12), SOIL)]
    for i in range(9):
        parts.append((Pos(-1.7 + i * .425, .16 * (-1) ** i, .3) * Rot(0, 0, 20 * i) * chamfer(Box(.42, .42, .4).edges().group_by(Axis.Z)[-1], .13), ('#d2543c', '#efc75a', '#e9e2d0')[i % 3]))
    return {'bed': parts}
def yard_log():  # a stop or divider one metre long, stretched to size
    return {'log': [(Pos(0, 0, .16) * Rot(0, 90, 0) * extrude(RegularPolygon(.17, 8), 1), '#6c5034')]}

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
    'power-plant': (power_plant, .1, .05, .5), 'paper-mill': (paper_mill, .1, .05, .5),
    'roof-truss': (roof_truss, 1, .002, 1), 'forester-car': (forester_car, 1, .02, .7), 'fire-truck': (fire_truck, 1 / np.array(FIRE_TRUCK), .02, .8) }

def mesh(shape, scale, tolerance, angle):
    points, faces = shape.tessellate(tolerance, angle)
    p = np.array([(v.X, v.Y, v.Z) for v in points]) * scale
    t = p[np.array(faces, int)]
    n = np.cross(t[:, 1] - t[:, 0], t[:, 2] - t[:, 0]); size = np.linalg.norm(n, axis=1); keep = size > 1e-14
    return t[keep], n[keep] / size[keep, None]

def write(name, maker, scale, tolerance, angle):
    nodes, blob, views, accessors, gltf_nodes, meshes, colours, solids, triangles = maker(), bytearray(), [], [], [], [], [], [], 0
    def accessor(data, kind, component, limits=False):
        while len(blob) % 4: blob.append(0)
        views.append({'buffer': 0, 'byteOffset': len(blob), 'byteLength': data.nbytes}); blob.extend(data.tobytes())
        a = {'bufferView': len(views) - 1, 'componentType': component, 'count': len(data), 'type': kind}
        if limits: a |= {'min': data.min(0).tolist(), 'max': data.max(0).tolist()}
        accessors.append(a); return len(accessors) - 1
    for node, parts in nodes.items():
        parts, origin = parts if isinstance(parts, tuple) else (parts, (0, 0, 0))
        groups = {}
        for shape, colour in parts:
            assert shape.is_valid and shape.solids() and all(s.volume > 0 and s.is_valid for s in shape.solids()), (name, node, colour)
            groups.setdefault(colour, []).append(mesh(shape, scale, tolerance, angle))
            solid = Pos(*origin) * shape; solid.color = Color(colour); solid.label = node; solids.append(solid)
        primitives = []
        for colour, items in groups.items():
            t = np.concatenate([i[0] for i in items]); n = np.repeat(np.concatenate([i[1] for i in items]), 3, axis=0); triangles += len(t)
            up = lambda v: np.stack([v[:, 0], v[:, 2], -v[:, 1]], 1).astype('<f4')  # glTF is Y up
            if colour not in colours: colours.append(colour)
            primitives.append({'attributes': {'POSITION': accessor(up(t.reshape(-1, 3)), 'VEC3', 5126, True), 'NORMAL': accessor(up(n), 'VEC3', 5126)},
                               'indices': accessor(np.arange(len(t) * 3, dtype='<u4'), 'SCALAR', 5125), 'material': colours.index(colour)})
        meshes.append({'name': node, 'primitives': primitives})
        gltf_nodes.append({'name': node, 'mesh': len(meshes) - 1, 'translation': [float(k) for k in (origin * np.ones(3) * scale)[[0, 2, 1]] * (1, 1, -1)]})
    materials = [{'name': c, 'pbrMetallicRoughness': {'baseColorFactor': [int(c[i:i + 2], 16) / 255 for i in (1, 3, 5)] + [1], 'metallicFactor': 0, 'roughnessFactor': .9}} for c in colours]
    while len(blob) % 4: blob.append(0)
    text = json.dumps({'asset': {'version': '2.0', 'generator': 'ForesTycoon tools/cad/build_models.py'}, 'scene': 0, 'scenes': [{'nodes': list(range(len(gltf_nodes)))}],
                       'nodes': gltf_nodes, 'meshes': meshes, 'materials': materials, 'accessors': accessors, 'bufferViews': views, 'buffers': [{'byteLength': len(blob)}]}, separators=(',', ':')).encode()
    text += b' ' * (-len(text) % 4)
    OUT.mkdir(parents=True, exist_ok=True); STEP.mkdir(exist_ok=True)
    (OUT / f'{name}.glb').write_bytes(struct.pack('<III', 0x46546C67, 2, 28 + len(text) + len(blob)) + struct.pack('<II', len(text), 0x4E4F534A) + text + struct.pack('<II', len(blob), 0x004E4942) + blob)
    export_step(Compound(children=solids, label=name), str(STEP / f'{name}.step'))
    if library := os.environ.get('FORESTYCOON_CONTENT_DIR'):  # the game reads this copy first, so it must not fall behind
        for file, folder in ((OUT / f'{name}.glb', 'models'), (STEP / f'{name}.step', 'step')):
            (Path(library) / 'own' / folder).mkdir(parents=True, exist_ok=True); shutil.copyfile(file, Path(library) / 'own' / folder / file.name)
    if name == 'rail-crossing': crossing_assembly()
    print(f'{name}: {triangles} triangles, {(OUT / f"{name}.glb").stat().st_size // 1024} KB')

if __name__ == '__main__':
    for name in sys.argv[1:] or MODELS: write(name, *MODELS[name])
