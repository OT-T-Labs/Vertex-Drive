// MIT License - Copyright (c) 2026 OT&T Labs - see LICENSE.md
//
// The authored traffic: a network asset holds the lanes (the shapes the vertex shader can drive), the cars on each lane
// with their looks, the fleet settings that populate them, the signal and speed settings, and how the mesh is built.
// Everything here is editor data: the build bakes it into one mesh and its lane data texture (VDBuild) and nothing of
// this asset reaches a world.
//
// Lane parameters are stored exactly as the shader reads them (a = A, b = B of the lane data; VertexDrive.cginc), so a network round
// trips the planner JSON format (VDJson) without loss; the typed properties below are views for the planner's tools.

using System;
using System.Collections.Generic;
using UnityEngine;

namespace OTTLabs.VertexDrive
{
    /// <summary>The path types of VertexDrive.cginc (the numbers are written into the lane data's C.x).</summary>
    public enum VDLaneType
    {
        /// <summary>a = (start x, y, z, length), b = (direction x, y, z, weave): cars wrap from the end to the start and
        /// fade in / out over the last 150 m.</summary>
        Line = 0,
        /// <summary>a = (centre x, centre z, half a, half b), b = (corner radius, angle, y, y wobble): a rounded rectangle,
        /// cars bank in the corners; negative speed runs clockwise.</summary>
        Loop = 1,
        /// <summary>As Line without weave; both ends hide inside solids (10 m fade), b.w = hidden start.</summary>
        Street = 2,
        /// <summary>a = (centre, frequency), b = (amplitude x, y, z, yaw): a Lissajous drift; no amplitude = parked.</summary>
        Hover = 3,
        /// <summary>a = (bay x, y, z, parked yaw), b = (far end x, y, z, hover height): one landing visit per lap period.</summary>
        Dock = 4,
        /// <summary>A rail: a path through control points with rounded corners (VDRail), ridden by trains - carriages that
        /// keep their two bogies on the path and share one schedule with stops. a is written by the build (the path's
        /// place in the lane data), b = (fade in, fade out, stop ramp, swing).</summary>
        Rail = 5,
    }

    [Flags]
    public enum VDCarFlags { None = 0, Underglow = 1, Beams = 2 }

    /// <summary>One vehicle on a lane.</summary>
    [Serializable]
    public class VDCar
    {
        [Tooltip("Vehicle kind: index into the network's vehicle set.")]
        public int kind;
        [Tooltip("Body variant of the kind; -1 = picked from the seed by the vehicle set's variant shares.")]
        public int variant = -1;
        [Tooltip("Position along the lane at time 0 (0..1 of the lap).")]
        public float phase;
        [Tooltip("Per-car random value: paint variety, roof, variant, blink phases, drift.")]
        public float seed;
        public Color paint = new Color(0.05f, 0.055f, 0.06f, 1f);
        [Tooltip("Underglow and company band colour.")]
        public Color glow = new Color(0.1f, 0.9f, 0.9f, 1f);
        public VDCarFlags flags;
        [Tooltip("Signalled lanes: (q1, d1, q2, d2) = where the car stands (lane metres) and for how long (s). Written by the signal simulation.")]
        public Vector4 stops;
        [Tooltip("Kept when the lane is populated again.")]
        public bool locked;
        [Tooltip("Rail lanes: metres behind the front of its train (carriages of one train share the phase).")]
        public float offset;

        public VDCar Clone() => (VDCar)MemberwiseClone();
    }

    [Serializable]
    public class VDKindWeight
    {
        public int kind;
        public float weight = 1f;
        public VDKindWeight() { }
        public VDKindWeight(int kind, float weight) { this.kind = kind; this.weight = weight; }
    }

    /// <summary>A stop of a rail lane: the train stands with its front where the path comes closest to `at`.</summary>
    [Serializable]
    public class VDRailStop
    {
        public string name = "";
        public Vector3 at;
        [Tooltip("Seconds the train stands (the braking and pulling away come on top).")]
        public float dwell = 12f;
    }

