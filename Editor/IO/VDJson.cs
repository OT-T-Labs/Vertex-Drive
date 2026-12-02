// MIT License - Copyright (c) 2026 OT&T Labs - see LICENSE.md
//
// The planner JSON (the Cyrus Apartment's traffic_lanes.json format) in and out of a network:
//   lanes  [{t, a[4], b[4], speed, speed0, name, P, sig[]}]       t = path type, P = lap period (0 = free), sig = approaches
//   cars   [{lane, kind, phase, seed, paint[3], glow[3], flags, st[4]}]   st = stops (q1, d1, q2, d2)
//   rail lanes (t 5) add pts[3 n] (control points), radius, radii[n], closed (0 / 1), wheelbase, stops[4 k] (x, y, z,
//   dwell) and stopNames[k]; their cars add off (metres behind the train's front) and variant
//   signals {T, amber, allred, ramp, react, intersections [{id, c[3], offset, phases, approaches [{lane, phase, s, p[3],
//            d[2], w, queue, conflict[2]}]}]}
// and the parking format (pads: {cars [{x, y, z, yaw, kind, seed, paint, glow, flags}], landing [{bay, yaw, far, hover,
// P, Tp, Ta, Td, Tl, To, phase, kind, seed, paint, glow, flags}]}): parked cars become motionless hover lanes with parked
// lights, landing cars dock lanes. Exported lane indices are the build's lane order (enabled lanes only).

using System;
using System.Collections.Generic;
using System.Globalization;
using System.IO;
using System.Text;
using UnityEditor;
using UnityEngine;

namespace OTTLabs.VertexDrive
{
    public static class VDJson
    {
        static readonly CultureInfo CI = CultureInfo.InvariantCulture;

        [Serializable] class LaneJ
        {
            public int t; public float[] a; public float[] b; public float speed; public float speed0; public string name; public float P; public float[] sig; public string corridor; public float rank;
            public float[] pts; public float radius; public float[] radii; public int closed; public float wheelbase; public float[] stops; public string[] stopNames;
        }
        [Serializable] class CarJ { public int lane; public int kind; public float phase; public float seed; public float[] paint; public float[] glow; public int flags; public float[] st; public float off; public int variant = -1; }
        [Serializable] class ApproachJ { public int lane; public int phase; public float s; public float[] p; public float[] d; public float w; public float queue; public float[] conflict; }
        [Serializable] class InterJ { public int id; public float[] c; public float offset; public int phases; public ApproachJ[] approaches; }
        [Serializable] class SignalsJ { public float T; public float amber; public float allred; public float ramp; public float react; public InterJ[] intersections; }
        [Serializable] class RootJ { public LaneJ[] lanes; public CarJ[] cars; public SignalsJ signals; }
        [Serializable] class ParkJ { public float x, y, z, yaw, seed; public int kind, flags; public float[] paint, glow; }
        [Serializable] class LandJ { public float[] bay, far, paint, glow; public float yaw, hover, P, Tp, Ta, Td, Tl, To, phase, seed; public int kind, flags; }
        [Serializable] class ParkRootJ { public ParkJ[] cars; public LandJ[] landing; }

        public static string FullPath(string path) =>
            Path.IsPathRooted(path) ? path : Path.Combine(Directory.GetParent(Application.dataPath).FullName, path);

        static Vector4 V4(float[] f) => f != null && f.Length >= 4 ? new Vector4(f[0], f[1], f[2], f[3]) : Vector4.zero;
        static Color Rgb(float[] f) => f != null && f.Length >= 3 ? new Color(f[0], f[1], f[2], 1f) : Color.gray;

