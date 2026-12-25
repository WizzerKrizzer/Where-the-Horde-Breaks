using TowerDefense.Input;
using UnityEngine;

namespace TowerDefense.Runtime
{
    public sealed class TopDownCameraController : MonoBehaviour
    {
        // The original 55 degree view lets front rows hide several rows behind
        // them in a dense horde. A steeper view keeps touching ground-plane
        // silhouettes individually readable without changing their simulation.
        private const float AuthoredCameraPitch = 55f;
        // The zoom keeps the size things had at the old fixed 75 degree view, whatever the pitch.
        private const float HordeReadableCameraPitch = 75f;
        // The pitch follows the zoom (user, 2026-11-23): 30 degrees, more from the side, at the
        // closest zoom, rising evenly with the height to 80, almost from above, at the farthest.
        // The pitch is always the one for the current height; the height itself glides.
        public const float ClosestZoomPitch = 30f;
        public const float FarthestZoomPitch = 80f;
        // A wheel notch sets where the zoom is going; the camera glides there, closing this share
        // of the way in 0.1 s (so most of a notch in about 0.3 s), every frame a little: no notch
        // is ever a jump in height or pitch (user, 2026-11-23: each notch felt like a cut).
        private const float ZoomGlideTime = 0.1f;

        [SerializeField] private float panSpeed = 26f;
        [SerializeField] private float mouseDragSensitivity = 3.35f;
        [SerializeField] private float zoomSpeed = 10f;
        private const float ClosestHeight = 4f;
        [SerializeField] private float minHeight = ClosestHeight;
        [SerializeField] private float maxHeight = 60f;
        [SerializeField] private Vector2 minBounds = new(-36f, -22f);
        [SerializeField] private Vector2 maxBounds = new(36f, 22f);

        private Camera controlledCamera;
        private PlayerInputRouter input;
        private Vector3 presentationOffset;
        private float authoredFieldOfView;
        private float dragReferenceHeight = 8f;
        private float impactFeedbackRemaining;
        private float impactFeedbackDuration;
        private float impactShakeAmplitude;
        private float impactZoomAmount;
        private float currentPitch = HordeReadableCameraPitch;
        private float targetHeight = -1f;
        private Vector3 zoomScreenPoint;

        public float CurrentPitch => currentPitch;

        public float PitchForHeight(float height)
        {
            return Mathf.Lerp(ClosestZoomPitch, FarthestZoomPitch, Mathf.InverseLerp(minHeight, maxHeight, height));
        }

        public void Initialize(Camera camera, PlayerInputRouter router)
        {
            controlledCamera = camera;
            input = router;
            authoredFieldOfView = camera != null ? camera.fieldOfView : 60f;
            if (camera != null) camera.orthographic = true;
        }

        public void ApplyView(Vector3 position, float fieldOfView, float minZoomHeight, float maxZoomHeight, float levelPanSpeed, float levelMouseDragSensitivity, Vector2 min, Vector2 max)
        {
            if (controlledCamera == null)
            {
                return;
            }

            controlledCamera.fieldOfView = fieldOfView;
            // The view is orthographic: its height only sets the zoom, but the camera itself stood
            // that low and cut off everything above it, the slingers' bodies on their deck and the
            // tree tops (user, 2026-11-18). An orthographic camera may look from behind itself, so
            // nothing up to 60 m above it is cut.
            controlledCamera.nearClipPlane = controlledCamera.orthographic ? -60f : 0.1f;
            authoredFieldOfView = fieldOfView;
            dragReferenceHeight = Mathf.Max(1f, minZoomHeight);
            // The closest is 4 m (user, 2026-11-11). It was 2.5 m, below the slingers' heads on their
            // deck (about 3.9 m), which cut their bodies off and left only their legs (2026-11-18).
            minHeight = ClosestHeight;
            maxHeight = Mathf.Max(minHeight + 1f, maxZoomHeight);
            panSpeed = Mathf.Max(1f, levelPanSpeed);
            mouseDragSensitivity = Mathf.Max(0.1f, levelMouseDragSensitivity);
            minBounds = min;
            maxBounds = max;
            // Level camera positions were composed at 55 degrees: keep the same point on the ground
            // in the middle of the screen, seen at the pitch for that height.
            var focus = position + new Vector3(0f, -position.y, position.y / Mathf.Tan(AuthoredCameraPitch * Mathf.Deg2Rad));
            ViewAt(focus, Mathf.Clamp(position.y, minHeight, maxHeight));
            ClampCameraPosition();
        }

