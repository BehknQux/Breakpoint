#ifndef BREAKPOINT_WINTER_TOON_LIGHTING_INCLUDED
#define BREAKPOINT_WINTER_TOON_LIGHTING_INCLUDED

#include "Packages/com.unity.render-pipelines.universal/ShaderLibrary/Lighting.hlsl"

half3 WinterLightBands(half illumination)
{
    half3 shadow = half3(0.28, 0.31, 0.52);
    half3 mid = half3(0.57, 0.66, 0.78);
    half3 lit = half3(1.00, 0.95, 0.86);
    half width = clamp(fwidth(illumination), 0.025, 0.065);
    half midBand = smoothstep(0.28 - width, 0.28 + width, illumination);
    half litBand = smoothstep(0.64 - width, 0.64 + width, illumination);
    return lerp(lerp(shadow, mid, midBand), lit, litBand);
}

half3 WinterAdditionalLight(Light light, half3 normalWS)
{
    half facing = saturate(dot(normalWS, light.direction));
    half band = 0.35h * smoothstep(0.18h, 0.25h, facing)
              + 0.65h * smoothstep(0.58h, 0.65h, facing);
    return light.color * (band * light.distanceAttenuation * light.shadowAttenuation);
}

half3 WinterLighting(float3 positionWS, float4 positionCS, half3 normalWS, half occlusion, half smoothness)
{
    InputData inputData = (InputData)0;
    inputData.positionWS = positionWS;
    inputData.normalizedScreenSpaceUV = GetNormalizedScreenSpaceUV(positionCS);

    #if defined(_MAIN_LIGHT_SHADOWS_SCREEN)
        float4 shadowCoord = ComputeScreenPos(TransformWorldToHClip(positionWS));
    #else
        float4 shadowCoord = TransformWorldToShadowCoord(positionWS);
    #endif
    half4 shadowMask = half4(1, 1, 1, 1);
    Light sun = GetMainLight(shadowCoord, positionWS, shadowMask);
    half facing = saturate(dot(normalWS, sun.direction));
    half visibility = saturate(sun.shadowAttenuation * sun.distanceAttenuation);
    half3 bands = WinterLightBands(facing * visibility);
    half3 ambient = half3(0.18, 0.21, 0.31) + saturate(SampleSH(normalWS)) * 0.16h;
    half3 direct = bands * sun.color;

    half3 viewDir = GetWorldSpaceNormalizeViewDir(positionWS);
    half3 halfDir = SafeNormalize(sun.direction + viewDir);
    half highlight = pow(saturate(dot(normalWS, halfDir)), lerp(12.0h, 96.0h, smoothness));
    direct += sun.color * (highlight * smoothness * facing * visibility * 0.16h);

    #if defined(_ADDITIONAL_LIGHTS)
        #if USE_CLUSTER_LIGHT_LOOP
            [loop] for (uint lightIndex = 0; lightIndex < min(URP_FP_DIRECTIONAL_LIGHTS_COUNT, MAX_VISIBLE_LIGHTS); lightIndex++)
            {
                CLUSTER_LIGHT_LOOP_SUBTRACTIVE_LIGHT_CHECK
                direct += WinterAdditionalLight(GetAdditionalLight(lightIndex, positionWS, shadowMask), normalWS);
            }
        #endif

        uint lightCount = GetAdditionalLightsCount();
        LIGHT_LOOP_BEGIN(lightCount)
            direct += WinterAdditionalLight(GetAdditionalLight(lightIndex, positionWS, shadowMask), normalWS);
        LIGHT_LOOP_END
    #endif

    #if defined(_SCREEN_SPACE_OCCLUSION)
        AmbientOcclusionFactor ao = GetScreenSpaceAmbientOcclusion(inputData.normalizedScreenSpaceUV);
        ambient *= ao.indirectAmbientOcclusion;
        direct *= ao.directAmbientOcclusion;
    #endif
    return (ambient + direct) * occlusion;
}

#endif
