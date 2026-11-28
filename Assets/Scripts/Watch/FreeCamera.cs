using UnityEngine;
using UnityEngine.InputSystem;

namespace Breakpoint.Watch
{
    // Watch-mode camera: WASD/arrows pan, middle-drag pan, wheel zoom, Q/E rotate, Shift = faster.
    // Uses unscaled time so it keeps working when the simulation is sped up or paused.
    public sealed class FreeCamera : MonoBehaviour
    {
        [SerializeField] float panSpeed = 25f;
        [SerializeField] float fastMultiplier = 3f;
        [SerializeField] float zoomStep = 4f;
        [SerializeField] float minHeight = 6f;
        [SerializeField] float maxHeight = 90f;
        [SerializeField] float rotateSpeed = 90f;
        [SerializeField] float dragSpeed = 0.05f;
        [SerializeField] Vector2 boundsMin = Vector2.zero;
        [SerializeField] Vector2 boundsMax = new Vector2(48f, 48f);

        void LateUpdate()
        {
            var kb = Keyboard.current;
            var mouse = Mouse.current;
            if (kb == null || mouse == null) return; // headless / no devices
            float dt = Time.unscaledDeltaTime;
            float speed = panSpeed * (kb.shiftKey.isPressed ? fastMultiplier : 1f) * (transform.position.y / 40f);

            Vector3 fwd = Vector3.ProjectOnPlane(transform.forward, Vector3.up).normalized;
            Vector3 right = Vector3.ProjectOnPlane(transform.right, Vector3.up).normalized;
            Vector2 move = Vector2.zero;
            if (kb.wKey.isPressed || kb.upArrowKey.isPressed) move.y += 1;
            if (kb.sKey.isPressed || kb.downArrowKey.isPressed) move.y -= 1;
            if (kb.dKey.isPressed || kb.rightArrowKey.isPressed) move.x += 1;
            if (kb.aKey.isPressed || kb.leftArrowKey.isPressed) move.x -= 1;
            Vector3 delta = (fwd * move.y + right * move.x) * speed * dt;
            if (mouse.middleButton.isPressed)
            {
                Vector2 d = mouse.delta.ReadValue();
                delta -= (right * d.x + fwd * d.y) * dragSpeed * (transform.position.y / 40f);
            }
            transform.position += delta;

            float scroll = mouse.scroll.ReadValue().y;
            if (scroll != 0f)
            {
                Vector3 p = transform.position + transform.forward * Mathf.Sign(scroll) * zoomStep;
                if (p.y >= minHeight && p.y <= maxHeight) transform.position = p;
            }

            float rot = (kb.eKey.isPressed ? 1f : 0f) - (kb.qKey.isPressed ? 1f : 0f);
            if (rot != 0f) transform.RotateAround(Focus(), Vector3.up, rot * rotateSpeed * dt);

            // Keep the point we look at inside the arena.
            Vector3 f = Focus();
            Vector3 clamped = new Vector3(Mathf.Clamp(f.x, boundsMin.x, boundsMax.x), 0f, Mathf.Clamp(f.z, boundsMin.y, boundsMax.y));
            transform.position += clamped - f;
        }

        // Where the camera's view centre hits the ground.
        Vector3 Focus()
        {
            Vector3 p = transform.position, d = transform.forward;
            if (d.y > -0.01f) return new Vector3(p.x, 0f, p.z);
            return p + d * (p.y / -d.y);
        }
    }
}
