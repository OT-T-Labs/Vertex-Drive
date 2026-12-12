// MIT License - Copyright (c) 2026 OT&T Labs - see LICENSE.md
//
// OTT Vertex Drive: the lanes, evaluated per vertex. Every vehicle has its lane A, B, C = (path type + 10 x lap period,
// speed, phase, seed) and S = its stops (VDBuild writes them) in the lane data texture _VDData, and each of its vertices
// carries the vehicle's index in uv1.x (vdLane reads the four back). Path types:
//   0 line   A = (x0, y0, z0, L)  B = (dx, dy, dz, weave)   wraps from L to 0, fades in / out over 150 m at the ends
//   2 street segment, as 0 without weave: both ends lie inside solids, the 10 m fade happens hidden there;
//            B.w = hidden start (cars stay collapsed until s > B.w)
//   1 loop   A = (cx, cz, half a, half b)  B = (corner r, angle, y, y wobble)   rounded rectangle, walked side by side;
//            negative speed runs clockwise; cars bank in the corners (S.x = the kind's bank scale)
//   3 hover  A = (cx, cy, cz, freq)  B = (ax, ay, az, yaw)   Lissajous drift, the nose follows the motion; without motion
//            (B.xyz = 0: parked cars, the showroom) the nose points along yaw (sin, 0, cos)
//   4 dock   A = (bay x, y, z, parked yaw)  B = (far end x, y, z, hover height)  C = (4 + 10 x period, parked s, phase, seed)
//            S = (approach, settle, lift and turn, away) s: one landing visit per period
//   5 rail   A = (first texel of the lane's path in the lane data, points, length, stops)  B = (fade in, fade out, stop
//            ramp s, swing)  C = (5 + 10 x period, speed, the train's phase, seed)  S = (metres behind the train's front,
//            half wheelbase, 1 = closed circuit, -). The path lies in the lane data behind the vehicle records (VDRail):
//            the stops (lane metre, delay, delay of the stops before it), then the points (x, y, z, metres along the
//            path). A carriage keeps two points on the path, half a wheelbase before and behind its middle: it follows
//            every curve and grade and swings out in a turn; no bob, no weave. Carriages of a train share the phase and
//            the stops, so the train keeps its length while it brakes, stands and pulls away. Open rails hide the train
//            before the start and past the end.
// CarFrame.park = 1 while a dock car stands parked: head lights, beams and thrusters off, tail lights dim.
// Signalled lanes (types 0 / 2 with a lap period P > 0, VDSignals): the lane repeats every P seconds (a whole number of
// signal cycles) and each car carries up to two stops S = (q1, d1, q2, d2): where it stands (lane coordinate) and for how
// long, simulated with a car-following model. The car's lane time runs slow by the integrated delay (stopDelay), so it
// brakes, stands and pulls away; a late car waits hidden at the lane's end until its next lap.
// The CPU twin is VDMotion.Frame (planner preview, validation): keep both in step.

#ifndef VERTEX_DRIVE_INCLUDED
#define VERTEX_DRIVE_INCLUDED

// speed ramp of a stop in seconds (brake / pull away); must match VDMotion.StopRamp (the planner's simulation)
#define TRAFFIC_STOP_RAMP 4.0

struct CarFrame { float3 p; float3 f; float3 u; float3 r; float fade; float spd; float brake; float park; };

// Integrated delay of one stop: the delay rate is a trapezoid (height min(1, d / w), ramps of w seconds) centred on the
// simulated stand [ta, ta + d], so the car stands still at its queue position for d - w seconds (short stops only slow
// down). rate = the delay rate now (speed = v (1 - rate)), brake = the rate while braking or standing (brake lights).
float stopDelayW(float tau, float ta, float d, float w, inout float rate, inout float brake)
{
    if (d <= 0.0) return 0.0;
    float p = min(1.0, d / w), lp = max(d - w, 0.0);
    float x = tau - (ta + min(d, w) * 0.5 - w);
    if (x <= 0.0) return 0.0;
    if (x < w) { rate += p * x / w; brake = max(brake, p * saturate(x / w * 3.0)); return p * x * x / (2.0 * w); }
    if (x < w + lp) { rate += p; brake = max(brake, p); return p * (x - w * 0.5); }
    float y = x - w - lp;
    if (y < w) { rate += p * (1.0 - y / w); return p * (w * 0.5 + lp + y - y * y / (2.0 * w)); }
    return d;
}

