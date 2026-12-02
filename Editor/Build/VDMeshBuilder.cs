// MIT License - Copyright (c) 2026 OT&T Labs - see LICENSE.md
//
// The mesh builder of OTT Vertex Drive (moved from the Cyrus Apartment's CityTrafficGenerator, 2026-10-11).
// Per vehicle (the lane data texture, VDMeshWriter): A / B = lane parameters, C = (path type + 10 x lap period, speed,
//   phase, seed), S = stops (q1, d1, q2, d2) on signalled lanes; loop lanes: x = the kind's bank scale; dock lanes: the
//   visit's timing. The builder still collects them per vertex (uv1 / uv2 / uv3 / uv5); the writer keeps one record per car.
// Per vertex:  colour = part colour (rgb) + emission (a)   uv0 = (part or glow kind, u, v, glow size; bodies: a model's
//   texture layer)
//   uv1.x = the vehicle's record in the lane data texture
//   uv4 = body: (vehicle kind, flags, 0, rank); glow: (facing +1 front -1 rear 0 omni, blink phase, beam length, rank)
//   rank = density rank (0..1): the shaders show a vehicle while rank < _TrafficDensity
//   normal = bodies: the smooth vertex normal in the vehicle's space (zero = flat shaded from derivatives);
//            glow: the light's anchor for beams (sweeping searchlights turn around it)
// Round parts are superellipsoid shells (Shell) with smooth normals; lit bands live in the shell surface (part bands between
// seam rings), so nothing coplanar can z-fight; details are flat boxes.

using System;
using System.Collections.Generic;
using System.IO;
using UnityEditor;
using UnityEngine;
using static OTTLabs.VertexDrive.VDParts;

namespace OTTLabs.VertexDrive
{
    /// <summary>Body part ids (uv0.x of submesh 0, shaded by the body shader), glow kinds (uv0.x of submesh 1, the glow
    /// shader) and the standard light colours.</summary>
    public static class VDParts
    {
    // body parts (uv0.x) - shaded in City Traffic.shader
    public const int Paint = 0, Glass = 1, Head = 2, Tail = 3, Under = 4, Thruster = 5, TaxiSign = 6, PoliceBar = 7,
              Amber = 8, Screen = 9, NavRed = 10, NavGreen = 11, Strobe = 12, Windows = 13, Trim = 14, Rotor = 15,
              EmergencyBar = 16;      // blinks by side in the vertex colour (ambulance red / white, fire red / amber)
    // glow kinds (uv0.x) - City Traffic Glow.shader
    public const int GHead = 0, GTail = 1, GOmni = 2, GNav = 3, GStrobe = 4, GPolice = 5, GBeam = 6, GSearch = 7, GThrust = 8;


    public static readonly Color HeadC = new Color(0.9f, 0.95f, 1.0f, 3.0f), TailC = new Color(1f, 0.07f, 0.04f, 2.6f),
                          ThrustC = new Color(0.3f, 0.8f, 1.0f, 2.4f), GlassC = new Color(0.012f, 0.015f, 0.018f, 0f),
                          TrimC = new Color(0.015f, 0.016f, 0.018f, 0f), AmberC = new Color(1f, 0.55f, 0.1f, 2.2f),
                          BeamC = new Color(0.75f, 0.88f, 1f, 0.22f);
    }

    /// <summary>Collects one mesh of vehicles: every vertex carries its car's lane data (A, B, C, S, K, Rank) so the vertex
    /// shader can move it. Bodies are built with Box / Shell / Hull / HullStrip (submesh 0), lights with Glow / Beam
    /// (submesh 1). Set the lane fields before building each car.</summary>
    public class VDMeshBuilder
    {
        public readonly List<Vector3> pos = new List<Vector3>(), nrm = new List<Vector3>();
        public readonly List<Color> col = new List<Color>();
        public readonly List<Vector4> uv0 = new List<Vector4>(), uv1 = new List<Vector4>(), uv2 = new List<Vector4>(),
                                      uv3 = new List<Vector4>(), uv4 = new List<Vector4>(), uv5 = new List<Vector4>();
        public readonly List<int> body = new List<int>(), glow = new List<int>();
        public Vector4 A, B, C, K, S;
        /// <summary>The paths of the rail lanes built so far, as lane data texels (VDRail.Texels): the writer appends them to
        /// the lane data and points every rail record's A.x at its path.</summary>
        public readonly List<List<Vector4>> Rails = new List<List<Vector4>>();
        readonly Dictionary<object, int> railIds = new Dictionary<object, int>();

        /// <summary>The number of a rail lane's path in this build (A.x of its cars until the writer replaces it).</summary>
        public int Rail(object lane, VDRailPath path)
        {
            if (railIds.TryGetValue(lane, out int id)) return id;
            Rails.Add(VDRail.Texels(path));
            return railIds[lane] = Rails.Count - 1;
        }
        public float Rank;
        public bool Parked;                     // BuildParked: head lights, beams and thrusters off, tail lights dim
        public readonly Dictionary<string, Color> Slots = new Dictionary<string, Color>();   // the colours a body derives from the car (paint, roof, glow, cargo, hull, tank ...)

