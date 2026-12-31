"""The base movements of the game's own machines, written into their GLB files as named glTF clips the engine plays with
AnimatedGlbModel.Pose.Evaluate(clip, time). build_models.py calls apply() for every model it writes; models that come from
elsewhere (the old lorry, the Timberjacks) get their clips from the command line:

    python tools/cad/animate_models.py own/models/truck-old.glb own/models/timberjack.glb ...

One rhythm holds the machines together, that of the game's own forwarder clip: a working cycle lasts CYCLE seconds, a load is
gripped at GRIP and handed over at RELEASE of it, and whoever receives it shows it from that moment on. So clips started
together fit: the crane lets go of a log just when the deck shows a new one. Every wheel rolls at SPEED.
Clips: drive (drive_empty: without the load), steer (a sweep from full left to full right: its time is the steering angle), deploy and stow, load, unload and
feed (cranes; load_bundle and unload_bundle carry several logs), grip (a sweep of the claws from open to shut), pick and place (half a cycle each), work (process machines), tip, weigh.
Frame of all numbers here: X forward, Y left, Z up, metres; translations are offsets from the node's rest.
"""
import json, math, struct, sys
from pathlib import Path
import numpy as np

CYCLE, GRIP, RELEASE, SPEED = 8.0, .32, .77, 4.0
LOOPS = {'drive', 'drive_empty', 'load', 'unload', 'load_bundle', 'unload_bundle', 'feed', 'work', 'work_saw'}  # the rest run once, or are swept by hand
AXIS = {'x': (1, 0, 0), 'y': (0, 0, -1), 'z': (0, 1, 0)}  # as glTF names them: Y up

# --- Tracks: (times, values, interpolation) ------------------------------------------------------------------------------
def smooth(keys, t):
    """The value at t, eased from key to key."""
    if t <= keys[0][0]: return np.array(keys[0][1], float)
    for (a, u), (b, v) in zip(keys, keys[1:]):
        if t <= b: k = (t - a) / (b - a); return np.array(u, float) + (np.array(v, float) - np.array(u, float)) * k * k * (3 - 2 * k)
    return np.array(keys[-1][1], float)
def ease(keys, n=8):
    """Eased keys written out as short straight pieces, for the engine blends linearly."""
    out = [keys[0]]
    for (a, u), (b, v) in zip(keys, keys[1:]):
        steps = n if np.any(np.array(u) != np.array(v)) else 1
        out += [(a + (b - a) * i / steps, smooth(keys, a + (b - a) * i / steps)) for i in range(1, steps + 1)]
    return out
def quaternion(axis, degrees):
    a = math.radians(degrees) / 2; return np.array([*(np.array(AXIS[axis]) * math.sin(a)), math.cos(a)])
def times(q, p):
    """Turn p first, then q."""
    (x, y, z, w), (a, b, c, d) = q, p
    return np.array([w * a + x * d + y * c - z * b, w * b - x * c + y * d + z * a, w * c + x * b - y * a + z * d, w * d - x * a - y * b - z * c])
def turn(axis, keys):
    """Degrees about one axis; steps over a third of a turn are split, as the engine takes the short way round."""
    out = [keys[0]]
    for (a, u), (b, v) in zip(keys, keys[1:]):
        n = max(1, math.ceil(abs(float(v) - float(u)) / 120)); out += [(a + (b - a) * i / n, float(u) + (float(v) - float(u)) * i / n) for i in range(1, n + 1)]
    return [t for t, _ in out], [quaternion(axis, float(v)) for _, v in out], 'LINEAR'
def spin(axis, turns, duration): return turn(axis, [(0, 0), (duration, 360 * turns)])
def move(keys): return [t for t, _ in keys], [np.array(v, float)[[0, 2, 1]] * (1, 1, -1) for _, v in keys], 'LINEAR'
def show(keys): return [t for t, _ in keys], [(float(v),) * 3 for _, v in keys], 'STEP'
def shrink(axis, keys): return [t for t, _ in keys], [[max(1e-4, float(v)) if i == 'xzy'.index(axis) else 1.0 for i in range(3)] for _, v in keys], 'LINEAR'
def flow(step, period, duration):
    """Lumps on a belt: one step on, back again unseen."""
    n = round(duration / period); return move([k for i in range(n) for k in ((i * period, (0, 0, 0)), ((i + 1) * period - 1e-3, step))])

# --- Log grapples --------------------------------------------------------------------------------------------------------
# A tine (sideways, height) about its pivot, for a grapple of size 1; build_models.py draws the claws from the same outline.
TINE = [(-.06, .07), (.2, .03), (.42, -.18), (.51, -.5), (.43, -.82), (.2, -1.05), (-.12, -1.17), (-.08, -1.08), (.13, -.96), (.32, -.76), (.38, -.5), (.31, -.26), (.13, -.11), (-.06, -.07)]
PIVOT, HEAD, PIN = (.28, -.74), (.36, -.82), (-.9, .06)  # of a claw; half width and underside of the head; height and radius of the pin under it
OPEN, FOLDED, SHUT = 42, 8, -52
def grasp(k, r, n):
    """How n logs of radius r lie in a grapple of size k: their places (sideways, height) about its hanging point, and the angle at
    which the claws meet them. One log is drawn up to the head and the tines close past each other below it; a bundle fills the
    claws and holds them further apart."""
    lie = np.array({1: [(0, 0)], 2: [(-r, 0), (r, 0)], 3: [(-r, 0), (r, 0), (0, 3 ** .5 * r)]}[n]); drop = .8 * k
    def free(p): return np.hypot(p[0], p[1] - PIN[0] * k) >= r + PIN[1] * k and (abs(p[0]) > HEAD[0] * k + r or p[1] + r <= HEAD[1] * k)
    while not all(free(p - (0, drop)) for p in lie): drop += .002
    def gap(angle, lie):
        a = math.radians(angle); t = np.array(TINE) * k; t = np.stack([t[:, 0] * math.cos(a) - t[:, 1] * math.sin(a), t[:, 0] * math.sin(a) + t[:, 1] * math.cos(a)], 1) + np.array(PIVOT) * k
        best = (9, None)
        for p in np.concatenate([lie, lie * (-1, 1)]):  # the other claw is the mirror image
            for u, v in zip(t, np.roll(t, -1, 0)):
                q = u + (v - u) * np.clip(np.dot(p - u, v - u) / np.dot(v - u, v - u), 0, 1); d = float(np.linalg.norm(p - q)) - r
                if d < best[0]: best = (d, float(q[1] - p[1]))
        return best
    for lower in np.arange(.004, .4, .01):  # as high as the claws still reach under the wood
        at, angle = lie - (0, drop + lower), OPEN
        while gap(angle - .5, at)[0] > -.003 and angle > SHUT: angle -= .5
        near, height = gap(angle, at)
        if near < .03 and height < -.3 * r: return at, angle
    raise AssertionError(f'{n} logs of {r} m are not held by a grapple of size {k}')