        /// <summary>Replaces the network's lanes, cars and intersections with the planner JSON (fleets are derived from the
        /// cars each lane got, so populating again gives a similar mix and density).</summary>
        public static string ImportLanes(VertexDriveNetwork net, string jsonPath)
        {
            string full = FullPath(jsonPath);
            if (!File.Exists(full)) return "no file " + jsonPath;
            var root = JsonUtility.FromJson<RootJ>(File.ReadAllText(full));
            if (root == null || root.lanes == null) return "no lanes in " + jsonPath;
            Undo.RecordObject(net, "Import lanes");
            var merge = BeginMerge(net);
            var byJson = new VDLane[root.lanes.Length];
            var imported = new bool[root.lanes.Length];
            for (int i = 0; i < root.lanes.Length; i++)
            {
                var lj = root.lanes[i];
                string name = string.IsNullOrEmpty(lj.name) ? "lane " + i : lj.name;
                if (merge.Take(name, out var keep)) { net.lanes.Add(keep); byJson[i] = keep; continue; }
                var l = net.AddLane((VDLaneType)Mathf.Clamp(lj.t, 0, 5), name);
                l.corridor = lj.corridor ?? "";
                if (l.type == VDLaneType.Rail)
                {
                    if (lj.pts != null) for (int q = 0; q + 2 < lj.pts.Length; q += 3) l.points.Add(new Vector3(lj.pts[q], lj.pts[q + 1], lj.pts[q + 2]));
                    if (lj.radii != null) l.radii.AddRange(lj.radii);
                    if (lj.radius > 0f) l.cornerRadius = lj.radius;
                    l.closed = lj.closed != 0;
                    if (lj.wheelbase > 0f) l.wheelbase = lj.wheelbase;
                    if (lj.stops != null)
                        for (int q = 0; q + 3 < lj.stops.Length; q += 4)
                            l.stops.Add(new VDRailStop { at = new Vector3(lj.stops[q], lj.stops[q + 1], lj.stops[q + 2]), dwell = lj.stops[q + 3],
                                                         name = lj.stopNames != null && q / 4 < lj.stopNames.Length ? lj.stopNames[q / 4] : "" });
                }
                l.a = V4(lj.a);
                l.b = V4(lj.b);
                l.speed = lj.speed;
                l.baseSpeed = lj.speed0 != 0f ? lj.speed0 : lj.speed;
                l.lapPeriod = lj.P;
                l.sig = lj.sig ?? new float[0];
                l.rankScale = lj.rank > 0f ? lj.rank : 1f;
                byJson[i] = l; imported[i] = true;
            }
            int cars = 0;
            if (root.cars != null)
                foreach (var cj in root.cars)
                {
                    if (cj.lane < 0 || cj.lane >= byJson.Length || !imported[cj.lane]) continue;
                    byJson[cj.lane].cars.Add(new VDCar
                    {
                        kind = cj.kind, phase = cj.phase, seed = cj.seed, paint = Rgb(cj.paint), glow = Rgb(cj.glow),
                        flags = (VDCarFlags)cj.flags, stops = V4(cj.st), offset = cj.off,
                        variant = byJson[cj.lane].type == VDLaneType.Rail ? cj.variant : -1,
                    });
                    cars++;
                }
            if (root.signals != null)
            {
                if (root.signals.T > 0f) net.signals.cycle = root.signals.T;
                if (root.signals.amber > 0f) net.signals.amber = root.signals.amber;
                if (root.signals.allred > 0f) net.signals.allRed = root.signals.allred;
                if (root.signals.react > 0f) net.signals.react = root.signals.react;
                if (root.signals.intersections != null)
                    foreach (var ij in root.signals.intersections)
                    {
                        var it = new VDIntersection { id = ij.id, centre = ij.c != null && ij.c.Length >= 3 ? new Vector3(ij.c[0], ij.c[1], ij.c[2]) : Vector3.zero, offset = ij.offset, phases = ij.phases };
                        if (ij.approaches != null)
                            foreach (var aj in ij.approaches)
                                it.approaches.Add(new VDApproach
                                {
                                    lane = aj.lane >= 0 && aj.lane < byJson.Length ? byJson[aj.lane].id : -1, phase = aj.phase, s = aj.s,
                                    p = aj.p != null && aj.p.Length >= 3 ? new Vector3(aj.p[0], aj.p[1], aj.p[2]) : Vector3.zero,
                                    d = aj.d != null && aj.d.Length >= 2 ? new Vector2(aj.d[0], aj.d[1]) : Vector2.zero,
                                    w = aj.w, queue = aj.queue,
                                    conflict = aj.conflict != null && aj.conflict.Length >= 2 ? new Vector2(aj.conflict[0], aj.conflict[1]) : Vector2.zero,
                                });
                        net.intersections.Add(it);
                    }
            }
            for (int i = 0; i < byJson.Length; i++) if (imported[i]) VDFleets.DeriveFleet(byJson[i], net.lanes.IndexOf(byJson[i]));
            string kept = merge.Finish();
            EditorUtility.SetDirty(net);
            return string.Format(CI, "{0}: {1} lanes, {2} cars, {3} intersections from {4}{5}", net.name, net.lanes.Count, cars, net.intersections.Count, jsonPath, kept);
        }

