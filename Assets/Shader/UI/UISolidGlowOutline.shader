Shader "Custom/UI/SolidGlowOutline"
{
	Properties
	{
		[PerRendererData] _MainTex ("Sprite Texture", 2D) = "white" {}
		_Color ("Tint", Color) = (1, 1, 1, 1)

		_StencilComp ("Stencil Comparison", Float) = 8
		_Stencil ("Stencil ID", Float) = 0
		_StencilOp ("Stencil Operation", Float) = 0
		_StencilWriteMask ("Stencil Write Mask", Float) = 255
		_StencilReadMask ("Stencil Read Mask", Float) = 255

		_ColorMask ("Color Mask", Float) = 15

		[Toggle(UNITY_UI_ALPHACLIP)] _UseUIAlphaClip ("Use Alpha Clip", Float) = 0
	}

	SubShader
	{
		Tags
		{
			"Queue" = "Transparent"
			"IgnoreProjector" = "True"
			"RenderType" = "Transparent"
			"PreviewType" = "Plane"
			"CanUseSpriteAtlas" = "True"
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
			Name "Default"
			CGPROGRAM
			#pragma vertex vert
			#pragma fragment frag
			#pragma target 2.0

			#include "UnityCG.cginc"
			#include "UnityUI.cginc"

			#pragma multi_compile_local _ UNITY_UI_CLIP_RECT
			#pragma multi_compile_local _ UNITY_UI_ALPHACLIP

			struct appdata_t
			{
				float4 vertex   : POSITION;
				float4 color    : COLOR;
				float2 texcoord : TEXCOORD0;
				float4 uvBounds : TEXCOORD1;
				float4 uvStep   : TEXCOORD2;
				UNITY_VERTEX_INPUT_INSTANCE_ID
			};

			struct v2f
			{
				float4 vertex        : SV_POSITION;
				fixed4 color         : COLOR;
				float2 texcoord      : TEXCOORD0;
				float4 worldPosition : TEXCOORD1;
				float4 uvBounds      : TEXCOORD2;
				float2 uvStep        : TEXCOORD3;
				UNITY_VERTEX_OUTPUT_STEREO
			};

			sampler2D _MainTex;
			fixed4 _Color;
			fixed4 _TextureSampleAdd;
			float4 _ClipRect;
			float4 _MainTex_ST;

			v2f vert(appdata_t v)
			{
				v2f OUT;
				UNITY_SETUP_INSTANCE_ID(v);
				UNITY_INITIALIZE_VERTEX_OUTPUT_STEREO(OUT);

				OUT.worldPosition = v.vertex;
				OUT.vertex = UnityObjectToClipPos(OUT.worldPosition);
				OUT.texcoord = TRANSFORM_TEX(v.texcoord, _MainTex);
				OUT.color = v.color * _Color;

				// TEXCOORD1が未設定の場合は全領域(0,0,1,1)にフォールバック
				bool validBounds = (v.uvBounds.z > v.uvBounds.x) && (v.uvBounds.w > v.uvBounds.y);
				OUT.uvBounds = validBounds ? v.uvBounds : float4(0.0, 0.0, 1.0, 1.0);
				OUT.uvStep = v.uvStep.xy;

				return OUT;
			}

			float SampleBoundsAlpha(float2 uv, float4 bounds)
			{
				float inBounds = step(bounds.x, uv.x) * step(uv.x, bounds.z) * step(bounds.y, uv.y) * step(uv.y, bounds.w);
				float2 clampedUV = clamp(uv, bounds.xy, bounds.zw);
				float texAlpha = saturate(tex2D(_MainTex, clampedUV).a + _TextureSampleAdd.a);
				return texAlpha * inBounds;
			}

			fixed4 frag(v2f IN) : SV_Target
			{
				float2 stepUV = IN.uvStep;
				// フォールバック: uvStepがゼロの場合は画面微分で近似
				if (stepUV.x <= 1e-6 && stepUV.y <= 1e-6)
				{
					stepUV = fwidth(IN.texcoord) * 3.5;
				}

				float centerAlpha = SampleBoundsAlpha(IN.texcoord, IN.uvBounds);

				// 12方向の外周リングと8方向の中間リングでスプライト輪郭を拡張
				float outerMax = 0.0;
				outerMax = max(outerMax, SampleBoundsAlpha(IN.texcoord + float2( 1.0000,  0.0000) * stepUV, IN.uvBounds));
				outerMax = max(outerMax, SampleBoundsAlpha(IN.texcoord + float2( 0.8660,  0.5000) * stepUV, IN.uvBounds));
				outerMax = max(outerMax, SampleBoundsAlpha(IN.texcoord + float2( 0.5000,  0.8660) * stepUV, IN.uvBounds));
				outerMax = max(outerMax, SampleBoundsAlpha(IN.texcoord + float2( 0.0000,  1.0000) * stepUV, IN.uvBounds));
				outerMax = max(outerMax, SampleBoundsAlpha(IN.texcoord + float2(-0.5000,  0.8660) * stepUV, IN.uvBounds));
				outerMax = max(outerMax, SampleBoundsAlpha(IN.texcoord + float2(-0.8660,  0.5000) * stepUV, IN.uvBounds));
				outerMax = max(outerMax, SampleBoundsAlpha(IN.texcoord + float2(-1.0000,  0.0000) * stepUV, IN.uvBounds));
				outerMax = max(outerMax, SampleBoundsAlpha(IN.texcoord + float2(-0.8660, -0.5000) * stepUV, IN.uvBounds));
				outerMax = max(outerMax, SampleBoundsAlpha(IN.texcoord + float2(-0.5000, -0.8660) * stepUV, IN.uvBounds));
				outerMax = max(outerMax, SampleBoundsAlpha(IN.texcoord + float2( 0.0000, -1.0000) * stepUV, IN.uvBounds));
				outerMax = max(outerMax, SampleBoundsAlpha(IN.texcoord + float2( 0.5000, -0.8660) * stepUV, IN.uvBounds));
				outerMax = max(outerMax, SampleBoundsAlpha(IN.texcoord + float2( 0.8660, -0.5000) * stepUV, IN.uvBounds));

				float2 halfStep = stepUV * 0.5;
				float innerMax = 0.0;
				innerMax = max(innerMax, SampleBoundsAlpha(IN.texcoord + float2( 1.0000,  0.0000) * halfStep, IN.uvBounds));
				innerMax = max(innerMax, SampleBoundsAlpha(IN.texcoord + float2( 0.7071,  0.7071) * halfStep, IN.uvBounds));
				innerMax = max(innerMax, SampleBoundsAlpha(IN.texcoord + float2( 0.0000,  1.0000) * halfStep, IN.uvBounds));
				innerMax = max(innerMax, SampleBoundsAlpha(IN.texcoord + float2(-0.7071,  0.7071) * halfStep, IN.uvBounds));
				innerMax = max(innerMax, SampleBoundsAlpha(IN.texcoord + float2(-1.0000,  0.0000) * halfStep, IN.uvBounds));
				innerMax = max(innerMax, SampleBoundsAlpha(IN.texcoord + float2(-0.7071, -0.7071) * halfStep, IN.uvBounds));
				innerMax = max(innerMax, SampleBoundsAlpha(IN.texcoord + float2( 0.0000, -1.0000) * halfStep, IN.uvBounds));
				innerMax = max(innerMax, SampleBoundsAlpha(IN.texcoord + float2( 0.7071, -0.7071) * halfStep, IN.uvBounds));

				float dilatedAlpha = max(outerMax * 0.85, innerMax);
				// 元スプライトの不透明内部は切り抜き、外周枠線だけを純粋な単色で描画
				float innerCutout = 1.0 - smoothstep(0.05, 0.35, centerAlpha);
				float finalAlpha = saturate(dilatedAlpha * innerCutout) * IN.color.a;

				#ifdef UNITY_UI_CLIP_RECT
				finalAlpha *= UnityGet2DClipping(IN.worldPosition.xy, _ClipRect);
				#endif

				#ifdef UNITY_UI_ALPHACLIP
				clip(finalAlpha - 0.001);
				#endif

				// 元テクスチャRGBは参照せず、頂点カラーのみで発光色を描画
				return fixed4(IN.color.rgb, finalAlpha);
			}
			ENDCG
		}
	}
}
