using System.Collections.Generic;
using UnityEngine;
using UnityEngine.Animations;
using UnityEngine.Playables;

namespace TowerDefense.Runtime
{
    /// <summary>
    /// 3D stylized visual for the Prehistoric Shaman (Resources/Mixamo/shaman.fbx + shaman-staff.fbx),
    /// driven by GPU horde snapshots and events:
    /// - Monster Walk timed to locomotion speed
    /// - Trimmed Sword Shout while stopped in place for the green healing explosion
    /// - shaman_attack firing a thin light-blue laser beam from the 3D staff's crystal tip
    /// - Staff drop + 3 directional death animations (DeathBack, DeathForward, DeathBlown)
    ///   chosen by impact direction and force.
    /// </summary>
    public sealed class ShamanVisual : MonoBehaviour
    {
        private const float TargetHeight = 1.62f;
        private const float StaffWorldLength = 1.38f;
        private const float FadeSeconds = 0.14f;
        private const float TurnDegreesPerSecond = 420f;
        private const float Gravity = 15.7f;
        private const float CorpseLieSeconds = 18f;
        private const float CorpseSinkSeconds = 3.5f;

        private static readonly int BurnProp = Shader.PropertyToID("_Burn");
        private static readonly int CrystalGlowProp = Shader.PropertyToID("_CrystalGlow");
        private static readonly int HealGlowProp = Shader.PropertyToID("_HealGlow");
        private static readonly int ShadowPlaneProp = Shader.PropertyToID("_ShadowPlane");
        private static readonly int ColorProp = Shader.PropertyToID("_Color");

        private sealed class Assets
        {
            public GameObject BodyPrefab;
            public GameObject StaffPrefab;
            public Material BodyMaterial;
            public Material StaffMaterial;
            public readonly Dictionary<string, AnimationClip> Clips = new();
            public float ModelHeight = 0.95f;
        }

        private static Assets cachedAssets;
        private static bool triedLoad;
        private static readonly List<ShamanVisual> ActiveInstances = new();

        public static bool IsAvailable => LoadAssets() != null;

        private Assets assets;
        private GameObject modelRoot;
        private Animator animator;
        private PlayableGraph graph;
        private AnimationMixerPlayable mixer;
        private readonly List<string> clipOrder = new();
        private readonly Dictionary<string, int> clipIndices = new();
        private Renderer[] bodyRenderers;
        private Renderer[] staffRenderers;
        private MaterialPropertyBlock bodyBlock;
        private MaterialPropertyBlock staffBlock;

        private Transform staffRoot;
        private Transform crystalTip;

        // Live GPU-synced motion targets.
        private Vector3 targetPosition;
        private Vector3 currentPosition;
        private Vector3 facingDirection = Vector3.forward;
        private float currentSpeed;
        private float currentAirHeight;
        private float healCastTimer;
        private uint statusFlags;
        private float crystalGlowBoost;

        // Pending laser beam timed to the staff thrust in shaman_attack.
        private bool pendingLaser;
        private float laserDelay;
        private Vector3 laserTargetPos;

        // Pending green heal explosion timed to the raised-staff peak of Heal (build-up first!).
        private bool pendingHealVfx;
        private float healVfxDelay;
        private Vector3 pendingHealPos;
        private float pendingHealRadius;

        // Animation state.
        private string baseClip = "Idle";
        private string prevBaseClip;
        private float baseTime;
        private float prevBaseTime;
        private float baseBlend = 1f;

        private string actionClip;
        private float actionTime;
        private float actionSpeed = 1f;
        private float actionWeight;
        private bool actionHoldEnd;

        // Death & dropped staff state.
        private bool isDead;
        private float deathAge;
        private Vector3 deathVelocity;
        private float deathAirY;
        private float deathAirVy;
        private bool staffDropped;
        private Vector3 staffVel;
        private Vector3 staffSpin;
        private bool staffSettled;
        private int staffBounces;

        public bool IsDead => isDead;