        Color Tint(int part, Color c)
        {
            if (!Parked) return c;
            if (part == Head || part == Thruster) return new Color(c.r * 0.25f, c.g * 0.25f, c.b * 0.25f, 0f);
            if (part == Tail) return new Color(c.r, c.g, c.b, c.a * 0.3f);
            if (part == EmergencyBar) return new Color(c.r, c.g, c.b, 0f);
            return c;
        }

        int V(Vector3 p, Color c, Vector4 u0, Vector4 u4, Vector3 n)
        {
            u4.w = Rank;
            pos.Add(p); col.Add(c); uv0.Add(u0); uv1.Add(A); uv2.Add(B); uv3.Add(C); uv4.Add(u4); uv5.Add(S); nrm.Add(n);
            return pos.Count - 1;
        }

        void Tri(List<int> list, int a, int b, int c, Vector3 outward)
        {
            // Unity treats a triangle as front facing when cross(b - a, c - a) points at the viewer
            Vector3 n = Vector3.Cross(pos[b] - pos[a], pos[c] - pos[a]);
            if (Vector3.Dot(n, outward) >= 0f) { list.Add(a); list.Add(b); list.Add(c); }
            else { list.Add(a); list.Add(c); list.Add(b); }
        }

        // tapered box: bottom face full size, top face scaled (topX, topZ) and shifted along z (fraction of the length);
        // flat shaded (no vertex normals)
        public void Box(Vector3 c, Vector3 s, int part, Color color, float topX = 1f, float topZ = 1f, float shiftZ = 0f, bool screenUV = false)
        {
            color = Tint(part, color);
            float hx = s.x / 2, hy = s.y / 2, hz = s.z / 2, sz = shiftZ * s.z;
            var p = new Vector3[8];
            p[0] = c + new Vector3(-hx, -hy, -hz); p[1] = c + new Vector3(hx, -hy, -hz);
            p[2] = c + new Vector3(hx, -hy, hz);   p[3] = c + new Vector3(-hx, -hy, hz);
            p[4] = c + new Vector3(-hx * topX, hy, -hz * topZ + sz); p[5] = c + new Vector3(hx * topX, hy, -hz * topZ + sz);
            p[6] = c + new Vector3(hx * topX, hy, hz * topZ + sz);   p[7] = c + new Vector3(-hx * topX, hy, hz * topZ + sz);
            int i0 = pos.Count;
            for (int k = 0; k < 8; k++)
            {
                Vector2 uv = screenUV ? new Vector2((p[k].z - (c.z - hz)) / s.z, (p[k].y - (c.y - hy)) / s.y) : Vector2.zero;
                if (screenUV && c.x < 0) uv.x = 1f - uv.x;                          // both flanks read left to right
                V(p[k], color, new Vector4(part, uv.x, uv.y, 0), K, Vector3.zero);
            }
            int[][] faces = { new[] { 0, 1, 2, 3 }, new[] { 4, 5, 6, 7 }, new[] { 3, 2, 6, 7 }, new[] { 0, 1, 5, 4 }, new[] { 1, 2, 6, 5 }, new[] { 0, 3, 7, 4 } };
            foreach (var f in faces)
            {
                Vector3 fc = (p[f[0]] + p[f[1]] + p[f[2]] + p[f[3]]) / 4f;
                Vector3 outward = fc - c;
                Tri(body, i0 + f[0], i0 + f[1], i0 + f[2], outward);
                Tri(body, i0 + f[0], i0 + f[2], i0 + f[3], outward);
            }
        }

        static float SE(float v, float e) { return Mathf.Sign(v) * Mathf.Pow(Mathf.Abs(v), e); }

