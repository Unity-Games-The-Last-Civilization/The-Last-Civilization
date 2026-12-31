Shader "Level03/R5g/HolographicLens"
{
    Properties
    {
        _GlassTint ("Transparent glass tint", Color) = (.16,.32,.29,.04)
        _ReticleColor ("Red reticle", Color) = (1,.035,.025,1)
        _ReticleEnabled ("ADS reticle", Float) = 0
        _RingRadius ("Projected ring radius", Float) = .015
    }
    SubShader
    {
        Tags { "Queue"="Transparent" "RenderType"="Transparent" "IgnoreProjector"="True" }
        Cull Off
        ZWrite Off
        ZTest LEqual
        Blend One OneMinusSrcAlpha
        Pass
        {
            CGPROGRAM
            #pragma target 3.0
            #pragma vertex vert
            #pragma fragment frag
            #include "UnityCG.cginc"
            float4 _GlassTint, _ReticleColor;
            float _ReticleEnabled, _RingRadius;
            struct appdata { float4 vertex : POSITION; };
            struct v2f { float4 pos : SV_POSITION; float4 screen : TEXCOORD0; };
            v2f vert(appdata v)
            {
                v2f o;
                o.pos=UnityObjectToClipPos(v.vertex);
                o.screen=ComputeScreenPos(o.pos);
                return o;
            }
            fixed4 frag(v2f i) : SV_Target
            {
                // The shader is evaluated on the original glass polygons only.
                float2 p=i.screen.xy/i.screen.w-.5;
                p.x*=_ScreenParams.x/_ScreenParams.y;
                float d=length(p);
                float px=1.0/max(1.0,_ScreenParams.y);
                float aa=max(fwidth(d)*.65,px*.65);
                float thickness=max(px*.65,_RingRadius*.072);
                float ring=1-smoothstep(thickness,thickness+aa,abs(d-_RingRadius));
                float dotRadius=max(px*.8,_RingRadius*.09);
                float dot=1-smoothstep(dotRadius,dotRadius+aa,d);
                float ret=saturate(max(ring,dot)*_ReticleEnabled);
                float glass=saturate(_GlassTint.a);
                float opacity=ret+glass*(1-ret);
                float3 rgb=_ReticleColor.rgb*ret+_GlassTint.rgb*glass*(1-ret);
                return float4(rgb,opacity);
            }
            ENDCG
        }
    }
    FallBack Off
}