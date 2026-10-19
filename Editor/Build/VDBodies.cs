// MIT License - Copyright (c) 2026 OT&T Labs - see LICENSE.md
//
// The classic procedural vehicle bodies of OTT Vertex Drive (moved from the Cyrus Apartment's CityTrafficGenerator and
// CityTrafficVariants, 2026-10-11): spinner, roadster, hover bike, sedan, pickup, SUV, limo, taxi, van, box truck,
// flatbed, tanker, ambulance, fire tender, tow truck, bus, container semi, tanker semi, police spinner, drone, blimp and
// the far light car. Vehicle space: +z forward, +y up, metres, the body standing on y = 0. VDBodies.Ids lists them;
// VDBodies.Build(builder, id, context) makes one. Each body registers the colours it derives from the car in
// builder.Slots (paint, roof, glow, cargo, hull, tank ...), so a model body can be recoloured per car like it.

using System;
using System.Collections.Generic;
using UnityEngine;
using static OTTLabs.VertexDrive.VDParts;

namespace OTTLabs.VertexDrive
{
    public static partial class VDBodies
    {
        // ---------------------------------------------------------------- paint variety (from the car's seed, so the
        // planner's random stream and every lane stay exactly as they are)
        /// <summary>The classic extra paints (cargo colours, the default paint variety palette).</summary>
        public static readonly Color[] Extra =
        {
            new Color(0.09f, 0.02f, 0.13f), new Color(0.02f, 0.075f, 0.03f), new Color(0.13f, 0.02f, 0.04f), new Color(0.36f, 0.12f, 0.02f),
            new Color(0.55f, 0.56f, 0.58f), new Color(0.02f, 0.12f, 0.13f), new Color(0.2f, 0.12f, 0.05f), new Color(0.02f, 0.03f, 0.13f),
            new Color(0.2f, 0.3f, 0.03f), new Color(0.25f, 0.03f, 0.2f), new Color(0.35f, 0.28f, 0.15f), new Color(0.1f, 0.35f, 0.25f),
            new Color(0.6f, 0.08f, 0.05f), new Color(0.05f, 0.25f, 0.6f)
        };
        public static float Frac(float v) { return v - Mathf.Floor(v); }

        // head light boxes at x +-headX (default halfW - 0.25) and the tail bar; the boxes are sunk into the body so their
        // back face lies inside the skin (headD / tailD deep), the sprites sit just ahead of them
        static void Lights(VDMeshBuilder b, float halfW, float y, float front, float rear, float tailY, bool beams,
                           float headX = -1f, float headW = 0.42f, float headD = 0.06f, float tailW = -1f, float tailD = 0.05f)
        {
            if (headX < 0f) headX = halfW - 0.25f;
            if (tailW < 0f) tailW = halfW * 1.7f;
            b.Box(new Vector3(-headX, y, front), new Vector3(headW, 0.07f, headD), Head, HeadC);
            b.Box(new Vector3(headX, y, front), new Vector3(headW, 0.07f, headD), Head, HeadC);
            b.Box(new Vector3(0, tailY, rear), new Vector3(tailW, 0.07f, tailD), Tail, TailC);
            b.Glow(new Vector3(-headX, y, front + headD), 0.45f, GHead, HeadC, 1f);
            b.Glow(new Vector3(headX, y, front + headD), 0.45f, GHead, HeadC, 1f);
            b.Glow(new Vector3(-tailW * 0.44f, tailY, rear - tailD), 0.32f, GTail, TailC, -1f);
            b.Glow(new Vector3(tailW * 0.44f, tailY, rear - tailD), 0.32f, GTail, TailC, -1f);
            if (beams)
            {
                b.Beam(new Vector3(-headX, y, front + headD + 0.04f), new Vector3(-0.04f, -0.07f, 1f), 26f, 0.25f, 4.2f, GBeam, BeamC);
                b.Beam(new Vector3(headX, y, front + headD + 0.04f), new Vector3(0.04f, -0.07f, 1f), 26f, 0.25f, 4.2f, GBeam, BeamC);
            }
        }

        static bool Sides(float w) { return Mathf.Abs(Mathf.Cos(w)) > 0.55f; }
        static bool Front(float w) { return Mathf.Sin(w) > 0.55f; }

