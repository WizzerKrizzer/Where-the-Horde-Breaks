using System.Collections.Generic;
using TowerDefense.Runtime;
using UnityEngine;
using UnityEngine.EventSystems;
using UnityEngine.UI;

namespace TowerDefense.UI
{
    /// <summary>
    /// Duolingo + osu!lazer tactile button feel: subtle hover lift, snappy press squash, spring
    /// release, and crisp hover/click audio. Runs in unscaled time so paused menus feel alive.
    /// </summary>
    public sealed class UiTactileButton : MonoBehaviour, IPointerEnterHandler, IPointerExitHandler, IPointerDownHandler, IPointerUpHandler
    {
        public float HoverScale = 1.035f;
        public float PressScale = 0.94f;
        public bool PlayHoverSound = true;
        public bool PlayClickSound = true;

        private RectTransform rect;
        private Button button;
        private bool hovered;
        private bool pressed;
        private float currentScale = 1f;
        private float velocity;

        private void Awake()
        {
            rect = GetComponent<RectTransform>();
            button = GetComponent<Button>();
        }

        private void OnEnable()
        {
            hovered = false;
            pressed = false;
            currentScale = 1f;
            velocity = 0f;
            if (rect != null)
            {
                rect.localScale = Vector3.one;
            }
        }

        public void OnPointerEnter(PointerEventData eventData)
        {
            if (button != null && !button.interactable) return;
            hovered = true;
            if (PlayHoverSound)
            {
                GameAudio.PlayHover();
            }
        }

        public void OnPointerExit(PointerEventData eventData)
        {
            hovered = false;
            pressed = false;
        }

        public void OnPointerDown(PointerEventData eventData)
        {
            if (button != null && !button.interactable) return;
            if (eventData.button != PointerEventData.InputButton.Left) return;
            pressed = true;
            if (PlayClickSound)
            {
                GameAudio.PlayClick();
            }
        }

        public void OnPointerUp(PointerEventData eventData)
        {
            pressed = false;
        }

        private void Update()
        {
            if (rect == null) return;
            if (EffectsQuality.SkipAnimations)
            {
                if (!Mathf.Approximately(currentScale, 1f))
                {
                    currentScale = 1f;
                    rect.localScale = Vector3.one;
                }
                return;
            }

            var target = pressed ? PressScale : (hovered ? HoverScale : 1f);
            if (Mathf.Abs(currentScale - target) < 0.0008f && Mathf.Abs(velocity) < 0.002f)
            {
                currentScale = target;
                velocity = 0f;
                rect.localScale = new Vector3(currentScale, currentScale, 1f);
                return;
            }

            var dt = Mathf.Min(Time.unscaledDeltaTime, 0.05f);
            // Snappy critically-slightly-underdamped spring (fast out, gentle settle).
            const float stiffness = 340f;
            const float damping = 24f;
            var accel = (target - currentScale) * stiffness - velocity * damping;
            velocity += accel * dt;
            currentScale += velocity * dt;
            rect.localScale = new Vector3(currentScale, currentScale, 1f);
        }
    }

    /// <summary>
    /// Fast-out exponential open animation (osu!lazer style) for panels and overlays.
    /// Triggers automatically whenever the GameObject is enabled, without blocking clicks.
    /// </summary>
    public sealed class UiPanelAnimator : MonoBehaviour
    {
        public float StartScale = 0.94f;
        public float SlideY = -10f;
        public float Speed = 16f;
        public bool PlayOpenSound;

        private RectTransform rect;
        private CanvasGroup group;
        private Vector2 basePosition;
        private bool basePositionCaptured;
        private float progress = 1f;

        private void Awake()
        {
            rect = GetComponent<RectTransform>();
            group = GetComponent<CanvasGroup>();
            if (group == null)
            {
                group = gameObject.AddComponent<CanvasGroup>();
            }
        }

