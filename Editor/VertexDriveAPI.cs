// MIT License - Copyright (c) 2026 Cyrus Otter - see LICENSE.md
//
// Headless entry points (scripts, CI, the OTT Labs MCP's editor/invoke_static): every method takes asset paths and
// returns a report string. Type: OTTLabs.VertexDrive.VertexDriveAPI. The [McpTool] descriptions are what the OTT Labs
// MCP shows in project/list; project/call {name: "VertexDriveAPI.Validate", kwargs: {...}} runs a method.

using System;
using System.Globalization;
using System.IO;
using System.Text;
using UnityEditor;
using UnityEngine;

namespace OTTLabs.VertexDrive
{
    public static class VertexDriveAPI
    {
        static readonly CultureInfo CI = CultureInfo.InvariantCulture;

        static VertexDriveNetwork Net(string path)
        {
            var n = AssetDatabase.LoadAssetAtPath<VertexDriveNetwork>(path);
            if (n == null) throw new ArgumentException("no Vertex Drive network at " + path);
            return n;
        }

        static VertexDriveVehicleSet Set(string path)
        {
            var s = AssetDatabase.LoadAssetAtPath<VertexDriveVehicleSet>(path);
            if (s == null) throw new ArgumentException("no Vertex Drive vehicle set at " + path);
            return s;
        }

        /// <summary>The package's own assets (run once when developing the package): Materials/Vertex Drive Body.mat and
        /// Glow.mat on the generic shaders, Vehicles/Classic Vehicles.asset. Reports shader compile messages.</summary>
        public static string CreatePackageAssets()
        {
            var sb = new StringBuilder();
            string root = VDPackage.Root;
            foreach (var (shader, file) in new[] { ("OTT Labs/Vertex Drive/Body", "Vertex Drive Body.mat"), ("OTT Labs/Vertex Drive/Glow", "Vertex Drive Glow.mat") })
            {
                var sh = Shader.Find(shader);
                if (sh == null) { sb.AppendLine("missing shader " + shader); continue; }
                foreach (var m in ShaderUtil.GetShaderMessages(sh)) sb.AppendLine(shader + ": " + m.severity + " " + m.message + " (line " + m.line + ")");
                sb.AppendLine(shader + (ShaderUtil.ShaderHasError(sh) ? ": HAS ERRORS" : ": compiles"));
                string path = root + "/Materials/" + file;
                var mat = AssetDatabase.LoadAssetAtPath<Material>(path);
                if (mat == null) { VDBuild.EnsureFolder(root + "/Materials"); mat = new Material(sh); AssetDatabase.CreateAsset(mat, path); }
                else mat.shader = sh;
                EditorUtility.SetDirty(mat);
            }
            sb.AppendLine(CreateClassicSet(root + "/Vehicles/Classic Vehicles.asset"));
            AssetDatabase.SaveAssets();
            return sb.ToString();
        }

        /// <summary>The UdonSharp assets of the clock (run once when developing the package): the U# assembly definition for
        /// Runtime/Udon and the program asset of VertexDriveClock (found by reflection, no hard UdonSharp reference).</summary>
        public static string CreateUdonAssets()
        {
            var sb = new StringBuilder();
            string dir = VDPackage.Root + "/Runtime/Udon";
            var asmType = Type.GetType("UdonSharpEditor.UdonSharpAssemblyDefinition, UdonSharp.Editor");
            var progType = Type.GetType("UdonSharp.UdonSharpProgramAsset, UdonSharp.Editor");
            if (asmType == null || progType == null) return "UdonSharp not found";
            string asmPath = dir + "/OTTLabs.VertexDrive.Udon.asset";
            if (AssetDatabase.LoadAssetAtPath(asmPath, asmType) == null)
            {
                var a = ScriptableObject.CreateInstance(asmType);
                asmType.GetField("sourceAssembly").SetValue(a, AssetDatabase.LoadAssetAtPath<UnityEditorInternal.AssemblyDefinitionAsset>(dir + "/OTTLabs.VertexDrive.Udon.asmdef"));
                AssetDatabase.CreateAsset(a, asmPath);
                sb.AppendLine("created " + asmPath);
            }
            string progPath = dir + "/VertexDriveClock.asset";
            if (AssetDatabase.LoadAssetAtPath(progPath, progType) == null)
            {
                var p = ScriptableObject.CreateInstance(progType);
                progType.GetField("sourceCsScript").SetValue(p, AssetDatabase.LoadAssetAtPath<MonoScript>(dir + "/VertexDriveClock.cs"));
                AssetDatabase.CreateAsset(p, progPath);
                sb.AppendLine("created " + progPath);
            }
            AssetDatabase.SaveAssets();
            return sb.Length > 0 ? sb.ToString() : "U# assets already there";
        }

