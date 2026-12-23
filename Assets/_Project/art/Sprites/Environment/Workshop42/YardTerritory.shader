Shader "Workshop42/Signal floor"
{
    Properties
    {
        _Badges ("Zone symbols", 2D) = "black" {}
        [PerRendererData] _SiteType ("LocalAnomalyType or AnomalyPowerType", Float) = 0
        [PerRendererData] _SpecialSite ("Special", Float) = 0
    }
    SubShader
    {
        Tags { "Queue"="Transparent" "RenderType"="Transparent" "RenderPipeline"="UniversalPipeline" }
        Cull Off ZWrite Off
        Blend SrcAlpha OneMinusSrcAlpha
        Stencil { Ref 4 ReadMask 4 WriteMask 4 Comp NotEqual Pass Replace }

        Pass
        {
            HLSLPROGRAM
            #pragma vertex Vert
            #pragma fragment Frag
            #include "Packages/com.unity.render-pipelines.universal/ShaderLibrary/Core.hlsl"
            TEXTURE2D(_Badges);
            SAMPLER(sampler_Badges);
            CBUFFER_START(UnityPerMaterial)
                float _SiteType;
                float _SpecialSite;
            CBUFFER_END

            struct Varyings
            {
                float4 positionCS : SV_POSITION;
                float4 frame : TEXCOORD0;
                half4 color : COLOR;
                float symbol : TEXCOORD1;
            };

            Varyings Vert(float3 position : POSITION, half4 color : COLOR)
            {
                Varyings o;
                o.positionCS = TransformObjectToHClip(position);
                // Site corners are at +/- half size. Derive inset distances from the real footprint.
                o.frame = float4(position.xy, abs(position.xy)) * 24;
                o.color = color;
                if (_SpecialSite > .5)
                {
                    // GravityOrb, ArcNode, RedBeam
                    o.symbol = 3 + _SiteType;
                    o.color.rgb = _SiteType < .5 ? half3(.68,.4,1) :
                        _SiteType < 1.5 ? half3(.14,.93,1) : half3(1,.17,.28);
                }
                else
                {
                    // Berserk, Stasis, Glitch
                    o.symbol = _SiteType == 4 ? 2 : _SiteType;
                }
                return o;
            }

            half4 Frag(Varyings i) : SV_Target
            {
                float2 pixel = floor(i.frame.xy);
                float2 inset = i.frame.zw - abs(i.frame.xy);
                float d = floor(min(inset.x, inset.y));
                float edge = d < 2 ? .46 : 0;
                float2 cell = frac((pixel + 120) / 240) * 240 - 120;
                float2 mark = (floor(cell * .5) + 8.5) / 16;
                float2 uv = float2((saturate(mark.x) + i.symbol) / 6, saturate(mark.y));
                half stamp = SAMPLE_TEXTURE2D(_Badges, sampler_Badges, uv).a;
                float alpha = i.color.a * .60 + edge + .065 * saturate(1 - d / 12);
                if (max(abs(cell.x), abs(cell.y)) < 16 && d > 6 && i.symbol >= 0)
                    alpha += stamp * .11;
                return half4(i.color.rgb, alpha);
            }
            ENDHLSL
        }
    }
}
