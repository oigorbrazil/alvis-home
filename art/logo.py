"""O logo do Alvis Home: o boneco do Alvis segurando uma casinha.

blender -b --factory-startup <Alvis.blend> --python-exit-code 1 -P art/logo.py -- <pasta de saída> [tamanho] [amostras]

O boneco vem do arquivo original do Alvis, que não é alterado. A cena pronta para editar fica em art/AlvisHome.blend.
"""
import sys
from math import cos, pi, radians, sin
from pathlib import Path

import bpy
from mathutils import Matrix, Vector

args = sys.argv[sys.argv.index("--") + 1:]
out = Path(args[0]); out.mkdir(parents=True, exist_ok=True)
size, samples = int(args[1]) if len(args) > 1 else 1024, int(args[2]) if len(args) > 2 else 96
scene, objects = bpy.context.scene, bpy.data.objects
mats = bpy.data.materials


def material(name, color, rough=.55, glow=0):
    m = mats.new(name); m.use_nodes = True; m.diffuse_color = (*color, 1)
    surface = m.node_tree.nodes["Principled BSDF"]
    surface.inputs["Base Color"].default_value = (*color, 1); surface.inputs["Roughness"].default_value = rough
    if glow:
        surface.inputs["Emission Color"].default_value = (*color, 1); surface.inputs["Emission Strength"].default_value = glow
    return m


wall, roof = material("Parede", (.93, .74, .50), .7), material("Telhado", (.80, .085, .018), .5)
door, lamp, trim = material("Porta", (.035, .075, .17), .4), material("Janela", (1, .60, .17), .4, .9), material("Moldura", (.98, .94, .87), .5)

# ---- A casinha ------------------------------------------------------------------------------------------
home = objects.new("Casinha", None); scene.collection.objects.link(home)


def solid(name, outline, depth, y, m, bevel=.03):
    """Um contorno visto de frente, com espessura e cantos macios."""
    n = len(outline)
    points = [(x, y - depth / 2, z) for x, z in outline] + [(x, y + depth / 2, z) for x, z in outline]
    faces = [tuple(range(n)), tuple(range(2 * n - 1, n - 1, -1))] + [(i, i + n, (i + 1) % n + n, (i + 1) % n) for i in range(n)]
    data = bpy.data.meshes.new(name); data.from_pydata(points, [], faces); data.update()
    made = objects.new(name, data); scene.collection.objects.link(made); made.parent = home; data.materials.append(m)
    soft = made.modifiers.new("Cantos", "BEVEL"); soft.width = bevel; soft.segments = 5; soft.limit_method = "ANGLE"
    for face in data.polygons: face.use_smooth = True
    made.modifiers.new("Normais", "WEIGHTED_NORMAL")
    return made


def arch(x, z, w, h): return [(x - w / 2, z), (x + w / 2, z)] + [(x + w / 2 * cos(a * pi / 16), z + h - w / 2 + w / 2 * sin(a * pi / 16)) for a in range(17)]
def disc(x, z, r): return [(x + r * cos(a * pi / 20), z + r * sin(a * pi / 20)) for a in range(40)]


W, D, EAVE, TOP = .47, .72, .47, .90
solid("Paredes", [(-W, 0), (W, 0), (W, EAVE), (0, TOP), (-W, EAVE)], D, 0, wall, .035)
slope = Vector((W, 0, EAVE - TOP)).normalized(); up = Vector((-slope.z, 0, slope.x)) * .15
for side in (-1, 1):
    top, low = Vector((0, 0, TOP - .02)), Vector((0, 0, TOP - .02)) + slope * .79
    outline = [(side * p.x, p.z) for p in (top, low, low + up, Vector((0, 0, TOP - .02 + up.length / up.normalized().z)))]
    solid("Telhado", outline if side > 0 else outline[::-1], D + .24, 0, roof, .045)
solid("Chaminé", [(.21, .72), (.37, .72), (.37, 1.12), (.21, 1.12)], .17, .08, wall, .025)
solid("Borda da chaminé", [(.18, 1.08), (.40, 1.08), (.40, 1.17), (.18, 1.17)], .23, .08, roof, .025)
front = -D / 2
solid("Batente", arch(0, 0, .37, .49), .05, front - .01, trim, .015)
solid("Porta", arch(0, 0, .27, .43), .05, front - .03, door, .015)
solid("Maçaneta", disc(.075, .19, .026), .04, front - .065, mats["Champagne"], .01)
solid("Moldura", disc(0, .655, .125), .05, front - .01, trim, .015)
solid("Janela", disc(0, .655, .085), .05, front - .03, lamp, .012)
home.location = (0, -1.42, -1.24); home.rotation_euler.z = radians(-13); home.scale = (1.0,) * 3

# ---- A pose ---------------------------------------------------------------------------------------------
for name, side in (("Mitten", -1), ("Mitten.001", 1)):
    arm = objects[name]; shoulder = arm.parent
    shoulder.animation_data_clear(); arm.parent = None
    start, hand = Vector((side * 1.14, -.62, -.30)), Vector((side * .56, -1.86, -.90))
    # O pelo cobre só a frente do braço, então ela continua virada para a câmera.
    along = (hand - start).normalized(); back = Vector((side * .35, 1, .25)); back = (back - along * back.dot(along)).normalized()
    turn = Matrix((back.cross(along), back, along)).transposed().to_4x4()
    arm.matrix_world = Matrix.Translation((start + hand) / 2) @ turn @ Matrix.Diagonal((1.0, .85, ((hand - start).length / 2 + .16) / .453, 1))
# O sorriso sobe um pouco para a casinha não encostar nele.
for part in objects:
    if part.name.startswith(("Eye", "Light", "Blush", "Smile")) and part.type in ("MESH", "CURVE"): part.location.z += .11

# ---- Câmera e luz ---------------------------------------------------------------------------------------
tilt, aim, camera = radians(9), Vector((0, -.4, -.02)), scene.camera
camera.location = aim + Vector((0, -12 * cos(tilt), 12 * sin(tilt))); camera.rotation_euler = (pi / 2 - tilt, 0, 0); camera.data.ortho_scale = 3.45
scene.frame_set(1)
scene.render.engine = "CYCLES"; scene.render.film_transparent = True; scene.cycles.samples = samples; scene.cycles.max_bounces = 6; scene.cycles.use_denoising = True
scene.render.resolution_x = scene.render.resolution_y = size; scene.render.resolution_percentage = 100
scene.render.filepath = str(out / "boneco.png"); bpy.ops.render.render(write_still=True)

if "--salvar" in args:
    bpy.context.preferences.filepaths.save_version = 0
    bpy.ops.wm.save_as_mainfile(filepath=str(Path(__file__).resolve().parent / "AlvisHome.blend"), compress=True, copy=True)
