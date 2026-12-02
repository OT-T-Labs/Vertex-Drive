// MIT License - Copyright (c) 2026 OT&T Labs - see LICENSE.md
//
// Checks a network before it is built: lane shapes and speeds, cars and their kinds, signal timing against the shared
// clock, the crossing rule, and (on request, slower) clearance - every lane's car envelope swept against the real
// triangles of chosen scene objects, in a preview scene of its own so nothing in the open scene is touched.

using System;
using System.Collections.Generic;
using System.Globalization;
using System.Text;
using UnityEditor;
using UnityEngine;

namespace OTTLabs.VertexDrive
{
    public enum VDSeverity { Info, Warning, Error }

    public class VDIssue
    {
        public VDSeverity severity;
        public VDLane lane;
        public string message;
        public Vector3 where;
        public bool hasWhere;
    }

    [Serializable]
    public class VDClearanceSettings
    {
        [Tooltip("Scene paths of the objects whose meshes are obstacles (their children included), e.g. 'City/City Towers'.")]
        public string[] obstacleRoots = new string[0];
        [Tooltip("Car envelope: half width (m), plus each lane's weave.")]
        public float halfWidth = 1.4f;
        [Tooltip("Car envelope below the lane height (m).")]
        public float below = 0.75f;
        [Tooltip("Car envelope above the lane height (m): the tallest body plus the hover bob.")]
        public float above = 3.45f;
        [Tooltip("Sample step along the lanes (m).")]
        public float step = 3f;
        [Tooltip("Half length of a car (m) where a lane has no vehicle set to measure the bodies from; also the stretch beyond the spot above a bay where the planner's approach cast starts.")]
        public float halfLength = 3.3f;
        [Tooltip("Parked cars and docks: their body boxes start this far above the ground they stand on (clear of the pad itself), m.")]
        public float padClearance = 0.6f;
        [Tooltip("Air kept around a car's body where it comes close to geometry: parked, the descent onto a bay, the turns above it (m).")]
        public float bodyMargin = 0.05f;
    }

    public static class VDValidation
    {
        static readonly CultureInfo CI = CultureInfo.InvariantCulture;

        static void Add(List<VDIssue> list, VDSeverity sev, VDLane lane, string msg) => list.Add(new VDIssue { severity = sev, lane = lane, message = msg });
        static void AddAt(List<VDIssue> list, VDSeverity sev, VDLane lane, string msg, Vector3 at) => list.Add(new VDIssue { severity = sev, lane = lane, message = msg, where = at, hasWhere = true });

