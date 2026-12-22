// MIT License - Copyright (c) 2026 Cyrus Otter - see LICENSE.md
//
// The vehicles a network can field: kinds (what the planner assigns to lanes), each with body variants picked per car
// from its seed, plus the palettes and the paint variety rules. A variant's body is either one of the package's
// procedural bodies (VDBodies, by id) or a model asset (a body pulled back from Blender, or any mesh converted to one).

using System;
using System.Collections.Generic;
using UnityEngine;

namespace OTTLabs.VertexDrive
{
    [Serializable]
    public class VDVariant
    {
        public string name = "body";
        [Tooltip("Variants after the first are picked while frac(seed x 17.9) < this value (cumulative, in list order); the first variant takes the rest.")]
        public float upTo;
        [Tooltip("Longer than the kind's extent (a limo): only used on free-running moving lanes, never in a signal queue or parked.")]
        public bool longBody;
        [Tooltip("Procedural body id (VDBodies.Ids).")]
        public string body = "";
        [Tooltip("A model body replaces the procedural one; its paint, roof, cargo and glow colours are re-mapped per car.")]
        public VertexDriveVehicleModel model;
        [Tooltip("Scale of the body in vehicle space (x width, y height, z length) about the car's origin; light sprites and beams move with it, beams keep their length. Re-measure the kind's extent after changing it.")]
        public Vector3 scale = Vector3.one;

        /// <summary>The body scale, (1, 1, 1) for a variant serialized before the field existed.</summary>
        public Vector3 Scale => scale.x > 0f && scale.y > 0f && scale.z > 0f ? scale : Vector3.one;
    }

    [Serializable]
    public class VDKind
    {
        public string name = "kind";
        public List<VDVariant> variants = new List<VDVariant>();
        [Tooltip("No paint variety: the car keeps its paint (taxi, police, blimp).")]
        public bool keepLivery;
        [Tooltip("The roof is always painted like the body (police).")]
        public bool roofIsPaint;
        [Tooltip("Shown at every traffic density (rank 0): the blimp.")]
        public bool alwaysShown;
        [Tooltip("Fixed paint when populating (alpha 0 = drawn from the palette).")]
        public Color livery = new Color(0f, 0f, 0f, 0f);
        [Tooltip("Bank in loop corners: 1 full, 0.35 a bus, -1 none.")]
        public float bankScale = 1f;
        [Range(0, 1)] public float underglowChance;
        [Range(0, 1)] public float beamChance;
        [Tooltip("Body extent along the lane (front z, rear z) in metres: queue spacing in the signal simulation.")]
        public Vector2 extent = new Vector2(2.6f, -2.6f);
        [Tooltip("Has an engine sound (ambience tools may skip drones, the blimp and far light cars).")]
        public bool audible = true;
        [Header("Showroom look (also the reference look of exported bodies)")]
        public Color showroomPaint = new Color(0.05f, 0.055f, 0.06f, 1f);
        public float showroomSeed = 0.5f;
        public VDCarFlags showroomFlags;
    }

    /// <summary>Kinds, body variants, palettes and paint variety for a network.</summary>
    [CreateAssetMenu(menuName = "OTT Labs/Vertex Drive/Vehicle Set", fileName = "Vehicle Set", order = 1)]
    public class VertexDriveVehicleSet : ScriptableObject
    {
        public List<VDKind> kinds = new List<VDKind>();
        [Header("Populate palettes")]
        public List<Color> paints = new List<Color>();
        [Tooltip("Underglow and company band colours.")]
        public List<Color> glows = new List<Color>();
        [Header("Paint variety (per car seed)")]
        public List<Color> extraPaints = new List<Color>();
        [Tooltip("Share of cars repainted in one of the extra paints.")]
        public float extraShare = 0.35f;
        public float brightnessMin = 0.8f;
        public float brightnessRange = 0.45f;
        public Color blackRoof = new Color(0.015f, 0.016f, 0.018f, 0f);
        public float blackRoofUpTo = 0.22f;
        public Color silverRoof = new Color(0.42f, 0.44f, 0.47f, 0f);
        public float silverRoofUpTo = 0.36f;
        [Header("Showroom")]
        public Color showroomGlow = new Color(0.1f, 0.9f, 0.9f, 1f);

        public VDKind Kind(int kind)
        {
            if (kinds.Count == 0) return null;
            return kinds[Mathf.Clamp(kind, 0, kinds.Count - 1)];
        }

        public string KindName(int kind) => kind >= 0 && kind < kinds.Count ? kinds[kind].name : "kind " + kind;

        public string VariantName(int kind, int v)
        {
            var k = Kind(kind);
            if (k == null || k.variants.Count == 0) return KindName(kind);
            return k.variants[Mathf.Clamp(v, 0, k.variants.Count - 1)].name;
        }
    }
}
