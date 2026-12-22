// MIT License - Copyright (c) 2026 Cyrus Otter - see LICENSE.md
//
// Bakes a network into its mesh: every car of every enabled lane, in lane order, as its kind's body variant (procedural
// or model) with the car's lane data in every vertex; density ranks thin each lane evenly. Also: the showroom (one of
// every body), body extents, and the bodies as JSON for the Blender round trip.

using System;
using System.Collections.Generic;
using System.Globalization;
using System.IO;
using System.Text;
using UnityEditor;
using UnityEditor.SceneManagement;
using UnityEngine;

namespace OTTLabs.VertexDrive
{
    public static class VDBuild
    {
        static readonly CultureInfo CI = CultureInfo.InvariantCulture;
        static float Frac(float v) => VDBodies.Frac(v);

        // ------------------------------------------------------------------ paint variety, roof, variant (per car seed)

        /// <summary>The car's paint after the set's paint variety: a share of cars repainted from the extra paints, a
        /// brightness spread; kinds that keep their livery are left alone.</summary>
        public static Color PaintOf(VertexDriveVehicleSet set, VDKind k, Color paint, float seed)
        {
            if (k.keepLivery) return paint;
            float h = Frac(seed * 7.31f);
            int n = set.extraPaints.Count;
            if (h < set.extraShare && n > 0) paint = set.extraPaints[(int)(Frac(seed * 13.7f) * n) % n];
            float b = set.brightnessMin + set.brightnessRange * Frac(seed * 3.3f);
            return new Color(paint.r * b, paint.g * b, paint.b * b, 0f);
        }

        public static Color RoofOf(VertexDriveVehicleSet set, VDKind k, Color paint, float seed)
        {
            if (k.roofIsPaint) return paint;
            float h = Frac(seed * 5.9f);
            if (h < set.blackRoofUpTo) return set.blackRoof;
            if (h < set.silverRoofUpTo) return set.silverRoof;
            return paint;
        }

        /// <summary>The body variant a seed picks (cumulative upTo thresholds after the first variant); a long body falls
        /// back to the first variant where it is not allowed.</summary>
        public static int VariantOf(VDKind k, float seed, bool allowLong)
        {
            float h = Frac(seed * 17.9f);
            for (int i = 1; i < k.variants.Count; i++)
                if (h < k.variants[i].upTo) return k.variants[i].longBody && !allowLong ? 0 : i;
            return 0;
        }

        public static bool OnCall(float seed) => Frac(seed * 23.7f) < 0.5f;

        /// <summary>Builds one car into b (set b's lane fields first) and returns the variant it got. variant >= 0 forces a
        /// variant; forceCall turns every emergency bar on (showroom); useModels = false builds the procedural body even
        /// where a model replaces it (the Blender export); scaled = false leaves out the variant's body scale (the Blender
        /// export: bodies travel unscaled, so a pulled model is scaled once, at the build).</summary>
        public static int Vehicle(VDMeshBuilder b, VertexDriveVehicleSet set, int kind, int flags, Color paint, Color glow, float seed,
                                  bool allowLong = false, int variant = -1, bool forceCall = false, bool useModels = true, bool scaled = true)
        {
            var k = set.Kind(kind);
            paint = PaintOf(set, k, paint, seed);
            var roof = RoofOf(set, k, paint, seed);
            int v = variant >= 0 ? Mathf.Min(variant, k.variants.Count - 1) : VariantOf(k, seed, allowLong);
            bool call = forceCall || OnCall(seed);
            var vr = k.variants[v];
            var ctx = new VDBodyContext { paint = paint, roof = roof, glow = glow, flags = flags, seed = seed, onCall = call };
            int v0 = b.pos.Count, g0 = b.glow.Count;
            if (useModels && vr.model != null && vr.model.vertices.Length > 0) EmitModel(b, vr, ctx);
            else VDBodies.Build(b, vr.body, ctx);
            if (scaled && vr.Scale != Vector3.one) ScaleBody(b, v0, g0, vr.Scale);
            return v;
        }

        // The vertices from v0 on in vehicle space: body positions scale about the origin (normals with the inverse scale,
        // zero = flat stays zero); a light sprite keeps its centre in the normal channel, so both scale; a beam (its
        // origin in the normal channel) moves with its lamp and keeps its length and width.
        static void ScaleBody(VDMeshBuilder b, int v0, int g0, Vector3 s)
        {
            var glowVerts = new HashSet<int>();
            for (int i = g0; i < b.glow.Count; i++) glowVerts.Add(b.glow[i]);
            for (int i = v0; i < b.pos.Count; i++)
            {
                if (!glowVerts.Contains(i))
                {
                    b.pos[i] = Vector3.Scale(b.pos[i], s);
                    var n = b.nrm[i];
                    if (n.sqrMagnitude > 0f) b.nrm[i] = new Vector3(n.x / s.x, n.y / s.y, n.z / s.z).normalized;
                    continue;
                }
                int gk = (int)(b.uv0[i].x + 0.5f);
                if (gk == VDParts.GBeam || gk == VDParts.GSearch)
                {
                    var o = b.nrm[i];
                    var so = Vector3.Scale(o, s);
                    b.pos[i] += so - o;
                    b.nrm[i] = so;
                }
                else
                {
                    b.pos[i] = Vector3.Scale(b.pos[i], s);
                    b.nrm[i] = Vector3.Scale(b.nrm[i], s);
                }
            }
        }

