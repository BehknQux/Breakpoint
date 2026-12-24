Shader "Breakpoint/BotToon"
{
    Properties
    {
        _BaseColor ("Team color", Color) = (1,1,1,1)
        _Freeze ("Freeze", Range(0,1)) = 0
        _FootY ("Foot height in world space", Float) = 0
        _BodyHeight ("Body height in metres", Float) = 1.8
        _Flash ("White flash", Range(0,1)) = 0
    }

    SubShader
    {
        Tags { "RenderType"="Opaque" "RenderPipeline"="UniversalPipeline" }

        HLSLINCLUDE
        #include "Packages/com.unity.render-pipelines.universal/ShaderLibrary/Core.hlsl"
        CBUFFER_START(UnityPerMaterial)
            half4 _BaseColor;
            float _Freeze;
            float _FootY;
            float _BodyHeight;
            half _Flash;
        CBUFFER_END
        ENDHLSL

        Pass
        {
            Name "Forward"
            Tags { "LightMode"="UniversalForwardOnly" }

            HLSLPROGRAM
            #pragma vertex BotVertex
            #pragma fragment BotFragment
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

            struct BotAttributes
            {
                float4 positionOS : POSITION;
                float3 normalOS : NORMAL;
                UNITY_VERTEX_INPUT_INSTANCE_ID
            };

            struct BotVaryings
            {
                float4 positionCS : SV_POSITION;
                float3 positionWS : TEXCOORD0;
                half3 normalWS : TEXCOORD1;
                half fog : TEXCOORD2;
                UNITY_VERTEX_OUTPUT_STEREO
            };

            BotVaryings BotVertex(BotAttributes input)
            {
                UNITY_SETUP_INSTANCE_ID(input);
                BotVaryings output = (BotVaryings)0;
                UNITY_INITIALIZE_VERTEX_OUTPUT_STEREO(output);
                output.positionWS = TransformObjectToWorld(input.positionOS.xyz);
                output.positionCS = TransformWorldToHClip(output.positionWS);
                output.normalWS = TransformObjectToWorldNormal(input.normalOS);
                output.fog = ComputeFogFactor(output.positionCS.z);
                return output;
            }

            half4 BotFragment(BotVaryings input) : SV_Target
            {
                UNITY_SETUP_STEREO_EYE_INDEX_POST_VERTEX(input);
                half3 normalWS = NormalizeNormalPerPixel(input.normalWS);
                float3 positionWS = input.positionWS;
                float height = (positionWS.y - _FootY) / max(_BodyHeight, 0.01);
                float wobble = sin(positionWS.x * 14.0 + positionWS.y * 7.0)
                             * sin(positionWS.z * 17.0) * 0.035;
                float freeze = saturate(_Freeze);
                float edge = lerp(-0.05, 1.05, freeze) - height + wobble;
                half ice = smoothstep(-0.018, 0.018, edge) * smoothstep(0.0, 0.035, freeze);
                ice = lerp(ice, 1.0h, smoothstep(0.985, 1.0, freeze));

                half3 color = lerp(_BaseColor.rgb, half3(0.46, 0.72, 0.89), ice);
                color *= WinterLighting(positionWS, input.positionCS, normalWS, 1.0h, lerp(0.08h, 0.55h, ice));

                float3 facets = abs(frac(positionWS * 22.0) - 0.5);
                half fleck = 1.0h - smoothstep(0.06, 0.16, max(facets.x, max(facets.y, facets.z)));
                half3 glintDir = SafeNormalize(GetWorldSpaceNormalizeViewDir(positionWS) + half3(0.3, 0.8, 0.5));
                half glint = pow(saturate(dot(normalWS, glintDir)), 24.0h);
                color += half3(0.20, 0.33, 0.42) * (ice * fleck * glint);
                color = lerp(color, half3(1, 1, 1), saturate(_Flash));
                return half4(MixFog(color, input.fog), 1);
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