        // Spinner: ONE body shell from the tail (-2.37) to the nose (3.26), the top sheared back (shiftZ) so the bonnet
        // slopes down to a shovel nose with the head lights sunk into it; the flat rear deck carries the tail bar under
        // the spoiler. Extent front 3.26 (+ sprites) / rear -2.55 (spoiler) - traffic_signals.py EXTENT kind 0 / 5.
        // open = roadster (2026-10-06): no canopy; a dark cockpit tub rising from the deck, a raked windscreen, two seat backs
        // and a roll hoop instead (the tub's top is 8.5 cm above the body's flat top so nothing is coplanar).
        static void Spinner(VDMeshBuilder b, Color paint, Color roof, Color glowC, int flags, bool police, bool open = false)
        {
            b.Shell(new Vector3(0, 0.42f, 0.5f), new Vector3(0.975f, 0.275f, 2.9f), 0.3f, Paint, paint, 5, 16, 0.92f, 0.9f, -0.06f);
            if (!open)
                b.Shell(new Vector3(0, 0.93f, 0.0f), new Vector3(0.675f, 0.275f, 1.15f), 0.35f, Glass, GlassC, 5, 12, 0.7f, 0.55f, -0.3f,
                        (yf, w) => yf > 0.6f ? (Paint, roof) : ((int, Color)?)null, new[] { 0.6f });                         // canopy, painted roof
            else
            {
                b.Box(new Vector3(0, 0.68f, -0.1f), new Vector3(1.3f, 0.2f, 1.9f), Trim, TrimC, 0.92f, 0.92f);              // cockpit tub
                b.Shell(new Vector3(0, 0.9f, 0.85f), new Vector3(0.62f, 0.16f, 0.22f), 0.3f, Glass, GlassC, 4, 10, 0.9f, 0.3f, -0.6f);   // windscreen
                for (int sx = -1; sx <= 1; sx += 2)
                    b.Box(new Vector3(0.36f * sx, 0.88f, -0.5f), new Vector3(0.42f, 0.3f, 0.45f), Trim, TrimC, 0.85f, 0.7f, -0.2f);   // seat backs
                b.Box(new Vector3(0, 0.95f, -0.95f), new Vector3(1.0f, 0.4f, 0.12f), Paint, roof, 0.75f, 1f);              // roll hoop
            }
            b.Box(new Vector3(0, 0.78f, -1.7f), new Vector3(1.7f, 0.18f, 1.3f), Paint, paint, 0.9f, 0.9f);                   // rear deck
            b.Box(new Vector3(0, 0.92f, -2.3f), new Vector3(2.3f, 0.08f, 0.5f), Paint, paint);                               // spoiler
            for (int sx = -1; sx <= 1; sx += 2)
            {
                b.Box(new Vector3(1.2f * sx, 0.3f, -1.2f), new Vector3(0.55f, 0.5f, 2.2f), Trim, TrimC, 0.8f, 0.85f);
                b.Box(new Vector3(1.2f * sx, 0.03f, -1.2f), new Vector3(0.38f, 0.04f, 1.6f), Thruster, ThrustC);
                b.Glow(new Vector3(1.2f * sx, -0.05f, -1.4f), 0.55f, GThrust, new Color(ThrustC.r, ThrustC.g, ThrustC.b, 1.2f));
            }
            Lights(b, 0.95f, 0.28f, 3.17f, -2.34f, 0.78f, (flags & 2) != 0, 0.57f, 0.36f, 0.12f, 1.5f, 0.06f);
            if ((flags & 1) != 0)
            {
                var g = new Color(glowC.r, glowC.g, glowC.b, 2.5f);
                b.Box(new Vector3(0, 0.12f, 0.45f), new Vector3(1.5f, 0.03f, 4.4f), Under, g);
                b.Glow(new Vector3(0, -0.25f, 0.45f), 2.2f, GOmni, new Color(g.r, g.g, g.b, 0.22f));
            }
            if (police)
            {
                b.Box(new Vector3(0, 1.24f, -0.1f), new Vector3(1.1f, 0.12f, 0.3f), PoliceBar, new Color(1, 1, 1, 3f));
                b.Glow(new Vector3(-0.35f, 1.28f, -0.1f), 1.0f, GPolice, new Color(1f, 0.08f, 0.06f, 3f), 0f, 0f);
                b.Glow(new Vector3(0.35f, 1.28f, -0.1f), 1.0f, GPolice, new Color(0.15f, 0.35f, 1f, 3f), 0f, 0.5f);
            }
        }

        static void Sedan(VDMeshBuilder b, Color paint, Color roof, Color glowC, int flags, bool taxi)
        {
            b.Shell(new Vector3(0, 0.45f, 0), new Vector3(1.0f, 0.35f, 2.5f), 0.28f, Paint, paint, 5, 16, 0.95f, 0.92f);
            b.Shell(new Vector3(0, 1.03f, -0.2f), new Vector3(0.85f, 0.29f, 1.3f), 0.35f, Glass, GlassC, 5, 12, 0.85f, 0.7f, -0.1f,
                    (yf, w) => yf > 0.55f ? (Paint, roof) : ((int, Color)?)null, new[] { 0.55f });
            for (int sx = -1; sx <= 1; sx += 2)
                b.Box(new Vector3(1.05f * sx, 0.2f, 0), new Vector3(0.3f, 0.28f, 3.6f), Trim, TrimC);
            Lights(b, 1.0f, 0.5f, 2.33f, -2.33f, 0.62f, (flags & 2) != 0, 0.62f, 0.34f, 0.12f, 1.3f);                       // sunk into the rounded nose / tail
            if (taxi)
            {
                var ts = new Color(1f, 0.75f, 0.12f, 2.6f);
                b.Box(new Vector3(0, 1.4f, -0.3f), new Vector3(0.8f, 0.22f, 0.35f), TaxiSign, ts);
                b.Glow(new Vector3(0, 1.45f, -0.3f), 0.7f, GOmni, new Color(ts.r, ts.g, ts.b, 1.0f));
            }
            if ((flags & 1) != 0)
            {
                var g = new Color(glowC.r, glowC.g, glowC.b, 2.5f);
                b.Box(new Vector3(0, 0.08f, 0), new Vector3(1.6f, 0.03f, 4.2f), Under, g);
                b.Glow(new Vector3(0, -0.25f, 0), 2.2f, GOmni, new Color(g.r, g.g, g.b, 0.22f));
            }
        }

        static void Van(VDMeshBuilder b, Color paint)
        {
            var cargo = new Color(paint.r * 1.6f + 0.02f, paint.g * 1.6f + 0.02f, paint.b * 1.6f + 0.02f, 0f);
            b.Slots["cargo"] = cargo;
            b.Shell(new Vector3(0, 1.0f, -0.9f), new Vector3(1.15f, 0.9f, 2.4f), 0.15f, Paint, cargo, 5, 12);
            b.Shell(new Vector3(0, 0.75f, 2.2f), new Vector3(1.1f, 0.65f, 0.75f), 0.25f, Paint, paint, 5, 12, 0.92f, 0.75f, -0.18f,
                    (yf, w) => yf > 0.3f && yf < 0.9f ? (Glass, GlassC) : ((int, Color)?)null, new[] { 0.3f, 0.9f });        // glasshouse band
            for (int sx = -1; sx <= 1; sx += 2)
                for (int k = 0; k < 3; k++)
                {
                    var p = new Vector3(1.19f * sx, 1.72f, -3.0f + 2.1f * k);
                    b.Box(p, new Vector3(0.08f, 0.12f, 0.25f), Amber, AmberC);
                    b.Glow(p + new Vector3(0.07f * sx, 0, 0), 0.5f, GOmni, new Color(1f, 0.55f, 0.1f, 1.2f));
                }
            Lights(b, 1.1f, 0.55f, 2.78f, -3.27f, 0.8f, false, 0.8f, 0.36f, 0.1f);                                          // in the cab's rounded front
        }