        /// <summary>A vehicle set with the classic kinds (created, or refilled in place).</summary>
        [McpTool("Creates (or refills in place) a vehicle set asset at path with the 22 classic bodies in 9 kinds.")]
        public static string CreateClassicSet(string path)
        {
            var set = AssetDatabase.LoadAssetAtPath<VertexDriveVehicleSet>(path);
            bool create = set == null;
            if (create) set = ScriptableObject.CreateInstance<VertexDriveVehicleSet>();
            VDClassic.Fill(set);
            if (create) { VDBuild.EnsureFolder(Path.GetDirectoryName(path)); AssetDatabase.CreateAsset(set, path); }
            EditorUtility.SetDirty(set);
            AssetDatabase.SaveAssets();
            return (create ? "created " : "refilled ") + path + ": " + set.kinds.Count + " kinds";
        }

        /// <summary>A new, empty network using a vehicle set, building into meshPath.</summary>
        [McpTool("Creates a traffic network asset using a vehicle set; meshPath is the mesh asset the build writes, rendererPath the scene object that draws it.")]
        public static string CreateNetwork(string path, string vehicleSetPath, string meshPath, string rendererPath)
        {
            var net = AssetDatabase.LoadAssetAtPath<VertexDriveNetwork>(path);
            bool create = net == null;
            if (create) net = ScriptableObject.CreateInstance<VertexDriveNetwork>();
            net.vehicles = Set(vehicleSetPath);
            net.build.meshPath = meshPath;
            net.build.rendererPath = rendererPath ?? "";
            if (net.build.materials == null || net.build.materials.Length == 0)
            {
                var body = AssetDatabase.LoadAssetAtPath<Material>(VDPackage.Root + "/Materials/Vertex Drive Body.mat");
                var glow = AssetDatabase.LoadAssetAtPath<Material>(VDPackage.Root + "/Materials/Vertex Drive Glow.mat");
                if (body != null && glow != null) net.build.materials = new[] { body, glow };
            }
            if (create) { VDBuild.EnsureFolder(Path.GetDirectoryName(path)); AssetDatabase.CreateAsset(net, path); }
            EditorUtility.SetDirty(net);
            AssetDatabase.SaveAssets();
            return (create ? "created " : "updated ") + path;
        }

        /// <summary>Sets a network's output: mesh asset, mesh name, renderer scene path, JSON export path (null = unchanged).</summary>
        [McpTool("Sets a network's build output: mesh asset path, mesh name, renderer scene path, JSON export path (null keeps a value).")]
        public static string SetOutput(string networkPath, string meshPath, string meshName, string rendererPath, string exportJsonPath)
        {
            var net = Net(networkPath);
            Undo.RecordObject(net, "Output");
            if (meshPath != null) net.build.meshPath = meshPath;
            if (meshName != null) net.build.meshName = meshName;
            if (rendererPath != null) net.build.rendererPath = rendererPath;
            if (exportJsonPath != null) net.build.exportJsonPath = exportJsonPath;
            EditorUtility.SetDirty(net);
            AssetDatabase.SaveAssets();
            return string.Format("{0}: mesh {1} ({2}), renderer {3}, export {4}", net.name, net.build.meshPath, net.build.meshName, net.build.rendererPath, net.build.exportJsonPath);
        }

