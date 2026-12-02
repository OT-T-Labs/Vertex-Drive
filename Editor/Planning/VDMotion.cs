// MIT License - Copyright (c) 2026 OT&T Labs - see LICENSE.md
//
// The CPU twin of VertexDrive.cginc's carFrame: where a car is at time t, which way it points, how it banks, its fade,
// speed, brake and parked state. The planner draws its car preview with it and the validation samples lanes with it.
// Keep it in step with the shader (the same snapped rates of the shared clock, the same stop ramps).

using System;
using System.Collections.Generic;
using UnityEngine;

namespace OTTLabs.VertexDrive
{
    public struct VDFrame
    {
        public Vector3 p, f, u, r;
        public float fade, spd, brake, park;

        public Vector3 Point(Vector3 local) => p + (r * local.x + u * local.y + f * local.z) * fade;
    }

    public static class VDMotion
    {
        /// <summary>TRAFFIC_PERIOD of VertexDriveClock.cginc: every rate is snapped to whole cycles per period.</summary>
        public const float ClockPeriod = 2400f;
        /// <summary>TRAFFIC_STOP_RAMP of VertexDrive.cginc: braking and pulling away take this long (s).</summary>
        public const float StopRamp = 4f;

        public static float Rate(float r) => Mathf.Max((float)Math.Round(r * ClockPeriod, MidpointRounding.ToEven), 1f) / ClockPeriod;
        public static float Omega(float w) => 6.2831853f * Rate(w / 6.2831853f);
        static float Frac(float v) => v - Mathf.Floor(v);
        static float Smooth(float a, float b, float x) { float t = Mathf.Clamp01((x - a) / (b - a)); return t * t * (3f - 2f * t); }
        static float Sat(float x) => Mathf.Clamp01(x);

        /// <summary>Integrated delay of one stop (VertexDrive.cginc stopDelay).</summary>
        public static float StopDelay(float tau, float ta, float d, ref float rate, ref float brake) => StopDelay(tau, ta, d, StopRamp, ref rate, ref brake);

        /// <summary>The same with the ramp as a parameter (rail lanes: VertexDrive.cginc stopDelayW).</summary>
        public static float StopDelay(float tau, float ta, float d, float w, ref float rate, ref float brake)
        {
            if (d <= 0f) return 0f;
            float p = Mathf.Min(1f, d / w), lp = Mathf.Max(d - w, 0f);
            float x = tau - (ta + Mathf.Min(d, w) * 0.5f - w);
            if (x <= 0f) return 0f;
            if (x < w) { rate += p * x / w; brake = Mathf.Max(brake, p * Sat(x / w * 3f)); return p * x * x / (2f * w); }
            if (x < w + lp) { rate += p; brake = Mathf.Max(brake, p); return p * (x - w * 0.5f); }
            float y = x - w - lp;
            if (y < w) { rate += p * (1f - y / w); return p * (w * 0.5f + lp + y - y * y / (2f * w)); }
            return d;
        }