        static void Bus(VDMeshBuilder b, Color paint)
        {
            var hull = new Color(paint.r * 0.8f + 0.06f, paint.g * 0.8f + 0.07f, paint.b * 0.8f + 0.08f, 0f);
            b.Slots["hull"] = hull;
            var win = new Color(1f, 0.82f, 0.58f, 1.1f);
            // window band in the skin; its bottom seam (y 1.452) stays above the shader's window-cell edge at y 1/0.7
            // (a seam at 0.02 = y 1.426 left a 3 mm row of foreign cells along the band's lower edge)
            b.Shell(new Vector3(0, 1.4f, 0), new Vector3(1.4f, 1.3f, 6.0f), 0.15f, Paint, hull, 5, 14, 0.97f, 0.98f, 0f,
                    (yf, w) => yf > 0.04f && yf < 0.67f ? (Sides(w) ? (Windows, win) : (Front(w) ? (Glass, GlassC) : ((int, Color)?)null)) : null,
                    new[] { 0.04f, 0.67f });
            b.Box(new Vector3(0, 2.52f, 5.98f), new Vector3(2.0f, 0.3f, 0.08f), Amber, AmberC);                            // destination sign
            b.Glow(new Vector3(0, 2.52f, 6.08f), 1.8f, GOmni, new Color(1f, 0.55f, 0.1f, 1.0f));
            b.Box(new Vector3(0, 0.1f, 0), new Vector3(2.2f, 0.2f, 10f), Trim, TrimC);
            Lights(b, 1.35f, 0.7f, 5.97f, -5.97f, 1.0f, false, 1.0f, 0.36f);                                                // inside the flat front face
        }

        static void Drone(VDMeshBuilder b, Color paint)
        {
            b.Box(new Vector3(0, 0, 0), new Vector3(0.5f, 0.2f, 0.5f), Trim, TrimC, 0.8f, 0.8f);
            b.Box(new Vector3(0, 0.02f, 0), new Vector3(1.3f, 0.05f, 0.07f), Trim, TrimC);
            b.Box(new Vector3(0, 0.02f, 0), new Vector3(0.07f, 0.05f, 1.3f), Trim, TrimC);
            foreach (var d in new[] { new Vector3(0.65f, 0.08f, 0), new Vector3(-0.65f, 0.08f, 0), new Vector3(0, 0.08f, 0.65f), new Vector3(0, 0.08f, -0.65f) })
                b.Box(d, new Vector3(0.45f, 0.02f, 0.45f), Rotor, new Color(0.03f, 0.03f, 0.035f, 0f));
            b.Shell(new Vector3(0, -0.25f, 0), new Vector3(0.18f, 0.14f, 0.2f), 0.5f, Paint, paint, 4, 8);                  // pod
            b.Glow(new Vector3(-0.65f, 0.05f, 0), 0.5f, GNav, new Color(1f, 0.08f, 0.05f, 2.5f), 0f, 0f);
            b.Glow(new Vector3(0.65f, 0.05f, 0), 0.5f, GNav, new Color(0.1f, 1f, 0.3f, 2.5f), 0f, 0.5f);
            b.Glow(new Vector3(0, 0.15f, 0), 0.7f, GStrobe, new Color(1f, 1f, 1f, 3f), 0f, 0.2f);
        }

        static void Blimp(VDMeshBuilder b, Color paint)
        {
            b.Hull(new Vector3(0, 0, 0), 64f, 9f, 16, 20, paint);
            // tail fins (flat)
            b.Box(new Vector3(0, 7.5f, -26f), new Vector3(0.4f, 7f, 8f), Paint, paint, 1f, 0.45f, -0.2f);
            b.Box(new Vector3(0, -7.5f, -26f), new Vector3(0.4f, 7f, 8f), Paint, paint, 1f, 1.6f, 0.2f);
            b.Box(new Vector3(7.5f, 0, -26f), new Vector3(7f, 0.4f, 8f), Paint, paint, 1f, 1f);
            b.Box(new Vector3(-7.5f, 0, -26f), new Vector3(7f, 0.4f, 8f), Paint, paint, 1f, 1f);
            // gondola: a rounded pod with the lit window band in its skin
            var gwin = new Color(0.7f, 0.95f, 1f, 1.2f);
            b.Shell(new Vector3(0, -9.6f, 3f), new Vector3(2f, 1.2f, 6f), 0.3f, Trim, TrimC, 5, 12, 0.85f, 0.85f, 0f,
                    (yf, w) => yf > 0.05f && yf < 0.7f && Mathf.Abs(Mathf.Cos(w)) > 0.5f ? (Windows, gwin) : ((int, Color)?)null, new[] { 0.05f, 0.7f });
            // LED screens wrapped onto both flanks (the sign atlas, cycling), 0.3 m proud of the skin
            for (int sx = -1; sx <= 1; sx += 2)
                b.HullStrip(Vector3.zero, 64f, 9f, -16f, 16f, -0.42f, 0.55f, 0.3f, 8, 4, VDParts.Screen, new Color(1, 1, 1, 1.6f), sx);
            // navigation lights, strobes, searchlights
            b.Glow(new Vector3(-9.2f, 0, 4f), 3f, GNav, new Color(1f, 0.08f, 0.05f, 2.5f), 0f, 0f);
            b.Glow(new Vector3(9.2f, 0, 4f), 3f, GNav, new Color(0.1f, 1f, 0.3f, 2.5f), 0f, 0.5f);
            b.Glow(new Vector3(0, 0, -33f), 3.5f, GStrobe, new Color(1f, 1f, 1f, 3f), 0f, 0.3f);
            b.Glow(new Vector3(0, 9.2f, 0), 2.5f, GNav, new Color(1f, 0.1f, 0.05f, 2.5f), 0f, 0.25f);
            b.Glow(new Vector3(0, -11f, 8f), 2.5f, GOmni, new Color(0.8f, 0.95f, 1f, 2f));
            b.Beam(new Vector3(-1.5f, -11f, 8f), new Vector3(-0.1f, -0.85f, 0.5f), 170f, 0.8f, 17f, GSearch, new Color(0.7f, 0.9f, 1f, 0.16f), 0f);
            b.Beam(new Vector3(1.5f, -11f, 8f), new Vector3(0.1f, -0.85f, 0.5f), 170f, 0.8f, 17f, GSearch, new Color(0.7f, 0.9f, 1f, 0.16f), 0.5f);
        }

