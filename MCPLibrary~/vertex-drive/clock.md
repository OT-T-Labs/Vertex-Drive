---
id: vertex-drive/clock
title: "Vertex Drive clock: one VertexDriveClock per scene, period 2400 s, every rate snapped to whole cycles"
kind: reference
summary: "Traffic time is _Time.y plus the global _Udon_TrafficClock, which the VertexDriveClock behaviour (sync None) keeps equal to the server time modulo 2400 s. Without it each player's traffic runs on their own time since joining. The preview and its Freeze the real traffic here toggle use _TimeOverride, 0 in a saved scene."
tags: [vertex-drive, clock, server-time, synchronization, udon, period]
symptoms:
  - two players see different cars at the same crossing
  - cars jump once every forty minutes
  - traffic in the editor runs from a different time than the planner preview
packages: [de.ott-labs.ott-vertex-drive 0.1.6, UdonSharp]
verified: 2026-10-20
source: OTT Vertex Drive (the clock of the Cyrus Apartment city)
---

## Facts
- `VertexDriveClock` (`Runtime/Udon/VertexDriveClock`, program asset in the package) sets the shader global
  `_Udon_TrafficClock` so that `trafficTime()` = server time modulo `period` (2400 s). It compares with
  `GetServerTimeInSeconds` every `checkSeconds`, snaps drift above `snapSeconds`, and needs no sync: every client
  computes the same offset. One per scene; a second one fights the first.
- Every rate the build writes (lap periods, signal cycles, weave, blink) is a whole number of cycles per period, so
  nothing jumps at the wrap; free lanes therefore run up to 2 % off their nominal speed. Signal cycles must divide the
  period and lap periods must be whole cycles (Validate checks both).
- `_TimeOverride` (material float) freezes the traffic at a time: the planner's **Freeze the real traffic here** sets it for the
  preview and clears it; a frozen value that reaches a saved material stops the traffic in the build
  ([[editor/edit-mode-shader-time]]).
- Edit mode: offset 0, bakes and renders see plain `_Time`. ClientSim's server clock starts near 0, so test a
  non-zero offset deliberately and confirm with two real clients ([[vrchat/clientsim-testing]]).
- Scripts that follow the cars on the CPU (engine sounds, probes) use the same clock and the same snapped rates:
  `VDMotion` is the CPU twin of the shader; `VertexDriveAPI.CarPosition` evaluates it.
- The shader side is `Shaders/VertexDriveClock.cginc` (`trafficTime`, `TRAFFIC_PERIOD`); a world that already has a
  server-time clock can forward its include to it instead of running two.

## Related
- [[vrchat/shared-clocks]]
- [[shaders/wind-and-time]]
- [[udon/program-assets-and-compile]]
- [[vertex-drive/plan-and-build]]