        /// <summary>The fast checks (no scene geometry).</summary>
        public static List<VDIssue> Run(VertexDriveNetwork net)
        {
            var issues = new List<VDIssue>();
            var set = net.vehicles;
            if (set == null) { Add(issues, VDSeverity.Error, null, "no vehicle set"); return issues; }
            if (string.IsNullOrEmpty(net.build.meshPath)) Add(issues, VDSeverity.Error, null, "no mesh path");
            var s = net.signals;
            if (s.cycle <= 0f || Mathf.Abs(VDMotion.ClockPeriod / s.cycle - Mathf.Round(VDMotion.ClockPeriod / s.cycle)) > 1e-3f)
                Add(issues, VDSeverity.Warning, null, string.Format(CI, "signal cycle {0} s does not divide the clock period {1} s: signals jump when the clock wraps", s.cycle, VDMotion.ClockPeriod));
            // names: two lanes may share one when they are the two directions of a corridor (anti-parallel straight lanes at
            // one level, the planner's convention: the corridor defaults to the name); anything else is noted once
            var byName = new Dictionary<string, List<VDLane>>();
            foreach (var l in net.lanes) if (l.enabled) { if (!byName.TryGetValue(l.name, out var g)) byName[l.name] = g = new List<VDLane>(); g.Add(l); }
            foreach (var kv in byName)
            {
                var g = kv.Value;
                if (g.Count < 2) continue;
                bool pair = g.Count == 2 && g[0].Straight && g[1].Straight && Mathf.Abs(g[0].Altitude - g[1].Altitude) < 0.5f
                            && Vector3.Dot(g[0].Direction, g[1].Direction) < -0.99f && string.IsNullOrEmpty(g[0].corridor) && string.IsNullOrEmpty(g[1].corridor);
                if (!pair) Add(issues, VDSeverity.Info, g[0], string.Format(CI, "{0} lanes share this name (the corridor defaults to the name: give them corridors or own names)", g.Count));
            }
            foreach (var l in net.lanes)
            {
                if (!l.enabled) continue;
                switch (l.type)
                {
                    case VDLaneType.Line:
                    case VDLaneType.Street:
                        if (l.a.w < 1f) Add(issues, VDSeverity.Error, l, "length below 1 m");
                        if (Mathf.Abs(new Vector3(l.b.x, l.b.y, l.b.z).magnitude - 1f) > 1e-3f) Add(issues, VDSeverity.Error, l, "direction is not unit length");
                        if (l.speed <= 0f) Add(issues, VDSeverity.Error, l, "speed must be positive (reverse the lane to drive the other way)");
                        if (l.type == VDLaneType.Line && l.a.w < 320f) Add(issues, VDSeverity.Warning, l, "shorter than its two 150 m fades: cars never reach full size");
                        if (l.Signalled && Mathf.Abs(l.lapPeriod / s.cycle - Mathf.Round(l.lapPeriod / s.cycle)) > 1e-3f)
                            Add(issues, VDSeverity.Error, l, "lap period is not a whole number of signal cycles: simulate the signals again");
                        break;
                    case VDLaneType.Loop:
                        if (l.b.x > Mathf.Min(l.a.z, l.a.w)) Add(issues, VDSeverity.Error, l, "corner radius larger than a half side");
                        if (Mathf.Abs(l.speed) < 0.1f) Add(issues, VDSeverity.Warning, l, "loop does not move (speed 0)");
                        break;
                    case VDLaneType.Hover:
                        if (l.a.w <= 0f && l.Amplitude.sqrMagnitude > 0f) Add(issues, VDSeverity.Warning, l, "drift amplitude without a frequency");
                        break;
                    case VDLaneType.Dock:
                        if (l.lapPeriod <= 0f) Add(issues, VDSeverity.Error, l, "dock needs a lap period (one visit per period)");
                        float visit = l.dockTimes.x + l.dockTimes.y + l.speed + l.dockTimes.z + l.dockTimes.w;
                        if (l.lapPeriod > 0f && visit > l.lapPeriod) Add(issues, VDSeverity.Error, l, string.Format(CI, "the visit ({0:F0} s) is longer than the period ({1:F0} s)", visit, l.lapPeriod));
                        if (Mathf.Min(Mathf.Min(l.dockTimes.x, l.dockTimes.y), Mathf.Min(l.dockTimes.z, l.dockTimes.w)) <= 0f) Add(issues, VDSeverity.Error, l, "dock times must be positive");
                        break;
                    case VDLaneType.Rail:
                        RailChecks(issues, l);
                        break;
                }
                if (l.cars.Count == 0) Add(issues, VDSeverity.Info, l, "no cars");
                foreach (var c in l.cars)
                {
                    if (c.kind < 0 || c.kind >= set.kinds.Count) { Add(issues, VDSeverity.Error, l, "car of unknown kind " + c.kind); break; }
                    var k = set.kinds[c.kind];
                    if (c.variant >= k.variants.Count) { Add(issues, VDSeverity.Warning, l, string.Format("variant {0} of {1} does not exist (the last one is used)", c.variant, k.name)); break; }
                    if (c.variant >= 0 && k.variants[c.variant].longBody && !VDBuild.AllowLong(l))
                    { Add(issues, VDSeverity.Warning, l, k.variants[c.variant].name + " is longer than its kind's extent: it may overlap in queues or bays"); break; }
                }
                if (l.Straight && l.lapPeriod <= 0f)
                {
                    foreach (var c in l.cars) if (c.stops.y > 0f || c.stops.w > 0f) { Add(issues, VDSeverity.Warning, l, "cars carry stops but the lane is not signalled (simulate the signals)"); break; }
                }
            }
            // the crossing rule
            var det = VDSignals.Detect(net);
            foreach (var p in det.problems) Add(issues, VDSeverity.Error, null, "signals: " + p);
            var signalled = new HashSet<VDLane>();
            foreach (var l in net.lanes) if (l.enabled && l.Signalled) signalled.Add(l);
            foreach (var cl in det.clusters)
            {
                bool all = cl.lanes.TrueForAll(signalled.Contains);
                if (!all) AddAt(issues, VDSeverity.Warning, cl.lanes[0], string.Format(CI, "unsignalled intersection at ({0:F0}, {1:F0}, {2:F0}): {3} - simulate the signals",
                    cl.c.x, cl.y, cl.c.y, string.Join(", ", cl.lanes.ConvertAll(x => x.name))), new Vector3(cl.c.x, cl.y, cl.c.y));
            }
            return issues;
        }