        // Superellipsoid shell (eps 1 = ellipsoid, 0.15 = a box with rounded edges) centred at c with half sizes h,
        // tapered toward the top like Box (topX, topZ, shiftZ), smooth shaded: every vertex carries the averaged
        // normal of its faces. `over(yFrac, omega)` may hand a quad another part / colour (yFrac -1..1 up the body,
        // omega = angle around y: 0 = +x side, pi/2 = +z front); `seams` = extra rings (y fractions) so those bands
        // get crisp edges. Vertices are shared inside a part and duplicated only along part seams.
        // alongZ (2026-10-06): the pole axis lies along z instead of y (tanks, pipes): h stays in vehicle space (x half
        // width, y half height, z half length), `over` then gets the z fraction (-1 rear .. 1 front) and omega
        // around z (0 = +x side, pi/2 = top); the taper runs along z.
        // hardCaps (2026-10-07, default for eps <= 0.15, the crisp boxes): the two cap fans use the pole normal and do
        // not pull the cap rings' normals, so a flat top stays flat - with the averaged normals the ring's tilt was
        // interpolated across the fan and drew a pyramid of creases on the ambulance's roof. The vertical edges stay
        // rounded; the cap ring is duplicated (one normal for the fan, one for the side bands).
        public void Shell(Vector3 c, Vector3 h, float eps, int part, Color color, int rings = 5, int segs = 12,
                          float topX = 1f, float topZ = 1f, float shiftZ = 0f,
                          Func<float, float, (int part, Color col)?> over = null, float[] seams = null, bool alongZ = false,
                          bool? hardCaps = null)
        {
            if (alongZ) h = new Vector3(h.x, h.z, h.y);
            bool hard = hardCaps ?? (eps <= 0.15f);
            Vector3 axis = alongZ ? Vector3.forward : Vector3.up;
            var ys = new List<float>();
            for (int j = 0; j <= rings; j++) ys.Add(Mathf.Clamp(SE(Mathf.Sin(-Mathf.PI / 2 + Mathf.PI * j / rings), eps), -1f, 1f));
            if (seams != null) foreach (float s in seams) ys.Add(Mathf.Clamp(s, -0.999f, 0.999f));
            ys.Sort();
            var yf = new List<float>();
            foreach (float y in ys) if (yf.Count == 0 || y - yf[yf.Count - 1] > 2e-3f) yf.Add(y);
            int nr = yf.Count;
            var gp = new Vector3[nr, segs]; var gn = new Vector3[nr, segs]; var pole = new bool[nr];
            for (int j = 0; j < nr; j++)
            {
                float y = yf[j];
                float rf = Mathf.Pow(Mathf.Max(1f - Mathf.Pow(Mathf.Abs(y), 2f / eps), 0f), eps / 2f);
                pole[j] = rf < 1e-4f;
                float t = (y + 1f) / 2f, tx = Mathf.Lerp(1f, topX, t), tz = Mathf.Lerp(1f, topZ, t), sz = shiftZ * 2f * h.z * t;
                for (int s = 0; s < segs; s++)
                {
                    float w = 2f * Mathf.PI * s / segs;
                    float x = rf * SE(Mathf.Cos(w), eps), z = rf * SE(Mathf.Sin(w), eps);
                    var lp = new Vector3(x * h.x * tx, y * h.y, z * h.z * tz + sz);
                    gp[j, s] = c + (alongZ ? new Vector3(lp.x, lp.z, lp.y) : lp);
                }
            }
            // averaged face normals (the taper is included this way); with hard caps the fans stay out of the average
            for (int j = 0; j < nr - 1; j++)
                for (int s = 0; s < segs; s++)
                {
                    if (hard && (pole[j] || pole[j + 1])) continue;
                    int s1 = (s + 1) % segs;
                    Vector3 fn = Vector3.Cross(gp[j + 1, s1] - gp[j, s], gp[j, s1] - gp[j + 1, s]);   // diagonals: fine for triangles too
                    Vector3 centre = (gp[j, s] + gp[j, s1] + gp[j + 1, s] + gp[j + 1, s1]) / 4f - c;
                    if (Vector3.Dot(fn, centre) < 0f) fn = -fn;
                    gn[j, s] += fn; gn[j, s1] += fn; gn[j + 1, s] += fn; gn[j + 1, s1] += fn;
                }
            for (int j = 0; j < nr; j++)
            {
                if (pole[j]) { Vector3 sum = Vector3.zero; for (int s = 0; s < segs; s++) sum += gn[j, s]; for (int s = 0; s < segs; s++) gn[j, s] = sum; }
                for (int s = 0; s < segs; s++) gn[j, s] = gn[j, s].sqrMagnitude > 1e-12f ? gn[j, s].normalized : axis * Mathf.Sign(yf[j]);
            }
            // vertices are shared inside one part AND colour; a band of another colour in the same part (the tanker's
            // red band, the ambulance's stripe) gets its own ring vertices, otherwise its colour would bleed into the
            // neighbouring faces as a gradient (2026-10-10, user: "the colour band on the tank")
            var cache = new Dictionary<(int, int, int, int, Color), int>();
            int Vtx(int j, int s, int prt, Color cl, int cap)            // cap: -1 / +1 = the fan's pole normal, 0 = smooth
            {
                int ss = pole[j] ? 0 : s;
                if (cache.TryGetValue((j, ss, prt, cap, cl), out int idx)) return idx;
                idx = V(gp[j, ss], Tint(prt, cl), new Vector4(prt, 0, 0, 0), K, cap != 0 ? axis * cap : gn[j, ss]);
                cache[(j, ss, prt, cap, cl)] = idx;
                return idx;
            }
            for (int j = 0; j < nr - 1; j++)
                for (int s = 0; s < segs; s++)
                {
                    int s1 = (s + 1) % segs;
                    float yc = (yf[j] + yf[j + 1]) / 2f, wc = 2f * Mathf.PI * (s + 0.5f) / segs;
                    int prt = part; Color cl = color;
                    var o = over != null ? over(yc, wc) : null;
                    if (o.HasValue) { prt = o.Value.part; cl = o.Value.col; }
                    int cap = hard && (pole[j] || pole[j + 1]) ? (pole[j] ? -1 : 1) : 0;
                    int a = Vtx(j, s, prt, cl, cap), b = Vtx(j, s1, prt, cl, cap), d = Vtx(j + 1, s, prt, cl, cap), e = Vtx(j + 1, s1, prt, cl, cap);
                    Vector3 outward = (gn[j, s] + gn[j, s1] + gn[j + 1, s] + gn[j + 1, s1]);
                    if (!pole[j]) Tri(body, a, b, e, outward);
                    if (!pole[j + 1]) Tri(body, a, e, d, outward);
                }
        }