        [McpTool("Opens the planner on a network: tab 0 Lanes / 1 Cars / 2 Signals / 3 Vehicles / 4 Build, laneName to select ('' none), preview time, cars 0 none / 1 selected / 2 all, colour 0 type / 1 speed / 2 altitude / 3 signals, frame the selection in the Scene view.")]
        public static string OpenPlanner(string networkPath, int tab, string laneName, float time, int cars, int colour, bool frame) =>
            VertexDrivePlanner.Configure(networkPath, tab, laneName, time, cars, colour, frame);

        [McpTool("OpenPlanner plus drive: true freezes the rendered traffic at the preview time, so the preview boxes and the real cars line up.")]
        public static string OpenPlannerDriving(string networkPath, int tab, string laneName, float time, int cars, int colour, bool frame, bool drive) =>
            VertexDrivePlanner.Configure(networkPath, tab, laneName, time, cars, colour, frame, drive);

        /// <summary>World position "x,y,z" (and fade) of car `index` of the first lane named laneName at traffic time t - where
        /// the vertex shader draws it (VDMotion, in the renderer's space).</summary>
        [McpTool("Where the shader draws car index of the first lane named laneName at traffic time t: 'x,y,z,fade,fx,fz' in world space.")]
        public static string CarPosition(string networkPath, string laneName, int index, float t)
        {
            var net = Net(networkPath);
            var lane = net.lanes.Find(l => l.name == laneName);
            if (lane == null || index < 0 || index >= lane.cars.Count) return "no such car";
            var fr = VDMotion.CarFrame(lane, lane.cars[index], net.vehicles, t);
            var p = VDSceneTool.LaneMatrix(net).MultiplyPoint3x4(fr.p);
            return string.Format(CI, "{0:F2},{1:F2},{2:F2},{3:F2},{4:F3},{5:F3}", p.x, p.y, p.z, fr.fade, fr.f.x, fr.f.z);
        }

        /// <summary>Adds a line lane from (x0, y0, z0) to (x1, y1, z1) driving at speed m/s, populated with the default mix.</summary>
        [McpTool("Adds a line lane from (x0,y0,z0) to (x1,y1,z1) at speed m/s, populated with the default kind mix.")]
        public static string AddLine(string networkPath, string name, float x0, float y0, float z0, float x1, float y1, float z1, float speed)
        {
            var net = Net(networkPath);
            Undo.RecordObject(net, "Add line");
            var l = net.AddLane(VDLaneType.Line, name);
            l.Start = new Vector3(x0, y0, z0);
            l.End = new Vector3(x1, y1, z1);
            l.Weave = 0.4f;
            l.speed = l.baseSpeed = speed;
            l.fleet.mix = VDClassic.DefaultMix(VDLaneType.Line);
            if (net.vehicles != null) l.fleet.mix.RemoveAll(m => m.kind >= net.vehicles.kinds.Count);
            l.fleet.seed = l.id;
            string pop = net.vehicles != null ? VDFleets.Populate(net, l) : "no vehicle set";
            EditorUtility.SetDirty(net);
            AssetDatabase.SaveAssets();
            return pop;
        }

        /// <summary>Adds a lane of a type (0 line, 1 loop, 2 street, 3 hover, 4 dock, 5 rail) with the planner's defaults: a =
        /// start / centre / bay, b = end / far end. A rail gets its points from AddRail. Returns the lane's name and cars.</summary>
        [McpTool("Adds a lane with the planner's defaults, populated: type 0 line / 1 loop / 2 street / 3 hover / 4 dock / 5 rail (give a rail its points with AddRail); a = start, centre or bay; b = end or far end.")]
        public static string AddLane(string networkPath, int type, string name, float ax, float ay, float az, float bx, float by, float bz)
        {
            var net = Net(networkPath);
            Undo.RecordObject(net, "Add lane");
            var l = VDFleets.CreateLane(net, (VDLaneType)Mathf.Clamp(type, 0, 5), new Vector3(ax, ay, az), new Vector3(bx, by, bz), name);
            EditorUtility.SetDirty(net);
            AssetDatabase.SaveAssets();
            return l.name + ": " + l.type + ", " + l.cars.Count + " cars";
        }

