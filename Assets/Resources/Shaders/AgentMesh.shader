Shader "Kinesis/AgentMesh"
{
    Properties
    {
        _MainTex ("Albedo", 2D) = "white" {}
        _Color ("Tint", Color) = (1, 1, 1, 1)
        _RimColor ("Rim Color", Color) = (0.35, 0.92, 0.90, 1)
        _RimPower ("Rim Power", Range(1.0, 6.0)) = 2.8
        _RimStrength ("Rim Strength", Range(0.0, 1.0)) = 0.28
        _Flash ("Hit Flash", Range(0.0, 1.0)) = 0.0
        _FlashColor ("Flash Color", Color) = (0.45, 0.98, 0.95, 1)
    }
    SubShader
    {
        Tags { "RenderType"="Opaque" "Queue"="Geometry" }
        LOD 200
        Cull Back

        Pass
        {
            CGPROGRAM
            #pragma vertex vert
            #pragma fragment frag
            #pragma target 3.0
            #include "UnityCG.cginc"

            sampler2D _MainTex;
            float4 _MainTex_ST;
            fixed4 _Color;
            fixed4 _RimColor;
            float _RimPower;
            float _RimStrength;
            float _Flash;
            fixed4 _FlashColor;

            struct appdata
            {
                float4 vertex : POSITION;
                float3 normal : NORMAL;
                float2 uv : TEXCOORD0;
            };

            struct v2f
            {
                float4 pos : SV_POSITION;
                float2 uv : TEXCOORD0;
                float3 worldNormal : TEXCOORD1;
                float3 viewDir : TEXCOORD2;
            };

            v2f vert(appdata v)
            {
                v2f o;
                o.pos = UnityObjectToClipPos(v.vertex);
                o.uv = TRANSFORM_TEX(v.uv, _MainTex);
                float3 worldPos = mul(unity_ObjectToWorld, v.vertex).xyz;
                o.worldNormal = UnityObjectToWorldNormal(v.normal);
                o.viewDir = normalize(_WorldSpaceCameraPos.xyz - worldPos);
                return o;
            }

            fixed4 frag(v2f i) : SV_Target
            {
                float3 N = normalize(i.worldNormal);
                float3 V = normalize(i.viewDir);
                float3 keyDir = normalize(float3(0.32, 0.72, -0.62));
                float3 fillDir = normalize(float3(-0.45, 0.35, 0.55));

                fixed3 texCol = tex2D(_MainTex, i.uv).rgb * _Color.rgb;
                float ndl = saturate(dot(N, keyDir));
                float fill = saturate(dot(N, fillDir)) * 0.26;
                float hemi = saturate(N.y * 0.5 + 0.5);
                fixed3 ambient = lerp(fixed3(0.30, 0.33, 0.39), fixed3(0.56, 0.59, 0.65), hemi);

                fixed3 lit = texCol * (ambient + ndl * 0.78 + fill);
                float fres = pow(1.0 - saturate(dot(N, V)), _RimPower) * _RimStrength;
                lit += _RimColor.rgb * fres;
                lit = lerp(lit, _FlashColor.rgb, saturate(_Flash));
                return fixed4(lit, 1.0);
            }
            ENDCG
        }
    }
    FallBack "Diffuse"
}