        // ellipsoid hull along z (lathe), smooth shaded (analytic normals)
        public void Hull(Vector3 c, float length, float radius, int rings, int segs, Color color)
        {
            int i0 = pos.Count;
            float hl = length / 2f;
            for (int r = 0; r <= rings; r++)
            {
                float z = -hl + length * r / rings;
                float rr = radius * Mathf.Sqrt(Mathf.Max(0f, 1f - Mathf.Pow(z / hl, 2f)));
                for (int s = 0; s < segs; s++)
                {
                    float a = 2f * Mathf.PI * s / segs;
                    var p = new Vector3(Mathf.Cos(a) * rr, Mathf.Sin(a) * rr, z);
                    var n = new Vector3(p.x / (radius * radius), p.y / (radius * radius), p.z / (hl * hl)).normalized;
                    V(c + p, color, new Vector4(Paint, 0, 0, 0), K, n);
                }
            }
            for (int r = 0; r < rings; r++)
                for (int s = 0; s < segs; s++)
                {
                    int a = i0 + r * segs + s, b = i0 + r * segs + (s + 1) % segs, d = a + segs, e = b + segs;
                    Vector3 mid = (pos[a] + pos[e]) / 2f; Vector3 outward = mid - new Vector3(c.x, c.y, mid.z);
                    if (r == 0) outward = mid - c; if (r == rings - 1) outward = mid - c;
                    if (r > 0) Tri(body, a, b, e, outward);
                    if (r < rings - 1) Tri(body, a, e, d, outward);
                    if (r == 0) Tri(body, a, e, d, outward); else if (r == rings - 1) Tri(body, a, b, e, outward);
                }
        }

        // a screen strip wrapped onto the hull's flank: z from z0 to z1, angle a0..a1 around the hull axis (0 = the
        // flank's horizontal, + up), `lift` proud of the skin; uv u along z (both flanks read left to right), v up
        public void HullStrip(Vector3 c, float length, float radius, float z0, float z1, float a0, float a1, float lift,
                              int nz, int na, int part, Color color, float sx)
        {
            int i0 = pos.Count;
            float hl = length / 2f;
            for (int k = 0; k <= nz; k++)
                for (int m = 0; m <= na; m++)
                {
                    float z = Mathf.Lerp(z0, z1, k / (float)nz), a = Mathf.Lerp(a0, a1, m / (float)na);
                    float rr = radius * Mathf.Sqrt(Mathf.Max(0f, 1f - Mathf.Pow(z / hl, 2f))) + lift;
                    var p = new Vector3(Mathf.Cos(a) * rr * sx, Mathf.Sin(a) * rr, z);
                    var n = new Vector3(p.x / (radius * radius), p.y / (radius * radius), p.z / (hl * hl)).normalized;
                    float u = k / (float)nz; if (sx < 0f) u = 1f - u;
                    V(c + p, color, new Vector4(part, u, m / (float)na, 0), K, n);
                }
            for (int k = 0; k < nz; k++)
                for (int m = 0; m < na; m++)
                {
                    int a = i0 + k * (na + 1) + m, b = a + 1, d = a + na + 1, e = d + 1;
                    Vector3 outward = nrm[a] + nrm[e];
                    Tri(body, a, b, e, outward); Tri(body, a, e, d, outward);
                }
        }

        // light sprite: camera-facing quad around p (the shader expands it)
        public void Glow(Vector3 p, float size, int kind, Color color, float facing = 0f, float blink = 0f)
        {
            if (Parked && (kind == GHead || kind == GThrust)) return;
            if (Parked && kind == GTail) color.a *= 0.3f;
            int i0 = pos.Count;
            Vector2[] cs = { new Vector2(-1, -1), new Vector2(1, -1), new Vector2(1, 1), new Vector2(-1, 1) };
            foreach (var cc in cs) V(p, color, new Vector4(kind, cc.x, cc.y, size), new Vector4(facing, blink, 0, 0), p);
            glow.Add(i0); glow.Add(i0 + 1); glow.Add(i0 + 2); glow.Add(i0); glow.Add(i0 + 2); glow.Add(i0 + 3);
        }

