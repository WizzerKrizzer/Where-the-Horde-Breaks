"""Low poly skill tree icons modelled and rendered in Blender (user, 2026-11-19: every icon should be
3D low poly like Gemini's; three made here first to compare with Gemini's take on the same three).

Builds each icon from faceted primitives, renders it at 1024x1024 on a transparent background with
flat shading and one warm key light, and writes Art/UI/SkillTree/Blender/<key>.png (full size) and
Art/UI/SkillTree/Blender/small/<key>.png (128x128, the size SkillTreePixelIcons loads; copied into
Assets/Resources/Gemini/SkillTreeIcons once approved).

Run: "C:/Program Files/Blender Foundation/Blender 5.2/blender.exe" -b -P Tools/SkillTree/render_lowpoly_icons.py -- fire quake shatter
"""
import math
import os
import random
import sys

import bpy
import bmesh
from mathutils import Vector, Euler

ROOT = os.path.dirname(os.path.dirname(os.path.dirname(os.path.abspath(__file__))))
FULL = os.path.join(ROOT, 'Art', 'UI', 'SkillTree', 'Blender')
SMALL = os.path.join(FULL, 'small')  # copied to Assets/Resources/Gemini/SkillTreeIcons once approved

STONE = (0.60, 0.57, 0.52)
STONE_DARK = (0.38, 0.35, 0.32)
EARTH = (0.62, 0.45, 0.27)
EARTH_DARK = (0.36, 0.23, 0.13)
GRASS = (0.30, 0.45, 0.20)


def reset():
    bpy.ops.wm.read_factory_settings(use_empty=True)
    scene = bpy.context.scene
    for engine in ('BLENDER_EEVEE', 'BLENDER_EEVEE_NEXT'):
        try:
            scene.render.engine = engine
            break
        except TypeError:
            continue
    scene.render.resolution_x = scene.render.resolution_y = 1024
    scene.render.film_transparent = True
    scene.render.image_settings.file_format = 'PNG'
    scene.render.image_settings.color_mode = 'RGBA'
    scene.view_settings.view_transform = 'Standard'
    world = bpy.data.worlds.new('World')
    world.use_nodes = True
    world.node_tree.nodes['Background'].inputs[0].default_value = (0.6, 0.62, 0.7, 1)
    world.node_tree.nodes['Background'].inputs[1].default_value = 0.45
    scene.world = world
    sun = bpy.data.objects.new('Sun', bpy.data.lights.new('Sun', 'SUN'))
    sun.data.energy = 4.5
    sun.data.color = (1.0, 0.93, 0.82)
    sun.rotation_euler = Euler((math.radians(50), math.radians(-25), math.radians(-35)))
    scene.collection.objects.link(sun)
    camera = bpy.data.objects.new('Camera', bpy.data.cameras.new('Camera'))
    camera.data.lens = 50
    camera.location = (0, -9.5, 6.2)
    camera.rotation_euler = Euler((math.radians(57), 0, 0))
    scene.collection.objects.link(camera)
    scene.camera = camera


def material(name, color, emission=0.0):
    mat = bpy.data.materials.get(name)
    if mat:
        return mat
    mat = bpy.data.materials.new(name)
    mat.use_nodes = True
    bsdf = mat.node_tree.nodes['Principled BSDF']
    # The colours here are written as on screen (sRGB); Blender wants them linear.
    color = tuple(c ** 2.2 for c in color)
    bsdf.inputs['Base Color'].default_value = (*color, 1)
    bsdf.inputs['Roughness'].default_value = 0.85
    if emission > 0:
        bsdf.inputs['Emission Color'].default_value = (*color, 1)
        bsdf.inputs['Emission Strength'].default_value = emission * 0.3
    return mat


def finish(obj, mat):
    obj.data.materials.append(mat)
    for poly in obj.data.polygons:
        poly.use_smooth = False
    return obj


def rock(name, location, size, color, seed, subdiv=1, squash=(1, 1, 0.8), rotation=(0, 0, 0)):
    """A faceted boulder: an icosphere with its corners pushed in and out."""
    rng = random.Random(seed)
    mesh = bpy.data.meshes.new(name)
    bm = bmesh.new()
    bmesh.ops.create_icosphere(bm, subdivisions=subdiv, radius=size)
    for v in bm.verts:
        v.co *= 0.82 + rng.random() * 0.36
        v.co.x *= squash[0]
        v.co.y *= squash[1]
        v.co.z *= squash[2]
    bm.to_mesh(mesh)
    bm.free()
    obj = bpy.data.objects.new(name, mesh)
    obj.location = location
    obj.rotation_euler = Euler(rotation)
    bpy.context.scene.collection.objects.link(obj)
    return finish(obj, material(name + '_m', color))


def shard(name, location, size, color, seed, rotation):
    """A sharp flake of stone: a squashed, stretched tetrahedron-like lump."""
    return rock(name, location, size, color, seed, subdiv=0,
                squash=(1.3, 0.55, 0.9), rotation=rotation)


