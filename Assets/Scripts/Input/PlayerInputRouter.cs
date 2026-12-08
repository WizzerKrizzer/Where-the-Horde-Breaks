using System.Collections.Generic;
using UnityEngine;

namespace TowerDefense.Input
{
    public sealed class PlayerInputRouter : MonoBehaviour
    {
        private readonly List<RectTransform> blockingUiRects = new();
        private Camera targetCamera;
        private int selectedTowerIndex;
        private Vector2 previousMousePosition;
        private bool mousePanActive;

        public GameInputState Current { get; private set; }
        public bool GameplayInputBlocked { get; set; }

        // While a text field has the keyboard (the DEV panel's currency amount), keys type into it
        // and do not select towers, start or restart the level (user, 2026-12-01).
        public static bool TypingInField
        {
            get
            {
                var selected = UnityEngine.EventSystems.EventSystem.current != null
                    ? UnityEngine.EventSystems.EventSystem.current.currentSelectedGameObject
                    : null;
                var field = selected != null ? selected.GetComponent<UnityEngine.UI.InputField>() : null;
                return field != null && field.isFocused;
            }
        }

        public void Initialize(Camera camera)
        {
            targetCamera = camera;
        }

        public void RegisterBlockingUiRect(RectTransform rectTransform)
        {
            if (rectTransform != null && !blockingUiRects.Contains(rectTransform))
            {
                blockingUiRects.Add(rectTransform);
            }
        }

        private void Update()
        {
            if (GameplayInputBlocked)
            {
                mousePanActive = false;
                Current = new GameInputState
                {
                    SelectedTowerIndex = selectedTowerIndex,
                    PointerWorld = PointerToWorld()
                };
                return;
            }

            var pointerOverUi = IsPointerOverBlockingUi();
            var pan = new Vector2(UnityEngine.Input.GetAxisRaw("Horizontal"), UnityEngine.Input.GetAxisRaw("Vertical"));
            var mousePanDelta = Vector2.zero;
            if (!pointerOverUi && UnityEngine.Input.GetMouseButton(1))
            {
                var mousePosition = (Vector2)UnityEngine.Input.mousePosition;
                if (mousePanActive)
                {
                    mousePanDelta = mousePosition - previousMousePosition;
                }

                previousMousePosition = mousePosition;
                mousePanActive = true;
            }
            else
            {
                mousePanActive = false;
            }

            var typing = TypingInField;
            if (!typing)
            {
                UpdateTowerHotkeySelection();
            }

            var leftClick = UnityEngine.Input.GetMouseButtonDown(0) && !pointerOverUi;
            Current = new GameInputState
            {
                Pan = pan,
                MousePanDelta = mousePanDelta,
                Zoom = pointerOverUi ? 0f : UnityEngine.Input.mouseScrollDelta.y,
                FireActive = leftClick,
                FireHeld = UnityEngine.Input.GetMouseButton(0) && !pointerOverUi,
                FireReleased = UnityEngine.Input.GetMouseButtonUp(0),
                PlaceTower = leftClick,
                RemoveTower = !typing && UnityEngine.Input.GetKeyDown(KeyCode.Delete),
                RemoveAllTowers = !typing && UnityEngine.Input.GetKeyDown(KeyCode.Backspace),
                StartLevel = !typing && (UnityEngine.Input.GetKeyDown(KeyCode.Space) || UnityEngine.Input.GetKeyDown(KeyCode.Return)),
                RestartLevel = !typing && UnityEngine.Input.GetKeyDown(KeyCode.R),
                SelectedTowerIndex = selectedTowerIndex,
                PointerWorld = PointerToWorld()
            };
        }

        private Vector3 PointerToWorld()
        {
            if (targetCamera == null)
            {
                return Vector3.zero;
            }

            var ray = targetCamera.ScreenPointToRay(UnityEngine.Input.mousePosition);
            var plane = new Plane(Vector3.up, Vector3.zero);
            return plane.Raycast(ray, out var enter) ? ray.GetPoint(enter) : Vector3.zero;
        }

        private void UpdateTowerHotkeySelection()
        {
            if (UnityEngine.Input.GetKeyDown(KeyCode.Alpha1) || UnityEngine.Input.GetKeyDown(KeyCode.Keypad1))
            {
                selectedTowerIndex = 0;
            }
            else if (UnityEngine.Input.GetKeyDown(KeyCode.Alpha2) || UnityEngine.Input.GetKeyDown(KeyCode.Keypad2))
            {
                selectedTowerIndex = 1;
            }
            else if (UnityEngine.Input.GetKeyDown(KeyCode.Alpha3) || UnityEngine.Input.GetKeyDown(KeyCode.Keypad3))
            {
                selectedTowerIndex = 2;
            }
            else if (UnityEngine.Input.GetKeyDown(KeyCode.Alpha4) || UnityEngine.Input.GetKeyDown(KeyCode.Keypad4))
            {
                selectedTowerIndex = 3;
            }
            else if (UnityEngine.Input.GetKeyDown(KeyCode.Alpha5) || UnityEngine.Input.GetKeyDown(KeyCode.Keypad5))
            {
                selectedTowerIndex = 4;
            }
            else if (UnityEngine.Input.GetKeyDown(KeyCode.Alpha6) || UnityEngine.Input.GetKeyDown(KeyCode.Keypad6))
            {
                selectedTowerIndex = 5;
            }
            else if (UnityEngine.Input.GetKeyDown(KeyCode.Alpha7) || UnityEngine.Input.GetKeyDown(KeyCode.Keypad7))
            {
                selectedTowerIndex = 6;
            }
            else if (UnityEngine.Input.GetKeyDown(KeyCode.Alpha8) || UnityEngine.Input.GetKeyDown(KeyCode.Keypad8))
            {
                selectedTowerIndex = 7;
            }
            else if (UnityEngine.Input.GetKeyDown(KeyCode.Alpha9) || UnityEngine.Input.GetKeyDown(KeyCode.Keypad9))
            {
                selectedTowerIndex = 8;
            }
        }

        public bool IsPointerOverBlockingUi()
        {
            var mousePosition = UnityEngine.Input.mousePosition;
            for (var i = blockingUiRects.Count - 1; i >= 0; i--)
            {
                var rect = blockingUiRects[i];
                if (rect == null)
                {
                    blockingUiRects.RemoveAt(i);
                    continue;
                }

                if (rect.gameObject.activeInHierarchy && RectTransformUtility.RectangleContainsScreenPoint(rect, mousePosition))
                {
                    return true;
                }
            }

            return false;
        }
    }
}
