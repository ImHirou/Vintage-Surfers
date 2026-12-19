#!/usr/bin/env python3
"""Generates the obstacle models and their entity definitions from one description, so the drawn model and the
Collision API colliders always agree.

Everything below is described in the obstacle's local frame, the frame of its colliders: blocks, +X lateral, +Y up,
+Z forward along the track; the origin is the obstacle's foot point on the deck. The runner arrives from -Z.

The model is written in the entity renderer's own frame instead. The renderer turns a shape by the entity yaw plus 90
degrees, while the collider turns by the yaw alone (and a shape's rotateY would be applied twice: once to the mesh, once
to the model matrix). So the shape is drawn a quarter turn back, with no rotateY: local forward +Z becomes shape -X,
lateral +X becomes shape +Z, in 1/16 units around the entity centre (8, 0, 8). Element rotations are right-handed
about the positive axis, as the tesselator applies them. The tests replay the renderer's transforms and check the
models against the colliders. Run from the repository root:  python3 tools/obstacle_shapes.py
"""
import json
import math
from pathlib import Path

ROOT = Path(__file__).resolve().parent.parent / "VintageSurfers" / "assets" / "vintagesurfers"
SHAPES = ROOT / "shapes" / "entity" / "obstacle"
ENTITIES = ROOT / "entities" / "obstacle"

TEXTURES = {
    "planks": "game:block/wood/planks/oak1",
    "agedplanks": "game:block/wood/planks/aged1",
    "bark": "game:block/wood/bark/oak",
    "debarked": "game:block/wood/debarked/oak",
    "bricks": "game:block/stone/agedbrick/granite1",
    "bricks2": "game:block/stone/agedbrick/granite2",
    "cracked": "game:block/stone/crackedbrick/andesite1",
    "cobble": "game:block/stone/cobblestone/andesite1",
    "rubble": "game:block/stone/rubble",
    "rust": "game:block/metal/tarnished/rusty-iron1",
    "rust2": "game:block/metal/tarnished/rusty-iron2",
    "polished": "game:block/stone/polishedrock/granite",
}

FACES = ("north", "east", "south", "west", "up", "down")


def to_shape(x, y, z):
    """Local frame (blocks) to shape frame (1/16 units)."""
    return 8 - z * 16, y * 16, 8 + x * 16


# Local face -> shape face: north (-Z) faces the runner and becomes east (+X), and so on around.
FACE_TO_SHAPE = {"north": "east", "east": "south", "south": "west", "west": "north", "up": "up", "down": "down"}
# Local rotation axis -> shape axis and sign: local X is shape +Z, local Z is shape -X.
AXIS_TO_SHAPE = {"x": ("Z", 1), "y": ("Y", 1), "z": ("X", -1)}
# Which shape axes a face's texture spans (u, v).
SPANS = {"north": (0, 1), "south": (0, 1), "east": (2, 1), "west": (2, 1), "up": (0, 2), "down": (0, 2)}


def element(name, frm, to, texture, faces=FACES, rotation=None, uv_scale=1.0):
    """A cuboid given in local blocks. Each face shows its texture once (or tiled by uv_scale, clamped to one tile).
    rotation = (local axis, degrees, local origin): right-handed about the positive local axis."""
    a, b = to_shape(*frm), to_shape(*to)
    lo = [min(a[i], b[i]) for i in range(3)]
    hi = [max(a[i], b[i]) for i in range(3)]
    out = {"name": name, "from": [round(v, 4) for v in lo], "to": [round(v, 4) for v in hi], "faces": {}}
    size = [(hi[i] - lo[i]) / 16 for i in range(3)]
    for face in faces:
        shape_face = FACE_TO_SHAPE[face]
        u, v = SPANS[shape_face]
        out["faces"][shape_face] = {"texture": "#" + texture,
                                    "uv": [0, 0, round(min(16, 16 * size[u] * uv_scale), 3), round(min(16, 16 * size[v] * uv_scale), 3)]}
    if rotation:
        axis, degrees, origin = rotation
        shape_axis, sign = AXIS_TO_SHAPE[axis]
        out["rotationOrigin"] = [round(v, 4) for v in to_shape(*origin)]
        out["rotation" + shape_axis] = round(sign * degrees, 4)
    return out


