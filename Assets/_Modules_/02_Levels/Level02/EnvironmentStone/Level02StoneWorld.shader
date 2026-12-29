// 第二關專用：以世界座標貼圖的石面與面板，凹凸由貼圖明暗推算，不需要另外的法線圖。
Shader "Level02/Stone World"
{
    Properties
    {
        _MainTex ("Stone Texture", 2D) = "gray" {}
        _Color ("Tint", Color) = (1,1,1,1)
        _TileSize ("Meters Per Tile", Range(0.5, 20)) = 4
        _Bump ("Roughness Relief", Range(0, 12)) = 4
        _Grime ("Large Scale Grime", Range(0, 1)) = 0.45
        _BaseHeight ("Grime Base Height", Float) = 0.25
        _EdgeGrime ("Grime Near Floor", Range(0, 1)) = 0
        _Glossiness ("Smoothness", Range(0,1)) = 0.06
        _Metallic ("Metallic", Range(0,1)) = 0
        _Glow ("Cyan Line Glow", Range(0, 6)) = 0
    }
    SubShader
    {
        Tags { "RenderType"="Opaque" }
        LOD 200

        CGPROGRAM
        #pragma surface surf Standard fullforwardshadows vertex:vert
        #pragma target 3.0

        sampler2D _MainTex;
        float4 _MainTex_TexelSize;
        fixed4 _Color;
        float _TileSize, _Bump, _Grime, _BaseHeight, _EdgeGrime;
        half _Glossiness, _Metallic, _Glow;

        struct Input
        {
            float2 stoneUV;
            float height;
        };

        void vert(inout appdata_full v, out Input o)
        {
            UNITY_INITIALIZE_OUTPUT(Input, o);
            float3 world = mul(unity_ObjectToWorld, v.vertex).xyz;
            float3 n = UnityObjectToWorldNormal(v.normal);
            float3 a = abs(n);
            float3 t = float3(1, 0, 0), b = float3(0, 1, 0);
            if (a.y > a.x && a.y > a.z) b = float3(0, 0, 1);
            else if (a.x > a.z) t = float3(0, 0, 1);
            o.stoneUV = float2(dot(world, t), dot(world, b)) / max(_TileSize, 0.01);
            o.height = world.y;
            v.tangent.xyz = normalize(mul((float3x3)unity_WorldToObject, t));
            v.tangent.w = (dot(cross(n, t), b) < 0 ? -1 : 1) * unity_WorldTransformParams.w;
        }

        float Height(float2 uv) { return dot(tex2D(_MainTex, uv).rgb, float3(0.3, 0.59, 0.11)); }

        void surf(Input IN, inout SurfaceOutputStandard o)
        {
            float2 uv = IN.stoneUV;
            float2 s = max(_MainTex_TexelSize.xy * 2, fwidth(uv) * 0.75);
            float h = Height(uv);
            float2 slope = float2(Height(uv + float2(s.x, 0)) - h, Height(uv + float2(0, s.y)) - h);
            fixed3 stone = tex2D(_MainTex, uv).rgb;
            float broad = Height(uv.yx * 0.23 + 0.37);
            // 青藍色像素視為燈條：不受髒污影響，並自行發光。
            fixed3 line_ = stone * smoothstep(0.18, 0.45, min(stone.g, stone.b) - stone.r);
            stone *= lerp(1, saturate(broad * 1.9), _Grime);
            stone *= 1 - _EdgeGrime * saturate(1 - (IN.height - _BaseHeight) / 1.4);
            o.Albedo = stone * _Color.rgb;
            o.Normal = normalize(float3(-slope * _Bump, 1));
            o.Metallic = _Metallic;
            o.Emission = line_ * _Glow;
            o.Smoothness = _Glossiness;
            o.Alpha = 1;
        }
        ENDCG
    }
    FallBack "Diffuse"
}
