// MIT License - Copyright (c) 2026 OT&T Labs - see LICENSE.md
//
// The classic vehicle set: the nine kinds of the Cyrus Apartment's flying traffic with their body variants, palettes
// and paint variety exactly as that city was built (variant shares, extents for the signal queues, bank scales, light
// chances, showroom looks).

using System.Collections.Generic;
using UnityEngine;

namespace OTTLabs.VertexDrive
{
    public static class VDClassic
    {
        static VDVariant V(string name, string body, float upTo = 0f, bool longBody = false) =>
            new VDVariant { name = name, body = body, upTo = upTo, longBody = longBody };

        /// <summary>Fills a vehicle set with the classic kinds (0 spinner, 1 sedan, 2 taxi, 3 van, 4 bus, 5 police, 6 drone,
        /// 7 blimp, 8 light car).</summary>
        public static void Fill(VertexDriveVehicleSet set)
        {
            set.kinds = new List<VDKind>
            {
                new VDKind
                {
                    name = "spinner", variants = { V("spinner", "spinner"), V("bike", "bike", 0.14f), V("roadster", "roadster", 0.24f) },
                    underglowChance = 0.28f, beamChance = 0.35f, extent = new Vector2(3.35f, -2.55f),
                    showroomPaint = new Color(0.02f, 0.06f, 0.07f), showroomSeed = 0.13f, showroomFlags = (VDCarFlags)3,
                },
                new VDKind
                {
                    name = "sedan", variants = { V("sedan", "sedan"), V("pickup", "pickup", 0.18f), V("suv", "suv", 0.32f), V("limo", "limo", 0.40f, true) },
                    underglowChance = 0.28f, extent = new Vector2(2.55f, -2.55f),
                    showroomPaint = new Color(0.22f, 0.23f, 0.25f), showroomSeed = 0.41f, showroomFlags = (VDCarFlags)3,
                },
                new VDKind
                {
                    name = "taxi", variants = { V("taxi", "taxi") }, keepLivery = true, livery = new Color(0.62f, 0.45f, 0.04f, 1f),
                    beamChance = 0.35f, extent = new Vector2(2.55f, -2.55f),
                    showroomPaint = new Color(0.62f, 0.45f, 0.04f), showroomSeed = 0.29f, showroomFlags = (VDCarFlags)2,
                },
                new VDKind
                {
                    name = "van",
                    variants = { V("van", "van"), V("box truck", "box truck", 0.17f), V("flatbed", "flatbed", 0.27f), V("tanker", "tanker", 0.35f),
                                 V("ambulance", "ambulance", 0.43f), V("fire tender", "fire tender", 0.48f), V("tow truck", "tow truck", 0.58f) },
                    bankScale = 0.6f, extent = new Vector2(2.97f, -3.32f),
                    showroomPaint = new Color(0.05f, 0.055f, 0.06f), showroomSeed = 0.77f, showroomFlags = 0,
                },
                new VDKind
                {
                    name = "bus", variants = { V("bus", "bus"), V("container semi", "container semi", 0.27f), V("tanker semi", "tanker semi", 0.40f) },
                    bankScale = 0.35f, extent = new Vector2(6.05f, -6.05f),
                    showroomPaint = new Color(0.07f, 0.015f, 0.02f), showroomSeed = 0.61f, showroomFlags = 0,
                },
                new VDKind
                {
                    name = "police", variants = { V("police", "police") }, keepLivery = true, roofIsPaint = true, livery = new Color(0.02f, 0.02f, 0.025f, 1f),
                    beamChance = 0.35f, extent = new Vector2(3.35f, -2.55f),
                    showroomPaint = new Color(0.02f, 0.02f, 0.025f), showroomSeed = 0.05f, showroomFlags = (VDCarFlags)2,
                },
                new VDKind
                {
                    name = "drone", variants = { V("drone", "drone") }, audible = false,
                    showroomPaint = new Color(0.5f, 0.52f, 0.55f), showroomSeed = 0.9f, showroomFlags = 0,
                },
                new VDKind
                {
                    name = "blimp", variants = { V("blimp", "blimp") }, keepLivery = true, alwaysShown = true, bankScale = -1f, audible = false,
                    livery = new Color(0.05f, 0.055f, 0.06f, 1f),
                    showroomPaint = new Color(0.05f, 0.055f, 0.06f), showroomSeed = 0.5f, showroomFlags = 0,
                },
                new VDKind
                {
                    name = "light", variants = { V("light", "light") }, audible = false, extent = new Vector2(2.45f, -2.45f),
                    showroomPaint = new Color(0.02f, 0.03f, 0.07f), showroomSeed = 0.33f, showroomFlags = 0,
                },
            };
            set.paints = new List<Color>
            {
                new Color(0.018f, 0.018f, 0.02f), new Color(0.05f, 0.055f, 0.06f), new Color(0.02f, 0.06f, 0.07f), new Color(0.02f, 0.03f, 0.07f),
                new Color(0.07f, 0.015f, 0.02f), new Color(0.22f, 0.23f, 0.25f), new Color(0.02f, 0.018f, 0.018f), new Color(0.04f, 0.045f, 0.05f),
                new Color(0.5f, 0.52f, 0.55f),
            };
            set.glows = new List<Color>
            {
                new Color(0.1f, 0.9f, 0.9f), new Color(1.0f, 0.25f, 0.7f), new Color(0.4f, 1.0f, 0.6f), new Color(1.0f, 0.55f, 0.15f), new Color(0.45f, 0.55f, 1.0f),
            };
            set.extraPaints = new List<Color>(VDBodies.Extra);
            set.extraShare = 0.35f;
            set.brightnessMin = 0.8f;
            set.brightnessRange = 0.45f;
            set.blackRoof = new Color(0.015f, 0.016f, 0.018f, 0f);
            set.blackRoofUpTo = 0.22f;
            set.silverRoof = new Color(0.42f, 0.44f, 0.47f, 0f);
            set.silverRoofUpTo = 0.36f;
            set.showroomGlow = new Color(0.1f, 0.9f, 0.9f, 1f);
        }

        /// <summary>A default fleet mix for new lanes of a type (classic kind indices).</summary>
        public static List<VDKindWeight> DefaultMix(VDLaneType type)
        {
            switch (type)
            {
                case VDLaneType.Loop: return new List<VDKindWeight> { new VDKindWeight(2, 0.4f), new VDKindWeight(0, 0.3f), new VDKindWeight(4, 0.3f) };
                case VDLaneType.Hover: return new List<VDKindWeight> { new VDKindWeight(6, 1f) };
                case VDLaneType.Dock: return new List<VDKindWeight> { new VDKindWeight(0, 0.5f), new VDKindWeight(1, 0.5f) };
                case VDLaneType.Rail: return new List<VDKindWeight> { new VDKindWeight(4, 1f) };       // a set without a "train" kind: buses
                default:
                    return new List<VDKindWeight>
                    {
                        new VDKindWeight(0, 0.3f), new VDKindWeight(1, 0.15f), new VDKindWeight(2, 0.12f), new VDKindWeight(3, 0.13f),
                        new VDKindWeight(4, 0.06f), new VDKindWeight(5, 0.03f), new VDKindWeight(8, 0.21f),
                    };
            }
        }
    }
}