def grid(name, frm, to, cells, texture, skip=lambda i, j, k: False, alt=None):
    """A box split into roughly block-sized cells, so textures keep their scale. Only outer faces are drawn."""
    (x1, y1, z1), (x2, y2, z2), (nx, ny, nz) = frm, to, cells
    out = []
    for i in range(nx):
        for j in range(ny):
            for k in range(nz):
                if skip(i, j, k):
                    continue
                faces = []
                if k == 0 or skip(i, j, k - 1):
                    faces.append("north")
                if k == nz - 1 or skip(i, j, k + 1):
                    faces.append("south")
                if i == 0 or skip(i - 1, j, k):
                    faces.append("west")
                if i == nx - 1 or skip(i + 1, j, k):
                    faces.append("east")
                if j == ny - 1 or skip(i, j + 1, k):
                    faces.append("up")
                if j == 0:
                    faces.append("down")
                if not faces:
                    continue
                a = (x1 + (x2 - x1) * i / nx, y1 + (y2 - y1) * j / ny, z1 + (z2 - z1) * k / nz)
                b = (x1 + (x2 - x1) * (i + 1) / nx, y1 + (y2 - y1) * (j + 1) / ny, z1 + (z2 - z1) * (k + 1) / nz)
                tex = alt(i, j, k) if alt else texture
                out.append(element(f"{name}-{i}-{j}-{k}", a, b, tex, faces))
    return out


def box(x1, y1, z1, x2, y2, z2):
    return {"x1": x1, "y1": y1, "z1": z1, "x2": x2, "y2": y2, "z2": z2}


# ---------------------------------------------------------------------------------------------------------------------
# The catalog. Collider sizes must match ObstacleCatalog.cs (lengths along the track, heights, how to pass).

HALF = 1.3  # obstacles are 2.6 wide inside a 3 wide lane: never a gap a runner fits through

def barricade():
    elements = [
        element("PostL", (-HALF, 0, -0.1), (-HALF + 0.22, 1.05, 0.12), "agedplanks"),
        element("PostR", (HALF - 0.22, 0, -0.1), (HALF, 1.05, 0.12), "agedplanks"),
    ]
    for n, y in enumerate((0.12, 0.45, 0.78)):
        elements.append(element(f"Plank{n}", (-HALF, y, -0.22), (HALF, y + 0.22, -0.08), "planks"))
    # A diagonal brace across the planks, centred on its pivot so both ends stay above the deck.
    elements.append(element("Brace", (-1.1, 0.48, -0.06), (1.1, 0.62, 0.06), "agedplanks",
                            rotation=("z", 22, (0, 0.55, 0))))
    elements += grid("Rubble", (-HALF, 0, 0.05), (HALF, 0.3, 0.3), (3, 1, 1), "rubble")
    return elements, [box(-HALF, 0, -0.3, HALF, 1.0, 0.3)], []


def log():
    elements = [element("Trunk", (-1.4, 0, -0.45), (1.4, 0.9, 0.45), "bark", ("north", "south", "up", "down"), uv_scale=0.5),
                element("CutL", (-1.4, 0, -0.45), (-1.38, 0.9, 0.45), "debarked", ("west",)),
                element("CutR", (1.38, 0, -0.45), (1.4, 0.9, 0.45), "debarked", ("east",)),
                element("Branch", (0.3, 0.6, -0.1), (0.5, 1.2, 0.1), "bark", rotation=("z", -25, (0.4, 0.6, 0)))]
    return elements, [box(-1.4, 0, -0.45, 1.4, 0.9, 0.45)], []


