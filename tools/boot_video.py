"""The Icarus's cockpit boot video, a turntable of its wireframe drawn from the mesh exports.

python tools/boot_video.py           # render the frames in Blender, then encode
python tools/boot_video.py --encode  # encode again from the last frames in .cache/boot_video

Nuclear Option 0.35 plays a tac screen's boot clip once while its boot text runs (BootHandler): into the stock 1024 x 512
BootVideo render texture, tinted the theme's AllClear green and drawn additive, so black is clear and white is full green.
Every stock jet's clip is its own airframe in white outlines over grey panels; this is the Icarus's, from art/export placed
as art/export/blockout.json places each part. The top view draws in nose to tail, then the camera arcs down through a front
three-quarter to the head-on view and holds there. The jet sits in the right of the frame, clear of the boot text on the
left.

4 s at 60 fps (240 frames), as the stock clips; the game stretches it to the screen's bootVideoTime. VP8 in WebM, as the
stock clips are: the game's Linux player decodes no H.264. The clip goes to unity/Assets/Blueprinter/Mods/icarus/Boot,
which IcarusAuthor wires to the tac screen's VideoPlayer. Needs ffmpeg with libvpx on PATH (or ICARUS_FFMPEG).
"""
import json
import math
import os
import re
import subprocess
import sys
from pathlib import Path

REPO = Path(__file__).resolve().parents[1]
EXPORT = REPO / "art/export"
FRAMES = REPO / ".cache/boot_video"
OUT = REPO / "unity/Assets/Blueprinter/Mods/icarus/Boot/Icarus_BootVideo.webm"

SIZE, FPS, COUNT = (1024, 512), 60, 240
# Frames: the top view holds while it draws in, the camera arcs to head-on, then holds.
DRAW_END, ARC_START, ARC_END = 60, 72, 192
# The airframe's outer surfaces; the cockpit, gear, internals, colliders and LODs stay out.
PARTS = re.compile(r"^(skin_.*|wing_skin_.*|fuselage_(forward|mid|aft|tail)|radome|canopy_visible|windscreen|fin_skin|rudder_visible"
                   r"|stabilator_visible|ventral_fin|(lef|flap|aileron|speed_brake)_[LR]_visible|nozzle_petal_\d+_visible|pylon_inner_[LR]"
                   r"|intake_duct_[LR])$")
# The jet's centre sits at this fraction of the frame's width; it spans about the right three fifths.
CENTRE_X = 0.7
LINE_PX, FILL_GREY = 3.5, 0.09


# --- inside Blender ---------------------------------------------------------------------------------------------

