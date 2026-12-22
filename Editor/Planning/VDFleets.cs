// MIT License - Copyright (c) 2026 Cyrus Otter - see LICENSE.md
//
// Car assignment: a lane's fleet settings populate it with cars (platoons along lines and streets, an even spread around
// loops, one car on hovers and docks), drawn from the vehicle set's kinds, palettes and per-kind light chances. Speed
// rules turn base speeds into lane speeds (faster lanes higher up, express lanes on top of a stack).

using System;
using System.Collections.Generic;
using UnityEngine;

namespace OTTLabs.VertexDrive
{
    public static class VDFleets
    {
        /// <summary>Fleet settings that reproduce what a lane already carries (imports): the kind mix by count, the
        /// spacing from the length per car, loops spread evenly.</summary>
        public static void DeriveFleet(VDLane lane, int index)
        {
            var f = lane.fleet ?? (lane.fleet = new VDFleet());
            f.seed = index + 1;
            f.mix.Clear();
            var count = new Dictionary<int, int>();
            foreach (var c in lane.cars) count[c.kind] = count.TryGetValue(c.kind, out int n) ? n + 1 : 1;
            var kinds = new List<int>(count.Keys);
            kinds.Sort();
            foreach (int k in kinds) f.mix.Add(new VDKindWeight(k, count[k]));
            int cars = Mathf.Max(1, lane.cars.Count);
            switch (lane.type)
            {
                case VDLaneType.Loop:
                    f.mode = VDFleetMode.Evenly;
                    f.count = lane.cars.Count;
                    f.spacing = lane.LapLength / cars;
                    break;
                case VDLaneType.Line:
                case VDLaneType.Street:
                    f.mode = VDFleetMode.Platoons;
                    f.spacing = Mathf.Max(15f, lane.LapLength / cars - 5f);
                    break;
                case VDLaneType.Rail:
                {
                    var phases = new HashSet<float>();
                    foreach (var c in lane.cars) phases.Add(c.phase);
                    f.mode = VDFleetMode.Evenly;
                    f.trains = Mathf.Max(1, phases.Count);
                    f.carriages = Mathf.Max(1, lane.cars.Count / f.trains);
                    break;
                }
                default:
                    f.mode = VDFleetMode.Evenly;
                    f.count = Mathf.Max(1, lane.cars.Count);
                    break;
            }
        }

        static int PickKind(List<VDKindWeight> mix, System.Random rng)
        {
            float total = 0f;
            foreach (var m in mix) total += Mathf.Max(m.weight, 0f);
            if (mix.Count == 0 || total <= 0f) return 0;
            double r = rng.NextDouble() * total;
            foreach (var m in mix)
            {
                r -= Mathf.Max(m.weight, 0f);
                if (r < 0) return m.kind;
            }
            return mix[mix.Count - 1].kind;
        }

        static VDCar NewCar(VertexDriveVehicleSet set, int kind, float phase, System.Random rng)
        {
            var car = new VDCar { kind = kind, phase = Mathf.Repeat(phase, 1f), seed = (float)Math.Round(rng.NextDouble(), 5) };
            VDKind k = set != null && set.kinds.Count > 0 ? set.Kind(kind) : null;
            if (k != null && k.livery.a > 0f) car.paint = new Color(k.livery.r, k.livery.g, k.livery.b, 1f);
            else if (set != null && set.paints.Count > 0) car.paint = set.paints[rng.Next(set.paints.Count)];
            if (set != null && set.glows.Count > 0) car.glow = set.glows[rng.Next(set.glows.Count)];
            int flags = 0;
            if (k != null && k.underglowChance > 0f && rng.NextDouble() < k.underglowChance) flags |= 1;
            if (k != null && k.beamChance > 0f && rng.NextDouble() < k.beamChance) flags |= 2;
            car.flags = (VDCarFlags)flags;
            return car;
        }