        static void LightCar(VDMeshBuilder b, Color paint)
        {
            b.Box(new Vector3(0, 0.5f, 0), new Vector3(2.0f, 0.8f, 4.8f), Paint, paint, 0.85f, 0.7f, -0.05f);
            b.Glow(new Vector3(-0.7f, 0.45f, 2.45f), 0.9f, GHead, HeadC, 1f);
            b.Glow(new Vector3(0.7f, 0.45f, 2.45f), 0.9f, GHead, HeadC, 1f);
            b.Glow(new Vector3(-0.75f, 0.6f, -2.45f), 0.65f, GTail, TailC, -1f);
            b.Glow(new Vector3(0.75f, 0.6f, -2.45f), 0.65f, GTail, TailC, -1f);
        }

        static readonly Color SilverC = new Color(0.42f, 0.44f, 0.47f, 0f), CreamC = new Color(0.6f, 0.58f, 0.52f, 0f),
                              FireRedC = new Color(0.5f, 0.035f, 0.03f, 0f), HazardRedC = new Color(0.5f, 0.04f, 0.03f, 0f),
                              TarpC = new Color(0.16f, 0.14f, 0.1f, 0f), StrobeRedC = new Color(1f, 0.08f, 0.06f, 3f),
                              StrobeWhiteC = new Color(1f, 1f, 1f, 3f), StrobeAmberC = new Color(1f, 0.6f, 0.12f, 3f),
                              CrossC = new Color(1f, 0.12f, 0.08f, 1.5f), LimoBlackC = new Color(0.012f, 0.012f, 0.014f, 0f),
                              LimoWhiteC = new Color(0.55f, 0.55f, 0.56f, 0f);

        // cargo boxes and containers: pale, rust orange or a brightened paint of the extra palette
        static Color CargoColour(float seed)
        {
            float h = Frac(seed * 11.3f);
            if (h < 0.2f) return new Color(0.5f, 0.5f, 0.5f, 0f);
            if (h < 0.35f) return new Color(0.42f, 0.15f, 0.05f, 0f);
            Color c = Extra[(int)(Frac(seed * 13.7f) * Extra.Length) % Extra.Length];
            return new Color(c.r * 1.5f + 0.03f, c.g * 1.5f + 0.03f, c.b * 1.5f + 0.03f, 0f);
        }

        // the z of a (y-axis) Shell's skin on its centre line at height y: front (+z) or rear
        static float ShellZ(Vector3 c, Vector3 h, float eps, float topZ, float shiftZ, float y, bool front)
        {
            float yf = Mathf.Clamp((y - c.y) / h.y, -0.999f, 0.999f);
            float rf = Mathf.Pow(Mathf.Max(1f - Mathf.Pow(Mathf.Abs(yf), 2f / eps), 0f), eps / 2f);
            float t = (yf + 1f) / 2f, tz = Mathf.Lerp(1f, topZ, t), sz = shiftZ * 2f * h.z * t;
            return c.z + (front ? 1f : -1f) * rf * h.z * tz + sz;
        }

        // head light boxes sunk into a nose whose skin is at z `face` (4 cm proud), sprites and beams ahead of them
        static void HeadLights(VDMeshBuilder b, float x, float y, float face, float w = 0.36f, bool beams = false)
        {
            for (int sx = -1; sx <= 1; sx += 2)
            {
                b.Box(new Vector3(x * sx, y, face - 0.03f), new Vector3(w, 0.08f, 0.14f), Head, HeadC);
                b.Glow(new Vector3(x * sx, y, face + 0.1f), 0.45f, GHead, HeadC, 1f);
                if (beams) b.Beam(new Vector3(x * sx, y, face + 0.12f), new Vector3(0.04f * sx, -0.07f, 1f), 26f, 0.25f, 4.2f, GBeam, BeamC);
            }
        }

        // tail bar sunk into a tail whose skin is at z `face` (4 cm proud), sprites behind it
        static void TailBar(VDMeshBuilder b, float y, float face, float w)
        {
            b.Box(new Vector3(0, y, face + 0.03f), new Vector3(w, 0.07f, 0.14f), Tail, TailC);
            b.Glow(new Vector3(-w * 0.44f, y, face - 0.1f), 0.32f, GTail, TailC, -1f);
            b.Glow(new Vector3(w * 0.44f, y, face - 0.1f), 0.32f, GTail, TailC, -1f);
        }

        // amber side markers proud of the flanks at +-x (as the van's), one pair per z
        static void Markers(VDMeshBuilder b, float x, float y, params float[] zs)
        {
            foreach (float z in zs)
                for (int sx = -1; sx <= 1; sx += 2)
                {
                    var p = new Vector3((x + 0.03f) * sx, y, z);
                    b.Box(p, new Vector3(0.1f, 0.12f, 0.25f), Amber, AmberC);
                    b.Glow(p + new Vector3(0.08f * sx, 0, 0), 0.5f, GOmni, new Color(1f, 0.55f, 0.1f, 1.2f));
                }
        }

        static void Underglow(VDMeshBuilder b, Color glowC, float y, float z, float w, float l)
        {
            var g = new Color(glowC.r, glowC.g, glowC.b, 2.5f);
            b.Box(new Vector3(0, y, z), new Vector3(w, 0.03f, l), Under, g);
            b.Glow(new Vector3(0, y - 0.33f, z), Mathf.Min(l * 0.5f, 3f), GOmni, new Color(g.r, g.g, g.b, 0.22f));
        }

        // a light bar on a cab roof: left / right halves (part 16, blinking by side) with their strobe sprites while on
        // call; dark when off duty or parked
        static void LightBar(VDMeshBuilder b, Vector3 c, float width, Color left, Color right, bool call)
        {
            if (b.Parked) call = false;
            float em = call ? 3f : 0f, hw = width * 0.5f - 0.04f;
            b.Box(new Vector3(c.x - width * 0.25f, c.y, c.z), new Vector3(hw, 0.12f, 0.3f), EmergencyBar, new Color(left.r, left.g, left.b, em));
            b.Box(new Vector3(c.x + width * 0.25f, c.y, c.z), new Vector3(hw, 0.12f, 0.3f), EmergencyBar, new Color(right.r, right.g, right.b, em));
            if (!call) return;
            b.Glow(new Vector3(c.x - width * 0.25f, c.y + 0.06f, c.z), 1.0f, GPolice, new Color(left.r, left.g, left.b, 3f), 0f, 0f);
            b.Glow(new Vector3(c.x + width * 0.25f, c.y + 0.06f, c.z), 1.0f, GPolice, new Color(right.r, right.g, right.b, 3f), 0f, 0.5f);
        }

