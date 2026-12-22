// MIT License - Copyright (c) 2026 Cyrus Otter - see LICENSE.md
//
// Rail lanes: the path of a rail is its control points joined by straight legs, every corner rounded by a circular arc
// in the plane of its two legs (a turn, a change of grade or both at once), walked by arc length. The build stores the
// dense path once per lane in the lane data texture, behind the vehicle records: first the stops
// (lane metre, delay, delay of the stops before it), then the points (x, y, z, metres along the path); VertexDrive.cginc
// finds a point by a binary search over the metres. A carriage keeps two points on the path (its bogies, half the lane's
// wheelbase before and behind its middle) and the middle between them is where it is: it never leaves the rail in a
// curve, pitches with a grade and swings out in a turn. Carriages of one train share the lane's schedule (the phase) and
// differ only in their offset behind the train's front, so a train keeps its length through every stop.
//
// A stop is a delay like a signal's (VDMotion.StopDelay): the train brakes over the lane's stop ramp, stands with its front
// at the stop for the dwell time and pulls away over the ramp again; delay = dwell + ramp.
// Open rails: trains are hidden before the start and past the end (put both where nobody sees: a fog layer, a tunnel
// mouth, far away) and wait there for the rest of the lap period. Closed rails: the lap period is exactly the run plus
// the stops, so a train comes round without a seam (FitLap sets the speed to match).

using System;
using System.Collections.Generic;
using System.Globalization;
using System.Runtime.CompilerServices;
using System.Text;
using UnityEngine;

namespace OTTLabs.VertexDrive
{
    /// <summary>A rail lane's dense path and its schedule, as the shader gets them.</summary>
    public class VDRailPath
    {
        public Vector3[] pts = new Vector3[0];
        /// <summary>Metres along the path at each point.</summary>
        public float[] s = new float[0];
        public float length;
        public bool closed;
        /// <summary>Stops in path order: the lane metre where the train's front stands, the delay (dwell + ramp) and the
        /// delay of all the stops before it.</summary>
        public float[] stopS = new float[0], stopDelay = new float[0], stopBefore = new float[0];
        /// <summary>The control point each stop came from (index into the lane's stops).</summary>
        public int[] stopIndex = new int[0];
        public float ramp = 6f;
        public string warning = "";

        public float TotalDelay { get { float d = 0f; foreach (float v in stopDelay) d += v; return d; } }

        /// <summary>The point at lane metre s (clamped to the path; closed paths wrap).</summary>
        public Vector3 Point(float at)
        {
            int n = pts.Length;
            if (n == 0) return Vector3.zero;
            if (n == 1) return pts[0];
            if (closed && length > 0f) at -= length * Mathf.Floor(at / length);
            at = Mathf.Clamp(at, 0f, length);
            int lo = 0, hi = n - 1;
            while (lo < hi)
            {
                int mid = (lo + hi + 1) / 2;
                if (s[mid] <= at) lo = mid; else hi = mid - 1;
            }
            lo = Mathf.Min(lo, n - 2);
            float seg = s[lo + 1] - s[lo];
            return Vector3.Lerp(pts[lo], pts[lo + 1], Mathf.Clamp01((at - s[lo]) / Mathf.Max(seg, 1e-4f)));
        }

        /// <summary>The lane metre of the path point closest to p.</summary>
        public float Project(Vector3 p)
        {
            float best = float.MaxValue, at = 0f;
            for (int i = 0; i + 1 < pts.Length; i++)
            {
                var d = pts[i + 1] - pts[i];
                float l2 = d.sqrMagnitude;
                float u = l2 > 1e-9f ? Mathf.Clamp01(Vector3.Dot(p - pts[i], d) / l2) : 0f;
                float dist = (pts[i] + d * u - p).sqrMagnitude;
                if (dist < best) { best = dist; at = s[i] + (s[i + 1] - s[i]) * u; }
            }
            return at;
        }
    }

    public static class VDRail
    {
        static readonly CultureInfo CI = CultureInfo.InvariantCulture;
        /// <summary>The shader's limits: the binary search runs 9 steps, the stop loop 6.</summary>
        public const int MaxPoints = 512, MaxStops = 6;
        /// <summary>An arc is cut into chords that turn at most this much (degrees) and are at most MaxChord long.</summary>
        public const float ArcStep = 3f, MaxChord = 4f;
        /// <summary>The swing in a turn (VertexDrive.cginc railSwing): the curvature is read over the stretch of path that
        /// ends at the front bogie and reaches back twice (half wheelbase + SwingResponse seconds of travel); the angle
        /// approaches SwingMax radians softly.</summary>
        public const float SwingResponse = 0.7f, SwingMax = 0.26f;

