"""The front 17 cm of the shroud, inside the tail, doubles as four trim strips.

Top-left pixels on the 4096 atlas. The compositor checks the strips against the
baked shroud before painting. The export uses them on mechanical faces only.
"""
LINER = (3359, 2258)
DUCT = (520, 2704)
STEEL = (1058, 2837)
HOT = (2255, 3727)
WIDTH, LENGTH = 46, 160


def project(name, mesh, material):
    slot = mesh.materials.find("jet_mechanical")
    if slot < 0:
        return
    mesh.materials[slot] = material
    uv = mesh.uv_layers.active.data
    for face in mesh.polygons:
        if face.material_index != slot:
            continue
        points = [mesh.vertices[i].co for i in face.vertices]
        c = face.center
        if name.startswith(("nozzle_petal_", "nozzle_seal_")) and c.z < -.004:
            strip = LINER
            coords = [(23 + p.x * 265, 8 + p.y * 300) for p in points]
        elif name == "nozzle" and max(p.y for p in points) - min(p.y for p in points) > .28:
            strip = DUCT
            coords = [(23 + (p.x * c.z - p.z * c.x) * 1000, 8 + (p.y + .15) * 480) for p in points]
        else:
            axis = max(range(3), key=lambda i: abs(face.normal[i]))
            a, b = sorted((i for i in range(3) if i != axis),
                          key=lambda i: max(p[i] for p in points) - min(p[i] for p in points))
            hot = name == "nozzle" and c.y < .04
            strip = HOT if hot else STEEL
            centre = 40
            if name.endswith("_rod") or name.endswith("_cylinder") and c.y > .08:
                centre = 134
            elif name.startswith("nozzle_link_") or name.endswith("_cylinder"):
                centre = 115
            elif name == "nozzle_sync_ring" or hot and c.y > -.09:
                centre = 93
            scale = min(520, 18 / max(.001, max(abs(p[a] - c[a]) for p in points)),
                        21 / max(.001, max(abs(p[b] - c[b]) for p in points)))
            coords = [(23 + (p[a] - c[a]) * scale, centre + (p[b] - c[b]) * scale) for p in points]
        for i, (u, v) in zip(face.loop_indices, coords):
            if not (0 < u < WIDTH and 0 < v < LENGTH):
                raise ValueError(f"{name}: mechanical face outside nozzle trim")
            uv[i].uv = ((strip[0] + u) / 4096, 1 - (strip[1] + v) / 4096)