        // A model body (VertexDriveVehicleModel, e.g. pulled back from Blender): vertices with their parts, colours
        // (recoloured per car unless fixed), normals (zero = flat) and texture coordinates (u, v, layer in uv0.yzw: the
        // package's own body shader ignores them), the triangles, and the light sprites (recoloured
        // like the body: a light in the glow colour takes the car's); head-light beams and the underglow (the Under
        // part and the lights marked underglow) follow the flags; an off-duty emergency bar goes dark with its sprites.
        public void Custom(VertexDriveVehicleModel m, Func<Color, Color> recolour, int flags, bool call)
        {
            int i0 = pos.Count, n = m.vertices.Length;
            bool hasBar = false, glowOn = (flags & 1) != 0, drop = false, hasUv = m.uvs != null && m.uvs.Length == n;
            for (int i = 0; i < n; i++)
            {
                if (m.parts[i] == EmergencyBar) hasBar = true;
                if (m.parts[i] == Under && !glowOn) drop = true;
            }
            int[] map = drop ? new int[n] : null;
            for (int i = 0; i < n; i++)
            {
                int part = m.parts[i];
                if (drop)
                {
                    if (part == Under) { map[i] = -1; continue; }
                    map[i] = pos.Count;
                }
                var c = m.colors[i];
                bool keep = m.fixedColors != null && i < m.fixedColors.Length && m.fixedColors[i];   // recoloured in Blender: stays as modelled
                if (!keep) c = recolour(c);
                if (part == EmergencyBar && !call) c.a = 0f;
                Vector3 t = hasUv ? m.uvs[i] : Vector3.zero;
                V(m.vertices[i], Tint(part, c), new Vector4(part, t.x, t.y, t.z), K, m.normals[i]);
            }
            if (!drop) for (int k = 0; k < m.triangles.Length; k++) body.Add(i0 + m.triangles[k]);
            else
                for (int k = 0; k + 2 < m.triangles.Length; k += 3)
                {
                    int a = map[m.triangles[k]], b = map[m.triangles[k + 1]], d = map[m.triangles[k + 2]];
                    if (a < 0 || b < 0 || d < 0) continue;
                    body.Add(a); body.Add(b); body.Add(d);
                }
            if (m.lights == null) return;
            foreach (var l in m.lights)
            {
                if (l.kind == GPolice && hasBar && !call) continue;
                if (l.underglow && !glowOn) continue;
                Glow(l.position, l.size, l.kind, recolour(l.color), l.facing, l.phase);
                if (l.kind == GHead && (flags & 2) != 0)
                    Beam(l.position + new Vector3(0, 0, 0.04f), new Vector3(0.04f * Mathf.Sign(l.position.x), -0.07f, 1f), 26f, 0.25f, 4.2f, GBeam, BeamC);
            }
        }

        // light beam: two crossed quads from the lamp along dir, w0 wide at the lamp, w1 at the end
        public void Beam(Vector3 o, Vector3 dir, float len, float w0, float w1, int kind, Color color, float blink = 0f)
        {
            if (Parked) return;
            dir.Normalize();
            Vector3 side = Vector3.Cross(Vector3.up, dir).normalized; if (side.sqrMagnitude < 0.5f) side = Vector3.right;
            Vector3 up = Vector3.Cross(dir, side).normalized;
            foreach (var ax in new[] { side, up })
            {
                int i0 = pos.Count;
                V(o - ax * w0, color, new Vector4(kind, -1, 0, 0), new Vector4(0, blink, len, 0), o);
                V(o + ax * w0, color, new Vector4(kind, 1, 0, 0), new Vector4(0, blink, len, 0), o);
                V(o + dir * len + ax * w1, color, new Vector4(kind, 1, 1, 0), new Vector4(0, blink, len, 0), o);
                V(o + dir * len - ax * w1, color, new Vector4(kind, -1, 1, 0), new Vector4(0, blink, len, 0), o);
                glow.Add(i0); glow.Add(i0 + 1); glow.Add(i0 + 2); glow.Add(i0); glow.Add(i0 + 2); glow.Add(i0 + 3);
            }
        }
    }

    /// <summary>Packs a builder into a mesh asset and its lane data texture (half precision where the values allow it) and
    /// checks channel ranges.</summary>
    public static class VDMeshWriter
    {
        // The vertex layout (2026-10-12: 112 -> 48 bytes per vertex; 2026-10-01: 136 -> 112). The lane data A / B / C / S is
        // the same on every vertex of a car and took 64 bytes of each: every distinct record is now written once into a
        // float texture (4 texels per vehicle, RGBAFloat, stored in the mesh asset, bound to the renderer's materials as
        // _VDData by VDLaneData.Bind; VertexDrive.cginc vdLane reads it back bit for bit) and a vertex keeps the record's
        // index in uv1.x (Float32: exact). Half precision for the normal (unit vectors, or a light's anchor within metres
        // of the vehicle's origin: under a millimetre per metre), the colour (rgb + emission up to 3), uv0 (part kind, u, v,
        // glow size) and uv4 (kind / facing, flags / blink phase, beam length, rank); full precision for the position
        // (vehicle space: details sit millimetres proud of a body). The shaders read every channel as float; the input
        // assembler converts. 16-bit indices when the vertex count allows it. The mesh stays readable: Player Settings'
        // vertex compression only applies to meshes that are not.
        [System.Runtime.InteropServices.StructLayout(System.Runtime.InteropServices.LayoutKind.Sequential)]
        public struct PackedVertex
        {
            public Vector3 pos;
            public ushort nx, ny, nz, nw;
            public ushort cr, cg, cb, ca;
            public ushort u0x, u0y, u0z, u0w;
            public float id;
            public ushort u4x, u4y, u4z, u4w;
        }