        static Dictionary<string, Color> SlotsOf(string body, VDBodyContext c)
        {
            var scratch = new VDMeshBuilder();
            VDBodies.Build(scratch, body, c);
            return new Dictionary<string, Color>(scratch.Slots);
        }

        static bool Close(Color a, Color b) => Mathf.Abs(a.r - b.r) < 0.006f && Mathf.Abs(a.g - b.g) < 0.006f && Mathf.Abs(a.b - b.b) < 0.006f;

        // A model carries the colours of the look it was exported with (referenceSlots): every colour matching one of those
        // slots becomes this car's slot colour (paint, roof, cargo, hull, tank, glow); the rest stay as modelled.
        static void EmitModel(VDMeshBuilder b, VDVariant vr, VDBodyContext c)
        {
            var m = vr.model;
            string slotBody = string.IsNullOrEmpty(m.slotBody) ? vr.body : m.slotBody;
            var car = SlotsOf(slotBody, c);
            foreach (var kv in car) b.Slots[kv.Key] = kv.Value;
            var show = m.referenceSlots;
            Color Recolour(Color col)
            {
                foreach (var s in show)
                    if (Close(col, s.color) && car.TryGetValue(s.name, out var cc)) return new Color(cc.r, cc.g, cc.b, col.a);
                return col;
            }
            b.Custom(m, Recolour, c.flags, c.onCall);
        }

        /// <summary>The slot colours of a kind / variant in its showroom look: the reference look of exported bodies.</summary>
        public static List<VDSlot> ShowroomSlots(VertexDriveVehicleSet set, int kind, int v)
        {
            var k = set.Kind(kind);
            float ss = Frac(k.showroomSeed + 0.173f * v);
            Color sp = PaintOf(set, k, k.showroomPaint, ss);
            var ctx = new VDBodyContext { paint = sp, roof = RoofOf(set, k, sp, ss), glow = set.showroomGlow, flags = (int)k.showroomFlags, seed = ss, onCall = true };
            var list = new List<VDSlot>();
            foreach (var kv in SlotsOf(k.variants[Mathf.Clamp(v, 0, k.variants.Count - 1)].body, ctx)) list.Add(new VDSlot(kv.Key, kv.Value));
            return list;
        }

        // ------------------------------------------------------------------ density ranks

        /// <summary>Density rank (0..1) per car of every lane in `lanes` (the build's lane order): within a lane the cars
        /// (by phase) take golden-ratio steps from a per-lane offset, so any density thins every lane evenly along its
        /// length; signalled lanes stay below signalledRankScale (shown at every density but off: a thinned queue shows
        /// holes); a lane's own rankScale multiplies its ranks; kinds marked alwaysShown get 0. On a rail lane the
        /// carriages of one train (one phase) share a rank: a train shows whole or not at all.</summary>
        public static float[][] Ranks(VertexDriveNetwork net, List<VDLane> lanes)
        {
            var set = net.vehicles;
            var ranks = new float[lanes.Count][];
            for (int li = 0; li < lanes.Count; li++)
            {
                var cars = lanes[li].cars;
                ranks[li] = new float[cars.Count];
                if (!net.build.densityRanks || cars.Count == 0) continue;
                var order = new List<int>(cars.Count);
                for (int k = 0; k < cars.Count; k++) order.Add(k);
                order.Sort((x, y) => cars[x].phase.CompareTo(cars[y].phase));
                float offset = Mathf.Repeat(li * 0.7548777f, 1f);
                bool rail = lanes[li].type == VDLaneType.Rail;
                float scale = (lanes[li].lapPeriod > 0f && !rail ? net.build.signalledRankScale : 1f) * lanes[li].RankScale;
                int step = -1;
                float lastPhase = float.NaN;
                for (int q = 0; q < order.Count; q++)
                {
                    var car = cars[order[q]];
                    if (!rail || car.phase != lastPhase) { step++; lastPhase = car.phase; }
                    bool always = set != null && set.Kind(car.kind).alwaysShown;
                    ranks[li][order[q]] = always ? 0f : scale * Mathf.Repeat(offset + step * 0.618034f, 1f);
                }
            }
            return ranks;
        }

        /// <summary>The lanes a build bakes (enabled ones, in order) - also the lane indices of the exported JSON.</summary>
        public static List<VDLane> BuiltLanes(VertexDriveNetwork net)
        {
            var list = new List<VDLane>();
            foreach (var l in net.lanes) if (l.enabled) list.Add(l);
            return list;
        }