        /// <summary>The frame of a car with lane data A, B, C (type + 10 x lap, speed, phase, seed), S at time t.</summary>
        /// <param name="rail">Rail lanes (type 5): the lane's path (VDRail.Path) - the shader reads it from the lane data
        /// texture, where A.x points.</param>
        public static VDFrame Frame(Vector4 A, Vector4 B, Vector4 C, Vector4 S, float t, VDRailPath rail = null)
        {
            var o = new VDFrame();
            float lap = Mathf.Floor(C.x / 10f);
            float type = C.x - lap * 10f, spd = C.y, ph = C.z, seed = C.w;
            Vector3 f = Vector3.forward, p = Vector3.zero;
            float roll = 0f;
            o.fade = 1f; o.spd = Mathf.Abs(spd); o.brake = 0f; o.park = 0f;
            if (type > 4.5f)
            {
                // 5 rail: the train's front is at sT, this carriage S.x behind it, its bogies S.y before and behind its middle
                if (rail == null || rail.pts.Length < 2) { o.fade = 0f; }
                else
                {
                    float L = rail.length, w = Mathf.Max(B.z, 0.5f), sT, rate = 0f;
                    if (lap > 0.5f)
                    {
                        float tau = Frac(ph + t * Rate(1f / lap)) * lap, lost = 0f;
                        for (int k = 0; k < rail.stopS.Length && k < VDRail.MaxStops; k++)
                            lost += StopDelay(tau, rail.stopS[k] / spd + rail.stopBefore[k], rail.stopDelay[k], w, ref rate, ref o.brake);
                        sT = spd * (tau - lost);
                        o.spd = spd * Sat(1f - rate);
                    }
                    else sT = Frac(ph + t * Rate(spd / Mathf.Max(L, 1e-3f))) * L;
                    float s = sT - S.x, a = S.y;
                    bool closed = S.z > 0.5f;
                    if (closed) s -= L * Mathf.Floor(s / L);
                    else o.fade = Smooth(0f, Mathf.Max(B.x, 0.01f), s) * Smooth(0f, Mathf.Max(B.y, 0.01f), L - s);
                    float s1 = s + a, s2 = s - a;
                    if (closed) { s1 -= L * Mathf.Floor(s1 / L); s2 -= L * Mathf.Floor(s2 / L); }
                    var rp = new VDRailPath { pts = rail.pts, s = rail.s, length = L, closed = false };       // already wrapped: clamp only
                    var p1 = rp.Point(s1); var p2 = rp.Point(s2); var pm = rp.Point(s);
                    p = (p1 + p2) * 0.5f;
                    f = (p1 - p2 + new Vector3(0f, 0f, 1e-5f)).normalized;
                    var side = Vector3.Cross(Vector3.up, f).normalized;
                    float sag = Vector3.Dot(pm - p, side);
                    float kappa = 2f * sag / Mathf.Max(a * a, 0.01f);
                    roll = Mathf.Clamp(o.spd * o.spd * kappa / 9.81f, -0.3f, 0.3f) * B.w;
                }
            }
            else if (type < 0.5f || (type > 1.5f && type < 2.5f))
            {
                float street = type > 1.5f ? 1f : 0f;
                float L = A.w;
                float s;
                if (lap > 0.5f)
                {
                    float tau = Frac(ph + t * Rate(1f / lap)) * lap, rate = 0f;
                    float lost = StopDelay(tau, S.x / spd, S.y, ref rate, ref o.brake);
                    lost += StopDelay(tau, S.z / spd + S.y, S.w, ref rate, ref o.brake);
                    s = Mathf.Min(spd * (tau - lost), L);
                    o.spd = spd * Sat(1f - rate);
                }
                else s = Frac(ph + t * Rate(spd / Mathf.Max(L, 1e-3f))) * L;
                var d = new Vector3(B.x, B.y, B.z);
                var n = new Vector3(-d.z + 1e-5f, 0f, d.x).normalized;
                float w = 6.2831853f * (0.0012f + 0.0016f * Frac(seed * 7.13f));
                float an = s * w + seed * 40f;
                float weave = street > 0.5f ? 0f : B.w;
                float lat = weave * Mathf.Sin(an), dlat = weave * w * Mathf.Cos(an);
                p = new Vector3(A.x, A.y, A.z) + d * s + n * lat;
                p.y += 0.35f * Mathf.Sin(t * Omega(1.1f) + seed * 31f);
                f = (d + n * dlat).normalized;
                roll = dlat * 3f;
                float fl = Mathf.Lerp(150f, 10f, street);
                float s0 = street > 0.5f ? B.w : 0f;
                o.fade = Smooth(s0, s0 + fl, s) * Smooth(0f, fl, L - s);
            }
            else if (type < 1.5f)
            {
                float ha = A.z, hb = A.w, rc = Mathf.Max(B.x, 0.1f), th = B.y;
                float P = 4f * (ha - rc) + 4f * (hb - rc) + 6.2831853f * rc;
                float s = Frac(ph + t * Rate(Mathf.Abs(spd) / P)) * P;
                if (spd < 0f) s = P - s;
                LoopPoint(ha, hb, rc, s, out var q, out var tg, out float onArc, out float arcU);
                float ease = onArc * (Smooth(0f, 1f, arcU) - arcU) * 1.5707963f;
                float ce = Mathf.Cos(ease), se = Mathf.Sin(ease);
                tg = new Vector2(tg.x * ce - tg.y * se, tg.x * se + tg.y * ce);
                if (spd < 0f) tg = -tg;
                float c = Mathf.Cos(th), sn2 = Mathf.Sin(th);
                p = new Vector3(A.x + q.x * c - q.y * sn2, B.z + B.w * Mathf.Sin(t * Omega(0.15f) + seed * 9f), A.y + q.x * sn2 + q.y * c);
                f = new Vector3(tg.x * c - tg.y * sn2, 0f, tg.x * sn2 + tg.y * c).normalized;
                float bankScale = S.x > 0f ? S.x : (S.x < 0f ? 0f : 1f);
                float swell = Smooth(0f, 0.35f, arcU) * (1f - Smooth(0.65f, 1f, arcU));
                roll = onArc * swell * bankScale * Mathf.Clamp(spd * spd / (9.81f * rc), 0f, 0.55f) * Mathf.Sign(spd);
            }
            else if (type > 3.5f)
            {
                float rate = Rate(1f / Mathf.Max(lap, 1f));
                float tau = Frac(ph + t * rate) / rate;
                float Tp = spd, Ta = S.x, Td = S.y, Tl = S.z, To = S.w;
                var bay = new Vector3(A.x, A.y, A.z);
                var far = new Vector3(B.x, B.y, B.z);
                var above = bay + new Vector3(0f, B.w, 0f);
                var fIn = new Vector3(Mathf.Sin(A.w), 0f, Mathf.Cos(A.w));
                var dOut = far - above;
                var hOut = new Vector3(dOut.x + 1e-5f, 0f, dOut.z).normalized;
                float t1 = Ta, t2 = t1 + Td, t3 = t2 + Tp, t4 = t3 + Tl, t5 = t4 + To;
                o.spd = 0f;
                if (tau < t1)
                {
                    float s = tau / Ta, e = 1f - (1f - s) * (1f - s);
                    p = Vector3.Lerp(far, above, e);
                    f = Vector3.Lerp((above - far).normalized, fIn, Smooth(0.7f, 1f, s)).normalized;
                    o.spd = 2f * (1f - s) * dOut.magnitude / Ta;
                    o.fade = Smooth(0f, 0.06f, s);
                }
                else if (tau < t2)
                {
                    float s = (tau - t1) / Td;
                    p = Vector3.Lerp(above, bay, Smooth(0f, 1f, s));
                    f = fIn;
                    o.park = Smooth(0.85f, 1f, s);
                }
                else if (tau < t3) { p = bay; f = fIn; o.park = 1f; }
                else if (tau < t4)
                {
                    float s = (tau - t3) / Tl;
                    p = Vector3.Lerp(bay, above, Smooth(0f, 0.55f, s));
                    float a1 = Mathf.Atan2(hOut.x, hOut.z), da = a1 - A.w;
                    da -= 6.2831853f * Mathf.Floor(da / 6.2831853f + 0.5f);
                    float a = A.w + da * Smooth(0.35f, 1f, s);
                    f = new Vector3(Mathf.Sin(a), 0f, Mathf.Cos(a));
                    o.park = 1f - Smooth(0f, 0.25f, s);
                }
                else if (tau < t5)
                {
                    float s = (tau - t4) / To;
                    p = Vector3.Lerp(above, far, s * s);
                    f = dOut.normalized;
                    o.spd = 2f * s * dOut.magnitude / To;
                    o.fade = 1f - Smooth(0.94f, 1f, s);
                }
                else { p = far; f = hOut; o.fade = 0f; }
            }
            else
            {
                var fq = new Vector3(Rate(A.w), Rate(A.w * 1.37f), Rate(A.w * 0.83f));
                var m = fq / Mathf.Max(A.w, 1e-6f);
                var ph3 = seed * new Vector3(11f, 7f, 3f) + Vector3.one * (ph * 6.2831853f);
                var arg = new Vector3(6.2831853f * fq.x * t + ph3.x, 6.2831853f * fq.y * t + ph3.y, 6.2831853f * fq.z * t + ph3.z);
                p = new Vector3(A.x + B.x * Mathf.Sin(arg.x), A.y + B.y * Mathf.Sin(arg.y), A.z + B.z * Mathf.Sin(arg.z));
                var vel = new Vector3(B.x * m.x * Mathf.Cos(arg.x), B.y * m.y * Mathf.Cos(arg.y), B.z * m.z * Mathf.Cos(arg.z));
                float vl = new Vector2(vel.x, vel.z).magnitude;
                f = vl > 1e-3f ? new Vector3(vel.x, 0f, vel.z) / vl : new Vector3(Mathf.Sin(B.w), 0f, Mathf.Cos(B.w));
                f = (f + new Vector3(0f, -0.12f * Sat(vl * 0.3f), 0f)).normalized;
                o.spd = vl * A.w * 6.2831853f;
            }
            var r = Vector3.Cross(Vector3.up, f).normalized;
            if (r.sqrMagnitude < 0.5f) r = Vector3.right;
            var u = Vector3.Cross(f, r);
            float cr = Mathf.Cos(roll), sr = Mathf.Sin(roll);
            o.p = p; o.f = f; o.r = r * cr + u * sr; o.u = u * cr - r * sr;
            return o;
        }