# --- Cranes ----------------------------------------------------------------------------------------------------------------
def course(keys, t):
    """A curve through all keys that keeps moving past them without overshoot (monotone cubic): speed changes gently, as with a
    practised hand on the levers."""
    x = np.array([k for k, _ in keys], float); y = np.array([np.atleast_1d(v) for _, v in keys], float); h = np.diff(x)[:, None]; d = np.diff(y, axis=0) / h
    m = np.zeros_like(y); a, b = d[:-1], d[1:]; w, v = 2 * h[1:] + h[:-1], h[1:] + 2 * h[:-1]; same = a * b > 0
    m[1:-1] = np.where(same, (w + v) / (w / np.where(same, a, 1) + v / np.where(same, b, 1)), 0)
    i = int(np.clip(np.searchsorted(x, t, 'right') - 1, 0, len(x) - 2)); H = h[i, 0]; k = float(np.clip((t - x[i]) / H, 0, 1))
    return (1 + 2 * k) * (1 - k) ** 2 * y[i] + k * (1 - k) ** 2 * H * m[i] + k * k * (3 - 2 * k) * y[i + 1] + k * k * (k - 1) * H * m[i + 1]
class Crane:
    """Column, boom, stick and hanging grapple. at() gives the turns that bring the grapple's hanging point to (bearing in degrees,
    distance, height) about the column, the logs lying along the bearing yaw; lean tips it out of plumb, (outwards, sideways)."""
    def __init__(self, rest):
        self.rest = rest; self.root = 'upper' if 'upper' in rest else 'crane'
        c, b, s, g = (np.array(rest[n], float) for n in (self.root, 'boom', 'stick', 'grapple')); self.g = g
        self.size = (rest['claw_l'][1] - g[1]) / PIVOT[0]; self.side = b[1] - c[1]; self.sign = 1 if g[0] > b[0] else -1
        self.foot = np.array([b[0] - c[0], b[2]]); self.links = np.hypot(*(s - b)[[0, 2]]), np.hypot(*(g - s)[[0, 2]])
        self.bearings = math.atan2(s[2] - b[2], s[0] - b[0]), math.atan2(g[2] - s[2], g[0] - s[0])
        self.road = (0 if self.sign > 0 else 180, np.hypot(g[0] - c[0], self.side), g[2])  # as drawn, unless told otherwise
    def slew(self, bearing, distance): return bearing - math.degrees(math.atan2(self.side, self.sign * math.sqrt(distance ** 2 - self.side ** 2)))
    def at(self, bearing, distance, height, yaw, lean=(0, 0)):
        slew = self.slew(bearing, distance); d = np.array([self.sign * math.sqrt(distance ** 2 - self.side ** 2), height]) - self.foot; D = float(np.hypot(*d)); a, b = self.links
        assert abs(a - b) < D < a + b, f'out of reach: {bearing:.0f} deg, {distance:.2f} m, {height:.2f} m'
        bend = math.acos((D * D + a * a - b * b) / (2 * D * a)); way = math.atan2(d[1], d[0])
        first = max((way + bend, way - bend), key=math.sin); tip = d - a * np.array([math.cos(first), math.sin(first)]); second = math.atan2(tip[1], tip[0])
        u, v = (math.degrees((new - old + math.pi) % (2 * math.pi) - math.pi) for new, old in zip((first, second), self.bearings))
        hang = times(times(quaternion('y', v - lean[0]), quaternion('x', lean[1])), quaternion('z', yaw - slew))
        return {self.root: quaternion('z', slew), 'boom': quaternion('y', -u), 'stick': quaternion('y', u - v), 'grapple': hang}
    def tracks(self, pose, duration, step=.1):
        """pose(t) are the arguments of at(); the four joints follow it."""
        t = np.linspace(0, duration, round(duration / step) + 1); made = [self.at(*pose(k)) for k in t]
        return {n: {'rotation': (t.tolist(), [p[n] for p in made], 'LINEAR')} for n in made[0]}
def claws(keys): return {'claw_l': {'rotation': turn('x', keys)}, 'claw_r': {'rotation': turn('x', [(t, -v) for t, v in keys])}}
def grip(): return 1.0, claws([(0, OPEN), (1, SHUT)])
def swinging(place, yaw, held, step=.01):
    """What hangs on the crane lags and swings: a damped pendulum driven by the path of its hanging point, let run until it repeats.
    It is still while the claws touch the ground or the load bed, held(t) = 0."""
    n = round(CYCLE / step); w, damping = 2.7, .28; xy = np.array([[d * math.cos(math.radians(b)), d * math.sin(math.radians(b))] for b, d, _ in (place(i * step) for i in range(n))])
    push = -(np.roll(xy, -1, 0) - 2 * xy + np.roll(xy, 1, 0)) / step ** 2; x, v, out = np.zeros(2), np.zeros(2), np.zeros((n, 2))
    for lap in range(4):
        for i in range(n): v = v + (push[i] - w * w * x - 2 * damping * w * v) * step; x = x + v * step; out[i] = x
    out *= 9 / np.linalg.norm(out, axis=1).max()  # degrees: a cycle is half as long as in the woods, true forces would throw it about
    bearing = np.array([place(i * step)[0] for i in range(n)]); late = -.05 * (np.roll(bearing, -1) - np.roll(bearing, 1)) / (2 * step); late[[0, -1]] = late[1], late[-2]
    def at(t, slew):
        i = round(t / step) % n; a = math.radians(slew); r = np.array([out[i] @ (math.cos(a), math.sin(a)), out[i] @ (-math.sin(a), math.cos(a))]) * held(t); return yaw + float(late[i]) * held(t), r
    return at
