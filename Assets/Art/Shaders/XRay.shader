// Duvar arkasından görünen siluet: _FillY altı dolu, üstü soluk.
Shader "Breakpoint/XRay"
{
    Properties { _Color ("Color", Color) = (1,1,1,1) _FillY ("Fill height", Float) = 0 }
    SubShader
    {
        Tags { "RenderPipeline" = "UniversalPipeline" "Queue" = "Overlay" "RenderType" = "Transparent" }
        Pass
        {
            ZTest Always
            ZWrite Off
            Blend SrcAlpha OneMinusSrcAlpha
            HLSLPROGRAM
            #pragma vertex vert
            #pragma fragment frag
            #include "Packages/com.unity.render-pipelines.universal/ShaderLibrary/Core.hlsl"
            float4 _Color;
            float _FillY;
            struct V { float4 pos : SV_POSITION; float y : TEXCOORD0; };
            V vert(float4 p : POSITION)
            {
                V o;
                float3 world = TransformObjectToWorld(p.xyz);
                o.pos = TransformWorldToHClip(world);
                o.y = world.y;
                return o;
            }
            float4 frag(V i) : SV_Target { return float4(_Color.rgb, i.y < _FillY ? 0.7 : 0.16); }
            ENDHLSL
        }
    }
}
