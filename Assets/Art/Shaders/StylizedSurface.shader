// Lit surface textured in metres of the object's own box, so stretched cubes don't stretch the texture.
Shader "Breakpoint/StylizedSurface"
{
    Properties
    {
        _BaseMap ("Color", 2D) = "white" {}
        [Normal] _BumpMap ("Normal", 2D) = "bump" {}
        _BumpScale ("Relief strength", Range(0,5)) = 1
        _CellVariation ("Per-tile variation (shade + mirror)", Range(0,1)) = 0
        _MacroVariation ("Wide shade patches", Range(0,0.5)) = 0
        _OcclusionMap ("Occlusion", 2D) = "white" {}
        _BaseColor ("Tint", Color) = (1,1,1,1)
        _TileSize ("Tile size in metres (x, y)", Vector) = (1,1,0,0)
        _Smoothness ("Smoothness", Range(0,1)) = 0.05
        _SnowAmount ("Snow coverage", Range(0,1)) = 0
        [HDR] _EmissionColor ("Emission", Color) = (0,0,0,0)
        _TrailStrength ("Snow trail strength", Range(0,1)) = 0
        [NoScaleOffset] _GroundSnowMap ("Ground snow depth (world map)", 2D) = "black" {}
        _GroundSnowSize ("Ground snow map size in metres, 0 = off", Float) = 0
    }
    SubShader
    {
        Tags { "RenderType"="Opaque" "RenderPipeline"="UniversalPipeline" }
        HLSLINCLUDE
        #include "Packages/com.unity.render-pipelines.universal/ShaderLibrary/Core.hlsl"
        CBUFFER_START(UnityPerMaterial)
            half4 _BaseColor;
            float4 _TileSize;
            half4 _EmissionColor;
            half _Smoothness;
            half _BumpScale;
            half _CellVariation;
            half _MacroVariation;
            half _SnowAmount;
            half _TrailStrength;
            float _GroundSnowSize;
        CBUFFER_END
        ENDHLSL

        Pass
        {
            Name "Forward"
            Tags { "LightMode"="UniversalForwardOnly" }

            HLSLPROGRAM
            #pragma vertex Vert
            #pragma fragment Frag
            #pragma target 3.5
            #pragma multi_compile _ _MAIN_LIGHT_SHADOWS _MAIN_LIGHT_SHADOWS_CASCADE _MAIN_LIGHT_SHADOWS_SCREEN
            #pragma multi_compile _ _ADDITIONAL_LIGHTS
            #pragma multi_compile _ _CLUSTER_LIGHT_LOOP
            #pragma multi_compile_fragment _ _ADDITIONAL_LIGHT_SHADOWS
            #pragma multi_compile_fragment _ _SHADOWS_SOFT _SHADOWS_SOFT_LOW _SHADOWS_SOFT_MEDIUM _SHADOWS_SOFT_HIGH
            #pragma multi_compile_fragment _ _SCREEN_SPACE_OCCLUSION
            #pragma multi_compile_fog
            #pragma multi_compile_instancing
            #include "WinterToonLighting.hlsl"

            TEXTURE2D(_BaseMap); SAMPLER(sampler_BaseMap);
            TEXTURE2D(_BumpMap); SAMPLER(sampler_BumpMap);
            TEXTURE2D(_OcclusionMap); SAMPLER(sampler_OcclusionMap);
            TEXTURE2D(_SnowTrailTex);
            TEXTURE2D(_GroundSnowMap);
            float4 _SnowTrailArea;

            struct Attributes
            {
                float4 positionOS : POSITION;
                float3 normalOS : NORMAL;
                UNITY_VERTEX_INPUT_INSTANCE_ID
            };

            struct Varyings
            {
                float4 positionCS : SV_POSITION;
                float3 positionWS : TEXCOORD0;
                float3 boxPos : TEXCOORD1;      // metres from the box's lower corner
                float3 boxNormal : TEXCOORD2;
                half fog : TEXCOORD3;
                float3 normalWS : TEXCOORD4;
                UNITY_VERTEX_INPUT_INSTANCE_ID
                UNITY_VERTEX_OUTPUT_STEREO
            };

            float Hash(float2 p)
            {
                float3 q = frac(p.xyx * 0.1031);
                q += dot(q, q.yzx + 33.33);
                return frac((q.x + q.y) * q.z);
            }

            float Noise(float2 p)
            {
                float2 i = floor(p), f = frac(p);
                f = f * f * (3 - 2 * f);
                return lerp(lerp(Hash(i), Hash(i + float2(1, 0)), f.x), lerp(Hash(i + float2(0, 1)), Hash(i + 1), f.x), f.y);
            }

            Varyings Vert(Attributes i)
            {
                UNITY_SETUP_INSTANCE_ID(i);
                Varyings o = (Varyings)0;
                UNITY_TRANSFER_INSTANCE_ID(i, o);
                UNITY_INITIALIZE_VERTEX_OUTPUT_STEREO(o);
                float4x4 m = GetObjectToWorldMatrix();
                float3 scale = float3(length(m._m00_m10_m20), length(m._m01_m11_m21), length(m._m02_m12_m22));
                o.positionWS = TransformObjectToWorld(i.positionOS.xyz);
                o.positionCS = TransformWorldToHClip(o.positionWS);
                o.boxPos = (i.positionOS.xyz + 0.5) * scale;
                o.boxNormal = i.normalOS / scale; // true slope, also on stretched boxes
                o.normalWS = TransformObjectToWorldNormal(i.normalOS);
                o.fog = ComputeFogFactor(o.positionCS.z);
                return o;
            }

            half4 Frag(Varyings i) : SV_Target
            {
                UNITY_SETUP_INSTANCE_ID(i);
                UNITY_SETUP_STEREO_EYE_INDEX_POST_VERTEX(i);
                // Cube faces only: pick the face's plane instead of blending three.
                float3 n = i.boxNormal, a = abs(n);
                float2 uv; float3 t, b, face;
                if (a.y > a.x && a.y > a.z) { uv = i.boxPos.xz / _TileSize.x; t = float3(1,0,0); b = float3(0,0,1); face = float3(0, sign(n.y), 0); }
                else if (a.x > a.z) { uv = i.boxPos.zy / _TileSize.xy; t = float3(0,0,1); b = float3(0,1,0); face = float3(sign(n.x), 0, 0); }
                else { uv = i.boxPos.xy / _TileSize.xy; t = float3(1,0,0); b = float3(0,1,0); face = float3(0, 0, sign(n.z)); }

                // Each tile gets its own shade and may be mirrored; gradients come from the unmirrored uv so edges stay clean.
                float2 dx = ddx(uv), dy = ddy(uv);
                float2 cell = floor(uv) + floor(GetObjectToWorldMatrix()._m03_m23 * 7) + face.xz * 17 + face.y * 31;
                float shade = 1 + (Hash(cell) - 0.5) * 0.6 * _CellVariation;
                if (Hash(cell + 5.3) < 0.5 * _CellVariation)
                {
                    uv.x = floor(uv.x) + 1 - frac(uv.x); dx.x = -dx.x; dy.x = -dy.x; t = -t;
                }
                // Wide patches in world space, so they ignore the tile grid.
                float2 world = i.positionWS.xz + i.positionWS.y * 0.7;
                shade *= 1 + (Noise(world / 6) * 0.7 + Noise(world / 2.3) * 0.3 - 0.5) * 2 * _MacroVariation;

                float3 surfaceNormal = normalize(i.normalWS);
                half3 ts = UnpackNormalScale(SAMPLE_TEXTURE2D_GRAD(_BumpMap, sampler_BumpMap, uv, dx, dy), _BumpScale);
                float3 normalWS = normalize(TransformObjectToWorldDir(t) * ts.x + TransformObjectToWorldDir(b) * ts.y
                                            + surfaceNormal * ts.z);

                half3 albedo = SAMPLE_TEXTURE2D_GRAD(_BaseMap, sampler_BaseMap, uv, dx, dy).rgb * _BaseColor.rgb * shade;
                half faded = Hash(cell + 11.7) * 0.6 * _CellVariation;
                albedo = lerp(albedo, dot(albedo, half3(0.3, 0.6, 0.1)), faded);
                half occlusion = SAMPLE_TEXTURE2D_GRAD(_OcclusionMap, sampler_OcclusionMap, uv, dx, dy).r;

                float up = surfaceNormal.y;
                float drift = Noise(world * 0.47) * 0.71 + Noise(world * 3.8) * 0.29;
                float snowEdge = up + (drift - 0.5) * 0.8 - lerp(1.42, 0.68, _SnowAmount);
                half snow = smoothstep(-0.04, 0.04, snowEdge) * smoothstep(0, 0.1, _SnowAmount);

                // Snow lying on low floors and climbing a little up wall bases, ragged at the edge.
                if (_GroundSnowSize > 0 && i.positionWS.y < 0.6)
                {
                    float2 ground = i.positionWS.xz;
                    half depth = SAMPLE_TEXTURE2D_LOD(_GroundSnowMap, sampler_LinearClamp, ground / _GroundSnowSize + 0.5 * 0.25 / _GroundSnowSize, 0).r;
                    half rough = Noise(ground * 1.7) * 0.5 + Noise(ground * 5.3) * 0.32 + Noise(ground * 17) * 0.18;
                    // Joints fill first, raised stone and plank faces last.
                    half lying = depth + (rough - 0.5) * 0.75 + (1 - occlusion) * 0.25;
                    half flatSnow = smoothstep(0.47, 0.56, lying) * 0.9 + smoothstep(0.3, 0.5, lying) * 0.1;
                    flatSnow *= smoothstep(0.5, 0.75, up) * (1 - smoothstep(0.2, 0.32, i.positionWS.y));
                    float along = dot(ground, float2(1, 1));
                    half climb = depth * (0.03 + 0.3 * Noise(float2(along * 1.3, 3.7)) * Noise(float2(along * 4.1, 9.1)));
                    half wallSnow = depth * (1 - smoothstep(climb, climb + 0.05, i.positionWS.y)) * (1 - smoothstep(0.5, 0.75, up))
                                  * smoothstep(-0.01, 0.01, i.positionWS.y); // not down bridge beams
                    snow = max(snow, max(flatSnow, wallSnow));
                    normalWS = normalize(lerp(normalWS, surfaceNormal, snow));
                    occlusion = lerp(occlusion, 1, snow);
                }
                half3 lighting = WinterLighting(i.positionWS, i.positionCS, normalWS, occlusion, _Smoothness);

                // Cap lit snow at a cool off-white while retaining the shadow and middle bands.
                half3 snowColor = half3(0.80, 0.85, 0.93);
                #if !defined(UNITY_COLORSPACE_GAMMA)
                    snowColor = SRGBToLinear(snowColor);
                #endif
                half3 snowLighting = min(lighting, half3(1, 1, 1));
                half3 color = lerp(albedo * lighting, snowColor * snowLighting, snow);

                if (_TrailStrength > 0 && _SnowTrailArea.z > 0)
                {
                    float2 trailUV = (i.positionWS.xz - _SnowTrailArea.xy) / _SnowTrailArea.z;
                    half inside = all(trailUV >= 0) && all(trailUV <= 1) ? 1.0h : 0.0h;
                    half trail = SAMPLE_TEXTURE2D(_SnowTrailTex, sampler_LinearClamp, trailUV).r;
                    color *= lerp(half3(1, 1, 1), half3(0.60, 0.73, 0.89),
                                  trail * inside * _TrailStrength * saturate(up));
                }

                return half4(MixFog(color + _EmissionColor.rgb, i.fog), 1);
            }
            ENDHLSL
        }

        Pass
        {
            Name "ShadowCaster"
            Tags { "LightMode"="ShadowCaster" }
            ZWrite On
            ColorMask 0

            HLSLPROGRAM
            #pragma vertex ShadowPassVertex
            #pragma fragment ShadowPassFragment
            #pragma multi_compile_instancing
            #pragma multi_compile_vertex _ _CASTING_PUNCTUAL_LIGHT_SHADOW
            #include "Packages/com.unity.render-pipelines.universal/Shaders/ShadowCasterPass.hlsl"
            ENDHLSL
        }

        Pass
        {
            Name "DepthOnly"
            Tags { "LightMode"="DepthOnly" }
            ZWrite On
            ColorMask R

            HLSLPROGRAM
            #pragma vertex DepthOnlyVertex
            #pragma fragment DepthOnlyFragment
            #pragma multi_compile_instancing
            #include "Packages/com.unity.render-pipelines.universal/Shaders/DepthOnlyPass.hlsl"
            ENDHLSL
        }

        Pass
        {
            Name "DepthNormals"
            Tags { "LightMode"="DepthNormals" }
            ZWrite On

            HLSLPROGRAM
            #pragma vertex DepthNormalsVertex
            #pragma fragment DepthNormalsFragment
            #pragma multi_compile_instancing
            #pragma multi_compile_fragment _ _GBUFFER_NORMALS_OCT
            #include_with_pragmas "Packages/com.unity.render-pipelines.universal/ShaderLibrary/RenderingLayers.hlsl"
            #include "Packages/com.unity.render-pipelines.universal/Shaders/DepthNormalsPass.hlsl"
            ENDHLSL
        }
    }
}