        public static void ClearAll()
        {
            for (var i = ActiveInstances.Count - 1; i >= 0; i--)
            {
                if (ActiveInstances[i] != null)
                {
                    Destroy(ActiveInstances[i].gameObject);
                }
            }
            ActiveInstances.Clear();
        }

        public static ShamanVisual TryCreate(int agentIndex, Vector3 startPosition)
        {
            if (EffectsQuality.SkipAnimations || GoblinModel.UsePlaceholderBodies)
            {
                return null;
            }

            var loaded = LoadAssets();
            if (loaded == null)
            {
                return null;
            }

            var go = new GameObject($"ShamanVisual_{agentIndex}");
            var visual = go.AddComponent<ShamanVisual>();
            visual.Initialize(loaded, agentIndex, startPosition);
            ActiveInstances.Add(visual);
            return visual;
        }

        private static Assets LoadAssets()
        {
            if (triedLoad)
            {
                return cachedAssets;
            }

            triedLoad = true;
            var bodyPrefab = Resources.Load<GameObject>("Mixamo/shaman");
            var shader = Shader.Find("TowerDefense/StyleShaman") ?? Shader.Find("TowerDefense/StyleSkinned");
            if (bodyPrefab == null || shader == null)
            {
                return null;
            }

            var bodyTex = Resources.Load<Texture2D>("Mixamo/shaman-tex");
            var staffPrefab = Resources.Load<GameObject>("Mixamo/shaman-staff");
            var staffTex = Resources.Load<Texture2D>("Mixamo/shaman-staff-tex");

            var bodyMat = new Material(shader) { name = "ShamanBodyMat" };
            if (bodyTex != null)
            {
                bodyMat.SetTexture("_MainTex", bodyTex);
            }
            bodyMat.SetFloat("_OutlineWidth", 0.022f);
            bodyMat.SetFloat("_OutlineFullAt", 11f);
            bodyMat.SetFloat("_PixelGrid", 256f);
            bodyMat.SetFloat("_CrystalGlow", 0f);

            var staffMat = new Material(shader) { name = "ShamanStaffMat" };
            if (staffTex != null)
            {
                staffMat.SetTexture("_MainTex", staffTex);
            }
            staffMat.SetFloat("_OutlineWidth", 0.016f);
            staffMat.SetFloat("_OutlineFullAt", 11f);
            staffMat.SetFloat("_PixelGrid", 256f);
            staffMat.SetFloat("_CrystalGlow", 0.55f);

            var result = new Assets
            {
                BodyPrefab = bodyPrefab,
                StaffPrefab = staffPrefab,
                BodyMaterial = bodyMat,
                StaffMaterial = staffMat
            };

            foreach (var clip in Resources.LoadAll<AnimationClip>("Mixamo/shaman"))
            {
                if (clip == null || clip.name.StartsWith("__preview__"))
                {
                    continue;
                }
                var bar = clip.name.LastIndexOf('|');
                var cleanName = bar >= 0 ? clip.name.Substring(bar + 1) : clip.name;
                result.Clips[cleanName] = clip;
            }

            if (!result.Clips.ContainsKey("Walk"))
            {
                return null;
            }

            // Measure model height once from a temporary probe.
            var probe = Instantiate(bodyPrefab);
            var minY = float.MaxValue;
            var maxY = float.MinValue;
            foreach (var smr in probe.GetComponentsInChildren<SkinnedMeshRenderer>(true))
            {
                var baked = new Mesh();
                smr.BakeMesh(baked);
                foreach (var v in baked.vertices)
                {
                    var wy = smr.transform.TransformPoint(v).y;
                    if (wy < minY) minY = wy;
                    if (wy > maxY) maxY = wy;
                }
                Destroy(baked);
            }
            Destroy(probe);
            if (maxY > minY + 0.1f)
            {
                result.ModelHeight = maxY - minY;
            }

            cachedAssets = result;
            return cachedAssets;
        }

