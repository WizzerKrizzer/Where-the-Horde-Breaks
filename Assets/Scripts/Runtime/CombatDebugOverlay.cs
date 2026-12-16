using System.Collections.Generic;
using UnityEngine;

namespace TowerDefense.Runtime
{
    /// <summary>
    /// Testing-only screen-space overlay for:
    /// 1) Enemy health bars
    /// 2) Floating red numbers for damage taken by enemies
    /// 3) Floating orange-red numbers for damage dealt by enemies to defenders/wall
    /// 4) Floating green numbers for Shaman healing (both per healed enemy and total per Shaman pulse)
    /// </summary>
    public sealed class CombatDebugOverlay : MonoBehaviour
    {
        public static bool ShowEnemyHealthBars { get; set; }
        public static bool ShowEnemyDamageTaken { get; set; }
        public static bool ShowEnemyDamageDealt { get; set; }
        public static bool ShowShamanHealing { get; set; }

        private static CombatDebugOverlay instance;

        private struct FloatingNumber
        {
            public Vector3 WorldPos;
            public string Text;
            public Color Color;
            public int FontSize;
            public float Age;
            public float Lifetime;
            public float OffsetX;
            public float OffsetY;
            public float RiseSpeed;
        }

        private const int MaxActiveNumbers = 450;
        private readonly List<FloatingNumber> numbers = new(MaxActiveNumbers);
        private HordeEnemyManager horde;
        private Camera cachedCamera;
        private Texture2D whiteTex;
        private GUIStyle labelStyle;
        private GUIStyle shadowStyle;

        private static readonly Color DamageTakenColor = new Color(1f, 0.28f, 0.28f, 1f);
        private static readonly Color DamageDealtColor = new Color(1f, 0.56f, 0.16f, 1f);
        private static readonly Color IndividualHealColor = new Color(0.28f, 0.96f, 0.44f, 1f);
        private static readonly Color ShamanTotalHealColor = new Color(0.15f, 1f, 0.62f, 1f);

        public static void Bind(HordeEnemyManager manager)
        {
            if (instance == null)
            {
                var go = new GameObject("CombatDebugOverlay");
                DontDestroyOnLoad(go);
                instance = go.AddComponent<CombatDebugOverlay>();
            }

            instance.horde = manager;
        }

        public static void ClearNumbers()
        {
            if (instance != null)
            {
                instance.numbers.Clear();
            }
        }

        public static void SpawnEnemyDamageTaken(Vector3 worldPos, float amount)
        {
            if (!ShowEnemyDamageTaken || instance == null || amount < 0.5f)
            {
                return;
            }

            instance.AddNumber(worldPos + Vector3.up * 0.9f, FormatNumber(amount), DamageTakenColor, fontSize: 13, lifetime: 0.78f, riseSpeed: 30f, spreadX: 20f);
        }

        public static void SpawnEnemyDamageDealt(Vector3 worldPos, float amount)
        {
            if (!ShowEnemyDamageDealt || instance == null || amount < 0.5f)
            {
                return;
            }

            instance.AddNumber(worldPos + Vector3.up * 1.4f, FormatNumber(amount), DamageDealtColor, fontSize: 15, lifetime: 0.95f, riseSpeed: 34f, spreadX: 22f);
        }

        public static void SpawnIndividualHeal(Vector3 worldPos, float amount)
        {
            if (!ShowShamanHealing || instance == null || amount < 0.5f)
            {
                return;
            }

            instance.AddNumber(worldPos + Vector3.up * 1.0f, FormatNumber(amount), IndividualHealColor, fontSize: 13, lifetime: 0.85f, riseSpeed: 30f, spreadX: 20f);
        }

        public static void SpawnShamanPulseTotal(Vector3 worldPos, float totalAmount)
        {
            if (!ShowShamanHealing || instance == null || totalAmount < 0.5f)
            {
                return;
            }

            instance.AddNumber(worldPos + Vector3.up * 1.9f, FormatNumber(totalAmount), ShamanTotalHealColor, fontSize: 18, lifetime: 1.35f, riseSpeed: 38f, spreadX: 10f);
        }

        private static string FormatNumber(float value)
        {
            return Mathf.RoundToInt(value).ToString();
        }

        private void AddNumber(Vector3 worldPos, string text, Color color, int fontSize, float lifetime, float riseSpeed, float spreadX)
        {
            if (numbers.Count >= MaxActiveNumbers)
            {
                numbers.RemoveAt(0);
            }

            var offsetX = Random.Range(-spreadX, spreadX);
            var offsetY = Random.Range(-6f, 6f);

            // Lightly nudge away from very recent numbers at nearly the same world spot so digits stay legible.
            for (var i = numbers.Count - 1; i >= Mathf.Max(0, numbers.Count - 16); i--)
            {
                var other = numbers[i];
                if (other.Age > 0.22f)
                {
                    continue;
                }

                var dx = other.WorldPos.x - worldPos.x;
                var dz = other.WorldPos.z - worldPos.z;
                if (dx * dx + dz * dz < 1.2f)
                {
                    if (Mathf.Abs(other.OffsetX - offsetX) < 16f)
                    {
                        offsetX += offsetX >= other.OffsetX ? 16f : -16f;
                    }
                    offsetY -= 12f;
                    break;
                }
            }

            numbers.Add(new FloatingNumber
            {
                WorldPos = worldPos,
                Text = text,
                Color = color,
                FontSize = fontSize,
                Age = 0f,
                Lifetime = lifetime,
                OffsetX = offsetX,
                OffsetY = offsetY,
                RiseSpeed = riseSpeed
            });
        }

