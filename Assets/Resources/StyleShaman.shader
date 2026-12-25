Shader "TowerDefense/StyleShaman"
{
    // Stylized shader for the Prehistoric Shaman and his 3D staff:
    // matches the horde enemies' dark inverted-hull outline, faceted low-poly shading,
    // 80-degree planar drop shadow, status overlays (burn/poison/stun), and a subtle
    // pixelated texture grid, plus optional cyan glow on the staff's crystal.
    Properties
    {
        _MainTex ("Texture", 2D) = "white" {}
        _Color ("Tint", Color) = (1, 1, 1, 1)
        _ShadowStrength ("Shadow Strength", Range(0, 1)) = 0.38
        _ShadowPlane ("Shadow Plane Height", Float) = 0
        _OutlineWidth ("Outline Width (metres)", Float) = 0.022
        _OutlineFullAt ("Outline Full Distance", Float) = 11
        _OutlineColor ("Outline Color", Color) = (0.05, 0.08, 0.04, 1)
        _PixelGrid ("Texture Pixel Grid (0 = off)", Float) = 256
        _Burn ("Status Overlay (0 none, 1 burn, 2 poison, 3 stun)", Float) = 0
        _BurnColor ("Burning Overlay", Color) = (0.95, 0.45, 0.12, 1)
        _PoisonColor ("Poisoned Overlay", Color) = (0.42, 0.85, 0.22, 1)
        _StunColor ("Stunned Overlay", Color) = (1, 0.9, 0.45, 1)
        _CrystalGlow ("Crystal Glow Strength", Float) = 0
        _HealGlow ("Heal Cast Green Glow", Float) = 0
        _HitFlash ("Hit Flash", Range(0, 1)) = 0
    }

    CGINCLUDE
    #include "UnityCG.cginc"

    sampler2D _MainTex;
    float4 _Color;
    float _ShadowStrength;
    float _ShadowPlane;
    float _OutlineWidth;
    float _OutlineFullAt;
    float4 _OutlineColor;
    float _PixelGrid;
    float _Burn;
    float4 _BurnColor;
    float4 _PoisonColor;
    float4 _StunColor;
    float _CrystalGlow;
    float _HealGlow;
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

    float OutlineWidthAt(float3 worldPos, float width)
    {
        if (_OutlineFullAt <= 0.0 || unity_OrthoParams.w > 0.5)
        {
            return width;
        }
        return width * clamp(distance(worldPos, _WorldSpaceCameraPos) / _OutlineFullAt, 0.25, 1.0);
    }
    ENDCG

    SubShader
    {
        Tags { "RenderType"="Opaque" "Queue"="Geometry" }

        // 1. Stylized 80-degree planar drop shadow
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

            float4 VertShadow(float4 vertex : POSITION) : SV_POSITION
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

            fixed4 FragShadow() : SV_Target
            {
                return float4(0.06, 0.05, 0.07, _ShadowStrength);
            }
            ENDCG
        }

        // 2. Faceted, slightly pixelated body with status & crystal/heal glow
        Pass
        {
            Name "Body"
            Tags { "LightMode"="ForwardBase" }
            Cull Off
            ZWrite On
            CGPROGRAM
            #pragma vertex VertBody
            #pragma fragment FragBody

            struct Varyings
            {
                float4 position : SV_POSITION;
                float2 uv : TEXCOORD0;
                float3 world : TEXCOORD1;
            };

            Varyings VertBody(float4 vertex : POSITION, float2 uv : TEXCOORD0)
            {
                Varyings o;
                o.position = UnityObjectToClipPos(vertex);
                o.world = mul(unity_ObjectToWorld, vertex).xyz;
                o.uv = uv;
                return o;
            }

            fixed4 FragBody(Varyings i) : SV_Target
            {
                float3 facet = normalize(cross(ddy(i.world), ddx(i.world)));
                if (dot(facet, _WorldSpaceCameraPos - i.world) < 0.0) facet = -facet;
                float facetLight = 0.48 + 0.60 * saturate(dot(facet, LightDirection));

                float2 uv = i.uv;
                if (_PixelGrid > 1.0)
                {
                    uv = (floor(uv * _PixelGrid) + 0.5) / _PixelGrid;
                }

                float3 albedo = tex2D(_MainTex, uv).rgb * _Color.rgb;
                float3 lit = albedo * (facetLight + EvaluateDynamicLights(i.world));

                // Subtle cyan glow on the staff's crystal (brighter while charging/firing).
                if (_CrystalGlow > 0.001)
                {
                    float isCyan = saturate((albedo.b - albedo.r - 0.08) * 6.0) * saturate((albedo.g - albedo.r - 0.04) * 6.0);
                    float pulse = 0.8 + 0.2 * sin(_Time.y * 5.0);
                    float3 crystal = lerp(albedo, float3(0.65, 0.96, 1.0), 0.55) * (1.25 + 0.65 * _CrystalGlow * pulse);
                    lit = lerp(lit, crystal, isCyan * saturate(_CrystalGlow));
                }

                // Emerald rim/aura tint during heal cast.
                if (_HealGlow > 0.001)
                {
                    lit = lerp(lit, float3(0.32, 1.0, 0.55) * 1.15, saturate(_HealGlow) * 0.45);
                }

                // Status overlays matching HordeIndirect.shader.
                if (_Burn > 2.5)
                {
                    lit = lerp(lit, _StunColor.rgb, 0.35);
                }
                else if (_Burn > 0.5)
                {
                    lit = lerp(lit, _Burn > 1.5 ? _PoisonColor.rgb : _BurnColor.rgb, 0.62);
                }

                lit = lerp(lit, float3(1.0, 0.96, 0.86), saturate(_HitFlash) * 0.72);
                return float4(lit, 1.0);
            }
            ENDCG
        }

        // 3. Dark inverted-hull outline matching HordeIndirect.shader
        Pass
        {
            Name "Outline"
            Cull Front
            ZWrite On
            CGPROGRAM
            #pragma vertex VertOutline
            #pragma fragment FragOutline

            float4 VertOutline(float4 vertex : POSITION, float3 normal : NORMAL) : SV_POSITION
            {
                if (_OutlineWidth <= 0.0001)
                {
                    return float4(0.0, 0.0, -1.0, 1.0);
                }
                float3 world = mul(unity_ObjectToWorld, vertex).xyz;
                float3 worldNormal = UnityObjectToWorldNormal(normal);
                float width = OutlineWidthAt(world, _OutlineWidth);
                world += worldNormal * width;
                return mul(UNITY_MATRIX_VP, float4(world, 1.0));
            }

            fixed4 FragOutline() : SV_Target
            {
                return _OutlineColor;
            }
            ENDCG
        }
    }
}
