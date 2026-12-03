using Breakpoint.Game;
using UnityEngine;
using UnityEngine.InputSystem;

namespace Breakpoint.Watch
{
    /// <summary>
    /// İzleme kamerasını serbest uçuş ile bir botun kendi gözü (birinci şahıs) arasında geçirir.
    /// Bota tıklayınca kamera botun göz hizasına oturur ve botun baktığı yöne bakar; Esc ya da sağ tık serbest kameraya döner, Tab sıradaki bota geçer.
    /// </summary>
    [RequireComponent(typeof(FreeCamera), typeof(Camera))]
    public sealed class BotCamera : MonoBehaviour
    {
        /// <summary>İzlenen botun kendi gövdesinin taşındığı katman; kamera bu katmanı çizmez, böylece gövde görüşü kapatmaz.</summary>
        const int HiddenLayer = 31;

        /// <summary>Şu an gözünden bakılan bot; serbest kamerada null.</summary>
        public Character Watched { get; private set; }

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

        void Start() => match = FindFirstObjectByType<MatchManager>();

        /// <summary>Serbest kamerada tıklanan botu seçer; izlerken Esc/sağ tık ile çıkar, Tab ile sıradaki bota geçer.</summary>
        void Update()
        {
            var kb = Keyboard.current;
            var mouse = Mouse.current;
            if (kb == null || mouse == null) return;

            if (Watched != null)
            {
                if (kb.escapeKey.wasPressedThisFrame || mouse.rightButton.wasPressedThisFrame) StopWatching();
                else if (kb.tabKey.wasPressedThisFrame) WatchNext();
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
                if (c != null) Watch(c);
            }
        }

        /// <summary>Kamerayı izlenen botun gözüne ve baktığı yöne oturtur; botlar Update'te hareket ettiği için LateUpdate'te yapılır.</summary>
        void LateUpdate()
        {
            if (Watched != null) transform.SetPositionAndRotation(Watched.Eye, Watched.transform.rotation);
        }

        /// <summary>Verilen botun gözünden bakmaya başlar; panel kullanılabilsin diye imleci serbest bırakır.</summary>
        public void Watch(Character c)
        {
            if (c == null) return;
            if (Watched == null)
            {
                freePos = transform.position;
                freeRot = transform.rotation;
            }
            else Unhide();

            Watched = c;
            free.enabled = false;
            Cursor.lockState = CursorLockMode.None;

            // Includes the shot tracer: drawn from the eye it would fill the screen as a wedge.
            hidden = c.GetComponentsInChildren<Renderer>();
            hiddenLayers = new int[hidden.Length];
            for (int i = 0; i < hidden.Length; i++)
            {
                hiddenLayers[i] = hidden[i].gameObject.layer;
                hidden[i].gameObject.layer = HiddenLayer;
            }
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