        private void OnEnable()
        {
            if (rect == null) rect = GetComponent<RectTransform>();
            if (group == null)
            {
                group = GetComponent<CanvasGroup>();
                if (group == null) group = gameObject.AddComponent<CanvasGroup>();
            }

            if (!basePositionCaptured && rect != null)
            {
                basePosition = rect.anchoredPosition;
                basePositionCaptured = true;
            }

            if (EffectsQuality.SkipAnimations)
            {
                progress = 1f;
                Apply(1f);
                return;
            }

            progress = 0f;
            Apply(0f);
            if (PlayOpenSound)
            {
                GameAudio.PlayPanelOpen();
            }
        }

        public void SetBasePosition(Vector2 anchoredPosition)
        {
            basePosition = anchoredPosition;
            basePositionCaptured = true;
            if (rect != null && progress >= 0.999f)
            {
                rect.anchoredPosition = basePosition;
            }
        }

        private void Update()
        {
            if (progress >= 1f) return;
            var dt = Mathf.Min(Time.unscaledDeltaTime, 0.05f);
            progress = 1f - (1f - progress) * Mathf.Exp(-Speed * dt);
            if (progress > 0.996f) progress = 1f;
            Apply(progress);
        }

        private void Apply(float t)
        {
            if (group != null)
            {
                group.alpha = Mathf.Clamp01(t * 1.25f);
            }

            if (rect != null)
            {
                var scale = Mathf.LerpUnclamped(StartScale, 1f, t);
                rect.localScale = new Vector3(scale, scale, 1f);
                if (basePositionCaptured)
                {
                    rect.anchoredPosition = Mathf.Abs(SlideY) > 0.01f
                        ? basePosition + new Vector2(0f, Mathf.Lerp(SlideY, 0f, t))
                        : basePosition;
                }
            }
        }
    }

    /// <summary>
    /// One-shot spring punch and horizontal error shake for skill nodes, counters, and badges.
    /// </summary>
    public sealed class UiPunch : MonoBehaviour
    {
        private RectTransform rect;
        private Vector2 restPosition;
        private bool restPositionCaptured;

        private float punchTimer;
        private float punchDuration;
        private float punchStrength;

        private float shakeTimer;
        private float shakeDuration;
        private float shakeAmplitude;

        private void Awake()
        {
            rect = GetComponent<RectTransform>();
        }

        public static UiPunch Ensure(GameObject target)
        {
            if (target == null) return null;
            var punch = target.GetComponent<UiPunch>();
            return punch != null ? punch : target.AddComponent<UiPunch>();
        }

        public void PunchScale(float strength = 0.16f, float duration = 0.26f)
        {
            if (EffectsQuality.SkipAnimations) return;
            punchStrength = strength;
            punchDuration = Mathf.Max(0.05f, duration);
            punchTimer = punchDuration;
        }

        public void ShakeHorizontal(float amplitude = 6f, float duration = 0.22f)
        {
            if (EffectsQuality.SkipAnimations) return;
            if (rect == null) rect = GetComponent<RectTransform>();
            if (!restPositionCaptured && rect != null)
            {
                restPosition = rect.anchoredPosition;
                restPositionCaptured = true;
            }

            shakeAmplitude = amplitude;
            shakeDuration = Mathf.Max(0.05f, duration);
            shakeTimer = shakeDuration;
        }

        private void Update()
        {
            if (rect == null) return;
            var dt = Mathf.Min(Time.unscaledDeltaTime, 0.05f);

            if (punchTimer > 0f)
            {
                punchTimer = Mathf.Max(0f, punchTimer - dt);
                var u = 1f - punchTimer / punchDuration;
                // Damped sine bounce: quick pop outward, smooth settle back to 1.
                var scale = 1f + Mathf.Sin(u * Mathf.PI * 2.1f) * Mathf.Exp(-u * 4.2f) * punchStrength;
                rect.localScale = new Vector3(scale, scale, 1f);
                if (punchTimer <= 0f)
                {
                    rect.localScale = Vector3.one;
                }
            }

            if (shakeTimer > 0f)
            {
                shakeTimer = Mathf.Max(0f, shakeTimer - dt);
                var u = 1f - shakeTimer / shakeDuration;
                var offset = Mathf.Sin(u * Mathf.PI * 6f) * (1f - u) * shakeAmplitude;
                rect.anchoredPosition = restPosition + new Vector2(offset, 0f);
                if (shakeTimer <= 0f)
                {
                    rect.anchoredPosition = restPosition;
                    restPositionCaptured = false;
                }
            }
        }
    }