def arch():
    elements = grid("PillarL", (-1.5, 0, -0.3), (-1.1, 2.4, 0.3), (1, 3, 1), "bricks")
    elements += grid("PillarR", (1.1, 0, -0.3), (1.5, 2.4, 0.3), (1, 3, 1), "bricks")
    elements += grid("Beam", (-1.5, 1.2, -0.3), (1.5, 2.4, 0.3), (3, 1, 1), "bricks2")
    elements.append(element("Keystone", (-0.25, 2.4, -0.32), (0.25, 2.75, 0.32), "cracked"))
    colliders = [box(-1.5, 1.2, -0.3, 1.5, 2.4, 0.3), box(-1.5, 0, -0.3, -1.1, 1.2, 0.3), box(1.1, 0, -0.3, 1.5, 1.2, 0.3)]
    return elements, colliders, []


def wall():
    missing = {(0, 3, 0), (0, 3, 1), (2, 3, 1), (1, 3, 1)}
    elements = grid("Wall", (-HALF, 0, -0.75), (HALF, 3.2, 0.75), (3, 4, 2), "bricks",
                    skip=lambda i, j, k: (i, j, k) in missing or not (0 <= i < 3 and 0 <= j < 4 and 0 <= k < 2),
                    alt=lambda i, j, k: "cracked" if (i + j) % 3 == 0 else "bricks")
    return elements, [box(-HALF, 0, -0.75, HALF, 3.2, 0.75)], []


def wagon():
    """A stone caravan block: runnable roof, 8 long. Chains of them make the long 'trains'."""
    elements = grid("Body", (-HALF, 0.35, -4), (HALF, 2.8, 4), (3, 3, 8), "bricks",
                    alt=lambda i, j, k: "cobble" if j == 0 else ("bricks2" if (i + k) % 2 else "bricks"))
    for side, x in (("L", -HALF - 0.05), ("R", HALF - 0.25)):
        for n, z in enumerate((-3.2, 2.4)):
            elements.append(element(f"Wheel{side}{n}", (x, 0, z), (x + 0.3, 0.8, z + 0.8), "rust"))
    elements.append(element("Axle0", (-HALF, 0.25, -2.9), (HALF, 0.45, -2.7), "rust2"))
    elements.append(element("Axle1", (-HALF, 0.25, 2.7), (HALF, 0.45, 2.9), "rust2"))
    return elements, [box(-HALF, 0, -4, HALF, 2.8, 4)], []


RAMP_LENGTH = 7.0
RAMP_HEIGHT = 2.9  # a tenth above the wagon roof it leads to: the runner steps down onto the roof
RAMP_THICKNESS = 3.0


def ramp():
    """A plank slope from the deck at local z = -3.5 up to the roof height at z = +3.5. The deck is a plank laid flat
    along +Z and tipped up about its front edge, cut into block-sized pieces so the planks keep their scale. A
    right-handed turn about +X tips +Z down, so the deck turns by minus the slope angle (as the collider does)."""
    angle = math.degrees(math.atan2(RAMP_HEIGHT, RAMP_LENGTH))
    slope = math.hypot(RAMP_HEIGHT, RAMP_LENGTH)
    z0 = -RAMP_LENGTH / 2
    pieces, strips = 8, 3
    elements = []
    for i in range(pieces):
        for j in range(strips):
            x1 = -HALF + 2 * HALF * j / strips
            x2 = -HALF + 2 * HALF * (j + 1) / strips
            faces = ["up", "down"] + (["west"] if j == 0 else []) + (["east"] if j == strips - 1 else []) \
                + (["north"] if i == 0 else []) + (["south"] if i == pieces - 1 else [])
            elements.append(element(f"Deck{i}-{j}", (x1, -0.12, z0 + slope * i / pieces), (x2, 0, z0 + slope * (i + 1) / pieces),
                                    "planks", faces, rotation=("x", -angle, (0, 0, z0))))
    for n, z in enumerate((-1.5, 0.5, 2.5)):
        height = RAMP_HEIGHT * (z - z0) / RAMP_LENGTH
        for side, x in (("L", -HALF), ("R", HALF - 0.2)):
            elements.append(element(f"Prop{side}{n}", (x, 0, z - 0.1), (x + 0.2, max(0.05, height - 0.1), z + 0.1), "agedplanks"))
    ramps = [{"x1": -HALF, "x2": HALF, "z1": z0, "z2": z0 + RAMP_LENGTH, "height": RAMP_HEIGHT, "thickness": RAMP_THICKNESS}]
    return elements, [], ramps


