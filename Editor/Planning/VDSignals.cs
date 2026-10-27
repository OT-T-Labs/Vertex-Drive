// MIT License - Copyright (c) 2026 OT&T Labs - see LICENSE.md
//
// Signalled intersections (C# port of the Cyrus Apartment's traffic_signals.py). The traffic stays a pure vertex-shader
// system: a car's position is a closed function of time. Stops are possible because a signalled lane is periodic:
//  * every signal runs the same cycle T; a signalled lane's lap period P is a whole multiple of T, so a car meets the same
//    signal phase on every lap;
//  * the lane's flow is capped below the intersection capacity, so the queue empties within every green and one lap does
//    not depend on the one before;
//  * so the lane is simulated here once with a car-following model and every car's stops are written into it as (queue
//    position q, delay d) pairs, which the shader replays (stopDelay).
// Car following: Newell's model - the follower copies the leader's trajectory shifted by tau seconds and its jam spacing.
// Crossing rule: straight flat lanes (lines / streets) that cross horizontally closer than levelTolerance vertically are
// either signalled together (one intersection = crossing points within clusterRadius, complete two-way corridors, one
// phase per corridor) or the planner reports a problem. Detect lists crossings, intersections and problems; Simulate
// re-times every signalled lane (lap period, stop lines, a periodic schedule of cars drawn from the lane's cars, their
// stops) and writes the intersections; VerifyGaps replays the result like the shader and reports the smallest bumper gap.

using System;
using System.Collections.Generic;
using System.Globalization;
using System.Text;
using UnityEngine;

namespace OTTLabs.VertexDrive
{
    public class VDCrossing
    {
        public VDLane a, b;
        public float sA, sB;     // lane coordinates of the crossing point
        public Vector2 x;        // horizontal position
        public float y, dy;
    }

    public class VDCluster
    {
        public List<VDCrossing> pts = new List<VDCrossing>();
        public Vector2 c;
        public float y, r;
        public List<VDLane> lanes = new List<VDLane>();
    }

    public class VDDetection
    {
        public List<VDCrossing> crossings = new List<VDCrossing>();
        public List<VDCluster> clusters = new List<VDCluster>();
        public List<string> problems = new List<string>();
        public List<VDLane> problemLanes = new List<VDLane>();
    }

    public static class VDSignals
    {
        static readonly CultureInfo CI = CultureInfo.InvariantCulture;
        const float Ramp = VDMotion.StopRamp;
        const double DT = 0.05;
        const float StreetQueueRoom = 50f, StreetEndRoom = 20f, CentreRoom = 40f, Tail = 12f;
        const int MaxPerLane = 2;          // two stops per car in the shader (the lane data's S)

        static bool Flat(VDLane l) => l.enabled && l.signals && l.Straight && Mathf.Abs(l.b.y) < 1e-3f;
        static float Hidden(VDLane l) => l.type == VDLaneType.Street ? l.b.w : 0f;
        static Vector2 P2(VDLane l) => new Vector2(l.a.x, l.a.z);
        static Vector2 D2(VDLane l) => new Vector2(l.b.x, l.b.z);
        static float SOn(VDLane l, Vector2 x) => Vector2.Dot(x - P2(l), D2(l));

        static bool Cross(VDLane l1, VDLane l2, out float s1, out float s2)
        {
            Vector2 p1 = P2(l1), d1 = D2(l1), p2 = P2(l2), d2 = D2(l2);
            float cr = d1.x * d2.y - d1.y * d2.x;
            s1 = s2 = 0f;
            if (Mathf.Abs(cr) < 0.3f) return false;
            var w = p2 - p1;
            s1 = (w.x * d2.y - w.y * d2.x) / cr;
            s2 = (w.x * d1.y - w.y * d1.x) / cr;
            return true;
        }

