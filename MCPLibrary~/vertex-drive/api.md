---
id: vertex-drive/api
title: "OTT Vertex Drive scripting API through the MCP: VertexDriveAPI methods, lane types and the JSON formats"
kind: reference
summary: "OTTLabs.VertexDrive.VertexDriveAPI: static string-reporting methods that take asset paths. project/list {filter: VertexDriveAPI} shows them, project/call {name: VertexDriveAPI.<Method>, kwargs} runs one. Lane types 0 line, 1 loop, 2 street, 3 hover, 4 dock; planner and parking JSON are the formats."
tags: [vertex-drive, api, project-call, invoke_static, json, lanes]
packages: [de.ott-labs.ott-vertex-drive 0.1.4, de.ott-labs.ottlabs-mcp 1.14.0]
verified: 2026-10-20
source: OTT Vertex Drive README, Scripting
---

## Facts
- Discovery: `project/list {"filter": "VertexDriveAPI"}` (the methods carry `[McpTool]` descriptions);
  `project/call {"name": "VertexDriveAPI.Validate", "kwargs": {"networkPath": "Assets/.../Network.asset"}}`. The
  equivalent `editor/invoke_static` body needs the full type `OTTLabs.VertexDrive.VertexDriveAPI`. Every method
  returns a report string; errors name the missing asset.
- Assets: `CreateClassicSet(path)`, `CreateNetwork(path, vehicleSetPath, meshPath, rendererPath)`,
  `SetOutput(networkPath, meshPath, meshName, rendererPath, exportJsonPath)` (null keeps a value).
- Lanes: `AddLane(networkPath, type, name, ax, ay, az, bx, by, bz)`, `AddLine(networkPath, name, x0, y0, z0, x1, y1,
  z1, speed)`, `RemoveLanes(networkPath, name)`, `LockLanes(networkPath, namePrefix, locked)`.
- Rails (lane type 5): `AddRail(networkPath, name, points, radii, cornerRadius, closed, speed, fadeIn, fadeOut,
  stopRamp, swing, wheelbase)`, `SetRailStops(networkPath, laneName, stops, names, hidden)`, `PopulateRail(networkPath,
  laneName, trains, carriages, pitch, kindName, headVariant, midVariant, tailVariant, paint, glow)`,
  `RailPath(networkPath, laneName)` -> the dense path the trains ride ([[vertex-drive/rails-and-trains]]).
- JSON: `ImportLanes`, `ExportJson` (planner format: lanes `t, a, b, speed, speed0, name, P, sig`, cars `lane, kind,
  phase, seed, paint, glow, flags, st`, a `signals` block), `ImportParking`, `ExportParking` (parking format: `pads`,
  `cars` with `x, y, z, yaw, kind, seed, paint, glow, flags`, `landing` with `bay, yaw, far, hover, P, Tp, Ta, Td, Tl,
  To, phase, ...`). A build writes the export path's file in the network's export format.
- Planning: `Validate`, `Detect`, `Simulate`, `VerifyGaps`, `ApplySpeedRules`, `Clearance`, `PlanDocks(networkPath,
  namePrefix)`, `BackOffBays(networkPath, namePrefix, maxShift)`.
- Building: `Build`, `Showroom(networkPath, x, y, z, spacing, only)`, `ShowroomClear`, `Extents(vehicleSetPath)`,
  `CompareMeshes(pathA, pathB)`.
- Vehicles: `ExportBodies(vehicleSetPath, jsonPath)` and `ImportPulledBodies(vehicleSetPath, jsonPath, folder)` are
  the Blender round trip with `Tools~/blender_vehicles_import.py` and `blender_vehicles_pull.py`
  ([[pipeline/blender-roundtrip-overrides]]). Unity (x, y, z) = Blender (-x, z, -y).
- Editor: `OpenPlanner(networkPath, tab, laneName, time, cars, colour, frame)` (tab 0 Lanes / 1 Cars / 2 Signals / 3
  Vehicles / 4 Build; cars 0 none / 1 selected / 2 all; colour 0 type / 1 speed / 2 altitude / 3 signals),
  `OpenPlannerDriving(..., drive)`, `CarPosition(networkPath, laneName, index, t)` -> `x,y,z,fade,fx,fz`.
- Lane parameters as the shader reads them: line `a` = start xyz + length, `b` = direction xyz + weave; loop `a` =
  centre x, centre z, half sizes, `b` = corner radius, angle, y, wobble; street as line with hidden ends; hover `a` =
  centre + frequency, `b` = amplitude xyz + yaw; dock `a` = bay + yaw, `b` = far end + hover height, speed = seconds
  parked; rail `a` = its path in the lane data (number, points, length, stops), `b` = fade in, fade out (m), stop ramp
  (s), swing.
- Limits: six lane shapes; only a rail follows a free path (control points and arcs, 512 path points, 6 stops, one
  way, no switches); a landing approach is one straight line; at most two signal stops per car per
  lap; bodies cast and receive no shadows.

## Related
- [[vertex-drive/plan-and-build]]
- [[vertex-drive/landings-and-clearance]]
- [[mcp/project-editor-tools]]
