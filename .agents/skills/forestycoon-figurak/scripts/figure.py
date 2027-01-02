"""The game's figures between GLB and Blender, and whether they are fit for the game.

    blender -b --factory-startup --python-exit-code 1 --python figure.py -- open   man.glb man.blend
    blender -b man.blend          --python-exit-code 1 --python figure.py -- export man.glb
    blender -b --factory-startup --python-exit-code 1 --python figure.py -- check  man.glb [most triangles]
    blender -b --factory-startup --python-exit-code 1 --python figure.py -- same   old.glb new.glb
    blender -b --factory-startup --python-exit-code 1 --python figure.py -- stills man.glb folder [clip frame]
    blender -b --factory-startup --python-exit-code 1 --python figure.py -- clips  man.glb folder

Clips are made at 30 frames a second: at Blender's own 24 their ends fall between frames. Figures look along +X, feet on z = 0.
"""
import json, math, struct, sys
from pathlib import Path
import bpy
import numpy as np
from mathutils import Vector

FPS = 30
# Metres a second of each gait, as ForesTycoon/Rendering/Scene/CrewRenderer.cs plays them.
PACE = {'walk': 1.435, 'walk-saw': 1.26, 'haul': .822}
STANDING, UPRIGHT = ('idle', 'wave'), ('idle', 'wave', 'walk', 'walk-saw')

def load(path):
    bpy.ops.wm.read_factory_settings(use_empty=True)
    bpy.context.scene.render.fps = FPS
    bpy.ops.import_scene.gltf(filepath=str(path))
    return parts()
def curves(action): return [c for layer in action.layers for strip in layer.strips for bag in strip.channelbags for c in bag.fcurves]
def parts():
    rig = next(o for o in bpy.data.objects if o.type == 'ARMATURE')
    return rig, next(o for o in bpy.data.objects if o.type == 'MESH' and o.vertex_groups)
def use(rig, action):
    for track in rig.animation_data.nla_tracks: track.mute = True
    rig.animation_data.action = action; rig.animation_data.action_slot = action.slots[0]
def frame(at): bpy.context.scene.frame_set(int(at), subframe=at - int(at))
def points(mesh):
    shown = mesh.evaluated_get(bpy.context.evaluated_depsgraph_get()); data = shown.to_mesh()
    at = np.empty(len(data.vertices) * 3); data.vertices.foreach_get('co', at); shown.to_mesh_clear()
    return at.reshape(-1, 3) @ np.array(mesh.matrix_world.to_3x3()).T + np.array(mesh.matrix_world.translation)
def turned(rig, bone): return rig.pose.bones[bone].matrix.to_3x3() @ rig.data.bones[bone].matrix_local.to_3x3().inverted()
def bend(rig, side):
    hip, knee, foot = (rig.pose.bones[b + side].head for b in ('leg', 'knee', 'foot'))
    return math.degrees((knee - hip).angle(foot - knee))
def of_bone(mesh, names):
    """The vertices that mostly follow these bones."""
    groups = {g.index for g in mesh.vertex_groups if g.name in names}
    return np.array([sum(g.weight for g in v.groups if g.group in groups) > .5 for v in mesh.data.vertices])