        /// <summary>Crossings, intersections (clusters) and the crossing-rule problems of a network.</summary>
        public static VDDetection Detect(VertexDriveNetwork net)
        {
            var s = net.signals;
            var det = new VDDetection();
            var flat = net.lanes.FindAll(Flat);
            for (int i = 0; i < flat.Count; i++)
                for (int j = i + 1; j < flat.Count; j++)
                {
                    var a = flat[i]; var b = flat[j];
                    float dy = Mathf.Abs(a.a.y - b.a.y);
                    if (dy >= s.levelTolerance) continue;
                    if (!Cross(a, b, out float s1, out float s2)) continue;
                    if (!(Hidden(a) <= s1 && s1 <= a.a.w && Hidden(b) <= s2 && s2 <= b.a.w)) continue;
                    det.crossings.Add(new VDCrossing { a = a, b = b, sA = s1, sB = s2, x = P2(a) + D2(a) * s1, y = 0.5f * (a.a.y + b.a.y), dy = dy });
                }
            // single linkage: crossing points within clusterRadius (horizontal) and 6 m (vertical)
            foreach (var c in det.crossings)
            {
                var near = det.clusters.FindAll(cl => Mathf.Abs(cl.y - c.y) < 6f && cl.pts.Exists(p => (p.x - c.x).magnitude < s.clusterRadius));
                if (near.Count == 0) { var nc = new VDCluster { y = c.y }; nc.pts.Add(c); det.clusters.Add(nc); continue; }
                var cl0 = near[0];
                for (int k = 1; k < near.Count; k++) { cl0.pts.AddRange(near[k].pts); det.clusters.Remove(near[k]); }
                cl0.pts.Add(c);
            }
            foreach (var cl in det.clusters)
            {
                var sum = Vector2.zero; float ys = 0f;
                foreach (var p in cl.pts) { sum += p.x; ys += p.y; }
                cl.c = sum / cl.pts.Count; cl.y = ys / cl.pts.Count;
                var set = new HashSet<VDLane>();
                foreach (var p in cl.pts) { set.Add(p.a); set.Add(p.b); }
                cl.lanes = new List<VDLane>(set);
                cl.lanes.Sort((x, y) => net.lanes.IndexOf(x).CompareTo(net.lanes.IndexOf(y)));
                cl.r = 0f;
                foreach (var p in cl.pts) cl.r = Mathf.Max(cl.r, (p.x - cl.c).magnitude);
            }
            Check(net, det);
            return det;
        }

        static void Problem(VDDetection det, string msg, params VDLane[] lanes)
        {
            det.problems.Add(msg);
            foreach (var l in lanes) if (l != null && !det.problemLanes.Contains(l)) det.problemLanes.Add(l);
        }

        static string Where(VDCluster cl) => string.Format(CI, "({0:F0}, {1:F0}, {2:F0})", cl.c.x, cl.y, cl.c.y);

