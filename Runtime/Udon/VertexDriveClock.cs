// MIT License - Copyright (c) 2026 Cyrus Otter - see LICENSE.md
//
// The shared traffic clock of OTT Vertex Drive. The traffic is a pure function of time (lanes, phases and stops are baked
// into the mesh), so every player sees the same cars as soon as they share a clock. This behaviour sets the global shader
// float _Udon_TrafficClock so that _Time.y + _Udon_TrafficClock equals (server time mod period) on every client. No
// networking: Networking.GetServerTimeInSeconds is the instance's shared clock (a few tens of ms between clients), so late
// joiners line up by themselves and nothing is synced.
//   - Start: snap to the server clock. Every checkSeconds: compare again; a drift above snapSeconds snaps, smaller ones
//     are left alone (network jitter must not make the cars twitch).
//   - When the traffic time passes the period it steps back by exactly one period - seamless, because every motion rate in
//     the shaders is snapped to a whole number of cycles per period (VertexDriveClock.cginc).
// Other behaviours (engine sounds riding the cars) can read `offset`: traffic time = Time.timeSinceLevelLoad + offset.
// One clock per scene. In the editor (no Udon) the global stays 0 and the traffic runs on _Time.y.
using UdonSharp;
using UnityEngine;
using VRC.SDKBase;

namespace OTTLabs.VertexDrive.Udon
{
    [UdonBehaviourSyncMode(BehaviourSyncMode.None)]
    public class VertexDriveClock : UdonSharpBehaviour
    {
        [Tooltip("Seconds per traffic cycle: TRAFFIC_PERIOD in VertexDriveClock.cginc.")]
        public float period = 2400f;
        [Tooltip("Seconds between two comparisons with the server clock.")]
        public float checkSeconds = 5f;
        [Tooltip("A drift larger than this (s) snaps to the server clock; smaller ones are ignored.")]
        public float snapSeconds = 0.1f;

        [System.NonSerialized] public float offset;
        [System.NonSerialized] public bool synced;
        private int _id;

        private void Start()
        {
            _id = VRCShader.PropertyToID("_Udon_TrafficClock");
            _Check();
        }

        public void _Check()
        {
            double p = period;
            double target = Networking.GetServerTimeInSeconds() % p;
            if (target < 0.0) target += p;
            float local = Time.timeSinceLevelLoad;
            float err = (float)(target - (local + offset));
            err -= period * Mathf.Floor(err / period + 0.5f);                    // the short way round the wrap
            if (!synced || Mathf.Abs(err) > snapSeconds) { offset += err; synced = true; }
            float now = local + offset;
            if (now >= period) offset -= period;                                 // the wrap: one whole period back
            else if (now < 0f) offset += period;
            VRCShader.SetGlobalFloat(_id, offset);
            SendCustomEventDelayedSeconds(nameof(_Check), checkSeconds);
        }

        /// <summary>The traffic time now (s, 0..period).</summary>
        public float TrafficTime()
        {
            return Time.timeSinceLevelLoad + offset;
        }
    }
}
