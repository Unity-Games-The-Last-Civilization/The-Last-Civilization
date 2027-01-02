Shader "Level01/ApocalypseSky"
{
    Properties
    {
        _ZenithColor ("Zenith Color", Color) = (0.11, 0.13, 0.17, 1.0)
        _MidSkyColor ("Mid Sky Color", Color) = (0.31, 0.25, 0.22, 1.0)
        _HorizonColor ("Horizon Fog Color", Color) = (0.52, 0.36, 0.26, 1.0)
        _GroundColor ("Below Horizon Color", Color) = (0.20, 0.16, 0.14, 1.0)
        _CloudDarkColor ("Cloud Shadow Color", Color) = (0.15, 0.14, 0.16, 1.0)
        _CloudLitColor ("Cloud Rim Color", Color) = (0.72, 0.43, 0.24, 1.0)
        _SunColor ("Apocalyptic Sun Color", Color) = (1.0, 0.62, 0.30, 1.0)
        _SunDir ("Sun Direction", Vector) = (0.45, 0.32, -0.83, 0.0)
        _CloudSpeed ("Cloud Drift Speed", Float) = 0.012
        _CloudCoverage ("Cloud Coverage", Range(0.0, 1.0)) = 0.62
    }

    SubShader
    {
        Tags { "Queue"="Background" "RenderType"="Background" "PreviewType"="Skybox" }
        Cull Off
        ZWrite Off

        Pass
        {
            CGPROGRAM
            #pragma target 3.0
            #pragma vertex vert
            #pragma fragment frag
            #include "UnityCG.cginc"

            fixed4 _ZenithColor;
            fixed4 _MidSkyColor;
            fixed4 _HorizonColor;
            fixed4 _GroundColor;
            fixed4 _CloudDarkColor;
            fixed4 _CloudLitColor;
            fixed4 _SunColor;
            float4 _SunDir;
            float _CloudSpeed;
            float _CloudCoverage;

            struct appdata
            {
                float4 vertex : POSITION;
            };

            struct v2f
            {
                float4 pos : SV_POSITION;
                float3 dir : TEXCOORD0;
            };

            float hash21(float2 p)
            {
                p = frac(p * float2(123.34, 456.21));
                p += dot(p, p + 45.32);
                return frac(p.x * p.y);
            }

            float valueNoise(float2 p)
            {
                float2 i = floor(p);
                float2 f = frac(p);
                f = f * f * (3.0 - 2.0 * f);

                float a = hash21(i);
                float b = hash21(i + float2(1.0, 0.0));
                float c = hash21(i + float2(0.0, 1.0));
                float d = hash21(i + float2(1.0, 1.0));

                return lerp(lerp(a, b, f.x), lerp(c, d, f.x), f.y);
            }

            float fbm3(float2 p)
            {
                float v = 0.0;
                float amp = 0.54;
                float2x2 rot = float2x2(0.80, -0.60, 0.60, 0.80);
                UNITY_UNROLL
                for (int k = 0; k < 3; k++)
                {
                    v += amp * valueNoise(p);
                    p = mul(rot, p) * 2.04 + float2(11.3, 7.7);
                    amp *= 0.50;
                }
                return v;
            }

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
                float y = d.y;

                // Sky vertical gradient: dense dusty rust-amber horizon -> smoky dusk zenith
                float up01 = saturate(y);
                float3 sky = lerp(_HorizonColor.rgb, _MidSkyColor.rgb, smoothstep(0.0, 0.28, up01));
                sky = lerp(sky, _ZenithColor.rgb, smoothstep(0.18, 0.85, up01));

                // Below horizon blends smoothly into scorched earth tone
                float belowMask = smoothstep(0.02, -0.18, y);
                sky = lerp(sky, _GroundColor.rgb, belowMask);

                // Veiled hazy sun disc + dusty atmospheric scattering glow
                float3 sunDir = normalize(_SunDir.xyz);
                float sunDot = saturate(dot(d, sunDir));
                float wideHalo = pow(sunDot, 5.0) * 0.36;
                float tightHalo = pow(sunDot, 42.0) * 0.55;
                float sunDisc = smoothstep(0.9972, 0.9992, sunDot) * 1.15;
                float aboveHorizon = smoothstep(-0.04, 0.08, y);
                sky += _SunColor.rgb * (wideHalo + tightHalo + sunDisc) * aboveHorizon;

                // Procedural drifting apocalyptic storm / ash clouds
                if (y > 0.005)
                {
                    float2 cloudUV = d.xz / (y + 0.22) * 1.45;
                    float2 wind = float2(_Time.y * _CloudSpeed, _Time.y * _CloudSpeed * 0.38);

                    float c1 = fbm3(cloudUV + wind);
                    float c2 = valueNoise(cloudUV * 2.35 - wind * 1.4 + float2(4.2, 9.1));
                    float cloudDensity = saturate((c1 * 0.74 + c2 * 0.26) - (1.0 - _CloudCoverage));
                    cloudDensity = smoothstep(0.02, 0.48, cloudDensity);

                    // Fade clouds gracefully near the smoggy horizon
                    float horizonFade = smoothstep(0.01, 0.24, y);
                    cloudDensity *= horizonFade;

                    // Under-lit warm amber cloud edges near sun direction, heavy dark ash cloud bodies elsewhere
                    float cloudRim = pow(sunDot, 3.0) * 0.65 + smoothstep(0.35, 0.08, c1) * 0.35;
                    float3 cloudCol = lerp(_CloudDarkColor.rgb, _CloudLitColor.rgb, saturate(cloudRim));
                    sky = lerp(sky, cloudCol, cloudDensity * 0.82);
                }

                // Thick dusty horizon haze band so endless ground merges seamlessly with sky
                float horizonBand = exp(-abs(y) * 9.5);
                sky = lerp(sky, _HorizonColor.rgb * (1.0 + wideHalo * 0.45), horizonBand * 0.72);

                return fixed4(sky, 1.0);
            }
            ENDCG
        }
    }
}