        static void Check(VertexDriveNetwork net, VDDetection det)
        {
            var s = net.signals;
            foreach (var c in det.crossings)
            {
                if (c.dy > 1f) Problem(det, string.Format(CI, "{0} / {1} cross {2:F1} m apart vertically (unsignallable: move one at least {3:F0} m up or down)", c.a.name, c.b.name, c.dy, s.levelTolerance), c.a, c.b);
                foreach (var (l, sl) in new[] { (c.a, c.sA), (c.b, c.sB) })
                {
                    if (l.type == VDLaneType.Street)
                    {
                        float f0 = Hidden(l) + 12f, f1 = l.a.w - 12f;
                        if (sl < f0 + s.clear + StreetQueueRoom) Problem(det, string.Format(CI, "{0}: crossing at s {1:F0} is only {2:F0} m past its start (queue room {3:F0})", l.name, sl, sl - f0, s.clear + StreetQueueRoom), l);
                        if (sl > f1 - StreetEndRoom) Problem(det, string.Format(CI, "{0}: crossing at s {1:F0} is only {2:F0} m before its end", l.name, sl, f1 - sl), l);
                    }
                    else if (!(s.endMargin <= sl && sl <= l.a.w - s.endMargin))
                        Problem(det, string.Format(CI, "{0}: crossing at s {1:F0} of {2:F0} is too close to its end (fade + queue room {3:F0} m)", l.name, sl, l.a.w, s.endMargin), l);
                }
            }
            var perLane = new Dictionary<VDLane, List<int>>();
            for (int k = 0; k < det.clusters.Count; k++)
            {
                var cl = det.clusters[k];
                if (cl.r > s.clusterRadius) Problem(det, string.Format(CI, "intersection at {0} is {1:F0} m wide", Where(cl), cl.r), cl.lanes.ToArray());
                if (cl.lanes.Count > s.maxLanes) Problem(det, string.Format(CI, "intersection at {0} has {1} lanes (max {2})", Where(cl), cl.lanes.Count, s.maxLanes), cl.lanes.ToArray());
                var cors = new SortedSet<string>(StringComparer.Ordinal);
                foreach (var l in cl.lanes) cors.Add(l.Corridor);
                if (cors.Count > s.maxCorridors) Problem(det, string.Format(CI, "intersection at {0} has {1} corridors (max {2})", Where(cl), cors.Count, s.maxCorridors), cl.lanes.ToArray());
                foreach (var cor in cors)
                {
                    var members = net.lanes.FindAll(l => l.enabled && l.signals && l.Straight && l.Corridor == cor);
                    int missing = members.FindAll(m => !cl.lanes.Contains(m)).Count;
                    if (missing > 0) Problem(det, string.Format(CI, "intersection at {0}: corridor '{1}' crosses with {2} of its {3} lanes (give both directions the same corridor and the crossing)", Where(cl), cor, members.Count - missing, members.Count), members.ToArray());
                }
                if (cl.lanes.Count % 2 == 1) Problem(det, string.Format(CI, "intersection at {0} has {1} lanes (a T-junction: every corridor needs both directions)", Where(cl), cl.lanes.Count), cl.lanes.ToArray());
                foreach (var l in cl.lanes)
                {
                    if (l.type == VDLaneType.Street)
                    {
                        float sc = SOn(l, cl.c);
                        if (Hidden(l) + 12f > sc - CentreRoom || l.a.w - 12f < sc + CentreRoom)
                            Problem(det, string.Format(CI, "{0}: an end lies within {1:F0} m of the intersection at {2}", l.name, CentreRoom, Where(cl)), l);
                    }
                    if (!perLane.TryGetValue(l, out var ks)) perLane[l] = ks = new List<int>();
                    ks.Add(k);
                }
            }
            foreach (var kv in perLane)
            {
                if (kv.Value.Count > MaxPerLane) Problem(det, string.Format(CI, "{0} crosses {1} intersections (max {2}: two stops per car)", kv.Key.name, kv.Value.Count, MaxPerLane), kv.Key);
                for (int i = 0; i < kv.Value.Count; i++)
                    for (int j = i + 1; j < kv.Value.Count; j++)
                    {
                        float d = (det.clusters[kv.Value[i]].c - det.clusters[kv.Value[j]].c).magnitude;
                        if (d < s.shareGap) Problem(det, string.Format(CI, "{0}: two intersections only {1:F0} m apart (min {2:F0})", kv.Key.name, d, s.shareGap), kv.Key);
                    }
            }
            for (int i = 0; i < det.clusters.Count; i++)
                for (int j = i + 1; j < det.clusters.Count; j++)
                {
                    var a = det.clusters[i]; var b = det.clusters[j];
                    float d = (a.c - b.c).magnitude;
                    if (Mathf.Abs(a.y - b.y) < 6f && d < s.levelGap)
                        Problem(det, string.Format(CI, "two intersections on level {0:F0} only {1:F0} m apart (min {2:F0})", a.y, d, s.levelGap), a.lanes.ToArray());
                }
        }

        public static string Report(VDDetection det)
        {
            var sb = new StringBuilder();
            sb.AppendFormat(CI, "{0} crossings, {1} intersections, {2} problems\n", det.crossings.Count, det.clusters.Count, det.problems.Count);
            foreach (var cl in det.clusters)
                sb.AppendFormat(CI, "  intersection at {0}: {1} lanes, r {2:F1} m\n", Where(cl), cl.lanes.Count, cl.r);
            foreach (var p in det.problems) sb.Append("  PROBLEM ").AppendLine(p);
            return sb.ToString();
        }