def haul(crane, pick, drop, clear, logs=1, yaw=0, radius=.225):
    """Logs from pick to drop, each (bearing, distance, height of the lowest log); on the way they hang at the height clear.
    The grapple opens over the pile, creeps down the last bit, closes until it meets the wood, draws it up to its head and lifts;
    it opens only when the load lies, rises out of it and folds for the way back."""
    P = CYCLE; lie, shut = grasp(crane.size, radius, logs); low = lie[:, 1].min(); empty = clear - grasp(crane.size, radius, 1)[0][0, 1]
    far = lambda keys: [(t * P, v) for t, v in keys]; a, b, c = pick[2] - low, drop[2] - low, clear - low
    swing = far([(-.15, drop[:2]), (.15, pick[:2]), (.41, pick[:2]), (.665, drop[:2]), (.85, drop[:2]), (1.15, pick[:2])])  # half way at 0: load and unload start alike
    lift = far([(-.10, empty), (.08, empty), (.20, a + .28), (.265, a), (.335, a + .02), (.375, a + .16), (.475, c), (.59, c), (.70, b + .22), (.755, b), (.795, b + .01), (.83, b + .25), (.90, empty), (1.08, empty)])
    place = lambda t: (*course(swing, t), float(course(lift, t)[0]))
    still = far([(0, 1), (.17, 1), (.23, 0), (.35, 0), (.42, 1), (.66, 1), (.73, 0), (.81, 0), (.88, 1), (1, 1)])
    sway = swinging(place, yaw, lambda t: float(smooth(still, t % P)))
    def pose(t):
        t = min(t, P - 1e-9) if t < P else 0; at = place(t); return (*at, *sway(t, crane.slew(at[0], at[1])))
    jaws = far([(0, FOLDED), (.07, FOLDED), (.19, OPEN), (.235, OPEN), (.295, shut + 5), (GRIP, shut), (.755, shut), (.785, shut + 14), (.82, min(OPEN, shut + 34)), (.86, min(OPEN, shut + 34)), (.95, FOLDED), (1, FOLDED)])
    show_up = {'scale': show([(0, 0), (GRIP * P, 1), (RELEASE * P, 0)])}; tr = crane.tracks(pose, P) | claws(ease(jaws, 6))
    for i, (y, z) in enumerate(lie):  # as they lay when the claws came, a finger's breadth looser; then drawn together
        rest = crane.rest['log' + ('' if i == 0 else f'_{i + 1}')]; o = (0, y - (rest[1] - crane.g[1]), z - (rest[2] - crane.g[2])); loose = (0, o[1] + (.015 if y > 0 else -.015 if y < 0 else 0), o[2] - .02)
        tr['log' + ('' if i == 0 else f'_{i + 1}')] = show_up | {'translation': move(ease([(0, loose), (GRIP * P, loose), (.36 * P, o), (.82 * P, o), (P, loose)], 4))}
    return P, tr, pose(0)
def unfold(crane, ready, up=1.6):
    """From the road pose to where every haul starts: in and up first, then round; ready is the first pose of a haul."""
    b, d, h = crane.road; keys = [(0, (b, d, h, 0, 0, 0)), (1.6, (b, d * .72, h + up, 0, 0, 0)), (4, (*ready[:4], *ready[4]))]
    def pose(t): v = course(keys, t); return (*v[:4], tuple(v[4:]))
    return 4.0, crane.tracks(pose, 4.0) | claws(ease([(0, 0), (2.2, 0), (3.4, FOLDED), (4, FOLDED)], 3))
def backwards(duration, tracks):
    flip = lambda tr: ([duration - t for t in reversed(tr[0])], list(reversed(tr[1])), tr[2]); return duration, {n: {k: flip(tr) for k, tr in ch.items()} for n, ch in tracks.items()}
def standing(tracks, **still):
    """Nodes that keep one position through a clip."""
    return tracks | {n: {'translation': move([(0, v)])} for n, v in still.items()}

# --- Queues of logs --------------------------------------------------------------------------------------------------------
def queue(names, rest, leave, shift, enter, period=CYCLE, start=0.0, roll=0):
    """Logs that move up one place a cycle, the front one leaving along the keys leave = [(phase, place)]; a new one takes the
    last place at the phase enter. The clip runs until every node has come round, so it loops with each log in its own place.
    Phases count within the last CYCLE seconds of each period, from start on."""
    n = len(names); slots = [np.array(rest[k], float) for k in names]; out = {}
    at = lambda i, ph: i * period + (period - CYCLE) + ph * CYCLE
    for j, name in enumerate(names):
        o = slots[j]; keys, seen, turns = [(0, o)], [(0, 1)], [(0, 0)]
        for i in range(n):
            k = (j - i) % n
            if k:
                keys += ease([(at(i, shift[0]), slots[k]), (at(i, shift[1]), slots[k - 1])], 6)
            else:
                keys += [(at(i, ph), np.array(p, float)) for ph, p in leave]; end = leave[-1][0]
                seen += [(at(i, end) + .01, 0), (at(i, enter), 1)]; keys += [(at(i, enter), slots[-1])]
                if roll: turns += [(at(i, leave[0][0]), 0), (at(i, end), roll), (at(i, end) + .02, 0)]
        keys += [(n * period, slots[j])]
        out[name] = {'translation': move([(t, p - o) for t, p in keys]), 'scale': show(seen)} | ({'rotation': turn('y', turns)} if roll else {})
    return n * period, out

# --- The clips of each model ----------------------------------------------------------------------------------------------
def rolling(rest, wheels):
    r = rest[wheels[0]][2]; d = 2 * math.pi * r / SPEED
    return d, {w: {'rotation': spin('y', 1, 2 * math.pi * r / SPEED)} for w in wheels}
def steering(nodes, angle): return 2.0, {n: {'rotation': turn('z', [(0, angle), (2, -angle)])} for n in nodes}
def wheels_of(rest): return [n for n in rest if n.startswith(('wheel', 'trailer_wheel'))]

