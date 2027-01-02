"""Sets the stance of a two-legged figure right in all its clips, and saves the file: the head looks round without leaning, a standing
leg is nearly straight, no sole goes under the ground, nor a knee or a tool: for those the hips and the tool rise together. Feet stay where they are, so the pace of a gait does not change; work done
kneeling keeps its hips and hands. Meant for clips that have not been through it: each run moves the head a little nearer to straight on.

    blender -b man.blend --python-exit-code 1 --python stance.py -- [clip ...]
"""
import math, sys
from pathlib import Path
import bpy
import numpy as np
from mathutils import Matrix, Quaternion, Vector
sys.path.insert(0, str(Path(__file__).parent))
from figure import PACE, STANDING, bend, frame, of_bone, parts, points, use

KNEE, LOOK, BACK = math.radians(7), math.radians(65), .035  # of a standing leg; the furthest the head turns from the chest; hips over the feet
UP = Vector((0, 0, 1)); HALVES = {'leg': 'groin', 'shin': 'knee'}  # helper bones that take half the turn of their neighbour
rig, mesh = parts(); P = rig.pose.bones; R0 = {b.name: b.matrix_local.to_quaternion() for b in rig.data.bones}
def world(b): return P[b].matrix.to_quaternion() @ R0[b].inverted()
def ramp(x, a, b): t = max(0, min(1, (x - a) / (b - a))); return t * t * (3 - 2 * t)
def smooth(v, loop, n=2):
    return np.mean([near(v, k, loop) for k in range(-n, n + 1)], axis=0)
def near(v, k, loop):
    """The values k frames on."""
    m = len(v) - 1; return np.array([v[(i + k) % m] if loop else v[max(0, min(m, i + k))] for i in range(m + 1)])
def key(b, turn, at):
    """turn: against the parent, in the axes of the figure."""
    q = R0[b].inverted() @ turn @ R0[b]; old = P[b].rotation_quaternion
    P[b].rotation_quaternion = -q if q.dot(old) < 0 else q; P[b].keyframe_insert('rotation_quaternion', frame=at)

def head(at):
    chest, was = world('chest'), world('head'); ahead = was @ Vector((1, 0, 0)); sure = 1 - ramp(abs(ahead.z), .6, .85)
    if sure == 0: return  # it looks straight down at its work
    near = chest @ Vector((1, 0, 0)); yaw0 = math.atan2(near.y, near.x); yaw = math.remainder(math.atan2(ahead.y, ahead.x) - yaw0, math.tau)
    yaw = yaw0 + LOOK * math.tanh(yaw / LOOK); flat = math.hypot(ahead.x, ahead.y)
    x = Vector((math.cos(yaw) * flat, math.sin(yaw) * flat, ahead.z)).normalized(); y = UP.cross(x).normalized()
    lean = .1 * math.asin(max(-1, min(1, (was @ Vector((0, 1, 0))).z))); y = Quaternion(x, lean) @ y
    now = was.slerp(Matrix((x, y, x.cross(y))).transposed().to_quaternion(), sure)
    turn = chest.inverted() @ now; neck = (chest.inverted() @ world('neck')).slerp(Quaternion().slerp(turn, .45), sure)
    key('neck', neck, at); key('head', neck.inverted() @ turn, at)

def leg(s, hip, ankle, was, at):
    """Two bones from hip to ankle, the knee in the plane it was in."""
    (h0, k0, a0), thigh, shin, foot, hips = was; a, b = (k0 - h0).length, (a0 - k0).length
    far = ankle - hip; d = min(far.length, (a + b) * .9999); x = far.normalized(); across = (k0 - h0).cross(a0 - k0)
    up = across.cross(x).normalized(); up = up if up.dot(k0 - h0) >= 0 else -up
    along = (a * a - b * b + d * d) / (2 * d); knee = hip + x * along + up * math.sqrt(max(0, a * a - along * along))
    def axes(u): v = (across - u * across.dot(u)).normalized(); return Matrix((u, v, u.cross(v))).transposed()
    def turned(new, old): return (axes(new.normalized()) @ axes(old.normalized()).transposed()).to_quaternion()
    thigh2 = turned(knee - hip, k0 - h0) @ thigh; shin2 = turned(hip + x * d - knee, a0 - k0) @ shin
    for b, turn in (('leg', hips.inverted() @ thigh2), ('shin', thigh2.inverted() @ shin2)):
        key(b + s, turn, at); key(HALVES[b] + s, Quaternion().slerp(turn, .5), at)
    key('foot' + s, shin2.inverted() @ foot, at)

