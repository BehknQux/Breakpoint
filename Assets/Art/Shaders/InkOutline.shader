Shader "Hidden/Breakpoint/InkOutline"
{
    SubShader
    {
        Tags { "RenderPipeline"="UniversalPipeline" }

        Pass
        {
            Name "InkOutline"
            Cull Off
            ZWrite Off
            ZTest Always

            HLSLPROGRAM
            #pragma target 3.5
            #pragma vertex Vert
            #pragma fragment InkFragment
            #pragma multi_compile_fragment _ _GBUFFER_NORMALS_OCT

            #include "Packages/com.unity.render-pipelines.universal/ShaderLibrary/Core.hlsl"
            #include "Packages/com.unity.render-pipelines.core/Runtime/Utilities/Blit.hlsl"
            #include "Packages/com.unity.render-pipelines.universal/ShaderLibrary/DeclareDepthTexture.hlsl"
            #include "Packages/com.unity.render-pipelines.universal/ShaderLibrary/DeclareNormalsTexture.hlsl"

            float EyeDepth(float rawDepth)
            {
                return IsPerspectiveProjection()
                    ? LinearEyeDepth(rawDepth, _ZBufferParams)
                    : LinearDepthToEyeDepth(rawDepth);
            }

            float AxisEdge(float2 uv, float2 offset, float depth)
            {
                float2 a = saturate(uv - offset);
                float2 b = saturate(uv + offset);
                float nearDepth = EyeDepth(SampleSceneDepth(a));
                float farDepth = EyeDepth(SampleSceneDepth(b));

                // A second difference rejects depth gradients on flat, sloping surfaces.
                float bend = abs((nearDepth - depth) + (farDepth - depth));
                float depthEdge = smoothstep(0.012, 0.032, bend / max(depth, 1.0));

                float3 normalA = SampleSceneNormals(a);
                float3 normalB = SampleSceneNormals(b);
                float normalEdge = smoothstep(0.12, 0.38, 1.0 - dot(normalA, normalB));
                return max(depthEdge, normalEdge * 0.78);
            }

            half4 InkFragment(Varyings input) : SV_Target
            {
                UNITY_SETUP_STEREO_EYE_INDEX_POST_VERTEX(input);
                half4 color = SAMPLE_TEXTURE2D_X(_BlitTexture, sampler_LinearClamp, input.texcoord);
                float2 uv = GetNormalizedScreenSpaceUV(input.positionCS);
                float rawDepth = SampleSceneDepth(uv);
                if (abs(rawDepth - UNITY_RAW_FAR_CLIP_VALUE) < 0.000001)
                    return color;

                float depth = EyeDepth(rawDepth);
                float fade = 1.0 - smoothstep(20.0, 102.0, depth);
                if (fade <= 0.0)
                    return color;

                float2 pixel = rcp(GetScaledScreenParams().xy);
                float edge = max(AxisEdge(uv, float2(pixel.x, 0), depth),
                                 AxisEdge(uv, float2(0, pixel.y), depth));

                half3 ink = half3(0.011, 0.017, 0.034);
                color.rgb = lerp(color.rgb, ink, edge * fade * 0.78);
                return color;
            }
            ENDHLSL
        }
    }
}