        private void Update()
        {
            var dt = Time.unscaledDeltaTime;
            for (var i = numbers.Count - 1; i >= 0; i--)
            {
                var entry = numbers[i];
                entry.Age += dt;
                if (entry.Age >= entry.Lifetime)
                {
                    numbers.RemoveAt(i);
                }
                else
                {
                    numbers[i] = entry;
                }
            }
        }

        private void EnsureGuiResources()
        {
            if (whiteTex == null)
            {
                whiteTex = new Texture2D(1, 1, TextureFormat.RGBA32, false);
                whiteTex.SetPixel(0, 0, Color.white);
                whiteTex.Apply();
            }

            if (labelStyle == null)
            {
                labelStyle = new GUIStyle(GUI.skin.label)
                {
                    alignment = TextAnchor.MiddleCenter,
                    fontStyle = FontStyle.Bold,
                    wordWrap = false,
                    clipping = TextClipping.Overflow
                };
            }

            if (shadowStyle == null)
            {
                shadowStyle = new GUIStyle(labelStyle);
                shadowStyle.normal.textColor = new Color(0f, 0f, 0f, 0.92f);
            }
        }

        private Camera ResolveCamera()
        {
            if (cachedCamera != null && cachedCamera.isActiveAndEnabled)
            {
                return cachedCamera;
            }

            cachedCamera = Camera.main;
            return cachedCamera;
        }

        private void OnGUI()
        {
            if (Event.current.type != EventType.Repaint)
            {
                return;
            }

            if (!ShowEnemyHealthBars && numbers.Count == 0)
            {
                return;
            }

            var cam = ResolveCamera();
            if (cam == null)
            {
                return;
            }

            EnsureGuiResources();
            var screenW = Screen.width;
            var screenH = Screen.height;

            if (ShowEnemyHealthBars && horde != null && horde.IsRunning)
            {
                DrawEnemyHealthBars(cam, screenW, screenH);
            }

            if (numbers.Count > 0)
            {
                DrawFloatingNumbers(cam, screenW, screenH);
            }
        }

        private void DrawEnemyHealthBars(Camera cam, int screenW, int screenH)
        {
            var prevColor = GUI.color;
            var count = horde.TotalSpawned;
            for (var i = 0; i < count; i++)
            {
                if (!horde.TryGetDebugHealthBar(i, out var worldPos, out var hp, out var maxHp, out var isHeavy))
                {
                    continue;
                }

                var screen = cam.WorldToScreenPoint(worldPos);
                if (screen.z <= 0f || screen.x < -30f || screen.x > screenW + 30f || screen.y < -20f || screen.y > screenH + 20f)
                {
                    continue;
                }

                var guiX = screen.x;
                var guiY = screenH - screen.y;
                var barW = isHeavy ? 34f : 22f;
                var barH = isHeavy ? 5f : 3.5f;
                var ratio = Mathf.Clamp01(maxHp > 0.001f ? hp / maxHp : 0f);

                var bgRect = new Rect(guiX - barW * 0.5f - 1f, guiY - barH * 0.5f - 1f, barW + 2f, barH + 2f);
                GUI.color = new Color(0.05f, 0.05f, 0.07f, 0.85f);
                GUI.DrawTexture(bgRect, whiteTex);

                if (ratio > 0.001f)
                {
                    var fillRect = new Rect(guiX - barW * 0.5f, guiY - barH * 0.5f, barW * ratio, barH);
                    GUI.color = ratio > 0.5f
                        ? Color.Lerp(new Color(0.95f, 0.82f, 0.2f), new Color(0.26f, 0.88f, 0.36f), (ratio - 0.5f) * 2f)
                        : Color.Lerp(new Color(0.92f, 0.22f, 0.2f), new Color(0.95f, 0.82f, 0.2f), ratio * 2f);
                    GUI.DrawTexture(fillRect, whiteTex);
                }
            }

            GUI.color = prevColor;
        }

        private void DrawFloatingNumbers(Camera cam, int screenW, int screenH)
        {
            for (var i = 0; i < numbers.Count; i++)
            {
                var n = numbers[i];
                var screen = cam.WorldToScreenPoint(n.WorldPos);
                if (screen.z <= 0f || screen.x < -40f || screen.x > screenW + 40f || screen.y < -40f || screen.y > screenH + 40f)
                {
                    continue;
                }

                var progress = Mathf.Clamp01(n.Age / Mathf.Max(0.01f, n.Lifetime));
                var alpha = progress > 0.65f ? Mathf.Clamp01(1f - (progress - 0.65f) / 0.35f) : 1f;
                var guiX = screen.x + n.OffsetX;
                var guiY = (screenH - screen.y) + n.OffsetY - n.Age * n.RiseSpeed;

                var rect = new Rect(guiX - 36f, guiY - 12f, 72f, 24f);
                shadowStyle.fontSize = n.FontSize;
                shadowStyle.normal.textColor = new Color(0f, 0f, 0f, 0.9f * alpha);
                GUI.Label(new Rect(rect.x + 1f, rect.y + 1f, rect.width, rect.height), n.Text, shadowStyle);
                GUI.Label(new Rect(rect.x - 1f, rect.y + 1f, rect.width, rect.height), n.Text, shadowStyle);

                labelStyle.fontSize = n.FontSize;
                labelStyle.normal.textColor = new Color(n.Color.r, n.Color.g, n.Color.b, alpha);
                GUI.Label(rect, n.Text, labelStyle);
            }
        }
    }
}