    public enum VDFleetMode
    {
        /// <summary>Platoons of 1-4 cars along the lane (lines, streets).</summary>
        Platoons,
        /// <summary>A fixed number of cars spread evenly around the lap (loops).</summary>
        Evenly,
    }

    /// <summary>How a lane is populated with cars (VDFleets.Populate).</summary>
    [Serializable]
    public class VDFleet
    {
        public VDFleetMode mode = VDFleetMode.Platoons;
        [Tooltip("Platoons: mean metres per car between platoons.")]
        public float spacing = 60f;
        [Tooltip("Platoons: bumper-to-bumper distance inside a platoon (m), min / max.")]
        public Vector2 platoonGap = new Vector2(10f, 18f);
        [Tooltip("Platoons: the gap after a platoon is spacing x size x a random factor in this range.")]
        public Vector2 platoonSpread = new Vector2(0.6f, 1.6f);
        [Tooltip("Platoons: sizes drawn from this list (repeat a size to make it more likely).")]
        public int[] platoonSizes = { 1, 1, 1, 2, 2, 3, 4 };
        [Tooltip("Evenly: number of cars (0 = lap length / spacing).")]
        public int count;
        [Tooltip("Evenly: random phase jitter (fraction of the lap).")]
        public float jitter = 0.02f;
        [Tooltip("Vehicle kinds and their weights.")]
        public List<VDKindWeight> mix = new List<VDKindWeight>();
        public int seed = 1;
        [Header("Rail lanes: trains")]
        [Tooltip("Trains on the lane, spread evenly over the lap.")]
        public int trains = 2;
        [Tooltip("Carriages per train.")]
        public int carriages = 3;
        [Tooltip("Metres from one carriage's middle to the next.")]
        public float pitch = 9.6f;
        [Tooltip("Body variants of the train's kind (the first kind of the mix): front carriage, the ones between, the last (-1 = picked from the seed).")]
        public int headVariant = -1, midVariant = -1, tailVariant = -1;
    }

    /// <summary>One lane: a shape the vertex shader drives, its speed and its cars.</summary>
    [Serializable]
    public class VDLane
    {
        [HideInInspector] public int id;
        public string name = "Lane";
        [Tooltip("Lanes of one corridor (both directions of a road) share a signal phase. Empty = the lane's name.")]
        public string corridor = "";
        public VDLaneType type;
        public bool enabled = true;
        [Tooltip("Takes part in signalled intersections (straight flat lanes only).")]
        public bool signals = true;
        [Tooltip("Kept when the network is imported again (planner or parking JSON): lanes made or tuned in the planner survive a re-plan.")]
        public bool locked;
        public Vector4 a, b;
        [Tooltip("m/s along the lane (loops: negative = clockwise). Dock lanes: seconds parked on the bay.")]
        public float speed = 15f;
        [Tooltip("Speed before the speed rules (0 = not set).")]
        public float baseSpeed;
        [Tooltip("Lap period in s: signalled lanes (a whole number of signal cycles) and docks (one visit per period). 0 = free running.")]
        public float lapPeriod;
        [Tooltip("Dock lanes: approach, settle, lift and turn, away (s).")]
        public Vector4 dockTimes = new Vector4(14f, 5f, 6f, 14f);
        [Tooltip("Lights as parked: head lights, beams and thrusters off, tail lights dim (parked cars on pads).")]
        public bool parkedLights;
        [Tooltip("The lane's density ranks are multiplied by this: at 0.7 every car of the lane shows from a traffic density of 0.7 on and a higher density adds none (a far lane that needs no reserve for busy traffic). 1 = the whole range.")]
        public float rankScale = 1f;
        [Tooltip("Signal approaches (intersection, stop line s, phase) - written by the signal simulation.")]
        public float[] sig = new float[0];
        [Tooltip("Rail lanes: the control points of the path (lane space).")]
        public List<Vector3> points = new List<Vector3>();
        [Tooltip("Rail lanes: corner radius at each control point (0 or missing = the lane's corner radius).")]
        public List<float> radii = new List<float>();
        [Tooltip("Rail lanes: corners are rounded with this radius (m), in the plane of the two legs - turns and grade changes alike.")]
        public float cornerRadius = 40f;
        [Tooltip("Rail lanes: the path returns to its first point (a circuit); open rails hide their trains at both ends.")]
        public bool closed;
        [Tooltip("Rail lanes: where the trains stop.")]
        public List<VDRailStop> stops = new List<VDRailStop>();
        [Tooltip("Rail lanes: distance between the two points a carriage keeps on the path (its bogies), m.")]
        public float wheelbase = 5.8f;
        public VDFleet fleet = new VDFleet();
        public List<VDCar> cars = new List<VDCar>();

