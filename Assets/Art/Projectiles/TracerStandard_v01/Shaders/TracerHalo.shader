Shader "LifeSurvivor/VFX/Tracer Halo"
{
    Properties
    {
        [HDR] _Tint ("Warm glow", Color) = (1, 0.58, 0.12, 0.55)
        _Intensity ("Intensity", Range(0, 4)) = 1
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
            struct appdata { float4 vertex : POSITION; float2 uv : TEXCOORD0; };
            struct v2f { float4 vertex : SV_POSITION; float2 uv : TEXCOORD0; };
            float4 _Tint;
            float _Intensity;
            v2f vert(appdata v)
            {
                v2f o;
                o.vertex = UnityObjectToClipPos(v.vertex);
                o.uv = v.uv;
                return o;
            }
            float4 frag(v2f i) : SV_Target
            {
                float2 p = (i.uv - 0.5) * 2;
                float r2 = dot(p, p);
                float soft = exp2(-3.8 * r2) * (1 - smoothstep(0.55, 1, r2));
                return float4(_Tint.rgb * _Intensity, _Tint.a * soft);
            }
            ENDCG
        }
    }
    Fallback Off
}