        // amber rotating beacon (a double flash every 1.6 s)
        static void Beacon(VDMeshBuilder b, Vector3 p)
        {
            b.Box(p, new Vector3(0.24f, 0.16f, 0.24f), Amber, new Color(1f, 0.6f, 0.12f, 1.0f));
            if (!b.Parked) b.Glow(p + new Vector3(0, 0.08f, 0), 0.8f, GStrobe, StrobeAmberC, 0f, 0.3f);
        }

        // ---------------------------------------------------------------- kind 0: spinner family

        // Hover bike (closed, 2026-10-07, user: "closed bikes where you don't see the pilot"): a slim teardrop body with a
        // dark canopy over the cockpit (a spine in the roof colour on top), a keel below, two small tail fins, one thruster,
        // one head and one tail light. z -1.4 .. 1.5, 0.98 m wide over the fins, 1.25 m tall.
        static void Bike(VDMeshBuilder b, Color paint, Color roof, Color glowC, int flags)
        {
            var bc = new Vector3(0, 0.55f, 0.1f); var bh = new Vector3(0.32f, 0.26f, 1.3f);
            b.Shell(bc, bh, 0.4f, Paint, paint, 5, 10, 0.85f, 0.9f, 0.1f);                                                // body y 0.29..0.81
            b.Shell(new Vector3(0, 1.0f, -0.1f), new Vector3(0.3f, 0.25f, 0.85f), 0.5f, Glass, GlassC, 5, 10, 0.7f, 0.6f, -0.15f,
                    (yf, w) => yf > 0.6f ? (Paint, roof) : ((int, Color)?)null, new[] { 0.6f });                          // canopy y 0.75..1.25
            b.Box(new Vector3(0, 0.32f, 0.0f), new Vector3(0.22f, 0.14f, 2.0f), Trim, TrimC, 0.8f, 0.8f);                 // keel
            for (int sx = -1; sx <= 1; sx += 2)
                b.Box(new Vector3(0.34f * sx, 0.62f, -0.95f), new Vector3(0.3f, 0.04f, 0.36f), Trim, TrimC, 0.6f, 0.6f);  // tail fins
            b.Box(new Vector3(0, 0.45f, -1.25f), new Vector3(0.34f, 0.22f, 0.3f), Trim, TrimC, 0.8f, 1f);                 // thruster housing
            b.Box(new Vector3(0, 0.45f, -1.39f), new Vector3(0.24f, 0.12f, 0.04f), Thruster, ThrustC);
            b.Glow(new Vector3(0, 0.45f, -1.45f), 0.5f, GThrust, new Color(ThrustC.r, ThrustC.g, ThrustC.b, 1.2f));
            float front = ShellZ(bc, bh, 0.4f, 0.9f, 0.1f, 0.6f, true), rear = ShellZ(bc, bh, 0.4f, 0.9f, 0.1f, 0.62f, false);
            b.Box(new Vector3(0, 0.6f, front - 0.03f), new Vector3(0.26f, 0.1f, 0.14f), Head, HeadC);
            b.Glow(new Vector3(0, 0.6f, front + 0.1f), 0.4f, GHead, HeadC, 1f);
            TailBar(b, 0.62f, rear, 0.3f);
            if ((flags & 2) != 0) b.Beam(new Vector3(0, 0.6f, front + 0.12f), new Vector3(0, -0.07f, 1f), 22f, 0.18f, 3.5f, GBeam, BeamC);
            if ((flags & 1) != 0) Underglow(b, glowC, 0.24f, 0.1f, 0.5f, 2.3f);
        }

        // ---------------------------------------------------------------- kind 1: sedan family

        // Pickup: a boxier body, the cab forward, an open bed with rails and a tailgate behind it and a load by seed
        // (a crate, a tarp or nothing). z -2.36 .. 2.5, 1.4 m tall.
        static void Pickup(VDMeshBuilder b, Color paint, Color roof, Color glowC, int flags, float seed)
        {
            var bc = new Vector3(0, 0.5f, 0.05f); var bh = new Vector3(1.0f, 0.4f, 2.45f);
            b.Shell(bc, bh, 0.22f, Paint, paint, 5, 16, 0.95f, 0.95f);
            b.Shell(new Vector3(0, 1.1f, 0.5f), new Vector3(0.86f, 0.3f, 0.8f), 0.3f, Glass, GlassC, 5, 12, 0.85f, 0.7f, -0.1f,
                    (yf, w) => yf > 0.55f ? (Paint, roof) : ((int, Color)?)null, new[] { 0.55f });
            b.Box(new Vector3(0, 0.97f, -1.3f), new Vector3(1.5f, 0.1f, 1.9f), Trim, TrimC);                             // bed floor
            for (int sx = -1; sx <= 1; sx += 2)
                b.Box(new Vector3(0.87f * sx, 1.05f, -1.3f), new Vector3(0.16f, 0.3f, 2.0f), Paint, paint);              // bed sides
            b.Box(new Vector3(0, 1.05f, -2.3f), new Vector3(1.9f, 0.3f, 0.12f), Paint, paint);                            // tailgate
            int load = (int)(Frac(seed * 9.7f) * 3f);
            var crate = CargoColour(seed); b.Slots["cargo"] = crate;
            if (load == 0) b.Box(new Vector3(0.15f, 1.3f, -1.2f), new Vector3(0.8f, 0.55f, 0.9f), Paint, crate);
            else if (load == 1) b.Box(new Vector3(0, 1.22f, -1.3f), new Vector3(1.55f, 0.4f, 1.8f), Paint, TarpC, 0.6f, 0.75f);
            for (int sx = -1; sx <= 1; sx += 2)
                b.Box(new Vector3(1.06f * sx, 0.22f, 0.05f), new Vector3(0.3f, 0.3f, 3.5f), Trim, TrimC);
            float front = ShellZ(bc, bh, 0.22f, 0.95f, 0f, 0.55f, true), rear = ShellZ(bc, bh, 0.22f, 0.95f, 0f, 0.68f, false);
            Lights(b, 1.0f, 0.55f, front - 0.02f, rear - 0.015f, 0.68f, (flags & 2) != 0, 0.62f, 0.34f, 0.12f, 1.3f);
            if ((flags & 1) != 0) Underglow(b, glowC, 0.08f, 0.05f, 1.6f, 4.2f);
        }