        /// <summary>How far a carriage swings out (radians, + to the left of its heading) with its middle at lane metre s,
        /// its bogies halfWheelbase before and behind it, at speed v (m/s), for the lane's swing (0..1). The CPU twin of
        /// the shader's railSwing: keep both in step.</summary>
        public static float Swing(VDRailPath path, bool closed, float s, float halfWheelbase, float v, float swing)
        {
            float L = path.length;
            if (L <= 0f || path.pts.Length < 2) return 0f;
            float d = halfWheelbase + v * SwingResponse, c = s + halfWheelbase - d;
            float s0 = c - d, s2 = c + d;
            if (closed) { c -= L * Mathf.Floor(c / L); s0 -= L * Mathf.Floor(s0 / L); s2 -= L * Mathf.Floor(s2 / L); }
            Vector3 q0 = path.Point(Mathf.Clamp(s0, 0f, L)), q1 = path.Point(Mathf.Clamp(c, 0f, L)), q2 = path.Point(Mathf.Clamp(s2, 0f, L));
            var chord = q2 - q0;
            float hc = Mathf.Max(0.5f * chord.magnitude, 0.1f);
            var side = Vector3.Cross(Vector3.up, chord + new Vector3(0f, 0f, 1e-5f)).normalized;
            float kappa = 2f * Vector3.Dot(q1 - (q0 + q2) * 0.5f, side) / (hc * hc);
            return SwingMax * (float)System.Math.Tanh(v * v * kappa / (9.81f * SwingMax)) * swing;
        }

        sealed class Cache { public int hash; public VDRailPath path; }
        static readonly ConditionalWeakTable<VDLane, Cache> Paths = new ConditionalWeakTable<VDLane, Cache>();

        static int Hash(VDLane l)
        {
            unchecked
            {
                int h = 17 + l.points.Count * 31 + (l.closed ? 7 : 0);
                h = h * 31 + l.cornerRadius.GetHashCode();
                h = h * 31 + l.speed.GetHashCode();
                h = h * 31 + l.b.z.GetHashCode();
                foreach (var p in l.points) h = h * 31 + p.GetHashCode();
                foreach (float r in l.radii) h = h * 31 + r.GetHashCode();
                foreach (var st in l.stops) h = (h * 31 + st.at.GetHashCode()) * 31 + st.dwell.GetHashCode();
                return h;
            }
        }

        /// <summary>The lane's dense path with its stops (cached until the lane changes).</summary>
        public static VDRailPath Path(VDLane lane)
        {
            int hash = Hash(lane);
            var c = Paths.GetOrCreateValue(lane);
            if (c.path != null && c.hash == hash) return c.path;
            c.path = Build(lane);
            c.hash = hash;
            return c.path;
        }

