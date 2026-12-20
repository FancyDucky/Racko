// The table: a felt-green radial gradient with a soft vignette and a faint woven texture, and a slow swirl of light.
Shader "Racko/Felt"
{
    Properties
    {
        _Center ("Centre colour", Color) = (0.12, 0.42, 0.30, 1)
        _Edge ("Edge colour", Color) = (0.03, 0.12, 0.10, 1)
        _Aspect ("Width / height", Float) = 1.78
    }
    SubShader
    {
        Tags { "Queue"="Background+10" "RenderType"="Opaque" }
        ZWrite On
        Pass
        {
            CGPROGRAM
            #pragma vertex vert
            #pragma fragment frag
            #include "UnityCG.cginc"
            float4 _Center, _Edge;
            float _Aspect;
            struct v2f { float4 pos : SV_POSITION; float2 uv : TEXCOORD0; };
            v2f vert(appdata_base v) { v2f o; o.pos = UnityObjectToClipPos(v.vertex); o.uv = v.texcoord.xy; return o; }

            float hash(float2 p) { return frac(sin(dot(p, float2(127.1, 311.7))) * 43758.5453); }

            float4 frag(v2f i) : SV_Target
            {
                float2 p = (i.uv - 0.5) * float2(_Aspect, 1);
                float r = length(p);
                float3 col = lerp(_Center.rgb, _Edge.rgb, smoothstep(0.1, 0.95, r));
                // a slow wandering light
                float t = _Time.y * 0.15;
                float2 c = float2(sin(t) * 0.35, cos(t * 0.8) * 0.18);
                col += 0.05 * exp(-dot(p - c, p - c) * 4);
                // woven felt
                float2 g = i.uv * float2(_Aspect, 1) * 420;
                col *= 0.96 + 0.04 * hash(floor(g));
                return float4(col, 1);
            }
            ENDCG
        }
    }
}