        /// <summary>Replaces the lane's unlocked cars with a new fleet (locked cars stay). Signalled lanes are re-timed by
        /// the signal simulation afterwards (their cars become a periodic schedule drawn from these).</summary>
        public static string Populate(VertexDriveNetwork net, VDLane lane)
        {
            var f = lane.fleet;
            var set = net.vehicles;
            var rng = new System.Random(f.seed * 7919 + lane.id * 104729);
            var keep = lane.cars.FindAll(c => c.locked);
            var made = new List<VDCar>();
            if (f.mix.Count == 0) return lane.name + ": no vehicle mix";
            switch (lane.type)
            {
                case VDLaneType.Rail:
                {
                    // trains: evenly over the lap, every carriage of a train with the train's phase, seed and looks, the
                    // first carriage's middle half a pitch behind the train's front
                    int trains = Mathf.Max(1, f.trains), n = Mathf.Max(1, f.carriages);
                    for (int t = 0; t < trains; t++)
                    {
                        var proto = NewCar(set, PickKind(f.mix, rng), (float)t / trains, rng);
                        for (int c = 0; c < n; c++)
                        {
                            var car = proto.Clone();
                            car.offset = f.pitch * (c + 0.5f);
                            car.variant = c == 0 ? f.headVariant : (c == n - 1 ? f.tailVariant : f.midVariant);
                            made.Add(car);
                        }
                    }
                    break;
                }
                case VDLaneType.Line:
                case VDLaneType.Street:
                    if (f.mode == VDFleetMode.Platoons)
                    {
                        float L = Mathf.Max(lane.Length, 1f);
                        float spacing = Mathf.Max(f.spacing, 5f);
                        float s = (float)rng.NextDouble() * L, used = 0f;
                        int guard = 0;
                        while (used < L - spacing && guard++ < 10000)
                        {
                            int k = f.platoonSizes != null && f.platoonSizes.Length > 0 ? Mathf.Max(1, f.platoonSizes[rng.Next(f.platoonSizes.Length)]) : 1;
                            for (int j = 0; j < k; j++)
                            {
                                made.Add(NewCar(set, PickKind(f.mix, rng), s / L, rng));
                                float step = j < k - 1 ? Mathf.Lerp(f.platoonGap.x, f.platoonGap.y, (float)rng.NextDouble())
                                                       : spacing * k * Mathf.Lerp(f.platoonSpread.x, f.platoonSpread.y, (float)rng.NextDouble());
                                s += step; used += step;
                            }
                        }
                        break;
                    }
                    goto default;
                default:
                {
                    int n = f.count > 0 ? f.count : Mathf.Max(1, Mathf.RoundToInt(lane.LapLength / Mathf.Max(f.spacing, 1f)));
                    if (lane.type == VDLaneType.Hover || lane.type == VDLaneType.Dock) n = Mathf.Max(1, f.count);
                    for (int j = 0; j < n; j++)
                        made.Add(NewCar(set, PickKind(f.mix, rng), (float)j / n + Mathf.Lerp(-f.jitter, f.jitter, (float)rng.NextDouble()), rng));
                    break;
                }
            }
            lane.cars.Clear();
            lane.cars.AddRange(keep);
            lane.cars.AddRange(made);
            lane.cars.Sort((x, y) => x.phase != y.phase ? x.phase.CompareTo(y.phase) : x.offset.CompareTo(y.offset));
            return string.Format("{0}: {1} cars ({2} kept)", lane.name, lane.cars.Count, keep.Count);
        }

        /// <summary>Spreads the lane's cars evenly over the lap (keeps their order and looks).</summary>
        public static void SpreadEvenly(VDLane lane)
        {
            lane.cars.Sort((x, y) => x.phase.CompareTo(y.phase));
            int n = lane.cars.Count;
            float start = n > 0 ? lane.cars[0].phase : 0f;
            for (int i = 0; i < n; i++) lane.cars[i].phase = Mathf.Repeat(start + (float)i / n, 1f);
        }

        // ------------------------------------------------------------------ new lanes

        /// <summary>A new lane of a type with the planner's defaults, between a and b (lines / streets: start and end; docks:
        /// bay and far end; loops / hovers: centre a), added to the network and populated with the type's default mix.</summary>
        public static VDLane CreateLane(VertexDriveNetwork net, VDLaneType type, Vector3 a, Vector3 b, string name = null)
        {
            int n = net.lanes.FindAll(x => x.type == type).Count;
            var l = net.AddLane(type, string.IsNullOrEmpty(name) ? type.ToString().ToLowerInvariant() + " " + n : name);
            switch (type)
            {
                case VDLaneType.Line:
                case VDLaneType.Street:
                    if ((b - a).magnitude < 1f) b = a + Vector3.forward * 200f;
                    l.Start = a; l.End = b;
                    l.Weave = type == VDLaneType.Line ? 0.4f : 0f;
                    l.speed = l.baseSpeed = type == VDLaneType.Line ? 15f : 12f;
                    break;
                case VDLaneType.Loop:
                    l.a = new Vector4(a.x, a.z, 80f, 50f);
                    l.b = new Vector4(20f, 0f, a.y, 0.5f);
                    l.speed = l.baseSpeed = 13f;
                    l.fleet.mode = VDFleetMode.Evenly;
                    l.fleet.count = 4;
                    break;
                case VDLaneType.Hover:
                    l.a = new Vector4(a.x, a.y, a.z, 0.08f);
                    l.b = new Vector4(8f, 2f, 8f, 0f);
                    l.speed = 0f;
                    l.fleet.mode = VDFleetMode.Evenly;
                    l.fleet.count = 1;
                    break;
                case VDLaneType.Rail:
                    if ((b - a).magnitude < 1f) b = a + Vector3.forward * 200f;
                    l.points.Add(a); l.points.Add(b);
                    l.b = new Vector4(30f, 30f, 6f, 0.35f);                     // fade in, fade out, stop ramp, swing
                    l.speed = l.baseSpeed = 14f;
                    l.fleet.mode = VDFleetMode.Evenly;
                    l.fleet.trains = 1;
                    break;
                case VDLaneType.Dock:
                    l.a = new Vector4(a.x, a.y, a.z, 0f);
                    if ((b - a).magnitude < 1f) b = a + new Vector3(0f, 20f, 150f);
                    l.b = new Vector4(b.x, b.y, b.z, 4.5f);
                    l.lapPeriod = 150f;
                    l.speed = 60f;
                    l.fleet.mode = VDFleetMode.Evenly;
                    l.fleet.count = 1;
                    break;
            }
            l.fleet.mix = VDClassic.DefaultMix(type);
            if (type == VDLaneType.Rail && net.vehicles != null)
            {
                int train = net.vehicles.kinds.FindIndex(k => k.name == "train");
                if (train >= 0) l.fleet.mix = new List<VDKindWeight> { new VDKindWeight(train, 1f) };
            }
            if (net.vehicles != null) l.fleet.mix.RemoveAll(m => m.kind >= net.vehicles.kinds.Count);
            l.fleet.seed = l.id;
            if (net.vehicles != null && l.fleet.mix.Count > 0) Populate(net, l);
            if (type == VDLaneType.Rail) VDRail.FitLap(l);
            return l;
        }

