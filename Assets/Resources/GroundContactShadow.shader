Shader "TowerDefense/GroundContactShadow"
{
    // Soft radial/strip ambient-occlusion decal placed under buildings, palisade walls,
    // trees and boulders so they feel rooted into the terrain.
    Properties
    {
        _Color ("Shadow Tint", Color) = (0.07, 0.05, 0.04, 0.32)
    }

    SubShader
    {
        Tags { "RenderType"="Transparent" "Queue"="Geometry-5" }

        Pass
        {
            Cull Off
            ZWrite Off
            ZTest LEqual
            Blend SrcAlpha OneMinusSrcAlpha
            Offset -1, -1

            CGPROGRAM
            #pragma vertex Vert
            #pragma fragment Frag
            #pragma multi_compile_instancing
            #include "UnityCG.cginc"

            float4 _Color;

            struct Attributes
            {
                float4 vertex : POSITION;
                float4 color : COLOR;
                UNITY_VERTEX_INPUT_INSTANCE_ID
            };

            struct Varyings
            {
                float4 position : SV_POSITION;
                float4 color : TEXCOORD0;
            };

            Varyings Vert(Attributes input)
            {
                UNITY_SETUP_INSTANCE_ID(input);
                Varyings output;
                output.position = UnityObjectToClipPos(input.vertex);
                output.color = input.color;
                return output;
            }

            fixed4 Frag(Varyings input) : SV_Target
            {
                float alpha = input.color.a * _Color.a;
                return fixed4(_Color.rgb, alpha);
            }
            ENDCG
        }
    }
}