PILE, ROW = 1.5, .42  # height of the top log of a landing pile of four rows, 7 m to the machine's left; a row's height
def loader_landing(rest):
    c = Crane(rest); c.road = (0, 3.5, 3.0); set_down = {f'outrigger_{i}': (0, 0, -.36) for i in range(4)} | {'cabin': (0, 0, .6)}; out = {'grip': grip()}
    lorry, pile = (-90, 6.2, 2.5), (90, 7, PILE); lower = lambda p, by: (*p[:2], p[2] - by)
    hauls = {'load': (pile, lorry, 4.2, 1), 'unload': (lorry, pile, 4.2, 1), 'load_bundle': (lower(pile, ROW), lower(lorry, ROW), 4.2, 3), 'unload_bundle': (lower(lorry, ROW), lower(pile, ROW), 4.2, 3), 'feed': (pile, (-90, 5.8, 1.8), 3.2, 1)}
    for name, how in hauls.items(): d, t, ready = haul(c, *how); out[name] = (d, standing(t, **set_down))
    d, t = unfold(c, haul(c, *hauls['load'])[2])
    t |= {n: {'translation': move(ease([(0, (0, 0, 0)), (1.6, v), (4, v)]))} for n, v in set_down.items()}
    d0, roll = rolling(rest, wheels_of(rest)); out['drive'] = (d0, roll | {n: {'rotation': ([0], [q], 'LINEAR')} for n, q in c.at(*c.road, 0).items()})
    return out | {'deploy': (d, t), 'stow': backwards(d, t)}
def loader_pedestal(rest):  # the lorry stands 4.3 m behind it, the last place of the log deck 5.7 m in front, logs across
    return {'unload': haul(Crane(rest), (-180, 4.3, 2.4), (0, 5.71, 1.54), 3.8, 1, 90, .24)[:2], 'grip': grip()}
def crane_truck(rest, pile, bed, clear, down, cabin=0):
    c = Crane(rest); hold = {f'outrigger_{s}': (0, 0, -down) for s in 'lr'} | ({'cabin': (0, 0, cabin)} if cabin else {}); out = {'grip': grip()}
    for name, how in (('load', (pile, bed, clear, 1)), ('unload', (bed, pile, clear, 1)), ('load_bundle', (pile, bed, clear, 2)), ('unload_bundle', (bed, pile, clear, 2))): out[name] = (CYCLE, standing(haul(c, *how)[1], **hold))
    d, t = unfold(c, haul(c, pile, bed, clear)[2], up=1.0)
    t |= {n: {'translation': move(ease([(0, (0, 0, 0)), (1.6, v), (4, v)]))} for n, v in hold.items()}
    return out | {'deploy': (d, t), 'stow': backwards(d, t)}

def carrying(rest, hold):
    """Driving in the pose pick ends in and place begins with."""
    d, roll = rolling(rest, wheels_of(rest)); return {'drive': (d, roll | hold), 'drive_empty': (d, roll | hold | {n: {'scale': show([(0, 0)])} for n in rest if n.startswith('cargo_')})}
def wheel_loader(rest, bucket):
    """pick: down, grip at GRIP, up; place: high, open at RELEASE, down. Raising and tipping back both turn against Y."""
    half = CYCLE / 2; g, r = GRIP * CYCLE, (RELEASE - .5) * CYCLE; cargo = [n for n in rest if n.startswith('cargo_')]
    def clip(arm, tool, clamp, visible):  # tool: its tilt against the ground, degrees back
        a, w = ([(t, float(v)) for t, v in ease(k)] for k in (arm, tool)); at = sorted({t for t, _ in a} | {t for t, _ in w})
        tr = {'arm': {'rotation': turn('y', [(t, -v) for t, v in a])}, 'tool': {'rotation': turn('y', [(t, float(np.interp(t, *zip(*a)) - np.interp(t, *zip(*w)))) for t in at])}}
        if not bucket: tr['clamp'] = {'rotation': turn('y', ease([(t, -v) for t, v in clamp]))}
        return half, tr | {n: {'scale': show(visible)} for n in cargo}
    ground, high, dump = (-5, 58, -42) if bucket else (-7.5, 48, -28)
    pick = clip([(0, 14), (1.2, ground), (g + .1, ground), (half, 14)], [(0, 18), (1.2, 0), (g - .2, 0), (g + .7, 18), (half, 18)], [(0, 0), (.4, 0), (1.2, 55), (1.9, 55), (g, 0), (half, 0)], [(0, 0), (g, 1)])
    place = clip([(0, 14), (1.5, high), (2.6, high), (half, 14)], [(0, 18), (1.4, 12), (r + .25, dump), (2.9, dump), (3.7, 18), (half, 18)], [(0, 0), (1.5, 0), (r, 55), (2.9, 55), (3.6, 0), (half, 0)], [(0, 1), (r, 0)])
    return {'pick': pick, 'place': place} | carrying(rest, {'arm': {'rotation': turn('y', [(0, -14)])}, 'tool': {'rotation': turn('y', [(0, 14 - 18)])}})
def forklift(rest):
    half = CYCLE / 2; g, r = GRIP * CYCLE, (RELEASE - .5) * CYCLE; up = lambda k: {'translation': move(ease([(t, (0, 0, v)) for t, v in k]))}; tilt = lambda k: {'rotation': turn('y', ease([(t, -v) for t, v in k]))}
    return {'pick': (half, {'forks': up([(0, .15), (1, -.09), (g, -.09), (3.4, .15), (half, .15)]), 'mast': tilt([(0, 5), (1, 0), (g, 0), (3.2, 5), (half, 5)]), 'cargo_0': {'scale': show([(0, 0), (g, 1)])}}),
            'place': (half, {'forks': up([(0, .15), (1.6, 1.36), (r - .1, 1.28), (2.9, 1.28), (half, .15)]), 'mast': tilt([(0, 5), (1.3, 5), (1.8, 0), (2.9, 0), (half, 5)]), 'cargo_0': {'scale': show([(0, 1), (r, 0)])}})} | carrying(rest, {'forks': {'translation': move([(0, (0, 0, .15))])}, 'mast': {'rotation': turn('y', [(0, -5)])}})

def chipper_mobile(rest):
    """Three logs lie side by side; one is drawn in each cycle and its place filled at RELEASE."""
    length, mouth, total = 3.4, -1.75, 3 * CYCLE; tr = {}
    for k in range(3):
        o = np.array(rest[f'cargo_{k}']); s = k * CYCLE; back = np.array([0, -o[1], .3]); near = mouth - length / 2 - o[0]
        a, b, c = s + .05 * CYCLE, s + .72 * CYCLE, s + RELEASE * CYCLE
        tr[f'cargo_{k}'] = {'translation': move([(0, (0, 0, 0)), (a, (0, 0, 0)), (a + .4, (near, 0, .02)), (b, (mouth - o[0], 0, .02)), (c, back), (c + .5, (0, 0, 0))]),
                            'scale': shrink('x', [(0, 1), (a + .4, 1), (b, 0), (c - .01, 0), (c, 1), (total, 1)])}
    sweep = [(0, 180), (6, 168), (18, 192), (total, 180)]
    return {'work': (total, tr | {'roller': {'rotation': spin('y', -12, total)}, 'chute': {'rotation': turn('z', ease(sweep))}, 'spray': {'scale': show([(0, 1)]), 'translation': flow((0, .1, -.3), .125, total)}})}
