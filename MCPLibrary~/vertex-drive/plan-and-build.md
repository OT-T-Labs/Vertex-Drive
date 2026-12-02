---
id: vertex-drive/plan-and-build
title: "Plan and build vertex-shader traffic with OTT Vertex Drive"
kind: workflow
summary: "Create a vehicle set and a network, add lanes (line, loop, street, hover, dock), Validate, plan the signals (Detect, Simulate, VerifyGaps), apply speed rules, Build, and add one VertexDriveClock to the scene. The network asset is the source of truth; never edit the exported JSON by hand."
tags: [vertex-drive, traffic, planner, lanes, signals, build, vehicles]
symptoms:
  - thousands of moving vehicles are wanted at the cost of one renderer
  - traffic has to look the same for every player without networking per car
packages: [de.ott-labs.ott-vertex-drive 0.1.5, de.ott-labs.ottlabs-mcp 1.14.0]
verified: 2026-10-26
source: OTT Vertex Drive (Cyrus Apartment city, 74 lanes, 1485 cars)
---

## When
A world needs flying or driving traffic: many vehicles, no Udon per car, identical for all players. Planning is
editor-only; at runtime only the mesh, its materials and the clock behaviour remain.

## Steps
1. **Assets.** `project/call {"name": "VertexDriveAPI.CreateClassicSet", "args": ["Assets/Traffic/Vehicles.asset"]}`,
   then `VertexDriveAPI.CreateNetwork` with `kwargs` `path`, `vehicleSetPath`, `meshPath` (the mesh asset the build
   writes) and `rendererPath` (the scene object that draws it). The planner's **New** button does the same.
2. **Lanes.** `VertexDriveAPI.AddLane {networkPath, type, name, ax, ay, az, bx, by, bz}`: type 0 line (a start, b end),
   1 loop (a centre, b corner), 2 street (a start, b end, both ends hidden in solids), 3 hover (a centre; no amplitude
   = a parked car), 4 dock (a bay, b far end of the approach). A rail (type 5, trains on a path through control
   points) has methods of its own: [[vertex-drive/rails-and-trains]]. New lanes are populated with the default kind mix at
   once. Or draw them in the planner (`VertexDriveAPI.OpenPlanner`, tab 0) and import a planner JSON with
   `ImportLanes`.
3. **Validate** (`VertexDriveAPI.Validate`): `0 errors, 0 warnings` means buildable. Notes about shared lane names are
   harmless; the corridor defaults to the name.
4. **Signals.** `Detect` lists the intersections; `Simulate` runs the queues and writes periodic stops into the cars;
   `VerifyGaps` replays the stops like the shader and reports the smallest gap. Lap periods must be whole signal
   cycles and the cycle must divide the clock period; Validate says when they do not. A crossing that was signalled
   before keeps its phase offset on a re-run (`redrawOffsets` draws new ones); everything built from an earlier export
   (lane lights, countdowns, sound data) must still be rebuilt after a simulation, because the stops and queues change.
5. **Speeds.** Set the altitude and top-of-stack rules on the network, then `ApplySpeedRules` (every lane recomputed
   from its base speed). Signalled lanes keep their speed.
6. **Build** (`VertexDriveAPI.Build`): writes the mesh with its lane data texture, binds the materials and creates or
   updates the renderer; with an export path set it also writes the planner JSON for downstream tools (lane markings,
   sounds). Set the mesh bounds in the Build tab first ([[vertex-drive/renderer-bounds-and-static]]).
7. **Clock.** One empty GameObject with an UdonBehaviour whose program source is `Runtime/Udon/VertexDriveClock`.
   Without it every player's traffic runs on their own time since joining ([[vertex-drive/clock]]).
8. **Check in the editor.** `VertexDriveAPI.OpenPlannerDriving {..., "drive": true}` freezes the rendered traffic at the
   preview time, so the planner's car boxes and the real cars line up; `CarPosition` gives one car's world position
   for a render or a probe.
9. **Landings and clearance** against real geometry: [[vertex-drive/landings-and-clearance]].

## Pitfalls
- The network asset is the source of truth. Downstream JSON (lanes, parking) is rebuilt on every build; hand edits are
  lost. Re-imports keep only lanes that are locked (`LockLanes`).
- Build traffic before parked cars or a showroom that share its materials: the first build owns the material, later
  ones get copies ([[vertex-drive/lane-data-texture]]).
- Every rate is snapped to whole cycles per clock period (2400 s), so free lanes run up to 2 % off their nominal speed.
  That is by design; a term that is not snapped jumps at the wrap.
- Bodies cast and receive no shadows; the renderer must not be static ([[vertex-drive/renderer-bounds-and-static]]).
- Resizing bodies (a variant's `scale`, 0.1.2): measure the kind's extent again over the variants that queue (not the
  long ones), then `Simulate` and `VerifyGaps` - the old stops overlap longer bodies. A body longer than a dock bay needs
  a forced variant on the parked and dock cars; taller ones may touch the pads' fixtures: `Clearance`, `BackOffBays`.
- Derived assets fall behind silently: a lane-light mesh built from an earlier export shows the old phases while the
  cars stop on the new ones (seen 2026-10-27: 44 % of the stop-line crossings happened on a red light). Subscribe to
  `VDBuild.Built` and rebuild them after every build, and compare their baked offsets with the export in a check.

## Related
- [[vertex-drive/api]]
- [[mcp/project-editor-tools]]
- [[vrchat/shared-clocks]]