        /// <summary>
        /// Puts the camera at a height above a point on the ground (the middle of the screen), at
        /// the given pitch or, without one, at the pitch for that height. No easing.
        /// </summary>
        public void ViewAt(Vector3 focus, float height, float? pitch = null)
        {
            targetHeight = height;
            SetView(focus, height, pitch ?? PitchForHeight(height));
        }

        /// <summary>
        /// What a turn of the mouse wheel does: wheel notches (positive zooms in) towards the
        /// point on the screen. The camera glides there over the next frames.
        /// </summary>
        public void Zoom(float wheel, Vector3 screenPoint)
        {
            if (controlledCamera == null || Mathf.Abs(wheel) <= 0.01f)
            {
                return;
            }

            if (targetHeight < 0f)
            {
                targetHeight = controlledCamera.transform.position.y;
            }

            var previousTarget = targetHeight;
            var closeZoomScale = Mathf.Clamp(targetHeight / 12f, 0.12f, 1f);
            targetHeight = Mathf.Clamp(targetHeight - wheel * zoomSpeed * closeZoomScale, minHeight, maxHeight);
            zoomScreenPoint = screenPoint;
            if (Mathf.Abs(targetHeight - previousTarget) > 0.01f)
            {
                GameAudio.PlayCameraZoom(
                    targetHeight < previousTarget,
                    Mathf.InverseLerp(minHeight, maxHeight, targetHeight));
            }
        }

        // One frame of the glide: a little closer to the wanted height, with the pitch for the new
        // height, keeping the ground point under the pointer where it was.
        private void GlideZoom()
        {
            var height = controlledCamera.transform.position.y;
            if (targetHeight < 0f || Mathf.Abs(targetHeight - height) < 0.001f)
            {
                return;
            }

            var pointerBefore = ScreenPointToGround(zoomScreenPoint);
            var next = Mathf.Lerp(height, targetHeight, 1f - Mathf.Exp(-Time.unscaledDeltaTime / ZoomGlideTime));
            if (Mathf.Abs(targetHeight - next) < 0.005f)
            {
                next = targetHeight;
            }

            var center = ScreenPointToGround(new Vector3(controlledCamera.pixelWidth * 0.5f, controlledCamera.pixelHeight * 0.5f, 0f));
            SetView(center, next, PitchForHeight(next));
            controlledCamera.transform.position += pointerBefore - ScreenPointToGround(zoomScreenPoint);
        }

        private void SetView(Vector3 focus, float height, float pitch)
        {
            if (controlledCamera == null)
            {
                return;
            }

            currentPitch = pitch;
            focus.y = 0f;
            var rotation = Quaternion.Euler(currentPitch, 0f, 0f);
            controlledCamera.transform.rotation = rotation;
            controlledCamera.transform.position = focus - rotation * Vector3.forward * (height / Mathf.Sin(currentPitch * Mathf.Deg2Rad));
            UpdateOrthographicScale();
        }

        private void LateUpdate()
        {
            if (controlledCamera == null || input == null)
            {
                return;
            }

            controlledCamera.transform.position -= presentationOffset;
            presentationOffset = Vector3.zero;
            controlledCamera.fieldOfView = authoredFieldOfView;

            var state = input.Current;
            var forward = Vector3.ProjectOnPlane(controlledCamera.transform.forward, Vector3.up).normalized;
            var right = Vector3.ProjectOnPlane(controlledCamera.transform.right, Vector3.up).normalized;
            controlledCamera.transform.position += (right * state.Pan.x + forward * state.Pan.y) * (panSpeed * Time.unscaledDeltaTime);
            if (state.MousePanDelta.sqrMagnitude > 0.001f)
            {
                var currentPointer = UnityEngine.Input.mousePosition;
                var previousPointer = currentPointer - new Vector3(
                    state.MousePanDelta.x,
                    state.MousePanDelta.y,
                    0f);
                var currentGround = ScreenPointToGround(currentPointer);
                var previousGround = ScreenPointToGround(previousPointer);
                var dragMultiplier = mouseDragSensitivity / 3.35f;
                var zoomCompensation = dragReferenceHeight / Mathf.Max(dragReferenceHeight, controlledCamera.transform.position.y);
                controlledCamera.transform.position +=
                    (previousGround - currentGround) * (dragMultiplier * zoomCompensation);
            }

            ClampCameraPosition();

            Zoom(state.Zoom, UnityEngine.Input.mousePosition);
            GlideZoom();
            ClampCameraPosition();
            ApplyImpactFeedback();
            // Taken back off with the impact shake at the start of the next frame.
            var tremor = GroundTremor.Offset(controlledCamera.transform);
            presentationOffset += tremor;
            controlledCamera.transform.position += tremor;
            var zoomMul = GroundTremor.OrthoZoomMultiplier();
            if (zoomMul < 0.9999f)
            {
                if (controlledCamera.orthographic)
                {
                    controlledCamera.orthographicSize *= zoomMul;
                }
                else
                {
                    controlledCamera.fieldOfView *= zoomMul;
                }
            }
        }