def chipper_station(rest):
    """The debarker hands a log over at .95; it is drawn in through the next cycle."""
    P, mouth = CYCLE, -1.4; x = rest['cargo_0'][0]
    return {'work': (P, {'flywheel': {'rotation': spin('y', 12, P)}, 'belt': {'translation': flow((.74, 0, .571), .5, P)}, 'spray': {'scale': show([(0, 1)]), 'translation': flow((.17, 0, -.26), .125, P)},
        'cargo_0': {'translation': move([(0, (0, 0, 0)), (.85 * P, (mouth - x, 0, 0)), (.949 * P, (mouth - x, 0, 0)), (.95 * P, (0, 0, 0))]), 'scale': shrink('x', [(0, 1), (.85 * P, 0), (.949 * P, 0), (.95 * P, 1), (P, 1)])}})}
def log_deck(rest):
    """work: into the debarker's trough every cycle; work_saw: down the skids to the saw carriage every fourth."""
    names = sorted(n for n in rest if n.startswith('cargo_')); front, edge = rest[names[0]], (3.8, 0, 2.34)
    lane = lambda p: [(.40, front), (.52, edge), (.70, p)]
    place = {n: (rest[n][0], 0, rest[n][2]) for n in names} | {names[0]: front}
    return {'work': queue(names, rest, lane((4.55, 0, 2.2)), (.45, .66), RELEASE, roll=360), 'work_saw': queue(names, rest, [(.30, front), (.42, edge), (.52, (4.1, 0, 2.25)), (.70, (6.05, 0, 1.68))], (.40, .62), RELEASE, period=4 * CYCLE, roll=360)}
def debarker(rest):
    """The front log of the trough goes into the drum, comes out bare and lies before the chipper at .95."""
    total, tr = queue(['cargo_2', 'cargo_1', 'cargo_0'], rest, [(.05, rest['cargo_2']), (.14, (.1, -6.6, 2.2)), (.24, (0, -4.0, 2.05)), (.45, (0, 0, 1.85))], (.50, .66), .70)
    P = CYCLE; bare = [k for i in range(3) for k in ((i * P, (0, 0, 0)), ((i + .45) * P, (0, 0, 0)), ((i + .66) * P, (0, 4.2, .28)), ((i + .95) * P, (0, 8.85, .35)), ((i + .96) * P, (0, 0, 0)))]
    seen = [(0, 0)] + [k for i in range(3) for k in (((i + .45) * P, 1), ((i + .95) * P, 0))]
    return {'work': (total, tr | {'drum': {'rotation': spin('y', 3, total)}, 'bare': {'translation': move(bare), 'scale': show(seen)}, 'belt': {'translation': flow((-.9, 0, .307), 1.0, total)}})}
CUTS = (.25, .11, -.03, -.17)  # of the saw line: where the four cuts lie across the log, metres from its heart towards the blade
def saw_line(rest):
    """Four passes, a board a pass. From the moment a pass begins the log is drawn as the two pieces it is about to become, held
    together, so the blade runs inside the wood with the open cut behind it; past the blade the board tips onto the rollers. Then the
    carriage backs off and the knees push the rest up for the next cut. The new log rolls onto the carriage at .70 of the last
    cycle, the pack of boards is taken at GRIP of the first."""
    P, total, run = CYCLE, 4 * CYCLE, 7.3; log = np.array(rest['cargo_0']); blade = rest['kerf'][1]
    split = [2.6] + [i * P + .3 for i in (1, 2, 3)]; end = [5.0] + [i * P + 4 for i in (1, 2, 3)]; back = [(i + .93) * P for i in range(3)] + [3.68 * P]  # the first pass waits for the pack to go
    ride = ease([(0, 0)] + [k for a, e, b in zip([1.9] + split[1:], end, back) for k in ((a, 0), (e, run), (e + .15, run), (b, 0))] + [(total, 0)], 10)
    at = lambda t: float(np.interp(t, [k for k, _ in ride], [float(v) for _, v in ride])); during = lambda a, e: sorted({a, e} | {t for t, _ in ride if a < t < e})
    side = [CUTS[0] - c for c in CUTS]; push = [(0, 0)] + [k for i in range(4) for k in ((end[i] + .05, side[i]), (end[i] + .2, side[i] - .03), (back[i], side[i] - .03 if i < 3 else 0), ((i + 1) * P, side[i + 1] if i < 3 else 0))]
    knees = {'translation': move([(t, (0, float(v), 0)) for t, v in ease(push, 4)])}
    tr = {'carriage': {'translation': move([(t, (float(v), 0, 0)) for t, v in ride])}, 'knees': knees, 'blade': {'translation': flow((0, 0, -.2), .1, total)}, 'wheel_top': {'rotation': spin('x', 18, total)}, 'wheel_bottom': {'rotation': spin('x', 18, total)}}
    tr['cargo_0'] = knees | {'scale': show([(0, 1), (split[0], 0), (3.70 * P, 1)])}
    kerf, dust = [(0, (0, 0, 1))], [(0, 0)]
    for i, (a, e) in enumerate(zip(split, end)):
        tr[f'cant_{i}'] = knees | {'scale': show([(0, 0), (a, 1), (split[i + 1] if i < 3 else 3.70 * P, 0)])}
        home = np.array(rest[f'board_{i}']); outer = ((log[1] - rest['kerf'][1]) * -1 + .13, *CUTS)[i]; thick = outer - CUTS[i]
        beside = lambda t: np.array([log[0] + at(t), blade + thick / 2, log[2]]) - home; aside = beside(e)
        path = [(0, (0, 0, 0)), (a - .01, (0, 0, 0))] + [(t, beside(t)) for t in during(a, e)] + ease([(e + .1, aside), (e + .65, (aside[0], 0, 0)), (e + 2.4, (0, 0, 0))], 6)
        tr[f'board_{i}'] = {'translation': move(path), 'rotation': turn('x', [(0, 0), (a - .01, 0), (a, 90)] + ease([(e + .1, 90), (e + .65, 0)], 6)), 'scale': show([(0, 1), (GRIP * P, 0), (a, 1)])}
        cut = [(t, min(5.05, rest['kerf'][0] + at(t) + .1)) for t in np.arange(a, e, .1)]; height = math.sqrt(.386 ** 2 - CUTS[i] ** 2); cut = [(t, x) for t, x in cut if x > 0]
        kerf += [(cut[0][0] - .02, (0, 0, 1)), (cut[0][0] - .01, (0, height, 1))] + [(t, (x, height, 1)) for t, x in cut] + [(e + .1, (5.05, height, 1)), (e + .11, (0, 0, 1))]; dust += [(cut[0][0], 1), (e - .1, 0)]
    tr['kerf'] = {'scale': ([t for t, _ in kerf], [v for _, v in kerf], 'LINEAR')}; tr['spray'] = {'translation': flow((.09, .05, -.14), .1, total), 'scale': show(dust)}
    return {'work': (total, tr)}