        // a rail lane: its path, its stops against the schedule the shader plays, its lap period
        static void RailChecks(List<VDIssue> issues, VDLane l)
        {
            if (l.points.Count < 2) { Add(issues, VDSeverity.Error, l, "a rail needs at least two control points"); return; }
            if (l.closed && l.points.Count < 3) Add(issues, VDSeverity.Error, l, "a closed rail needs at least three control points");
            if (l.speed <= 0f) { Add(issues, VDSeverity.Error, l, "speed must be positive (reverse the control points to run the other way)"); return; }
            if (l.wheelbase <= 0.1f) Add(issues, VDSeverity.Error, l, "wheelbase must be positive (the two points a carriage keeps on the rail)");
            var p = VDRail.Path(l);
            if (p.warning.Length > 0) Add(issues, VDSeverity.Warning, l, p.warning);
            if (p.length < 1f) { Add(issues, VDSeverity.Error, l, "path shorter than 1 m"); return; }
            float w = p.ramp, v = l.speed;
            for (int k = 0; k < p.stopS.Length; k++)
            {
                float from = k == 0 ? 0f : p.stopS[k - 1];
                if (k == 0 && p.stopS[0] / v < w * 0.5f)
                    Add(issues, VDSeverity.Warning, l, string.Format(CI, "the first stop lies {0:F0} m from the start: the train has to brake before it is on the rail (needs {1:F0} m)", p.stopS[0], v * w * 0.5f));
                if (k > 0 && (p.stopS[k] - from) / v < w)
                    Add(issues, VDSeverity.Warning, l, string.Format(CI, "stops {0} and {1} are {2:F0} m apart: the train brakes for the second before it has pulled away from the first (needs {3:F0} m)", k, k + 1, p.stopS[k] - from, v * w));
            }
            float run = p.length / v + p.TotalDelay;
            if (l.lapPeriod <= 0f)
            {
                if (p.stopS.Length > 0) Add(issues, VDSeverity.Error, l, "stops need a lap period (Fit lap)");
                return;
            }
            if (Mathf.Abs(l.lapPeriod - Mathf.Round(l.lapPeriod)) > 1e-3f) Add(issues, VDSeverity.Error, l, "the lap period must be whole seconds (the lane data packs it with the path type)");
            if (p.closed)
            {
                if (Mathf.Abs(run - l.lapPeriod) > 0.02f)
                    Add(issues, VDSeverity.Error, l, string.Format(CI, "run plus stops ({0:F2} s) is not the lap period ({1:F0} s): the train jumps where the circuit closes (Fit lap)", run, l.lapPeriod));
                if (p.stopS.Length > 0 && (p.length - p.stopS[p.stopS.Length - 1]) / v < w * 0.5f)
                    Add(issues, VDSeverity.Warning, l, "the last stop lies too close to the circuit's first control point: start the circuit on a stretch between stations");
            }
            else if (run + VDRail.TrainLength(l) / v > l.lapPeriod + 0.01f)
                Add(issues, VDSeverity.Error, l, string.Format(CI, "the run ({0:F0} s with the train's own length) is longer than the lap period ({1:F0} s): trains vanish before the end (Fit lap)", run + VDRail.TrainLength(l) / v, l.lapPeriod));
            float cycles = VDMotion.ClockPeriod / l.lapPeriod;
            if (Mathf.Abs(cycles - Mathf.Round(cycles)) > 1e-3f)
                Add(issues, VDSeverity.Info, l, string.Format(CI, "lap period {0:F0} s does not divide the clock period: trains run {1:F1} % off their speed", l.lapPeriod,
                    100f * (VDMotion.Rate(1f / l.lapPeriod) * l.lapPeriod - 1f)));
        }