        // the lane data of one car (A / B / C / S: one record of the lane data texture; K: uv4 kind + flags)
        public static void SetLane(VDMeshBuilder b, VertexDriveVehicleSet set, VDLane lane, VDCar car)
        {
            b.A = lane.a;
            b.B = lane.b;
            b.C = new Vector4((int)lane.type + 10f * lane.lapPeriod, lane.speed, car.phase, car.seed);
            if (lane.type == VDLaneType.Rail)
            {
                // rails: the lane's path goes into the lane data once (VDMeshWriter.Fill); A.x = its number until then
                var rp = VDRail.Path(lane);
                b.A = new Vector4(b.Rail(lane, rp), rp.pts.Length, rp.length, rp.stopS.Length);
                b.S = new Vector4(car.offset, lane.wheelbase * 0.5f, rp.closed ? 1f : 0f, 0f);
            }
            else if (lane.type == VDLaneType.Dock) b.S = lane.dockTimes;
            else if (lane.type == VDLaneType.Loop) b.S = new Vector4(set.Kind(car.kind).bankScale, 0f, 0f, 0f);   // loops: S.x = bank scale
            else b.S = car.stops;
            b.K = new Vector4(car.kind, (int)car.flags, 0, 0);
            b.Parked = lane.parkedLights;
        }

        public static bool AllowLong(VDLane lane) => lane.lapPeriod <= 0f && (lane.type == VDLaneType.Line || lane.type == VDLaneType.Loop || lane.type == VDLaneType.Street);

        static Color Rgb(Color c, float a) => new Color(c.r, c.g, c.b, a);

        // ------------------------------------------------------------------ build

        /// <summary>Raised after every build (mesh written, renderer bound, JSON exported) with the network that was built:
        /// for the tools that derive from it (lane markings and signals, sound). A handler that throws is logged and does
        /// not fail the build.</summary>
        public static event Action<VertexDriveNetwork> Built;

        /// <summary>Bakes the network into its mesh asset (refilled in place), binds it to the scene renderer, exports the
        /// JSON. Returns a report.</summary>
        public static string Build(VertexDriveNetwork net)
        {
            if (net == null) return "no network";
            if (net.vehicles == null) return net.name + ": no vehicle set";
            if (string.IsNullOrEmpty(net.build.meshPath)) return net.name + ": no mesh path";
            net.EnsureIds();
            var set = net.vehicles;
            var lanes = BuiltLanes(net);
            var ranks = Ranks(net, lanes);
            var b = new VDMeshBuilder();
            var counts = new Dictionary<(int, int), int>();
            int cars = 0;
            for (int li = 0; li < lanes.Count; li++)
            {
                var lane = lanes[li];
                for (int ci = 0; ci < lane.cars.Count; ci++)
                {
                    var car = lane.cars[ci];
                    b.Rank = ranks[li][ci];
                    SetLane(b, set, lane, car);
                    int v = Vehicle(b, set, car.kind, (int)car.flags, Rgb(car.paint, 0f), Rgb(car.glow, 1f), car.seed, AllowLong(lane), car.variant);
                    counts[(car.kind, v)] = counts.TryGetValue((car.kind, v), out int n) ? n + 1 : 1;
                    cars++;
                }
            }
            string meshName = string.IsNullOrEmpty(net.build.meshName) ? net.name : net.build.meshName;
            var mesh = VDMeshWriter.Fill(b, net.build.meshPath, meshName, new Bounds(net.build.boundsCentre, net.build.boundsSize));
            string bind = BindRenderer(net, mesh);
            string export = "";
            if (!string.IsNullOrEmpty(net.build.exportJsonPath)) export = "; " + VDJson.ExportBuild(net);
            string after = "";
            if (Built != null)
            {
                try { Built(net); }
                catch (Exception e) { Debug.LogException(e); after = "; a Built handler failed: " + e.Message; }
            }
            return string.Format(CI, "{0}: {1} lanes, {2} vehicles ({3}), {4} verts, {5} body tris, {6} glow tris{7}{8}{9}",
                net.build.meshPath, lanes.Count, cars, CountText(set, counts), b.pos.Count, b.body.Count / 3, b.glow.Count / 3, bind, export, after);
        }

        public static string CountText(VertexDriveVehicleSet set, Dictionary<(int, int), int> counts)
        {
            var parts = new List<string>();
            for (int kind = 0; kind < set.kinds.Count; kind++)
                for (int v = 0; v < set.kinds[kind].variants.Count; v++)
                    if (counts.TryGetValue((kind, v), out int n) && n > 0) parts.Add(set.kinds[kind].variants[v].name + " " + n);
            return string.Join(", ", parts);
        }