def semi_tipper(rest):
    """The tub rises, the gate swings loose, and once the slope is steep enough the load slides out as one body whose upper end runs
    down the floor; what has left the tub is in the pile. A jolt at the top shakes out the rest. The pile stays: from the end of the
    clip on it belongs to the place, not to the trailer."""
    T = 16.0; lift = ease([(0, 0), (6.4, 47), (9.5, 47), (9.65, 45.4), (9.8, 47), (9.95, 45.8), (10.1, 47), (10.6, 47), (T, 0)], 16); tr = {'tipper': {'rotation': turn('y', [(t, -float(v)) for t, v in lift])}}
    tilt = lambda t: float(np.interp(t, [k for k, _ in lift], [float(v) for _, v in lift])); grid = np.arange(0, T + .01, .2); start, stop = 4.0, 9.9
    hinge, foot = np.array(rest['tipper']), np.array(rest['ram']); eye = foot + (0, 0, .47) - hinge  # where the ram meets the tub
    arrow = [(t, hinge + (eye[0] * math.cos(a) - eye[2] * math.sin(a), 0, eye[0] * math.sin(a) + eye[2] * math.cos(a)) - foot) for t, a in ((t, math.radians(float(v))) for t, v in lift)]
    tr['ram'] = {'rotation': turn('y', [(t, math.degrees(math.atan2(p[0], p[2]))) for t, p in arrow]), 'scale': ([t for t, _ in arrow], [(1, float(np.linalg.norm(p)) / .47, 1) for _, p in arrow], 'LINEAR')}
    # Hanging plumb the gate stands open by the tilt of the tub; the stream holds it further out.
    out = ease([(0, 0), (start - .2, 0), (start + .5, 22), (7.5, 18), (stop, 6), (10.4, 0), (T, 0)], 4); tr['gate'] = {'rotation': turn('y', [(t, tilt(t) + float(np.interp(t, [k for k, _ in out], [float(v) for _, v in out]))) for t in grid])}
    length = [(start, 1), (4.8, .95), (6.4, .66), (8.0, .34), (9.4, .08), (stop, .004)]; depth = [(start, 1), (6.4, .82), (stop, .4)]
    left = lambda t: (float(np.interp(t, *zip(*length))), float(np.interp(t, *zip(*depth)))); steps = np.arange(start, stop + .01, .2)
    for k in range(3): tr[f'cargo_{k}'] = {'scale': show([(0, 1), (start, 0)])}
    on = lambda keys: ([t for t, _ in keys], [v for _, v in keys], 'LINEAR')
    tr['bulk'] = {'scale': on([(0, (0, 0, 0)), (start - .001, (0, 0, 0))] + [(float(t), (left(t)[0], left(t)[1], 1)) for t in steps] + [(stop + .11, (0, 0, 0))])}
    span = 11.68; fade = [(0, 0), (start - .001, 0), (start, 1), (8.6, 1), (stop, .1), (stop + .1, 0)]; when = sorted({0, start - .001, stop + .1} | {float(t) for t in steps})
    tr['slope'] = {'translation': move([(t, (span * left(t)[0], 0, 0)) for t in when]), 'scale': on([(t, (g, left(t)[1] * min(1, 2 * g), float(g > 0))) for t in when for g in [min(float(np.interp(t, *zip(*fade))), .97 * span * (1 - left(t)[0]) / 2.1)]])}  # no longer than the floor laid bare
    stream = [(0, (0, 0, 0)), (start, (0, 0, 0)), (start + .15, (.45, .45, .8)), (start + .45, (1, 1, 1)), (7.6, (1, 1, 1)), (9.2, (.6, 1, .8)), (stop, (.25, 1, .5)), (stop + .3, (0, 0, 0))]
    tr['pour'] = {'scale': on(stream)}; drop = (-.21, 0, -.39); tr['spray'] = {'translation': flow(drop, .16, T), 'scale': show([(0, 0), (start + .3, 1), (stop, 0)])}
    grown = lambda t: max(0, 1 - left(t)[0] * left(t)[1]) ** (1 / 3); pile = [(start + .3, 0)] + [(float(t), grown(t - .3)) for t in steps if t > start + .4] + [(stop + .4, 1)]
    tr['heap'] = {'scale': on([(0, (0, 0, 0))] + [(t, (g, g, g)) for t, g in pile]), 'translation': move([(0, (1.1, 0, 0))] + [(t, (1.1 * (1 - g), 0, 0)) for t, g in pile])}  # it starts under the lip and grows backwards
    return {'tip': (T, tr)}
def tank_loader(rest):
    """Parked off the deck's end; swung over the manhole, lowered, filling, back."""
    T = 2 * CYCLE; return {'work': (T, {'arm': {'rotation': turn('z', ease([(0, -90), (.2 * T, 0), (.8 * T, 0), (T, -90)])), 'translation': move(ease([(0, (0, 0, .2)), (.2 * T, (0, 0, .2)), (.27 * T, (0, 0, 0)), (.73 * T, (0, 0, 0)), (.8 * T, (0, 0, .2)), (T, (0, 0, .2))]))}})}