        /// <summary>Replaces the network's lanes with the parking JSON: every parked car a motionless hover lane (parked
        /// lights, facing its yaw), every landing car a dock lane.</summary>
        public static string ImportParking(VertexDriveNetwork net, string jsonPath)
        {
            string full = FullPath(jsonPath);
            if (!File.Exists(full)) return "no file " + jsonPath;
            var root = JsonUtility.FromJson<ParkRootJ>(File.ReadAllText(full));
            if (root == null || root.cars == null) return "no parked cars in " + jsonPath;
            Undo.RecordObject(net, "Import parking");
            net.build.densityRanks = false;                  // parked and landing cars show at every traffic density
            var merge = BeginMerge(net);
            int n = 0;
            foreach (var pj in root.cars)
            {
                string pname = "parked " + n++;
                if (merge.Take(pname, out var keepP)) { net.lanes.Add(keepP); continue; }
                var l = net.AddLane(VDLaneType.Hover, pname);
                l.a = new Vector4(pj.x, pj.y, pj.z, 0.05f);
                l.b = new Vector4(0f, 0f, 0f, pj.yaw);
                l.speed = 0f;
                l.parkedLights = true;
                l.cars.Add(new VDCar { kind = pj.kind, phase = 0f, seed = pj.seed, paint = Rgb(pj.paint), glow = Rgb(pj.glow), flags = (VDCarFlags)pj.flags });
                VDFleets.DeriveFleet(l, net.lanes.Count - 1);
            }
            int m = 0;
            if (root.landing != null)
                foreach (var lj in root.landing)
                {
                    string lname = "landing " + m++;
                    if (merge.Take(lname, out var keepL)) { net.lanes.Add(keepL); continue; }
                    var l = net.AddLane(VDLaneType.Dock, lname);
                    l.a = new Vector4(lj.bay[0], lj.bay[1], lj.bay[2], lj.yaw);
                    l.b = new Vector4(lj.far[0], lj.far[1], lj.far[2], lj.hover);
                    l.lapPeriod = Mathf.Round(lj.P);
                    l.speed = lj.Tp;
                    l.dockTimes = new Vector4(lj.Ta, lj.Td, lj.Tl, lj.To);
                    l.cars.Add(new VDCar { kind = lj.kind, phase = lj.phase, seed = lj.seed, paint = Rgb(lj.paint), glow = Rgb(lj.glow), flags = (VDCarFlags)lj.flags });
                    VDFleets.DeriveFleet(l, net.lanes.Count - 1);
                }
            string keptP = merge.Finish();
            EditorUtility.SetDirty(net);
            return string.Format(CI, "{0}: {1} parked + {2} landing cars from {3}{4}", net.name, n, m, jsonPath, keptP);
        }

        // Locked lanes survive an import: an imported lane with a locked lane's name is replaced by the locked one (same
        // place in the order), locked lanes the file does not name stay at the end.
        sealed class Merge
        {
            public VertexDriveNetwork net;
            public readonly List<VDLane> kept = new List<VDLane>();
            readonly HashSet<VDLane> used = new HashSet<VDLane>();

            public bool Take(string name, out VDLane lane)
            {
                lane = kept.Find(l => l.name == name && !used.Contains(l));
                if (lane == null) return false;
                used.Add(lane);
                return true;
            }

            public string Finish()
            {
                foreach (var l in kept) if (!used.Contains(l)) net.lanes.Add(l);
                net.EnsureIds();
                return kept.Count > 0 ? string.Format(CI, "; {0} locked lanes kept", kept.Count) : "";
            }
        }