        /// <summary>Cars per kind / variant of a network (enabled lanes).</summary>
        public static Dictionary<(int, int), int> Census(VertexDriveNetwork net)
        {
            var counts = new Dictionary<(int, int), int>();
            var set = net.vehicles;
            if (set == null) return counts;
            foreach (var lane in BuiltLanes(net))
            {
                bool allowLong = AllowLong(lane);
                foreach (var car in lane.cars)
                {
                    var k = set.Kind(car.kind);
                    int v = car.variant >= 0 ? Mathf.Min(car.variant, k.variants.Count - 1) : VariantOf(k, car.seed, allowLong);
                    counts[(car.kind, v)] = counts.TryGetValue((car.kind, v), out int n) ? n + 1 : 1;
                }
            }
            return counts;
        }

        static string BindRenderer(VertexDriveNetwork net, Mesh mesh)
        {
            string path = net.build.rendererPath;
            if (string.IsNullOrEmpty(path)) return "";
            var go = FindScenePath(path);
            bool created = false;
            if (go == null)
            {
                go = CreateScenePath(path);
                created = true;
            }
            var mf = go.GetComponent<MeshFilter>(); if (mf == null) mf = go.AddComponent<MeshFilter>();
            var mr = go.GetComponent<MeshRenderer>(); if (mr == null) mr = go.AddComponent<MeshRenderer>();
            bool changed = created || mf.sharedMesh != mesh;
            mf.sharedMesh = mesh;
            if (created)
            {
                if (net.build.materials != null && net.build.materials.Length > 0) mr.sharedMaterials = net.build.materials;
                mr.shadowCastingMode = UnityEngine.Rendering.ShadowCastingMode.Off;
                mr.receiveShadows = false;
                mr.lightProbeUsage = UnityEngine.Rendering.LightProbeUsage.Off;
                GameObjectUtility.SetStaticEditorFlags(go, 0);
            }
            if (changed)
            {
                EditorUtility.SetDirty(go);
                EditorSceneManager.MarkSceneDirty(go.scene);
            }
            string lanes = VDLaneData.Bind(mr, VDMeshWriter.DataOf(mesh), mesh.name);
            return (created ? "; created " + path : (changed ? "; mesh assigned to " + path : "")) + lanes;
        }

        /// <summary>A scene object by its hierarchy path ("Vertex Drive/Traffic").</summary>
        public static GameObject FindScenePath(string path)
        {
            var go = GameObject.Find(path);
            if (go != null) return go;
            // inactive objects: walk the roots
            var names = path.Split('/');
            for (int s = 0; s < UnityEngine.SceneManagement.SceneManager.sceneCount; s++)
            {
                var scene = UnityEngine.SceneManagement.SceneManager.GetSceneAt(s);
                if (!scene.isLoaded) continue;
                foreach (var root in scene.GetRootGameObjects())
                {
                    if (root.name != names[0]) continue;
                    var t = root.transform;
                    for (int i = 1; i < names.Length && t != null; i++) t = t.Find(names[i]);
                    if (t != null) return t.gameObject;
                }
            }
            return null;
        }

        static GameObject CreateScenePath(string path)
        {
            var names = path.Split('/');
            Transform parent = null;
            GameObject go = null;
            for (int i = 0; i < names.Length; i++)
            {
                string sub = string.Join("/", names, 0, i + 1);
                go = FindScenePath(sub);
                if (go == null)
                {
                    go = new GameObject(names[i]);
                    Undo.RegisterCreatedObjectUndo(go, "Vertex Drive renderer");
                    if (parent != null) go.transform.SetParent(parent, false);
                }
                parent = go.transform;
            }
            return go;
        }

        public static void EnsureFolder(string folder)
        {
            folder = folder.Replace('\\', '/').TrimEnd('/');
            if (string.IsNullOrEmpty(folder) || AssetDatabase.IsValidFolder(folder)) return;
            string parent = Path.GetDirectoryName(folder).Replace('\\', '/');
            EnsureFolder(parent);
            AssetDatabase.CreateFolder(parent, Path.GetFileName(folder));
        }

        // ------------------------------------------------------------------ showroom

        public const string ShowroomName = "Vertex Drive Showroom";