        private void Initialize(Assets loaded, int agentIndex, Vector3 startPos)
        {
            assets = loaded;
            bodyBlock = new MaterialPropertyBlock();
            staffBlock = new MaterialPropertyBlock();

            currentPosition = new Vector3(startPos.x, 0f, startPos.z);
            targetPosition = currentPosition;
            transform.position = currentPosition;

            // Slight per-Shaman height and tint variation so groups never look cloned.
            var hash = Mathf.Abs(Mathf.Sin(agentIndex * 12.9898f) * 43758.5453f) % 1f;
            var heightScale = (TargetHeight / Mathf.Max(0.25f, assets.ModelHeight)) * Mathf.Lerp(0.95f, 1.06f, hash);
            var tint = Mathf.Lerp(0.94f, 1.06f, hash);
            bodyBlock.SetColor(ColorProp, new Color(tint, tint, tint, 1f));
            staffBlock.SetColor(ColorProp, Color.white);

            modelRoot = Instantiate(assets.BodyPrefab, transform);
            modelRoot.name = "Model";
            modelRoot.transform.localPosition = Vector3.zero;
            modelRoot.transform.localRotation = Quaternion.identity;
            modelRoot.transform.localScale = Vector3.one * heightScale;

            bodyRenderers = modelRoot.GetComponentsInChildren<Renderer>(true);
            foreach (var r in bodyRenderers)
            {
                r.sharedMaterial = assets.BodyMaterial;
                r.shadowCastingMode = UnityEngine.Rendering.ShadowCastingMode.Off;
                r.receiveShadows = false;
                r.SetPropertyBlock(bodyBlock);
            }

            AttachStaff();
            BuildPlayableGraph();

            // Randomize walk phase so multiple Shamans don't step in lockstep.
            baseClip = "Walk";
            baseTime = hash * 3.5f;
        }

        private void AttachStaff()
        {
            if (assets.StaffPrefab == null)
            {
                return;
            }

            var handProp = FindBone(modelRoot.transform, "RightHandProp") ?? FindBone(modelRoot.transform, "RightHand");
            if (handProp == null)
            {
                return;
            }

            var ahead = EstimateAhead(modelRoot.transform);
            var staffObj = Instantiate(assets.StaffPrefab, handProp);
            staffObj.name = "ShamanStaff";
            staffRoot = staffObj.transform;
            staffRoot.position = handProp.position;
            // Staff FBX mesh runs along local +Z (grip at 0, crystal tip at +0.60).
            // Aligning local +Z along world UP in bind pose keeps the wrist 100% natural while
            // pitching the staff ~45 deg forward-and-up during Walk (matching the Orc Brute's club).
            staffRoot.rotation = Quaternion.LookRotation(Vector3.up, -ahead);
            var invScale = 1f / Mathf.Max(1e-4f, handProp.lossyScale.x);
            staffRoot.localScale = Vector3.one * (StaffWorldLength * invScale);

            staffRenderers = staffObj.GetComponentsInChildren<Renderer>(true);
            foreach (var r in staffRenderers)
            {
                r.sharedMaterial = assets.StaffMaterial;
                r.shadowCastingMode = UnityEngine.Rendering.ShadowCastingMode.Off;
                r.receiveShadows = false;
                r.SetPropertyBlock(staffBlock);
            }

            var tipObj = new GameObject("CrystalTip");
            crystalTip = tipObj.transform;
            crystalTip.SetParent(staffRoot, false);
            // Staff FBX mesh vertices run along local +Z (grip at 0, crystal tip at +0.60).
            crystalTip.localPosition = new Vector3(0f, 0f, 0.54f);
        }

