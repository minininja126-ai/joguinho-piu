Shader "Kinesis/EsportsSky"
{
    Properties
    {
        _ZenithColor ("Zenith Color", Color) = (0.035, 0.055, 0.095, 1)
        _HorizonColor ("Horizon Color", Color) = (0.095, 0.125, 0.185, 1)
        _NadirColor ("Nadir Color", Color) = (0.04, 0.05, 0.07, 1)
        _GlowColor ("Overhead Accent Glow", Color) = (0.14, 0.28, 0.36, 1)
    }
    SubShader
    {
        Tags { "Queue"="Background" "RenderType"="Background" "PreviewType"="Skybox" }
        Cull Off ZWrite Off

        Pass
        {
            CGPROGRAM
            #pragma vertex vert
            #pragma fragment frag
            #include "UnityCG.cginc"

            struct appdata
            {
                float4 vertex : POSITION;
            };

            struct v2f
            {
                float4 pos : SV_POSITION;
                float3 dir : TEXCOORD0;
            };

            fixed4 _ZenithColor;
            fixed4 _HorizonColor;
            fixed4 _NadirColor;
            fixed4 _GlowColor;

            v2f vert(appdata v)
            {
                v2f o;
                o.pos = UnityObjectToClipPos(v.vertex);
                o.dir = v.vertex.xyz;
                return o;
            }

            fixed4 frag(v2f i) : SV_Target
            {
                float3 d = normalize(i.dir);
                float h = d.y;
                fixed3 sky = h >= 0.0
                    ? lerp(_HorizonColor.rgb, _ZenithColor.rgb, pow(saturate(h), 0.58))
                    : lerp(_HorizonColor.rgb, _NadirColor.rgb, pow(saturate(-h * 2.0), 0.7));

                // Soft elevated skylight band strictly above target band
                float skylight = smoothstep(0.18, 0.55, h) * (1.0 - smoothstep(0.55, 0.95, h)) * saturate(d.z * 0.5 + 0.5);
                sky += _GlowColor.rgb * skylight * 0.35;
                return fixed4(sky, 1.0);
            }
            ENDCG
        }
    }
}
