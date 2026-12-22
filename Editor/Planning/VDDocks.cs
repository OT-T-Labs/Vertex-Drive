// MIT License - Copyright (c) 2026 Cyrus Otter - see LICENSE.md
//
// The landing-approach planner. A dock lane's car arrives along a straight line from its far end to the spot above its
// bay, settles, stands parked, lifts off while turning toward the way out and leaves along the same line (VertexDrive.cginc
// type 4). PlanApproaches finds that line for each dock: every heading (headingStep) and climb angle tried from above the
// bay, the car's envelope box-cast through the obstacle meshes (VDObstacles), the lift-and-turn toward that heading swept,
// a margin kept from every other lane of the network and its companions, the far end's height kept in a band. Of the clear
// candidates it takes one whose far end is out of sight (beyond keepAwayRadius of the watch point, or below hideBelowY, a
// fog layer) when there is one, then the widest lane margin, then the longest path. Approach and away times follow from
// the path length and the cruise speed; the period grows when the visit no longer fits.
// BackOffBays moves a bay (or a parked car) along its parked heading, by the smallest shift that clears the car's body of
// the pad's fixtures (a lamp head over the bay's front, a parapet behind it) in the descent, parked and lift-and-turn boxes.

using System;
using System.Collections.Generic;
using System.Globalization;
using System.Text;
using UnityEngine;

namespace OTTLabs.VertexDrive
{
    public static class VDDocks
    {
        static readonly CultureInfo CI = CultureInfo.InvariantCulture;
        const float NearBay = 15f;            // the last metres before a bay are left out of the lane-margin test (pads hold several bays)

        struct Seg { public Vector3 a, b; }

        // closest distance between segments p0-p1 and q0-q1
        static float SegDist(Vector3 p0, Vector3 p1, Vector3 q0, Vector3 q1)
        {
            Vector3 d1 = p1 - p0, d2 = q1 - q0, r = p0 - q0;
            float a = Vector3.Dot(d1, d1), e = Vector3.Dot(d2, d2), f = Vector3.Dot(d2, r);
            float s, t;
            if (a <= 1e-8f && e <= 1e-8f) return r.magnitude;
            if (a <= 1e-8f) { s = 0f; t = Mathf.Clamp01(f / e); }
            else
            {
                float c = Vector3.Dot(d1, r);
                if (e <= 1e-8f) { t = 0f; s = Mathf.Clamp01(-c / a); }
                else
                {
                    float b = Vector3.Dot(d1, d2), den = a * e - b * b;
                    s = den > 1e-8f ? Mathf.Clamp01((b * f - c * e) / den) : 0f;
                    t = (b * s + f) / e;
                    if (t < 0f) { t = 0f; s = Mathf.Clamp01(-c / a); }
                    else if (t > 1f) { t = 1f; s = Mathf.Clamp01((b - c) / a); }
                }
            }
            return ((p0 + d1 * s) - (q0 + d2 * t)).magnitude;
        }

        // every other lane's path as segments in `net`'s lane space: this network's lanes but `skip`, and the companions'
        static List<Seg> OtherPaths(VertexDriveNetwork net, HashSet<VDLane> skip)
        {
            var segs = new List<Seg>();
            var toNet = VDSceneTool.LaneMatrix(net).inverse;
            void AddNet(VertexDriveNetwork n, Matrix4x4 m)
            {
                foreach (var l in n.lanes)
                {
                    if (!l.enabled || skip.Contains(l)) continue;
                    if (l.type == VDLaneType.Hover && l.Amplitude.sqrMagnitude < 1e-6f) continue;   // parked cars stand on pads
                    var p = VDMotion.Path(l, 8f);
                    if (l.type == VDLaneType.Dock && p.Count >= 2)
                    {
                        // a dock's approach without its last metres before the bay, and no descent column
                        var far = m.MultiplyPoint3x4(p[0]); var abv = m.MultiplyPoint3x4(p[1]);
                        float len = (abv - far).magnitude;
                        if (len > NearBay) segs.Add(new Seg { a = far, b = far + (abv - far) * ((len - NearBay) / len) });
                        continue;
                    }
                    for (int i = 0; i + 1 < p.Count; i++) segs.Add(new Seg { a = m.MultiplyPoint3x4(p[i]), b = m.MultiplyPoint3x4(p[i + 1]) });
                }
            }
            AddNet(net, Matrix4x4.identity);
            foreach (var c in net.companions)
                if (c != null && c != net) AddNet(c, toNet * VDSceneTool.LaneMatrix(c));
            return segs;
        }

        static float Gap(Vector3 a, Vector3 b, List<Seg> segs, float cap)
        {
            float g = cap;
            foreach (var s in segs) { g = Mathf.Min(g, SegDist(a, b, s.a, s.b)); if (g <= 0f) break; }
            return g;
        }

        public struct Plan
        {
            public bool found;
            public Vector3 far;
            public float heading, climb, length, gap;
            public bool hidden;
        }