        public static string Report(List<VDIssue> issues)
        {
            int e = 0, w = 0;
            foreach (var i in issues) { if (i.severity == VDSeverity.Error) e++; else if (i.severity == VDSeverity.Warning) w++; }
            var sb = new StringBuilder();
            sb.AppendFormat(CI, "{0} errors, {1} warnings, {2} notes\n", e, w, issues.Count - e - w);
            foreach (var i in issues)
                sb.AppendFormat("  {0} {1}{2}\n", i.severity.ToString().ToUpperInvariant(), i.lane != null ? i.lane.name + ": " : "", i.message);
            return sb.ToString();
        }

        // ------------------------------------------------------------------ clearance against scene geometry

        /// <summary>One envelope box of a lane's sweep: where it is, how it is turned, its half sizes, the lane metre (or the
        /// dock phase) it belongs to.</summary>
        public struct VDSweepBox { public Vector3 centre; public Quaternion rotation; public Vector3 half; public float s; public string phase; }

        /// <summary>Sweeps every enabled lane's car envelope against the meshes under the obstacle roots (their real
        /// triangles, as mesh colliders in a preview scene). Docks are swept along the approach, down the descent onto the
        /// bay (from padClearance above it) and through the lift-and-turn. One issue per lane and phase that hits.</summary>
        public static List<VDIssue> Clearance(VertexDriveNetwork net, VDClearanceSettings cs, Action<float> progress = null)
        {
            var issues = new List<VDIssue>();
            using (var obs = new VDObstacles(cs.obstacleRoots, VDSceneTool.LaneMatrix(net).inverse))
            {
                foreach (var m in obs.Missing) Add(issues, VDSeverity.Warning, null, "obstacle root not found: " + m);
                var lanes = VDBuild.BuiltLanes(net);
                for (int li = 0; li < lanes.Count; li++)
                {
                    progress?.Invoke((float)li / lanes.Count);
                    var l = lanes[li];
                    var hits = new Dictionary<string, (int n, float s0, float s1, Vector3 at, HashSet<string> names, string part)>();
                    foreach (var b in Sweep(l, cs, net.vehicles))
                    {
                        var names = new HashSet<string>();
                        if (obs.Overlap(b.centre, b.half, b.rotation, names) <= 0) continue;
                        if (!hits.TryGetValue(b.phase, out var h)) h = (0, b.s, b.s, b.centre, new HashSet<string>(), Explain(obs, b));
                        h.n++; h.s1 = b.s;
                        foreach (var nm in names) h.names.Add(nm);
                        hits[b.phase] = h;
                    }
                    foreach (var kv in hits)
                    {
                        var h = kv.Value;
                        var list = new List<string>(h.names);
                        string where = kv.Key == "path" ? string.Format(CI, "s {0:F0}..{1:F0}", h.s0, h.s1) : kv.Key;
                        AddAt(issues, VDSeverity.Error, l, string.Format(CI, "{0} samples inside geometry ({1}{2}): {3}", h.n, where, h.part,
                            string.Join(", ", list.GetRange(0, Mathf.Min(4, list.Count)))), h.at);
                    }
                }
                issues.Insert(0, new VDIssue { severity = VDSeverity.Info, message = string.Format(CI, "clearance: {0} lanes against {1} meshes", lanes.Count, obs.Meshes) });
            }
            return issues;
        }

