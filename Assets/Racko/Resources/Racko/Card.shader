// A card, drawn in code (no textures): a rounded card with a colour gradient, an inner panel, a bar up its left edge
// showing how high the number is, and a glossy glare that slides across as the card tilts (_Tilt, set from C#).
//   _Back 1      the back instead: dark stripes and a ring
//   _Shadow 1    a soft blurred shadow (drawn flat on the table under the card)
//   _Size        the quad's width, height and corner radius in world units, so corners stay round at any size
Shader "Racko/Card"
{
    Properties
    {
        _Color ("Top colour", Color) = (1,1,1,1)
        _Color2 ("Bottom colour", Color) = (1,1,1,1)
        _Panel ("Panel colour", Color) = (1,1,1,1)
        _Size ("Width, height, corner radius", Vector) = (1.8, 2.5, 0.14, 0)
        _Value ("How high the number is (0-1)", Range(0,1)) = 0.5
        _Tilt ("Tilt (x, y)", Vector) = (0,0,0,0)
        _Glow ("Outline glow", Range(0,1)) = 0
        _GlowColor ("Glow colour", Color) = (1,0.85,0.3,1)
        _Back ("Back", Float) = 0
        _Shadow ("Shadow", Float) = 0
        _Alpha ("Alpha", Range(0,1)) = 1
        _ZWrite ("Write depth (0 for shadows)", Float) = 1
    }
    SubShader
    {
        Tags { "Queue"="AlphaTest+10" "RenderType"="Transparent" "IgnoreProjector"="True" }
        Blend SrcAlpha OneMinusSrcAlpha
        Cull Back
        ZWrite [_ZWrite]
        Pass
        {
            CGPROGRAM
            #pragma vertex vert
            #pragma fragment frag
            #include "UnityCG.cginc"

            float4 _Color, _Color2, _Panel, _Size, _Tilt, _GlowColor;
            float _Value, _Glow, _Back, _Shadow, _Alpha;

            struct v2f { float4 pos : SV_POSITION; float2 uv : TEXCOORD0; };

            v2f vert(appdata_base v)
            {
                v2f o;
                o.pos = UnityObjectToClipPos(v.vertex);
                o.uv = v.texcoord.xy;
                return o;
            }

            // distance to a rounded rectangle of half-size b and corner radius r (negative inside)
            float box(float2 p, float2 b, float r)
            {
                float2 q = abs(p) - (b - r);
                return length(max(q, 0)) + min(max(q.x, q.y), 0) - r;
            }

            float4 frag(v2f i) : SV_Target
            {
                float2 half_ = _Size.xy * 0.5;
                float2 p = (i.uv - 0.5) * _Size.xy;
                float d = box(p, half_, _Size.z);

                if (_Shadow > 0.5)
                {
                    // soft shadow: fades out over a band round the shape
                    float a = 1 - smoothstep(-0.25, 0.3, d);
                    return float4(0, 0, 0, a * _Alpha);
                }

                float aa = fwidth(d) * 1.2 + 1e-4;
                float inside = 1 - smoothstep(-aa, 0, d);
                if (inside <= 0.001) discard;

                float3 col;
                float edge = 0.07;
                if (_Back > 0.5)
                {
                    // the back: deep blue with diagonal stripes and a ring in the middle
                    float s = frac((p.x + p.y) * 3.2);
                    col = lerp(float3(0.08, 0.10, 0.22), float3(0.11, 0.14, 0.30), step(0.5, s));
                    float ring = abs(length(p) - 0.42);
                    col = lerp(col, float3(0.95, 0.75, 0.3), (1 - smoothstep(0.035, 0.035 + aa, ring)) * 0.9);
                    float dot_ = length(p);
                    col = lerp(col, float3(0.95, 0.75, 0.3), 1 - smoothstep(0.12, 0.12 + aa, dot_));
                    float frame = smoothstep(-edge - aa, -edge, d);
                    col = lerp(col, float3(0.93, 0.92, 0.88), frame);
                }
                else
                {
                    // the front: a gradient in the number's colour, a pale panel for the number, a bar up the left edge
                    col = lerp(_Color2.rgb, _Color.rgb, i.uv.y);
                    float panel = box(p - float2(0.12, 0), half_ - float2(0.30, 0.22), _Size.z * 0.6);
                    col = lerp(col, _Panel.rgb, (1 - smoothstep(-aa, 0, panel)) * 0.92);
                    // the bar: a track from bottom to top with the number's height filled in
                    float2 bp = p - float2(-half_.x + 0.17, 0);
                    float track = box(bp, float2(0.05, half_.y - 0.26), 0.05);
                    float trackIn = 1 - smoothstep(-aa, 0, track);
                    float filled = step(i.uv.y, 0.1 + _Value * 0.8) * trackIn;
                    col = lerp(col, col * 0.55, trackIn * 0.6);
                    col = lerp(col, float3(1, 1, 1), filled * 0.95);
                    // a white frame
                    float frame = smoothstep(-edge - aa, -edge, d);
                    col = lerp(col, float3(0.97, 0.96, 0.93), frame);
                }

                // glossy glare: a soft diagonal streak and a hotspot that slide against the tilt, like light on a real card
                float2 t = _Tilt.xy;
                float2 uv = i.uv - 0.5 - float2(-t.x, -t.y) * 0.35;
                float streak = exp(-pow((uv.x + uv.y * 0.6) * 5.0, 2));
                float hot = exp(-dot(uv, uv) * 9.0);
                float gl = 0.10 + 0.25 * saturate(length(t));
                col += (streak * 0.6 + hot * 0.4) * gl;

                // outline glow (hover / your turn)
                float ring = 1 - smoothstep(0.0, 0.09, abs(d + 0.025));
                col = lerp(col, _GlowColor.rgb, ring * _Glow);

                return float4(col, inside * _Alpha);
            }
            ENDCG
        }
    }
}