        /// <summary>The best approach for one dock (nothing is changed).</summary>
        static Plan Find(VertexDriveNetwork net, VDLane lane, VDObstacles obs, List<Seg> others)
        {
            var s = net.docks;
            var cs = net.clearance;
            var best = new Plan();
            float bestScore = float.MinValue;
            var above = lane.Bay + Vector3.up * lane.HoverHeight;
            float hy = (cs.above + cs.below) * 0.5f;
            var lift = Vector3.up * ((cs.above - cs.below) * 0.5f);
            var half = new Vector3(cs.halfWidth, hy, 0.5f);
            float step = Mathf.Clamp(s.headingStep, 2f, 90f);
            float minL = Mathf.Max(10f, s.length.x), maxL = Mathf.Max(minL, s.length.y);
            var body = VDValidation.LaneBody(lane, cs, net.vehicles);
            var climbs = s.climbs != null && s.climbs.Length > 0 ? s.climbs : new[] { 0f };
            for (float h = 0f; h < 360f - 1e-3f; h += step)
            {
                // the lift-and-turn toward this heading must be clear (it does not depend on the climb)
                if (!Clear(obs, VDValidation.LiftAndTurnBoxes(lane, body, cs, h * Mathf.Deg2Rad))) continue;
                foreach (float climb in climbs)
                {
                    float hr = h * Mathf.Deg2Rad, cr = Mathf.Clamp(climb, -80f, 80f) * Mathf.Deg2Rad;
                    var dir = new Vector3(Mathf.Sin(hr) * Mathf.Cos(cr), Mathf.Sin(cr), Mathf.Cos(hr) * Mathf.Cos(cr));
                    var rot = Quaternion.LookRotation(dir, Vector3.up);
                    var start = above + lift + dir * cs.halfLength;
                    float free = obs.FreeDistance(start, half, dir, rot, maxL + s.obstacleMargin);
                    float L = Mathf.Min(free + cs.halfLength - s.obstacleMargin, maxL);
                    // keep the far end's height in the band
                    float sy = dir.y;
                    if (sy > 1e-4f) L = Mathf.Min(L, (s.farAltitude.y - lane.HoverHeight) / sy);
                    else if (sy < -1e-4f) L = Mathf.Min(L, (s.farAltitude.x - lane.HoverHeight) / sy);
                    if (L < minL) continue;
                    var far = above + dir * L;
                    float rel = far.y - lane.Bay.y;
                    if (rel < s.farAltitude.x - 0.01f || rel > s.farAltitude.y + 0.01f) continue;
                    // the lane margin, without the last metres before the bay
                    var trimmed = above + dir * Mathf.Min(NearBay, L * 0.5f);
                    float gap = Gap(trimmed, far, others, 60f);
                    if (gap < s.laneMargin) continue;
                    // the end of the approach, where the nose turns to the parked heading
                    if (!Clear(obs, VDValidation.ApproachTurnBoxes(lane, far, body, cs))) continue;
                    bool hidden = (s.keepAwayRadius > 0f && (far - s.keepAwayPoint).magnitude >= s.keepAwayRadius) || far.y <= s.hideBelowY;
                    float score = (hidden ? 10000f : 0f) + Mathf.Min(gap, 40f) * 2f + L * 0.05f - Mathf.Abs(climb) * 0.1f;
                    if (score <= bestScore) continue;
                    bestScore = score;
                    best = new Plan { found = true, far = far, heading = h, climb = climb, length = L, gap = gap, hidden = hidden };
                }
            }
            return best;
        }

        static bool Clear(VDObstacles obs, IEnumerable<VDValidation.VDSweepBox> boxes)
        {
            foreach (var b in boxes) if (obs.Overlap(b.centre, b.half, b.rotation) > 0) return false;
            return true;
        }

        // the body boxes of a dock (approach turn, descent, lift and turn) or a parked car - all but the flying envelope - clear?
        static bool BodyClear(VDLane l, VDClearanceSettings cs, VertexDriveVehicleSet set, VDObstacles obs)
        {
            foreach (var b in VDValidation.Sweep(l, cs, set))
                if (b.phase != "path" && obs.Overlap(b.centre, b.half, b.rotation) > 0) return false;
            return true;
        }

        static bool Parked(VDLane l) => l.type == VDLaneType.Hover && l.Amplitude.sqrMagnitude < 1e-6f;