def blender_main(out):
    import bpy
    from mathutils import Matrix, Vector

    bpy.ops.wm.read_factory_settings(use_empty=True)
    parts = json.loads((EXPORT / "blockout.json").read_text(encoding="utf-8"))["parts"]

    def blender_axis(u):  # Unity = (-x, z, -y) of Blender
        return Vector((-u[0], -u[2], u[1]))

    for name in sorted(n for n in parts if PARTS.match(n)):
        bpy.ops.import_scene.fbx(filepath=str(EXPORT / parts[name]["fbx"]))
        obj, axes = bpy.data.objects[name], parts[name]["axes_unity"]
        rotation = Matrix((-blender_axis(axes["right"]), -blender_axis(axes["forward"]), blender_axis(axes["up"]))).transposed()
        obj.matrix_world = Matrix.Translation(Vector(parts[name]["pivot_blender"])) @ rotation.to_4x4() @ obj.matrix_world
    for obj in list(bpy.data.objects):
        if obj.type != "MESH" or not PARTS.match(obj.name):
            bpy.data.objects.remove(obj)
    meshes = list(bpy.data.objects)

    fill = bpy.data.materials.new("fill")
    fill.use_nodes = True
    nodes = fill.node_tree.nodes
    nodes.clear()
    emission = nodes.new("ShaderNodeEmission")
    emission.inputs["Color"].default_value = (FILL_GREY, FILL_GREY, FILL_GREY, 1)
    fill.node_tree.links.new(emission.outputs[0], nodes.new("ShaderNodeOutputMaterial").inputs[0])
    for obj in meshes:
        obj.data.materials.clear()
        obj.data.materials.append(fill)

    corners = [obj.matrix_world @ Vector(c) for obj in meshes for c in obj.bound_box]
    lo = Vector([min(c[i] for c in corners) for i in range(3)])
    hi = Vector([max(c[i] for c in corners) for i in range(3)])
    centre, length, span = (lo + hi) / 2, hi.y - lo.y, hi.x - lo.x

    scene = bpy.context.scene
    scene.render.engine = "BLENDER_EEVEE"
    scene.render.resolution_x, scene.render.resolution_y = SIZE
    scene.view_settings.view_transform = "Standard"
    scene.world = bpy.data.worlds.new("black")
    scene.world.use_nodes = True
    scene.world.node_tree.nodes["Background"].inputs["Color"].default_value = (0, 0, 0, 1)
    scene.render.use_freestyle = True
    scene.render.line_thickness_mode = "ABSOLUTE"
    scene.render.line_thickness = 1
    freestyle = scene.view_layers[0].freestyle_settings
    freestyle.crease_angle = math.radians(150)
    lineset = freestyle.linesets[0] if freestyle.linesets else freestyle.linesets.new("outline")
    lineset.select_by_visibility = True
    lineset.select_silhouette = lineset.select_border = lineset.select_crease = True
    lineset.linestyle = lineset.linestyle or bpy.data.linestyles.new("outline")
    lineset.linestyle.color = (1, 1, 1)
    lineset.linestyle.thickness = LINE_PX

    camera = bpy.data.cameras.new("boot")
    camera.type = "ORTHO"
    camera.shift_x = 0.5 - CENTRE_X
    rig = bpy.data.objects.new("boot", camera)
    scene.collection.objects.link(rig)
    scene.camera = rig
    # From straight above with the nose to the right of the frame, through a front-left three-quarter, to dead ahead.
    top, quarter, ahead = Vector((0, 0, 1)), Vector((-0.55, -0.6, 0.58)).normalized(), Vector((0, -1, 0))
    up_top, up_ahead = Vector((1, 0, 0)), Vector((0, 0, 1))
    scale_top, scale_ahead = length / (1 - CENTRE_X) / 2 * 1.08, span / (1 - CENTRE_X) / 2 * 1.15

    out.mkdir(parents=True, exist_ok=True)
    for frame in range(COUNT):
        t = min(max((frame - ARC_START) / (ARC_END - ARC_START), 0), 1)
        t = t * t * (3 - 2 * t)
        direction = (top.slerp(quarter, t * 2) if t < 0.5 else quarter.slerp(ahead, t * 2 - 1)).normalized()
        up = up_top.lerp(up_ahead, t)
        up = (up - direction * up.dot(direction)).normalized()
        right = up.cross(direction)
        rig.matrix_world = Matrix((right, up, direction)).transposed().to_4x4()
        rig.location = centre + direction * 40
        camera.ortho_scale = scale_top + (scale_ahead - scale_top) * t
        scene.render.filepath = str(out / f"frame_{frame:04d}.png")
        bpy.ops.render.render(write_still=True)
    print(f"BOOT VIDEO RENDERED {COUNT} frames")


# --- outside Blender --------------------------------------------------------------------------------------------

def draw_in():
    """The top view's frames reveal it from the nose (the frame's right) to the tail behind a bright scan line."""
    from PIL import Image, ImageDraw

    full = Image.open(FRAMES / f"frame_{DRAW_END:04d}.png").convert("RGB")
    lit = full.convert("L").point(lambda v: 255 if v > 8 else 0).getbbox()
    nose, tail = lit[2], lit[0]
    for frame in range(DRAW_END):
        t = (frame + 1) / DRAW_END
        x = round(nose - (nose - tail) * t)
        image = Image.new("RGB", full.size)
        image.paste(full.crop((x, 0, full.width, full.height)), (x, 0))
        ImageDraw.Draw(image).line((x, lit[1], x, lit[3]), fill=(255, 255, 255), width=3)
        image.save(FRAMES / f"frame_{frame:04d}.png")


def encode():
    ffmpeg = os.environ.get("ICARUS_FFMPEG", "ffmpeg")
    OUT.parent.mkdir(parents=True, exist_ok=True)
    subprocess.run([ffmpeg, "-v", "error", "-y", "-framerate", str(FPS), "-i", str(FRAMES / "frame_%04d.png"), "-frames:v", str(COUNT),
                    "-c:v", "libvpx", "-b:v", "2M", "-auto-alt-ref", "0", "-pix_fmt", "yuv420p", "-an",
                    "-map_metadata", "-1", "-fflags", "+bitexact", str(OUT)], check=True)
    print(f"BOOT VIDEO {OUT.relative_to(REPO).as_posix()} {OUT.stat().st_size} bytes")


def main():
    args = sys.argv[sys.argv.index("--") + 1:] if "--" in sys.argv else sys.argv[1:]
    if args and args[0] == "--blender":
        blender_main(Path(args[1]))
        return
    if "--encode" not in args:
        run = subprocess.run(["pwsh", "-NoProfile", "-File", str(REPO / "tools/Run-Blender.ps1"), "--background", "--factory-startup",
                              "--python-exit-code", "1", "--python", str(Path(__file__).resolve()), "--", "--blender", str(FRAMES)],
                             capture_output=True, text=True)
        if "BOOT VIDEO RENDERED" not in run.stdout:
            sys.stdout.write(run.stdout[-4000:] + run.stderr[-2000:])
            raise SystemExit("the Blender pass failed")
        draw_in()
    encode()


if __name__ == "__main__":
    main()