    /// <summary>
    /// Lightweight UI visual effects: expanding rings, spark bursts, golden diagonal sheen, and
    /// glowing energy pulses that travel along skill-tree branch links. Respects EffectsQuality.
    /// </summary>
    public sealed class UiBurstEffect : MonoBehaviour
    {
        private struct Particle
        {
            public RectTransform Rect;
            public Image Image;
            public Vector2 Position;
            public Vector2 Velocity;
            public float Age;
            public float Lifetime;
            public float StartSize;
            public float EndSize;
            public float Spin;
            public Color Color;
            public bool IsRing;
        }

        private struct LinkPulse
        {
            public RectTransform Rect;
            public Image Image;
            public Vector2 From;
            public Vector2 To;
            public float Age;
            public float Duration;
            public float Delay;
            public Color Color;
        }

        private readonly List<Particle> particles = new();
        private readonly List<LinkPulse> linkPulses = new();

        public static UiBurstEffect Ensure(Transform parent)
        {
            if (parent == null) return null;
            var existing = parent.Find("UiEffectsOverlay");
            if (existing != null)
            {
                return existing.GetComponent<UiBurstEffect>();
            }

            var go = new GameObject("UiEffectsOverlay", typeof(RectTransform));
            go.transform.SetParent(parent, false);
            var rect = (RectTransform)go.transform;
            rect.anchorMin = new Vector2(0.5f, 0.5f);
            rect.anchorMax = new Vector2(0.5f, 0.5f);
            rect.pivot = new Vector2(0.5f, 0.5f);
            rect.anchoredPosition = Vector2.zero;
            rect.sizeDelta = Vector2.zero;
            return go.AddComponent<UiBurstEffect>();
        }

        public void SpawnRing(Vector2 position, Color color, float startSize, float endSize, float duration = 0.34f)
        {
            if (EffectsQuality.SkipAnimations) return;
            var go = new GameObject("Ring", typeof(RectTransform), typeof(Image));
            go.transform.SetParent(transform, false);
            var rect = (RectTransform)go.transform;
            rect.anchorMin = rect.anchorMax = rect.pivot = new Vector2(0.5f, 0.5f);
            rect.anchoredPosition = position;
            rect.sizeDelta = new Vector2(startSize, startSize);
            var image = go.GetComponent<Image>();
            image.color = color;
            image.raycastTarget = false;
            var outline = go.AddComponent<Outline>();
            outline.effectColor = color;
            outline.effectDistance = new Vector2(2f, -2f);

            particles.Add(new Particle
            {
                Rect = rect,
                Image = image,
                Position = position,
                Velocity = Vector2.zero,
                Age = 0f,
                Lifetime = duration,
                StartSize = startSize,
                EndSize = endSize,
                Color = color,
                IsRing = true
            });
        }

        public void SpawnSparks(Vector2 position, Color color, int fullCount, float speed = 130f, float size = 7f, float duration = 0.45f)
        {
            if (EffectsQuality.SkipAnimations) return;
            var count = EffectsQuality.Pieces(fullCount, keepOneAtMinimal: false);
            for (var i = 0; i < count; i++)
            {
                var angle = (i / (float)Mathf.Max(1, count)) * Mathf.PI * 2f + UnityEngine.Random.Range(-0.28f, 0.28f);
                var mag = speed * UnityEngine.Random.Range(0.65f, 1.25f);
                var go = new GameObject("Spark", typeof(RectTransform), typeof(Image));
                go.transform.SetParent(transform, false);
                var rect = (RectTransform)go.transform;
                rect.anchorMin = rect.anchorMax = rect.pivot = new Vector2(0.5f, 0.5f);
                rect.anchoredPosition = position;
                rect.sizeDelta = new Vector2(size, size);
                rect.localRotation = Quaternion.Euler(0f, 0f, 45f);
                var image = go.GetComponent<Image>();
                image.color = color;
                image.raycastTarget = false;

                particles.Add(new Particle
                {
                    Rect = rect,
                    Image = image,
                    Position = position,
                    Velocity = new Vector2(Mathf.Cos(angle), Mathf.Sin(angle)) * mag,
                    Age = 0f,
                    Lifetime = duration * UnityEngine.Random.Range(0.8f, 1.2f),
                    StartSize = size * UnityEngine.Random.Range(0.75f, 1.2f),
                    EndSize = 1f,
                    Spin = UnityEngine.Random.Range(-220f, 220f),
                    Color = color,
                    IsRing = false
                });
            }
        }

