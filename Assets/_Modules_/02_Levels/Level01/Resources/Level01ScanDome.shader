Shader "Level01/ScanDomeShell"
{
    Properties
    {
        _Color ("Dome Tint", Color) = (0.36, 0.80, 1.0, 0.22)
        _RimColor ("Rim Glow", Color) = (0.50, 0.94, 1.0, 0.55)
        _RimPower ("Rim Power", Float) = 2.6
        _Alpha ("Global Alpha", Range(0, 1)) = 0.0
    }

    SubShader
    {
        Tags { "Queue"="Transparent+50" "RenderType"="Transparent" "IgnoreProjector"="True" }
        Cull Off
        ZWrite Off
        Blend SrcAlpha OneMinusSrcAlpha

        Pass
        {
            CGPROGRAM
            #pragma vertex vert
            #pragma fragment frag
            #include "UnityCG.cginc"

            fixed4 _Color;
            fixed4 _RimColor;
            float _RimPower;
            float _Alpha;

            struct appdata
            {
                float4 vertex : POSITION;
                float3 normal : NORMAL;
            };

            struct v2f
            {
                float4 pos : SV_POSITION;
                float3 worldNormal : TEXCOORD0;
                float3 worldViewDir : TEXCOORD1;
            };

            v2f vert(appdata v)
            {
                v2f o;
                o.pos = UnityObjectToClipPos(v.vertex);
                float3 worldPos = mul(unity_ObjectToWorld, v.vertex).xyz;
                o.worldNormal = UnityObjectToWorldNormal(v.normal);
                o.worldViewDir = UnityWorldSpaceViewDir(worldPos);
                return o;
            }

            fixed4 frag(v2f i) : SV_Target
            {
                if (_Alpha <= 0.001)
                {
                    discard;
                }

                float3 n = normalize(i.worldNormal);
                float3 v = normalize(i.worldViewDir);
                float fresnel = pow(saturate(1.0 - abs(dot(n, v))), _RimPower);

                fixed3 col = lerp(_Color.rgb, _RimColor.rgb, fresnel);
                float alpha = lerp(_Color.a * 0.16, _RimColor.a * 0.55, fresnel) * _Alpha;
                return fixed4(col, saturate(alpha));
            }
            ENDCG
        }
    }
}
