Shader "TowerDefense/WeatheredRoad"
{
    Properties
    {
        _RoadField ("Footprint and wheel ruts", 2D) = "black" {}
        _GroundColor ("Ground", Color) = (0.3, 0.3, 0.3, 1)
        _RoadColor ("Road", Color) = (0.4, 0.4, 0.4, 1)
        _WorldRect ("World bounds", Vector) = (0,0,100,100)
        _DirtColor ("Road dirt", Color) = (0.40, 0.31, 0.22, 1)
        _DirtAmount ("Dirt pattern on the road (0 = flat greybox)", Range(0, 1)) = 1
    }
    SubShader
    {
        Tags { "RenderType"="Opaque" "Queue"="Geometry-20" }
        Pass
        {
            Tags { "LightMode"="ForwardBase" }
            Cull Off
            CGPROGRAM
            #pragma vertex vert
            #pragma fragment frag
            #pragma target 3.0
            #pragma multi_compile_fwdbase
            #include "UnityCG.cginc"
            #include "Lighting.cginc"
            #include "AutoLight.cginc"
            sampler2D _RoadField;
            fixed4 _GroundColor, _RoadColor;
            float4 _WorldRect;
            fixed4 _DirtColor;
            float _DirtAmount;
            float4 _TdLightPosRadius[8];
            float4 _TdLightColor[8];
            int _TdLightCount;

            float Hash(float2 p)
            {
                return frac(sin(dot(p, float2(127.1, 311.7))) * 43758.5453);
            }

            float Noise(float2 p)
            {
                float2 i = floor(p), f = frac(p);
                f = f * f * (3.0 - 2.0 * f);
                return lerp(lerp(Hash(i), Hash(i + float2(1, 0)), f.x),
                    lerp(Hash(i + float2(0, 1)), Hash(i + float2(1, 1)), f.x), f.y);
            }

            // Trodden dirt (user, 2026-11-14: on the flat grey road the goblins seemed to glide):
            // patches of lighter and darker earth and scattered pebbles, fixed to the ground, so
            // the eye has something to see the feet move against.
            float3 Dirt(float2 p)
            {
                float patches = Noise(p * 0.55) * 0.6 + Noise(p * 1.9) * 0.4;
                // Stepped into a few flat tones, to sit with the low poly models.
                patches = floor(patches * 4.0) / 3.0;
                float3 colour = _DirtColor.rgb * lerp(0.84, 1.12, patches);
                float2 cell = floor(p * 1.6);
                float2 inside = frac(p * 1.6);
                float chance = Hash(cell + 17.0);
                float2 centre = 0.25 + 0.5 * float2(Hash(cell + 3.0), Hash(cell + 9.0));
                float radius = 0.05 + 0.09 * Hash(cell + 5.0);
                float pebble = chance > 0.72 ? step(length(inside - centre), radius) : 0.0;
                colour = lerp(colour, _DirtColor.rgb * (chance > 0.86 ? 1.45 : 0.62), pebble);
                return colour;
            }
            struct appdata { float4 vertex : POSITION; };
            struct v2f { float4 pos : SV_POSITION; float3 world : TEXCOORD0; SHADOW_COORDS(1) };
            v2f vert(appdata v)
            {
                v2f o; o.pos = UnityObjectToClipPos(v.vertex);
                o.world = mul(unity_ObjectToWorld, v.vertex).xyz;
                TRANSFER_SHADOW(o); return o;
            }
            float3 Ground(float2 p, float3 baseCol, float verge)
            {
                // If a level uses default neutral greybox ground, warm it into muted sunlit prehistoric steppe
                // while preserving any intentional custom biome tint.
                float chroma = max(baseCol.r, max(baseCol.g, baseCol.b)) - min(baseCol.r, min(baseCol.g, baseCol.b));
                float3 steppe = float3(0.31, 0.34, 0.21);
                float3 tint = lerp(steppe, baseCol, smoothstep(0.02, 0.10, chroma));

                float macro = Noise(p * 0.16) * 0.6 + Noise(p * 0.48) * 0.4;
                float detail = Noise(p * 1.65);
                // Stepped stylized patches so the ground harmonizes with the low-poly prehistoric art.
                float band = floor(macro * 5.0) / 4.0;
                float3 warmGrass = tint * float3(1.10, 1.04, 0.88);
                float3 coolMoss = tint * float3(0.84, 0.94, 0.82);
                float3 colour = lerp(coolMoss, warmGrass, band);
                colour *= lerp(0.92, 1.07, floor(detail * 3.0) / 2.0);

                // Subtle dry grass tufts and scattered tiny stones (cheap procedural texture, zero extra meshes).
                float2 cell = floor(p * 2.1);
                float2 inside = frac(p * 2.1);
                float chance = Hash(cell + 41.0);
                float2 centre = 0.22 + 0.56 * float2(Hash(cell + 7.0), Hash(cell + 19.0));
                float d = length(inside - centre);
                float tuft = chance > 0.78 ? step(d, 0.08 + 0.06 * Hash(cell + 11.0)) : 0.0;
                colour = lerp(colour, colour * (chance > 0.90 ? 1.24 : 0.82), tuft * 0.65);

                // Dusty warm earth verge right next to the road edge.
                colour = lerp(colour, _DirtColor.rgb * 0.92, verge * 0.55);
                return colour;
            }

            fixed4 frag(v2f i) : SV_Target
            {
                float2 p = i.world.xz;
                float4 field = tex2D(_RoadField, (p-_WorldRect.xy) / _WorldRect.zw);
                float rawDist = (field.r - 0.5) * 8.0;
                // Organic irregular road edge instead of a sharp geometric line.
                float edgeWarp = (Noise(p * 1.15) - 0.5) * 0.36 + (Noise(p * 3.2) - 0.5) * 0.12;
                float dist = rawDist + edgeWarp;
                float road = smoothstep(-0.18, 0.18, dist);
                float verge = (1.0 - road) * smoothstep(-1.1, -0.05, dist);

                float3 roadColour = lerp(_RoadColor.rgb, Dirt(p), _DirtAmount);
                // Subtle trodden wheel/horde ruts along the road.
                roadColour *= lerp(1.0, 0.87, field.g * 0.75 * _DirtAmount);
                float3 groundColour = Ground(p, _GroundColor.rgb, verge);

                float3 colour = lerp(groundColour, roadColour, road);
                colour *= lerp(0.66, 1.0, SHADOW_ATTENUATION(i));

                for (int li = 0; li < 8; li++)
                {
                    if (li >= _TdLightCount) break;
                    float3 toLight = _TdLightPosRadius[li].xyz - i.world;
                    float dist = length(toLight);
                    float atten = saturate(1.0 - dist / max(0.01, _TdLightPosRadius[li].w));
                    atten *= atten;
                    float ndl = saturate(toLight.y / max(0.25, dist) * 0.55 + 0.45);
                    float3 lightRgb = _TdLightColor[li].rgb * (_TdLightColor[li].a * atten);
                    colour += colour * lightRgb * ndl + lightRgb * 0.16;
                }

                return fixed4(colour, 1);
            }
            ENDCG
        }
    }
    Fallback "Diffuse"
}