        /// <summary>One vehicle of every kind and variant parked in a grid at (x, y, z) facing +z: a row per kind (14 m apart
        /// toward -z, variants `spacing` apart along +x, kinds marked alwaysShown 30 m up), every emergency bar on, as the scene
        /// object "Vertex Drive Showroom" (parent: the network's renderer's parent) with the renderer's materials. `only` =
        /// comma-separated variant names ("" = all) builds just those side by side at (x, y, z). Returns "name:x,y,z;" per
        /// vehicle after a '|'.</summary>
        public static string Showroom(VertexDriveNetwork net, float x, float y, float z, float spacing, string only)
        {
            var set = net.vehicles;
            if (set == null) return "no vehicle set";
            var b = new VDMeshBuilder();
            var want = string.IsNullOrEmpty(only) ? null : new HashSet<string>(only.Split(','));
            var sb = new StringBuilder();
            int n = 0;
            for (int kind = 0; kind < set.kinds.Count; kind++)
            {
                var k = set.kinds[kind];
                for (int v = 0; v < k.variants.Count; v++)
                {
                    if (want != null && !want.Contains(k.variants[v].name)) continue;
                    var p = want != null ? new Vector3(x + n * spacing, y, z)
                          : (k.alwaysShown ? new Vector3(x, y + 30f, z - kind * 14f) : new Vector3(x + v * spacing, y, z - kind * 14f));
                    float seed = Frac(k.showroomSeed + 0.173f * v);
                    b.Rank = 0f;
                    b.A = new Vector4(p.x, p.y, p.z, 0.05f);                                  // hover lane with no amplitude: parked
                    b.B = Vector4.zero;
                    b.C = new Vector4(3f, 0f, 0f, seed);
                    b.S = Vector4.zero;
                    b.K = new Vector4(kind, (int)k.showroomFlags, 0, 0);
                    b.Parked = false;
                    Vehicle(b, set, kind, (int)k.showroomFlags, k.showroomPaint, set.showroomGlow, seed, true, v, true);
                    sb.AppendFormat(CI, "{0}:{1:F2},{2:F2},{3:F2};", k.variants[v].name, p.x, p.y, p.z);
                    n++;
                }
            }
            string meshPath = ShowroomMeshPath(net);
            var mesh = VDMeshWriter.Fill(b, meshPath, ShowroomName, new Bounds(net.build.boundsCentre, net.build.boundsSize));
            var target = string.IsNullOrEmpty(net.build.rendererPath) ? null : FindScenePath(net.build.rendererPath);
            Transform parent = target != null ? target.transform.parent : null;
            var t = parent != null ? parent.Find(ShowroomName) : null;
            GameObject go = t != null ? t.gameObject : (parent == null ? GameObject.Find(ShowroomName) : null);
            if (go == null)
            {
                go = new GameObject(ShowroomName);
                if (parent != null) go.transform.SetParent(parent, false);
            }
            var mf = go.GetComponent<MeshFilter>(); if (mf == null) mf = go.AddComponent<MeshFilter>();
            var mr = go.GetComponent<MeshRenderer>(); if (mr == null) mr = go.AddComponent<MeshRenderer>();
            mf.sharedMesh = mesh;
            if (target != null && target.GetComponent<MeshRenderer>() != null) mr.sharedMaterials = target.GetComponent<MeshRenderer>().sharedMaterials;
            else if (net.build.materials != null && net.build.materials.Length > 0) mr.sharedMaterials = net.build.materials;
            mr.shadowCastingMode = UnityEngine.Rendering.ShadowCastingMode.Off;
            mr.lightProbeUsage = UnityEngine.Rendering.LightProbeUsage.Off;
            GameObjectUtility.SetStaticEditorFlags(go, 0);
            string lanes = VDLaneData.Bind(mr, VDMeshWriter.DataOf(mesh), mesh.name);   // copies "(Vertex Drive Showroom)" of the traffic's materials
            return string.Format(CI, "showroom at {0} {1} {2}: {3} vehicles, {4} verts, {5} body tris{6}|{7}", x, y, z, n, b.pos.Count, b.body.Count / 3, lanes, sb);
        }

        static string ShowroomMeshPath(VertexDriveNetwork net)
        {
            string dir = Path.GetDirectoryName(net.build.meshPath)?.Replace('\\', '/');
            return (string.IsNullOrEmpty(dir) ? "Assets" : dir) + "/" + ShowroomName + ".asset";
        }

        public static string ShowroomClear(VertexDriveNetwork net)
        {
            var target = net != null && !string.IsNullOrEmpty(net.build.rendererPath) ? FindScenePath(net.build.rendererPath) : null;
            var t = target != null && target.transform.parent != null ? target.transform.parent.Find(ShowroomName) : null;
            var go = t != null ? t.gameObject : GameObject.Find(ShowroomName);
            if (go != null) UnityEngine.Object.DestroyImmediate(go);
            bool deleted = net != null && AssetDatabase.DeleteAsset(ShowroomMeshPath(net));
            int copies = 0;                                                    // the showroom's lane data copies of the materials
            foreach (string guid in AssetDatabase.FindAssets("t:Material"))
            {
                string mp = AssetDatabase.GUIDToAssetPath(guid);
                if (Path.GetFileNameWithoutExtension(mp).EndsWith(" (" + ShowroomName + ")") && AssetDatabase.DeleteAsset(mp)) copies++;
            }
            return "showroom removed" + (deleted ? " (asset deleted)" : "") + (copies > 0 ? ", " + copies + " material copies deleted" : "");
        }

        // ------------------------------------------------------------------ extents and the Blender round trip