        /// <summary>Point and tangent of a loop's rounded rectangle at arc length s (unrotated, centred), as the shader walks
        /// it: side k is the bottom side (straight + corner arc) turned by k x 90 degrees.</summary>
        public static void LoopPoint(float ha, float hb, float rc, float s, out Vector2 q, out Vector2 tg, out float onArc, out float arcU)
        {
            q = Vector2.zero; tg = new Vector2(1f, 0f); onArc = 0f; arcU = 0f;
            bool found = false;
            float rem = s;
            for (int k = 0; k < 4; k++)
            {
                bool even = k == 0 || k == 2;
                float h1 = (even ? ha : hb) - rc, h2 = even ? hb : ha;
                float seg = 2f * h1, arc = 1.5707963f * rc;
                var lq = new Vector2(-h1 + rem, -h2); var lt = new Vector2(1f, 0f); float la = 0f, lu = 0f;
                if (rem >= seg)
                {
                    float a2 = Mathf.Min(rem - seg, arc) / rc;
                    lq = new Vector2(h1 + rc * Mathf.Sin(a2), -h2 + rc - rc * Mathf.Cos(a2)); lt = new Vector2(Mathf.Cos(a2), Mathf.Sin(a2)); la = 1f;
                    lu = a2 / 1.5707963f;
                }
                float cs = k == 0 ? 1f : (k == 2 ? -1f : 0f), sn = k == 1 ? 1f : (k == 3 ? -1f : 0f);
                if (!found && (rem < seg + arc || k == 3))
                {
                    q = new Vector2(cs * lq.x - sn * lq.y, sn * lq.x + cs * lq.y);
                    tg = new Vector2(cs * lt.x - sn * lt.y, sn * lt.x + cs * lt.y);
                    onArc = la; arcU = lu; found = true;
                }
                rem -= seg + arc;
            }
        }

