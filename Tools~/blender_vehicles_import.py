"""OTT Vertex Drive - vehicle bodies into Blender (run inside Blender: Text Editor, or blender_exec.py over the Blender
MCP socket).

Input: the JSON of the planner's Vehicles tab > "Export bodies for Blender..." (VDBuild.ExportBodies: one entry per kind
and body variant in vehicle space - vertices, normals, colours rgb + emission, part ids, triangles, light sprites).
Output: a collection ("Traffic Vehicles") with one mesh object per body ("Traffic Box Truck" ...), laid out in rows
(a row per kind along +y, the variants along +x, 7 m apart), materials per part and colour ("Traffic Paint 1A2B3C",
emission where the shader emits), a "Col" colour attribute with the raw rgb + emission, smooth shading on the round parts,
and the light sprites as small emissive spheres parented to their body (glow_facing / glow_phase properties kept).
Unity -> Blender: Unity (x, y, z) = Blender (-x, z, -y); a body's nose points to Blender -y; the winding flip is undone.
Edit the bodies (move vertices, add faces, recolour or swap materials, move or add light spheres), then run
blender_vehicles_pull.py and import its JSON in the planner (Vehicles tab > "Import pulled bodies...").
Parameters (globals set before this script runs; blender_exec.py --set NAME=VALUE):
  VD_BODIES      the exported bodies JSON (required)
  VD_PULLED      an earlier pull JSON: those bodies are kept as edited unless VD_FORCE
  VD_FORCE       rebuild the pulled bodies too
  VD_COLLECTION  collection name (default "Traffic Vehicles")
Re-running replaces the collection's objects and meshes (materials are reused). The .blend is never saved here."""
import bpy, bmesh, json, os

JSON = globals().get("VD_BODIES", "")                                  # the planner's "Export bodies for Blender" JSON
OVERRIDES = globals().get("VD_PULLED", "")                              # bodies pulled back earlier (blender_vehicles_pull.py)
FORCE = bool(globals().get("VD_FORCE", False))                          # True: rebuild the pulled vehicles too (their edits are replaced)
COLL = globals().get("VD_COLLECTION", "Traffic Vehicles")
ORIGIN = (0.0, 30.0, 0.0)          # Blender: x along the variants, y along the kinds, z up
SPACING, ROW = 7.0, 14.0
PART_NAMES = {0: "Paint", 1: "Glass", 2: "Head Light", 3: "Tail Light", 4: "Underglow", 5: "Thruster", 6: "Taxi Sign",
              7: "Police Bar", 8: "Amber", 9: "Screen", 10: "Nav Red", 11: "Nav Green", 12: "Strobe", 13: "Windows",
              14: "Trim", 15: "Rotor", 16: "Emergency Bar"}
GLOW_NAMES = {0: "Head", 1: "Tail", 2: "Omni", 3: "Nav", 4: "Strobe", 5: "Police", 8: "Thrust"}


def to_blender(x, y, z):
    return (-x, -z, y)


def set_input(bsdf, name, value):
    if name in bsdf.inputs:
        bsdf.inputs[name].default_value = value


def material(prefix, rgba, part=None):
    r, g, b, e = rgba
    key = "Traffic %s %02X%02X%02X" % (prefix, int(min(r, 1.0) * 255), int(min(g, 1.0) * 255), int(min(b, 1.0) * 255))
    if e > 0: key += " E%.1f" % e
    mat = bpy.data.materials.get(key)
    if mat is not None: return mat
    mat = bpy.data.materials.new(key)
    mat.use_nodes = True
    bsdf = mat.node_tree.nodes.get("Principled BSDF")
    if bsdf is not None:
        set_input(bsdf, "Base Color", (r, g, b, 1.0))
        if part == 0:                                   # paint: wet clear coat
            set_input(bsdf, "Metallic", 0.25); set_input(bsdf, "Roughness", 0.3); set_input(bsdf, "Coat Weight", 0.6)
        elif part == 1:                                 # glass: dark, glossy
            set_input(bsdf, "Roughness", 0.08); set_input(bsdf, "Coat Weight", 1.0)
        elif part == 14:                                # trim
            set_input(bsdf, "Roughness", 0.7)
        else:
            set_input(bsdf, "Roughness", 0.5)
        if e > 0:
            set_input(bsdf, "Emission Color", (r, g, b, 1.0)); set_input(bsdf, "Emission Strength", e * 2.0)
    mat.diffuse_color = (min(r, 1.0), min(g, 1.0), min(b, 1.0), 1.0)
    return mat