def model_radius(elements):
    """The farthest any corner of the model reaches from the foot point (blocks): the entity's frustum-culling radius."""
    radius = 0.0
    for e in elements:
        (x1, y1, z1), (x2, y2, z2) = e["from"], e["to"]
        origin = e.get("rotationOrigin", [0, 0, 0])
        for x in (x1, x2):
            for y in (y1, y2):
                for z in (z1, z2):
                    p = [x - origin[0], y - origin[1], z - origin[2]]
                    for axis in "XYZ":
                        theta = math.radians(e.get("rotation" + axis, 0))
                        c, n = math.cos(theta), math.sin(theta)
                        px, py, pz = p
                        if axis == "X":
                            p = [px, py * c - pz * n, py * n + pz * c]
                        elif axis == "Y":
                            p = [px * c + pz * n, py, -px * n + pz * c]
                        else:
                            p = [px * c - py * n, px * n + py * c, pz]
                    corner = [p[0] + origin[0] - 8, p[1] + origin[1], p[2] + origin[2] - 8]
                    radius = max(radius, math.sqrt(sum(v * v for v in corner)) / 16)
    return radius


CATALOG = {"barricade": barricade, "log": log, "arch": arch, "wall": wall, "wagon": wagon, "ramp": ramp}


def write():
    SHAPES.mkdir(parents=True, exist_ok=True)
    ENTITIES.mkdir(parents=True, exist_ok=True)
    for code, build in CATALOG.items():
        elements, boxes, ramps = build()
        used = sorted({face["texture"][1:] for e in elements for face in e["faces"].values()})
        shape = {"textureWidth": 16, "textureHeight": 16, "textures": {t: TEXTURES[t] for t in used}, "elements": elements}
        (SHAPES / f"{code}.json").write_text(json.dumps(shape, indent=1) + "\n")

        xs = [b[k] for b in boxes for k in ("x1", "x2")] + [r[k] for r in ramps for k in ("x1", "x2")]
        zs = [b[k] for b in boxes for k in ("z1", "z2")] + [r[k] for r in ramps for k in ("z1", "z2")]
        ys = [b["y2"] for b in boxes] + [r["height"] for r in ramps]
        collider = {"boxes": boxes, "ramps": ramps}
        entity = {
            "code": f"obstacle-{code}",
            "class": "VintageSurfers.Obstacle",
            "tags": ["inanimate"],
            "hitboxSize": {"x": round(max(map(abs, xs)) * 2, 3), "y": round(max(ys), 3)},
            # extent: how far the model reaches from its foot point, for frustum culling.
            "attributes": {"obstacleKind": code, "extent": round(model_radius(elements) + 0.05, 3)},
            "behaviorConfigs": {"vintagesurfers.trackcollider": collider},
            "client": {
                "renderer": "Shape",
                "shape": {"base": f"vintagesurfers:entity/obstacle/{code}"},
                "behaviors": [{"code": "vintagesurfers.trackcollider"}],
            },
            "server": {"behaviors": [{"code": "vintagesurfers.trackcollider"}]},
            "sounds": {},
        }
        (ENTITIES / f"{code}.json").write_text(json.dumps(entity, indent=1) + "\n")
        print(f"{code}: {len(elements)} elements, {len(boxes)} boxes, {len(ramps)} ramps")


if __name__ == "__main__":
    write()