        /// <summary>Body extents per kind and variant (front z, rear z, half width, y range) from the geometry itself.</summary>
        public static string Extents(VertexDriveVehicleSet set)
        {
            var parts = new List<string>();
            for (int kind = 0; kind < set.kinds.Count; kind++)
                for (int v = 0; v < set.kinds[kind].variants.Count; v++)
                {
                    var b = new VDMeshBuilder { K = new Vector4(kind, 3, 0, 0) };
                    Vehicle(b, set, kind, 3, new Color(0.3f, 0.3f, 0.3f), Color.cyan, 0.5f, true, v, true);
                    float zMin = 1e9f, zMax = -1e9f, xMax = 0f, yMin = 1e9f, yMax = -1e9f;
                    foreach (int i in b.body)
                    {
                        var p = b.pos[i];
                        zMin = Mathf.Min(zMin, p.z); zMax = Mathf.Max(zMax, p.z); xMax = Mathf.Max(xMax, Mathf.Abs(p.x));
                        yMin = Mathf.Min(yMin, p.y); yMax = Mathf.Max(yMax, p.y);
                    }
                    parts.Add(string.Format(CI, "{0}.{1} {2}:({3:F2},{4:F2}) w{5:F2} y{6:F2}..{7:F2} verts {8}",
                        kind, v, set.kinds[kind].variants[v].name, zMax, zMin, xMax, yMin, yMax, b.pos.Count));
                }
            return string.Join("\n", parts);
        }

        static readonly Dictionary<(int, int), Vector4> SizeCache = new Dictionary<(int, int), Vector4>();

        /// <summary>MeasureKind, cached per vehicle set and kind (ClearSizeCache after editing bodies).</summary>
        public static Vector4 KindSize(VertexDriveVehicleSet set, int kind)
        {
            if (set == null || set.kinds.Count == 0) return new Vector4(2.6f, -2.6f, 1.2f, 1.5f);
            kind = Mathf.Clamp(kind, 0, set.kinds.Count - 1);
            var key = (set.GetInstanceID(), kind);
            if (!SizeCache.TryGetValue(key, out var s)) SizeCache[key] = s = MeasureKind(set, kind);
            return s;
        }

        static readonly Dictionary<(int, int, int), Vector4> VariantSizeCache = new Dictionary<(int, int, int), Vector4>();
        static readonly Dictionary<(int, int, int), float> VariantBottomCache = new Dictionary<(int, int, int), float>();

        /// <summary>The geometric extent (front, rear, half width, top) of one variant of a kind, cached.</summary>
        public static Vector4 VariantSize(VertexDriveVehicleSet set, int kind, int variant)
        {
            if (set == null || set.kinds.Count == 0) return new Vector4(2.6f, -2.6f, 1.2f, 1.5f);
            kind = Mathf.Clamp(kind, 0, set.kinds.Count - 1);
            variant = Mathf.Clamp(variant, 0, set.kinds[kind].variants.Count - 1);
            var key = (set.GetInstanceID(), kind, variant);
            if (VariantSizeCache.TryGetValue(key, out var s)) return s;
            float zMin = 1e9f, zMax = -1e9f, xMax = 0f, yMax = 0f, yMin = 1e9f;
            var b = new VDMeshBuilder();
            Vehicle(b, set, kind, 3, new Color(0.3f, 0.3f, 0.3f), Color.cyan, 0.5f, true, variant, true);
            foreach (int i in b.body)
            {
                var p = b.pos[i];
                zMin = Mathf.Min(zMin, p.z); zMax = Mathf.Max(zMax, p.z); xMax = Mathf.Max(xMax, Mathf.Abs(p.x)); yMax = Mathf.Max(yMax, p.y); yMin = Mathf.Min(yMin, p.y);
            }
            VariantBottomCache[key] = yMin < 1e8f ? yMin : 0f;
            return VariantSizeCache[key] = new Vector4(zMax, zMin, xMax, yMax);
        }

        /// <summary>The lowest point of one variant's body above (or below) the car's origin, m.</summary>
        public static float VariantBottom(VertexDriveVehicleSet set, int kind, int variant)
        {
            if (set == null || set.kinds.Count == 0) return 0f;
            VariantSize(set, kind, variant);
            kind = Mathf.Clamp(kind, 0, set.kinds.Count - 1);
            variant = Mathf.Clamp(variant, 0, set.kinds[kind].variants.Count - 1);
            return VariantBottomCache.TryGetValue((set.GetInstanceID(), kind, variant), out float y) ? y : 0f;
        }

        /// <summary>The extent of the body a car on a lane really gets (its forced variant, else the seed's pick; long bodies
        /// only where the lane allows them).</summary>
        public static Vector4 CarSize(VertexDriveVehicleSet set, VDLane lane, VDCar car) => VariantSize(set, car.kind, CarVariant(set, lane, car));

        /// <summary>The lowest point of the body a car on a lane gets, relative to its origin.</summary>
        public static float CarBottom(VertexDriveVehicleSet set, VDLane lane, VDCar car) => VariantBottom(set, car.kind, CarVariant(set, lane, car));

