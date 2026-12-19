Shader "Kinesis/TacticalSurface"
{
    Properties
    {
        _Color ("Base Tint", Color) = (0.20, 0.22, 0.26, 1)
        _MainTex ("Albedo Texture", 2D) = "white" {}
        _BumpMap ("Normal Map", 2D) = "bump" {}
        _WorldScale ("World UV Tiling", Float) = 0.28
        _TexStrength ("Texture Contrast", Range(0, 1)) = 0.35
        _BumpScale ("Normal Relief", Range(0, 1.5)) = 0.45
        _GroundAOHeight ("Floor Contact Height", Float) = 0.65
        _GroundAOStrength ("Floor Contact AO", Range(0, 0.75)) = 0.36
        _SkyColor ("Hemisphere Sky", Color) = (0.48, 0.54, 0.66, 1)
        _GroundColor ("Hemisphere Bounce", Color) = (0.16, 0.19, 0.24, 1)
        _KeyColor ("Key Light Tint", Color) = (1.0, 0.97, 0.92, 1)
        _KeyDir ("Key Light Dir (XYZ)", Vector) = (0.42, 0.76, -0.49, 0)
        _RimPower ("Edge Rim Power", Float) = 4.2
        _RimStrength ("Edge Rim Strength", Range(0, 0.6)) = 0.14
        _DetailFadeDist ("Detail Fade Distance", Float) = 24.0
        _EmissionColor ("Emissive Accent", Color) = (0, 0, 0, 1)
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

            sampler2D _MainTex;
            sampler2D _BumpMap;
            fixed4 _Color;
            float _WorldScale;
            float _TexStrength;
            float _BumpScale;
            float _GroundAOHeight;
            float _GroundAOStrength;
            fixed4 _SkyColor;
            fixed4 _GroundColor;
            fixed4 _KeyColor;
            float4 _KeyDir;
            float _RimPower;
            float _RimStrength;
            float _DetailFadeDist;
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
                float3 absN = abs(n);
                float3 blend = pow(absN, 4.0);
                blend /= max(blend.x + blend.y + blend.z, 1e-4);

                float2 uvX = i.worldPos.zy * _WorldScale;
                float2 uvY = i.worldPos.xz * _WorldScale;
                float2 uvZ = i.worldPos.xy * _WorldScale;

                // Dominant planar fetch for albedo + micro-normal (crisp & cheap for 330+ FPS)
                float camDist = length(_WorldSpaceCameraPos - i.worldPos);
                float detailMask = 1.0 - smoothstep(_DetailFadeDist * 0.45, _DetailFadeDist * 1.45, camDist);

                fixed3 texCol =
                    tex2D(_MainTex, uvX).rgb * blend.x +
                    tex2D(_MainTex, uvY).rgb * blend.y +
                    tex2D(_MainTex, uvZ).rgb * blend.z;

                float texLuma = dot(texCol, float3(0.299, 0.587, 0.114));
                float modTex = lerp(1.0, lerp(0.84, 1.16, texLuma), _TexStrength * (0.35 + 0.65 * detailMask));
                fixed3 baseAlbedo = _Color.rgb * modTex;

                // Micro-normal perturbation using strongest planar axis
                float2 domUV = (absN.y > absN.x && absN.y > absN.z) ? uvY : ((absN.x > absN.z) ? uvX : uvZ);
                float3 tn = UnpackNormal(tex2D(_BumpMap, domUV));
                float3 tangentPerturb = float3(tn.x, tn.y * 0.5, tn.x * 0.5) * (_BumpScale * detailMask);
                float3 litN = normalize(n + tangentPerturb * 0.35);

                float3 keyDir = normalize(_KeyDir.xyz);
                float ndotl = saturate(dot(litN, keyDir));
                float hemi = saturate(litN.y * 0.5 + 0.5);
                fixed3 ambient = lerp(_GroundColor.rgb, _SkyColor.rgb, hemi);

                // Floor contact AO (grounds cover boxes, crates, and pillars seamlessly)
                float aoT = saturate(i.worldPos.y / max(0.05, _GroundAOHeight));
                float contactAO = lerp(1.0 - _GroundAOStrength, 1.0, smoothstep(0.0, 1.0, aoT));

                // Subtle edge Fresnel catchlight for architectural plane readability
                float3 viewDir = normalize(_WorldSpaceCameraPos - i.worldPos);
                float rim = pow(1.0 - saturate(dot(n, viewDir)), _RimPower) * _RimStrength;

                fixed3 lighting = ambient * 0.72 + _KeyColor.rgb * (ndotl * 0.74);
                fixed3 col = baseAlbedo * lighting * contactAO + rim * _SkyColor.rgb + _EmissionColor.rgb;
                return fixed4(col, 1.0);
            }
            ENDCG
        }
    }
}