        // ------------------------------------------------------------------ simulation

        class Sig { public int k; public float s, s0, s1; public int phase; }

        class SimResult { public bool ok; public string reason = ""; public double maxDelay; public Dictionary<int, double> queue = new Dictionary<int, double>(); public double tail = 1e9; }

        static double Uniform(System.Random rng, double a, double b) => a + (b - a) * rng.NextDouble();

        /// <summary>Re-times every signalled lane: lap period, stop lines, a periodic schedule of cars drawn from the lane's
        /// cars (kinds and looks; new seeds) and their simulated stops; writes the intersections. Unsignalled lanes and their
        /// cars are not touched. Stops on lanes that no longer cross anything are cleared.</summary>
        public static string Simulate(VertexDriveNetwork net)
        {
            var det = Detect(net);
            if (det.problems.Count > 0) return "crossing rule broken - fix these first:\n" + Report(det);
            var s = net.signals;
            var set = net.vehicles;
            var rng = new System.Random(s.seed);
            var centre = new Vector2(net.build.boundsCentre.x, net.build.boundsCentre.z);
            var found = new List<VDCluster>(det.clusters);
            found.Sort((x, y) => (x.c - centre).magnitude.CompareTo((y.c - centre).magnitude));
            var inters = new List<VDIntersection>();
            var known = net.intersections != null ? new List<VDIntersection>(net.intersections) : new List<VDIntersection>();
            var laneSig = new Dictionary<VDLane, List<Sig>>();
            var laneOrder = new List<VDLane>();
            var heads = new StringBuilder();
            for (int k = 0; k < found.Count; k++)
            {
                var cl = found[k];
                var cors = new List<string>(new SortedSet<string>(cl.lanes.ConvertAll(l => l.Corridor), StringComparer.Ordinal));
                var centre3 = new Vector3((float)Math.Round(cl.c.x, 2), (float)Math.Round(cl.y, 2), (float)Math.Round(cl.c.y, 2));
                // the draw always happens (the random stream stays the same); a crossing that was signalled before keeps its
                // offset unless redrawOffsets, so lane lights, countdowns and anything else built for it stay in step with
                // the cars (the crossings are numbered by distance, and that order can change with the bounds)
                float drawn = (float)Math.Round(((k * 0.382 + Uniform(rng, 0, 0.1)) % 1.0) * s.cycle, 2);
                var was = s.redrawOffsets ? null : Known(known, centre3, s);
                float offset = was != null ? was.offset : drawn;
                var it = new VDIntersection { id = k, centre = centre3, offset = offset, phases = cors.Count };
                heads.AppendFormat(CI, "  intersection {0} at {1}: {2} lanes, {3} phases, offset {4:F2} s ({5})\n", k, Where(cl), cl.lanes.Count, cors.Count, offset, was != null ? "kept" : "new");
                foreach (var l in cl.lanes)
                {
                    var conf = new List<float>();
                    foreach (var p in cl.pts) { if (p.a == l) conf.Add(p.sA); else if (p.b == l) conf.Add(p.sB); }
                    float s0 = Mathf.Min(conf.ToArray()), s1 = Mathf.Max(conf.ToArray());
                    if (!laneSig.TryGetValue(l, out var list)) { laneSig[l] = list = new List<Sig>(); laneOrder.Add(l); }
                    list.Add(new Sig { k = k, s = s0 - s.clear, s0 = s0, s1 = s1, phase = cors.IndexOf(l.Corridor) });
                }
                inters.Add(it);
            }
            var report = new StringBuilder();
            var problems = new List<string>();
            foreach (var lane in laneOrder)
            {
                var sigs = laneSig[lane];
                sigs.Sort((x, y) => x.s.CompareTo(y.s));
                float tailMin = lane.type == VDLaneType.Street ? Hidden(lane) + Tail : 0f;
                double v = lane.speed, L = lane.a.w;
                var orig = new List<VDCar>(lane.cars);
                if (orig.Count == 0) { problems.Add(lane.name + ": no cars to schedule (populate it first)"); continue; }
                if (v <= 0.1) { problems.Add(lane.name + ": speed too low"); continue; }
                List<VDCar> best = null;
                double bestP = 0, bestFlow = 0, bestLoad = 0;
                SimResult bestRes = null;
                var loads = new List<double> { s.load };
                while (loads[loads.Count - 1] - 0.1 >= s.loadMin - 1e-9) loads.Add(Math.Round(loads[loads.Count - 1] - 0.1, 3));
                foreach (double load in loads)
                {
                    double cap = double.MaxValue;
                    foreach (var sg in sigs) cap = Math.Min(cap, (s.cycle / inters[sg.k].phases - s.allRed - (Ramp / 2.0 + s.react)) / s.cycle);
                    cap /= s.tau + 7.5 / v;
                    double flow = Math.Min(load * cap, orig.Count / (L / v));
                    int m = (int)Math.Ceiling((L / v + 0.75 * s.cycle * sigs.Count) / s.cycle);
                    for (int attempt = 0; attempt < 12; attempt++)
                    {
                        double P = m * s.cycle;
                        var cand = Schedule(set, orig, flow, P, v, rng, s);
                        if (cand == null) { m++; continue; }
                        var res = SimulateLane(lane, set, cand, sigs, inters, P, s);
                        if (res.ok && res.tail >= tailMin) { best = cand; bestP = P; bestFlow = flow; bestLoad = load; bestRes = res; break; }
                        if (res.ok) break;
                        m++;
                    }
                    if (best != null) break;
                }
                if (best == null) { problems.Add(lane.name + ": no periodic schedule found (lower the load or move the crossing)"); continue; }
                lane.cars.Clear();
                lane.cars.AddRange(best);
                lane.lapPeriod = (float)bestP;
                var sig = new List<float>();
                foreach (var sg in sigs) { sig.Add(sg.k); sig.Add((float)Math.Round(sg.s, 2)); sig.Add(sg.phase); }
                lane.sig = sig.ToArray();
                foreach (var sg in sigs)
                {
                    var pos = P2(lane) + D2(lane) * sg.s;
                    inters[sg.k].approaches.Add(new VDApproach
                    {
                        lane = lane.id, phase = sg.phase, s = (float)Math.Round(sg.s, 2), p = new Vector3((float)Math.Round(pos.x, 2), lane.a.y, (float)Math.Round(pos.y, 2)),
                        d = new Vector2((float)Math.Round(lane.b.x, 4), (float)Math.Round(lane.b.z, 4)), w = lane.b.w,
                        queue = (float)Math.Round(bestRes.queue.TryGetValue(sg.k, out var q) ? q : 0.0, 1), conflict = new Vector2((float)Math.Round(sg.s0, 2), (float)Math.Round(sg.s1, 2)),
                    });
                }
                report.AppendFormat(CI, "  {0}: {1} cars, flow {2:F3}/s (load {3:F2}), lap {4:F0} s (transit {5:F1}), worst delay {6:F1} s, furthest standing car at s {7:F0}\n",
                    lane.name, best.Count, bestFlow, bestLoad, bestP, L / v, bestRes.maxDelay, bestRes.tail);
            }
            // lanes that are no longer signalled run free again
            foreach (var lane in net.lanes)
            {
                if (laneSig.ContainsKey(lane) || !lane.Straight) continue;
                if (lane.lapPeriod > 0f || (lane.sig != null && lane.sig.Length > 0))
                {
                    lane.lapPeriod = 0f;
                    lane.sig = new float[0];
                    foreach (var c in lane.cars) c.stops = Vector4.zero;
                    report.AppendFormat("  {0}: no longer signalled (runs free)\n", lane.name);
                }
            }
            net.intersections = inters;
            var head = string.Format(CI, "{0} intersections, {1} signalled lanes, cycle {2:F0} s{3}\n", inters.Count, laneOrder.Count - problems.Count, s.cycle,
                problems.Count > 0 ? ", " + problems.Count + " problems" : "");
            foreach (var p in problems) head += "  PROBLEM " + p + "\n";
            return head + heads + report;
        }