        static readonly UnityEngine.Rendering.VertexAttributeDescriptor[] PackedLayout =
        {
            new UnityEngine.Rendering.VertexAttributeDescriptor(UnityEngine.Rendering.VertexAttribute.Position, UnityEngine.Rendering.VertexAttributeFormat.Float32, 3),
            new UnityEngine.Rendering.VertexAttributeDescriptor(UnityEngine.Rendering.VertexAttribute.Normal, UnityEngine.Rendering.VertexAttributeFormat.Float16, 4),
            new UnityEngine.Rendering.VertexAttributeDescriptor(UnityEngine.Rendering.VertexAttribute.Color, UnityEngine.Rendering.VertexAttributeFormat.Float16, 4),
            new UnityEngine.Rendering.VertexAttributeDescriptor(UnityEngine.Rendering.VertexAttribute.TexCoord0, UnityEngine.Rendering.VertexAttributeFormat.Float16, 4),
            new UnityEngine.Rendering.VertexAttributeDescriptor(UnityEngine.Rendering.VertexAttribute.TexCoord1, UnityEngine.Rendering.VertexAttributeFormat.Float32, 1),
            new UnityEngine.Rendering.VertexAttributeDescriptor(UnityEngine.Rendering.VertexAttribute.TexCoord4, UnityEngine.Rendering.VertexAttributeFormat.Float16, 4),
        };

        /// <summary>The lane data texture's name: the mesh's name plus this.</summary>
        public const string DataSuffix = " Lanes";
        const int MaxWidth = 1024;              // texels per row (whole vehicles: a multiple of 4)

        static ushort H(float v) => Mathf.FloatToHalf(v);

        /// <summary>The distinct lane records of a builder (A, B, C, S per vehicle, in the order of first use) and each
        /// vertex's record index. Vehicles with identical lane data share a record: they draw on top of each other anyway.</summary>
        public static List<Vector4> Records(VDMeshBuilder b, out float[] ids)
        {
            var rec = new List<Vector4>();
            var index = new Dictionary<(Vector4, Vector4, Vector4, Vector4), int>();
            int n = b.pos.Count, last = -1;
            ids = new float[n];
            (Vector4, Vector4, Vector4, Vector4) lastKey = default;
            for (int i = 0; i < n; i++)
            {
                var key = (b.uv1[i], b.uv2[i], b.uv3[i], b.uv5[i]);
                if (last < 0 || !key.Equals(lastKey))          // a car's vertices follow each other: look up once per car
                {
                    if (!index.TryGetValue(key, out last))
                    {
                        last = rec.Count / 4;
                        index[key] = last;
                        rec.Add(key.Item1); rec.Add(key.Item2); rec.Add(key.Item3); rec.Add(key.Item4);
                    }
                    lastKey = key;
                }
                ids[i] = last;
            }
            return rec;
        }

        /// <summary>Rail lanes: appends every path's texels behind the vehicle records and writes the texel where a path
        /// starts into A.x of the records that ride it (type 5 in C.x; until here A.x held the path's number). The total
        /// is padded to whole records, so a texture row always holds whole records.</summary>
        public static void AppendRails(List<Vector4> rec, List<List<Vector4>> rails)
        {
            if (rails == null || rails.Count == 0) return;
            int records = rec.Count / 4;
            var first = new int[rails.Count];
            for (int i = 0; i < rails.Count; i++) { first[i] = rec.Count; rec.AddRange(rails[i]); }
            while (rec.Count % 4 != 0) rec.Add(Vector4.zero);
            for (int r = 0; r < records; r++)
            {
                var c = rec[r * 4 + 2];
                if (c.x - Mathf.Floor(c.x / 10f) * 10f < 4.5f) continue;
                var a = rec[r * 4];
                int id = Mathf.Clamp(Mathf.RoundToInt(a.x), 0, rails.Count - 1);
                a.x = first[id];
                rec[r * 4] = a;
            }
        }

        /// <summary>The lane data texture stored in a mesh asset, or null.</summary>
        public static Texture2D DataOf(Mesh mesh)
        {
            string path = mesh != null ? AssetDatabase.GetAssetPath(mesh) : null;
            if (string.IsNullOrEmpty(path)) return null;
            foreach (var o in AssetDatabase.LoadAllAssetsAtPath(path)) if (o is Texture2D t) return t;
            return null;
        }

        // the records into the mesh asset's texture (created as a sub-asset the first time, refilled in place after that so
        // the materials keep their reference)
        static Texture2D WriteData(Mesh mesh, List<Vector4> rec)
        {
            int texels = Mathf.Max(rec.Count, 4);
            int w = Mathf.Min(texels, MaxWidth), h = (texels + w - 1) / w;
            var tex = DataOf(mesh);
            bool create = tex == null;
            if (create) tex = new Texture2D(w, h, TextureFormat.RGBAFloat, false, true);
            else if (tex.width != w || tex.height != h || tex.format != TextureFormat.RGBAFloat || tex.mipmapCount != 1)
                tex.Reinitialize(w, h, TextureFormat.RGBAFloat, false);
            tex.name = mesh.name + DataSuffix;
            tex.filterMode = FilterMode.Point;
            tex.wrapMode = TextureWrapMode.Clamp;
            tex.anisoLevel = 0;
            var px = new float[w * h * 4];
            for (int i = 0; i < rec.Count; i++) { px[i * 4] = rec[i].x; px[i * 4 + 1] = rec[i].y; px[i * 4 + 2] = rec[i].z; px[i * 4 + 3] = rec[i].w; }
            tex.SetPixelData(px, 0);
            tex.Apply(false, false);
            if (create) AssetDatabase.AddObjectToAsset(tex, mesh);
            EditorUtility.SetDirty(tex);
            return tex;
        }