        private void BuildPlayableGraph()
        {
            animator = modelRoot.GetComponent<Animator>();
            if (animator == null)
            {
                animator = modelRoot.AddComponent<Animator>();
            }
            animator.applyRootMotion = false;
            animator.cullingMode = AnimatorCullingMode.AlwaysAnimate;

            graph = PlayableGraph.Create("ShamanVisual");
            graph.SetTimeUpdateMode(DirectorUpdateMode.Manual);
            mixer = AnimationMixerPlayable.Create(graph, assets.Clips.Count);

            var idx = 0;
            foreach (var kv in assets.Clips)
            {
                clipOrder.Add(kv.Key);
                clipIndices[kv.Key] = idx;
                var playable = AnimationClipPlayable.Create(graph, kv.Value);
                playable.SetApplyFootIK(false);
                graph.Connect(playable, 0, mixer, idx);
                mixer.SetInputWeight(idx, 0f);
                idx++;
            }

            var output = AnimationPlayableOutput.Create(graph, "Shaman", animator);
            output.SetSourcePlayable(mixer);
        }

        public void SyncFromGpu(Vector3 position, Vector2 facing, float airHeight, float locomotionSpeed, float healTimer, uint status)
        {
            if (isDead)
            {
                return;
            }

            targetPosition = new Vector3(position.x, 0f, position.z);
            currentAirHeight = Mathf.Max(0f, airHeight);
            currentSpeed = locomotionSpeed;
            healCastTimer = healTimer;
            statusFlags = status;

            if (facing.sqrMagnitude > 0.0001f)
            {
                facingDirection = new Vector3(facing.x, 0f, facing.y).normalized;
            }
        }

        public void TriggerHeal(Vector3 healPos, float healRadius)
        {
            if (isDead)
            {
                return;
            }

            healCastTimer = Mathf.Max(healCastTimer, 1.05f);
            crystalGlowBoost = 1.4f;
            pendingHealVfx = true;
            // Let the Shaman stop, wind up, and raise his staff overhead before the green wave erupts.
            healVfxDelay = 0.38f;
            pendingHealPos = healPos;
            pendingHealRadius = healRadius;
            if (clipIndices.ContainsKey("Heal"))
            {
                StartAction("Heal", 1.95f, holdEnd: false);
            }
        }

        public void TriggerAttack(Vector3 targetPos)
        {
            if (isDead)
            {
                return;
            }

            var toTarget = targetPos - transform.position;
            toTarget.y = 0f;
            if (toTarget.sqrMagnitude > 0.001f)
            {
                facingDirection = toTarget.normalized;
            }

            if (clipIndices.ContainsKey("Attack"))
            {
                StartAction("Attack", 1.75f, holdEnd: false);
            }

            crystalGlowBoost = 1.6f;
            pendingLaser = true;
            // Attack clip thrusts forward around frame 32-34 at 30fps * 1.75x (~0.58s).
            laserDelay = 0.56f;
            laserTargetPos = targetPos;
        }

        public void TriggerDeath(Vector3 impulseVelocity, float upwardRise)
        {
            if (isDead)
            {
                return;
            }

            isDead = true;
            pendingLaser = false;
            pendingHealVfx = false;
            deathAge = 0f;
            deathAirY = currentAirHeight;
            deathAirVy = Mathf.Max(0f, upwardRise);

            var horiz = new Vector3(impulseVelocity.x, 0f, impulseVelocity.z);
            var impactSpeed = horiz.magnitude;
            deathVelocity = horiz;

            // Choose among the 3 directional deaths based on impact force & direction.
            string deathClip;
            if (impactSpeed >= 4.0f || deathAirVy >= 2.0f || deathAirY > 0.35f)
            {
                deathClip = clipIndices.ContainsKey("DeathBlown") ? "DeathBlown" : "DeathBack";
                // Face toward the source of the blast so DeathBlown throws him backward along impact.
                if (impactSpeed > 0.2f)
                {
                    facingDirection = (-horiz / impactSpeed);
                    transform.rotation = Quaternion.LookRotation(facingDirection, Vector3.up);
                }
                if (deathAirVy < 1.8f && impactSpeed >= 4.0f)
                {
                    deathAirVy = 2.4f;
                }
            }
            else if (impactSpeed > 0.25f && Vector3.Dot(horiz / impactSpeed, transform.forward) > 0.25f)
            {
                deathClip = clipIndices.ContainsKey("DeathForward") ? "DeathForward" : "DeathBack";
            }
            else
            {
                deathClip = clipIndices.ContainsKey("DeathBack") ? "DeathBack" : "DeathForward";
            }

            if (clipIndices.ContainsKey(deathClip))
            {
                StartAction(deathClip, 1.35f, holdEnd: true);
            }

            DropStaff(horiz, deathAirVy);
        }