float stopDelay(float tau, float ta, float d, inout float rate, inout float brake)
{
    return stopDelayW(tau, ta, d, TRAFFIC_STOP_RAMP, rate, brake);
}

// Share of the vehicles shown (material property of both traffic shaders; a world can override it per renderer with a
// MaterialPropertyBlock). Every vehicle carries a density rank in uv4.w (VDBuild.Ranks: golden ratio steps per lane, so
// thinning stays even along each lane; kinds marked alwaysShown have 0).
float _TrafficDensity;

float trafficOn(float rank) { return rank < _TrafficDensity ? 1.0 : 0.0; }

// the shared traffic clock (2026-10-02): trafficTime, and every rate below snapped by trafficRate / trafficOmega
#include "VertexDriveClock.cginc"

// The lane data (2026-10-12): until then every vertex carried its vehicle's A, B, C and S (64 of its 112 bytes, the same
// values on all vertices of a car). Now VDMeshWriter writes each distinct record once into a float texture - 4 texels
// per vehicle (A, B, C, S) in rows of the texture's width, a multiple of 4 - stored in the mesh asset and bound to the
// renderer's materials as _VDData; a vertex keeps the record's index in uv1.x (full precision) and is 48 bytes. Point
// loads, no sampler: the values arrive bit for bit as written, so the motion is the same as before.
Texture2D<float4> _VDData;

void vdLane(float id, out float4 A, out float4 B, out float4 C, out float4 S)
{
    uint w, h;
    _VDData.GetDimensions(w, h);
    uint i = (uint)(id + 0.5) * 4u;
    int3 at = int3(i % w, i / w, 0);
    A = _VDData.Load(at);
    B = _VDData.Load(at + int3(1, 0, 0));
    C = _VDData.Load(at + int3(2, 0, 0));
    S = _VDData.Load(at + int3(3, 0, 0));
}

// one texel of the lane data by its number (w = the texture's width)
float4 vdLoad(uint w, float i)
{
    uint k = (uint)(i + 0.5);
    return _VDData.Load(int3(k % w, k / w, 0));
}

// the point of a rail path at lane metre s: `first` = the texel of its first point, n points (x, y, z, metres along the
// path), found by a binary search over the metres (9 steps: up to 512 points, VDRail.MaxPoints)
float3 railPoint(uint w, float first, float n, float s)
{
    float lo = 0.0, hi = n - 1.0;
    [unroll(9)] for (int k = 0; k < 9; k++)
    {
        float mid = floor((lo + hi + 1.0) * 0.5);
        if (vdLoad(w, first + mid).w <= s) lo = mid; else hi = mid - 1.0;
    }
    lo = min(lo, n - 2.0);
    float4 a = vdLoad(w, first + lo), b = vdLoad(w, first + lo + 1.0);
    return lerp(a.xyz, b.xyz, saturate((s - a.w) / max(b.w - a.w, 1e-4)));
}

// How far a carriage swings out in a turn (radians, + to the left of its heading): a hanging body's pendulum angle,
// tan = v^2 kappa / g, for the speed v it has and the path's sideways curvature kappa. A carriage hanging under its rail
// cannot follow a turn at once, so kappa is read over the stretch of path that ends at its front bogie and reaches back
// twice (the half wheelbase a + VD_SWING_RESPONSE seconds of travel): it begins to swing as the front bogie enters a
// turn, swings out fully once that stretch lies in the turn and back as it leaves it, and a short turn swings less than a
// long one. The angle approaches VD_SWING_MAX softly (no kink where it would be capped), times the lane's Swing.
// VDRail.Swing is the CPU twin (planner preview, clearance): keep both in step.
#define VD_SWING_RESPONSE 0.7
#define VD_SWING_MAX 0.26
float railSwing(uint w, float first, float n, float L, float closed, float s, float a, float v, float swing)
{
    float d = a + v * VD_SWING_RESPONSE, c = s + a - d;
    float s0 = c - d, s2 = c + d;
    if (closed > 0.5) { c -= L * floor(c / L); s0 -= L * floor(s0 / L); s2 -= L * floor(s2 / L); }
    float3 q0 = railPoint(w, first, n, clamp(s0, 0.0, L));
    float3 q1 = railPoint(w, first, n, clamp(c, 0.0, L));
    float3 q2 = railPoint(w, first, n, clamp(s2, 0.0, L));
    float3 chord = q2 - q0;
    float hc = max(0.5 * length(chord), 0.1);                                     // shorter where an open rail ends
    float3 side = normalize(cross(float3(0, 1, 0), chord + float3(0.0, 0.0, 1e-5)));
    float kappa = 2.0 * dot(q1 - (q0 + q2) * 0.5, side) / (hc * hc);             // sagitta of the stretch
    return VD_SWING_MAX * tanh(v * v * kappa / (9.81 * VD_SWING_MAX)) * swing;
}

