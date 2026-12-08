Shader "LifeSurvivor/VFX/Tracer Trail"
{
    Properties
    {
        [HDR] _Tint ("Warm trail", Color) = (1, 0.72, 0.25, 1)
        _Intensity ("Intensity", Range(0, 4)) = 1.25
    }
    SubShader
    {
        Tags { "Queue"="Transparent" "RenderType"="Transparent" "IgnoreProjector"="True" }
        Cull Off ZWrite Off Lighting Off
        Blend SrcAlpha One
        Pass
        {
            CGPROGRAM
            #pragma vertex vert
            #pragma fragment frag
            #include "UnityCG.cginc"
            struct appdata { float4 vertex : POSITION; float2 uv : TEXCOORD0; float4 color : COLOR; };
            struct v2f { float4 vertex : SV_POSITION; float2 uv : TEXCOORD0; float4 color : COLOR; };
            float4 _Tint;
            float _Intensity;
            v2f vert(appdata v)
            {
                v2f o;
                o.vertex = UnityObjectToClipPos(v.vertex);
                o.uv = v.uv;
                o.color = v.color;
                return o;
            }
            float4 frag(v2f i) : SV_Target
            {
                float cross = abs(i.uv.y * 2 - 1);
                float soft = (1 - smoothstep(0.08, 1, cross));
                return float4(_Tint.rgb * i.color.rgb * _Intensity,
                              _Tint.a * i.color.a * soft);
            }
            ENDCG
        }
    }
    Fallback Off
}