        public void PlayMeteorImpact(Vector3 worldPosition, float impactRadius)
        {
            if (controlledCamera == null)
            {
                return;
            }

            var viewCenter = ScreenPointToGround(new Vector3(
                controlledCamera.pixelWidth * 0.5f,
                controlledCamera.pixelHeight * 0.5f,
                0f));
            var groundDistance = Vector2.Distance(
                new Vector2(viewCenter.x, viewCenter.z),
                new Vector2(worldPosition.x, worldPosition.z));
            var strength = 1f - Mathf.Clamp01(
                Mathf.Max(0f, groundDistance - impactRadius) / Mathf.Max(1f, impactRadius * 4f));
            impactFeedbackDuration = 0.34f;
            impactFeedbackRemaining = impactFeedbackDuration;
            impactShakeAmplitude = Mathf.Max(
                impactShakeAmplitude,
                Mathf.Lerp(0.05f, 0.48f, strength) *
                Mathf.Lerp(0.7f, 1.25f, controlledCamera.transform.position.y / Mathf.Max(1f, maxHeight)));
            impactZoomAmount = Mathf.Max(impactZoomAmount, authoredFieldOfView * 0.027f * strength);
            GroundTremor.Kick(worldPosition, Vector3.zero, Mathf.Lerp(0.25f, 0.72f, strength), 0.024f * strength);
        }

        private void ApplyImpactFeedback()
        {
            if (impactFeedbackRemaining <= 0f)
            {
                impactShakeAmplitude = 0f;
                impactZoomAmount = 0f;
                return;
            }

            impactFeedbackRemaining = Mathf.Max(0f, impactFeedbackRemaining - Time.unscaledDeltaTime);
            var progress = 1f - impactFeedbackRemaining / Mathf.Max(0.001f, impactFeedbackDuration);
            var envelope = (1f - progress) * (1f - Mathf.Exp(-progress * 28f));
            var phase = Time.unscaledTime * 67f;
            var right = controlledCamera.transform.right;
            var forward = Vector3.ProjectOnPlane(controlledCamera.transform.forward, Vector3.up).normalized;
            presentationOffset =
                right * Mathf.Sin(phase * 1.13f) * impactShakeAmplitude * envelope +
                forward * Mathf.Sin(phase * 1.71f + 1.2f) * impactShakeAmplitude * 0.72f * envelope;
            controlledCamera.transform.position += presentationOffset;

            var zoomEnvelope = Mathf.Sin(Mathf.Clamp01(progress) * Mathf.PI) * (1f - progress * 0.35f);
            controlledCamera.fieldOfView = authoredFieldOfView + impactZoomAmount * zoomEnvelope;
            if (controlledCamera.orthographic)
                controlledCamera.orthographicSize *= 1f + impactZoomAmount / Mathf.Max(1f, authoredFieldOfView) * zoomEnvelope;
        }

        private void ClampCameraPosition()
        {
            var position = controlledCamera.transform.position;
            position.y = Mathf.Clamp(position.y, minHeight, maxHeight);
            controlledCamera.transform.position = position;
            UpdateOrthographicScale();

            var focus = ScreenPointToGround(new Vector3(Screen.width * 0.5f, Screen.height * 0.5f, 0f));
            var clampedFocus = new Vector3(
                Mathf.Clamp(focus.x, minBounds.x, maxBounds.x),
                focus.y,
                Mathf.Clamp(focus.z, minBounds.y, maxBounds.y));
            controlledCamera.transform.position += clampedFocus - focus;
        }

        private void UpdateOrthographicScale()
        {
            if (controlledCamera == null || !controlledCamera.orthographic) return;
            // Retain each level's authored framing and height-based zoom controls,
            // while keeping the same character scale across the entire screen.
            controlledCamera.orthographicSize = controlledCamera.transform.position.y /
                Mathf.Sin(HordeReadableCameraPitch * Mathf.Deg2Rad) *
                Mathf.Tan(authoredFieldOfView * .5f * Mathf.Deg2Rad);
        }

        private Vector3 ScreenPointToGround(Vector3 screenPosition)
        {
            var ray = controlledCamera.ScreenPointToRay(screenPosition);
            var plane = new Plane(Vector3.up, Vector3.zero);
            return plane.Raycast(ray, out var enter) ? ray.GetPoint(enter) : Vector3.zero;
        }
    }
}
