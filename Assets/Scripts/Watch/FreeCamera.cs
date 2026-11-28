using UnityEngine;
using UnityEngine.InputSystem;

namespace Breakpoint.Watch
{
    // Watch-mode fly camera: mouse looks (cursor locked, Esc frees it), WASD move, Q/E down/up,
    // Shift faster, wheel changes speed. Unscaled time so it works when the sim is sped up or paused.
    public sealed class FreeCamera : MonoBehaviour
    {
        [SerializeField] float moveSpeed = 15f;
        [SerializeField] float fastMultiplier = 3f;
        [SerializeField] float lookSensitivity = 0.15f;

        float yaw, pitch;

        void Start()
        {
            var e = transform.eulerAngles;
            yaw = e.y;
            pitch = e.x > 180f ? e.x - 360f : e.x;
            if (Mouse.current != null) Cursor.lockState = CursorLockMode.Locked;
        }

        void LateUpdate()
        {
            var kb = Keyboard.current;
            var mouse = Mouse.current;
            if (kb == null || mouse == null) return; // headless / no devices

            // Esc frees the cursor, a click grabs it again.
            if (kb.escapeKey.wasPressedThisFrame) Cursor.lockState = CursorLockMode.None;
            else if (mouse.leftButton.wasPressedThisFrame) Cursor.lockState = CursorLockMode.Locked;

            if (Cursor.lockState == CursorLockMode.Locked)
            {
                Vector2 d = mouse.delta.ReadValue() * lookSensitivity;
                yaw += d.x;
                pitch = Mathf.Clamp(pitch - d.y, -89f, 89f);
                transform.rotation = Quaternion.Euler(pitch, yaw, 0f);
            }

            float scroll = mouse.scroll.ReadValue().y;
            if (scroll != 0f) moveSpeed = Mathf.Clamp(moveSpeed * (scroll > 0f ? 1.2f : 1f / 1.2f), 1f, 200f);

            Vector3 dir = Vector3.zero;
            if (kb.wKey.isPressed || kb.upArrowKey.isPressed) dir += transform.forward;
            if (kb.sKey.isPressed || kb.downArrowKey.isPressed) dir -= transform.forward;
            if (kb.dKey.isPressed || kb.rightArrowKey.isPressed) dir += transform.right;
            if (kb.aKey.isPressed || kb.leftArrowKey.isPressed) dir -= transform.right;
            if (kb.eKey.isPressed) dir += Vector3.up;
            if (kb.qKey.isPressed) dir -= Vector3.up;

            float speed = moveSpeed * (kb.shiftKey.isPressed ? fastMultiplier : 1f);
            transform.position += dir.normalized * speed * Time.unscaledDeltaTime;
        }
    }
}