def contract(path, most):
    """What ForesTycoon.Models/AnimatedGlbModel.cs refuses or the game would miss."""
    data = Path(path).read_bytes(); g = json.loads(data[20:20 + struct.unpack('<I', data[12:16])[0]]); bad = []
    triangles = sum(g['accessors'][p['indices']]['count'] // 3 for m in g['meshes'] for p in m['primitives'])
    if most and triangles > most: bad.append(f'{triangles} triangles, at most {most}')
    if g.get('extensionsRequired'): bad.append(f"required extensions {g['extensionsRequired']}")
    for skin in g['skins']:
        if len(skin['joints']) > 64: bad.append(f"{len(skin['joints'])} joints, at most 64")
    for image in g.get('images', []):
        if image.get('mimeType') != 'image/png' or 'bufferView' not in image: bad.append('a picture that is not an embedded PNG')
    for m in g['meshes']:
        for p in m['primitives']:
            if 'targets' in p: bad.append('morph targets')
            if 'JOINTS_1' in p['attributes']: bad.append('more than four bones a vertex')
    if not any(n.get('name') == 'handR' for n in g['nodes']): bad.append('no handR, the hand that holds the rope')
    return triangles, bad

def check(path, most=0):
    triangles, bad = contract(path, int(most)); rig, mesh = load(path); print(f'{triangles} triangles')
    tool = of_bone(mesh, {'tool'}); body = ~tool
    for action in sorted(bpy.data.actions, key=lambda a: a.name):
        name = action.name; use(rig, action); first, last = action.frame_range; n = max(2, round(last - first)); roll, knee, low, saw, toes, ends = [], [], [], [], [], []
        for i in range(n + 1):
            frame(first + (last - first) * i / n); at = points(mesh); low.append(at[body, 2].min())
            if tool.any(): saw.append(at[tool, 2].min())
            if i in (0, n): ends.append(at)
            head = turned(rig, 'head'); roll.append(abs(math.degrees(math.asin(max(-1, min(1, head.col[1].z))))) if abs(head.col[0].z) < .7 else 0)
            knee.append(min(bend(rig, 'L'), bend(rig, 'R'))); toes.append([tuple(rig.pose.bones['toe' + s].head) for s in 'LR'])
        seam = np.linalg.norm(ends[0] - ends[1], axis=1).max(); say = f'{name:9} head {max(roll):4.1f}  knee {min(knee):4.1f}-{max(knee):5.1f}  floor {100 * min(low):5.1f} cm  seam {1000 * seam:4.1f} mm'
        if saw: say += f'  tool {100 * min(saw):6.1f} cm'
        if name in UPRIGHT and max(roll) > 5: bad.append(f'{name}: the head leans {max(roll):.0f} degrees sideways')
        if name in STANDING and not (4 <= min(knee) and max(knee) <= 10.5): bad.append(f'{name}: the standing leg bends {min(knee):.0f}-{max(knee):.0f} degrees')
        if min(low) < -.0101: bad.append(f'{name}: {-100 * min(low):.1f} cm under the ground')
        if saw and min(saw) < -.0201: bad.append(f'{name}: the tool is {-100 * min(saw):.0f} cm under the ground')
        if seam > .01: bad.append(f'{name}: the ends are {1000 * seam:.0f} mm apart')
        if name in PACE:
            t = np.array(toes); speed = np.linalg.norm(np.diff(t[:, :, :2], axis=0), axis=2) * FPS; high = (t[1:, :, 2] + t[:-1, :, 2]) / 2; v = float(np.median(speed[high < t[:, :, 2].min(0) + .012]))
            say += f'  pace {v:.2f}'
            if abs(v / PACE[name] - 1) > .05: bad.append(f'{name}: the planted foot goes {v:.2f} m/s, the game plays it at {PACE[name]}')
        print(say)
    for b in bad: print('BAD', b)
    print('FIT' if not bad else f'{len(bad)} to mend'); sys.exit(bool(bad))

def same(old, new):
    """The same clips and bones in the same places, and the same surface, whatever order its points are in."""
    from mathutils.kdtree import KDTree
    def read(path):
        rig, mesh = load(path); out = {}
        for a in bpy.data.actions:
            use(rig, a)
            for k in (0, .31, .67): frame(a.frame_range[1] * k); out[a.name, k] = points(mesh), {b.name: np.array(b.matrix) for b in rig.pose.bones}
        return out
    a, b = read(old), read(new); assert a.keys() == b.keys(), (a.keys() ^ b.keys()); worst = bones = 0
    for key in a:
        assert a[key][1].keys() == b[key][1].keys(); bones = max(bones, *(np.abs(a[key][1][n] - b[key][1][n]).max() for n in a[key][1]))
        tree = KDTree(len(a[key][0]))
        for i, p in enumerate(a[key][0]): tree.insert(p, i)
        tree.balance(); worst = max(worst, *(tree.find(p)[2] for p in b[key][0]))
    print(f'bones differ by {bones:.5f}, the surface by {1000 * worst:.2f} mm'); sys.exit(bones > .001 or worst > .001)

def export(path):
    rig, mesh = parts(); rig.animation_data.action = None
    for o in bpy.context.view_layer.objects: o.select_set(o in (rig, mesh))
    bpy.ops.export_scene.gltf(filepath=str(path), export_format='GLB', use_selection=True, export_animation_mode='ACTIONS', export_force_sampling=True,
        export_optimize_animation_size=True, export_optimize_animation_keep_anim_armature=True, export_morph=False, export_def_bones=False, export_image_format='AUTO', export_yup=True)

def pictures(path, folder, clips, clip='idle', at='0'):
    rig, mesh = load(path); out = Path(folder); out.mkdir(parents=True, exist_ok=True); S = bpy.context.scene; stem = Path(path).stem
    for o in bpy.data.objects: o.hide_render = o.type == 'MESH' and o != mesh
    S.render.engine = 'BLENDER_WORKBENCH'; S.render.image_settings.file_format = 'PNG'; S.view_settings.view_transform = 'Standard'
    S.display.shading.light, S.display.shading.color_type, S.display.shading.show_cavity = 'STUDIO', 'TEXTURE', True
    S.world = bpy.data.worlds.new('grey'); S.world.color = (.32, .34, .36)
    camera = bpy.data.objects.new('camera', bpy.data.cameras.new('camera')); S.collection.objects.link(camera); S.camera = camera; camera.data.type = 'ORTHO'
    bpy.ops.mesh.primitive_plane_add(size=6, location=(0, 0, -.001))
    def shot(name, around, above, centre, span, w=480, h=640):
        a, e = math.radians(around), math.radians(above); d = Vector((math.cos(a) * math.cos(e), math.sin(a) * math.cos(e), math.sin(e)))
        camera.location = Vector(centre) + d * 8; camera.rotation_euler = d.to_track_quat('Z', 'Y').to_euler(); camera.data.ortho_scale = span
        S.render.resolution_x, S.render.resolution_y, S.render.filepath = w, h, str(out / f'{stem}-{name}.png'); bpy.ops.render.render(write_still=True)
    if clips:
        for a in bpy.data.actions:
            use(rig, a)
            for i in range(6): frame(a.frame_range[1] * i / 6); shot(f'{a.name}-{i}', 35, 10, (0, 0, .9), 2.2, 280, 320)
        return
    use(rig, bpy.data.actions[clip]); frame(float(at)); P = rig.pose.bones
    for i, around in enumerate((0, 40, 90, 180)): shot(f's{i}', around, 5, (0, 0, .95), 2.1)
    for i, (bone, around, above, up, span) in enumerate((('head', 20, 5, .08, .5), ('head', 95, 0, .03, .5), ('head', 180, 10, 0, .6), ('chest', 0, 0, .05, .75), ('spine', 50, 0, .0, .6), ('handR', -40, 10, 0, .36), ('handR', 60, 15, 0, .36), ('footL', 40, 15, .05, .5))):
        shot(f's{i + 4}', around, above, P[bone].head + Vector((0, 0, up)), span)

if __name__ == '__main__':
    what, *rest = sys.argv[sys.argv.index('--') + 1:]
    if what == 'open':
        load(rest[0])
        for action in bpy.data.actions:  # a last key at 62.99999 would be lost in the export
            action.use_fake_user = True
            for curve in curves(action):
                for k in curve.keyframe_points: k.co.x = round(k.co.x)
                curve.update()
        bpy.ops.file.pack_all(); bpy.ops.wm.save_as_mainfile(filepath=str(Path(rest[1]).resolve()), compress=True)
    elif what == 'export': export(Path(rest[0]).resolve())
    elif what == 'check': check(*rest)
    elif what == 'same': same(*rest)
    elif what == 'stills': pictures(rest[0], rest[1], False, *rest[2:])
    elif what == 'clips': pictures(rest[0], rest[1], True)
    else: sys.exit(__doc__)