        private void DropStaff(Vector3 impulseHoriz, float upwardRise)
        {
            if (staffDropped || staffRoot == null)
            {
                return;
            }

            staffDropped = true;
            staffSettled = false;
            staffBounces = 0;
            staffRoot.SetParent(null, true);
            var scatter = new Vector3(Random.Range(-0.7f, 0.7f), 0f, Random.Range(-0.7f, 0.7f));
            staffVel = impulseHoriz * 0.35f + scatter + transform.right * Random.Range(0.35f, 0.85f);
            staffVel.y = Mathf.Max(1.4f, upwardRise * 0.45f + Random.Range(1.0f, 1.8f));
            staffSpin = new Vector3(Random.Range(-240f, 240f), Random.Range(-160f, 160f), Random.Range(-260f, 260f));
        }

        private void StartAction(string clipName, float speed, bool holdEnd)
        {
            actionClip = clipName;
            actionTime = 0f;
            actionSpeed = speed;
            actionHoldEnd = holdEnd;
            actionWeight = Mathf.Max(actionWeight, 0.25f);
        }

        private void LateUpdate()
        {
            if (!graph.IsValid())
            {
                return;
            }

            var dt = Time.deltaTime;
            if (dt <= 0f)
            {
                return;
            }

            if (isDead)
            {
                UpdateDeath(dt);
            }
            else
            {
                UpdateAlive(dt);
            }

            UpdateAnimation(dt);
            UpdateVisualProperties(dt);
        }

        private void UpdateAlive(float dt)
        {
            // Smooth follow of GPU position (fast enough to feel locked, smooth enough to hide async latency).
            var blend = 1f - Mathf.Exp(-22f * dt);
            currentPosition = Vector3.Lerp(currentPosition, targetPosition, blend);
            transform.position = new Vector3(currentPosition.x, currentAirHeight, currentPosition.z);

            if (facingDirection.sqrMagnitude > 0.001f)
            {
                var targetRot = Quaternion.LookRotation(facingDirection, Vector3.up);
                transform.rotation = Quaternion.RotateTowards(transform.rotation, targetRot, TurnDegreesPerSecond * dt);
            }

            if (healCastTimer > 0f)
            {
                healCastTimer = Mathf.Max(0f, healCastTimer - dt);
            }

            // Pick Walk vs Idle base clip.
            var desiredBase = (currentSpeed > 0.22f && healCastTimer <= 0.01f) ? "Walk" : (clipIndices.ContainsKey("Idle") ? "Idle" : "Walk");
            if (desiredBase != baseClip)
            {
                prevBaseClip = baseClip;
                prevBaseTime = baseTime;
                baseClip = desiredBase;
                baseTime = 0f;
                baseBlend = 0f;
            }

            // Walk clip is 4.13s per full stride cycle; scale rate so steps match horde pace naturally.
            var walkRate = baseClip == "Walk" ? Mathf.Clamp(currentSpeed / 2.35f * 3.1f, 1.2f, 4.2f) : 1f;
            baseTime += dt * walkRate;
            prevBaseTime += dt;
            baseBlend = Mathf.Min(1f, baseBlend + dt / FadeSeconds);

            // Trigger green heal explosion once the Shaman has raised his staff overhead.
            if (pendingHealVfx)
            {
                healVfxDelay -= dt;
                if (healVfxDelay <= 0f)
                {
                    pendingHealVfx = false;
                    SpecialEffectVisuals.SpawnHealPulse(transform.position, pendingHealRadius);
                }
            }

            // Fire pending laser beam from the live animated crystal tip!
            if (pendingLaser)
            {
                laserDelay -= dt;
                if (laserDelay <= 0f)
                {
                    pendingLaser = false;
                    var start = crystalTip != null
                        ? crystalTip.position
                        : transform.position + Vector3.up * 1.25f + transform.forward * 0.45f;
                    SpecialEffectVisuals.SpawnShamanLaser(start, laserTargetPos);
                }
            }
        }