def turning(node, axis, turns, duration, name='work'): return lambda rest: {name: (duration, {node: {'rotation': spin(axis, turns, duration)}})}
def sliding(node, by, duration): return lambda rest: {'work': (duration, {node: {'translation': move(ease([(0, (0, 0, 0)), (duration * .25, by), (duration * .75, tuple(-k for k in by)), (duration, (0, 0, 0))]))}})}
def joined(*makers):
    def both(rest):
        made = [m(rest)['work'] for m in makers]; assert len({d for d, _ in made}) == 1
        return {'work': (made[0][0], {n: ch for _, tr in made for n, ch in tr.items()})}
    return both
def skidder(rest):
    """The Timberjack's own clips are sweeps of one joint; a haul is those sweeps on the common rhythm, as (clip, keys of its time).
    load ends with the bunch held for the road, unload begins there."""
    P = CYCLE; out = {}
    if 'grapple' in rest:
        arch = [(0, 0), (.05 * P, 0), (.24 * P, 2), (.36 * P, 2), (.55 * P, .35), (P, .35)]; tong = [(0, .15), (.05 * P, .15), (.2 * P, 1), (.25 * P, 1), (GRIP * P, .15), (P, .15)]
        out['load'] = (P, [('arch', arch), ('grapple', tong)])
        out['unload'] = (P, [('arch', [(0, .35), (.45 * P, .35), (.72 * P, 2), (.84 * P, 2), (P, 0)]), ('grapple', [(0, .15), (.74 * P, .15), (.80 * P, .8), (.88 * P, .8), (P, .15)])])
    else: out['load'] = (P, [('winch', [(0, 0), (GRIP * P, 3), (.4 * P, 3), (P, 0)])])
    return out

MODELS = {
    'loader-landing': loader_landing, 'loader-pedestal': loader_pedestal, 'loader-log': lambda r: wheel_loader(r, False), 'loader-bucket': lambda r: wheel_loader(r, True), 'forklift': forklift, 'forklift-clamp': forklift,
    'truck-crane': lambda r: crane_truck(r, (180 - 48.6, 5.6, 1.1), (180, 3.7, 2.5), 3.7, .49), 'truck-crane-rear': lambda r: crane_truck(r, (49.2, 5.81, 1.1), (0, 3.8, 2.95), 3.8, .42, .75),
    'chipper-mobile': chipper_mobile, 'chipper-station': chipper_station, 'log-deck': log_deck, 'debarker': debarker, 'saw-line': saw_line, 'semi-tipper': semi_tipper, 'semi-tipper-kaolin': semi_tipper, 'tank-loader': tank_loader,
    'weighbridge': lambda r: {'weigh': (CYCLE, {'light_red': {'scale': show([(0, 1), (.62 * CYCLE, 0)])}, 'light_green': {'scale': show([(0, 0), (.62 * CYCLE, 1)])}})},
    'sawmill': turning('blade', 'y', 16, CYCLE), 'water-sawmill': joined(turning('wheel', 'y', 1, CYCLE), sliding('carriage', (1.3, 0, 0), CYCLE)), 'paper-factory': turning('rake', 'z', 1, 3 * CYCLE), 'chemical-works': joined(turning('rake0', 'z', 1, 3 * CYCLE), turning('rake1', 'z', -1, 3 * CYCLE)),
    'coal-mine': lambda r: {'work': (2 * CYCLE, {n: {'rotation': turn('y', ease([(0, 0), (.45 * 2 * CYCLE, 1080), (.5 * 2 * CYCLE, 1080), (.95 * 2 * CYCLE, 0), (2 * CYCLE, 0)], 24))} for n in ('wheel0', 'wheel1')})},
    'kaolin-quarry': turning('wheel', 'y', 1, CYCLE), 'power-station': lambda r: {'work': (2.0, {'light': {'scale': show([(0, 1), (1, 0)])}})}, 'timber-yard': sliding('crane', (4.5, 0, 0), 3 * CYCLE),
    'forestry-lodge': lambda r: {'work': (CYCLE / 2, {'flag': {'rotation': turn('z', ease([(0, 0), (1, 14), (3, -14), (4, 0)]))}})}, 'timberjack': skidder, 'timberjack-winch': skidder,
    'truck-light': None, 'truck-old': None, 'truck-tractor': None, 'trailer-log': None, 'semi-log': None, 'semi-chip': None, 'semi-tank': None, 'semi-flat': None, 'semi-paper': None, 'high-seat-mobile': None }
STEER = {'truck-': ('wheel_front', 30), 'trailer-log': ('dolly', 30), 'loader-landing': ('wheel_front', 28), 'loader-log': ('front', 38), 'loader-bucket': ('front', 38), 'forklift': ('wheel_rear', -50)}
STILL = {'saw-line', 'coal-mine', 'kaolin-quarry', 'water-sawmill'}  # their wheels are not for driving

def parent_of(name, rest):
    """Who carries a node. Trees are made only here: the generator draws every node in its own place."""
    root = 'upper' if 'upper' in rest else 'crane' if 'boom' in rest else None
    if name == 'arm' or name.startswith('wheel_front'): return 'front' if 'front' in rest else None
    if name.startswith(('cargo_', 'cant_')): return 'tool' if 'tool' in rest else 'forks' if 'forks' in rest else 'tipper' if 'tipper' in rest else 'carriage' if 'carriage' in rest and 'wheel_top' in rest else None
    if name.startswith('trailer_wheel_0'): return 'dolly' if 'dolly' in rest else None
    return {'boom': root, 'cabin': root, 'stick': 'boom', 'grapple': 'stick', 'claw_l': 'grapple', 'claw_r': 'grapple', 'log': 'grapple', 'log_2': 'grapple', 'log_3': 'grapple', 'tool': 'arm', 'clamp': 'tool', 'forks': 'mast', 'knees': 'carriage', 'kerf': 'carriage', 'gate': 'tipper', 'bulk': 'tipper', 'slope': 'tipper', 'spray': 'chute' if 'chute' in rest else None}.get(name)
def unseen(name): return name in ('log', 'log_2', 'log_3', 'bare', 'spray', 'kerf', 'bulk', 'slope', 'pour', 'heap') or name.startswith('cant_')

# --- The file -------------------------------------------------------------------------------------------------------------
def read(path):
    b = Path(path).read_bytes(); n = struct.unpack_from('<I', b, 12)[0]; return json.loads(b[20:20 + n]), bytearray(b[28 + n:])
