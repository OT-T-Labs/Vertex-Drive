---
id: vertex-drive/rails-and-trains
title: "Trains on a rail with Vertex Drive: AddRail, SetRailStops, PopulateRail, and building the rail from the same path"
kind: recipe
summary: "A rail lane (type 5) is control points joined by straight legs and arcs; trains are carriages sharing one phase with an offset each, standing at up to 6 stops. Build the lane with AddRail, the stops with SetRailStops (fits the lap), the trains with PopulateRail, read the dense path with RailPath and build the rail's own geometry from exactly those points."
tags: [vertex-drive, rail, train, monorail, stops, stations, lap-period, clearance]
symptoms:
  - trains should follow a rail through curves and grades instead of a straight lane
  - a train stretches or its carriages overlap while it stops
  - the carriages hang beside or through the rail mesh in a curve
  - a train jumps where a circuit closes, or vanishes before the end of an open rail
  - a carriage clips a platform edge behind a curve
packages: [de.ott-labs.ott-vertex-drive 0.1.5]
verified: 2026-12-02
source: OTT Vertex Drive (two suspended monorail lines, 1576 m and 1135 m, 6 trains of 3 carriages, 4 stops; an open 673 m line with one stop out of a depot, Unity 6000.0.67f1)
---

## Goal
Trains that ride a rail through turns, climbs and dives, stop at stations with every player seeing the same train at
the same place, and hang exactly on the rail geometry you build for them.

## Method
1. **The lane.** `VertexDriveAPI.AddRail {networkPath, name, points, radii, cornerRadius, closed, speed, fadeIn, fadeOut,
   stopRamp, swing, wheelbase}`: `points` = x, y, z per control point, `radii` = one corner radius per point (null or
   0 = `cornerRadius`). Every corner becomes an arc in the plane of its two legs, so a change of height is rounded
   like a turn. The lane path is where the vehicle's ORIGIN runs: a body modelled below its origin hangs under the
   rail, one modelled above rides on it.
2. **The stops.** `SetRailStops {networkPath, laneName, stops, names, hidden}`: `stops` = x, y, z, dwell seconds per
   stop; the train's FRONT stands where the path comes closest to the point. It fits the lap period afterwards:
   open rails get the shortest whole seconds that divide the clock period (2400 s) and hold run + stops + the train's
   length + `hidden` seconds; circuits get the speed that makes run + stops exactly one lap.
3. **The trains.** `PopulateRail {networkPath, laneName, trains, carriages, pitch, kindName, head, mid, tail, paint,
   glow}`: `pitch` = metres between carriage middles, `head` / `mid` / `tail` = the kind's body variants for the
   first, middle and last carriage (-1 = from the seed). The kind needs model bodies (no procedural train body).
4. **The rail's geometry.** `RailPath {networkPath, laneName}` prints the dense path (x, y, z, metres per line, stops
   as "stop metres delay"). Build the beam, supports and platforms from exactly these points: the trains then lie on
   it to 0.1 mm. A generator that makes the path itself must repeat `VDRail.Densify` to the letter (arc chords of at
   most 3 degrees and 4 m, tangent length capped at half the shorter leg) and should compare its points with RailPath.
5. `Validate`, then `Clearance` with the rail's own mesh and the stations among the obstacles, then `Build`.

## Pitfalls
- **A carriage swings out where the rail curves** (pendulum by the speed it really has, eased into at most 15 degrees
  at `swing` 1; 0.3 to 0.5 looks calm). The curve is measured over the track behind the front bogie, half the
  wheelbase plus 0.7 s of travel to each side, so the swing builds up once the front bogie is in the curve and fades
  out over wheelbase/2 + 1.4 s x speed past the curve's end (about 18 m at 38 km/h). A platform on the outside of a curve
  must start that far after it; Clearance sweeps the swung body. Shader (`railSwing`), `VDRail.Swing` and Clearance
  share the formula - change all three together.
- The carriage stands on the CHORD between its two bogies (`wheelbase`): in a curve of radius R its middle lies
  wheelbase^2 / (8 R) inside the path. Rigid bogie plates beside a beam need that much air.
- A rail runs one way. Open rails: both ends must be out of sight (fog, a tunnel, a depot, far away) - the train
  appears and vanishes there and waits hidden for the rest of the lap. A line that should start at a stop needs a
  building the train comes out of. `fadeIn` / `fadeOut` are metres.
- The first stop needs speed x ramp / 2 metres of path before it, two stops speed x ramp between them.
- 512 path points and 6 stops per lane; a longer path cuts its arcs coarser (Validate warns).
- A lap period that does not divide the clock period runs the trains slightly off their speed (Validate: info).
- The trains' renderer is a separate build: its materials become copies bound to its own lane data texture
  ([[vertex-drive/lane-data-texture]]), and a `_TrafficDensity` property block set on the traffic renderer does not
  reach it.

## Check
`RailPath` against the geometry's own points (same count, same length); a render frozen at a time when a train stands
at a stop (the planner's Freeze the real traffic here, or the project's own time override); `Clearance` = 0 errors.

## Related
- [[vertex-drive/plan-and-build]]
- [[vertex-drive/landings-and-clearance]]
- [[vertex-drive/clock]]
- [[vertex-drive/api]]