        public string Corridor => string.IsNullOrEmpty(corridor) ? name : corridor;
        /// <summary>The rank scale (0..1], 1 for a lane serialized before the field existed.</summary>
        public float RankScale => rankScale > 0f ? Mathf.Min(rankScale, 1f) : 1f;
        public bool Straight => type == VDLaneType.Line || type == VDLaneType.Street;
        public bool Signalled => lapPeriod > 0f && Straight;

        // ---- rail
        /// <summary>Metres over which a train grows in at the start of an open rail (hidden there: a fog layer, a tunnel).</summary>
        public float RailFadeIn { get => b.x; set => b.x = Mathf.Max(value, 0f); }
        /// <summary>Metres over which it shrinks away at the end.</summary>
        public float RailFadeOut { get => b.y; set => b.y = Mathf.Max(value, 0f); }
        /// <summary>Seconds a train takes to brake into a stop and to pull away from it.</summary>
        public float RailStopRamp { get => b.z; set => b.z = Mathf.Max(value, 0.5f); }
        /// <summary>How far a carriage swings out in a curve (1 = as a pendulum would, 0 = never).</summary>
        public float RailSwing { get => b.w; set => b.w = Mathf.Max(value, 0f); }
        public float CornerRadius(int i) => i >= 0 && i < radii.Count && radii[i] > 0f ? radii[i] : cornerRadius;

        // ---- line / street
        public Vector3 Start { get => new Vector3(a.x, a.y, a.z); set { a.x = value.x; a.y = value.y; a.z = value.z; } }
        public float Length { get => a.w; set => a.w = Mathf.Max(value, 0.01f); }
        public Vector3 Direction
        {
            get => new Vector3(b.x, b.y, b.z);
            set { var d = value.sqrMagnitude > 1e-12f ? value.normalized : Vector3.forward; b.x = d.x; b.y = d.y; b.z = d.z; }
        }
        /// <summary>Lines: lateral weave amplitude (m). Streets: hidden start (m).</summary>
        public float Weave { get => b.w; set => b.w = value; }
        public Vector3 End
        {
            get => Start + Direction * Length;
            set { var d = value - Start; float l = d.magnitude; if (l > 0.01f) { Direction = d / l; Length = l; } }
        }

        // ---- loop
        public Vector3 LoopCentre { get => new Vector3(a.x, b.z, a.y); set { a.x = value.x; a.y = value.z; b.z = value.y; } }
        public float HalfA { get => a.z; set => a.z = Mathf.Max(value, 1f); }
        public float HalfB { get => a.w; set => a.w = Mathf.Max(value, 1f); }
        public float Corner { get => b.x; set => b.x = Mathf.Clamp(value, 0.1f, Mathf.Min(a.z, a.w)); }
        /// <summary>Loop rotation around y (radians).</summary>
        public float Angle { get => b.y; set => b.y = value; }
        public float Wobble { get => b.w; set => b.w = value; }

        // ---- hover
        public Vector3 HoverCentre { get => new Vector3(a.x, a.y, a.z); set { a.x = value.x; a.y = value.y; a.z = value.z; } }
        public float Frequency { get => a.w; set => a.w = value; }
        public Vector3 Amplitude { get => new Vector3(b.x, b.y, b.z); set { b.x = value.x; b.y = value.y; b.z = value.z; } }
        /// <summary>Hover yaw (radians) used while there is no motion.</summary>
        public float Yaw { get => b.w; set => b.w = value; }