        /// <summary>The lane data (A, B, C, S) of a car on a lane - what the build writes into its vertices.</summary>
        public static void LaneData(VDLane lane, VDCar car, VertexDriveVehicleSet set, out Vector4 A, out Vector4 B, out Vector4 C, out Vector4 S)
        {
            A = lane.a; B = lane.b;
            C = new Vector4((int)lane.type + 10f * lane.lapPeriod, lane.speed, car.phase, car.seed);
            if (lane.type == VDLaneType.Rail)
            {
                // A.x = where the path stands in the lane data texture: the writer fills it in (VDMeshWriter.Fill)
                var rp = VDRail.Path(lane);
                A = new Vector4(0f, rp.pts.Length, rp.length, rp.stopS.Length);
                S = new Vector4(car.offset, lane.wheelbase * 0.5f, rp.closed ? 1f : 0f, 0f);
            }
            else if (lane.type == VDLaneType.Dock) S = lane.dockTimes;
            else if (lane.type == VDLaneType.Loop) S = new Vector4(set != null && set.kinds.Count > 0 ? set.Kind(car.kind).bankScale : 1f, 0f, 0f, 0f);
            else S = car.stops;
        }

        public static VDFrame CarFrame(VDLane lane, VDCar car, VertexDriveVehicleSet set, float t)
        {
            LaneData(lane, car, set, out var A, out var B, out var C, out var S);
            return Frame(A, B, C, S, t, lane.type == VDLaneType.Rail ? VDRail.Path(lane) : null);
        }