        /// <summary>Moves bays clear of the pads' fixtures: a dock whose descent onto the bay or lift-and-turn, or a parked
        /// car whose body overlaps the clearance obstacles, moves along its parked heading (back first, then forward) by the
        /// smallest shift in 5 cm steps up to maxShift that clears all its body boxes. Moved lanes are locked, so a
        /// re-import keeps them; lanes that do not clear stay where they are and are listed.</summary>
        public static string BackOffBays(VertexDriveNetwork net, List<VDLane> lanes, float maxShift, Action<float> progress = null)
        {
            var cs = net.clearance;
            var sb = new StringBuilder();
            var list = lanes.FindAll(l => l.type == VDLaneType.Dock || Parked(l));
            if (list.Count == 0) return "no docks or parked cars selected";
            int moved = 0, stuck = 0, clear = 0;
            using (var obs = VDObstacles.ForNetwork(net))
            {
                foreach (var m in obs.Missing) sb.AppendLine("obstacle root not found: " + m);
                for (int i = 0; i < list.Count; i++)
                {
                    progress?.Invoke((float)i / list.Count);
                    var l = list[i];
                    if (BodyClear(l, cs, net.vehicles, obs)) { clear++; continue; }
                    bool dock = l.type == VDLaneType.Dock;
                    float yaw = dock ? l.BayYaw : l.Yaw;
                    var fwd = new Vector3(Mathf.Sin(yaw), 0f, Mathf.Cos(yaw));
                    var origin = dock ? l.Bay : l.HoverCentre;
                    void Place(Vector3 p) { if (dock) l.Bay = p; else l.HoverCentre = p; }
                    float found = 0f;
                    bool ok = false;
                    int steps = Mathf.FloorToInt(Mathf.Max(maxShift, 0f) / 0.05f + 1e-3f);
                    for (int k = 1; k <= steps && !ok; k++)
                        foreach (float d in new[] { -0.05f * k, 0.05f * k })
                        {
                            Place(origin + fwd * d);
                            if (BodyClear(l, cs, net.vehicles, obs)) { found = d; ok = true; break; }
                        }
                    if (!ok)
                    {
                        Place(origin);
                        stuck++;
                        sb.AppendFormat(CI, "  {0}: not clear within {1:F2} m either way (move the bay or the fixture)\n", l.name, maxShift);
                        continue;
                    }
                    l.locked = true;
                    moved++;
                    sb.AppendFormat(CI, "  {0}: {1} {2:F2} m (locked)\n", l.name, found < 0f ? "back" : "forward", Mathf.Abs(found));
                }
            }
            return string.Format(CI, "{0} moved, {1} already clear, {2} not clearable\n", moved, clear, stuck) + sb;
        }

        /// <summary>Plans the approach of every dock lane in `docks` (lane space of the network): far end, approach and away
        /// times, the period when the visit no longer fits. Returns one line per dock.</summary>
        public static string PlanApproaches(VertexDriveNetwork net, List<VDLane> docks, Action<float> progress = null)
        {
            var sb = new StringBuilder();
            var list = docks.FindAll(l => l.type == VDLaneType.Dock);
            if (list.Count == 0) return "no dock lanes selected";
            var s = net.docks;
            int planned = 0, hiddenCount = 0;
            using (var obs = VDObstacles.ForNetwork(net))
            {
                foreach (var m in obs.Missing) sb.AppendLine("obstacle root not found: " + m);
                for (int i = 0; i < list.Count; i++)
                {
                    progress?.Invoke((float)i / list.Count);
                    var lane = list[i];
                    // other docks keep their (possibly just planned) paths
                    var others = OtherPaths(net, new HashSet<VDLane> { lane });
                    var p = Find(net, lane, obs, others);
                    if (!p.found)
                    {
                        sb.AppendFormat(CI, "  {0}: no clear approach (widen the length or height band, lower the lane margin, or move the bay)\n", lane.name);
                        continue;
                    }
                    lane.Far = p.far;
                    float t = Mathf.Clamp(2f * p.length / Mathf.Max(s.cruiseSpeed, 1f), 4f, 40f);
                    t = Mathf.Round(t * 100f) / 100f;
                    lane.dockTimes = new Vector4(t, lane.dockTimes.y, lane.dockTimes.z, t);
                    float visit = lane.dockTimes.x + lane.dockTimes.y + lane.speed + lane.dockTimes.z + lane.dockTimes.w;
                    string grew = "";
                    if (visit + s.minHidden > lane.lapPeriod)
                    {
                        float old = lane.lapPeriod;
                        lane.lapPeriod = Mathf.Ceil(visit + s.minHidden);
                        grew = string.Format(CI, ", period {0:F0} -> {1:F0} s", old, lane.lapPeriod);
                    }
                    planned++;
                    if (p.hidden) hiddenCount++;
                    var descent = VDValidation.DescentBox(lane, VDValidation.LaneBody(lane, net.clearance, net.vehicles), net.clearance);
                    if (obs.Overlap(descent.centre, descent.half, descent.rotation) > 0) grew += ", the descent onto the bay hits geometry (Back off bays)";
                    sb.AppendFormat(CI, "  {0}: heading {1:F0}, climb {2:F0}, {3:F0} m to ({4:F0}, {5:F0}, {6:F0}){7}, lane margin {8:F0} m, approach / away {9:F1} s{10}\n",
                        lane.name, p.heading, p.climb, p.length, p.far.x, p.far.y, p.far.z, p.hidden ? ", out of sight" : "", p.gap, t, grew);
                }
            }
            return string.Format(CI, "{0} of {1} docks planned ({2} far ends out of sight)\n", planned, list.Count, hiddenCount) + sb;
        }
    }
}