        // SUV: a tall, boxy body under a long glasshouse with roof rails. z -2.45 .. 2.45, 1.74 m tall.
        static void Suv(VDMeshBuilder b, Color paint, Color roof, Color glowC, int flags)
        {
            var bc = new Vector3(0, 0.55f, 0f); var bh = new Vector3(1.02f, 0.42f, 2.45f);
            b.Shell(bc, bh, 0.2f, Paint, paint, 5, 16, 0.96f, 0.95f);
            b.Shell(new Vector3(0, 1.28f, -0.25f), new Vector3(0.92f, 0.36f, 1.85f), 0.2f, Glass, GlassC, 5, 14, 0.88f, 0.9f, -0.04f,
                    (yf, w) => yf > 0.5f ? (Paint, roof) : ((int, Color)?)null, new[] { 0.5f });
            for (int sx = -1; sx <= 1; sx += 2)
            {
                b.Box(new Vector3(0.58f * sx, 1.69f, -0.35f), new Vector3(0.08f, 0.1f, 2.4f), Trim, TrimC);              // roof rails
                b.Box(new Vector3(1.08f * sx, 0.25f, 0f), new Vector3(0.3f, 0.32f, 3.6f), Trim, TrimC);                  // skirts
            }
            float front = ShellZ(bc, bh, 0.2f, 0.95f, 0f, 0.58f, true), rear = ShellZ(bc, bh, 0.2f, 0.95f, 0f, 0.75f, false);
            Lights(b, 1.02f, 0.58f, front - 0.02f, rear - 0.015f, 0.75f, (flags & 2) != 0, 0.64f, 0.36f, 0.12f, 1.4f);
            if ((flags & 1) != 0) Underglow(b, glowC, 0.1f, 0f, 1.6f, 4.2f);
        }

        // Limo: a 7.2 m stretched sedan in black, white or its paint. Longer than the sedan's extent, so only on
        // unsignalled moving lanes (Vehicle allowLong).
        static void Limo(VDMeshBuilder b, Color paint, Color glowC, int flags, float seed)
        {
            float h = Frac(seed * 6.1f);
            paint = h < 0.6f ? LimoBlackC : (h < 0.85f ? LimoWhiteC : paint);
            b.Slots["paint"] = paint;
            var bc = new Vector3(0, 0.45f, 0f); var bh = new Vector3(1.0f, 0.35f, 3.6f);
            b.Shell(bc, bh, 0.25f, Paint, paint, 5, 16, 0.95f, 0.96f);
            b.Shell(new Vector3(0, 1.0f, -0.25f), new Vector3(0.86f, 0.28f, 2.45f), 0.3f, Glass, GlassC, 5, 14, 0.85f, 0.85f, -0.05f,
                    (yf, w) => yf > 0.55f ? (Paint, paint) : ((int, Color)?)null, new[] { 0.55f });
            for (int sx = -1; sx <= 1; sx += 2)
                b.Box(new Vector3(1.05f * sx, 0.2f, 0f), new Vector3(0.3f, 0.28f, 5.8f), Trim, TrimC);
            float front = ShellZ(bc, bh, 0.25f, 0.96f, 0f, 0.5f, true), rear = ShellZ(bc, bh, 0.25f, 0.96f, 0f, 0.62f, false);
            Lights(b, 1.0f, 0.5f, front - 0.02f, rear - 0.015f, 0.62f, (flags & 2) != 0, 0.62f, 0.34f, 0.12f, 1.3f);
            if ((flags & 1) != 0) Underglow(b, glowC, 0.08f, 0f, 1.6f, 6.4f);
        }

        // ---------------------------------------------------------------- kind 3: van family (trucks)

        static readonly Vector3 CabC = new Vector3(0, 1.2f, 1.98f), CabH = new Vector3(1.15f, 0.85f, 0.95f);
        const float CabEps = 0.2f, CabTopZ = 0.78f, CabShift = -0.1f;

        // cab-over cab of the trucks: a rounded box with the glass band in its skin (front and sides), the top raked back,
        // the chassis rail under the whole vehicle and the head lights sunk into the front. y 0.35 .. 2.05, z 1.03 .. 2.93.
        static void TruckCab(VDMeshBuilder b, Color paint)
        {
            b.Shell(CabC, CabH, CabEps, Paint, paint, 5, 12, 0.95f, CabTopZ, CabShift,
                    (yf, w) => yf > -0.05f && yf < 0.82f && (Sides(w) || Front(w)) ? (Glass, GlassC) : ((int, Color)?)null, new[] { -0.05f, 0.82f });
            b.Box(new Vector3(0, 0.26f, -0.15f), new Vector3(2.2f, 0.22f, 6.1f), Trim, TrimC);                              // chassis
            HeadLights(b, 0.74f, 0.72f, ShellZ(CabC, CabH, CabEps, CabTopZ, CabShift, 0.72f, true));
        }

        // Box truck: the cab and a crisp cargo box in a cargo colour with a lit company band around its upper edge in
        // the car's glow colour. z -3.26 .. 2.93, 2.64 m tall.
        static void BoxTruck(VDMeshBuilder b, Color paint, Color glowC, float seed)
        {
            TruckCab(b, paint);
            var strip = new Color(glowC.r, glowC.g, glowC.b, 0.7f);
            var cargo = CargoColour(seed); b.Slots["cargo"] = cargo;
            b.Shell(new Vector3(0, 1.42f, -1.03f), new Vector3(1.2f, 1.22f, 2.23f), 0.1f, Paint, cargo, 4, 12, 1f, 1f, 0f,
                    (yf, w) => yf > 0.5f && yf < 0.62f ? (Amber, strip) : ((int, Color)?)null, new[] { 0.5f, 0.62f });
            Markers(b, 1.2f, 2.45f, -2.95f, 0.95f);
            TailBar(b, 0.9f, -3.26f, 2.0f);
        }

