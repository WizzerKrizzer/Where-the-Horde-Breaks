Shader "TowerDefense/HordeCorpse"
{
    // Dead goblins. HordeSimulation.compute (RecordCorpse) writes, once per death, where the body
    // starts, where it comes to rest, and how it flies; this shader plays that back from the birth
    // time: the body arcs through the air if it was thrown (tumbling, with a shadow under it),
    // tips over, skids to a stop at the road's edge, and stays down.
    //
    // The shape is whatever mesh GpuHordeSimulation.SetCorpseMesh gives it: the placeholder body,
    // tipped over by _LieAngle and squashed by _Flatten, or the goblin model (_ModelEnabled), which
    // goes from standing to one of its four baked ways of lying dead, drawn like a living goblin: its own
    // texture, flat facets, a dark outline and a shadow (user, 2026-11-14).
    Properties
    {
        _Color ("Corpse Color", Color) = (0.4, 0.4, 0.4, 1)
        _BurnedColor ("Burned Corpse Color", Color) = (0.16, 0.13, 0.11, 1)
        _PoisonedColor ("Poisoned Corpse Color", Color) = (0.27, 0.36, 0.2, 1)
        _LieAngle ("Lie Angle (degrees)", Range(0, 90)) = 90
        _Flatten ("Flatten When Lying", Range(0.05, 1)) = 0.55
        _BodyHeight ("Body Height (mesh units)", Float) = 1
        _BodyRadius ("Body Radius (mesh units)", Float) = 0.5
        _PackingScale ("Dense Packing Silhouette Scale", Range(1, 1.25)) = 1.18
        _VisualScaleMultiplier ("Visual Scale Multiplier", Range(0.1, 2)) = 1
        _ShadowColor ("Air Shadow Color", Color) = (0, 0, 0, 0.42)
        _MainTex ("Goblin Texture", 2D) = "white" {}
        _ModelEnabled ("Draw The Goblin Model", Float) = 0
        _WalkPoses ("Walk Poses A Cycle", Float) = 6
        _OutlineWidth ("Outline Width, Metres", Float) = 0
        _OutlineColor ("Outline Color", Color) = (0.05, 0.08, 0.04, 1)
    }

    CGINCLUDE
    #include "UnityCG.cginc"
    #include "HordeGoblinLooks.cginc"

    // Must match HordeSimulation.compute.
    #define CORPSE_STRIDE 14u
    #define AIR_GRAVITY 15.7
    #define AIR_DRAG 0.6
    #define CORPSE_GROUND_DRAG 5.4

    StructuredBuffer<int> _Aux;
    uint _CorpseBase;
    float _CorpseClock;
    float _LieAngle;
    float _Flatten;
    float _BodyHeight;
    float _BodyRadius;
    float _PackingScale;
    float _VisualScaleMultiplier;
    // The goblin model (GoblinModel): it falls on its back, away from what killed it, in its own
    // colours, and drops what it held.
    float _ModelEnabled;
    sampler2D _MainTex;
    // Rows of GoblinModel's pose texture: the walk, standing, the blow (two), then four ways of
    // lying dead, each its positions and its normals.
    Texture2D<float4> _PoseTex;
    float _WalkPoses;
    float _OutlineWidth;
    float4 _OutlineColor;
    // The Orc Brute falls by turning (user, 2026-11-23: it flattened onto the ground at once): its
    // knees give, it tips over from its feet like a felled tree, gathering speed, and settles into
    // its lying pose. _FallProbe is the top vertex (its head), which says where the head ends up;
    // _FallSlow how much longer than a goblin's its fall takes.
    float _FallTurning;
    float _FallProbe;
    float _FallSlow;
    // The live walk's stride (HordeGoblin.cginc), to start the fall from the step it died in.
    float _StrideMetres;
    float _ModelBaseScale;
    float _HeldFixed;
    // Corpse culling (GpuHordeSimulation, optimization 2026-11-16): instance n draws the slot at
    // _CorpseVisible[_CorpseVisibleOffset + n]; without it (the brutes' small ring) instance n is slot n.
    StructuredBuffer<uint> _CorpseVisible;
    uint _CorpseVisibleOffset;
    float _CorpseCulled;

    // A fresh body near the camera is drawn with the full model, then dithered over to the low one
    // (HordeSimulation.compute CORPSE_NEAR_HOLD / CORPSE_NEAR_FADE, user 2026-11-23). _CorpseFade:
    // 0 nothing fades, 1 this draw is the full model (it dithers out), 2 the low model (an entry
    // with the crossfade bit dithers in).
    #define CORPSE_NEAR_HOLD 5.0
    #define CORPSE_NEAR_FADE 10.0
    #define CORPSE_CROSSFADE_BIT 0x80000000u
    float _CorpseFade;

    uint CorpseSlot(uint instanceID)
    {
        if (_CorpseCulled > 0.5)
        {
            return _CorpseVisible[_CorpseVisibleOffset + instanceID] & ~CORPSE_CROSSFADE_BIT;
        }

        return instanceID;
    }

    // How much of the full model shows (0 to 1), or -1 when this body does not crossfade.
    float CorpseNearShare(uint instanceID)
    {
        if (_CorpseFade < 0.5 || _CorpseCulled < 0.5) return -1.0;
        uint entry = _CorpseVisible[_CorpseVisibleOffset + instanceID];
        if (_CorpseFade > 1.5 && (entry & CORPSE_CROSSFADE_BIT) == 0u) return -1.0;
        uint slot = entry & ~CORPSE_CROSSFADE_BIT;
        float birth = asfloat(_Aux[_CorpseBase + slot * CORPSE_STRIDE + 5u]);
        return 1.0 - saturate((_CorpseClock - birth - CORPSE_NEAR_HOLD) / CORPSE_NEAR_FADE);
    }

    // Screen-door crossfade: the full model keeps the pixels under its share, the low model the
    // rest, so together they cover each pixel once.
    void CorpseDither(float4 screenPosition, float share)
    {
        if (share < 0.0) return;
        float noise = frac(52.9829189 * frac(dot(screenPosition.xy, float2(0.06711056, 0.00583715))));
        clip(_CorpseFade < 1.5 ? share - noise - 0.0001 : noise - share);
    }

    // The dead lie CORPSE_LIE_SECONDS, then sink into the ground over CORPSE_SINK_SECONDS and are
    // gone (user, 2026-11-23: smoothly, and not for ever, so the living horde stays easy to see).
    // HordeSimulation.compute culls them after that.
    #define CORPSE_LIE_SECONDS 20.0
    #define CORPSE_SINK_SECONDS 4.0

    // 0 lying, 1 sunk out of sight.
    float CorpseSunk(float age)
    {
        return smoothstep(CORPSE_LIE_SECONDS, CORPSE_LIE_SECONDS + CORPSE_SINK_SECONDS, age);
    }

    struct CorpsePose
    {
        float3 world;
        float3 normal;
        float height;
        float valid;
        float sunk;
        uint mark;
    };

    float AuxFloat(uint offset)
    {
        return asfloat(_Aux[offset]);
    }

    float3 RotateAxis(float3 v, float3 axis, float angle)
    {
        float s;
        float c;
        sincos(angle, s, c);
        return v * c + cross(axis, v) * s + axis * dot(axis, v) * (1.0 - c);
    }

    // The goblin a corpse was (the low 16 bits of its number), for what it wore and held.
    uint CorpseAgent(uint instance)
    {
        return (uint)_Aux[_CorpseBase + instance * CORPSE_STRIDE + 11u] & 0xFFFFu;
    }

    float CorpseHeld(uint agentIndex)
    {
        if (_HeldFixed > 0.5) return _HeldFixed;
        float pick = frac(sin((float)agentIndex * 31.7171) * 43758.5453);
        if (_HeldFixed < -0.5) return 1.0 + floor(pick * 2.999);
        return pick < 0.5 ? 1.0 : (pick < 0.7 ? 2.0 : (pick < 0.85 ? 3.0 : 0.0));
    }

    // Hide only items this goblin did not hold and hair/hats it did not wear.
    // The held weapon itself stays visible and drops onto the ground beside the corpse.
    bool CorpseHides(uint slot, float2 held)
    {
        if (_ModelEnabled <= 0.5) return false;
        uint agent = CorpseAgent(slot);
        float holding = CorpseHeld(agent);
        return (held.x > 0.5 && abs(held.x - holding) > 0.5) || !GoblinWears(agent, held.y);
    }

    CorpsePose PoseCorpse(uint instance, float3 vertex, float3 normal, uint vertexID, float2 held, float outline)
    {
        uint offset = _CorpseBase + instance * CORPSE_STRIDE;
        float2 start = float2(AuxFloat(offset), AuxFloat(offset + 1u));
        float2 rest = float2(AuxFloat(offset + 2u), AuxFloat(offset + 3u));
        float scale = AuxFloat(offset + 4u);
        float birth = AuxFloat(offset + 5u);
        float flight = AuxFloat(offset + 6u);
        float startHeight = AuxFloat(offset + 7u);
        float rise = AuxFloat(offset + 8u);
        float speed = AuxFloat(offset + 9u);
        float heading = AuxFloat(offset + 10u);
        uint info = (uint)_Aux[offset + 11u];

        CorpsePose pose;
        pose.valid = birth > 0.0 ? 1.0 : 0.0;
        pose.mark = info >> 16;
        float t = max(0.0, _CorpseClock - birth);

        // Distance along the way the body went, with the same drag as a live thrown body: light
        // in the air, then a short skid. Played as a fraction of the stored path, so a path the
        // compute stopped at the road's edge stops there too.
        float airDecay = exp(-AIR_DRAG * flight);
        float total = speed * (1.0 - airDecay) / AIR_DRAG + speed * airDecay / CORPSE_GROUND_DRAG;
        float travelled;
        float height;
        if (t < flight)
        {
            travelled = speed * (1.0 - exp(-AIR_DRAG * t)) / AIR_DRAG;
            height = max(0.0, startHeight + rise * t - 0.5 * AIR_GRAVITY * t * t);
        }
        else
        {
            travelled = speed * (1.0 - airDecay) / AIR_DRAG +
                speed * airDecay * (1.0 - exp(-CORPSE_GROUND_DRAG * (t - flight))) / CORPSE_GROUND_DRAG;
            height = 0.0;
        }
        float along = total > 0.0001 ? saturate(travelled / total) : 1.0;
        // A body thrown far lands still moving and may roll over along the ground once or twice
        // before it stops (user, 2026-11-14): whole turns, about one for every metre, at most two.
        float airTravel = speed * (1.0 - airDecay) / AIR_DRAG;
        float groundTotal = total - airTravel;
        float rolls = flight > 0.3 && groundTotal > 0.6 ? min(2.0, round(groundTotal / 1.0)) : 0.0;
        float rolled = t > flight && groundTotal > 0.0001 ? saturate((travelled - airTravel) / groundTotal) : 0.0;
        float2 position = lerp(start, rest, along);

        // Topples the way it was going (a still body picks a side of its own); a thrown one
        // tumbles a full turn in the air and lands lying down.
        float jitter = frac(sin((float)instance * 12.9898) * 43758.5453) - 0.5;
        // A brute that falls by turning keeps the way it faced when it died (its heading, when
        // nothing pushed it): no turn at the moment of death.
        bool turningFall = _FallTurning > 0.5 && flight <= 0.3;
        if (!turningFall) heading += jitter * (speed > 0.5 ? 0.6 : 6.2831853);
        // No two die alike (user, 2026-11-14): each body has its own way of lying, a slower or
        // quicker fall a moment later or sooner, and, thrown, its own number of turns about its own
        // axis and a twist about the upright.
        float pick = frac(sin((float)instance * 78.233) * 43758.5453);
        float pace = frac(sin((float)instance * 39.3468) * 43758.5453);
        float tumble = frac(sin((float)instance * 93.9898) * 43758.5453);
        float twist = frac(sin((float)instance * 17.1717) * 43758.5453) - 0.5;
        uint way = (uint)min(floor(pick * 4.0), 3.0);
        float3 fallDirection = float3(cos(heading), 0.0, sin(heading));
        float3 axis = float3(fallDirection.z, 0.0, -fallDirection.x);
        bool thrown = flight > 0.3;
        float fallTime = lerp(0.22, 0.65, pace) * max(1.0, _FallSlow);
        float fallDelay = (1.0 - pace) * 0.12;
        float topple = thrown
            ? smoothstep(0.0, flight, t)
            : smoothstep(fallDelay, fallDelay + fallTime, t);
        float spin = 0.0;
        if (thrown && _ModelEnabled > 0.5)
        {
            // Most do not turn over at all, they only drift lying down as they fly; a few long
            // flights make one whole turn (user, 2026-11-14: many in step looked fake). Either way
            // round, about an axis up to 60 degrees off square to the throw.
            float turns = (tumble < 0.25 && flight > 0.6 ? 1.0 : 0.0) * (frac(tumble * 7.31) < 0.5 ? -1.0 : 1.0);
            float off = (frac(tumble * 13.7) - 0.5) * 2.1;
            float so, co;
            sincos(off, so, co);
            axis = float3(axis.x * co - axis.z * so, 0.0, axis.x * so + axis.z * co);
            spin = 6.2831853 * turns * smoothstep(0.0, flight, t);
        }
        else if (thrown)
        {
            spin = tumble < 0.25 && flight > 0.6 ? 6.2831853 * smoothstep(0.0, flight, t) : 0.0;
        }
        float lie = radians(_LieAngle) * topple;

        float3 local = vertex;
        if (_ModelEnabled > 0.5)
        {
            // From standing to lying on its back, head the way it falls, spinning about its middle
            // while it flies.
            uint still = (uint)_WalkPoses;
            // Killed by a blow from somewhere (user, 2026-11-23): it falls away from it. Of the
            // ways to lie, the one whose head already lies nearest that way (a little chance in
            // it), and the body turns the rest of the way as it goes over.
            float hitAngle = AuxFloat(offset + 13u);
            float twistTo = 0.0;
            if (turningFall && hitAngle < 100.0)
            {
                float2 hitWay = float2(cos(hitAngle), sin(hitAngle));
                float2 f = fallDirection.xz;
                float best = 1e9;
                [unroll]
                for (uint w = 0u; w < 4u; w++)
                {
                    float2 h = _PoseTex.Load(int3((int)_FallProbe, still + 3u + w * 2u, 0)).xz;
                    h = dot(h, h) > 0.0001 ? normalize(h) : float2(0.0, 1.0);
                    float2 lies = float2(h.x * f.y + h.y * f.x, -h.x * f.x + h.y * f.y);
                    float turn = atan2(lies.x * hitWay.y - lies.y * hitWay.x, dot(lies, hitWay));
                    float score = abs(turn) + frac(sin((float)instance * (17.3 + 7.1 * w)) * 43758.5453) * 0.7;
                    if (score < best)
                    {
                        best = score;
                        way = w;
                        twistTo = turn;
                    }
                }
            }
            uint row = still + 3u + way * 2u;
            // The step it was in when it died, as the living draw it (HordeGoblin.cginc); standing
            // if it stood (fighting, held).
            uint startPose = still;
            if (turningFall && speed > 0.3 && _StrideMetres > 0.0)
            {
                uint agent = (uint)_Aux[offset + 11u] & 0xFFFFu;
                float walked = AuxFloat(offset + 12u);
                float size = lerp(0.9, 1.1, frac(sin((float)agent * 91.3458) * 43758.5453));
                float stride = max(0.05, _StrideMetres * size * scale / (_ModelBaseScale > 0.0 ? _ModelBaseScale : 0.36));
                float cycle = frac(walked / stride + frac(sin((float)agent * 12.9898) * 43758.5453));
                startPose = (uint)min(floor(cycle * _WalkPoses), _WalkPoses - 1.0);
            }
            float3 standing = _PoseTex.Load(int3(vertexID, startPose, 0)).xyz;
            // Held weapon drop: detaches at death, arcs with a tumble + 1 bounce, settles at y = 0.04 beside the corpse.
            if (held.x > 0.5)
            {
                float wRand1 = frac(sin((float)instance * 43.17 + 1.3) * 43758.5453);
                float wRand2 = frac(sin((float)instance * 91.53 + 2.7) * 43758.5453);
                float wRand3 = frac(sin((float)instance * 17.89 + 5.1) * 43758.5453);
                float modelSize = scale * _VisualScaleMultiplier;
                float3 wLocal = standing + normal * (outline / max(scale, 0.01));
                float2 wFwd = float2(cos(heading), sin(heading));
                wLocal = float3(wLocal.x * wFwd.y + wLocal.z * wFwd.x, wLocal.y, -wLocal.x * wFwd.x + wLocal.z * wFwd.y);
                float3 wNorm = float3(normal.x * wFwd.y + normal.z * wFwd.x, normal.y, -normal.x * wFwd.x + normal.z * wFwd.y);
                float3 wPivot = float3(0.0, _BodyHeight * 0.55, 0.0);
                float3 wRel = wLocal - wPivot;
                float scatterAngle = heading + (wRand1 - 0.5) * 4.2;
                float2 scatterDir = float2(cos(scatterAngle), sin(scatterAngle));
                float scatterDist = lerp(0.45, 1.05, wRand2) * max(0.7, modelSize / 0.36);
                float vUp = lerp(2.1, 3.3, wRand3) + max(0.0, rise) * 0.35;
                float startY = max(0.08, startHeight + _BodyHeight * 0.55 * modelSize);
                float tHit1 = (vUp + sqrt(vUp * vUp + 2.0 * AIR_GRAVITY * max(0.0, startY - 0.04))) / AIR_GRAVITY;
                float vBounce = vUp * 0.28;
                float tBounce = (2.0 * vBounce) / AIR_GRAVITY;
                float tSettle = tHit1 + tBounce;
                float wY;
                float wProgress;
                if (t < tHit1)
                {
                    wY = max(0.04, startY + vUp * t - 0.5 * AIR_GRAVITY * t * t);
                    wProgress = saturate(t / max(0.05, tSettle));
                }
                else if (t < tSettle)
                {
                    float tb = t - tHit1;
                    wY = max(0.04, 0.04 + vBounce * tb - 0.5 * AIR_GRAVITY * tb * tb);
                    wProgress = saturate(t / max(0.05, tSettle));
                }
                else
                {
                    wY = 0.04;
                    wProgress = 1.0;
                }
                float2 wBasePos = lerp(start, rest, min(1.0, along * 0.55));
                float2 wPos = wBasePos + scatterDir * (scatterDist * (1.0 - (1.0 - wProgress) * (1.0 - wProgress)));
                float3 spinAxis = normalize(float3(scatterDir.y, 0.35, -scatterDir.x));
                float spinAngle = lerp(3.8, 7.2, wRand1) * wProgress;
                float3 flatAxis = float3(scatterDir.y, 0.0, -scatterDir.x);
                float3 spunRel = RotateAxis(wRel, spinAxis, spinAngle);
                // Flatten smoothly onto ground on settle so the weapon rests naturally.
                spunRel = lerp(spunRel, RotateAxis(wRel, flatAxis, 1.5707963), smoothstep(0.65, 1.0, wProgress));
                float3 wWorld = spunRel * modelSize + float3(wPos.x, wY, wPos.y);
                wWorld.y = max(wWorld.y, 0.02);
                pose.sunk = CorpseSunk(t);
                wWorld.y -= pose.sunk * (0.45 * _BodyHeight * modelSize + 0.1);
                pose.world = wWorld;
                pose.normal = normalize(RotateAxis(wNorm, spinAxis, spinAngle));
                pose.height = max(0.0, wY - 0.04);
                pose.valid *= pose.sunk < 0.999 ? 1.0 : 0.0;
                return pose;
            }
            float3 lying = _PoseTex.Load(int3(vertexID, row, 0)).xyz;
            float3 lyingNormal = _PoseTex.Load(int3(vertexID, row + 1u, 0)).xyz;
            float3 n;
            if (_FallTurning > 0.5 && !thrown)
            {
                float3 head = _PoseTex.Load(int3((int)_FallProbe, row, 0)).xyz;
                float2 headWay = dot(head.xz, head.xz) > 0.0001 ? normalize(head.xz) : float2(0.0, 1.0);
                float3 toward = float3(headWay.x, 0.0, headWay.y);
                float3 tipAxis = float3(toward.z, 0.0, -toward.x);
                // A dead weight (user, 2026-11-23: no weight, it stood a second first): from the
                // step it died in it goes over at once, faster and faster as if falling, the knees
                // giving; it hits the ground, rebounds a little, and its limbs flop into the way
                // it lies.
                float fallen = t / max(0.05, fallTime);
                float tip = saturate(fallen);
                float sinceImpact = max(0.0, t - fallTime);
                float rebound = radians(9.0) * sin(saturate(sinceImpact / 0.24) * 3.14159265) * (fallen >= 1.0 ? 1.0 : 0.0);
                // A little shove at the start (the blow), then gravity's quickening.
                float angle = 1.5707963 * (0.3 * tip + 0.7 * tip * tip) - rebound;
                float buckle = saturate(fallen * 3.0);
                float settle = fallen >= 1.0 ? smoothstep(0.0, 0.3, sinceImpact) : 0.0;
                float3 sunk = standing;
                sunk.y *= 1.0 - 0.15 * buckle * (1.0 - settle);
                float3 tipped = RotateAxis(sunk, tipAxis, angle);
                // Turned over about the edge of its back (or belly), not its feet' middle, so the
                // body does not sink into the ground as it goes down (user, 2026-11-23).
                tipped.y += sin(max(0.0, angle)) * 0.16 * _BodyHeight;
                tipped.y = max(tipped.y, 0.0);
                local = lerp(tipped, lying + toward * (_BodyHeight * 0.45), settle);
                n = normalize(lerp(RotateAxis(normal, tipAxis, angle), lyingNormal, settle));
            }
            else
            {
                local = lerp(standing, lying, topple);
                n = normalize(lerp(normal, lyingNormal, topple));
            }
            local += n * outline / max(scale, 0.01);
            // Face down falls head first, on its back head last; curled and sprawled any way. A
            // thrown body also twists about the upright as it flies.
            float yaw = (way == 1u ? 3.14159265 : (way == 2u ? 1.5707963 : 0.0)) + twist * 1.4;
            if (rolls > 0.0)
            {
                // A roller lies across the way it goes, so it rolls over like a log.
                yaw = (way == 2u ? 0.0 : 1.5707963) + twist * 0.4;
            }
            else if (thrown)
            {
                yaw += twist * 1.2 * smoothstep(0.0, flight, t);
            }
            float sy, cy;
            sincos(yaw, sy, cy);
            float twistNow = twistTo * saturate(t / max(0.05, fallTime) * 1.5);
            float twistS, twistC;
            sincos(twistNow, twistS, twistC);
            float2 forward = turningFall
                ? float2(fallDirection.x * twistC - fallDirection.z * twistS, fallDirection.x * twistS + fallDirection.z * twistC)
                : -float2(fallDirection.x * cy - fallDirection.z * sy, fallDirection.x * sy + fallDirection.z * cy);
            local = float3(local.x * forward.y + local.z * forward.x, local.y, -local.x * forward.x + local.z * forward.y);
            n = float3(n.x * forward.y + n.z * forward.x, n.y, -n.x * forward.x + n.z * forward.y);
            float3 middle = float3(0.0, lerp(_BodyHeight * 0.45, 0.4, topple), 0.0);
            float3 spun = RotateAxis(local - middle, axis, spin) + middle;
            float3 rollAxis = float3(fallDirection.z, 0.0, -fallDirection.x);
            float roll = -6.2831853 * rolls * rolled;
            float3 rollMiddle = float3(0.0, 0.4, 0.0);
            spun = RotateAxis(spun - rollMiddle, rollAxis, roll) + rollMiddle;
            float modelSize = scale * _VisualScaleMultiplier * (1.0 + 0.05 * height);
            pose.world = spun * modelSize + float3(position.x, height, position.y);
            // Sinks a little deeper than it is thick, so nothing of it is left above the ground.
            pose.sunk = CorpseSunk(t);
            pose.world.y -= pose.sunk * (0.6 * _BodyHeight * modelSize + 0.1);
            pose.valid *= pose.sunk < 0.999 ? 1.0 : 0.0;
            pose.normal = RotateAxis(RotateAxis(n, axis, spin), rollAxis, roll);
            pose.height = height;
            return pose;
        }
        local.xz *= _PackingScale;
        float3 pivot = float3(0.0, _BodyHeight * 0.5, 0.0);
        float3 turned = RotateAxis(local - pivot, axis, lie + spin);
        float squash = lerp(1.0, _Flatten, topple);
        turned.y *= squash;
        // Its middle sinks from half its height to half its width as it lies down.
        float restingMiddle = lerp(_BodyHeight * 0.5, _BodyRadius * _PackingScale * _Flatten, topple);
        // A body in the air is drawn a little larger, as live thrown goblins are.
        float airScale = 1.0 + 0.12 * height;
        float size = scale * _VisualScaleMultiplier * airScale;

        pose.world = (turned + float3(0.0, restingMiddle, 0.0)) * size + float3(position.x, height, position.y);
        pose.sunk = CorpseSunk(t);
        pose.world.y -= pose.sunk * (_BodyHeight * size + 0.1);
        pose.valid *= pose.sunk < 0.999 ? 1.0 : 0.0;
        pose.normal = RotateAxis(normal, axis, lie + spin);
        pose.height = height;
        return pose;
    }
    ENDCG

    SubShader
    {
        Tags { "RenderType"="Opaque" "Queue"="Geometry-1" }

        Pass
        {
            Tags { "LightMode"="ForwardBase" }
            CGPROGRAM
            #pragma target 4.5
            #pragma vertex Vert
            #pragma fragment Frag

            float4 _Color;
            float4 _BurnedColor;
            float4 _PoisonedColor;

            struct Attributes
            {
                float4 vertex : POSITION;
                float3 normal : NORMAL;
                float2 uv : TEXCOORD0;
                float2 held : TEXCOORD1;
                uint vertexID : SV_VertexID;
                uint instanceID : SV_InstanceID;
            };

            struct Varyings
            {
                float4 position : SV_POSITION;
                float3 normal : TEXCOORD0;
                float mark : TEXCOORD1;
                float variation : TEXCOORD2;
                float2 uv : TEXCOORD3;
                float3 world : TEXCOORD4;
                float4 paint : TEXCOORD5;
                float share : TEXCOORD6;
            };

            Varyings Vert(Attributes input)
            {
                Varyings output;
                uint slot = CorpseSlot(input.instanceID);
                if (CorpseHides(slot, input.held))
                {
                    output = (Varyings)0;
                    output.position = float4(0.0, 0.0, -1.0, 1.0);
                    return output;
                }

                CorpsePose pose = PoseCorpse(slot, input.vertex.xyz, input.normal, input.vertexID, input.held, 0.0);
                float3 world = pose.world;
                world.y += (1.0 - pose.valid) * -100000.0;
                uint agent = CorpseAgent(slot);
                output.uv = input.uv;
                output.world = world;
                output.position = UnityWorldToClipPos(world);
                output.normal = pose.normal;
                output.mark = (float)pose.mark;
                output.variation = frac(sin((float)slot * 78.233) * 43758.5453);
                output.paint = input.held.x < 0.5 && input.held.y < 0.5 ? GoblinPaint(agent, input.vertex.xyz) : 0.0;
                output.share = CorpseNearShare(input.instanceID);
                return output;
            }

            fixed4 Frag(Varyings input) : SV_Target
            {
                CorpseDither(input.position, input.share);
                // The same soft key light as the living horde, so a corpse reads as a body.
                static const float3 CorpseKeyLight = float3(-0.533, 0.775, 0.339);
                float light = 0.68 + saturate(dot(normalize(input.normal), CorpseKeyLight)) * 0.32;
                if (_ModelEnabled > 0.5)
                {
                    // Lit like a living goblin (flat facets), its colours a little dulled.
                    float3 facet = normalize(cross(ddy(input.world), ddx(input.world)));
                    if (dot(facet, _WorldSpaceCameraPos - input.world) < 0.0) facet = -facet;
                    float facetLight = 0.46 + 0.62 * saturate(dot(facet, CorpseKeyLight));
                    float3 skin = tex2D(_MainTex, input.uv).rgb;
                    float green = saturate((skin.g - max(skin.r, skin.b)) * 8.0);
                    skin = lerp(skin, input.paint.rgb, saturate(input.paint.a) * green * 0.9);
                    skin = lerp(skin, dot(skin, float3(0.3, 0.59, 0.11)).xxx, 0.25) * 0.88;
                    if (input.mark > 1.5) skin = lerp(skin, _PoisonedColor.rgb, 0.5);
                    else if (input.mark > 0.5) skin = lerp(skin, _BurnedColor.rgb, 0.75);
                    return float4(skin * facetLight * lerp(0.94, 1.06, input.variation), 1.0);
                }

                float4 color = input.mark > 1.5 ? _PoisonedColor : (input.mark > 0.5 ? _BurnedColor : _Color);
                return float4(color.rgb * light * lerp(0.92, 1.08, input.variation), 1.0);
            }
            ENDCG
        }

        // The goblin model's outline, as on the living (HordeIndirect): the body again, a little
        // larger, inside out and dark.
        Pass
        {
            Name "Outline"
            Cull Front
            CGPROGRAM
            #pragma target 4.5
            #pragma vertex VertOutline
            #pragma fragment FragOutline

            struct Attributes
            {
                float4 vertex : POSITION;
                float3 normal : NORMAL;
                float2 held : TEXCOORD1;
                uint vertexID : SV_VertexID;
                uint instanceID : SV_InstanceID;
            };


            // The outline's width at a place: the full width from _OutlineFullAt metres from the
            // camera out, thinner closer in (down to a quarter), so up close it stays a thin edge
            // instead of a thick dark hull showing through the face's hollows (user, 2026-11-15:
            // faces looked smeared up close). Not capped in pixels: that thinned it at the usual
            // 11 m too, more the lower the screen's resolution (user, 2026-11-15: the crowd lost its
            // outline).
            float _OutlineFullAt;
            float OutlineWidthAt(float3 position, float width)
            {
                if (_OutlineFullAt <= 0.0 || unity_OrthoParams.w > 0.5)
                {
                    return width;
                }

                return width * clamp(distance(position, _WorldSpaceCameraPos) / _OutlineFullAt, 0.25, 1.0);
            }

            struct OutlineVaryings
            {
                float4 position : SV_POSITION;
                float share : TEXCOORD0;
            };

            OutlineVaryings VertOutline(Attributes input)
            {
                OutlineVaryings output;
                output.share = CorpseNearShare(input.instanceID);
                uint corpse = CorpseSlot(input.instanceID);
                if (_ModelEnabled < 0.5 || _OutlineWidth <= 0.0 || CorpseHides(corpse, input.held))
                {
                    output.position = float4(0.0, 0.0, -1.0, 1.0);
                    return output;
                }

                uint slot = _CorpseBase + corpse * CORPSE_STRIDE;
                float3 lying = float3(AuxFloat(slot + 2u), 0.3, AuxFloat(slot + 3u));
                CorpsePose pose = PoseCorpse(corpse, input.vertex.xyz, input.normal, input.vertexID, input.held,
                    OutlineWidthAt(lying, _OutlineWidth));
                float3 world = pose.world;
                world.y += (1.0 - pose.valid) * -100000.0;
                output.position = UnityWorldToClipPos(world);
                return output;
            }

            fixed4 FragOutline(OutlineVaryings input) : SV_Target
            {
                CorpseDither(input.position, input.share);
                return _OutlineColor;
            }
            ENDCG
        }

        // The shadow of a body still in the air, as live thrown goblins have (HordeAirShadow).
        Pass
        {
            Tags { "LightMode"="ForwardBase" }
            Blend SrcAlpha OneMinusSrcAlpha
            ZWrite Off
            ZTest LEqual
            Offset -1, -1
            Stencil
            {
                Ref 64
                ReadMask 64
                WriteMask 64
                Comp NotEqual
                Pass Replace
            }

            CGPROGRAM
            #pragma target 4.5
            #pragma vertex Vert
            #pragma fragment Frag

            static const float3 ShadowDirection = float3(-0.24, 0.955, 0.155);
            float4 _ShadowColor;

            struct Attributes
            {
                float4 vertex : POSITION;
                float3 normal : NORMAL;
                float2 held : TEXCOORD1;
                uint vertexID : SV_VertexID;
                uint instanceID : SV_InstanceID;
            };

            struct Varyings
            {
                float4 position : SV_POSITION;
                float strength : TEXCOORD0;
                float share : TEXCOORD1;
            };

            Varyings Vert(Attributes input)
            {
                Varyings output;
                uint slot = CorpseSlot(input.instanceID);
                if (CorpseHides(slot, input.held))
                {
                    output.position = float4(0.0, 0.0, -1.0, 1.0);
                    output.strength = 0.0;
                    output.share = -1.0;
                    return output;
                }

                CorpsePose pose = PoseCorpse(slot, input.vertex.xyz, input.normal, input.vertexID, input.held, 0.0);
                // The goblin model always has a shadow, lying down too; the placeholder only in the air.
                // Its shadow goes as it sinks.
                float strength = pose.valid * (1.0 - pose.sunk) * (_ModelEnabled > 0.5 ? 1.0 : saturate(pose.height / 0.25));
                float3 world = pose.world;
                world.xz -= ShadowDirection.xz / ShadowDirection.y * world.y;
                world.y = 0.03;
                world.y += strength > 0.0 ? 0.0 : -100000.0;
                output.position = UnityWorldToClipPos(world);
                output.strength = strength;
                output.share = CorpseNearShare(input.instanceID);
                return output;
            }

            fixed4 Frag(Varyings input) : SV_Target
            {
                CorpseDither(input.position, input.share);
                return float4(_ShadowColor.rgb, _ShadowColor.a * input.strength);
            }
            ENDCG
        }
    }
}
