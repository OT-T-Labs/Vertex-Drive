// MIT License - Copyright (c) 2026 Cyrus Otter - see LICENSE.md
//
// The procedural bodies by id (VDVariant.body). Every body registers the colours it derives from its car in
// builder.Slots before it builds (paint, roof, glow; some add cargo, cargo2, hull, tank), which is what lets a model
// body be recoloured per car like the procedural body it replaces.

using System;
using UnityEngine;

namespace OTTLabs.VertexDrive
{
    /// <summary>What a body knows about its car.</summary>
    public struct VDBodyContext
    {
        /// <summary>Paint after the paint variety (alpha 0).</summary>
        public Color paint;
        public Color roof;
        /// <summary>Underglow / company band colour (alpha 1).</summary>
        public Color glow;
        /// <summary>VDCarFlags: 1 underglow, 2 head-light beams.</summary>
        public int flags;
        public float seed;
        /// <summary>Emergency vehicles: the light bar runs.</summary>
        public bool onCall;
    }

    public static partial class VDBodies
    {
        /// <summary>The procedural body ids, grouped like the classic kinds.</summary>
        public static readonly string[] Ids =
        {
            "spinner", "roadster", "bike", "police",
            "sedan", "taxi", "pickup", "suv", "limo",
            "van", "box truck", "flatbed", "tanker", "ambulance", "fire tender", "tow truck",
            "bus", "container semi", "tanker semi",
            "drone", "blimp", "light",
        };

        public static bool Exists(string id) => Array.IndexOf(Ids, id) >= 0;

        /// <summary>Builds the procedural body `id` for one car into b (set b's lane fields first). Unknown ids build the
        /// far light car.</summary>
        public static void Build(VDMeshBuilder b, string id, VDBodyContext c)
        {
            b.Slots["paint"] = c.paint; b.Slots["roof"] = c.roof; b.Slots["glow"] = c.glow;
            switch (id)
            {
                case "spinner": Spinner(b, c.paint, c.roof, c.glow, c.flags, false, false); break;
                case "roadster": Spinner(b, c.paint, c.roof, c.glow, c.flags, false, true); break;
                case "police": Spinner(b, c.paint, c.roof, c.glow, c.flags | 2, true); break;
                case "bike": Bike(b, c.paint, c.roof, c.glow, c.flags); break;
                case "sedan": Sedan(b, c.paint, c.roof, c.glow, c.flags, false); break;
                case "taxi": Sedan(b, c.paint, c.roof, c.glow, c.flags, true); break;
                case "pickup": Pickup(b, c.paint, c.roof, c.glow, c.flags, c.seed); break;
                case "suv": Suv(b, c.paint, c.roof, c.glow, c.flags); break;
                case "limo": Limo(b, c.paint, c.glow, c.flags, c.seed); break;
                case "van": Van(b, c.paint); break;
                case "box truck": BoxTruck(b, c.paint, c.glow, c.seed); break;
                case "flatbed": Flatbed(b, c.paint, c.seed); break;
                case "tanker": Tanker(b, c.paint, c.seed); break;
                case "ambulance": Ambulance(b, c.onCall); break;
                case "fire tender": FireTender(b, c.onCall); break;
                case "tow truck": TowTruck(b, c.paint); break;
                case "bus": Bus(b, c.paint); break;
                case "container semi": ContainerSemi(b, c.paint, c.glow, c.seed); break;
                case "tanker semi": TankerSemi(b, c.paint, c.seed); break;
                case "drone": Drone(b, c.paint); break;
                case "blimp": Blimp(b, c.paint); break;
                default: LightCar(b, c.paint); break;
            }
        }
    }
}