        // Flatbed: the cab, a low bed with a headboard and a load by seed (two crates, a container, a tank on cradles or
        // three pipes). z -3.26 .. 2.93.
        static void Flatbed(VDMeshBuilder b, Color paint, float seed)
        {
            TruckCab(b, paint);
            b.Box(new Vector3(0, 0.75f, -1.1f), new Vector3(2.3f, 0.3f, 4.3f), Trim, TrimC);                                 // bed y 0.6..0.9
            b.Box(new Vector3(0, 1.45f, 0.95f), new Vector3(2.2f, 1.1f, 0.12f), Paint, paint);                               // headboard
            int load = (int)(Frac(seed * 9.7f) * 4f);
            Color c1 = CargoColour(seed), c2 = CargoColour(seed + 0.37f);
            b.Slots["cargo"] = c1; b.Slots["cargo2"] = c2;
            switch (load)
            {
                case 0:
                    b.Box(new Vector3(0, 1.4f, -0.2f), new Vector3(1.9f, 1.0f, 1.6f), Paint, c1);
                    b.Box(new Vector3(0.1f, 1.3f, -2.1f), new Vector3(1.6f, 0.8f, 1.5f), Paint, c2);
                    break;
                case 1:
                    b.Box(new Vector3(0, 1.62f, -1.2f), new Vector3(2.2f, 1.45f, 3.6f), Paint, c1);                          // a 20 ft container
                    break;
                case 2:
                    b.Shell(new Vector3(0, 1.75f, -1.15f), new Vector3(0.85f, 0.85f, 1.9f), 0.5f, Paint, SilverC, 6, 12, 1f, 1f, 0f, null, null, true);
                    b.Box(new Vector3(0, 1.0f, -2.3f), new Vector3(2.0f, 0.2f, 0.3f), Trim, TrimC);                          // cradles
                    b.Box(new Vector3(0, 1.0f, 0.0f), new Vector3(2.0f, 0.2f, 0.3f), Trim, TrimC);
                    break;
                default:
                    for (int k = 0; k < 3; k++)
                        b.Shell(new Vector3(-0.7f + 0.7f * k, 1.25f, -1.1f), new Vector3(0.32f, 0.32f, 2.0f), 0.3f, Paint, SilverC, 4, 8, 1f, 1f, 0f, null, null, true);
                    break;
            }
            Markers(b, 1.15f, 0.8f, -3.1f);
            TailBar(b, 0.75f, -3.26f, 2.0f);
        }

        // Tanker: the cab and a horizontal tank (silver or the paint) with a red hazard band, saddles, a walkway and a
        // rear bumper. z -3.28 .. 2.93, 2.62 m tall.
        static void Tanker(VDMeshBuilder b, Color paint, float seed)
        {
            TruckCab(b, paint);
            var tankC = SilverC;                                            // always silver, as modelled (2026-10-10, user)
            b.Shell(new Vector3(0, 1.5f, -1.05f), new Vector3(1.05f, 1.05f, 2.2f), 0.45f, Paint, tankC, 7, 14, 1f, 1f, 0f,
                    (zf, w) => zf > -0.12f && zf < 0.12f ? (Paint, HazardRedC) : ((int, Color)?)null, new[] { -0.12f, 0.12f }, true);
            b.Box(new Vector3(0, 0.6f, -2.3f), new Vector3(2.0f, 0.5f, 0.4f), Trim, TrimC);                                  // saddles
            b.Box(new Vector3(0, 0.6f, 0.2f), new Vector3(2.0f, 0.5f, 0.4f), Trim, TrimC);
            b.Box(new Vector3(0, 2.58f, -1.05f), new Vector3(0.5f, 0.08f, 3.4f), Trim, TrimC);                               // walkway
            b.Box(new Vector3(0, 0.6f, -3.1f), new Vector3(2.2f, 0.3f, 0.3f), Trim, TrimC);                                  // bumper z -3.25
            Markers(b, 1.05f, 1.7f, -2.6f, 0.5f);
            TailBar(b, 0.62f, -3.25f, 1.9f);
        }

        // Ambulance: cream cab and box with a red stripe band in the skin, lit red crosses on the flanks and the roof,
        // a red / white bar on the cab (on call: blinking; otherwise dark). z -3.26 .. 2.93, 2.66 m tall.
        static void Ambulance(VDMeshBuilder b, bool call)
        {
            TruckCab(b, CreamC);
            b.Shell(new Vector3(0, 1.4f, -1.03f), new Vector3(1.2f, 1.2f, 2.23f), 0.12f, Paint, CreamC, 4, 12, 1f, 1f, 0f,
                    (yf, w) => yf > -0.3f && yf < -0.05f ? (Paint, HazardRedC) : ((int, Color)?)null, new[] { -0.3f, -0.05f });
            for (int sx = -1; sx <= 1; sx += 2)
            {
                b.Box(new Vector3(1.23f * sx, 1.85f, -1.3f), new Vector3(0.1f, 0.9f, 0.24f), Amber, CrossC);             // flank crosses
                b.Box(new Vector3(1.23f * sx, 1.85f, -1.3f), new Vector3(0.1f, 0.24f, 0.9f), Amber, CrossC);
            }
            b.Box(new Vector3(0, 2.68f, -1.3f), new Vector3(0.9f, 0.1f, 0.24f), Amber, CrossC);                               // roof cross, 9 cm proud
            b.Box(new Vector3(0, 2.68f, -1.3f), new Vector3(0.24f, 0.1f, 0.9f), Amber, CrossC);
            b.Box(new Vector3(0, 1.75f, -3.29f), new Vector3(0.7f, 0.2f, 0.06f), Amber, CrossC);                              // rear-door cross (to z -3.32)
            b.Box(new Vector3(0, 1.75f, -3.29f), new Vector3(0.2f, 0.7f, 0.06f), Amber, CrossC);
            LightBar(b, new Vector3(0, 2.1f, 1.7f), 1.4f, StrobeRedC, StrobeWhiteC, call);
            Markers(b, 1.2f, 2.45f, -2.95f, 0.95f);
            TailBar(b, 0.9f, -3.26f, 2.0f);
        }

