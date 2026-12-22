// MIT License - Copyright (c) 2026 Cyrus Otter - see LICENSE.md

Shader "OTT Labs/Vertex Drive/Glow"
{
    // Lights of OTT Vertex Drive traffic (submesh 1 of a built mesh), additive. Sprites (kinds 0-5, 8) are camera-facing
    // quads around the light, expanded in view space: never smaller than _MinPixels (their energy spread, so far traffic
    // reads as fine light streams, not as blobs), stretched into a short trail along the direction of motion, head lights
    // brighter when the car points at the viewer and tail lights when it points away. Kinds: 0 head, 1 tail, 2 steady
    // (taxi sign, markers, underglow halo), 3 navigation blink, 4 strobe, 5 police / emergency (alternating), 8 thruster.
    // Beams (6 head light cones, 7 sweeping searchlights) are crossed quads in the vehicle's space, soft across and
    // along, with optional noise (rain) in them; head light beams only near the viewer. Distance haze and Unity fog fade
    // the lights toward black.

    Properties
    {
        [NoScaleOffset] _VDData ("Lane Data (bound by the build)", 2D) = "black" {}
        _Gain       ("Brightness", Range(0, 8)) = 2.2
        _MinPixels  ("Minimum Size (pixels)", Range(0.5, 6)) = 1.8
        _Floor      ("Far Brightness Floor", Range(0, 1)) = 0.16
        _Trail      ("Motion Trail (s)", Range(0, 0.3)) = 0.06
        _BeamGain   ("Beam Brightness", Range(0, 4)) = 1.0
        _BeamRange  ("Head Light Beam Range (m)", Float) = 260
        [NoScaleOffset] _BeamNoise ("Beam Noise (alpha: rain streaks; gray = none)", 2D) = "gray" {}
        _TimeOffset ("Time Offset (s, preview)", Float) = 0
        _TimeOverride ("Time Override (s, > 0 freezes the traffic, preview)", Float) = 0
        _TrafficDensity ("Traffic Density (share of vehicles shown)", Range(0, 1)) = 1
        [Header(Distance haze)]
        _HazeAmount ("Haze Amount", Range(0, 1)) = 0
        _HazeRange  ("Haze Range (m)", Float) = 1200
        _LightReach ("Light Reach (x range)", Range(1, 4)) = 1.6
    }

    SubShader
    {
        Tags { "Queue" = "Transparent-17" "RenderType" = "Transparent" "IgnoreProjector" = "True" "DisableBatching" = "True" }
        Blend One One
        ZWrite Off
        Cull Off

        Pass
        {
            CGPROGRAM
            #pragma vertex vert
            #pragma fragment frag
            #pragma target 3.5
            #pragma multi_compile_fog
            #include "UnityCG.cginc"
            #include "VertexDrive.cginc"

            float _Gain, _MinPixels, _Floor, _Trail, _BeamGain, _BeamRange, _TimeOffset, _TimeOverride;
            float _HazeAmount, _HazeRange, _LightReach;
            sampler2D _BeamNoise;

            struct appdata
            {
                float4 vertex : POSITION;
                float3 normal : NORMAL;       // the light's anchor (beams)
                float4 color  : COLOR;
                float4 uv0    : TEXCOORD0;    // kind, corner / side, corner / along, size
                float vid     : TEXCOORD1;    // the vehicle's index into _VDData (lane A, B, C, S)
                float4 uv4    : TEXCOORD4;    // facing, blink phase, beam length, rank
                UNITY_VERTEX_INPUT_INSTANCE_ID
            };

            struct v2f
            {
                float4 pos  : SV_POSITION;
                float4 uv   : TEXCOORD0;      // xy corner or (side, along), z kind, w beam flag
                float3 col  : TEXCOORD1;
                float3 wp   : TEXCOORD2;
                UNITY_FOG_COORDS(3)
                UNITY_VERTEX_OUTPUT_STEREO
            };

            float fade(float dist)
            {
                return 1.0 - (1.0 - exp(-pow(dist / max(_HazeRange * _LightReach, 1.0), 2.0) * 3.0)) * _HazeAmount;
            }

            float3 toWorld(float3 p) { return mul(unity_ObjectToWorld, float4(p, 1.0)).xyz; }

            v2f vert(appdata v)
            {
                v2f o;
                UNITY_SETUP_INSTANCE_ID(v);
                UNITY_INITIALIZE_OUTPUT(v2f, o);
                UNITY_INITIALIZE_VERTEX_OUTPUT_STEREO(o);
                float t = trafficTime(_TimeOverride, _TimeOffset);
                float4 A, B, C, S;
                vdLane(v.vid, A, B, C, S);
                CarFrame fr = carFrame(A, B, C, S, t);
                if (trafficOn(v.uv4.w) < 0.5)
                {
                    o.pos = float4(0.0, 0.0, 0.0, 1.0);    // thinned out by the density: a degenerate quad
                    return o;
                }
                float kind = v.uv0.x;
                float seed = C.w;
                float inten = v.color.a * fr.fade;
                if (kind < 0.5 || (kind > 5.5 && kind < 6.5) || kind > 7.5) inten *= 1.0 - fr.park;
                else if (kind > 0.5 && kind < 1.5) inten *= lerp(1.0, 0.3, fr.park);

                if (kind > 5.5 && kind < 7.5)
                {
                    float3 lp = v.vertex.xyz;
                    if (kind > 6.5)
                    {
                        float a = 0.6 * sin(t * trafficOmega(0.21) + v.uv4.y * 6.2831853 + seed * 10.0);
                        float3 d = lp - v.normal;
                        lp = v.normal + float3(d.x * cos(a) + d.z * sin(a), d.y, -d.x * sin(a) + d.z * cos(a));
                    }
                    float3 wp = toWorld(carPoint(fr, lp));
                    float dist = distance(wp, _WorldSpaceCameraPos);
                    float near = kind < 6.5 ? 1.0 - smoothstep(_BeamRange * 0.6, _BeamRange, dist) : 1.0;
                    o.pos = UnityWorldToClipPos(wp);
                    o.uv = float4(v.uv0.yz, kind, 1.0);
                    o.col = v.color.rgb * inten * _BeamGain * near * fade(dist);
                    o.wp = wp;
                    UNITY_TRANSFER_FOG(o, o.pos);
                    return o;
                }

                float3 c = toWorld(carPoint(fr, v.vertex.xyz));
                float3 cv = mul(UNITY_MATRIX_V, float4(c, 1.0)).xyz;
                float dist = max(-cv.z, 0.01);
                float pxm = 2.0 * dist / (unity_CameraProjection._m11 * _ScreenParams.y);
                float size = v.uv0.w;
                float sz = max(size, _MinPixels * pxm);
                float kE = max(size * size / (sz * sz), _Floor);
                float3 fw = mul((float3x3)unity_ObjectToWorld, fr.f);
                float3 fv = mul((float3x3)UNITY_MATRIX_V, fw);
                float ml = length(fv.xy);
                float2 md = ml > 1e-4 ? fv.xy / ml : float2(1, 0);
                float2 mp = float2(-md.y, md.x);
                float stretch = min(1.0 + fr.spd * _Trail * ml / sz, 5.0);
                float2 off = (v.uv0.y * md * stretch + v.uv0.z * mp) * sz - md * (stretch - 1.0) * sz;
                cv.xy += off;
                o.pos = mul(UNITY_MATRIX_P, float4(cv, 1.0));
                float3 toCam = normalize(_WorldSpaceCameraPos - c);
                float facing = v.uv4.x;
                float3 fN = normalize(fw);
                float dirK = facing > 0.5 ? pow(saturate(dot(fN, toCam)), 2.0) : (facing < -0.5 ? pow(saturate(dot(-fN, toCam)), 2.0) : 1.0);
                float dirMul = abs(facing) > 0.5 ? 0.3 + 1.2 * dirK : 1.0;
                if (kind > 0.5 && kind < 1.5) dirMul *= 1.0 + 1.6 * fr.brake;
                float ph = v.uv4.y + seed;
                float on = 1.0;
                if (kind > 2.5 && kind < 3.5) on = 0.06 + 0.94 * step(frac(t * 0.9 + ph), 0.14);
                else if (kind > 3.5 && kind < 4.5) { float s = frac(t / 1.6 + ph); on = step(s, 0.04) + step(0.12, s) * step(s, 0.16); }
                else if (kind > 4.5 && kind < 5.5) on = 0.05 + 0.95 * step(frac(t * 2.2 + ph), 0.5);
                else if (kind > 7.5) on = 0.8 + 0.2 * sin(t * trafficOmega(31.0) + seed * 40.0);
                o.uv = float4(v.uv0.yz, kind, 0.0);
                o.col = v.color.rgb * inten * kE * dirMul * on * _Gain * fade(dist);
                o.wp = c;
                UNITY_TRANSFER_FOG(o, o.pos);
                return o;
            }

            fixed4 frag(v2f i) : SV_Target
            {
                UNITY_SETUP_STEREO_EYE_INDEX_POST_VERTEX(i);
                fixed4 res;
                if (i.uv.w > 0.5)
                {
                    float side = abs(i.uv.x), along = i.uv.y;
                    float a = pow(saturate(1.0 - side), 2.0) * pow(saturate(1.0 - along), 1.3) * smoothstep(0.0, 0.04, along);
                    float rain = tex2D(_BeamNoise, float2(i.wp.x * 0.07 + i.wp.z * 0.05, i.wp.y * 0.02 + _Time.y * 0.9)).a;
                    res = fixed4(i.col * a * (0.55 + 0.9 * rain), 1.0);
                }
                else
                {
                    float d2 = dot(i.uv.xy, i.uv.xy);
                    float a = (exp(-d2 * 7.0) + 0.08 * exp(-d2 * 1.6)) * saturate(1.0 - d2);
                    res = fixed4(i.col * a, 1.0);
                }
                UNITY_APPLY_FOG_COLOR(i.fogCoord, res, fixed4(0, 0, 0, 0));
                return res;
            }
            ENDCG
        }
    }
    Fallback Off
}