def flame(name, location, height, radius, color, emission, seed, lean=0.0):
    """One tongue of fire: a five-sided cone with its tip bent sideways."""
    rng = random.Random(seed)
    mesh = bpy.data.meshes.new(name)
    bm = bmesh.new()
    bmesh.ops.create_cone(bm, cap_ends=True, segments=5, radius1=radius, radius2=0.0, depth=height)
    for v in bm.verts:
        t = (v.co.z + height / 2) / height
        v.co.x += lean * t * t + (rng.random() - 0.5) * radius * 0.4
        v.co.y += (rng.random() - 0.5) * radius * 0.3
    bm.to_mesh(mesh)
    bm.free()
    obj = bpy.data.objects.new(name, mesh)
    obj.location = (location[0], location[1], location[2] + height / 2)
    bpy.context.scene.collection.objects.link(obj)
    return finish(obj, material(name + '_m', color, emission))


def slab(name, polygon, z, thickness, color, tilt=(0, 0, 0)):
    """A piece of ground: a flat prism over a 2D outline."""
    mesh = bpy.data.meshes.new(name)
    bm = bmesh.new()
    top = [bm.verts.new((x, y, 0)) for x, y in polygon]
    face = bm.faces.new(top)
    result = bmesh.ops.extrude_face_region(bm, geom=[face])
    for v in [e for e in result['geom'] if isinstance(e, bmesh.types.BMVert)]:
        v.co.z -= thickness
    bmesh.ops.recalc_face_normals(bm, faces=bm.faces)
    bm.to_mesh(mesh)
    bm.free()
    obj = bpy.data.objects.new(name, mesh)
    cx = sum(p[0] for p in polygon) / len(polygon)
    cy = sum(p[1] for p in polygon) / len(polygon)
    obj.data.transform(__import__('mathutils').Matrix.Translation((-cx, -cy, 0)))
    obj.location = (cx, cy, z)
    obj.rotation_euler = Euler(tilt)
    bpy.context.scene.collection.objects.link(obj)
    return finish(obj, material(name + '_m', color))


def build_fire():
    # Molten (user, 2026-11-19): dark cooled crust with glowing lava between its plates.
    boulder = rock('boulder', (0, 0, 0.9), 1.45, (0.20, 0.16, 0.15), 3, subdiv=2, squash=(1.05, 1, 0.85))
    boulder.data.materials.append(material('lava', (1.0, 0.42, 0.05), 3.0))
    boulder.data.materials.append(material('lava_hot', (1.0, 0.78, 0.25), 5.0))
    rng = random.Random(11)
    for poly in boulder.data.polygons:
        roll = rng.random()
        poly.material_index = 2 if roll < 0.10 else 1 if roll < 0.38 else 0
    # A crown of flames round the top and behind the stone, tallest at the back.
    for i in range(9):
        a = math.radians(-70 + i * 140 / 8 + 90)
        r = 0.95
        x, y = math.cos(a) * r, math.sin(a) * r * 0.6 + 0.35
        h = 1.6 + rng.random() * 1.2 - abs(i - 4) * 0.12
        flame(f'outer{i}', (x * 1.1, y, 1.2), h, 0.42, (0.95, 0.32, 0.06), 2.5, 20 + i, lean=(rng.random() - 0.5) * 0.6)
    for i in range(6):
        x = -0.75 + i * 0.3
        h = 1.0 + rng.random() * 0.8
        flame(f'inner{i}', (x, 0.2, 1.75), h, 0.28, (1.0, 0.72, 0.15), 4.0, 40 + i, lean=(rng.random() - 0.5) * 0.4)
    for i in range(3):
        flame(f'core{i}', (-0.35 + i * 0.35, -0.05, 1.95), 0.65, 0.17, (1.0, 0.95, 0.6), 6.0, 60 + i)
    # Embers.
    for i in range(7):
        a = rng.random() * math.tau
        rock(f'ember{i}', (math.cos(a) * 1.3, 0.3, 2.6 + rng.random() * 1.1), 0.09, (1.0, 0.55, 0.1), 80 + i, subdiv=0)
        bpy.data.objects[f'ember{i}'].data.materials[0] = material('ember_glow', (1.0, 0.55, 0.1), 6.0)