        static VDLane Lane(VertexDriveNetwork net, string name)
        {
            var l = net.lanes.Find(x => x.name == name);
            if (l == null) throw new ArgumentException("no lane named " + name);
            return l;
        }

        /// <summary>Adds (or replaces) a rail lane: points = x, y, z per control point; radii = one corner radius per point
        /// (null or 0 = cornerRadius); trains ride it at speed m/s; fade in / out metres at the ends of an open rail.</summary>
        [McpTool("Adds or replaces a rail lane: points x,y,z per control point, radii per point (null: cornerRadius), closed circuit or open, speed m/s, fade in / out metres at an open rail's ends, stop ramp s, swing 0..1, wheelbase m.")]
        public static string AddRail(string networkPath, string name, float[] points, float[] radii, float cornerRadius, bool closed, float speed,
                                     float fadeIn, float fadeOut, float stopRamp, float swing, float wheelbase)
        {
            var net = Net(networkPath);
            if (points == null || points.Length < 6) return "a rail needs at least two points (x, y, z each)";
            Undo.RecordObject(net, "Add rail");
            var l = net.lanes.Find(x => x.name == name && x.type == VDLaneType.Rail) ?? net.AddLane(VDLaneType.Rail, name);
            l.points.Clear(); l.radii.Clear();
            for (int i = 0; i + 2 < points.Length; i += 3) l.points.Add(new Vector3(points[i], points[i + 1], points[i + 2]));
            if (radii != null) l.radii.AddRange(radii);
            l.cornerRadius = cornerRadius;
            l.closed = closed;
            l.speed = l.baseSpeed = Mathf.Max(speed, 0.1f);
            l.b = new Vector4(Mathf.Max(fadeIn, 0f), Mathf.Max(fadeOut, 0f), Mathf.Max(stopRamp, 0.5f), Mathf.Max(swing, 0f));
            if (wheelbase > 0f) l.wheelbase = wheelbase;
            EditorUtility.SetDirty(net);
            AssetDatabase.SaveAssets();
            var p = VDRail.Path(l);
            return string.Format(CI, "{0}: rail of {1} control points, {2:F1} m, {3} path points{4}", l.name, l.points.Count, p.length, p.pts.Length, p.warning.Length > 0 ? " - " + p.warning : "");
        }

        /// <summary>Sets a rail lane's stops: stops = x, y, z, dwell seconds per stop (the train's front stands where the path
        /// comes closest to the point); names optional.</summary>
        [McpTool("Sets a rail lane's stops: x,y,z,dwell seconds per stop (the train's front stands where the path comes closest), names optional; then fits the lap (hidden = seconds out of sight per lap on an open rail).")]
        public static string SetRailStops(string networkPath, string laneName, float[] stops, string[] names, float hidden)
        {
            var net = Net(networkPath);
            var l = Lane(net, laneName);
            Undo.RecordObject(net, "Rail stops");
            l.stops.Clear();
            if (stops != null)
                for (int i = 0; i + 3 < stops.Length; i += 4)
                    l.stops.Add(new VDRailStop { at = new Vector3(stops[i], stops[i + 1], stops[i + 2]), dwell = stops[i + 3], name = names != null && i / 4 < names.Length ? names[i / 4] : "" });
            string r = VDRail.FitLap(l, hidden);
            EditorUtility.SetDirty(net);
            AssetDatabase.SaveAssets();
            return r;
        }

