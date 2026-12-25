Shader "TowerDefense/StyleSkinned"
{
    // Throwaway: a textured, skinned character (baked to a mesh each frame on the CPU) lit with
    // the same three-band flat shading and 80° planar drop shadow as the other style shaders.
    // The face normal comes from screen-space derivatives, so the mesh looks faceted and
    // single-sided cloth works with culling off.
    Properties
    {
        _MainTex ("Texture", 2D) = "white" {}
        _VertexColor ("Use vertex colour", Float) = 0
        _Color ("Tint (the mammoth's rage)", Color) = (1, 1, 1, 1)
        _ShadowStrength ("Shadow strength", Range(0, 1)) = 0.38
        _ShadowPlane ("Shadow plane height", Float) = 0
        // Subtle darkening near y = 0 so buildings and props feel rooted in the ground.
        _GroundShade ("Ground contact darkening", Range(0, 0.5)) = 0.16
        // A see-through ghost (the tower being placed, user 2026-11-12): _Color's alpha, blended,
        // without depth writes. The defaults draw it solid as before.
        [Enum(UnityEngine.Rendering.BlendMode)] _SrcBlend ("Source blend", Float) = 1
        [Enum(UnityEngine.Rendering.BlendMode)] _DstBlend ("Destination blend", Float) = 0
        _ZWrite ("Depth write", Float) = 1
        // The fire rock (user, 2026-11-12): the texture's orange cracks glow, unlit and pulsing.
        _Glow ("Glowing cracks", Float) = 0
        _HitFlash ("Hit Flash", Range(0, 1)) = 0
    }

    CGINCLUDE
    #include "UnityCG.cginc"

    sampler2D _MainTex;
    float _VertexColor;
    float4 _Color;
    float _ShadowStrength;
    float _ShadowPlane;
    float _GroundShade;
    float _ZWrite;
    float _Glow;
    float _HitFlash;
    float4 _TdLightPosRadius[8];
    float4 _TdLightColor[8];
    int _TdLightCount;
    static const float3 LightDirection = float3(-0.533, 0.775, 0.339);
    static const float3 ShadowDirection = float3(-0.24, 0.955, 0.155);

    float3 EvaluateDynamicLights(float3 worldPos)
    {
        float3 acc = float3(0.0, 0.0, 0.0);
        int count = min(_TdLightCount, 8);
        [loop]
        for (int i = 0; i < count; i++)
        {
            float3 delta = _TdLightPosRadius[i].xyz - worldPos;
            float radius = max(0.01, _TdLightPosRadius[i].w);
            float atten = saturate(1.0 - length(delta) / radius);
            acc += _TdLightColor[i].rgb * (_TdLightColor[i].a * atten * atten);
        }
        return acc;
    }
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
            #pragma vertex Vert
            #pragma fragment Frag

            float4 Vert(float4 vertex : POSITION) : SV_POSITION
            {
                if (_ShadowStrength <= 0.001)
                {
                    return float4(0.0, 0.0, -1.0, 1.0);
                }

                float3 world = mul(unity_ObjectToWorld, vertex).xyz;
                float plane = _ShadowPlane <= 0.001 ? 0.028 : _ShadowPlane + 0.012;
                float above = max(0.0, world.y - plane);
                world.xz -= ShadowDirection.xz / ShadowDirection.y * above;
                world.y = plane;
                return mul(UNITY_MATRIX_VP, float4(world, 1.0));
            }

            fixed4 Frag() : SV_Target
            {
                return float4(0.06, 0.05, 0.07, _ShadowStrength);
            }
            ENDCG
        }

        Pass
        {
            Name "Body"
            Cull Off
            Blend [_SrcBlend] [_DstBlend]
            ZWrite [_ZWrite]
            CGPROGRAM
            #pragma vertex Vert
            #pragma fragment Frag

            struct Varyings
            {
                float4 position : SV_POSITION;
                float2 uv : TEXCOORD0;
                float3 world : TEXCOORD1;
                float4 color : TEXCOORD2;
            };

            Varyings Vert(float4 vertex : POSITION, float2 uv : TEXCOORD0, float4 color : COLOR)
            {
                Varyings output;
                output.position = UnityObjectToClipPos(vertex);
                output.world = mul(unity_ObjectToWorld, vertex).xyz;
                output.uv = uv;
                output.color = color;
                return output;
            }

            fixed4 Frag(Varyings input) : SV_Target
            {
                float3 normal = normalize(cross(ddy(input.world), ddx(input.world)));
                float lighting = saturate(dot(normal, LightDirection));
                float3 albedo = _VertexColor > 0.5 ? input.color.rgb : tex2D(_MainTex, input.uv).rgb;
                float3 bandTint = lighting > 0.72 ? float3(1.03, 1.01, 0.96) : (lighting > 0.35 ? float3(0.81, 0.80, 0.79) : float3(0.56, 0.57, 0.61));
                float3 dynLight = EvaluateDynamicLights(input.world);
                float3 color = albedo * _Color.rgb * (bandTint + dynLight);
                if (_ShadowPlane <= 0.05 && _ZWrite > 0.5 && _GroundShade > 0.001)
                {
                    float groundFactor = 1.0 - _GroundShade * (1.0 - smoothstep(0.0, 0.55, max(0.0, input.world.y)));
                    color *= groundFactor;
                }
                if (_Glow > 0)
                {
                    // Bright orange in the texture is molten rock: it ignores the light and breathes,
                    // each patch on its own beat.
                    float hot = saturate((albedo.r - albedo.b - 0.2) * 3.0) * saturate((albedo.r - 0.45) * 3.0);
                    float pulse = 0.5 + 0.5 * sin(_Time.y * 3.2 + dot(input.uv, float2(23.0, 17.0)));
                    float3 molten = lerp(albedo, float3(1.0, 0.86, 0.5), 0.2 + 0.25 * pulse) * (1.2 + 0.3 * pulse);
                    color = lerp(color, molten * _Color.rgb, hot * _Glow);
                }

                color = lerp(color, float3(1.0, 0.96, 0.86), saturate(_HitFlash) * 0.72);
                return float4(color, _Color.a);
            }
            ENDCG
        }
    }
}
