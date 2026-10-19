"""OTT Vertex Drive - edited vehicle bodies out of Blender (run inside Blender after blender_vehicles_import.py).

Every body object of the collection is compared with the export it was built from (VD_BODIES): other vertex / face
counts, vertices moved more than 1 mm, other materials or material colours, other light counts (faces are matched by
their vertex sets: Blender drops duplicate and degenerate triangles). The changed bodies (VD_ALL: every body) are written
to VD_OUT in the planner's vehicle space; import that file in the planner (Vehicles tab > "Import pulled bodies...") and
they become model assets that replace the procedural bodies of their variants, recoloured per car (paint, roof, cargo,
glow) except the faces you recoloured here (kept as modelled).
How a body is read: faces are triangulated; the material "Traffic <Part> RRGGBB[ E<em>]" names the part, its Principled
BSDF gives the colour (Base Color) and emission (Emission Strength / 2); smooth faces keep Blender's corner normals, flat
faces get zero normals (the shader flat-shades them); light spheres become sprites again (kind from "Traffic Glow <Kind>",
size = radius / 0.12, facing and blink phase from the glow_facing / glow_phase properties). The object's rotation and scale
apply, its location (the layout grid) does not. Blender -> Unity: Unity (x, y, z) = Blender (-x, z, -y).
Parameters (globals; blender_exec.py --set NAME=VALUE): VD_BODIES (required), VD_OUT (required), VD_COLLECTION, VD_ALL."""
import bpy, json, re, time, mathutils

OUT = globals().get("VD_OUT", "")                  # the pulled bodies JSON the planner imports
EXPORT = globals().get("VD_BODIES", "")            # the export the collection was built from
COLL = globals().get("VD_COLLECTION", "Traffic Vehicles")
ALL = bool(globals().get("VD_ALL", False))
PART_IDS = {"Paint": 0, "Glass": 1, "Head Light": 2, "Tail Light": 3, "Underglow": 4, "Thruster": 5, "Taxi Sign": 6,
            "Police Bar": 7, "Amber": 8, "Screen": 9, "Nav Red": 10, "Nav Green": 11, "Strobe": 12, "Windows": 13,
            "Trim": 14, "Rotor": 15, "Emergency Bar": 16}
GLOW_IDS = {"Head": 0, "Tail": 1, "Omni": 2, "Nav": 3, "Strobe": 4, "Police": 5, "Thrust": 8}
MAT_RE = re.compile(r"^Traffic (.+?) [0-9A-F]{6}(?: E[\d.]+)?(?:\.\d+)?$")


def to_unity(v):
    return (-v.x, v.z, -v.y)


def mat_info(mat):
    """(part, glow kind or None, (r, g, b, emission)) of a material"""
    part, glow = 0, None
    r, g, b, e = 0.3, 0.3, 0.3, 0.0
    if mat is None: return part, glow, (r, g, b, e)
    m = MAT_RE.match(mat.name)
    if m:
        label = m.group(1)
        if label.startswith("Glow "): glow = GLOW_IDS.get(label[5:], 2)
        elif label.startswith("Part "): part = int(label.split()[1])
        else: part = PART_IDS.get(label, 0)
    bsdf = mat.node_tree.nodes.get("Principled BSDF") if (mat.use_nodes and mat.node_tree) else None
    if bsdf is not None:
        c = bsdf.inputs["Base Color"].default_value; r, g, b = c[0], c[1], c[2]
        if "Emission Strength" in bsdf.inputs: e = bsdf.inputs["Emission Strength"].default_value / 2.0
    else:
        c = mat.diffuse_color; r, g, b = c[0], c[1], c[2]
    return part, glow, (r, g, b, e)


def pull_body(ob, ref):
    """vertices (position, normal, part, colour, fixed) and triangles; a face whose material colour differs from the
    export's colour for that face (recoloured in Blender) or that is new is `fixed`: the generator keeps its colour
    instead of re-mapping it per car"""
    me = ob.data
    me.calc_loop_triangles()
    try:
        cn = me.corner_normals; has_cn = True
    except AttributeError:
        has_cn = False
    M = ob.matrix_world.copy(); M.translation = mathutils.Vector((0.0, 0.0, 0.0))
    N = M.to_3x3().inverted().transposed()
    mats = [mat_info(m) for m in me.materials] or [(0, None, (0.3, 0.3, 0.3, 0.0))]
    ref_faces = {}
    if ref is not None and len(me.vertices) == len(ref["verts"]) // 3:
        t = ref["tris"]
        for k in range(0, len(t), 3):
            key = frozenset(t[k:k + 3])
            if len(key) == 3: ref_faces[key] = t[k]
    verts, index, tris = [], {}, []
    for lt in me.loop_triangles:
        poly = me.polygons[lt.polygon_index]
        part, glow, col = mats[min(poly.material_index, len(mats) - 1)]
        i0 = ref_faces.get(frozenset(poly.vertices))
        fixed = 1
        if i0 is not None:
            rc = ref["colors"][i0 * 4:i0 * 4 + 4]
            if max(abs(col[k] - rc[k]) for k in range(3)) <= 0.004: fixed = 0
        ids = []
        for li, vi in zip(lt.loops, lt.vertices):
            p = to_unity(M @ me.vertices[vi].co)
            if poly.use_smooth:
                n = N @ (cn[li].vector if has_cn else me.vertices[vi].normal)
                n = to_unity(n.normalized())
            else:
                n = (0.0, 0.0, 0.0)
            key = (round(p[0], 4), round(p[1], 4), round(p[2], 4), round(n[0], 3), round(n[1], 3), round(n[2], 3),
                   part, round(col[0], 4), round(col[1], 4), round(col[2], 4), round(col[3], 3), fixed)
            idx = index.get(key)
            if idx is None:
                idx = len(verts); index[key] = idx; verts.append(key)
            ids.append(idx)
        a, b, c = ids
        tris += [a, c, b]                                  # undo the reflection's winding flip
    return verts, tris