        // per channel of a built traffic mesh: min / max per component and the worst error a half would make, to check the
        // packed layout, and the lane records' ranges (MCP: VDMeshWriter ChannelRanges [meshPath])
        public static string ChannelRanges(string meshPath)
        {
            var m = AssetDatabase.LoadAssetAtPath<Mesh>(meshPath);
            if (m == null) return "no mesh at " + meshPath;
            var sb = new System.Text.StringBuilder();
            sb.AppendFormat("{0}: {1} verts, stride {2}, {3} indices\n", meshPath, m.vertexCount, m.GetVertexBufferStride(0), m.indexFormat);
            void Row(string name, List<Vector4> v)
            {
                if (v.Count == 0) { sb.AppendLine("  " + name + ": none"); return; }
                var lo = new Vector4(float.MaxValue, float.MaxValue, float.MaxValue, float.MaxValue); var hi = -lo; float err = 0f;
                foreach (var p in v)
                {
                    lo = Vector4.Min(lo, p); hi = Vector4.Max(hi, p);
                    for (int c = 0; c < 4; c++) err = Mathf.Max(err, Mathf.Abs(Mathf.HalfToFloat(Mathf.FloatToHalf(p[c])) - p[c]));
                }
                sb.AppendFormat(System.Globalization.CultureInfo.InvariantCulture, "  {0}: min ({1:G4}, {2:G4}, {3:G4}, {4:G4}) max ({5:G4}, {6:G4}, {7:G4}, {8:G4}) half error <= {9:G3}\n",
                    name, lo.x, lo.y, lo.z, lo.w, hi.x, hi.y, hi.z, hi.w, err);
            }
            var cols = new List<Color>(); m.GetColors(cols);
            Row("colour", cols.ConvertAll(c => new Vector4(c.r, c.g, c.b, c.a)));
            for (int ch = 0; ch < 6; ch++) { var l = new List<Vector4>(); m.GetUVs(ch, l); Row("uv" + ch, l); }
            var nrm = new List<Vector3>(); m.GetNormals(nrm);
            Row("normal", nrm.ConvertAll(n => new Vector4(n.x, n.y, n.z, 0f)));
            var tex = DataOf(m);
            if (tex == null) { sb.AppendLine("  lane data: no texture in the asset"); return sb.ToString(); }
            var px = tex.GetPixelData<Vector4>(0);
            var lanes = new[] { new List<Vector4>(), new List<Vector4>(), new List<Vector4>(), new List<Vector4>() };
            var ids = new List<Vector4>(); m.GetUVs(1, ids);
            int records = 0;
            foreach (var id in ids) records = Mathf.Max(records, Mathf.RoundToInt(id.x) + 1);
            for (int r = 0; r < records && r * 4 + 3 < px.Length; r++) for (int k = 0; k < 4; k++) lanes[k].Add(px[r * 4 + k]);
            sb.AppendFormat("  lane data: {0} records in {1} ({2} x {3} {4})\n", records, tex.name, tex.width, tex.height, tex.format);
            Row("  A", lanes[0]); Row("  B", lanes[1]); Row("  C", lanes[2]); Row("  S", lanes[3]);
            return sb.ToString();
        }

        static void WriteVertices(Mesh mesh, VDMeshBuilder b, float[] ids)
        {
            int n = b.pos.Count;
            var data = new PackedVertex[n];
            for (int i = 0; i < n; i++)
            {
                Vector3 nr = b.nrm[i]; Color c = b.col[i]; Vector4 a = b.uv0[i], k = b.uv4[i];
                data[i] = new PackedVertex
                {
                    pos = b.pos[i],
                    nx = H(nr.x), ny = H(nr.y), nz = H(nr.z), nw = H(0f),
                    cr = H(c.r), cg = H(c.g), cb = H(c.b), ca = H(c.a),
                    u0x = H(a.x), u0y = H(a.y), u0z = H(a.z), u0w = H(a.w),
                    id = ids[i],
                    u4x = H(k.x), u4y = H(k.y), u4z = H(k.z), u4w = H(k.w),
                };
            }
            mesh.SetVertexBufferParams(n, PackedLayout);
            mesh.SetVertexBufferData(data, 0, 0, n, 0,
                UnityEngine.Rendering.MeshUpdateFlags.DontRecalculateBounds | UnityEngine.Rendering.MeshUpdateFlags.DontValidateIndices);
        }

        public static Mesh Fill(VDMeshBuilder b, string meshPath, string name, Bounds bounds)
        {
            // refill the existing asset in place (Clear + Set*): CopySerialized into a mesh that is already on the GPU left
            // stale buffers when the vertex count changed (triangles stretched between vehicles)
            var mesh = AssetDatabase.LoadAssetAtPath<Mesh>(meshPath);
            bool create = mesh == null;
            if (create) mesh = new Mesh();
            mesh.Clear();
            mesh.name = name;
            var rec = Records(b, out float[] ids);
            AppendRails(rec, b.Rails);
            mesh.indexFormat = b.pos.Count <= 65535 ? UnityEngine.Rendering.IndexFormat.UInt16 : UnityEngine.Rendering.IndexFormat.UInt32;
            WriteVertices(mesh, b, ids);
            mesh.subMeshCount = 2;
            mesh.SetTriangles(b.body, 0, false); mesh.SetTriangles(b.glow, 1, false);
            mesh.bounds = bounds;                                                                   // the whole traffic volume
            mesh.UploadMeshData(false);
            if (create)
            {
                string dir = System.IO.Path.GetDirectoryName(meshPath).Replace('\\', '/');
                if (!AssetDatabase.IsValidFolder(dir)) VDBuild.EnsureFolder(dir);
                AssetDatabase.CreateAsset(mesh, meshPath);
            }
            WriteData(mesh, rec);
            EditorUtility.SetDirty(mesh);
            AssetDatabase.SaveAssets();
            return mesh;
        }
    }

