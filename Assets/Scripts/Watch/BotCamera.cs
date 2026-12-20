using Breakpoint.Game;
using UnityEngine;
using UnityEngine.InputSystem;

namespace Breakpoint.Watch
{
    /// <summary>
    /// Serbest uçuş ve bot izleme arasında geçiş yapar.
    /// V kamera modunu değiştirir, Tab sıradaki bota geçer, Esc veya sağ tık serbest kameraya döner.
    /// </summary>
    [RequireComponent(typeof(FreeCamera), typeof(Camera))]
    public sealed class BotCamera : MonoBehaviour
    {
        /// <summary>İzlenen botun kendi gövdesinin taşındığı katman; kamera bu katmanı çizmez, böylece gövde görüşü kapatmaz.</summary>
        const int HiddenLayer = 31;

        /// <summary>Şu an izlenen bot; serbest kamerada null.</summary>
        public Character Watched { get; private set; }
        UtilityBrain watchedBrain;

        public bool ThirdPerson { get; private set; } = true;

        /// <summary>Bot izlenirken kapatılan serbest uçuş kamerası.</summary>
        FreeCamera free;
        /// <summary>Tıklanan noktaya ışın atmak ve gövde katmanını gizlemek için kullanılan kamera.</summary>
        Camera cam;
        /// <summary>Botları bulmak ve sıradaki bota geçmek için maçın karakter listesi.</summary>
        MatchManager match;
        /// <summary>Bota geçmeden önceki serbest kamera konumu; geri dönünce buraya konur.</summary>
        Vector3 freePos;
        /// <summary>Bota geçmeden önceki serbest kamera yönü.</summary>
        Quaternion freeRot;
        /// <summary>Gizlenen gövde parçaları ve eski katmanları; izleme bitince geri verilir.</summary>
        Renderer[] hidden;
        int[] hiddenLayers;

        void Awake()
        {
            free = GetComponent<FreeCamera>();
            cam = GetComponent<Camera>();
            cam.cullingMask &= ~(1 << HiddenLayer);
        }

        MatchRecorder recorder;

        void Start()
        {
            match = FindAnyObjectByType<MatchManager>();
            recorder = GetComponent<MatchRecorder>(); // DevPanel.Awake ekler
        }

        /// <summary>Serbest kamerada bot seçimini ve izleme sırasında kullanılan kısayolları işler.</summary>
        void Update()
        {
            var kb = Keyboard.current;
            var mouse = Mouse.current;
            if (kb == null || mouse == null) return;

            if (DevPanel.TypingInUI && Watched != null)
            {
                if (mouse.rightButton.wasPressedThisFrame) StopWatching();
                return;
            }

            if (Watched != null)
            {
                if (kb.escapeKey.wasPressedThisFrame || mouse.rightButton.wasPressedThisFrame) StopWatching();
                else if (kb.tabKey.wasPressedThisFrame) WatchNext();
                else if (kb.vKey.wasPressedThisFrame) ToggleViewMode();
                return;
            }

            if (!mouse.leftButton.wasPressedThisFrame || DevPanel.PointerOverPanel) return;
            // Locked cursor aims with the screen centre, a free cursor with the mouse.
            Vector2 p = Cursor.lockState == CursorLockMode.Locked
                ? new Vector2(Screen.width * 0.5f, Screen.height * 0.5f)
                : mouse.position.ReadValue();
            if (Physics.Raycast(cam.ScreenPointToRay(p), out var hit, 500f, ~0, QueryTriggerInteraction.Ignore))
            {
                var c = hit.collider.GetComponentInParent<Character>();
                if (c == null) return;
                if (DevPanel.ShiftHeld(kb)) DevPanel.ToggleInspect(c);
                else Watch(c);
            }
        }

