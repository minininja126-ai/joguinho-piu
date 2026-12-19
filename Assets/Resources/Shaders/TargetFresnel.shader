Shader "Kinesis/TargetFresnel"
{
    Properties
    {
        _Color ("Core Color", Color) = (1.0, 0.32, 0.24, 1)
        _RimColor ("Fresnel Rim Color", Color) = (1.0, 0.68, 0.52, 1)
        _RimPower ("Rim Tightness", Float) = 2.6
        _RimStrength ("Rim Intensity", Range(0, 1.5)) = 0.58
        _KeyDir ("Key Light Dir", Vector) = (0.35, 0.78, -0.52, 0)
        _EmissionColor ("Base Emission", Color) = (0.24, 0.05, 0.03, 1)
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
                float3 normal : NORMAL;
            };

            struct v2f
            {
                float4 pos : SV_POSITION;
                float3 worldPos : TEXCOORD0;
                float3 worldNormal : TEXCOORD1;
            };

            fixed4 _Color;
            fixed4 _RimColor;
            float _RimPower;
            float _RimStrength;
            float4 _KeyDir;
            fixed4 _EmissionColor;

            v2f vert(appdata v)
            {
                v2f o;
                o.pos = UnityObjectToClipPos(v.vertex);
                o.worldPos = mul(unity_ObjectToWorld, v.vertex).xyz;
                o.worldNormal = UnityObjectToWorldNormal(v.normal);
                return o;
            }

            fixed4 frag(v2f i) : SV_Target
            {
                float3 n = normalize(i.worldNormal);
                float3 v = normalize(_WorldSpaceCameraPos - i.worldPos);
                float3 k = normalize(_KeyDir.xyz);

                float ndotl = dot(n, k) * 0.5 + 0.5;
                float rim = pow(1.0 - saturate(dot(n, v)), _RimPower) * _RimStrength;

                fixed3 col = _Color.rgb * lerp(0.62, 1.08, ndotl) + _EmissionColor.rgb + _RimColor.rgb * rim;
                return fixed4(col, 1.0);
            }
            ENDCG
        }
    }
}