        private void UpdateDeath(float dt)
        {
            deathAge += dt;

            // Body physics: airborne arc / ground skid.
            if (deathAirY > 0.001f || deathAirVy > 0.001f)
            {
                deathAirVy -= Gravity * dt;
                deathAirY += deathAirVy * dt;
                if (deathAirY <= 0f)
                {
                    deathAirY = 0f;
                    deathAirVy = 0f;
                }
                deathVelocity *= Mathf.Exp(-0.6f * dt);
            }
            else
            {
                deathVelocity *= Mathf.Exp(-5.4f * dt);
            }

            currentPosition += deathVelocity * dt;
            var sink = Mathf.SmoothStep(0f, 1f, (deathAge - CorpseLieSeconds) / CorpseSinkSeconds);
            transform.position = new Vector3(currentPosition.x, deathAirY - sink * 0.65f, currentPosition.z);

            // Dropped staff physics: tumble, bounce once, settle, then sink with the Shaman.
            if (staffDropped && staffRoot != null)
            {
                if (!staffSettled)
                {
                    staffVel.y -= Gravity * dt;
                    var pos = staffRoot.position + staffVel * dt;
                    staffRoot.Rotate(staffSpin * dt, Space.World);
                    if (pos.y <= 0.08f)
                    {
                        pos.y = 0.06f;
                        if (staffBounces == 0 && Mathf.Abs(staffVel.y) > 1.4f)
                        {
                            staffBounces = 1;
                            staffVel.y = -staffVel.y * 0.22f;
                            staffVel.x *= 0.35f;
                            staffVel.z *= 0.35f;
                            staffSpin *= 0.25f;
                        }
                        else
                        {
                            staffSettled = true;
                            staffVel = Vector3.zero;
                            staffSpin = Vector3.zero;
                            // Staff shaft runs along local +Z; align +Z horizontally so it rests completely still and flat.
                            var flatForward = staffRoot.forward;
                            flatForward.y = 0f;
                            if (flatForward.sqrMagnitude < 0.001f) flatForward = transform.right;
                            staffRoot.rotation = Quaternion.LookRotation(flatForward.normalized, Vector3.up);
                        }
                    }
                    staffRoot.position = pos;
                }
                else if (sink > 0.001f)
                {
                    var p = staffRoot.position;
                    p.y = 0.07f - sink * 0.45f;
                    staffRoot.position = p;
                }
            }

            if (deathAge >= CorpseLieSeconds + CorpseSinkSeconds)
            {
                Destroy(gameObject);
            }
        }

        private void UpdateAnimation(float dt)
        {
            if (actionClip != null && assets.Clips.TryGetValue(actionClip, out var actClip))
            {
                actionTime += dt * actionSpeed;
                if (actionHoldEnd)
                {
                    actionTime = Mathf.Min(actionTime, actClip.length - 0.001f);
                    actionWeight = Mathf.Min(1f, actionWeight + dt / 0.10f);
                }
                else if (actionTime >= actClip.length)
                {
                    actionWeight = Mathf.Max(0f, actionWeight - dt / FadeSeconds);
                    if (actionWeight <= 0.001f)
                    {
                        actionClip = null;
                    }
                }
                else
                {
                    var remaining = (actClip.length - actionTime) / Mathf.Max(0.1f, actionSpeed);
                    if (remaining < FadeSeconds)
                    {
                        actionWeight = Mathf.Clamp01(remaining / FadeSeconds);
                    }
                    else
                    {
                        actionWeight = Mathf.Min(1f, actionWeight + dt / FadeSeconds);
                    }
                }
            }
            else
            {
                actionWeight = 0f;
            }

            // Reset all weights, then assign base + action cleanly.
            for (var i = 0; i < clipOrder.Count; i++)
            {
                mixer.SetInputWeight(i, 0f);
            }

            var baseShare = 1f - actionWeight;
            if (baseShare > 0.001f)
            {
                if (prevBaseClip != null && baseBlend < 0.999f && clipIndices.TryGetValue(prevBaseClip, out var prevIdx))
                {
                    SetClipState(prevIdx, prevBaseTime, baseShare * (1f - baseBlend), loop: true);
                }
                if (baseClip != null && clipIndices.TryGetValue(baseClip, out var baseIdx))
                {
                    SetClipState(baseIdx, baseTime, baseShare * baseBlend, loop: true);
                }
            }

            if (actionClip != null && actionWeight > 0.001f && clipIndices.TryGetValue(actionClip, out var actIdx))
            {
                SetClipState(actIdx, actionTime, actionWeight, loop: false);
            }

            graph.Evaluate(0f);
        }