        // Fire tender: red cab and body with silver equipment lockers and a white stripe in the skin, a ladder on the
        // roof, a red / amber bar on the cab. z -3.26 .. 2.93, 2.61 m tall.
        static void FireTender(VDMeshBuilder b, bool call)
        {
            TruckCab(b, FireRedC);
            var white = new Color(0.6f, 0.6f, 0.58f, 0f);
            b.Shell(new Vector3(0, 1.35f, -1.03f), new Vector3(1.2f, 1.15f, 2.23f), 0.1f, Paint, FireRedC, 4, 12, 1f, 1f, 0f,
                    (yf, w) => yf > -0.75f && yf < 0.05f ? (Paint, SilverC) : (yf >= 0.05f && yf < 0.2f ? (Paint, white) : ((int, Color)?)null),
                    new[] { -0.75f, 0.05f, 0.2f });
            for (int sx = -1; sx <= 1; sx += 2)
                b.Box(new Vector3(0.32f * sx, 2.56f, -1.2f), new Vector3(0.08f, 0.1f, 4.0f), Paint, SilverC);               // ladder rails
            for (int k = 0; k < 4; k++)
                b.Box(new Vector3(0, 2.56f, -2.7f + 1.0f * k), new Vector3(0.72f, 0.06f, 0.08f), Paint, SilverC);           // rungs
            LightBar(b, new Vector3(0, 2.1f, 1.7f), 1.5f, StrobeRedC, StrobeAmberC, call);
            Markers(b, 1.2f, 2.35f, -2.95f, 0.95f);
            TailBar(b, 0.9f, -3.26f, 2.0f);
        }

        // Tow truck: the cab, an equipment locker behind it, a short bed and a boom leaning back over it, an amber
        // beacon on the cab. z -3.26 .. 2.93, 2.58 m tall.
        static void TowTruck(VDMeshBuilder b, Color paint)
        {
            TruckCab(b, paint);
            b.Box(new Vector3(0, 0.75f, -1.55f), new Vector3(2.2f, 0.3f, 3.4f), Trim, TrimC);                                // bed z -3.25..0.15
            b.Box(new Vector3(0, 1.3f, 0.6f), new Vector3(2.2f, 0.8f, 0.9f), Paint, paint);                                  // lockers
            b.Box(new Vector3(0, 1.7f, -0.6f), new Vector3(0.3f, 1.6f, 0.3f), Paint, paint, 1f, 1f, -3.3f);                  // boom, top 1 m back
            b.Box(new Vector3(0, 2.52f, -1.6f), new Vector3(0.24f, 0.12f, 0.6f), Trim, TrimC);                               // boom head
            Beacon(b, new Vector3(0, 2.13f, 1.7f));
            Markers(b, 1.1f, 0.8f, -3.1f);
            TailBar(b, 0.75f, -3.25f, 2.0f);
        }

        // ---------------------------------------------------------------- kind 4: bus family (semis)

        static readonly Vector3 SemiC = new Vector3(0, 1.45f, 4.72f), SemiH = new Vector3(1.32f, 1.25f, 1.3f);
        const float SemiEps = 0.18f, SemiTopZ = 0.8f, SemiShift = -0.08f;

        // semi tractor: a tall cab-over cab with the glass band in its skin, exhaust stacks beside it, the chassis rail
        // under the whole rig. y 0.2 .. 2.7, z 3.42 .. 6.02 at the bottom.
        static void SemiCab(VDMeshBuilder b, Color paint)
        {
            b.Shell(SemiC, SemiH, SemiEps, Paint, paint, 5, 14, 0.95f, SemiTopZ, SemiShift,
                    (yf, w) => yf > -0.05f && yf < 0.75f && (Sides(w) || Front(w)) ? (Glass, GlassC) : ((int, Color)?)null, new[] { -0.05f, 0.75f });
            b.Box(new Vector3(0, 0.32f, -0.3f), new Vector3(2.4f, 0.3f, 11.5f), Trim, TrimC);                                // chassis z -6.05..5.45
            for (int sx = -1; sx <= 1; sx += 2)
                b.Box(new Vector3(1.42f * sx, 2.0f, 3.6f), new Vector3(0.16f, 1.5f, 0.16f), Trim, TrimC);                    // exhaust stacks
            HeadLights(b, 0.9f, 0.9f, ShellZ(SemiC, SemiH, SemiEps, SemiTopZ, SemiShift, 0.9f, true), 0.4f);
        }

        // Container semi: the tractor and a crisp 8.8 m container in a cargo colour with a lit company band near its
        // top edge. z -5.95 .. 6.02, 2.75 m tall.
        static void ContainerSemi(VDMeshBuilder b, Color paint, Color glowC, float seed)
        {
            SemiCab(b, paint);
            var strip = new Color(glowC.r, glowC.g, glowC.b, 0.7f);
            var cargo = CargoColour(seed); b.Slots["cargo"] = cargo;
            b.Shell(new Vector3(0, 1.5f, -1.55f), new Vector3(1.3f, 1.25f, 4.4f), 0.08f, Paint, cargo, 4, 12, 1f, 1f, 0f,
                    (yf, w) => yf > 0.5f && yf < 0.62f ? (Amber, strip) : ((int, Color)?)null, new[] { 0.5f, 0.62f });
            Markers(b, 1.3f, 2.55f, -5.7f, 2.5f);
            TailBar(b, 0.8f, -5.95f, 2.2f);
        }

        // Tanker semi: the tractor and an 8.5 m tank (silver or the paint) with a red hazard band, saddles, a walkway
        // and a rear bumper. z -6.0 .. 6.02, 2.8 m tall.
        static void TankerSemi(VDMeshBuilder b, Color paint, float seed)
        {
            SemiCab(b, paint);
            var tankC = SilverC;                                            // always silver, as modelled (2026-10-10, user)
            b.Shell(new Vector3(0, 1.55f, -1.65f), new Vector3(1.18f, 1.18f, 4.25f), 0.4f, Paint, tankC, 9, 14, 1f, 1f, 0f,
                    (zf, w) => zf > -0.07f && zf < 0.07f ? (Paint, HazardRedC) : ((int, Color)?)null, new[] { -0.07f, 0.07f }, true);
            b.Box(new Vector3(0, 0.75f, -4.6f), new Vector3(2.3f, 0.6f, 0.5f), Trim, TrimC);                                 // saddles
            b.Box(new Vector3(0, 0.75f, 0.6f), new Vector3(2.3f, 0.6f, 0.5f), Trim, TrimC);
            b.Box(new Vector3(0, 2.76f, -1.65f), new Vector3(0.5f, 0.08f, 6.8f), Trim, TrimC);                               // walkway
            b.Box(new Vector3(0, 0.6f, -5.85f), new Vector3(2.4f, 0.35f, 0.3f), Trim, TrimC);                                // bumper z -6.0
            Markers(b, 1.18f, 1.8f, -5.0f, 1.6f);
            TailBar(b, 0.65f, -6.0f, 2.0f);
        }
    }
}
