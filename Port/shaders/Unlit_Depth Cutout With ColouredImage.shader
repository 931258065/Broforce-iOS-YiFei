// Rewrite of the game's "Unlit/Depth Cutout With ColouredImage" for GLES3/Metal.
// Same name and properties as the original, so existing materials pick it up.
//
// Characters (bros, enemies) use this one, terrain and the rescued hostages use
// "Unlit/Depth Cutout With Image", which is why the hostages always looked right while
// the bros looked half-ghostly, with their body merging into the dark level background.
// The tint is a 0.5 grey on every character material and is meant to be neutral: it
// doubles the RGB. It must NOT touch alpha - multiplying alpha by 0.5 made every
// character blend at 50% opacity, hiding dark body colours against dark backgrounds.
Shader "Unlit/Depth Cutout With ColouredImage" {
	Properties {
		_MainTex ("Base (RGB), Alpha (A)", 2D) = "white" {}
		_TintColor ("Tint Color", Color) = (0.5,0.5,0.5,0.5)
	}
	SubShader {
		Tags { "Queue"="Background" "IgnoreProjector"="True" }
		LOD 100

		Pass {
			Blend SrcAlpha OneMinusSrcAlpha
			ZTest LEqual
			ZWrite On
			Cull Off
			ColorMask RGB
			Lighting Off

			CGPROGRAM
			#pragma vertex vert
			#pragma fragment frag
			#include "UnityCG.cginc"

			sampler2D _MainTex;
			float4 _MainTex_ST;
			fixed4 _TintColor;
			// Global A/B switch (Scripts/devlink.py: "legacy 1"): restores the previous
			// formula so the old behaviour can be compared on the device.
			float _LegacyTint;

			struct appdata {
				float4 vertex : POSITION;
				fixed4 color : COLOR;
				float2 uv : TEXCOORD0;
			};

			struct v2f {
				fixed4 color : COLOR;
				float2 uv : TEXCOORD0;
				float4 pos : SV_POSITION;
			};

			v2f vert (appdata v) {
				v2f o;
				o.color = saturate(v.color);
				o.uv = TRANSFORM_TEX(v.uv, _MainTex);
				o.pos = UnityObjectToClipPos(v.vertex);
				return o;
			}

			fixed4 frag (v2f i) : SV_Target {
				fixed4 tex = tex2D(_MainTex, i.uv);
				fixed4 c = tex * i.color;
				if (_LegacyTint > 0.5) {
					c = tex * i.color * _TintColor;
					clip(c.a - 0.0101);
					return c + c;
				}
				// All four channels scaled by _TintColor*2 and clamped: a 0.5 grey
				// tint doubles back to neutral, _TintColor.a=0.3176 on dust poofs
				// makes them ~63% transparent, and (r,0,0,0.5) on *Hurt materials
				// flashes opaque red. RGB was previously scaled but alpha was not,
				// which is why dust rendered as opaque white blobs.
				c *= saturate(_TintColor * 2.0);
				clip(c.a - 0.2001);
				return c;
			}
			ENDCG
		}
	}
}