def mend(action):
    use(rig, action); last = round(action.frame_range[1]); name = action.name; loop = name not in ('choke', 'unhook', 'limb', 'buck')
    was, root, stand, tool = [], [], [], []
    for i in range(last + 1):
        frame(i); tool.append(P['tool'].matrix.copy()); root.append(P['hips'].matrix.translation.copy()); stand.append(1 - ramp(min(bend(rig, 'L'), bend(rig, 'R')), 30, 60))
        was.append({s: (tuple(P[b + s].head.copy() for b in ('leg', 'shin', 'foot')), world('leg' + s), world('shin' + s), world('foot' + s), world('hips')) for s in 'LR'})
    gait = name in PACE; back = np.array([0 if gait else BACK * w for w in stand]); rise = np.zeros(last + 1); heave = np.zeros(last + 1); lift = {s: np.zeros(last + 1) for s in 'LR'}
    def room(i, s):
        """How far the hips can rise until this leg is as straight as a standing one should be."""
        (h, k, a) = was[i][s][0]; u, v = (k - h).length, (a - k).length; reach = math.sqrt(u * u + v * v + 2 * u * v * math.cos(KNEE)); h = h - Vector((back[i], 0, 0))
        flat = math.hypot(a.x - h.x, a.y - h.y); return a.z + lift[s][i] + math.sqrt(max(0, reach * reach - flat * flat)) - h.z - heave[i]
    def pose():
        for i in range(last + 1):
            frame(i); m = P['hips'].matrix.copy(); move = Vector((-back[i], 0, rise[i] + heave[i])); m.translation = root[i] + move; P['hips'].matrix = m
            P['hips'].keyframe_insert('location', frame=i); head(i) if first else None
            if heave.any(): t = tool[i].copy(); t.translation.z += heave[i]; P['tool'].matrix = t; P['tool'].keyframe_insert('location', frame=i)
            for s in 'LR': leg(s, was[i][s][0][0] + move, was[i][s][0][2] + Vector((0, 0, lift[s][i])), was[i][s], i)
    soles = {s: of_bone(mesh, {'foot' + s, 'toe' + s}) for s in 'LR'}; saw = of_bone(mesh, {'tool'}); rest = ~(soles['L'] | soles['R'] | saw); first = True
    for _ in range(4):
        free = np.array([min(room(i, 'L'), room(i, 'R')) for i in range(last + 1)])
        if name == 'haul': pass  # leans into the rope on bent legs
        elif gait: rise = np.full(last + 1, max(0, free.min()))
        else: rise = np.minimum(smooth(np.maximum(free, 0) * stand, loop), np.maximum(free, 0))
        pose(); first = False; deep = 0; low = []
        for i in range(last + 1): frame(i); at = points(mesh); low.append(max(-.005 - at[rest, 2].min(), -.01 - at[saw, 2].min() if saw.any() and tool[i].to_scale().x > .5 else 0, 0))
        if max(low) > .004:   # a felling cut stays level, so it rises as a whole
            deep = max(low); heave += np.full(last + 1, deep) if name == 'fell' else np.maximum(smooth(np.max([near(low, k, loop) for k in range(-4, 5)], axis=0), loop, 4), low)
        for s in 'LR':
            low = []
            for i in range(last + 1): frame(i); low.append(points(mesh)[soles[s], 2].min())
            under = np.maximum(0, -np.array(low)); deep = max(deep, under.max())
            if under.max() > .003: lift[s] += smooth(np.max([near(under, k, loop) for k in (-1, 0, 1)], axis=0), loop, 1)
        if deep <= .003: break
    print(f'{name}: hips up to {100 * (rise + heave).max():.1f} cm higher, soles lifted up to {100 * max(lift[s].max() for s in "LR"):.1f} cm')

wanted = sys.argv[sys.argv.index('--') + 1:] if '--' in sys.argv else []
for a in list(bpy.data.actions):
    if not wanted or a.name in wanted: mend(a)
bpy.ops.wm.save_mainfile(compress=True)