        public void SpawnLinkWave(Vector2 from, Vector2 to, Color color, float duration = 0.26f, float delay = 0f)
        {
            if (EffectsQuality.SkipAnimations) return;
            var go = new GameObject("LinkWave", typeof(RectTransform), typeof(Image));
            go.transform.SetParent(transform, false);
            var rect = (RectTransform)go.transform;
            rect.anchorMin = rect.anchorMax = rect.pivot = new Vector2(0.5f, 0.5f);
            rect.anchoredPosition = from;
            var delta = to - from;
            var angle = Mathf.Atan2(delta.y, delta.x) * Mathf.Rad2Deg;
            rect.localRotation = Quaternion.Euler(0f, 0f, angle);
            rect.sizeDelta = new Vector2(28f, 9f);
            var image = go.GetComponent<Image>();
            image.color = new Color(color.r, color.g, color.b, 0f);
            image.raycastTarget = false;

            linkPulses.Add(new LinkPulse
            {
                Rect = rect,
                Image = image,
                From = from,
                To = to,
                Age = 0f,
                Duration = Mathf.Max(0.08f, duration),
                Delay = Mathf.Max(0f, delay),
                Color = color
            });
        }

        private void Update()
        {
            var dt = Mathf.Min(Time.unscaledDeltaTime, 0.05f);

            for (var i = particles.Count - 1; i >= 0; i--)
            {
                var p = particles[i];
                p.Age += dt;
                if (p.Age >= p.Lifetime || p.Rect == null)
                {
                    if (p.Rect != null) Destroy(p.Rect.gameObject);
                    particles.RemoveAt(i);
                    continue;
                }

                var u = p.Age / p.Lifetime;
                var eased = 1f - Mathf.Pow(1f - u, 3f);
                if (p.IsRing)
                {
                    var s = Mathf.Lerp(p.StartSize, p.EndSize, eased);
                    p.Rect.sizeDelta = new Vector2(s, s);
                    p.Image.color = new Color(p.Color.r, p.Color.g, p.Color.b, (1f - u) * 0.42f);
                }
                else
                {
                    p.Velocity *= Mathf.Exp(-4.2f * dt);
                    p.Position += p.Velocity * dt;
                    p.Rect.anchoredPosition = p.Position;
                    p.Rect.Rotate(0f, 0f, p.Spin * dt);
                    var s = Mathf.Lerp(p.StartSize, p.EndSize, u);
                    p.Rect.sizeDelta = new Vector2(s, s);
                    p.Image.color = new Color(p.Color.r, p.Color.g, p.Color.b, Mathf.Clamp01((1f - u) * 1.4f));
                }

                particles[i] = p;
            }

            for (var i = linkPulses.Count - 1; i >= 0; i--)
            {
                var lp = linkPulses[i];
                lp.Age += dt;
                if (lp.Rect == null || lp.Age >= lp.Delay + lp.Duration)
                {
                    if (lp.Rect != null) Destroy(lp.Rect.gameObject);
                    linkPulses.RemoveAt(i);
                    continue;
                }

                if (lp.Age < lp.Delay)
                {
                    linkPulses[i] = lp;
                    continue;
                }

                var u = (lp.Age - lp.Delay) / lp.Duration;
                var eased = 1f - Mathf.Pow(1f - u, 2.5f);
                lp.Rect.anchoredPosition = Vector2.Lerp(lp.From, lp.To, eased);
                var alpha = Mathf.Sin(u * Mathf.PI);
                lp.Image.color = new Color(lp.Color.r, lp.Color.g, lp.Color.b, alpha * 0.95f);
                linkPulses[i] = lp;
            }
        }
    }
}