        /// <summary>The rounded path through control points: every corner an arc of its radius in the plane of its two
        /// legs. The tangent length of an arc is capped at half its shorter leg (a first or last leg of an open path may
        /// be used whole), which shrinks the radius where the legs are short.</summary>
        public static List<Vector3> Densify(IList<Vector3> cp, Func<int, float> radius, bool closed, float arcStep = ArcStep, float maxChord = MaxChord)
        {
            var o = new List<Vector3>();
            int n = cp.Count;
            if (n == 0) return o;
            if (n == 1) { o.Add(cp[0]); return o; }
            if (closed && n < 3) closed = false;
            int first = closed ? 0 : 1, last = closed ? n - 1 : n - 2;
            if (!closed) o.Add(cp[0]);
            for (int i = first; i <= last; i++)
            {
                var p0 = cp[(i - 1 + n) % n]; var p1 = cp[i]; var p2 = cp[(i + 1) % n];
                var e1 = p1 - p0; var e2 = p2 - p1;
                float l1 = e1.magnitude, l2 = e2.magnitude;
                if (l1 < 1e-4f || l2 < 1e-4f) { o.Add(p1); continue; }
                var d1 = e1 / l1; var d2 = e2 / l2;
                float cos = Mathf.Clamp(Vector3.Dot(d1, d2), -1f, 1f);
                float theta = Mathf.Acos(cos);
                float r = radius(i);
                if (theta < 1e-3f || r <= 0f || theta > 3.1f) { o.Add(p1); continue; }
                float tan = Mathf.Tan(theta * 0.5f);
                float cap1 = !closed && i == 1 ? l1 : l1 * 0.5f, cap2 = !closed && i == n - 2 ? l2 : l2 * 0.5f;
                float t = Mathf.Min(r * tan, Mathf.Min(cap1, cap2) * 0.999f);
                r = t / tan;
                var a = p1 - d1 * t;
                var bis = (d2 - d1).normalized;                               // from the corner toward the arc's centre
                var centre = p1 + bis * (r / Mathf.Cos(theta * 0.5f));
                var u = (a - centre) / r;
                int steps = Mathf.Max(2, Mathf.CeilToInt(Mathf.Max(theta * Mathf.Rad2Deg / arcStep, theta * r / maxChord)));
                for (int k = 0; k <= steps; k++)
                {
                    float al = theta * k / steps;
                    o.Add(centre + (u * Mathf.Cos(al) + d1 * Mathf.Sin(al)) * r);
                }
            }
            if (closed) o.Add(o[0]); else o.Add(cp[n - 1]);
            // drop points that sit on their neighbour (an arc ending where the next begins)
            for (int i = o.Count - 1; i > 0; i--) if ((o[i] - o[i - 1]).sqrMagnitude < 1e-6f && !(closed && i == o.Count - 1 && o.Count <= 3)) o.RemoveAt(i);
            if (closed && o.Count > 1 && (o[o.Count - 1] - o[0]).sqrMagnitude > 1e-8f) o.Add(o[0]);
            return o;
        }

        static VDRailPath Build(VDLane lane)
        {
            var path = new VDRailPath { closed = lane.closed && lane.points.Count >= 3, ramp = Mathf.Max(lane.RailStopRamp, 0.5f) };
            float step = ArcStep;
            List<Vector3> dense;
            do
            {
                dense = Densify(lane.points, lane.CornerRadius, path.closed, step, MaxChord * step / ArcStep);
                step *= 1.5f;
            } while (dense.Count > MaxPoints && step < 40f);
            if (dense.Count > MaxPoints)
            {
                path.warning = string.Format(CI, "{0} path points, the shader reads {1}: the rest of the path is cut off", dense.Count, MaxPoints);
                dense.RemoveRange(MaxPoints, dense.Count - MaxPoints);
            }
            else if (step > ArcStep * 1.5f + 1e-3f) path.warning = string.Format(CI, "arcs cut coarser ({0:F1} degrees per chord) to fit {1} path points", step / 1.5f, MaxPoints);
            path.pts = dense.ToArray();
            path.s = new float[dense.Count];
            for (int i = 1; i < dense.Count; i++) path.s[i] = path.s[i - 1] + (dense[i] - dense[i - 1]).magnitude;
            path.length = dense.Count > 0 ? path.s[dense.Count - 1] : 0f;
            // the stops in path order
            var order = new List<(float s, int i)>();
            for (int i = 0; i < lane.stops.Count; i++) order.Add((path.Project(lane.stops[i].at), i));
            order.Sort((x, y) => x.s.CompareTo(y.s));
            if (order.Count > MaxStops)
            {
                path.warning += (path.warning.Length > 0 ? "; " : "") + string.Format(CI, "{0} stops, the shader plays {1}", order.Count, MaxStops);
                order.RemoveRange(MaxStops, order.Count - MaxStops);
            }
            int ns = order.Count;
            path.stopS = new float[ns]; path.stopDelay = new float[ns]; path.stopBefore = new float[ns]; path.stopIndex = new int[ns];
            float before = 0f;
            for (int k = 0; k < ns; k++)
            {
                path.stopS[k] = order[k].s;
                path.stopDelay[k] = Mathf.Max(lane.stops[order[k].i].dwell, 0f) + path.ramp;
                path.stopBefore[k] = before;
                path.stopIndex[k] = order[k].i;
                before += path.stopDelay[k];
            }
            return path;
        }