        /// <summary>Puts trains on a rail lane: `trains` of `carriages` each, evenly over the lap, of the vehicle kind named
        /// kindName with forced body variants for the front, middle and rear carriage (-1 = from the seed); paint and glow
        /// as r, g, b (null = from the set's palettes).</summary>
        [McpTool("Puts trains on a rail lane: trains x carriages, pitch m between carriage middles, vehicle kind by name, body variants for front / middle / rear (-1 from the seed), paint and glow rgb (null: the set's palettes); fits the lap again.")]
        public static string PopulateRail(string networkPath, string laneName, int trains, int carriages, float pitch, string kindName,
                                          int headVariant, int midVariant, int tailVariant, float[] paint, float[] glow)
        {
            var net = Net(networkPath);
            var l = Lane(net, laneName);
            if (net.vehicles == null) return "no vehicle set";
            int kind = net.vehicles.kinds.FindIndex(k => k.name == kindName);
            if (kind < 0) return "no vehicle kind named " + kindName;
            Undo.RecordObject(net, "Populate rail");
            var f = l.fleet;
            f.trains = Mathf.Max(1, trains); f.carriages = Mathf.Max(1, carriages); f.pitch = Mathf.Max(1f, pitch);
            f.headVariant = headVariant; f.midVariant = midVariant; f.tailVariant = tailVariant;
            f.mix = new System.Collections.Generic.List<VDKindWeight> { new VDKindWeight(kind, 1f) };
            f.seed = l.id;
            l.cars.RemoveAll(c => !c.locked);
            string r = VDFleets.Populate(net, l);
            foreach (var c in l.cars)
            {
                if (paint != null && paint.Length >= 3) c.paint = new Color(paint[0], paint[1], paint[2], 1f);
                if (glow != null && glow.Length >= 3) c.glow = new Color(glow[0], glow[1], glow[2], 1f);
            }
            r += "; " + VDRail.FitLap(l);
            EditorUtility.SetDirty(net);
            AssetDatabase.SaveAssets();
            return r;
        }

        [McpTool("A rail lane's dense path as the shader walks it: 'n points, length' then x,y,z,metres per line, stops as 'stop metres delay'.")]
        public static string RailPath(string networkPath, string laneName) => VDRail.Dump(Lane(Net(networkPath), laneName));

        /// <summary>Removes every lane with this name.</summary>
        [McpTool("Removes every lane with this name.")]
        public static string RemoveLanes(string networkPath, string name)
        {
            var net = Net(networkPath);
            Undo.RecordObject(net, "Remove lanes");
            int n = net.lanes.RemoveAll(l => l.name == name);
            EditorUtility.SetDirty(net);
            AssetDatabase.SaveAssets();
            return "removed " + n;
        }

        [McpTool("Imports planner JSON (lanes, cars, signals) into the network; locked lanes keep their data.")]
        public static string ImportLanes(string networkPath, string jsonPath) { var r = VDJson.ImportLanes(Net(networkPath), jsonPath); AssetDatabase.SaveAssets(); return r; }
        [McpTool("Imports parking JSON (pads, parked cars, landings) into the network as hover and dock lanes; locked lanes keep their data.")]
        public static string ImportParking(string networkPath, string jsonPath) { var r = VDJson.ImportParking(Net(networkPath), jsonPath); AssetDatabase.SaveAssets(); return r; }
        [McpTool("Writes the network as planner JSON (lanes, cars, signals).")]
        public static string ExportJson(string networkPath, string jsonPath) => VDJson.Export(Net(networkPath), jsonPath);
        [McpTool("Builds the traffic mesh and its lane data texture, binds the materials and creates or updates the renderer; writes the export JSON when a path is set.")]
        public static string Build(string networkPath) => VDBuild.Build(Net(networkPath));
        [McpTool("Builds every body variant of the network's vehicle set in a grid at (x,y,z) with spacing; only = a kind name ('' all).")]
        public static string Showroom(string networkPath, float x, float y, float z, float spacing, string only) => VDBuild.Showroom(Net(networkPath), x, y, z, spacing, only);
        [McpTool("Removes the showroom renderer, its mesh and its material copies.")]
        public static string ShowroomClear(string networkPath) => VDBuild.ShowroomClear(Net(networkPath));
        [McpTool("Measures every kind's extent along the lane from its bodies and stores it in the vehicle set (the queue simulation uses it).")]
        public static string Extents(string vehicleSetPath) => VDBuild.Extents(Set(vehicleSetPath));
        [McpTool("Exports the vehicle set's bodies as JSON for Tools~/blender_vehicles_import.py.")]
        public static string ExportBodies(string vehicleSetPath, string jsonPath) => VDBuild.ExportBodies(Set(vehicleSetPath), jsonPath);
        [McpTool("Imports bodies pulled from Blender (Tools~/blender_vehicles_pull.py) as model assets in folder, replacing their variants' procedural bodies.")]
        public static string ImportPulledBodies(string vehicleSetPath, string jsonPath, string folder) => VDBuild.ImportPulledBodies(Set(vehicleSetPath), jsonPath, folder);

