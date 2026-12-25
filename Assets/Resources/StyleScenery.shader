Shader "TowerDefense/StyleScenery"
{
    // GPU-instanced low-poly stylized shader for scenery (trees, rocks, cliffs, bushes,
    // bones, totems, hunting camp) and the prehistoric palisade wall.
    // Matches StyleSkinned's three-band faceted shading, warm/cool lighting tint, subtle
    // ground-contact vertical darkening, and unified stencil planar drop shadow.
    Properties
    {
        _Color ("Tint", Color) = (1, 1, 1, 1)
        _ShadowStrength ("Shadow strength", Range(0, 1)) = 0.38
        _ShadowPlane ("Shadow plane height", Float) = 0
        _GroundShade ("Ground contact darkening", Range(0, 0.5)) = 0.20
    }

    CGINCLUDE
    #include "UnityCG.cginc"

    float4 _Color;
    float _ShadowStrength;
    float _ShadowPlane;
    float _GroundShade;
    float4 _TdLightPosRadius[8];
    float4 _TdLightColor[8];
    int _TdLightCount;

    static const float3 LightDirection = float3(-0.533, 0.775, 0.339);
    static const float3 ShadowDirection = float3(-0.24, 0.955, 0.155);
    ENDCG

    SubShader
    {
        Tags { "RenderType"="Opaque" "Queue"="Geometry" }

        Pass
        {
            Name "Shadow"
            Cull Off
            ZWrite Off
            Blend SrcAlpha OneMinusSrcAlpha
            Offset -1, -1
            Stencil { Ref 64 ReadMask 64 WriteMask 64 Comp NotEqual Pass Replace }
            CGPROGRAM
            #pragma vertex VertShadow
            #pragma fragment FragShadow
            #pragma multi_compile_instancing

            struct Attributes
            {
                float4 vertex : POSITION;
                UNITY_VERTEX_INPUT_INSTANCE_ID
            };

            float4 VertShadow(Attributes input) : SV_POSITION
            {
                UNITY_SETUP_INSTANCE_ID(input);
                if (_ShadowStrength <= 0.001)
                {
                    return float4(0.0, 0.0, -1.0, 1.0);
                }

                float3 world = mul(unity_ObjectToWorld, input.vertex).xyz;
                float plane = _ShadowPlane <= 0.001 ? 0.028 : _ShadowPlane + 0.012;
                float above = max(0.0, world.y - plane);
                world.xz -= ShadowDirection.xz / ShadowDirection.y * above;
                world.y = plane;
                return mul(UNITY_MATRIX_VP, float4(world, 1.0));
            }

            fixed4 FragShadow() : SV_Target
            {
                return float4(0.06, 0.05, 0.07, _ShadowStrength);
            }
            ENDCG
        }

        Pass
        {
            Name "Body"
            Cull Off
            ZWrite On
            CGPROGRAM
            #pragma vertex VertBody
            #pragma fragment FragBody
            #pragma multi_compile_instancing

            struct Attributes
            {
                float4 vertex : POSITION;
                float4 color : COLOR;
                UNITY_VERTEX_INPUT_INSTANCE_ID
            };

            struct Varyings
            {
                float4 position : SV_POSITION;
                float3 world : TEXCOORD0;
                float4 color : TEXCOORD1;
            };

            Varyings VertBody(Attributes input)
            {
                UNITY_SETUP_INSTANCE_ID(input);
                Varyings output;
                output.position = UnityObjectToClipPos(input.vertex);
                output.world = mul(unity_ObjectToWorld, input.vertex).xyz;
                output.color = input.color;
                return output;
            }

            fixed4 FragBody(Varyings input) : SV_Target
            {
                float3 normal = normalize(cross(ddy(input.world), ddx(input.world)));
                if (dot(normal, _WorldSpaceCameraPos - input.world) < 0.0) normal = -normal;
                float lighting = saturate(dot(normal, LightDirection));
                float3 bandTint = lighting > 0.72
                    ? float3(1.03, 1.01, 0.96)
                    : (lighting > 0.35 ? float3(0.81, 0.80, 0.79) : float3(0.56, 0.57, 0.61));
                float3 color = input.color.rgb * _Color.rgb * bandTint;
                if (_GroundShade > 0.001)
                {
                    float groundFactor = 1.0 - _GroundShade * (1.0 - smoothstep(0.0, 0.65, max(0.0, input.world.y)));
                    color *= groundFactor;
                }

                float3 albedo = input.color.rgb * _Color.rgb;
                for (int li = 0; li < 8; li++)
                {
                    if (li >= _TdLightCount) break;
                    float3 toLight = _TdLightPosRadius[li].xyz - input.world;
                    float dist = length(toLight);
                    float atten = saturate(1.0 - dist / max(0.01, _TdLightPosRadius[li].w));
                    atten *= atten;
                    float ndl = saturate(dot(normal, toLight / max(0.001, dist)) * 0.65 + 0.35);
                    color += albedo * _TdLightColor[li].rgb * (_TdLightColor[li].a * atten * ndl);
                }

                return float4(color, 1.0);
            }
            ENDCG
        }
    }
}