        /// <summary>The variant a car on a lane is built with.</summary>
        public static int CarVariant(VertexDriveVehicleSet set, VDLane lane, VDCar car)
        {
            if (set == null || set.kinds.Count == 0) return 0;
            var k = set.Kind(car.kind);
            return car.variant >= 0 ? Mathf.Min(car.variant, k.variants.Count - 1) : VariantOf(k, car.seed, AllowLong(lane));
        }

        public static void ClearSizeCache() { SizeCache.Clear(); VariantSizeCache.Clear(); VariantBottomCache.Clear(); }

        /// <summary>The geometric extent of one kind (front, rear, half width, top) over all its variants.</summary>
        public static Vector4 MeasureKind(VertexDriveVehicleSet set, int kind)
        {
            float zMin = 1e9f, zMax = -1e9f, xMax = 0f, yMax = 0f;
            for (int v = 0; v < set.kinds[kind].variants.Count; v++)
            {
                var b = new VDMeshBuilder();
                Vehicle(b, set, kind, 3, new Color(0.3f, 0.3f, 0.3f), Color.cyan, 0.5f, true, v, true);
                foreach (int i in b.body)
                {
                    var p = b.pos[i];
                    zMin = Mathf.Min(zMin, p.z); zMax = Mathf.Max(zMax, p.z); xMax = Mathf.Max(xMax, Mathf.Abs(p.x)); yMax = Mathf.Max(yMax, p.y);
                }
            }
            return new Vector4(zMax, zMin, xMax, yMax);
        }

        /// <summary>Every kind and variant as its own body (always the procedural one) in one JSON for the Blender import
        /// (Tools~/blender_vehicles.py): per vehicle the vertices (vehicle space), normals, colours (rgb + emission), part
        /// ids, body triangles and the light sprites (x, y, z, glow kind, size, r, g, b, emission, facing, phase). Showroom
        /// looks, every emergency bar on.</summary>
        public static string ExportBodies(VertexDriveVehicleSet set, string jsonPath)
        {
            string full = Path.IsPathRooted(jsonPath) ? jsonPath : Path.Combine(Directory.GetParent(Application.dataPath).FullName, jsonPath);
            var sb = new StringBuilder();
            sb.Append("{\"vehicles\":[");
            int n = 0, totalVerts = 0;
            for (int kind = 0; kind < set.kinds.Count; kind++)
            {
                var k = set.kinds[kind];
                for (int v = 0; v < k.variants.Count; v++)
                {
                    var b = new VDMeshBuilder { K = new Vector4(kind, (int)k.showroomFlags, 0, 0) };
                    Vehicle(b, set, kind, (int)k.showroomFlags, k.showroomPaint, set.showroomGlow, Frac(k.showroomSeed + 0.173f * v), true, v, true, false, false);
                    var map = new Dictionary<int, int>();
                    var order = new List<int>();
                    foreach (int i in b.body) if (!map.ContainsKey(i)) { map[i] = order.Count; order.Add(i); }
                    if (n > 0) sb.Append(',');
                    sb.AppendFormat(CI, "{{\"name\":\"{0}\",\"kind\":{1},\"variant\":{2},\"body\":\"{3}\",\"verts\":[", k.variants[v].name, kind, v, k.variants[v].body);
                    for (int q = 0; q < order.Count; q++) { var p = b.pos[order[q]]; sb.AppendFormat(CI, "{0}{1:F4},{2:F4},{3:F4}", q > 0 ? "," : "", p.x, p.y, p.z); }
                    sb.Append("],\"normals\":[");
                    for (int q = 0; q < order.Count; q++) { var p = b.nrm[order[q]]; sb.AppendFormat(CI, "{0}{1:F3},{2:F3},{3:F3}", q > 0 ? "," : "", p.x, p.y, p.z); }
                    sb.Append("],\"colors\":[");
                    for (int q = 0; q < order.Count; q++) { var c = b.col[order[q]]; sb.AppendFormat(CI, "{0}{1:F4},{2:F4},{3:F4},{4:F3}", q > 0 ? "," : "", c.r, c.g, c.b, c.a); }
                    sb.Append("],\"parts\":[");
                    for (int q = 0; q < order.Count; q++) sb.AppendFormat(CI, "{0}{1}", q > 0 ? "," : "", (int)(b.uv0[order[q]].x + 0.5f));
                    sb.Append("],\"tris\":[");
                    for (int q = 0; q < b.body.Count; q++) sb.AppendFormat(CI, "{0}{1}", q > 0 ? "," : "", map[b.body[q]]);
                    sb.Append("],\"lights\":[");
                    int nl = 0;
                    for (int q = 0; q + 3 < b.glow.Count; q += 6)
                    {
                        int i0 = b.glow[q];
                        float gk = b.uv0[i0].x;
                        if (gk > 5.5f && gk < 7.5f) continue;                                        // beams, searchlights
                        var p = b.pos[i0]; var c = b.col[i0];
                        sb.AppendFormat(CI, "{0}{1:F3},{2:F3},{3:F3},{4},{5:F3},{6:F3},{7:F3},{8:F3},{9:F3},{10:F2},{11:F3}", nl > 0 ? "," : "",
                            p.x, p.y, p.z, (int)(gk + 0.5f), b.uv0[i0].w, c.r, c.g, c.b, c.a, b.uv4[i0].x, b.uv4[i0].y);
                        nl++;
                    }
                    sb.Append("]}");
                    n++; totalVerts += order.Count;
                }
            }
            sb.Append("]}");
            Directory.CreateDirectory(Path.GetDirectoryName(full));
            File.WriteAllText(full, sb.ToString());
            return string.Format(CI, "{0}: {1} bodies, {2} verts", jsonPath, n, totalVerts);
        }