        [McpTool("Recomputes every lane's speed from its base speed and the network's speed rules (altitude, top of stack).")]
        public static string ApplySpeedRules(string networkPath)
        {
            var net = Net(networkPath);
            Undo.RecordObject(net, "Speed rules");
            var r = VDFleets.ApplySpeedRules(net);
            EditorUtility.SetDirty(net);
            AssetDatabase.SaveAssets();
            return r;
        }

        [McpTool("Finds the network's intersections (crossing lanes) and reports them with their approaches.")]
        public static string Detect(string networkPath) => VDSignals.Report(VDSignals.Detect(Net(networkPath)));

        [McpTool("Runs the signal simulation: car-following queues at every intersection; writes periodic stops into the cars.")]
        public static string Simulate(string networkPath)
        {
            var net = Net(networkPath);
            Undo.RecordObject(net, "Simulate signals");
            var r = VDSignals.Simulate(net);
            EditorUtility.SetDirty(net);
            AssetDatabase.SaveAssets();
            return r;
        }

        [McpTool("Replays the written stops like the shader and reports the smallest gap between cars at every intersection.")]
        public static string VerifyGaps(string networkPath) => VDSignals.VerifyGaps(Net(networkPath));

        /// <summary>Plans the approach of every dock lane whose name starts with namePrefix ('' = all docks).</summary>
        [McpTool("Plans the approach of every dock lane whose name starts with namePrefix ('' all docks): heading, climb, far end, visit times.")]
        public static string PlanDocks(string networkPath, string namePrefix)
        {
            var net = Net(networkPath);
            Undo.RecordObject(net, "Plan approaches");
            var docks = net.lanes.FindAll(l => l.enabled && l.type == VDLaneType.Dock && (string.IsNullOrEmpty(namePrefix) || l.name.StartsWith(namePrefix, StringComparison.Ordinal)));
            var r = VDDocks.PlanApproaches(net, docks);
            EditorUtility.SetDirty(net);
            AssetDatabase.SaveAssets();
            return r;
        }

        [McpTool("Writes the network's parked cars and landings as parking JSON.")]
        public static string ExportParking(string networkPath, string jsonPath) => VDJson.ExportParking(Net(networkPath), jsonPath);

        /// <summary>Moves the docks and parked cars whose name starts with namePrefix ('' = all) along their heading until
        /// their bodies clear the clearance obstacles (VDDocks.BackOffBays, up to maxShift metres).</summary>
        [McpTool("Moves docks and parked cars (name prefix, '' all) along their heading until their bodies clear the clearance obstacles, at most maxShift metres, then locks them.")]
        public static string BackOffBays(string networkPath, string namePrefix, float maxShift)
        {
            var net = Net(networkPath);
            Undo.RecordObject(net, "Back off bays");
            var lanes = net.lanes.FindAll(l => l.enabled && (string.IsNullOrEmpty(namePrefix) || l.name.StartsWith(namePrefix, StringComparison.Ordinal)));
            var r = VDDocks.BackOffBays(net, lanes, maxShift);
            EditorUtility.SetDirty(net);
            AssetDatabase.SaveAssets();
            return r;
        }