        // ---- dock
        public Vector3 Bay { get => new Vector3(a.x, a.y, a.z); set { a.x = value.x; a.y = value.y; a.z = value.z; } }
        public float BayYaw { get => a.w; set => a.w = value; }
        public Vector3 Far { get => new Vector3(b.x, b.y, b.z); set { b.x = value.x; b.y = value.y; b.z = value.z; } }
        public float HoverHeight { get => b.w; set => b.w = value; }

        /// <summary>The lane's flying height (m).</summary>
        public float Altitude
        {
            get
            {
                switch (type)
                {
                    case VDLaneType.Loop: return b.z;
                    case VDLaneType.Rail: return points.Count > 0 ? points[0].y : 0f;
                    default: return a.y;
                }
            }
        }

        /// <summary>Lap length in metres (lines / streets: length; loops: perimeter; others: 0).</summary>
        public float LapLength
        {
            get
            {
                switch (type)
                {
                    case VDLaneType.Line:
                    case VDLaneType.Street: return a.w;
                    case VDLaneType.Loop:
                        float rc = Mathf.Max(b.x, 0.1f);
                        return 4f * (a.z - rc) + 4f * (a.w - rc) + 2f * Mathf.PI * rc;
                    case VDLaneType.Rail: return VDRail.Path(this).length;
                    default: return 0f;
                }
            }
        }

        public VDLane Clone()
        {
            var c = (VDLane)MemberwiseClone();
            c.sig = (float[])sig.Clone();
            c.points = new List<Vector3>(points);
            c.radii = new List<float>(radii);
            c.stops = new List<VDRailStop>();
            foreach (var st in stops) c.stops.Add(new VDRailStop { name = st.name, at = st.at, dwell = st.dwell });
            c.fleet = JsonUtility.FromJson<VDFleet>(JsonUtility.ToJson(fleet));
            c.cars = new List<VDCar>();
            foreach (var car in cars) c.cars.Add(car.Clone());
            return c;
        }
    }

    /// <summary>Settings of the signal simulation (VDSignals; the planner's traffic_signals.py rules).</summary>
    [Serializable]
    public class VDSignalSettings
    {
        [Tooltip("Signal cycle (s), shared by every intersection. Lap periods are whole multiples of it; keep it a divisor of the clock period (2400 s).")]
        public float cycle = 40f;
        public float amber = 2.5f;
        public float allRed = 2.5f;
        [Tooltip("The first car pulls away this long after the light turns green (s).")]
        public float react = 0.3f;
        [Tooltip("Car following: reaction shift (s). Discharge headway = tau + spacing / v.")]
        public float tau = 0.7f;
        [Tooltip("Jam gap bumper to bumper (m).")]
        public float gap = 2.5f;
        [Tooltip("Stop line this far before the first conflict point (m).")]
        public float clear = 5f;
        [Tooltip("Lane flow capped at this share of the intersection capacity.")]
        public float load = 0.6f;
        public float loadMin = 0.15f;
        [Tooltip("Straight flat lanes crossing closer than this vertically must be signalled together (m).")]
        public float levelTolerance = 10f;
        [Tooltip("Crossing points this close to each other form one intersection (m).")]
        public float clusterRadius = 28f;
        public int maxLanes = 6;
        public int maxCorridors = 3;
        [Tooltip("Two intersections on one lane at least this far apart (m).")]
        public float shareGap = 100f;
        [Tooltip("Two intersections on one level at least this far apart (m).")]
        public float levelGap = 60f;
        [Tooltip("Line lanes: crossings at least this far inside the lane (the 150 m fade plus queue room).")]
        public float endMargin = 200f;
        public int seed = 4077;
        [Tooltip("Simulate draws a new phase offset for every crossing. Off (the default): a crossing that was signalled before keeps its offset, so lane lights and other things built for it stay in step with the cars.")]
        public bool redrawOffsets;
    }