    /// <summary>Binds a build's lane data texture to its renderer's materials (2026-10-12). The texture belongs to one mesh,
    /// so a material serves one build: a material whose _VDData already holds another build's texture (the same materials
    /// on two networks' renderers, the showroom) stays as it is and the renderer gets a copy for this build,
    /// "material (mesh name)" next to it. The copies are refreshed from their source on every build (shader, values,
    /// keywords, queue): tune the source material, then rebuild or call RefreshCopies.</summary>
    public static class VDLaneData
    {
        public const string Property = "_VDData";

        public static string Bind(Renderer r, Texture2D data, string meshName)
        {
            if (r == null) return "";
            if (data == null) return "; WARNING: no lane data texture in the mesh asset";
            var mats = r.sharedMaterials;
            string suffix = " (" + meshName + ")";
            int bound = 0;
            bool swapped = false;
            var made = new List<string>();
            for (int i = 0; i < mats.Length; i++)
            {
                var m = mats[i];
                if (m == null || !m.HasProperty(Property)) continue;
                if (m.name.EndsWith(suffix))
                {
                    var src = SourceOf(m);
                    if (src != null) CopyFrom(m, src);
                }
                else
                {
                    var cur = m.GetTexture(Property);
                    if (cur != null && cur != data)
                    {
                        string path = AssetDatabase.GetAssetPath(m);
                        string dir = string.IsNullOrEmpty(path) ? "Assets" : Path.GetDirectoryName(path).Replace('\\', '/');
                        string copyPath = dir + "/" + m.name + suffix + ".mat";
                        var copy = AssetDatabase.LoadAssetAtPath<Material>(copyPath);
                        if (copy == null)
                        {
                            copy = new Material(m) { name = m.name + suffix };
                            AssetDatabase.CreateAsset(copy, copyPath);
                            made.Add(copy.name);
                        }
                        CopyFrom(copy, m);
                        mats[i] = m = copy;
                        swapped = true;
                    }
                }
                m.SetTexture(Property, data);
                EditorUtility.SetDirty(m);
                bound++;
            }
            if (swapped)
            {
                r.sharedMaterials = mats;
                EditorUtility.SetDirty(r);
                UnityEditor.SceneManagement.EditorSceneManager.MarkSceneDirty(r.gameObject.scene);
            }
            if (bound == 0) return "; WARNING: no material on " + r.name + " reads " + Property;
            return string.Format("; lane data on {0} materials{1}", bound, made.Count > 0 ? " (new copies: " + string.Join(", ", made) + ")" : "");
        }

        // "name (mesh)" -> the material "name" in the same folder, if it reads the lane data too
        static Material SourceOf(Material copy)
        {
            int cut = copy.name.LastIndexOf(" (", StringComparison.Ordinal);
            if (cut <= 0 || !copy.name.EndsWith(")")) return null;
            string path = AssetDatabase.GetAssetPath(copy);
            if (string.IsNullOrEmpty(path)) return null;
            string dir = Path.GetDirectoryName(path).Replace('\\', '/');
            var src = AssetDatabase.LoadAssetAtPath<Material>(dir + "/" + copy.name.Substring(0, cut) + ".mat");
            return src != null && src != copy && src.HasProperty(Property) ? src : null;
        }

        static void CopyFrom(Material dst, Material src)
        {
            var keep = dst.GetTexture(Property);
            if (dst.shader != src.shader) dst.shader = src.shader;
            dst.CopyPropertiesFromMaterial(src);
            dst.shaderKeywords = src.shaderKeywords;
            dst.renderQueue = src.renderQueue;
            dst.SetTexture(Property, keep);
            EditorUtility.SetDirty(dst);
        }

        /// <summary>Refreshes every lane data copy ("material (mesh name)" next to a material that reads _VDData) from its
        /// source, keeping the copy's texture: after tuning a source material without a rebuild.</summary>
        public static string RefreshCopies()
        {
            int n = 0;
            foreach (string guid in AssetDatabase.FindAssets("t:Material"))
            {
                var m = AssetDatabase.LoadAssetAtPath<Material>(AssetDatabase.GUIDToAssetPath(guid));
                if (m == null || !m.HasProperty(Property)) continue;
                var tex = m.GetTexture(Property);
                if (tex == null || !tex.name.EndsWith(VDMeshWriter.DataSuffix)) continue;     // only copies the builds made
                var src = SourceOf(m);
                if (src == null) continue;
                CopyFrom(m, src);
                n++;
            }
            if (n > 0) AssetDatabase.SaveAssets();
            return n + " lane data copies refreshed";
        }
    }
}