        // ------------------------------------------------------------------ speed rules

        /// <summary>Lane speed = base speed x the product of every matching rule (signalled lanes, loops, hovers and docks
        /// keep their speed). Returns one line per changed lane.</summary>
        public static string ApplySpeedRules(VertexDriveNetwork net)
        {
            var report = new System.Text.StringBuilder();
            var factor = new Dictionary<VDLane, float>();
            foreach (var l in net.lanes) factor[l] = 1f;
            foreach (var rule in net.speedRules)
            {
                if (!rule.enabled) continue;
                var lanes = net.lanes.FindAll(l => l.type == VDLaneType.Line && (string.IsNullOrEmpty(rule.match) || l.name.StartsWith(rule.match, StringComparison.Ordinal)));
                if (rule.mode == VDSpeedRuleMode.Altitude)
                {
                    foreach (var l in lanes)
                    {
                        if (l.lapPeriod > 0f) continue;
                        float u = rule.maxY > rule.minY ? Mathf.Clamp01((l.Altitude - rule.minY) / (rule.maxY - rule.minY)) : 0f;
                        factor[l] *= Mathf.Lerp(rule.minFactor, rule.maxFactor, u);
                    }
                }
                else
                {
                    foreach (var stack in Stacks(lanes, rule.stackRadius))
                    {
                        var levels = new List<float>();
                        foreach (var l in stack) if (!levels.Exists(y => Mathf.Abs(y - l.Altitude) < 0.5f)) levels.Add(l.Altitude);
                        levels.Sort((x, y) => y.CompareTo(x));
                        foreach (var l in stack)
                        {
                            if (l.lapPeriod > 0f) continue;
                            if (Mathf.Abs(l.Altitude - levels[0]) < 0.5f) factor[l] *= rule.topFactor;
                            else if (levels.Count > 1 && Mathf.Abs(l.Altitude - levels[1]) < 0.5f) factor[l] *= rule.secondFactor;
                        }
                    }
                }
            }
            int changed = 0;
            foreach (var l in net.lanes)
            {
                if (l.type == VDLaneType.Hover || l.type == VDLaneType.Dock || l.type == VDLaneType.Rail) continue;
                if (l.baseSpeed <= 0f) l.baseSpeed = l.speed;
                if (l.lapPeriod > 0f) continue;
                float v = (float)Math.Round(l.baseSpeed * factor[l], 3);
                if (Mathf.Abs(v - l.speed) > 1e-4f)
                {
                    report.AppendFormat("{0} (y {1:F0}): {2:F1} -> {3:F1} m/s\n", l.name, l.Altitude, l.speed, v);
                    changed++;
                }
                l.speed = v;
            }
            return changed + " lanes changed\n" + report;
        }

        /// <summary>Stacks: parallel straight lanes (|dot| > 0.995) whose horizontal lines lie within `radius` of each other.</summary>
        public static List<List<VDLane>> Stacks(List<VDLane> lanes, float radius)
        {
            int n = lanes.Count;
            var parent = new int[n];
            for (int i = 0; i < n; i++) parent[i] = i;
            int Find(int i) { while (parent[i] != i) i = parent[i] = parent[parent[i]]; return i; }
            for (int i = 0; i < n; i++)
                for (int j = i + 1; j < n; j++)
                {
                    var di = new Vector2(lanes[i].b.x, lanes[i].b.z).normalized;
                    var dj = new Vector2(lanes[j].b.x, lanes[j].b.z).normalized;
                    if (Mathf.Abs(Vector2.Dot(di, dj)) < 0.995f) continue;
                    var pi = new Vector2(lanes[i].a.x, lanes[i].a.z);
                    var pj = new Vector2(lanes[j].a.x, lanes[j].a.z);
                    var w = pj - pi;
                    float perp = Mathf.Abs(w.x * di.y - w.y * di.x);
                    if (perp <= radius) parent[Find(i)] = Find(j);
                }
            var groups = new Dictionary<int, List<VDLane>>();
            for (int i = 0; i < n; i++)
            {
                int r = Find(i);
                if (!groups.TryGetValue(r, out var g)) groups[r] = g = new List<VDLane>();
                g.Add(lanes[i]);
            }
            return new List<List<VDLane>>(groups.Values);
        }
    }
}
