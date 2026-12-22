Shader "Workshop42/Steam"
{
    Properties
    {
        _MaskTex ("Wiped glass", 2D) = "white" {}
        _FogColor ("Steam", Color) = (.57,.74,.8,1)
        _Fade ("Density", Range(0,1)) = 0
    }
    SubShader
    {
        Tags { "Queue"="Transparent" "RenderType"="Transparent" "RenderPipeline"="UniversalPipeline" }
        Cull Off ZWrite Off
        Pass
        {
            Blend SrcAlpha OneMinusSrcAlpha
            HLSLPROGRAM
            #pragma vertex Vert
            #pragma fragment Frag
            #include "Packages/com.unity.render-pipelines.universal/ShaderLibrary/Core.hlsl"
            TEXTURE2D(_MaskTex);
            SAMPLER(sampler_MaskTex);
            CBUFFER_START(UnityPerMaterial)
                half4 _FogColor;
                float _Fade;
                float _FogTime;
            CBUFFER_END
            struct Varyings { float4 positionCS : SV_POSITION; float2 uv : TEXCOORD0; };
            Varyings Vert(float3 position : POSITION, float2 uv : TEXCOORD0)
            {
                Varyings o;
                o.positionCS = TransformObjectToHClip(position);
                o.uv = uv;
                return o;
            }
            half4 Frag(Varyings i) : SV_Target
            {
                float2 grid = floor(i.uv * float2(480,270));
                float2 maskUV = (grid + .5) / float2(480,270);
                float mask = SAMPLE_TEXTURE2D(_MaskTex, sampler_MaskTex, maskUV).r;
                float2 cell = floor(grid / float2(18,34));
                float seed = frac(dot(cell, float2(.317,.73)) + cell.x * cell.y * .123);
                float2 drop = grid - cell * float2(18,34);
                drop.x -= floor(3 + 12 * seed);
                drop.y -= floor(3 + 27 * frac(seed * 7 - _FogTime * (.03 + seed * .04)));
                float rim = dot(drop, drop * float2(1,.6));
                float gleam = rim < 4 ? (drop.y > 0 ? .19 : -.13) : 0;
                float stripe = frac((grid.x - grid.y * .45) / 160) < .16 ? .028 : 0;
                float density = .84 + floor(frac(dot(floor(grid/5), float2(.363,.731))) * 3) * .028;
                return half4(_FogColor.rgb + gleam + stripe, round(mask * 4) * .25 * _Fade * density);
            }
            ENDHLSL
        }
        UsePass "UI/Condensation Fog/RESTOREMASK"
        UsePass "UI/Condensation Fog/CLEARMASK"
    }
}