CarFrame carFrame(float4 A, float4 B, float4 C, float4 S, float t)
{
    CarFrame o;
    float lap = floor(C.x / 10.0);                                            // signalled lanes: lap period (s)
    float type = C.x - lap * 10.0, spd = C.y, ph = C.z, seed = C.w;
    float3 f = float3(0, 0, 1), p = float3(0, 0, 0);
    float roll = 0.0;
    o.fade = 1.0; o.spd = abs(spd); o.brake = 0.0; o.park = 0.0;
    [branch] if (type > 4.5)
    {
        // 5 rail (README.md "Rails and trains"): the train's front is at sT along the path, this carriage S.x behind it
        uint dw, dh;
        _VDData.GetDimensions(dw, dh);
        float n = A.y, L = A.z, ns = A.w;
        float w = max(B.z, 0.5), sT, rate = 0.0;
        if (lap > 0.5)
        {
            float tau = frac(ph + t * trafficRate(1.0 / lap)) * lap, lost = 0.0;
            [unroll(6)] for (int k = 0; k < 6; k++)                               // VDRail.MaxStops
            {
                if (k < ns)
                {
                    float4 st = vdLoad(dw, A.x + k);
                    lost += stopDelayW(tau, st.x / spd + st.z, st.y, w, rate, o.brake);
                }
            }
            sT = spd * (tau - lost);
            o.spd = spd * saturate(1.0 - rate);
        }
        else sT = frac(ph + t * trafficRate(spd / L)) * L;
        float first = A.x + ns;
        float s = sT - S.x, a = S.y, closed = S.z;
        if (closed > 0.5) s -= L * floor(s / L);
        else o.fade = smoothstep(0.0, max(B.x, 0.01), s) * smoothstep(0.0, max(B.y, 0.01), L - s);   // hidden before the start, past the end
        float s1 = s + a, s2 = s - a;
        if (closed > 0.5) { s1 -= L * floor(s1 / L); s2 -= L * floor(s2 / L); }
        float3 p1 = railPoint(dw, first, n, clamp(s1, 0.0, L));
        float3 p2 = railPoint(dw, first, n, clamp(s2, 0.0, L));
        p = (p1 + p2) * 0.5;
        f = normalize(p1 - p2 + float3(0.0, 0.0, 1e-5));
        // it swings out like a pendulum by the speed it really has (none while it stands), eased in and out
        roll = railSwing(dw, first, n, L, closed, s, a, o.spd, B.w);
    }
    else if (type < 0.5 || (type > 1.5 && type < 2.5))
    {
        // 0 long line (fades over its last 150 m, far outside the view); 2 street segment (both ends inside towers:
        // a 10 m fade hidden in the solid, no drift so the car stays in its corridor)
        float street = type > 1.5 ? 1.0 : 0.0;
        float L = A.w;
        float s;
        if (lap > 0.5)
        {
            float tau = frac(ph + t * trafficRate(1.0 / lap)) * lap, rate = 0.0;
            float lost = stopDelay(tau, S.x / spd, S.y, rate, o.brake);
            lost += stopDelay(tau, S.z / spd + S.y, S.w, rate, o.brake);
            s = min(spd * (tau - lost), L);                                   // late cars wait hidden at the end
            o.spd = spd * saturate(1.0 - rate);
        }
        else s = frac(ph + t * trafficRate(spd / L)) * L;
        float3 d = B.xyz;
        float3 n = normalize(float3(-d.z, 0.0, d.x) + float3(1e-5, 0.0, 0.0));
        float w = 6.2831853 * (0.0012 + 0.0016 * frac(seed * 7.13));        // gentle lane drift
        float an = s * w + seed * 40.0;
        float weave = street > 0.5 ? 0.0 : B.w;
        float lat = weave * sin(an), dlat = weave * w * cos(an);
        p = A.xyz + d * s + n * lat;
        p.y += 0.35 * sin(t * trafficOmega(1.1) + seed * 31.0);               // hover bob
        f = normalize(d + n * dlat);
        roll = dlat * 3.0;                                                    // lean into the drift
        float fl = lerp(150.0, 10.0, street);
        float s0 = street > 0.5 ? B.w : 0.0;                                  // hidden start (street lanes)
        o.fade = smoothstep(s0, s0 + fl, s) * smoothstep(0.0, fl, L - s);
    }
    else if (type < 1.5)
    {
        float ha = A.z, hb = A.w, rc = max(B.x, 0.1), th = B.y;
        float P = 4.0 * (ha - rc) + 4.0 * (hb - rc) + 6.2831853 * rc;
        float s = frac(ph + t * trafficRate(abs(spd) / P)) * P;
        if (spd < 0.0) s = P - s;
        float2 q = float2(0, 0), tg = float2(1, 0);
        float onArc = 0.0, found = 0.0, rem = s, arcU = 0.0;
        [unroll] for (int k = 0; k < 4; k++)
        {
            float even = (k == 0 || k == 2) ? 1.0 : 0.0;
            float h1 = lerp(hb, ha, even) - rc, h2 = lerp(ha, hb, even);
            float seg = 2.0 * h1, arc = 1.5707963 * rc;
            float2 lq = float2(-h1 + rem, -h2), lt = float2(1, 0); float la = 0.0, lu = 0.0;
            if (rem >= seg)
            {
                float a2 = min(rem - seg, arc) / rc;
                lq = float2(h1 + rc * sin(a2), -h2 + rc - rc * cos(a2)); lt = float2(cos(a2), sin(a2)); la = 1.0;
                lu = a2 / 1.5707963;                                          // progress through the corner 0..1
            }
            float cs = k == 0 ? 1.0 : (k == 2 ? -1.0 : 0.0), sn = k == 1 ? 1.0 : (k == 3 ? -1.0 : 0.0);
            if (found < 0.5 && (rem < seg + arc || k == 3))
            {
                q = float2(cs * lq.x - sn * lq.y, sn * lq.x + cs * lq.y);
                tg = float2(cs * lt.x - sn * lt.y, sn * lt.x + cs * lt.y);
                onArc = la; arcU = lu; found = 1.0;
            }
            rem -= seg + arc;
        }
        // 2026-10-01 (user: "When traffic is doing turn when it starts to steer left it sort of flips into the start of the
        // curve. This is heavily noticeable on busses"): the bank snapped to its full angle (v^2 / (g r), up to 26 degrees
        // here) the moment a car entered a corner arc and dropped back at its end, and the yaw rate jumped from 0 to v / r.
        // Now the nose eases through the 90 degrees (smoothstep: no yaw rate at the arc's ends; it lags, then leads the
        // tangent by up to 8.7 degrees, a slight hover drift), and the bank swells in over the first 35 % of the arc and
        // out over the last 35 %. Heavy vehicles bank less: S.x = the generator's bank scale per kind on loop lanes (bus
        // 0.35, van 0.6, blimp -1 = none, the rest 1; 0 = an old mesh = 1). The same offset turns both directions: walked
        // backwards (clockwise) the eased angle mirrors, since smoothstep(1 - u) = 1 - smoothstep(u).
        float ease = onArc * (smoothstep(0.0, 1.0, arcU) - arcU) * 1.5707963;
        float ce = cos(ease), se = sin(ease);
        tg = float2(tg.x * ce - tg.y * se, tg.x * se + tg.y * ce);
        if (spd < 0.0) tg = -tg;
        float c = cos(th), sn2 = sin(th);
        p = float3(A.x + q.x * c - q.y * sn2, B.z + B.w * sin(t * trafficOmega(0.15) + seed * 9.0), A.y + q.x * sn2 + q.y * c);
        f = normalize(float3(tg.x * c - tg.y * sn2, 0.0, tg.x * sn2 + tg.y * c));
        float bankScale = S.x > 0.0 ? S.x : (S.x < 0.0 ? 0.0 : 1.0);         // the blimp writes -1: no bank
        float swell = smoothstep(0.0, 0.35, arcU) * (1.0 - smoothstep(0.65, 1.0, arcU));
        roll = onArc * swell * bankScale * clamp(spd * spd / (9.81 * rc), 0.0, 0.55) * sign(spd);
    }
    else if (type > 3.5)
    {
        // 4 dock (README.md "Landings"): one visit per period P = lap: in from the far end of the flight path B.xyz,
        // slowing down to hover B.w over the bay A.xyz, settle, stand parked for C.y seconds (nose along A.w, lights as parked),
        // lift off while turning toward the way out, away and speeding up; collapsed at the far end until the next visit.
        // S = (approach, settle, lift and turn, away) seconds
        // tau in real seconds: the visit plays at its own pace, the hidden gap absorbs the snapped period (1 / rate vs P,
        // a few seconds of a gap of 20..80 s)
        float rate = trafficRate(1.0 / lap);
        float tau = frac(ph + t * rate) / rate;
        float Tp = spd, Ta = S.x, Td = S.y, Tl = S.z, To = S.w;
        float3 bay = A.xyz, far = B.xyz, above = bay + float3(0.0, B.w, 0.0);
        float3 fIn = float3(sin(A.w), 0.0, cos(A.w));
        float3 dOut = far - above;
        float3 hOut = normalize(float3(dOut.x, 0.0, dOut.z) + float3(1e-5, 0.0, 0.0));
        float t1 = Ta, t2 = t1 + Td, t3 = t2 + Tp, t4 = t3 + Tl, t5 = t4 + To;
        o.spd = 0.0;
        if (tau < t1)
        {
            float s = tau / Ta, e = 1.0 - (1.0 - s) * (1.0 - s);                 // in, slowing down
            p = lerp(far, above, e);
            f = normalize(lerp(normalize(above - far), fIn, smoothstep(0.7, 1.0, s)));
            o.spd = 2.0 * (1.0 - s) * length(dOut) / Ta;
            o.fade = smoothstep(0.0, 0.06, s);
        }
        else if (tau < t2)
        {
            float s = (tau - t1) / Td;                                           // settle onto the bay
            p = lerp(above, bay, smoothstep(0.0, 1.0, s));
            f = fIn;
            o.park = smoothstep(0.85, 1.0, s);
        }
        else if (tau < t3)
        {
            p = bay; f = fIn; o.park = 1.0;                                      // parked
        }
        else if (tau < t4)
        {
            float s = (tau - t3) / Tl;                                           // lift off, turn toward the way out
            p = lerp(bay, above, smoothstep(0.0, 0.55, s));
            float a1 = atan2(hOut.x, hOut.z), da = a1 - A.w;
            da -= 6.2831853 * floor(da / 6.2831853 + 0.5);
            float a = A.w + da * smoothstep(0.35, 1.0, s);
            f = float3(sin(a), 0.0, cos(a));
            o.park = 1.0 - smoothstep(0.0, 0.25, s);
        }
        else if (tau < t5)
        {
            float s = (tau - t4) / To;                                           // away, speeding up
            p = lerp(above, far, s * s);
            f = normalize(dOut);
            o.spd = 2.0 * s * length(dOut) / To;
            o.fade = 1.0 - smoothstep(0.94, 1.0, s);
        }
        else
        {
            p = far; f = hOut; o.fade = 0.0;                                     // gone until the next visit
        }
    }
    else
    {
        // drones: three sways at A.w x (1, 1.37, 0.83) cycles per second, each snapped to the clock's period
        float3 fq = float3(trafficRate(A.w), trafficRate(A.w * 1.37), trafficRate(A.w * 0.83));
        float3 m = fq / max(A.w, 1e-6), ph3 = seed * float3(11.0, 7.0, 3.0) + ph * 6.2831853;
        float3 arg = 6.2831853 * fq * t + ph3;
        p = A.xyz + B.xyz * sin(arg);
        float3 vel = B.xyz * m * cos(arg);
        float vl = length(vel.xz);
        f = vl > 1e-3 ? float3(vel.x, 0.0, vel.z) / vl : float3(sin(B.w), 0.0, cos(B.w));
        f = normalize(f + float3(0.0, -0.12 * saturate(vl * 0.3), 0.0));      // drones lean into their motion
        o.spd = vl * A.w * 6.2831853;
    }
    float3 r = normalize(cross(float3(0, 1, 0), f));
    float3 u = cross(f, r);
    float cr = cos(roll), sr = sin(roll);
    o.p = p; o.f = f; o.r = r * cr + u * sr; o.u = u * cr - r * sr;
    return o;
}

float3 carPoint(CarFrame fr, float3 lp)
{
    return fr.p + (fr.r * lp.x + fr.u * lp.y + fr.f * lp.z) * fr.fade;
}

#endif