        private void SetClipState(int index, float time, float weight, bool loop)
        {
            var playable = (AnimationClipPlayable)mixer.GetInput(index);
            var clip = playable.GetAnimationClip();
            if (clip != null && clip.length > 0.001f)
            {
                var t = loop ? Mathf.Repeat(time, clip.length) : Mathf.Clamp(time, 0f, clip.length - 0.001f);
                playable.SetTime(t);
            }
            mixer.SetInputWeight(index, weight);
        }

        private void UpdateVisualProperties(float dt)
        {
            crystalGlowBoost = Mathf.MoveTowards(crystalGlowBoost, 0f, dt * 3.2f);
            var burnVal = (statusFlags & 2u) != 0u ? 2f : ((statusFlags & 1u) != 0u ? 1f : ((statusFlags & 4u) != 0u ? 3f : 0f));
            var healGlow = !isDead && healCastTimer > 0f ? Mathf.Clamp01(healCastTimer / 0.85f) : 0f;

            bodyBlock.SetFloat(BurnProp, isDead ? 0f : burnVal);
            bodyBlock.SetFloat(HealGlowProp, healGlow);
            bodyBlock.SetFloat(ShadowPlaneProp, 0f);
            if (bodyRenderers != null)
            {
                for (var i = 0; i < bodyRenderers.Length; i++)
                {
                    if (bodyRenderers[i] != null)
                    {
                        bodyRenderers[i].SetPropertyBlock(bodyBlock);
                    }
                }
            }

            if (staffRenderers != null)
            {
                staffBlock.SetFloat(CrystalGlowProp, isDead ? 0.15f : (0.55f + crystalGlowBoost));
                staffBlock.SetFloat(HealGlowProp, healGlow * 0.6f);
                staffBlock.SetFloat(ShadowPlaneProp, 0f);
                for (var i = 0; i < staffRenderers.Length; i++)
                {
                    if (staffRenderers[i] != null)
                    {
                        staffRenderers[i].SetPropertyBlock(staffBlock);
                    }
                }
            }
        }

        private static Transform FindBone(Transform root, string suffix)
        {
            foreach (var t in root.GetComponentsInChildren<Transform>(true))
            {
                if (t.name == suffix || t.name.EndsWith(":" + suffix))
                {
                    return t;
                }
            }
            return null;
        }

        private static Vector3 EstimateAhead(Transform root)
        {
            var lf = FindBone(root, "LeftFoot");
            var rf = FindBone(root, "RightFoot");
            var lt = FindBone(root, "LeftToeBase");
            var rt = FindBone(root, "RightToeBase");
            if (lf != null && rf != null && lt != null && rt != null)
            {
                var ahead = (lt.position + rt.position) - (lf.position + rf.position);
                ahead.y = 0f;
                if (ahead.sqrMagnitude > 1e-6f)
                {
                    return ahead.normalized;
                }
            }
            return Vector3.forward;
        }

        private void OnDestroy()
        {
            ActiveInstances.Remove(this);
            if (staffDropped && staffRoot != null)
            {
                Destroy(staffRoot.gameObject);
            }
            if (graph.IsValid())
            {
                graph.Destroy();
            }
        }
    }
}
