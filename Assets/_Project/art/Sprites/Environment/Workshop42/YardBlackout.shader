Shader "Workshop42/Blackout"
{
    Properties
    {
        [PerRendererData] _MainTex ("Sprite", 2D) = "white" {}
        _RendererColor ("Renderer", Color) = (1,1,1,1)
    }
    SubShader
    {
        Tags { "Queue"="Transparent" "RenderType"="Transparent" }
        Cull Off ZWrite Off
        Blend SrcAlpha OneMinusSrcAlpha
        Pass
        {
            CGPROGRAM
            #pragma vertex vert
            #pragma fragment frag
            #include "UnityCG.cginc"
            fixed4 _RendererColor;
            struct Varyings { float4 position : SV_POSITION; float2 world : TEXCOORD0; float alpha : COLOR; };
            Varyings vert(float4 vertex : POSITION, fixed4 color : COLOR)
            {
                Varyings o;
                o.position = UnityObjectToClipPos(vertex);
                o.world = mul(unity_ObjectToWorld, vertex).xy;
                o.alpha = color.a * _RendererColor.a;
                return o;
            }
            fixed4 frag(Varyings input) : SV_Target
            {
                float2 pos = floor(input.world * 24);
                float stripe = frac(pos.y / 5) < .18 ? .003 : 0;
                return fixed4(.002, .004 + stripe, .012 + stripe, input.alpha);
            }
            ENDCG
        }
    }
}