def values(doc, blob, i):
    a = doc['accessors'][i]; v = doc['bufferViews'][a['bufferView']]; n = {'SCALAR': 1, 'VEC3': 3, 'VEC4': 4}[a['type']]
    return np.frombuffer(bytes(blob), '<f4', a['count'] * n, v.get('byteOffset', 0) + a.get('byteOffset', 0)).reshape(-1, n)
def places(doc):
    """Rest position of every node in the drawing's frame, whatever tree they are in."""
    nodes = doc['nodes']; up = {c: i for i, n in enumerate(nodes) for c in n.get('children', [])}
    def at(i): t = np.array(nodes[i].get('translation', (0, 0, 0)), float); return t + at(up[i]) if i in up else t
    return {n['name']: tuple(at(i)[[0, 2, 1]] * (1, -1, 1)) for i, n in enumerate(nodes)}

def apply(path):
    """Adds the clips of the model named by the file. Runs again without harm: clips of the same name are replaced."""
    path = Path(path); name = path.stem
    if name not in MODELS: return
    doc, blob = read(path); nodes = doc['nodes']; index = {n['name']: i for i, n in enumerate(nodes)}; rest = places(doc)
    clips = MODELS[name](rest) if MODELS[name] else {}
    if name not in STILL and wheels_of(rest) and 'drive' not in clips: clips['drive'] = rolling(rest, wheels_of(rest))
    for key, (node, angle) in STEER.items():
        if name.startswith(key): clips['steer'] = steering([n for n in rest if n.startswith(node)], angle)
    if not any(n.get('children') for n in nodes):  # a flat file from the generator: join what is carried to its carrier
        for n in rest:
            if p := parent_of(n, rest):
                nodes[index[p]].setdefault('children', []).append(index[n]); d = np.array(rest[n]) - np.array(rest[p]); nodes[index[n]]['translation'] = [float(k) for k in d[[0, 2, 1]] * (1, 1, -1)]
        carried = {c for n in nodes for c in n.get('children', [])}; doc['scenes'][0]['nodes'] = [i for i in range(len(nodes)) if i not in carried]
    for n in nodes:
        if unseen(n['name']): n['scale'] = [0, 0, 0]
    old = {a['name']: a for a in doc.get('animations', [])}
    def accessor(data, kind):
        data = np.array(data, '<f4')
        while len(blob) % 4: blob.append(0)
        doc['bufferViews'].append({'buffer': 0, 'byteOffset': len(blob), 'byteLength': data.nbytes}); blob.extend(data.tobytes())
        a = {'bufferView': len(doc['bufferViews']) - 1, 'componentType': 5126, 'count': len(data), 'type': kind}
        if kind == 'SCALAR': a |= {'min': [float(data.min())], 'max': [float(data.max())]}
        doc['accessors'].append(a); return len(doc['accessors']) - 1
    for clip, (duration, tracks) in clips.items():
        rows = []
        if isinstance(tracks, list):  # sweeps of the file's own clips
            for source, warp in tracks:
                for c in old[source]['channels']:
                    s = old[source]['samplers'][c['sampler']]; t, v = values(doc, blob, s['input'])[:, 0], values(doc, blob, s['output']); now = np.linspace(0, duration, round(duration * 10) + 1)
                    rows.append((c['target']['node'], c['target']['path'], now, [[float(np.interp(float(smooth(warp, k)), t, v[:, j])) for j in range(v.shape[1])] for k in now], 'LINEAR'))
        else:
            for n, channels in tracks.items():
                for channel, (t, v, how) in channels.items():
                    if channel == 'translation': v = [np.array(k) + np.array(nodes[index[n]].get('translation', (0, 0, 0))) for k in v]
                    rows.append((index[n], channel, t, v, how))
        animation = {'name': clip, 'channels': [], 'samplers': [], 'extras': {'loop': clip in LOOPS and not isinstance(tracks, list), 'seconds': duration} | ({'metres': duration * SPEED} if clip == 'drive' else {})}
        for node, channel, t, v, how in rows:
            keep = [i for i in range(len(t)) if i == len(t) - 1 or t[i + 1] - t[i] > 1e-6]; t, v = [t[i] for i in keep], [v[i] for i in keep]  # the last of keys at one moment counts
            assert all(b > a for a, b in zip(t, t[1:])) and t[0] >= 0 and t[-1] <= duration + 1e-6, (name, clip, nodes[node]['name'], channel, t)
            if duration - t[-1] > 1e-4 and how != 'STEP' and len(t) > 1: t, v = t + [duration], v + [v[-1]]
            assert (np.diff(np.array(t, '<f4')) > 0).all(), (name, clip, channel, 'times fall together')  # the engine refuses such a file
            if channel == 'rotation': v = [np.array(q) / np.linalg.norm(q) for q in v]
            animation['samplers'].append({'input': accessor(t, 'SCALAR'), 'output': accessor(v, 'VEC4' if channel == 'rotation' else 'VEC3'), 'interpolation': how})
            animation['channels'].append({'sampler': len(animation['samplers']) - 1, 'target': {'node': node, 'path': channel}})
        if all(len(values(doc, blob, s['input'])) == 1 or values(doc, blob, s['input'])[-1, 0] < duration - 1e-4 for s in animation['samplers']):  # only switches: one key at the end gives the clip its length
            s = animation['samplers'][0]; s['input'] = accessor([*values(doc, blob, s['input'])[:, 0], duration], 'SCALAR'); s['output'] = accessor([*values(doc, blob, s['output']), values(doc, blob, s['output'])[-1]], 'VEC3')
        old[clip] = animation
    doc['animations'] = list(old.values())
    while len(blob) % 4: blob.append(0)
    doc['buffers'][0]['byteLength'] = len(blob); text = json.dumps(doc, separators=(',', ':')).encode(); text += b' ' * (-len(text) % 4)
    path.write_bytes(struct.pack('<III', 0x46546C67, 2, 28 + len(text) + len(blob)) + struct.pack('<II', len(text), 0x4E4F534A) + text + struct.pack('<II', len(blob), 0x004E4942) + blob)
    print(f'{name}: ' + ', '.join(f'{c} {d:.3g} s' for c, (d, _) in clips.items()))

if __name__ == '__main__':
    for file in sys.argv[1:]: apply(file)