def pull_lights(ob):
    out = []
    kids = sorted((c for c in ob.children if c.type == 'MESH'), key=lambda c: c.name)
    for i, lo in enumerate(kids):
        part, glow, col = mat_info(lo.data.materials[0] if lo.data.materials else None)
        if glow is None: continue
        loc = to_unity(lo.matrix_local.translation)
        radius = max(lo.dimensions) / 2.0
        size = max(0.3, radius / 0.12)
        facing = float(lo.get("glow_facing", 1.0 if glow == 0 else (-1.0 if glow == 1 else 0.0)))
        phase = float(lo.get("glow_phase", 0.5 * (i % 2) if glow == 5 else 0.0))
        out += [round(loc[0], 3), round(loc[1], 3), round(loc[2], 3), glow, round(size, 3),
                round(col[0], 3), round(col[1], 3), round(col[2], 3), round(col[3], 3), facing, phase]
    return out


def changed_against(ob, ref):
    """why the object differs from the export entry (None = unchanged). Blender's mesh validation drops the export's
    duplicate and degenerate triangles (the blimp hull's pole fans), so faces are matched by their vertex index set,
    not by position in the list."""
    if ref is None: return "not in the export"
    me = ob.data
    nv = len(ref["verts"]) // 3
    if len(me.vertices) != nv: return "vertex count %d vs %d" % (len(me.vertices), nv)
    t = ref["tris"]
    faces = {}
    for k in range(0, len(t), 3):
        key = frozenset(t[k:k + 3])
        if len(key) == 3: faces[key] = t[k]                       # a real triangle: its first vertex carries part + colour
    if len(me.polygons) != len(faces): return "face count %d vs %d" % (len(me.polygons), len(faces))
    M = ob.matrix_world.copy(); M.translation = mathutils.Vector((0.0, 0.0, 0.0))
    worst = 0.0
    for i, vert in enumerate(me.vertices):
        p = to_unity(M @ vert.co)
        d = max(abs(p[0] - ref["verts"][i * 3]), abs(p[1] - ref["verts"][i * 3 + 1]), abs(p[2] - ref["verts"][i * 3 + 2]))
        if d > worst: worst = d
    if worst > 1e-3: return "vertices moved (up to %.3f m)" % worst
    mats = [mat_info(m) for m in me.materials] or [(0, None, (0.3, 0.3, 0.3, 0.0))]
    for p in me.polygons:
        i0 = faces.get(frozenset(p.vertices))
        if i0 is None: return "face %d is new" % p.index
        part, glow, col = mats[min(p.material_index, len(mats) - 1)]
        if part != ref["parts"][i0]: return "face %d part %d vs %d" % (p.index, part, ref["parts"][i0])
        rc = ref["colors"][i0 * 4:i0 * 4 + 4]
        if max(abs(col[k] - rc[k]) for k in range(3)) > 0.004 or abs(col[3] - rc[3]) > 0.05: return "material colour of face %d" % p.index
    nl = len([c for c in ob.children if c.type == 'MESH'])
    stride = 11 if len(ref.get("lights", [])) % 11 == 0 and len(ref.get("lights", [])) else 9
    if nl != len(ref.get("lights", [])) // stride: return "light count %d vs %d" % (nl, len(ref.get("lights", [])) // stride)
    return None


def main():
    if not OUT or not EXPORT: raise SystemExit("set VD_BODIES (the export) and VD_OUT (where to write) - blender_exec.py --set NAME=VALUE")
    export = json.load(open(EXPORT))
    by_name = {("Traffic " + v["name"].title()): v for v in export["vehicles"]}
    coll = bpy.data.collections.get(COLL)
    if coll is None: raise SystemExit("no collection " + COLL)
    vehicles, unchanged, report = [], [], []
    for ob in sorted((o for o in coll.objects if o.parent is None and o.type == 'MESH'), key=lambda o: (o.get("traffic_kind", 99), o.get("traffic_variant", 99))):
        ref = by_name.get(ob.name)
        why = changed_against(ob, ref)
        if why is None and not ALL:
            unchanged.append(ob.name); continue
        verts, tris = pull_body(ob, ref)
        kind = int(ob.get("traffic_kind", ref["kind"] if ref else -1)); variant = int(ob.get("traffic_variant", ref["variant"] if ref else 0))
        name = ref["name"] if ref else ob.name[8:].lower()
        vehicles.append({"name": name, "kind": kind, "variant": variant,
                         "verts": [c for k in verts for c in k[0:3]], "normals": [c for k in verts for c in k[3:6]],
                         "colors": [c for k in verts for c in k[7:11]], "parts": [k[6] for k in verts], "fixed": [k[11] for k in verts],
                         "tris": tris, "lights": pull_lights(ob)})
        report.append({"name": ob.name, "why": why or "pulled (ALL)", "verts": len(verts), "tris": len(tris) // 3,
                       "fixed": sum(k[11] for k in verts), "lights": len(vehicles[-1]["lights"]) // 11})
    json.dump({"source": bpy.data.filepath, "pulled": time.strftime("%Y-%m-%d %H:%M"), "vehicles": vehicles}, open(OUT, "w"), separators=(",", ":"))
    print(json.dumps({"written": OUT, "changed": report, "unchanged": len(unchanged)}))


main()
