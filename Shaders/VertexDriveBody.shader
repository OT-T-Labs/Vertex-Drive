// MIT License - Copyright (c) 2026 Cyrus Otter - see LICENSE.md

Shader "OTT Labs/Vertex Drive/Body"
{
    // Bodies of OTT Vertex Drive traffic (submesh 0 of a built mesh). Vertices are in the vehicle's own space; the vertex
    // shader moves every vehicle along its lane (VertexDrive.cginc). Round parts carry smooth vertex normals in the
    // vehicle's space, turned with the vehicle; faces without one (zero normal: boxes) are flat shaded from screen
    // derivatives. Parts (uv0.x): 0 paint (clear coat reflecting the reflection probe), 1 glass, 2 head lights, 3 tail
    // lights, 4 underglow, 5 thrusters, 6 taxi sign, 7 police bar (red / blue), 8 amber markers, 9 LED screen (the sign
    // atlas, cycling), 10 / 11 / 12 navigation red / green / strobe, 13 lit windows, 14 dark trim, 15 rotors, 16 emergency
    // bar (blinks by side in the vertex colour). Lit by the main directional light and the ambient / light probes; a
    // distance haze and Unity fog apply. No shadows (the vertices move in the shader). The renderer must not be static.

    Properties
    {
        [NoScaleOffset] _VDData ("Lane Data (bound by the build)", 2D) = "black" {}
        [NoScaleOffset] _SignAtlas ("Sign Atlas (LED screens)", 2D) = "black" {}
        _SignCells  ("Sign Atlas Cells (columns, rows)", Vector) = (4, 5, 0, 0)
        _Emission   ("Light Brightness", Range(0, 6)) = 1.6
        _Coat       ("Clear Coat", Range(0, 1)) = 0.6
        _Direct     ("Direct Light", Range(0, 2)) = 1
        _Ambient    ("Ambient Light", Range(0, 4)) = 1
        _UnderLight ("Light from Below", Color) = (0.12, 0.14, 0.16, 1)
        _TimeOffset ("Time Offset (s, preview)", Float) = 0
        _TimeOverride ("Time Override (s, > 0 freezes the traffic, preview)", Float) = 0
        _TrafficDensity ("Traffic Density (share of vehicles shown)", Range(0, 1)) = 1
        _Debug      ("Debug (0 off, 1 kind, 2 part)", Range(0, 2)) = 0
        [Header(Distance haze)]
        _HazeColor  ("Haze Colour (alpha = amount)", Color) = (0.5, 0.55, 0.6, 0)
        _HazeRange  ("Haze Range (m)", Float) = 1200
        _LightReach ("Light Reach (x range)", Range(1, 4)) = 1.6
    }

    SubShader
    {
        Tags { "Queue" = "Geometry+20" "RenderType" = "Opaque" "DisableBatching" = "True" }
        Cull Back

        Pass
        {
            Tags { "LightMode" = "ForwardBase" }
            CGPROGRAM
            #pragma vertex vert
            #pragma fragment frag
            #pragma target 3.5
            #pragma multi_compile_fog
            #include "UnityCG.cginc"
            #include "Lighting.cginc"
            #include "VertexDrive.cginc"

            sampler2D _SignAtlas; float4 _SignCells;
            float _Emission, _Coat, _Direct, _Ambient, _TimeOffset, _TimeOverride, _Debug, _HazeRange, _LightReach;
            fixed4 _UnderLight, _HazeColor;

            struct appdata
            {
                float4 vertex : POSITION;
                float3 normal : NORMAL;        // smooth normal in the vehicle's space (zero = flat shaded)
                float4 color  : COLOR;
                float4 uv0    : TEXCOORD0;
                float vid     : TEXCOORD1;     // the vehicle's index into _VDData (lane A, B, C, S)
                float4 uv4    : TEXCOORD4;
                UNITY_VERTEX_INPUT_INSTANCE_ID
            };

            struct v2f
            {
                float4 pos  : SV_POSITION;
                float3 wp   : TEXCOORD0;
                float4 col  : TEXCOORD1;
                float4 part : TEXCOORD2;     // part, u, v, local x
                float4 info : TEXCOORD3;     // seed, kind, flags, brake
                float3 lp   : TEXCOORD4;     // vertex in the vehicle's own space
                float3 wn   : TEXCOORD5;     // world-space smooth normal (zero on flat parts)
                float park  : TEXCOORD6;
                UNITY_FOG_COORDS(7)
                UNITY_VERTEX_OUTPUT_STEREO
            };

            float h11(float x) { return frac(sin(x * 12.9898) * 43758.5453); }

            v2f vert(appdata v)
            {
                v2f o;
                UNITY_SETUP_INSTANCE_ID(v);
                UNITY_INITIALIZE_OUTPUT(v2f, o);
                UNITY_INITIALIZE_VERTEX_OUTPUT_STEREO(o);
                float4 A, B, C, S;
                vdLane(v.vid, A, B, C, S);
                CarFrame fr = carFrame(A, B, C, S, trafficTime(_TimeOverride, _TimeOffset));
                fr.fade *= trafficOn(v.uv4.w);
                float3 wp = mul(unity_ObjectToWorld, float4(carPoint(fr, v.vertex.xyz), 1.0)).xyz;
                o.pos = UnityWorldToClipPos(wp);
                o.wp = wp;
                o.col = v.color;
                o.part = float4(v.uv0.xyz, v.vertex.x);
                o.info = float4(C.w, v.uv4.x, v.uv4.y, fr.brake);
                o.lp = v.vertex.xyz;
                float3 n = fr.r * v.normal.x + fr.u * v.normal.y + fr.f * v.normal.z;
                o.wn = dot(v.normal, v.normal) > 0.25 ? UnityObjectToWorldNormal(n) : float3(0, 0, 0);
                o.park = fr.park;
                UNITY_TRANSFER_FOG(o, o.pos);
                return o;
            }

            float3 sky(float3 d, float mip) { return DecodeHDR(UNITY_SAMPLE_TEXCUBE_LOD(unity_SpecCube0, d, mip), unity_SpecCube0_HDR); }

            fixed4 frag(v2f i) : SV_Target
            {
                UNITY_SETUP_STEREO_EYE_INDEX_POST_VERTEX(i);
                float3 toF = i.wp - _WorldSpaceCameraPos;
                float dist = length(toF);
                float3 viewDir = toF / max(dist, 1e-3);
                float3 n = normalize(cross(ddy(i.wp), ddx(i.wp)));
                if (dot(n, viewDir) > 0.0) n = -n;
                if (dot(i.wn, i.wn) > 0.25) n = normalize(i.wn);
                float t = trafficTime(_TimeOverride, _TimeOffset);
                float seed = i.info.x;
                int part = (int)(i.part.x + 0.5);
                if (_Debug > 0.5)
                {
                    float k = _Debug < 1.5 ? i.info.y : i.part.x;
                    return fixed4(frac(k * 0.37), frac(k * 0.71 + 0.3), frac(k * 0.13 + 0.6), 1.0);
                }
                float3 base = i.col.rgb;
                float em = i.col.a;
                if (part == 2 || part == 5) em *= 1.0 - i.park;
                else if (part == 3) em *= lerp(1.0, 0.3, i.park);

                float cosv = saturate(dot(n, -viewDir));
                float fres = min(0.04 + 0.96 * pow(1.0 - cosv, 5.0), 0.5);
                float3 skyR = sky(reflect(viewDir, n), 1.5);
                float3 diffuse = ShadeSH9(float4(n, 1.0)) * _Ambient + _LightColor0.rgb * saturate(dot(n, _WorldSpaceLightPos0.xyz)) * _Direct;
                float3 surf = 0, light = 0;

                if (part == 0 || part == 14 || part == 15)
                {
                    float coat = part == 0 ? _Coat : 0.25;
                    surf = base * (diffuse + 0.012) + skyR * fres * coat;
                    surf += base * _UnderLight.rgb * saturate(-n.y);
                }
                else if (part == 1)
                {
                    surf = base + skyR * lerp(0.1, 0.9, fres) + float3(0.02, 0.05, 0.06) * 0.4;
                }
                else if (part == 7 || part == 16)
                {
                    float side = i.part.w < 0.0 ? 0.0 : 1.0;
                    float ph = frac(t * 2.2 + seed * 3.0);
                    float on = side < 0.5 ? step(ph, 0.5) : step(0.5, ph);
                    float3 bar = part == 7 ? lerp(float3(1.0, 0.08, 0.06), float3(0.15, 0.35, 1.0), side) : base;
                    light = bar * em * (0.08 + 0.92 * on) * (part == 16 ? 1.0 - i.park : 1.0);
                    surf = 0.02;
                }
                else if (part == 9)
                {
                    float cell = fmod(floor(t / 9.0 + seed * 5.0), _SignCells.x * _SignCells.y);
                    float2 suv = i.part.yz;
                    float u = frac(suv.x * 1.9 - t * 0.03);
                    float col = fmod(cell, _SignCells.x), row = floor(cell / _SignCells.x);
                    float2 auv = float2((col + u) / _SignCells.x, 1.0 - (row + 1.0 - suv.y) / _SignCells.y);
                    float pxm = 2.0 * dist / (unity_CameraProjection._m11 * _ScreenParams.y);
                    float3 img = tex2Dlod(_SignAtlas, float4(auv, 0, clamp(log2(pxm * 30.0), 0.0, 6.0))).rgb;
                    float2 g = frac(suv * float2(260.0, 70.0)) - 0.5;
                    float dots = lerp(0.65, 1.0 - smoothstep(0.3, 0.46, length(g)), 1.0 - smoothstep(0.02, 0.1, pxm));
                    float sweep = 1.0 + 0.25 * (1.0 - smoothstep(0.0, 0.04, abs(frac(t * 0.15) - suv.y)));
                    light = (img * 1.4 + float3(0.01, 0.02, 0.025)) * dots * sweep * em;
                    surf = 0.01;
                }
                else if (part == 10 || part == 11 || part == 12)
                {
                    float on = part == 12 ? step(frac(t / 1.6 + seed), 0.05) : step(frac(t * 0.9 + seed + (part == 11 ? 0.5 : 0.0)), 0.14);
                    light = base * em * (0.06 + 0.94 * on);
                }
                else if (part == 13)
                {
                    // cells in vehicle space; the seed goes in as a whole number (an interpolated constant in a sin hash
                    // flickers per pixel)
                    float w = h11(floor(i.lp.z * 0.7) + step(0.0, i.lp.x) * 7.0 + floor(i.lp.y * 0.7) * 13.0 + floor(seed * 91.0 + 0.5));
                    light = base * em * (0.4 + 0.6 * step(0.25, w));
                    surf = 0.01;
                }
                else
                {
                    float flick = part == 5 ? 0.85 + 0.15 * sin(t * trafficOmega(37.0) + seed * 50.0) * sin(t * trafficOmega(23.0)) : (part == 4 ? 0.85 + 0.15 * sin(t * trafficOmega(2.0) + seed * 10.0) : 1.0);
                    if (part == 3) flick *= 1.0 + 1.4 * i.info.w;
                    light = base * em * flick;
                    surf = base * 0.05;
                }

                float hz = (1.0 - exp(-pow(dist / max(_HazeRange, 1.0), 2.0) * 3.0)) * _HazeColor.a;
                float hzL = (1.0 - exp(-pow(dist / max(_HazeRange * _LightReach, 1.0), 2.0) * 3.0)) * _HazeColor.a;
                float3 c = lerp(surf, _HazeColor.rgb, hz) + light * _Emission * (1.0 - hzL);
                fixed4 res = fixed4(c, 1.0);
                UNITY_APPLY_FOG(i.fogCoord, res);
                return res;
            }
            ENDCG
        }
    }
    Fallback Off
}