        /// <summary>Botun hareketi tamamlandıktan sonra kamerayı seçili moda göre konumlandırır.</summary>
        void LateUpdate()
        {
            if (Watched == null) return;

            Transform bot = Watched.transform;
            Vector3 eye = Watched.Eye;
            if (!ThirdPerson)
            {
                BotAim aim = watchedBrain != null ? watchedBrain.Context?.Aim : null;
                var past = recorder != null ? recorder.PastRow(Watched) : null;
                Quaternion rot = past != null ? Quaternion.Euler(-past.ViewPitch, past.ViewYaw, 0f)
                    : aim != null ? Quaternion.Euler(-aim.ViewPitch, aim.ViewYaw, 0f)
                    : bot.rotation;
                transform.SetPositionAndRotation(eye, rot);
                return;
            }

            Vector3 forward = bot.forward;
            Vector3 pivot = eye + Vector3.up * 0.25f + bot.right * 0.55f;
            Vector3 direction = -forward;
            const float distance = 3.4f;
            float nearestObstacle = float.PositiveInfinity;
            foreach (var hit in Physics.SphereCastAll(pivot, 0.2f, direction, distance, ~0, QueryTriggerInteraction.Ignore))
            {
                if (hit.collider.transform.IsChildOf(bot)) continue;
                nearestObstacle = Mathf.Min(nearestObstacle, hit.distance);
            }

            float cameraDistance = float.IsPositiveInfinity(nearestObstacle)
                ? distance
                : Mathf.Max(0.4f, nearestObstacle - 0.15f);
            Vector3 position = pivot + direction * cameraDistance;
            Vector3 lookTarget = eye + forward * 25f;
            transform.SetPositionAndRotation(position, Quaternion.LookRotation(lookTarget - position));
        }

        /// <summary>Verilen botu izlemeye başlar ve panel için imleci serbest bırakır.</summary>
        public void Watch(Character c)
        {
            if (c == null) return;
            if (Watched == null)
            {
                freePos = transform.position;
                freeRot = transform.rotation;
            }
            Unhide();

            Watched = c;
            watchedBrain = c.GetComponent<UtilityBrain>();
            free.enabled = false;
            Cursor.lockState = CursorLockMode.None;
            if (!ThirdPerson) HideWatchedRenderers();
        }

        public void SetThirdPerson(bool thirdPerson)
        {
            if (ThirdPerson == thirdPerson) return;
            ThirdPerson = thirdPerson;
            if (ThirdPerson) Unhide();
            else if (Watched != null) HideWatchedRenderers();
        }

        public void ToggleViewMode() => SetThirdPerson(!ThirdPerson);

        void HideWatchedRenderers()
        {
            // Includes the shot tracer: drawn from the eye it would fill the screen as a wedge.
            hidden = Watched.GetComponentsInChildren<Renderer>(true);
            hiddenLayers = new int[hidden.Length];
            for (int i = 0; i < hidden.Length; i++)
                hiddenLayers[i] = hidden[i].gameObject.layer;
            foreach (var renderer in hidden)
                renderer.gameObject.layer = HiddenLayer;
        }

        /// <summary>Maç listesinde izlenen bottan sonraki bota geçer.</summary>
        public void WatchNext()
        {
            if (match == null || match.Characters.Count == 0) return;
            int i = match.Characters.IndexOf(Watched);
            Watch(match.Characters[(i + 1) % match.Characters.Count]);
        }

        /// <summary>Serbest kameraya, bota geçmeden önceki konuma döner.</summary>
        public void StopWatching()
        {
            if (Watched == null) return;
            Unhide();
            Watched = null;
            watchedBrain = null;
            transform.SetPositionAndRotation(freePos, freeRot);
            free.enabled = true;
        }

        /// <summary>İzlenen botun gövdesini eski katmanına geri koyar.</summary>
        void Unhide()
        {
            if (hidden == null) return;
            for (int i = 0; i < hidden.Length; i++)
                if (hidden[i] != null) hidden[i].gameObject.layer = hiddenLayers[i];
            hidden = null;
        }
    }
}
