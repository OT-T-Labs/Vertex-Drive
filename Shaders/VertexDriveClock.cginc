// MIT License - Copyright (c) 2026 Cyrus Otter - see LICENSE.md
//
// The shared traffic clock. The traffic is a pure function of time, so every player sees the same cars once they share a
// clock: VertexDriveClock (U#) sets the global _Udon_TrafficClock so that _Time.y + _Udon_TrafficClock = server time mod
// TRAFFIC_PERIOD (0 in the editor: unchanged). The clock steps back by one period when it wraps, so everything that runs on
// the traffic time is snapped to a whole number of cycles per period (trafficRate / trafficOmega): lane laps, signal
// cycles (keep the cycle a divisor of the period: 40 s), blinkers, bobs and drifts. Free lanes' speeds move by < 2 %.
#ifndef VERTEX_DRIVE_CLOCK_INCLUDED
#define VERTEX_DRIVE_CLOCK_INCLUDED

float _Udon_TrafficClock;
#define TRAFFIC_PERIOD 2400.0
float trafficRate(float r) { return max(round(r * TRAFFIC_PERIOD), 1.0) / TRAFFIC_PERIOD; }   // cycles per second
float trafficOmega(float w) { return 6.2831853 * trafficRate(w / 6.2831853); }             // radians per second
float trafficTime(float timeOverride, float timeOffset)
{
    return timeOverride > 0.0 ? timeOverride : _Time.y + timeOffset + _Udon_TrafficClock;
}

#endif