def build_quake():
    # The ground breaks into tilted plates round a crater; a stone lands in the middle.
    rng = random.Random(5)
    plates = 7
    for i in range(plates):
        a0 = i * math.tau / plates + rng.random() * 0.15
        a1 = (i + 1) * math.tau / plates - 0.12
        inner, outer = 0.9, 3.0 + rng.random() * 0.4
        mid = (a0 + a1) / 2
        poly = [(math.cos(a0) * inner, math.sin(a0) * inner * 0.8),
                (math.cos(a0) * outer, math.sin(a0) * outer * 0.8),
                (math.cos(mid) * (outer + 0.3), math.sin(mid) * (outer + 0.3) * 0.8),
                (math.cos(a1) * outer, math.sin(a1) * outer * 0.8),
                (math.cos(a1) * inner, math.sin(a1) * inner * 0.8)]
        lift = 0.15 + rng.random() * 0.35
        # Each plate tips up at its crater edge.
        tilt = (math.sin(mid) * -0.45, math.cos(mid) * 0.45, 0)
        plate = slab(f'plate{i}', poly, lift, 0.55, EARTH, tilt)
        plate.data.materials.append(material('earth_side', EARTH_DARK))
        for poly_face in plate.data.polygons:
            if poly_face.normal.z < 0.5:
                poly_face.material_index = 1
        grass = slab(f'grass{i}', [(x * 0.97, y * 0.97) for x, y in poly if (x * x + y * y) > 4.0] or poly[1:4], lift + 0.06, 0.06, GRASS, tilt) if False else None
    slab('crater', [(math.cos(a) * 1.3, math.sin(a) * 1.05) for a in [i * math.tau / 8 for i in range(8)]], -0.25, 0.3, (0.18, 0.12, 0.08))
    rock('impact', (0, 0, 0.9), 1.25, STONE, 9, squash=(1.0, 1.0, 0.8))
    # Dirt and pebbles thrown up.
    for i in range(10):
        a = rng.random() * math.tau
        r = 1.0 + rng.random() * 1.6
        rock(f'pebble{i}', (math.cos(a) * r, math.sin(a) * r * 0.6, 1.4 + rng.random() * 1.6),
             0.14 + rng.random() * 0.14, EARTH_DARK if i % 2 else STONE, 100 + i, subdiv=0)
    bpy.context.scene.camera.location = (0, -10.5, 7.8)
    bpy.context.scene.camera.rotation_euler = Euler((math.radians(55), 0, 0))


def build_shatter():
    # A boulder flying apart: big shards round a bright split and small chips beyond them.
    rng = random.Random(7)
    center = Vector((0, 0, 1.4))
    pieces = 6
    for i in range(pieces):
        a = i * math.tau / pieces + 0.3
        direction = Vector((math.cos(a), 0.25 * math.sin(a), math.sin(a) * 0.9))
        location = center + direction * (0.9 + rng.random() * 0.3)
        rock(f'chunk{i}', location, 0.85, STONE, 200 + i, subdiv=0, squash=(1.0, 0.8, 0.85),
             rotation=(rng.random(), rng.random(), rng.random()))
    for i in range(14):
        a = rng.random() * math.tau
        r = 2.0 + rng.random() * 1.2
        shard(f'chip{i}', (math.cos(a) * r, -0.3, center.z + math.sin(a) * r * 0.85), 0.16 + rng.random() * 0.16,
              STONE_DARK if i % 3 == 0 else STONE, 300 + i, (rng.random() * 3, rng.random() * 3, rng.random() * 3))
    # The flash where it broke.
    core = rock('flash', tuple(center), 0.55, (1.0, 0.92, 0.7), 400, subdiv=1)
    core.data.materials[0] = material('flash_glow', (1.0, 0.85, 0.55), 5.0)
    for i in range(8):
        a = i * math.tau / 8 + 0.2
        streak = shard(f'streak{i}', (math.cos(a) * 1.3, -0.5, center.z + math.sin(a) * 1.15), 0.22,
                       (1.0, 0.9, 0.6), 500 + i, (0, -a, 0))
        streak.scale = (2.4, 0.3, 0.25)
        streak.data.materials[0] = material('flash_glow', (1.0, 0.85, 0.55), 5.0)
    bpy.context.scene.camera.location = (0, -10.5, 2.6)
    bpy.context.scene.camera.rotation_euler = Euler((math.radians(82), 0, 0))


BUILDERS = {'fire': build_fire, 'quake': build_quake, 'shatter': build_shatter}


def frame_camera():
    """Moves the camera back until every object fits with a small margin."""
    scene = bpy.context.scene
    camera = scene.camera
    bpy.context.view_layer.update()
    points = [obj.matrix_world @ Vector(corner) for obj in scene.objects if obj.type == 'MESH' for corner in obj.bound_box]
    center = sum(points, Vector()) / len(points)
    forward = camera.matrix_world.to_quaternion() @ Vector((0, 0, -1))
    camera.location = center - forward * 30
    bpy.context.view_layer.update()
    from bpy_extras.object_utils import world_to_camera_view
    for _ in range(60):
        coords = [world_to_camera_view(scene, camera, p) for p in points]
        span = max(max(abs(c.x - 0.5), abs(c.y - 0.5)) for c in coords)
        if span < 0.46:
            camera.location += forward * 0.4
            bpy.context.view_layer.update()
            continue
        break


def render(key):
    reset()
    BUILDERS[key]()
    frame_camera()
    os.makedirs(FULL, exist_ok=True)
    os.makedirs(SMALL, exist_ok=True)
    full = os.path.join(FULL, key + '.png')
    bpy.context.scene.render.filepath = full
    bpy.ops.render.render(write_still=True)
    image = bpy.data.images.load(full)
    image.scale(128, 128)
    image.filepath_raw = os.path.join(SMALL, key + '.png')
    image.file_format = 'PNG'
    image.save()


keys = sys.argv[sys.argv.index('--') + 1:] if '--' in sys.argv else list(BUILDERS)
for key in keys:
    render(key)
    print('ICON', key)