        /// <summary>Where inside a box the geometry is: the box cut into 6 x 6 x 8 cells, the range of the cells that overlap,
        /// in the box's frame (x across, y up from the box's bottom, z along: + front), metres.</summary>
        static string Explain(VDObstacles obs, VDSweepBox b)
        {
            const int nx = 6, ny = 6, nz = 8;
            var cell = new Vector3(b.half.x / nx, b.half.y / ny, b.half.z / nz);
            var lo = new Vector3(1e9f, 1e9f, 1e9f); var hi = -lo;
            int n = 0;
            for (int i = 0; i < nx; i++)
                for (int j = 0; j < ny; j++)
                    for (int k = 0; k < nz; k++)
                    {
                        var local = new Vector3(-b.half.x + cell.x * (2 * i + 1), -b.half.y + cell.y * (2 * j + 1), -b.half.z + cell.z * (2 * k + 1));
                        if (obs.Overlap(b.centre + b.rotation * local, cell, b.rotation) <= 0) continue;
                        var p = local + new Vector3(0f, b.half.y, 0f);
                        lo = Vector3.Min(lo, p - cell); hi = Vector3.Max(hi, p + cell);
                        n++;
                    }
            if (n == 0) return ", at the box's edge";
            return string.Format(CI, ", geometry at across {0:F1}..{1:F1}, up {2:F1}..{3:F1}, along {4:F1}..{5:F1} m", lo.x, hi.x, lo.y, hi.y, lo.z, hi.z);
        }

        /// <summary>The bodies of a lane's cars together, in the car's frame: front and rear along it (z), half width, bottom
        /// and top above its origin.</summary>
        public struct VDBody { public float front, rear, halfWidth, bottom, top; }

        /// <summary>The bodies a lane's cars really get (forced variant, else the seed's pick) together; without a vehicle
        /// set, the clearance settings' half length and width.</summary>
        public static VDBody LaneBody(VDLane l, VDClearanceSettings cs, VertexDriveVehicleSet set)
        {
            if (set == null || set.kinds.Count == 0 || l.cars.Count == 0)
                return new VDBody { front = cs.halfLength, rear = -cs.halfLength, halfWidth = cs.halfWidth, bottom = 0f, top = cs.above };
            var f = new VDBody { front = -1e9f, rear = 1e9f, halfWidth = 0f, bottom = 1e9f, top = -1e9f };
            foreach (var c in l.cars)
            {
                var k = VDBuild.CarSize(set, l, c);
                f.front = Mathf.Max(f.front, k.x); f.rear = Mathf.Min(f.rear, k.y); f.halfWidth = Mathf.Max(f.halfWidth, k.z);
                f.top = Mathf.Max(f.top, k.w); f.bottom = Mathf.Min(f.bottom, VDBuild.CarBottom(set, l, c));
            }
            return f;
        }

        static float Smooth(float a, float b, float x) { float t = Mathf.Clamp01((x - a) / (b - a)); return t * t * (3f - 2f * t); }

        // the body (plus the margin) at origin / r, between bottom and top above the origin
        static VDSweepBox BodyBox(Vector3 origin, Quaternion r, VDBody body, VDClearanceSettings cs, float bottom, float top, string phase)
        {
            float m = Mathf.Max(0f, cs.bodyMargin);
            float front = body.front + m, rear = body.rear - m;
            top += m;
            return new VDSweepBox { centre = origin + r * new Vector3(0f, (bottom + top) * 0.5f, (front + rear) * 0.5f), rotation = r,
                                    half = new Vector3(body.halfWidth + m, Mathf.Max(0.01f, (top - bottom) * 0.5f), (front - rear) * 0.5f), s = 0f, phase = phase };
        }

        /// <summary>A dock's lift-and-turn toward the way out (outYaw, radians from +z) as VDMotion moves it: the car rises
        /// over the first 55 % of the lift time and turns from the parked heading from 35 % on.</summary>
        public static IEnumerable<VDSweepBox> LiftAndTurnBoxes(VDLane l, VDBody body, VDClearanceSettings cs, float outYaw)
        {
            float a0 = l.BayYaw * Mathf.Rad2Deg, da = Mathf.DeltaAngle(a0, outYaw * Mathf.Rad2Deg);
            int n = Mathf.Max(4, Mathf.CeilToInt(Mathf.Abs(da) / 10f) + 1);
            var above = l.Bay + Vector3.up * l.HoverHeight;
            float bottom = Mathf.Min(body.bottom, 0f) - Mathf.Max(0f, cs.bodyMargin);
            for (int i = 0; i < n; i++)
            {
                float s = Mathf.Lerp(0.35f, 1f, (float)i / (n - 1));
                var p = Vector3.Lerp(l.Bay, above, Smooth(0f, 0.55f, s));
                yield return BodyBox(p, Quaternion.Euler(0f, a0 + da * Smooth(0.35f, 1f, s), 0f), body, cs, bottom, body.top, "lift and turn");
            }
        }

