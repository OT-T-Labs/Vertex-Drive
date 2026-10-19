// MIT License - Copyright (c) 2026 OT&T Labs - see LICENSE.md
//
// Headless entry points (scripts, CI, the OTT Labs MCP's editor/invoke_static): every method takes asset paths and
// returns a report string. Type: OTTLabs.VertexDrive.VertexDriveAPI.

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

        public static string OpenPlanner(string networkPath, int tab, string laneName, float time, int cars, int colour, bool frame) =>
            VertexDrivePlanner.Configure(networkPath, tab, laneName, time, cars, colour, frame);

        public static string OpenPlannerDriving(string networkPath, int tab, string laneName, float time, int cars, int colour, bool frame, bool drive) =>
            VertexDrivePlanner.Configure(networkPath, tab, laneName, time, cars, colour, frame, drive);

        /// <summary>World position "x,y,z" (and fade) of car `index` of the first lane named laneName at traffic time t - where
        /// the vertex shader draws it (VDMotion, in the renderer's space).</summary>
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

        /// <summary>Adds a lane of a type (0 line, 1 loop, 2 street, 3 hover, 4 dock) with the planner's defaults: a = start /
        /// centre / bay, b = end / far end. Returns the lane's name and cars.</summary>
        public static string AddLane(string networkPath, int type, string name, float ax, float ay, float az, float bx, float by, float bz)
        {
            var net = Net(networkPath);
            Undo.RecordObject(net, "Add lane");
            var l = VDFleets.CreateLane(net, (VDLaneType)Mathf.Clamp(type, 0, 4), new Vector3(ax, ay, az), new Vector3(bx, by, bz), name);
            EditorUtility.SetDirty(net);
            AssetDatabase.SaveAssets();
            return l.name + ": " + l.type + ", " + l.cars.Count + " cars";
        }

        /// <summary>Removes every lane with this name.</summary>
        public static string RemoveLanes(string networkPath, string name)
        {
            var net = Net(networkPath);
            Undo.RecordObject(net, "Remove lanes");
            int n = net.lanes.RemoveAll(l => l.name == name);
            EditorUtility.SetDirty(net);
            AssetDatabase.SaveAssets();
            return "removed " + n;
        }

        public static string ImportLanes(string networkPath, string jsonPath) { var r = VDJson.ImportLanes(Net(networkPath), jsonPath); AssetDatabase.SaveAssets(); return r; }
        public static string ImportParking(string networkPath, string jsonPath) { var r = VDJson.ImportParking(Net(networkPath), jsonPath); AssetDatabase.SaveAssets(); return r; }
        public static string ExportJson(string networkPath, string jsonPath) => VDJson.Export(Net(networkPath), jsonPath);
        public static string Build(string networkPath) => VDBuild.Build(Net(networkPath));
        public static string Showroom(string networkPath, float x, float y, float z, float spacing, string only) => VDBuild.Showroom(Net(networkPath), x, y, z, spacing, only);
        public static string ShowroomClear(string networkPath) => VDBuild.ShowroomClear(Net(networkPath));
        public static string Extents(string vehicleSetPath) => VDBuild.Extents(Set(vehicleSetPath));
        public static string ExportBodies(string vehicleSetPath, string jsonPath) => VDBuild.ExportBodies(Set(vehicleSetPath), jsonPath);
        public static string ImportPulledBodies(string vehicleSetPath, string jsonPath, string folder) => VDBuild.ImportPulledBodies(Set(vehicleSetPath), jsonPath, folder);

        public static string ApplySpeedRules(string networkPath)
        {
            var net = Net(networkPath);
            Undo.RecordObject(net, "Speed rules");
            var r = VDFleets.ApplySpeedRules(net);
            EditorUtility.SetDirty(net);
            AssetDatabase.SaveAssets();
            return r;
        }

        public static string Detect(string networkPath) => VDSignals.Report(VDSignals.Detect(Net(networkPath)));

        public static string Simulate(string networkPath)
        {
            var net = Net(networkPath);
            Undo.RecordObject(net, "Simulate signals");
            var r = VDSignals.Simulate(net);
            EditorUtility.SetDirty(net);
            AssetDatabase.SaveAssets();
            return r;
        }

        public static string VerifyGaps(string networkPath) => VDSignals.VerifyGaps(Net(networkPath));

        /// <summary>Plans the approach of every dock lane whose name starts with namePrefix ('' = all docks).</summary>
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

        public static string ExportParking(string networkPath, string jsonPath) => VDJson.ExportParking(Net(networkPath), jsonPath);

        /// <summary>Moves the docks and parked cars whose name starts with namePrefix ('' = all) along their heading until
        /// their bodies clear the clearance obstacles (VDDocks.BackOffBays, up to maxShift metres).</summary>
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
        public static string Validate(string networkPath) => VDValidation.Report(VDValidation.Run(Net(networkPath)));
        public static string Clearance(string networkPath) { var n = Net(networkPath); return VDValidation.Report(VDValidation.Clearance(n, n.clearance)); }

        /// <summary>Compares two meshes channel by channel (vertex count, every attribute, both index buffers) and reports the
        /// first differences - the check that a refactor rebuilt a traffic mesh bit for bit.</summary>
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