        /// <summary>The lane data texels of a path: the stops (lane metre, delay, delay before, 0), then the points
        /// (x, y, z, metres along the path).</summary>
        public static List<Vector4> Texels(VDRailPath p)
        {
            var t = new List<Vector4>(p.stopS.Length + p.pts.Length);
            for (int k = 0; k < p.stopS.Length; k++) t.Add(new Vector4(p.stopS[k], p.stopDelay[k], p.stopBefore[k], 0f));
            for (int i = 0; i < p.pts.Length; i++) t.Add(new Vector4(p.pts[i].x, p.pts[i].y, p.pts[i].z, p.s[i]));
            return t;
        }

        /// <summary>Seconds a train needs for the whole path at the lane's speed, stops included.</summary>
        public static float RunTime(VDLane lane)
        {
            var p = Path(lane);
            return p.length / Mathf.Max(Mathf.Abs(lane.speed), 0.01f) + p.TotalDelay;
        }

        /// <summary>The longest train of the lane (front of the first carriage to the rear of the last), from its cars'
        /// offsets and a carriage length.</summary>
        public static float TrainLength(VDLane lane, float carriage = 10f)
        {
            float o = 0f;
            foreach (var c in lane.cars) o = Mathf.Max(o, c.offset);
            return o + carriage;
        }

        /// <summary>The whole seconds per lap, at least `min`, that divide the clock period (so the snapped clock rate is
        /// the nominal one and the train runs at its speed); `min` rounded up when there is none.</summary>
        public static float NiceLap(float min)
        {
            for (int n = Mathf.FloorToInt(VDMotion.ClockPeriod / Mathf.Max(min, 1f)); n >= 1; n--)
            {
                float lap = VDMotion.ClockPeriod / n;
                if (Mathf.Abs(lap - Mathf.Round(lap)) < 1e-3f && lap >= min) return Mathf.Round(lap);
            }
            return Mathf.Ceil(min);
        }

        /// <summary>Sets the lane's lap period from its path, speed and stops. Open rails: the run, the train's own length
        /// and `hidden` seconds out of sight, rounded up to a period that divides the clock's. Closed rails: a whole
        /// number of seconds close to the run, and the speed changed so that run plus stops is exactly the period (the
        /// train comes round without a seam).</summary>
        public static string FitLap(VDLane lane, float hidden = 8f)
        {
            var p = Path(lane);
            if (p.length < 1f) return lane.name + ": no path";
            float v = Mathf.Max(Mathf.Abs(lane.speed), 0.5f);
            float delay = p.TotalDelay;
            if (p.closed)
            {
                float lap = NiceLap(p.length / v + delay - 0.5f);
                if (lap - delay < 1f) lap = Mathf.Ceil(delay + p.length / v);
                lane.lapPeriod = lap;
                lane.speed = p.length / (lap - delay);
                if (lane.baseSpeed <= 0f) lane.baseSpeed = lane.speed;
                return string.Format(CI, "{0}: circuit of {1:F0} m, {2} stops, lap {3:F0} s at {4:F2} m/s", lane.name, p.length, p.stopS.Length, lap, lane.speed);
            }
            float need = p.length / v + delay + TrainLength(lane) / v + Mathf.Max(hidden, 0f);
            lane.lapPeriod = NiceLap(need);
            return string.Format(CI, "{0}: {1:F0} m, {2} stops, run {3:F0} s, lap {4:F0} s ({5:F0} s hidden)", lane.name, p.length, p.stopS.Length,
                p.length / v + delay, lane.lapPeriod, lane.lapPeriod - p.length / v - delay);
        }

        /// <summary>The path as text for tools: "n points, L m" then x,y,z,s per line; stops as "stop s delay".</summary>
        public static string Dump(VDLane lane)
        {
            var p = Path(lane);
            var sb = new StringBuilder();
            sb.AppendFormat(CI, "{0}: {1} points, {2:F3} m{3}, {4} stops{5}\n", lane.name, p.pts.Length, p.length, p.closed ? ", closed" : "", p.stopS.Length,
                p.warning.Length > 0 ? " - " + p.warning : "");
            for (int k = 0; k < p.stopS.Length; k++) sb.AppendFormat(CI, "stop {0:F3} {1:F2}\n", p.stopS[k], p.stopDelay[k]);
            for (int i = 0; i < p.pts.Length; i++) sb.AppendFormat(CI, "{0:F4},{1:F4},{2:F4},{3:F4}\n", p.pts[i].x, p.pts[i].y, p.pts[i].z, p.s[i]);
            return sb.ToString();
        }
    }
}