        /// <summary>The end of a dock's approach from `far` as VDMotion moves it: over the last 30 % of the approach time
        /// (the last 9 % of the way) the nose turns from the path to the parked heading. One body box per 1.5 m.</summary>
        public static IEnumerable<VDSweepBox> ApproachTurnBoxes(VDLane l, Vector3 far, VDBody body, VDClearanceSettings cs)
        {
            var above = l.Bay + Vector3.up * l.HoverHeight;
            var d = above - far;
            float len = d.magnitude;
            if (len < 1e-3f) yield break;
            var dirIn = d / len;
            var fIn = new Vector3(Mathf.Sin(l.BayYaw), 0f, Mathf.Cos(l.BayYaw));
            float bottom = Mathf.Min(body.bottom, 0f) - Mathf.Max(0f, cs.bodyMargin);
            int n = Mathf.Clamp(Mathf.CeilToInt(0.09f * len / 1.5f), 4, 80);
            for (int i = 0; i <= n; i++)
            {
                float e = Mathf.Lerp(0.91f, 1f, (float)i / n), u = 1f - Mathf.Sqrt(Mathf.Max(0f, 1f - e));
                var f = Vector3.Lerp(dirIn, fIn, Smooth(0.7f, 1f, u));
                if (f.sqrMagnitude < 1e-6f) f = fIn;
                yield return BodyBox(Vector3.Lerp(far, above, e), Quaternion.LookRotation(f.normalized, Vector3.up), body, cs, bottom, body.top, "approach turn");
            }
        }

        /// <summary>A dock's descent onto its bay and back up: the body at the parked heading, from padClearance above the
        /// bay to its top while hovering above it.</summary>
        public static VDSweepBox DescentBox(VDLane l, VDBody body, VDClearanceSettings cs) =>
            BodyBox(l.Bay, Quaternion.Euler(0f, l.BayYaw * Mathf.Rad2Deg, 0f), body, cs, cs.padClearance, l.HoverHeight + body.top, "descent onto the bay");

