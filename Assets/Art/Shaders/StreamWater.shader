// Painterly stream: facets and thin crests drift along one direction. Vertex red is 0 at the bank, 1 in the middle.
Shader "Breakpoint/StreamWater"
{
    Properties
    {
        _ShallowColor ("Bank colour", Color) = (0.60,0.86,0.84,1)
        _DeepColor ("Middle colour", Color) = (0.13,0.42,0.50,1)
        _CrestColor ("Crest colour", Color) = (0.86,0.97,0.97,1)
        _Flow ("Flow direction (x, z) and speed", Vector) = (-0.7,-0.7,0.35,0)
        _Sparkle ("Sparkle", Range(0,1)) = 0.5
    }
    SubShader
    {
        // Last in the opaque range: it blends over the bed, yet its own surface feeds the ink outline and AO.
        Tags { "RenderType"="Opaque" "Queue"="AlphaTest+45" "RenderPipeline"="UniversalPipeline" }

        HLSLINCLUDE
        #include "Packages/com.unity.render-pipelines.universal/ShaderLibrary/Core.hlsl"
        CBUFFER_START(UnityPerMaterial)
            half4 _ShallowColor;
            half4 _DeepColor;
            half4 _CrestColor;
            float4 _Flow;
            half _Sparkle;
        CBUFFER_END
        ENDHLSL

        Pass
        {
            Name "Forward"
            Tags { "LightMode"="UniversalForwardOnly" }
            Blend SrcAlpha OneMinusSrcAlpha, One OneMinusSrcAlpha
            ZWrite On

            HLSLPROGRAM
            #pragma vertex Vert
            #pragma fragment Frag
            #pragma target 3.5
            #pragma multi_compile _ _MAIN_LIGHT_SHADOWS _MAIN_LIGHT_SHADOWS_CASCADE
            #pragma multi_compile _ _ADDITIONAL_LIGHTS
            #pragma multi_compile _ _CLUSTER_LIGHT_LOOP
            #pragma multi_compile_fragment _ _SHADOWS_SOFT _SHADOWS_SOFT_LOW _SHADOWS_SOFT_MEDIUM _SHADOWS_SOFT_HIGH
            #pragma multi_compile_fog
            #include "WinterToonLighting.hlsl"

            struct Attributes
            {
                float4 positionOS : POSITION;
                half4 color : COLOR;
            };

            struct Varyings
            {
                float4 positionCS : SV_POSITION;
                float3 positionWS : TEXCOORD0;
                half2 bankFog : TEXCOORD1;
            };

            float2 Hash2(float2 p)
            {
                float3 q = frac(p.xyx * float3(0.1031, 0.1030, 0.0973));
                q += dot(q, q.yzx + 33.33);
                return frac((q.xx + q.yz) * q.zy);
            }

            float Noise(float2 p)
            {
                float2 i = floor(p), f = frac(p);
                f = f * f * (3 - 2 * f);
                return lerp(lerp(Hash2(i).x, Hash2(i + float2(1, 0)).x, f.x),
                            lerp(Hash2(i + float2(0, 1)).x, Hash2(i + 1).x, f.x), f.y);
            }

            // Random shade of the nearest wandering cell.
            float Facets(float2 p, float time)
            {
                float2 cell = floor(p), f = frac(p);
                float near = 8, shade = 0;
                for (int y = -1; y <= 1; y++)
                for (int x = -1; x <= 1; x++)
                {
                    float2 o = float2(x, y), h = Hash2(cell + o);
                    float d = length(o + 0.5 + 0.38 * sin(time + 6.2831 * h) - f);
                    if (d < near) { near = d; shade = h.x; }
                }
                return shade;
            }

            Varyings Vert(Attributes i)
            {
                Varyings o;
                o.positionWS = TransformObjectToWorld(i.positionOS.xyz);
                o.positionCS = TransformWorldToHClip(o.positionWS);
                o.bankFog = half2(i.color.r, ComputeFogFactor(o.positionCS.z));
                return o;
            }

            half4 Frag(Varyings i) : SV_Target
            {
                float2 p = i.positionWS.xz;
                float2 dir = normalize(_Flow.xy);
                float time = _Time.y * _Flow.z;
                float2 q = float2(dot(p, dir) - time, dot(p, float2(-dir.y, dir.x)));
                q.y += (Noise(q * 0.45) - 0.5) * 1.6;

                float2 uv = q * float2(0.75, 1.5);
                float facet = Facets(uv, _Time.y * 0.35);
                // Thin lines would shimmer from far away, so they fade with pixel size.
                half detail = saturate(1.3 - 6 * length(fwidth(i.positionWS.xz)));

                half middle = i.bankFog.x;
                half tone = smoothstep(0, 1, saturate(middle + (facet - 0.5) * 0.30));
                half3 color = lerp(_ShallowColor.rgb, _DeepColor.rgb, tone);
                color *= 1 + (facet - 0.5) * 0.22;

                // Brush strokes along the current: thin contour lines that taper where the mask fades.
                half width = 0.036 * smoothstep(0.45, 0.8, Noise(q * float2(0.55, 1.3) + 17));
                half ridge = abs(Noise(q * float2(0.55, 2.4) + float2(_Time.y * 0.06, 5)) - 0.5);
                half crest = (1 - smoothstep(width * 0.5, width + 0.001, ridge)) * step(0.004, width) * detail * 0.5;
                half lap = middle + (Noise(q * 2.6) - 0.5) * 0.16 + 0.03 * sin(_Time.y * 0.9 + q.x);
                half foam = (1 - smoothstep(0.15, 0.19, lap)) * 0.45;
                color = lerp(color, _CrestColor.rgb, max(crest, foam));

                // Very gentle swell: two crossing waves shown as light and shade, the mesh stays flat.
                float swell = sin(dot(p, dir) * 3.4 - _Time.y * 1.6 + (Noise(p * 0.7) - 0.5) * 3)
                    + sin(dot(p, dir.yx * float2(1, -0.4)) * 4.3 - _Time.y * 1.1);
                color *= 1 + swell * 0.045 * detail * smoothstep(0, 0.25, middle);

                half3 lighting = WinterLighting(i.positionWS, i.positionCS, half3(0, 1, 0), 1, 0);
                color *= lighting;

                float2 grid = p * 1.7, h = Hash2(floor(grid));
                float2 star = abs(frac(grid) - 0.25 - 0.5 * h);
                half glint = (1 - smoothstep(0.02, 0.09, star.x + star.y)) * step(0.82, h.x)
                    * pow(saturate(sin(_Time.y * (0.6 + h.y) + h.y * 40)), 8);
                color += _CrestColor.rgb * lighting * (glint * _Sparkle * detail);

                half alpha = lerp(0.74, 0.94, smoothstep(0, 0.7, middle));
                return half4(MixFog(color, i.bankFog.y), max(alpha, glint));
            }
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
            #pragma multi_compile_fragment _ _GBUFFER_NORMALS_OCT
            #include_with_pragmas "Packages/com.unity.render-pipelines.universal/ShaderLibrary/RenderingLayers.hlsl"
            #include "Packages/com.unity.render-pipelines.universal/Shaders/DepthNormalsPass.hlsl"
            ENDHLSL
        }
    }
}