        // the intersection the network already had at this crossing: the same level, within the cluster radius horizontally
        static VDIntersection Known(List<VDIntersection> known, Vector3 centre, VDSignalSettings s)
        {
            VDIntersection best = null;
            float bestD = float.MaxValue;
            foreach (var p in known)
            {
                if (Mathf.Abs(p.centre.y - centre.y) > s.levelTolerance) continue;
                float d = new Vector2(p.centre.x - centre.x, p.centre.z - centre.z).magnitude;
                if (d <= s.clusterRadius && d < bestD) { best = p; bestD = d; }
            }
            return best;
        }

        static Vector2 Extent(VertexDriveVehicleSet set, int kind) =>
            set != null && set.kinds.Count > 0 ? set.Kind(kind).extent : new Vector2(2.6f, -2.6f);

        // cars for one lap period: kinds and looks drawn from the lane's cars, platoons of 1-3 with Newell-safe headways
        // (front - rear + gap) / v + tau + 0.15 s, the rest of the lap spread over the gaps between platoons
        static List<VDCar> Schedule(VertexDriveVehicleSet set, List<VDCar> orig, double flow, double P, double v, System.Random rng, VDSignalSettings s)
        {
            int n = Math.Max(3, (int)Math.Round(flow * P, MidpointRounding.ToEven));
            var picks = new List<VDCar>(n);
            for (int i = 0; i < n; i++)
            {
                var c = orig[rng.Next(orig.Count)].Clone();
                c.seed = (float)Math.Round(rng.NextDouble(), 5);
                c.locked = false;
                picks.Add(c);
            }
            var hmin = new double[n];
            double sum = 0;
            for (int k = 0; k < n; k++)
            {
                float f = Extent(set, picks[(k + 1) % n].kind).x, r = Extent(set, picks[k].kind).y;
                hmin[k] = (f - r + s.gap) / v + s.tau + 0.15;
                sum += hmin[k];
            }
            double free = P - sum;
            if (free <= 0) return null;
            var w = new List<double>();
            int[] sizes = { 1, 1, 2, 2, 3 };
            while (w.Count < n)
            {
                int size = sizes[rng.Next(sizes.Length)];
                for (int j = 0; j < size && w.Count < n; j++)
                    w.Add(j < size - 1 ? Uniform(rng, 0.02, 0.25) : Uniform(rng, 1.0, 3.0));
            }
            double ws = 0; foreach (var x in w) ws += x;
            double t = Uniform(rng, 0, P);
            for (int k = 0; k < n; k++)
            {
                double ph = (t / P) % 1.0; if (ph < 0) ph += 1.0;
                picks[k].phase = (float)Math.Round(ph, 6);
                t -= hmin[k] + w[k] / ws * free;
            }
            return picks;
        }

