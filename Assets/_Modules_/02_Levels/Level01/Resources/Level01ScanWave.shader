Shader "Level01/ScanWavePostEffect"
{
    Properties
    {
        _MainTex ("Scene Texture", 2D) = "white" {}
        _LightBlueTint ("Covered Surface Light Blue", Color) = (0.44, 0.84, 1.0, 1.0)
        _DeepBlueShadow ("Shadowed Surface Deep Blue", Color) = (0.03, 0.16, 0.56, 1.0)
        _WaveEdgeColor ("Wavefront Edge Cyan", Color) = (0.42, 0.94, 1.0, 1.0)
        _ScanCenter ("Scan Center", Vector) = (0, 0, 0, 0)
        _ScanRadius ("Scan Radius", Float) = 0.0
        _ScanMaxRadius ("Scan Max Radius", Float) = 32.0
        _ScanAlpha ("Scan Alpha", Range(0, 1)) = 0.0
        _RingWidth ("Wavefront Width", Float) = 2.4
        _SunDir ("Sun Direction", Vector) = (0.4, 0.8, -0.4, 0)
    }

    SubShader
    {
        Cull Off
        ZWrite Off
        ZTest Always

        Pass
        {
            CGPROGRAM
            #pragma target 3.0
            #pragma vertex vert
            #pragma fragment frag
            #include "UnityCG.cginc"

            sampler2D _MainTex;
            float4 _MainTex_TexelSize;
            sampler2D _CameraDepthTexture;

            fixed4 _LightBlueTint;
            fixed4 _DeepBlueShadow;
            fixed4 _WaveEdgeColor;
            float4 _ScanCenter;
            float _ScanRadius;
            float _ScanMaxRadius;
            float _ScanAlpha;
            float _RingWidth;
            float4 _SunDir;

            float4 _FrustumCornerBL;
            float4 _FrustumCornerBR;
            float4 _FrustumCornerTL;
            float4 _FrustumCornerTR;

            struct appdata
            {
                float4 vertex : POSITION;
                float2 uv : TEXCOORD0;
            };

            struct v2f
            {
                float4 pos : SV_POSITION;
                float2 uv : TEXCOORD0;
                float2 depthUV : TEXCOORD1;
            };

            v2f vert(appdata v)
            {
                v2f o;
                o.pos = UnityObjectToClipPos(v.vertex);
                o.uv = v.uv;
                o.depthUV = v.uv;
                #if UNITY_UV_STARTS_AT_TOP
                if (_MainTex_TexelSize.y < 0.0)
                {
                    o.depthUV.y = 1.0 - o.depthUV.y;
                }
                #endif
                return o;
            }

            fixed4 frag(v2f i) : SV_Target
            {
                fixed4 sceneCol = tex2D(_MainTex, i.uv);

                if (_ScanAlpha <= 0.001 || _ScanRadius <= 0.01)
                {
                    return sceneCol;
                }

                float rawDepth = SAMPLE_DEPTH_TEXTURE(_CameraDepthTexture, i.depthUV);
                float depth01 = Linear01Depth(rawDepth);

                // Leave skybox untouched so only world surfaces show the scan wave.
                if (depth01 >= 0.998)
                {
                    return sceneCol;
                }

                // Reconstruct exact world-space position from depth + frustum corner rays.
                float3 rayBottom = lerp(_FrustumCornerBL.xyz, _FrustumCornerBR.xyz, i.depthUV.x);
                float3 rayTop    = lerp(_FrustumCornerTL.xyz, _FrustumCornerTR.xyz, i.depthUV.x);
                float3 ray       = lerp(rayBottom, rayTop, i.depthUV.y);
                float3 worldPos  = _WorldSpaceCameraPos + ray * depth01;

                float dist = distance(worldPos, _ScanCenter.xyz);

                // Smooth mask for surfaces currently covered by the expanding sphere.
                float insideMask = 1.0 - smoothstep(_ScanRadius - 0.20, _ScanRadius + 0.06, dist);
                if (insideMask <= 0.0001)
                {
                    return sceneCol;
                }

                // Reconstruct surface normal from world position derivatives, guaranteed camera-facing on all APIs.
                float3 dpdx = ddx(worldPos);
                float3 dpdy = ddy(worldPos);
                float3 crossN = cross(dpdy, dpdx);
                float crossLen = length(crossN);
                float3 worldNormal = crossLen > 1e-6 ? (crossN / crossLen) : float3(0, 1, 0);
                float3 viewDir = normalize(_WorldSpaceCameraPos - worldPos);
                if (dot(worldNormal, viewDir) < 0.0)
                {
                    worldNormal = -worldNormal;
                }

                // Determine shadow factor combining linear scene luminance and sun-facing angle.
                float lum = dot(sceneCol.rgb, float3(0.299, 0.587, 0.114));
                float darkMask = 1.0 - smoothstep(0.018, 0.22, lum);
                float sunDot = dot(worldNormal, normalize(_SunDir.xyz));
                float backLitMask = 1.0 - smoothstep(-0.08, 0.30, sunDot);
                float shadowMask = saturate(max(darkMask, backLitMask * 0.85));

                // Lit surfaces covered by the scan sphere -> intuitive translucent light blue.
                float3 litSurfaceCol = lerp(
                    sceneCol.rgb,
                    sceneCol.rgb * float3(0.58, 0.88, 1.20) + _LightBlueTint.rgb * 0.24,
                    0.56
                );

                // Shadowed / dark areas covered by the scan sphere -> rich deep blue.
                float3 shadowSurfaceCol = lerp(
                    sceneCol.rgb * float3(0.16, 0.32, 1.25) + _DeepBlueShadow.rgb * 0.72,
                    _DeepBlueShadow.rgb * 1.15,
                    0.42
                );

                float3 coveredCol = lerp(litSurfaceCol, shadowSurfaceCol, shadowMask);

                // Leading wavefront glow right where the sphere boundary sweeps surfaces.
                float edgeDist = max(0.0, _ScanRadius - dist);
                float leadBand = smoothstep(_RingWidth, 0.0, edgeDist) * insideMask;
                float crispEdge = exp(-edgeDist * 4.5) * insideMask;

                // Subtle trailing concentric sonar rings + light 3D ground grid for spatial depth.
                float ripplePhase = frac((_ScanRadius - dist) * 0.35);
                float ripple = smoothstep(0.08, 0.0, abs(ripplePhase - 0.5)) * smoothstep(10.0, 0.0, edgeDist) * 0.16;

                float2 gridFrac = abs(frac(worldPos.xz * 0.5 - 0.5) - 0.5) / max(fwidth(worldPos.xz * 0.5), float2(1e-4, 1e-4));
                float gridLine = (1.0 - min(min(gridFrac.x, gridFrac.y), 1.0)) * 0.10 * smoothstep(12.0, 0.0, edgeDist);

                // Combine covered blue surface with wavefront rim and sonar accents.
                float3 finalCol = coveredCol;
                finalCol += _WaveEdgeColor.rgb * (leadBand * 0.28 + crispEdge * 0.55 + ripple + gridLine);

                // Gentle inner clarity taper when wave is very large so close view stays readable.
                float coverageStrength = lerp(0.84, 1.0, leadBand);
                float blendFactor = saturate(insideMask * _ScanAlpha * coverageStrength);

                sceneCol.rgb = lerp(sceneCol.rgb, finalCol, blendFactor);
                return sceneCol;
            }
            ENDCG
        }
    }
}