def build(v, location, coll):
    name = "Traffic " + v["name"].title()
    nv = len(v["verts"]) // 3
    verts = [to_blender(v["verts"][i * 3], v["verts"][i * 3 + 1], v["verts"][i * 3 + 2]) for i in range(nv)]
    t = v["tris"]
    faces = [(t[i], t[i + 2], t[i + 1]) for i in range(0, len(t), 3)]          # the reflection flipped the winding
    me = bpy.data.meshes.new(name)
    me.from_pydata(verts, [], faces)
    cols, parts, nrm = v["colors"], v["parts"], v["normals"]
    slots = {}
    for p, f in zip(me.polygons, faces):
        i0 = f[0]
        key = (parts[i0], tuple(round(c, 3) for c in cols[i0 * 4:i0 * 4 + 4]))
        if key not in slots:
            slots[key] = len(me.materials)
            me.materials.append(material(PART_NAMES.get(key[0], "Part %d" % key[0]), key[1], key[0]))
        p.material_index = slots[key]
        p.use_smooth = all(abs(nrm[i * 3]) + abs(nrm[i * 3 + 1]) + abs(nrm[i * 3 + 2]) > 0.5 for i in f)
    ca = me.color_attributes.new("Col", "FLOAT_COLOR", "POINT")
    for i in range(nv):
        ca.data[i].color = tuple(cols[i * 4:i * 4 + 4])
    me.validate(clean_customdata=False)
    me.update()
    ob = bpy.data.objects.new(name, me)
    ob.location = location
    ob["traffic_kind"] = v["kind"]; ob["traffic_variant"] = v["variant"]
    coll.objects.link(ob)
    # the light sprites as small emissive spheres
    L = v.get("lights", [])
    stride = 11 if (len(L) and len(L) % 11 == 0) else 9
    for k in range(len(L) // stride):
        x, y, z, gk, size, r, g, b, e = L[k * stride:k * stride + 9]
        facing, phase = (L[k * stride + 9], L[k * stride + 10]) if stride == 11 else (1.0 if int(gk) == 0 else (-1.0 if int(gk) == 1 else 0.0), 0.0)
        bm = bmesh.new()
        bmesh.ops.create_uvsphere(bm, u_segments=8, v_segments=6, radius=max(0.06, size * 0.12))
        lm = bpy.data.meshes.new("%s Light %d" % (name, k))
        bm.to_mesh(lm); bm.free()
        for p in lm.polygons: p.use_smooth = True
        lm.materials.append(material("Glow " + GLOW_NAMES.get(int(gk), "Light"), (r, g, b, max(e, 1.0))))
        lo = bpy.data.objects.new("%s Light %d" % (name, k), lm)
        lo.location = to_blender(x, y, z)
        lo.parent = ob
        lo["glow_facing"] = float(facing); lo["glow_phase"] = float(phase)
        coll.objects.link(lo)
    return ob


def main():
    if not JSON: raise SystemExit("set VD_BODIES to the exported bodies JSON (blender_exec.py --set VD_BODIES=...)")
    data = json.load(open(JSON))
    coll = bpy.data.collections.get(COLL)
    if coll is None:
        coll = bpy.data.collections.new(COLL)
        bpy.context.scene.collection.children.link(coll)
    elif coll.name not in bpy.context.scene.collection.children:
        bpy.context.scene.collection.children.link(coll)
    pulled = set()                                      # vehicles edited here and pulled back: keep them unless FORCE
    if not FORCE and OVERRIDES and os.path.exists(OVERRIDES):
        for v in json.load(open(OVERRIDES)).get("vehicles", []): pulled.add((v["kind"], v["variant"]))
    todo = [v for v in data["vehicles"] if (v["kind"], v["variant"]) not in pulled]
    rebuild = {"Traffic " + v["name"].title() for v in todo}
    for ob in sorted(coll.objects, key=lambda o: 0 if o.parent is not None else 1):   # children first
        root = ob.parent if ob.parent is not None else ob
        if root.name not in rebuild: continue
        me = ob.data
        bpy.data.objects.remove(ob)
        if me is not None and me.users == 0: bpy.data.meshes.remove(me)
    made = []
    for v in todo:
        loc = (ORIGIN[0] + v["variant"] * SPACING, ORIGIN[1] + v["kind"] * ROW, ORIGIN[2] + (30.0 if v["kind"] == 7 else 0.0))
        ob = build(v, loc, coll)
        made.append((ob.name, len(ob.data.vertices), len(ob.data.polygons), len(ob.children)))
    print(json.dumps({"collection": coll.name, "objects": len(coll.objects), "vehicles": made, "kept": sorted(pulled), "file": bpy.data.filepath}))


main()