        /// <summary>Locks (or unlocks) every lane whose name starts with namePrefix: locked lanes survive re-imports.</summary>
        [McpTool("Locks or unlocks every lane whose name starts with namePrefix ('' all); locked lanes survive ImportLanes and ImportParking.")]
        public static string LockLanes(string networkPath, string namePrefix, bool locked)
        {
            var net = Net(networkPath);
            Undo.RecordObject(net, "Lock lanes");
            int n = 0;
            foreach (var l in net.lanes) if (string.IsNullOrEmpty(namePrefix) || l.name.StartsWith(namePrefix, StringComparison.Ordinal)) { l.locked = locked; n++; }
            EditorUtility.SetDirty(net);
            AssetDatabase.SaveAssets();
            return (locked ? "locked " : "unlocked ") + n;
        }
        [McpTool("Checks lanes, speeds, dock timings, cars, lap periods against the clock period, the crossing rule and unsignalled intersections; '0 errors, 0 warnings' means buildable.")]
        public static string Validate(string networkPath) => VDValidation.Report(VDValidation.Run(Net(networkPath)));
        [McpTool("Sweeps every lane's car envelope against the network's clearance obstacles in a preview scene; each hit names the phase, the meshes and where in the box the geometry is.")]
        public static string Clearance(string networkPath) { var n = Net(networkPath); return VDValidation.Report(VDValidation.Clearance(n, n.clearance)); }

        /// <summary>Compares two meshes channel by channel (vertex count, every attribute, both index buffers) and reports the
        /// first differences - the check that a refactor rebuilt a traffic mesh bit for bit.</summary>
        [McpTool("Compares two mesh assets channel by channel and reports the first differences (IDENTICAL when a rebuild matched bit for bit).")]
        public static string CompareMeshes(string pathA, string pathB)
        {
            var a = AssetDatabase.LoadAssetAtPath<Mesh>(pathA);
            var b = AssetDatabase.LoadAssetAtPath<Mesh>(pathB);
            if (a == null || b == null) return "missing mesh: " + (a == null ? pathA : pathB);
            var sb = new StringBuilder();
            sb.AppendFormat(CI, "A {0} verts, B {1} verts; submeshes {2} / {3}\n", a.vertexCount, b.vertexCount, a.subMeshCount, b.subMeshCount);
            if (a.vertexCount != b.vertexCount) return sb.ToString() + "DIFFERENT vertex counts";
            int diffs = 0;
            void Check<T>(string name, System.Collections.Generic.List<T> x, System.Collections.Generic.List<T> y)
            {
                if (x.Count != y.Count) { sb.AppendFormat("{0}: count {1} vs {2}\n", name, x.Count, y.Count); diffs++; return; }
                int n = 0, first = -1;
                for (int i = 0; i < x.Count; i++) if (!x[i].Equals(y[i])) { n++; if (first < 0) first = i; }
                if (n > 0) { sb.AppendFormat("{0}: {1} differ (first at {2}: {3} vs {4})\n", name, n, first, x[first], y[first]); diffs++; }
            }
            var va = new System.Collections.Generic.List<Vector3>(); var vb = new System.Collections.Generic.List<Vector3>();
            a.GetVertices(va); b.GetVertices(vb); Check("position", va, vb);
            a.GetNormals(va); b.GetNormals(vb); Check("normal", va, vb);
            var ca = new System.Collections.Generic.List<Color>(); var cb = new System.Collections.Generic.List<Color>();
            a.GetColors(ca); b.GetColors(cb); Check("colour", ca, cb);
            for (int ch = 0; ch < 6; ch++)
            {
                var ua = new System.Collections.Generic.List<Vector4>(); var ub = new System.Collections.Generic.List<Vector4>();
                a.GetUVs(ch, ua); b.GetUVs(ch, ub); Check("uv" + ch, ua, ub);
            }
            for (int sm = 0; sm < Mathf.Min(a.subMeshCount, b.subMeshCount); sm++)
            {
                var ta = new System.Collections.Generic.List<int>(a.GetTriangles(sm)); var tb = new System.Collections.Generic.List<int>(b.GetTriangles(sm));
                Check("indices " + sm, ta, tb);
            }
            if (a.bounds != b.bounds) { sb.AppendFormat("bounds {0} vs {1}\n", a.bounds, b.bounds); diffs++; }
            sb.Append(diffs == 0 ? "IDENTICAL" : diffs + " channels differ");
            return sb.ToString();
        }
    }
}