        [Serializable] class PulledJ { public string name, body; public int kind, variant; public float[] verts, normals, colors; public int[] parts, tris; public int[] @fixed; public float[] lights; }
        [Serializable] class PulledRootJ { public string source, pulled; public PulledJ[] vehicles; }

        /// <summary>Bodies pulled back from Blender (Tools~/blender_vehicles_pull.py writes the JSON) become model assets in
        /// `folder` ("<kind> - <variant>.asset", updated in place) and replace the procedural bodies of their variants in
        /// the set. Their reference slots are the showroom look they were exported with.</summary>
        public static string ImportPulledBodies(VertexDriveVehicleSet set, string jsonPath, string folder)
        {
            string full = Path.IsPathRooted(jsonPath) ? jsonPath : Path.Combine(Directory.GetParent(Application.dataPath).FullName, jsonPath);
            if (!File.Exists(full)) return "no file " + jsonPath;
            var root = JsonUtility.FromJson<PulledRootJ>(File.ReadAllText(full));
            if (root == null || root.vehicles == null) return "no vehicles in " + jsonPath;
            EnsureFolder(folder);
            var names = new List<string>();
            Undo.RecordObject(set, "Import pulled bodies");
            foreach (var pv in root.vehicles)
            {
                if (pv.verts == null || pv.tris == null || pv.parts == null || pv.colors == null || pv.normals == null) continue;
                if (pv.kind < 0 || pv.kind >= set.kinds.Count) continue;
                var k = set.kinds[pv.kind];
                if (pv.variant < 0 || pv.variant >= k.variants.Count) continue;
                var vr = k.variants[pv.variant];
                string path = folder.TrimEnd('/') + "/" + k.name + " - " + vr.name + ".asset";
                var m = AssetDatabase.LoadAssetAtPath<VertexDriveVehicleModel>(path);
                bool create = m == null;
                if (create) m = ScriptableObject.CreateInstance<VertexDriveVehicleModel>();
                else Undo.RecordObject(m, "Import pulled bodies");
                int nv = pv.verts.Length / 3;
                m.vertices = new Vector3[nv]; m.normals = new Vector3[nv]; m.colors = new Color[nv]; m.parts = new int[nv]; m.fixedColors = new bool[nv];
                for (int i = 0; i < nv; i++)
                {
                    m.vertices[i] = new Vector3(pv.verts[i * 3], pv.verts[i * 3 + 1], pv.verts[i * 3 + 2]);
                    m.normals[i] = new Vector3(pv.normals[i * 3], pv.normals[i * 3 + 1], pv.normals[i * 3 + 2]);
                    m.colors[i] = new Color(pv.colors[i * 4], pv.colors[i * 4 + 1], pv.colors[i * 4 + 2], pv.colors[i * 4 + 3]);
                    m.parts[i] = pv.parts[i];
                    m.fixedColors[i] = pv.@fixed != null && i < pv.@fixed.Length && pv.@fixed[i] != 0;
                }
                m.triangles = (int[])pv.tris.Clone();
                var lights = new List<VDModelLight>();
                if (pv.lights != null)
                    for (int q = 0; q + 10 < pv.lights.Length; q += 11)
                        lights.Add(new VDModelLight
                        {
                            position = new Vector3(pv.lights[q], pv.lights[q + 1], pv.lights[q + 2]), kind = (int)(pv.lights[q + 3] + 0.5f), size = pv.lights[q + 4],
                            color = new Color(pv.lights[q + 5], pv.lights[q + 6], pv.lights[q + 7], pv.lights[q + 8]), facing = pv.lights[q + 9], phase = pv.lights[q + 10],
                        });
                m.lights = lights.ToArray();
                m.slotBody = string.IsNullOrEmpty(pv.body) ? vr.body : pv.body;
                m.referenceSlots = ShowroomSlots(set, pv.kind, pv.variant);
                m.source = "pulled from " + (root.source ?? "Blender") + " " + (root.pulled ?? "");
                if (create) AssetDatabase.CreateAsset(m, path);
                EditorUtility.SetDirty(m);
                vr.model = m;
                names.Add(vr.name);
            }
            EditorUtility.SetDirty(set);
            AssetDatabase.SaveAssets();
            return names.Count + " model bodies: " + string.Join(", ", names);
        }
    }
}
