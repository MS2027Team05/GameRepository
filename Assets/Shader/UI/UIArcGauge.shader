
Shader "UI/ArcGauge"
{
    Properties
    {
        [PerRendererData] _MainTex ("Sprite Texture", 2D) = "white" {}
        _Color ("Tint", Color) = (1,1,1,1)

        _Fill ("Fill", Range(0,1)) = 1
        _CenterUV ("Arc Center UV", Vector) = (0.5,0.5,0,0)
        _StartAngle ("Start Angle", Float) = 90
        _SweepAngle ("Sweep Angle", Float) = 152
        _AspectRatio ("Rect Aspect Ratio", Float) = 0.6666667

        _StencilComp ("Stencil Comparison", Float) = 8
        _Stencil ("Stencil ID", Float) = 0
        _StencilOp ("Stencil Operation", Float) = 0
        _StencilWriteMask ("Stencil Write Mask", Float) = 255
        _StencilReadMask ("Stencil Read Mask", Float) = 255
        _ColorMask ("Color Mask", Float) = 15
    }

    SubShader
    {
        Tags
        {
            "Queue"="Transparent"
            "IgnoreProjector"="True"
            "RenderType"="Transparent"
            "PreviewType"="Plane"
            "CanUseSpriteAtlas"="True"
        }

        Stencil
        {
            Ref [_Stencil]
            Comp [_StencilComp]
            Pass [_StencilOp]
            ReadMask [_StencilReadMask]
            WriteMask [_StencilWriteMask]
        }

        Cull Off
        Lighting Off
        ZWrite Off
        ZTest [unity_GUIZTestMode]
        Blend SrcAlpha OneMinusSrcAlpha
        ColorMask [_ColorMask]

        Pass
        {
            CGPROGRAM

            #pragma vertex vert
            #pragma fragment frag
            #pragma target 2.0
            #pragma multi_compile_local _ UNITY_UI_CLIP_RECT
            #pragma multi_compile_local _ UNITY_UI_ALPHACLIP

            #include "UnityCG.cginc"
            #include "UnityUI.cginc"

            struct appdata_t
            {
                float4 vertex : POSITION;
                float4 color : COLOR;
                float2 texcoord : TEXCOORD0;
            };

            struct v2f
            {
                float4 vertex : SV_POSITION;
                fixed4 color : COLOR;
                float2 uv : TEXCOORD0;
                float4 worldPosition : TEXCOORD1;
            };

            sampler2D _MainTex;
            fixed4 _Color;
            fixed4 _TextureSampleAdd;
            float4 _ClipRect;

            float _Fill;
            float4 _CenterUV;
            float _StartAngle;
            float _SweepAngle;
            float _AspectRatio;

            v2f vert(appdata_t v)
            {
                v2f o;
                o.worldPosition = v.vertex;
                o.vertex = UnityObjectToClipPos(v.vertex);
                o.uv = v.texcoord;
                o.color = v.color * _Color;
                return o;
            }

            fixed4 frag(v2f i) : SV_Target
            {
                fixed4 color =
                    (tex2D(_MainTex, i.uv) + _TextureSampleAdd)
                    * i.color;

                float2 direction = i.uv - _CenterUV.xy;

                // RectTransform‚Ìc‰¡”ä‚ðl—¶
                direction.x *= _AspectRatio;

                float angle =
                    atan2(direction.y, direction.x)
                    * 57.2957795;
                
                float sweep = abs(_SweepAngle);
                float delta;

                if (_SweepAngle >= 0)
                {
                    delta = angle - _StartAngle;

                    if (delta < 0)
                        delta += 360;
                }
                else
                {
                    delta = _StartAngle - angle;

                    if (delta < 0)
                        delta += 360;
                }

                // ƒGƒlƒ‹ƒM[Š„‡‚ðŽæ“¾
                float energyRatio = saturate(_Fill);

                // •\Ž¦‚·‚é‰~ŒÊ‚ÌŠp“x‚ðŒvŽZ
                float visibleAngle = sweep * energyRatio;

                // ŠJŽnˆÊ’u‚©‚ç‚ÌŠp“x‚ªA•\Ž¦”ÍˆÍ“à‚©”»’è
                float visibleDelta = delta - (sweep - visibleAngle);

                if (visibleDelta < 0.0 || delta > sweep)
                    discard;

                #ifdef UNITY_UI_CLIP_RECT
                color.a *= UnityGet2DClipping(
                    i.worldPosition.xy,
                    _ClipRect
                );
                #endif

                #ifdef UNITY_UI_ALPHACLIP
                clip(color.a - 0.001);
                #endif

                return color;
            }
            ENDCG
        }
    }
}