        static Merge BeginMerge(VertexDriveNetwork net)
        {
            var m = new Merge { net = net };
            m.kept.AddRange(net.lanes.FindAll(l => l.locked));
            net.lanes.Clear();
            net.intersections.Clear();
            net.nextLaneId = 1;
            foreach (var l in m.kept) net.nextLaneId = Mathf.Max(net.nextLaneId, l.id + 1);
            return m;
        }

        /// <summary>The value of a top-level key of a JSON text, verbatim ("" when missing): used to keep blocks the planner
        /// does not own (the pad layout of a parking file).</summary>
        static string RawValue(string json, string key)
        {
            int i = json.IndexOf("\"" + key + "\"", StringComparison.Ordinal);
            if (i < 0) return "";
            i = json.IndexOf(':', i);
            if (i < 0) return "";
            i++;
            while (i < json.Length && char.IsWhiteSpace(json[i])) i++;
            int depth = 0, start = i;
            bool str = false;
            for (; i < json.Length; i++)
            {
                char c = json[i];
                if (str) { if (c == '\\') i++; else if (c == '"') str = false; continue; }
                if (c == '"') str = true;
                else if (c == '[' || c == '{') depth++;
                else if (c == ']' || c == '}') { depth--; if (depth == 0) return json.Substring(start, i - start + 1); if (depth < 0) break; }
                else if (c == ',' && depth == 0) return json.Substring(start, i - start).Trim();
            }
            return "";
        }

        /// <summary>Writes the network as a parking file: motionless hover lanes (their first car) as parked cars, dock lanes
        /// as landing cars; the target file's "pads" block (the pad layout written by the city generator) is kept.</summary>
        public static string ExportParking(VertexDriveNetwork net, string jsonPath)
        {
            string full = FullPath(jsonPath);
            string pads = File.Exists(full) ? RawValue(File.ReadAllText(full), "pads") : "";
            if (string.IsNullOrEmpty(pads)) pads = "[]";
            var sb = new StringBuilder(1 << 16);
            sb.Append("{\"pads\":").Append(pads).Append(",\"cars\":[");
            int parked = 0, landing = 0;
            foreach (var l in VDBuild.BuiltLanes(net))
            {
                if (l.type != VDLaneType.Hover || l.Amplitude.sqrMagnitude > 1e-6f || l.cars.Count == 0) continue;
                var c = l.cars[0];
                if (parked++ > 0) sb.Append(',');
                sb.Append("{\"x\":").Append(F(l.a.x)).Append(",\"y\":").Append(F(l.a.y)).Append(",\"z\":").Append(F(l.a.z))
                  .Append(",\"yaw\":").Append(F(l.b.w)).Append(",\"kind\":").Append(c.kind).Append(",\"seed\":").Append(F(c.seed))
                  .Append(",\"paint\":"); Arr(sb, c.paint.r, c.paint.g, c.paint.b);
                sb.Append(",\"glow\":"); Arr(sb, c.glow.r, c.glow.g, c.glow.b);
                sb.Append(",\"flags\":").Append((int)c.flags).Append('}');
            }
            sb.Append("],\"landing\":[");
            foreach (var l in VDBuild.BuiltLanes(net))
            {
                if (l.type != VDLaneType.Dock || l.cars.Count == 0) continue;
                var c = l.cars[0];
                if (landing++ > 0) sb.Append(',');
                sb.Append("{\"bay\":"); Arr(sb, l.a.x, l.a.y, l.a.z);
                sb.Append(",\"yaw\":").Append(F(l.a.w)).Append(",\"far\":"); Arr(sb, l.b.x, l.b.y, l.b.z);
                sb.Append(",\"hover\":").Append(F(l.b.w)).Append(",\"P\":").Append(F(l.lapPeriod)).Append(",\"Tp\":").Append(F(l.speed))
                  .Append(",\"Ta\":").Append(F(l.dockTimes.x)).Append(",\"Td\":").Append(F(l.dockTimes.y)).Append(",\"Tl\":").Append(F(l.dockTimes.z))
                  .Append(",\"To\":").Append(F(l.dockTimes.w)).Append(",\"phase\":").Append(F(c.phase)).Append(",\"kind\":").Append(c.kind)
                  .Append(",\"seed\":").Append(F(c.seed)).Append(",\"paint\":"); Arr(sb, c.paint.r, c.paint.g, c.paint.b);
                sb.Append(",\"glow\":"); Arr(sb, c.glow.r, c.glow.g, c.glow.b);
                sb.Append(",\"flags\":").Append((int)c.flags).Append('}');
            }
            sb.Append("]}");
            Directory.CreateDirectory(Path.GetDirectoryName(full));
            File.WriteAllText(full, sb.ToString());
            return string.Format(CI, "exported {0} ({1} parked, {2} landing cars, pads kept)", jsonPath, parked, landing);
        }