        static bool Allowed(double t, VDIntersection it, int phase, VDSignalSettings s)
        {
            double Lp = s.cycle / it.phases;
            double u = t - it.offset - phase * Lp;
            u -= s.cycle * Math.Floor(u / s.cycle);
            return u >= Ramp / 2.0 + s.react && u < Lp - s.allRed;
        }

        // Newell simulation of laps -1..2; the stops of lap 0 are written into the cars
        static SimResult SimulateLane(VDLane lane, VertexDriveVehicleSet set, List<VDCar> cars, List<Sig> sigs, List<VDIntersection> inters, double P, VDSignalSettings s)
        {
            double v = lane.speed, L = lane.a.w;
            var inst = new List<(double start, VDCar c, int lap)>();
            foreach (var c in cars)
                for (int lap = -1; lap <= 2; lap++) inst.Add(((lap - c.phase) * P, c, lap));
            inst.Sort((x, y) => x.start.CompareTo(y.start));
            double t0 = inst[0].start - 1.0, t1 = inst[inst.Count - 1].start + P + 1.0;
            int nt = (int)((t1 - t0) / DT) + 2;
            int lag = (int)Math.Round(s.tau / DT, MidpointRounding.ToEven);
            double[] prev = null; double prevRear = 0;
            var res = new SimResult { ok = true };
            var allowed = new bool[sigs.Count][];
            for (int j = 0; j < sigs.Count; j++)
            {
                allowed[j] = new bool[nt];
                var it = inters[sigs[j].k];
                for (int k = 0; k < nt; k++) allowed[j][k] = Allowed(t0 + k * DT, it, sigs[j].phase, s);
            }
            foreach (var (start, c, lap) in inst)
            {
                var ext = Extent(set, c.kind);
                double front = ext.x, rear = ext.y;
                var x = new double[nt];
                for (int k = 0; k < nt; k++) x[k] = -1e9;
                int k0 = (int)Math.Ceiling((start - t0) / DT);
                var crossed = new bool[sigs.Count];
                double xc = v * (t0 + k0 * DT - start);
                for (int k = k0; k < nt; k++)
                {
                    double xn = k > k0 ? xc + v * DT : xc;
                    if (prev != null && k - lag >= 0)
                    {
                        double lp = prev[k - lag];
                        if (lp > -1e8) xn = Math.Min(xn, lp - (front - prevRear + s.gap));
                    }
                    for (int j = 0; j < sigs.Count; j++)
                    {
                        if (crossed[j]) continue;
                        double stop = sigs[j].s - front;
                        if (xn >= stop)
                        {
                            if (allowed[j][k]) crossed[j] = true;
                            else xn = stop;
                        }
                    }
                    xn = Math.Max(xn, xc);
                    x[k] = xn; xc = xn;
                    if (xc >= L) { for (int q = k; q < nt; q++) x[q] = 1e9; break; }
                }
                // stops = stretches where the car stands
                var stops = new List<(double q, double d)>();
                int len = nt - k0;
                int kk = 0;
                while (kk < len - 1)
                {
                    bool moving = x[k0 + kk + 1] - x[k0 + kk] > v * DT * 0.5;
                    double val = x[k0 + kk];
                    if (!moving && val > -1e8 && val < 1e8)
                    {
                        int j = kk;
                        while (j < len - 1 && !(x[k0 + j + 1] - x[k0 + j] > v * DT * 0.5)) j++;
                        stops.Add((val, (j - kk) * DT));
                        kk = j;
                    }
                    else kk++;
                }
                int kend = nt - 1;
                for (int k = 0; k < nt; k++) if (x[k] >= 1e8) { kend = k; break; }
                double lost = (t0 + kend * DT - start) - L / v;
                if (lap == 0)
                {
                    if (stops.Count > 2) return new SimResult { ok = false, reason = stops.Count + " stops" };
                    double minQ = double.MaxValue;
                    foreach (var st in stops) minQ = Math.Min(minQ, st.q);
                    if (stops.Count > 0 && minQ < v * Ramp / 2 + 5.0) return new SimResult { ok = false, reason = "queue reaches the lane start" };
                    if (lost > P - L / v - 2.0) return new SimResult { ok = false, reason = "delay over budget" };
                    var stv = new float[4];
                    for (int q = 0; q < stops.Count; q++) { stv[q * 2] = (float)Math.Round(stops[q].q, 3); stv[q * 2 + 1] = (float)Math.Round(stops[q].d, 3); }
                    c.stops = new Vector4(stv[0], stv[1], stv[2], stv[3]);
                    res.maxDelay = Math.Max(res.maxDelay, lost);
                    foreach (var st in stops)
                    {
                        // the stop belongs to the next stop line ahead of the standing car
                        Sig ahead = null;
                        foreach (var sg in sigs) if (sg.s >= st.q - 1.0 && (ahead == null || sg.s < ahead.s)) ahead = sg;
                        if (ahead != null) res.queue[ahead.k] = Math.Max(res.queue.TryGetValue(ahead.k, out var q0) ? q0 : 0.0, ahead.s - st.q);
                        res.tail = Math.Min(res.tail, st.q);
                    }
                }
                prev = x; prevRear = rear;
            }
            if (res.tail > 1e8) res.tail = L;
            return res;
        }