    [Serializable]
    public class VDApproach
    {
        [Tooltip("The approaching lane's id (VDLane.id).")]
        public int lane;
        public int phase;
        public float s;
        public Vector3 p;
        public Vector2 d;
        public float w;
        public float queue;
        public Vector2 conflict;
    }

    /// <summary>A signalled intersection (written by the signal simulation, read by lane-light builders through the JSON).</summary>
    [Serializable]
    public class VDIntersection
    {
        public int id;
        public Vector3 centre;
        public float offset;
        public int phases;
        public List<VDApproach> approaches = new List<VDApproach>();
    }

    public enum VDSpeedRuleMode
    {
        /// <summary>The factor ramps linearly from minFactor at minY to maxFactor at maxY (clamped).</summary>
        Altitude,
        /// <summary>Lanes of one stack (parallel lanes over the same corridor at different levels): the top level gets
        /// topFactor, the level below secondFactor.</summary>
        TopOfStack,
    }

    /// <summary>A speed rule: lane speed = base speed x factor (signalled lanes are never changed: their queues were
    /// simulated with their speed).</summary>
    [Serializable]
    public class VDSpeedRule
    {
        public bool enabled = true;
        [Tooltip("Lanes whose name starts with this text ('' = every lane).")]
        public string match = "";
        public VDSpeedRuleMode mode;
        public float minY, maxY = 100f;
        public float minFactor = 1f, maxFactor = 1f;
        public float topFactor = 1.8f, secondFactor = 1.3f;
        [Tooltip("TopOfStack: parallel lanes whose lines lie closer than this (m, horizontally) form one stack.")]
        public float stackRadius = 30f;
    }

    public enum VDExportFormat
    {
        /// <summary>lanes + cars + signals (traffic_lanes.json).</summary>
        Planner,
        /// <summary>pads + parked cars + landing cars (city_parking.json): motionless hover lanes with parked lights become
        /// parked cars, dock lanes landing cars; the target file's other blocks (the pad layout) are kept.</summary>
        Parking,
    }

    /// <summary>The landing-approach planner (VDDocks.PlanApproaches): a straight, clear path from above a dock's bay to
    /// a far end where the car appears and vanishes.</summary>
    [Serializable]
    public class VDDockPlanSettings
    {
        [Tooltip("Path length from above the bay to the far end (m), min / max.")]
        public Vector2 length = new Vector2(120f, 360f);
        [Tooltip("Height of the far end relative to the bay (m), min / max.")]
        public Vector2 farAltitude = new Vector2(-40f, 60f);
        [Tooltip("Far ends at least keepAwayRadius from this point count as out of sight (the place players watch from).")]
        public Vector3 keepAwayPoint = Vector3.zero;
        [Tooltip("0 = off.")]
        public float keepAwayRadius;
        [Tooltip("Far ends below this height count as out of sight (a fog layer).")]
        public float hideBelowY = -10000f;
        [Tooltip("The path keeps at least this distance from every other lane (this network and its companions), m.")]
        public float laneMargin = 8f;
        [Tooltip("The far end stops this far before the first obstacle along the path (m).")]
        public float obstacleMargin = 5f;
        [Tooltip("Speed at which the car arrives and leaves (m/s): approach and away durations follow from the path length.")]
        public float cruiseSpeed = 18f;
        [Tooltip("Directions tried around the bay (degrees between two).")]
        public float headingStep = 10f;
        [Tooltip("Climb angles tried (degrees, + up).")]
        public float[] climbs = { -20f, -10f, 0f, 10f, 20f, 30f };
        [Tooltip("Seconds the car stays hidden between two visits at least (the period grows if needed).")]
        public float minHidden = 10f;
    }

