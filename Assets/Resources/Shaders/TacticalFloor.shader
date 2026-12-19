Shader "Kinesis/TacticalFloor"
{
    Properties
    {
        _Color ("Base Floor Tint", Color) = (0.085, 0.105, 0.145, 1)
        _LineColor ("Minor Grid Color", Color) = (0.14, 0.18, 0.24, 1)
        _MajorColor ("Major Grid Color", Color) = (0.19, 0.36, 0.46, 1)
        _MainTex ("Surface Grain", 2D) = "white" {}
        _WorldScale ("Texture Tiling", Float) = 0.24
        _TexStrength ("Texture Contrast", Range(0, 1)) = 0.30
        _GridSpacing ("Minor Grid Meters", Float) = 2.0
        _MajorEvery ("Major Every N Cells", Float) = 4.0
        _FadeDist ("Grid Fade Distance", Float) = 32.0
    }
    SubShader
    {
        Tags { "RenderType"="Opaque" "Queue"="Geometry" }
        LOD 100

        Pass
        {
            CGPROGRAM
            #pragma target 3.0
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
                float3 worldPos : TEXCOORD0;
            };

            sampler2D _MainTex;
            fixed4 _Color;
            fixed4 _LineColor;
            fixed4 _MajorColor;
            float _WorldScale;
            float _TexStrength;
            float _GridSpacing;
            float _MajorEvery;
            float _FadeDist;

            v2f vert(appdata v)
            {
                v2f o;
                o.pos = UnityObjectToClipPos(v.vertex);
                o.worldPos = mul(unity_ObjectToWorld, v.vertex).xyz;
                return o;
            }

            float PristineGrid(float2 p, float lineWidth)
            {
                float2 deriv = fwidth(p);
                float2 grid = abs(frac(p - 0.5) - 0.5) / max(deriv, float2(1e-4, 1e-4));
                float lineDist = min(grid.x, grid.y);
                return 1.0 - saturate(lineDist - (lineWidth - 0.5));
            }

            fixed4 frag(v2f i) : SV_Target
            {
                float camDist = length(_WorldSpaceCameraPos - i.worldPos);
                float detailFade = 1.0 - smoothstep(_FadeDist * 0.45, _FadeDist * 1.15, camDist);

                fixed3 texSample = tex2D(_MainTex, i.worldPos.xz * _WorldScale).rgb;
                float texLuma = dot(texSample, float3(0.299, 0.587, 0.114));
                fixed3 floorCol = _Color.rgb * lerp(1.0, lerp(0.86, 1.12, texLuma), _TexStrength * (0.25 + 0.75 * detailFade));

                // Subtle studio radial falloff away from center lane
                float radialFade = 1.0 - smoothstep(14.0, 42.0, length(i.worldPos.xz - float2(0.0, 10.0)));
                floorCol *= lerp(0.76, 1.04, radialFade);

                float gridMinor = PristineGrid(i.worldPos.xz / max(0.25, _GridSpacing), 1.0) * detailFade * 0.65;
                float gridMajor = PristineGrid(i.worldPos.xz / max(0.5, _GridSpacing * _MajorEvery), 1.35) * detailFade * 0.55;

                fixed3 col = lerp(floorCol, _LineColor.rgb, gridMinor);
                col = lerp(col, _MajorColor.rgb, gridMajor);
                return fixed4(col, 1.0);
            }
            ENDCG
        }
    }
}