        /// <summary>The build's export in the network's export format.</summary>
        public static string ExportBuild(VertexDriveNetwork net)
        {
            string p = net.build.exportJsonPath;
            if (string.IsNullOrEmpty(p)) return "";
            return net.build.exportFormat == VDExportFormat.Parking ? ExportParking(net, p) : Export(net, p);
        }

        // ------------------------------------------------------------------ export

        static string F(float v) => float.IsNaN(v) || float.IsInfinity(v) ? "0" : v.ToString("R", CI);
        static void Arr(StringBuilder sb, params float[] v)
        {
            sb.Append('[');
            for (int i = 0; i < v.Length; i++) { if (i > 0) sb.Append(','); sb.Append(F(v[i])); }
            sb.Append(']');
        }
        static string Str(string s) => "\"" + (s ?? "").Replace("\\", "\\\\").Replace("\"", "\\\"") + "\"";

        /// <summary>Writes the network as planner JSON (enabled lanes, in order).</summary>
        public static string Export(VertexDriveNetwork net, string jsonPath)
        {
            var lanes = VDBuild.BuiltLanes(net);
            var index = new Dictionary<VDLane, int>();
            for (int i = 0; i < lanes.Count; i++) index[lanes[i]] = i;
            var sb = new StringBuilder(1 << 20);
            sb.Append("{\"lanes\":[");
            for (int i = 0; i < lanes.Count; i++)
            {
                var l = lanes[i];
                if (i > 0) sb.Append(',');
                sb.Append("{\"t\":").Append((int)l.type).Append(",\"a\":"); Arr(sb, l.a.x, l.a.y, l.a.z, l.a.w);
                sb.Append(",\"b\":"); Arr(sb, l.b.x, l.b.y, l.b.z, l.b.w);
                sb.Append(",\"speed\":").Append(F(l.speed));
                sb.Append(",\"speed0\":").Append(F(l.baseSpeed != 0f ? l.baseSpeed : l.speed));
                sb.Append(",\"name\":").Append(Str(l.name));
                if (!string.IsNullOrEmpty(l.corridor)) sb.Append(",\"corridor\":").Append(Str(l.corridor));
                if (l.lapPeriod > 0f) sb.Append(",\"P\":").Append(F(l.lapPeriod));
                if (l.RankScale < 1f) sb.Append(",\"rank\":").Append(F(l.RankScale));
                if (l.sig != null && l.sig.Length > 0) { sb.Append(",\"sig\":"); Arr(sb, l.sig); }
                if (l.type == VDLaneType.Rail)
                {
                    var pts = new float[l.points.Count * 3];
                    for (int q = 0; q < l.points.Count; q++) { pts[q * 3] = l.points[q].x; pts[q * 3 + 1] = l.points[q].y; pts[q * 3 + 2] = l.points[q].z; }
                    sb.Append(",\"pts\":"); Arr(sb, pts);
                    sb.Append(",\"radius\":").Append(F(l.cornerRadius));
                    if (l.radii.Count > 0) { sb.Append(",\"radii\":"); Arr(sb, l.radii.ToArray()); }
                    sb.Append(",\"closed\":").Append(l.closed ? 1 : 0).Append(",\"wheelbase\":").Append(F(l.wheelbase));
                    if (l.stops.Count > 0)
                    {
                        var st = new float[l.stops.Count * 4];
                        for (int q = 0; q < l.stops.Count; q++) { st[q * 4] = l.stops[q].at.x; st[q * 4 + 1] = l.stops[q].at.y; st[q * 4 + 2] = l.stops[q].at.z; st[q * 4 + 3] = l.stops[q].dwell; }
                        sb.Append(",\"stops\":"); Arr(sb, st);
                        sb.Append(",\"stopNames\":[");
                        for (int q = 0; q < l.stops.Count; q++) sb.Append(q > 0 ? "," : "").Append(Str(l.stops[q].name));
                        sb.Append(']');
                    }
                }
                sb.Append('}');
            }
            sb.Append("],\"cars\":[");
            bool first = true;
            for (int i = 0; i < lanes.Count; i++)
                foreach (var c in lanes[i].cars)
                {
                    if (!first) sb.Append(',');
                    first = false;
                    sb.Append("{\"lane\":").Append(i).Append(",\"kind\":").Append(c.kind).Append(",\"phase\":").Append(F(c.phase))
                      .Append(",\"seed\":").Append(F(c.seed)).Append(",\"paint\":"); Arr(sb, c.paint.r, c.paint.g, c.paint.b);
                    sb.Append(",\"glow\":"); Arr(sb, c.glow.r, c.glow.g, c.glow.b);
                    sb.Append(",\"flags\":").Append((int)c.flags);
                    if (lanes[i].lapPeriod > 0f || c.stops != Vector4.zero) { sb.Append(",\"st\":"); Arr(sb, c.stops.x, c.stops.y, c.stops.z, c.stops.w); }
                    if (c.variant >= 0 || lanes[i].type == VDLaneType.Rail) sb.Append(",\"variant\":").Append(c.variant);
                    if (lanes[i].type == VDLaneType.Rail) sb.Append(",\"off\":").Append(F(c.offset));
                    sb.Append('}');
                }
            var s = net.signals;
            sb.Append("],\"signals\":{\"T\":").Append(F(s.cycle)).Append(",\"amber\":").Append(F(s.amber)).Append(",\"allred\":").Append(F(s.allRed))
              .Append(",\"ramp\":").Append(F(VDMotion.StopRamp)).Append(",\"react\":").Append(F(s.react)).Append(",\"intersections\":[");
            for (int k = 0; k < net.intersections.Count; k++)
            {
                var it = net.intersections[k];
                if (k > 0) sb.Append(',');
                sb.Append("{\"id\":").Append(it.id).Append(",\"c\":"); Arr(sb, it.centre.x, it.centre.y, it.centre.z);
                sb.Append(",\"offset\":").Append(F(it.offset)).Append(",\"phases\":").Append(it.phases).Append(",\"approaches\":[");
                bool firstAp = true;
                for (int q = 0; q < it.approaches.Count; q++)
                {
                    var ap = it.approaches[q];
                    var al = net.LaneById(ap.lane);
                    if (al == null || !index.TryGetValue(al, out int apIndex)) continue;          // approach of a disabled / deleted lane
                    if (!firstAp) sb.Append(',');
                    firstAp = false;
                    sb.Append("{\"lane\":").Append(apIndex).Append(",\"phase\":").Append(ap.phase).Append(",\"s\":").Append(F(ap.s)).Append(",\"p\":");
                    Arr(sb, ap.p.x, ap.p.y, ap.p.z);
                    sb.Append(",\"d\":"); Arr(sb, ap.d.x, ap.d.y);
                    sb.Append(",\"w\":").Append(F(ap.w)).Append(",\"queue\":").Append(F(ap.queue)).Append(",\"conflict\":"); Arr(sb, ap.conflict.x, ap.conflict.y);
                    sb.Append('}');
                }
                sb.Append("]}");
            }
            sb.Append("]}}");
            string full = FullPath(jsonPath);
            Directory.CreateDirectory(Path.GetDirectoryName(full));
            File.WriteAllText(full, sb.ToString());
            return "exported " + jsonPath;
        }
    }
}