        // ------------------------------------------------------------------ verification

        /// <summary>Replays every signalled lane like the shader (stopDelay) over three laps: the smallest bumper gap between
        /// neighbours while both are visible (the jam gap is 2.5 m; stay above ~2 m), where the cars stand, backward motion.</summary>
        public static string VerifyGaps(VertexDriveNetwork net)
        {
            var sb = new StringBuilder();
            float worst = 1e9f;
            int lanes = 0;
            foreach (var lane in VDBuild.BuiltLanes(net))
            {
                if (!lane.Signalled || lane.cars.Count < 2) continue;
                lanes++;
                float v = lane.speed, L = lane.a.w, P = lane.lapPeriod, hid = Hidden(lane);
                int nt = Mathf.CeilToInt(3f * P / 0.1f);
                int n = lane.cars.Count;
                var pos = new float[n, nt];
                bool backward = false;
                for (int i = 0; i < n; i++)
                {
                    var c = lane.cars[i];
                    float last = float.NaN;
                    for (int k = 0; k < nt; k++)
                    {
                        float t = k * 0.1f;
                        float tau = Mathf.Repeat(c.phase + t / P, 1f) * P;
                        float rate = 0f, brake = 0f;
                        float lost = VDMotion.StopDelay(tau, c.stops.x / v, c.stops.y, ref rate, ref brake) + VDMotion.StopDelay(tau, c.stops.z / v + c.stops.y, c.stops.w, ref rate, ref brake);
                        float sp = Mathf.Min(v * (tau - lost), L);
                        pos[i, k] = sp;
                        if (!float.IsNaN(last) && sp - last < -1e-3f && sp - last > -L / 2f) backward = true;
                        last = sp;
                    }
                }
                float mg = 1e9f, wt = 0f, ws = 0f;
                var idx = new List<int>();
                for (int k = 0; k < nt; k++)
                {
                    idx.Clear();
                    for (int i = 0; i < n; i++) if (pos[i, k] > hid + 1f && pos[i, k] < L - 1f) idx.Add(i);
                    if (idx.Count < 2) continue;
                    idx.Sort((x, y) => pos[x, k].CompareTo(pos[y, k]));
                    for (int q = 1; q < idx.Count; q++)
                    {
                        var behind = lane.cars[idx[q - 1]]; var ahead = lane.cars[idx[q]];
                        float gap = (pos[idx[q], k] + Extent(net.vehicles, ahead.kind).y) - (pos[idx[q - 1], k] + Extent(net.vehicles, behind.kind).x);
                        if (gap < mg) { mg = gap; wt = k * 0.1f; ws = pos[idx[q - 1], k]; }
                    }
                }
                float qmin = 1e9f, qmax = -1e9f;
                foreach (var c in lane.cars)
                {
                    if (c.stops.y > 0f) { qmin = Mathf.Min(qmin, c.stops.x); qmax = Mathf.Max(qmax, c.stops.x); }
                    if (c.stops.w > 0f) { qmin = Mathf.Min(qmin, c.stops.z); qmax = Mathf.Max(qmax, c.stops.z); }
                }
                sb.AppendFormat(CI, "  {0}: min bumper gap {1:F2} m (t {2:F1}, s {3:F0}) | stands at s {4:F0}..{5:F0} of {6:F0} | backward motion {7}\n",
                    lane.name, mg, wt, ws, qmin > 1e8f ? 0f : qmin, qmax < -1e8f ? 0f : qmax, L, backward);
                worst = Mathf.Min(worst, mg);
            }
            return string.Format(CI, "{0} signalled lanes, worst gap {1:F2} m\n", lanes, lanes > 0 ? worst : 0f) + sb;
        }
    }
}