        /// <summary>The lane's path as a polyline (lines / streets: start to end; loops: the rounded rectangle, closed;
        /// hovers: the drift box's floor and the centre; docks: far end, above the bay, bay).</summary>
        public static List<Vector3> Path(VDLane lane, float step = 4f)
        {
            var pts = new List<Vector3>();
            switch (lane.type)
            {
                case VDLaneType.Line:
                case VDLaneType.Street:
                    pts.Add(lane.Start); pts.Add(lane.End);
                    break;
                case VDLaneType.Loop:
                {
                    float ha = lane.a.z, hb = lane.a.w, rc = Mathf.Max(lane.b.x, 0.1f), th = lane.b.y;
                    float P = 4f * (ha - rc) + 4f * (hb - rc) + 6.2831853f * rc;
                    int n = Mathf.Clamp(Mathf.CeilToInt(P / step), 16, 512);
                    float c = Mathf.Cos(th), sn = Mathf.Sin(th);
                    for (int i = 0; i <= n; i++)
                    {
                        LoopPoint(ha, hb, rc, Mathf.Min(P * i / n, P - 1e-3f), out var q, out _, out _, out _);
                        pts.Add(new Vector3(lane.a.x + q.x * c - q.y * sn, lane.b.z, lane.a.y + q.x * sn + q.y * c));
                    }
                    break;
                }
                case VDLaneType.Hover:
                {
                    var c = lane.HoverCentre; var a = lane.Amplitude;
                    if (a.sqrMagnitude < 1e-6f) { pts.Add(c); pts.Add(c + new Vector3(Mathf.Sin(lane.Yaw), 0f, Mathf.Cos(lane.Yaw)) * 3f); break; }
                    float y = c.y;
                    pts.Add(c + new Vector3(-a.x, 0, -a.z)); pts.Add(c + new Vector3(a.x, 0, -a.z));
                    pts.Add(c + new Vector3(a.x, 0, a.z)); pts.Add(c + new Vector3(-a.x, 0, a.z)); pts.Add(c + new Vector3(-a.x, 0, -a.z));
                    break;
                }
                case VDLaneType.Dock:
                    pts.Add(lane.Far); pts.Add(lane.Bay + Vector3.up * lane.HoverHeight); pts.Add(lane.Bay);
                    break;
                case VDLaneType.Rail:
                    pts.AddRange(VDRail.Path(lane).pts);
                    break;
            }
            return pts;
        }
    }
}