        /// <summary>The envelope boxes a lane's cars sweep (lane space): lines and streets along their length, loops along
        /// the rounded rectangle, hovers the drift box (a parked car its body), docks the approach (the envelope, then the
        /// body through the turn to the parked heading), the descent onto the bay and the lift-and-turn.</summary>
        public static IEnumerable<VDSweepBox> Sweep(VDLane l, VDClearanceSettings cs, VertexDriveVehicleSet set = null)
        {
            float hy = (cs.above + cs.below) * 0.5f;
            var lift = Vector3.up * ((cs.above - cs.below) * 0.5f);         // envelope centre above the car's origin
            float step = Mathf.Max(cs.step, 0.5f);
            switch (l.type)
            {
                case VDLaneType.Line:
                case VDLaneType.Street:
                {
                    var d = l.Direction;
                    var rot = Quaternion.LookRotation(d, Vector3.up);
                    float w = l.type == VDLaneType.Line ? Mathf.Abs(l.b.w) : 0f;
                    float s0 = l.type == VDLaneType.Street ? l.b.w + 10f : 0f, s1 = l.type == VDLaneType.Street ? l.a.w - 10f : l.a.w;
                    var half = new Vector3(cs.halfWidth + w, hy + 0.35f, step * 0.5f + 0.1f);
                    for (float s = s0; s <= s1; s += step) yield return new VDSweepBox { centre = l.Start + d * s + lift, rotation = rot, half = half, s = s, phase = "path" };
                    break;
                }
                case VDLaneType.Loop:
                {
                    var path = VDMotion.Path(l, step);
                    var half = new Vector3(cs.halfWidth, hy + Mathf.Abs(l.b.w), step * 0.5f + 0.1f);
                    float s = 0f;
                    for (int i = 0; i + 1 < path.Count; i++)
                    {
                        var seg = path[i + 1] - path[i];
                        if (seg.sqrMagnitude > 1e-6f) yield return new VDSweepBox { centre = path[i] + lift, rotation = Quaternion.LookRotation(seg, Vector3.up), half = half, s = s, phase = "path" };
                        s += seg.magnitude;
                    }
                    break;
                }
                case VDLaneType.Hover:
                {
                    if (l.Amplitude.sqrMagnitude < 1e-6f)
                    {
                        // a parked car: its body at its heading, from padClearance above the ground it stands on
                        var body = LaneBody(l, cs, set);
                        yield return BodyBox(l.HoverCentre, Quaternion.Euler(0f, l.Yaw * Mathf.Rad2Deg, 0f), body, cs, cs.padClearance, body.top, "parked");
                        break;
                    }
                    var half = l.Amplitude + new Vector3(cs.halfWidth, hy, cs.halfWidth);
                    yield return new VDSweepBox { centre = l.HoverCentre + lift, rotation = Quaternion.identity, half = half, s = 0f, phase = "drift box" };
                    break;
                }
                case VDLaneType.Dock:
                {
                    var body = LaneBody(l, cs, set);
                    var above = l.Bay + Vector3.up * l.HoverHeight;
                    var d = above - l.Far;
                    float len = d.magnitude;
                    if (len > 1e-3f)
                    {
                        // the approach and the way out (the same line) as the flying envelope, up to where the nose starts
                        // turning to the parked heading (9 % of the way before the bay); from there the body itself
                        var rot = Quaternion.LookRotation(d, Vector3.up);
                        var half = new Vector3(cs.halfWidth, hy, step * 0.5f + 0.1f);
                        for (float s = 0f; s < len * 0.91f; s += step)
                            yield return new VDSweepBox { centre = l.Far + d / len * s + lift, rotation = rot, half = half, s = s, phase = "path" };
                        foreach (var b in ApproachTurnBoxes(l, l.Far, body, cs)) yield return b;
                    }
                    if (l.HoverHeight + body.top > cs.padClearance) yield return DescentBox(l, body, cs);
                    if (len > 1e-3f)
                        foreach (var b in LiftAndTurnBoxes(l, body, cs, Mathf.Atan2(-d.x, -d.z))) yield return b;
                    break;
                }
                case VDLaneType.Rail:
                {
                    // the carriages' real bodies (they hang under the path or ride on it) along the path, as the shader
                    // holds them: between the two bogies, swung out in the curves by the lane's speed
                    var body = LaneBody(l, cs, set);
                    var path = VDRail.Path(l);
                    if (path.pts.Length < 2) break;
                    float m = Mathf.Max(0f, cs.bodyMargin), a = Mathf.Max(l.wheelbase * 0.5f, 0.1f);
                    float bottom = body.bottom - m, top = body.top + m;
                    var half = new Vector3(body.halfWidth + m, Mathf.Max(0.01f, (top - bottom) * 0.5f), step * 0.5f + 0.1f);
                    for (float s = 0f; s <= path.length; s += step)
                    {
                        var p1 = path.Point(Mathf.Min(s + a, path.closed ? s + a : path.length));
                        var p2 = path.Point(Mathf.Max(s - a, path.closed ? s - a : 0f));
                        var f = p1 - p2;
                        if (f.sqrMagnitude < 1e-6f) continue;
                        f.Normalize();
                        var centre = (p1 + p2) * 0.5f;
                        var side = Vector3.Cross(Vector3.up, f).normalized;
                        float kappa = 2f * Vector3.Dot(path.Point(s) - centre, side) / (a * a);
                        float roll = Mathf.Clamp(l.speed * l.speed * kappa / 9.81f, -0.3f, 0.3f) * l.RailSwing;
                        var rot = Quaternion.AngleAxis(roll * Mathf.Rad2Deg, f) * Quaternion.LookRotation(f, Vector3.up);
                        yield return new VDSweepBox { centre = centre + rot * new Vector3(0f, (bottom + top) * 0.5f, 0f), rotation = rot, half = half, s = s, phase = "path" };
                    }
                    break;
                }
            }
        }
    }
}
