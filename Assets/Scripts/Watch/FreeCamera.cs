using UnityEngine;
using UnityEngine.InputSystem;

namespace Breakpoint.Watch
{
    /// <summary>
    /// Bot maçlarını izlerken arenada serbestçe uçmayı sağlayan seyirci kamerası: fareyle bakış, WASD/oklarla hareket, Q/E ile alçalıp yükselme ve tekerlekle hız ayarı sunar.
    /// Simülasyon hızlandırılsa veya duraklatılsa bile kameranın akıcı kalması için Time.unscaledDeltaTime kullanır.
    /// </summary>
    // Watch-mode fly camera: mouse looks (cursor locked, Esc frees it), WASD move, Q/E down/up,
    // Ctrl faster, wheel changes speed. Unscaled time so it works when the sim is sped up or paused.
    public sealed class FreeCamera : MonoBehaviour
    {
        /// <summary>Kameranın temel uçuş hızı (metre/saniye); fare tekerleğiyle 1 ile 200 arasında değiştirilebilir.</summary>
        [SerializeField] float moveSpeed = 15f;
        /// <summary>Ctrl tuşuna basılı tutulduğunda temel uçuş hızının kaç katına çıkacağını belirler.</summary>
        [SerializeField] float fastMultiplier = 3f;
        /// <summary>Fare hareketinin kamera dönüş açısına ne kadar yansıyacağını belirleyen hassasiyet çarpanı.</summary>
        [SerializeField] float lookSensitivity = 0.07f;

        /// <summary>Kameranın yatay (yaw) ve dikey (pitch) bakış açılarını derece cinsinden saklar.</summary>
        float yaw, pitch;

        /// <summary>Kameranın sahnedeki ilk dönüşünden yaw ve pitch açılarını okur; fare bağlıysa imleci ekrana kilitler.</summary>
        void Start()
        {
            var e = transform.eulerAngles;
            yaw = e.y;
            pitch = e.x > 180f ? e.x - 360f : e.x;
            if (Mouse.current != null) Cursor.lockState = CursorLockMode.Locked;
        }

        /// <summary>Klavye ve fare girişlerini okuyarak imleç kilidini yönetir, bakış açısını (-89 ile 89 derece arasında) günceller ve kamerayı ölçeklenmemiş zamanla hareket ettirir.</summary>
        void LateUpdate()
        {
            var kb = Keyboard.current;
            var mouse = Mouse.current;
            if (kb == null || mouse == null) return; // headless / no devices

            // Esc frees the cursor, a click grabs it again.
            bool typing = DevPanel.TypingInUI;
            if (!typing && kb.escapeKey.wasPressedThisFrame) Cursor.lockState = CursorLockMode.None;
            else if (mouse.leftButton.wasPressedThisFrame && !DevPanel.PointerOverPanel && !DevPanel.ShiftHeld(kb))
                Cursor.lockState = CursorLockMode.Locked;

            if (Cursor.lockState == CursorLockMode.Locked)
            {
                Vector2 d = mouse.delta.ReadValue() * lookSensitivity;
                yaw += d.x;
                pitch = Mathf.Clamp(pitch - d.y, -89f, 89f);
                transform.rotation = Quaternion.Euler(pitch, yaw, 0f);
            }

            float scroll = mouse.scroll.ReadValue().y;
            if (scroll != 0f) moveSpeed = Mathf.Clamp(moveSpeed * (scroll > 0f ? 1.2f : 1f / 1.2f), 1f, 200f);

            if (typing) return;
            bool arrows = !DevPanel.ArrowsScrub; // duraklatılmışken ← → geri sarar

            Vector3 dir = Vector3.zero;
            if (kb.wKey.isPressed || kb.upArrowKey.isPressed) dir += transform.forward;
            if (kb.sKey.isPressed || kb.downArrowKey.isPressed) dir -= transform.forward;
            if (kb.dKey.isPressed || arrows && kb.rightArrowKey.isPressed) dir += transform.right;
            if (kb.aKey.isPressed || arrows && kb.leftArrowKey.isPressed) dir -= transform.right;
            if (kb.eKey.isPressed) dir += Vector3.up;
            if (kb.qKey.isPressed) dir -= Vector3.up;

            float speed = moveSpeed * (kb.leftCtrlKey.isPressed || kb.rightCtrlKey.isPressed ? fastMultiplier : 1f);
            transform.position += dir.normalized * speed * Time.unscaledDeltaTime;
        }
    }
}