    /// <summary>How the network is baked and where it goes.</summary>
    [Serializable]
    public class VDBuildSettings
    {
        [Tooltip("The mesh asset the build (re)fills in place.")]
        public string meshPath = "Assets/Vertex Drive/Traffic.asset";
        [Tooltip("Mesh name ('' = the network's name).")]
        public string meshName = "";
        [Tooltip("Scene path of the renderer that shows the mesh ('' = none). Created by the build when missing.")]
        public string rendererPath = "";
        [Tooltip("Materials for a renderer the build creates (body material, then glow material(s)). An existing renderer keeps its materials.")]
        public Material[] materials = new Material[0];
        public Vector3 boundsCentre = Vector3.zero;
        [Tooltip("The mesh's bounds: the whole volume the traffic flies through (the vertices themselves sit around the origin).")]
        public Vector3 boundsSize = new Vector3(3400f, 1300f, 3400f);
        [Tooltip("Density ranks: the shaders show a vehicle while its rank < _TrafficDensity, evenly thinned per lane. Off = every car always shown (parked cars).")]
        public bool densityRanks = true;
        [Tooltip("Signalled lanes keep their ranks below this, so their simulated queues are shown at every density but off.")]
        public float signalledRankScale = 0.39f;
        [Tooltip("Lanes + cars + signals written here as JSON on every build ('' = no export): the planner format read by lane-light, sound and audit tools.")]
        public string exportJsonPath = "";
        [Tooltip("Planner: lanes, cars and signals. Parking: parked and landing cars, keeping the file's pad layout.")]
        public VDExportFormat exportFormat = VDExportFormat.Planner;
        [Tooltip("Scene paths of other renderers the planner's preview time drives too (for example lane lights that run on the same clock).")]
        public string[] previewRenderers = new string[0];
    }

    /// <summary>The traffic of one renderer: lanes, cars, signals, speed rules and build settings.</summary>
    [CreateAssetMenu(menuName = "OTT Labs/Vertex Drive/Traffic Network", fileName = "Traffic Network", order = 0)]
    public class VertexDriveNetwork : ScriptableObject
    {
        [Tooltip("The vehicle kinds, their body variants and the palettes.")]
        public VertexDriveVehicleSet vehicles;
        public VDBuildSettings build = new VDBuildSettings();
        public VDSignalSettings signals = new VDSignalSettings();
        public List<VDSpeedRule> speedRules = new List<VDSpeedRule>();
        public VDClearanceSettings clearance = new VDClearanceSettings();
        public VDDockPlanSettings docks = new VDDockPlanSettings();
        [Tooltip("Other networks shown in the planner's Scene view (faint, not editable) and kept clear of by the dock planner.")]
        public List<VertexDriveNetwork> companions = new List<VertexDriveNetwork>();
        public List<VDLane> lanes = new List<VDLane>();
        [Tooltip("Written by the signal simulation.")]
        public List<VDIntersection> intersections = new List<VDIntersection>();
        [HideInInspector] public int nextLaneId = 1;
        [TextArea(2, 6)] public string notes = "";

        public int CarCount
        {
            get { int n = 0; foreach (var l in lanes) if (l.enabled) n += l.cars.Count; return n; }
        }

        public VDLane LaneById(int id)
        {
            foreach (var l in lanes) if (l.id == id) return l;
            return null;
        }

        public int IndexOf(int id)
        {
            for (int i = 0; i < lanes.Count; i++) if (lanes[i].id == id) return i;
            return -1;
        }

        /// <summary>Gives every lane a unique id (imports, duplicates and old assets).</summary>
        public void EnsureIds()
        {
            var seen = new HashSet<int>();
            foreach (var l in lanes) if (l.id > 0) nextLaneId = Mathf.Max(nextLaneId, l.id + 1);
            foreach (var l in lanes)
            {
                if (l.id <= 0 || !seen.Add(l.id)) { l.id = nextLaneId++; seen.Add(l.id); }
                if (l.cars == null) l.cars = new List<VDCar>();
                if (l.fleet == null) l.fleet = new VDFleet();
                if (l.sig == null) l.sig = new float[0];
                if (l.points == null) l.points = new List<Vector3>();
                if (l.radii == null) l.radii = new List<float>();
                if (l.stops == null) l.stops = new List<VDRailStop>();
            }
        }

        public VDLane AddLane(VDLaneType type, string name)
        {
            var l = new VDLane { type = type, name = name, id = nextLaneId++ };
            lanes.Add(l);
            return l;
        }
    }
}
