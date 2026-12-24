#if UNITY_EDITOR
using System;
using System.Globalization;
using System.IO;
using UnityEditor;
using UnityEditor.SceneManagement;
using UnityEngine;
using UnityEngine.InputSystem;

namespace Breakpoint.Game
{
    /// <summary>
    /// Tepme poligonu: insan oyuncu botlarla aynı geri tepmeyle hedefe ateş eder,
    /// her kare Logs/recoil altına yazılır; bot nişanı bu veriye göre ayarlanır.
    /// </summary>
    public sealed class RecoilRange : MonoBehaviour
    {
        static readonly float[] Distances = { 10f, 20f, 30f };
        const float AimHeight = 1.1f; // the chest, where a mid-skill bot aims

        const float SwingPerShot = 0.45f; // as BotAim
        const float Punch = 0.35f, PunchFade = 18f, Smoothing = 28f;

        const float FlashSeconds = 0.05f;
        static readonly Vector3 GunHome = new Vector3(0.22f, -0.21f, 0.55f);

        // screen effects, each switchable to feel its share
        bool punchOn = true, gunOn = true;
        float gunKick, flashUntil;
        Transform gun, flash;

        GameSettings settings;
        Transform view, target;
        StreamWriter log;
        readonly System.Random rng = new System.Random();
        float yaw, pitch, kickUp, kickSide, climbed, viewUp, viewSide, punch, bloom, nextFire, lastFire = -10f, sensitivity = 0.08f;
        int distance, shots, hits, heads, spray;
        string path;

        [MenuItem("Breakpoint/Tepme Poligonu")]
        static void Open()
        {
            if (EditorApplication.isPlaying || !EditorSceneManager.SaveCurrentModifiedScenesIfUserWantsTo()) return;
            EditorSceneManager.NewScene(NewSceneSetup.EmptyScene);
            new GameObject("Tepme Poligonu").AddComponent<RecoilRange>();
            EditorApplication.EnterPlaymode();
        }

        void Start()
        {
            settings = AssetDatabase.LoadAssetAtPath<GameSettings>("Assets/Data/GameSettings.asset");

            Camera eye = new GameObject("Kamera", typeof(Camera)).GetComponent<Camera>();
            eye.nearClipPlane = 0.05f;
            eye.fieldOfView = 60f;
            view = eye.transform;
            view.position = Vector3.up * Character.EyeHeight;
            var sun = new GameObject("Işık").AddComponent<Light>();
            sun.type = LightType.Directional;
            sun.transform.rotation = Quaternion.Euler(50f, -30f, 0f);

            Box(null, new Vector3(0, -0.5f, 25), new Vector3(30, 1, 60), new Color(0.55f, 0.57f, 0.6f));
            Box(null, new Vector3(0, 5, 45), new Vector3(30, 10, 1), new Color(0.3f, 0.32f, 0.36f));
            target = new GameObject("Hedef").transform;
            // same zones as Character.ZoneAt: legs, torso, head
            Box(target, new Vector3(0, 0.325f, 0), new Vector3(0.4f, 0.65f, 0.25f), new Color(0.6f, 0.35f, 0.2f));
            Box(target, new Vector3(0, 0.975f, 0), new Vector3(0.46f, 0.65f, 0.3f), new Color(0.9f, 0.55f, 0.15f));
            Box(target, new Vector3(0, 1.5f, 0), new Vector3(0.4f, 0.4f, 0.3f), new Color(0.95f, 0.85f, 0.3f));
            SetDistance(0);
            BuildGun();
        }

        void BuildGun()
        {
            gun = new GameObject("Silah").transform;
            gun.SetParent(view, false);
            gun.localPosition = GunHome;
            float tip = 0.4f;
            GameObject prefab = Resources.Load<GameObject>("Winter/staff");
            if (prefab != null)
            {
                Transform staff = Instantiate(prefab, gun).transform;
                staff.localPosition = Vector3.zero;
                staff.localScale = Vector3.Scale(staff.localScale, new Vector3(0.28f, 0.28f, 0.47f)); // BotWinterVisual proportions, sized for first person
                foreach (var renderer in staff.GetComponentsInChildren<Renderer>())
                    tip = Mathf.Max(tip, view.InverseTransformPoint(renderer.bounds.max).z - GunHome.z);
            }

            flash = new GameObject("Parlama").transform;
            flash.SetParent(gun, false);
            flash.localPosition = new Vector3(0, 0, tip);
            var ice = new Color(0.65f, 0.9f, 1f);
            for (int i = 0; i < 3; i++)
            {
                GameObject shard = Box(flash, Vector3.zero, new Vector3(0.14f, 0.012f, 0.012f), ice);
                shard.transform.localRotation = Quaternion.Euler(0, 0, i * 60f);
                Destroy(shard.GetComponent<Collider>());
                shard.GetComponent<Renderer>().material.shader = Shader.Find("Universal Render Pipeline/Unlit");
            }
            var glow = flash.gameObject.AddComponent<Light>();
            glow.color = ice;
            glow.range = 3f;
            glow.intensity = 4f;
            flash.gameObject.SetActive(false);
        }

        void ToggleRecording()
        {
            if (log != null)
            {
                log.Dispose();
                log = null;
                Debug.Log($"[Tepme] kayıt: {path}");
                return;
            }
            Directory.CreateDirectory("Logs/recoil");
            path = $"Logs/recoil/recoil_{DateTime.Now:yyyyMMdd_HHmmss}.csv";
            log = new StreamWriter(path);
            log.WriteLine("t,dt,firing,shot,dist,mouseYaw,mousePitch,aimYaw,aimPitch,targetPitch,kickUp,kickSide,shotYaw,shotPitch,hit");
            shots = hits = heads = 0;
        }

        static GameObject Box(Transform parent, Vector3 position, Vector3 size, Color color)
        {
            GameObject box = GameObject.CreatePrimitive(PrimitiveType.Cube);
            box.transform.SetParent(parent, false);
            box.transform.localPosition = position;
            box.transform.localScale = size;
            box.GetComponent<Renderer>().material.color = color;
            return box;
        }

        void SetDistance(int index)
        {
            distance = index;
            target.position = new Vector3(0, 0, Distances[index]);
            Physics.SyncTransforms();
            shots = hits = heads = 0;
        }

        void Update()
        {
            Mouse mouse = Mouse.current;
            Keyboard keys = Keyboard.current;
            if (mouse == null || keys == null) return;
            if (keys.escapeKey.wasPressedThisFrame) Cursor.lockState = CursorLockMode.None;
            bool locked = Cursor.lockState == CursorLockMode.Locked;
            if (!locked)
            {
                if (mouse.leftButton.wasPressedThisFrame) Cursor.lockState = CursorLockMode.Locked;
                return;
            }
            if (keys.rKey.wasPressedThisFrame) ToggleRecording();
            if (keys.zKey.wasPressedThisFrame) punchOn = !punchOn;
            if (keys.vKey.wasPressedThisFrame) gun.gameObject.SetActive(gunOn = !gunOn);
            if (keys.digit1Key.wasPressedThisFrame) SetDistance(0);
            if (keys.digit2Key.wasPressedThisFrame) SetDistance(1);
            if (keys.digit3Key.wasPressedThisFrame) SetDistance(2);
            if (keys.minusKey.wasPressedThisFrame) sensitivity *= 0.85f;
            if (keys.equalsKey.wasPressedThisFrame) sensitivity *= 1.18f;

            float now = Time.time, dt = Time.deltaTime;
            Vector2 delta = mouse.delta.ReadValue() * sensitivity;
            yaw += delta.x;
            // pulling down eats the recoil instead of the aim, so releasing does not drop below where you started
            float eaten = delta.y < 0f ? Mathf.Min(-delta.y, kickUp) : 0f;
            kickUp -= eaten;
            pitch = Mathf.Clamp(pitch + delta.y + eaten, -80f, 80f);

            if (now - lastFire > settings.fireInterval * 1.2f)
            {
                float back = settings.recoilRecovery * dt;
                kickUp = Mathf.MoveTowards(kickUp, 0f, back);
                kickSide = Mathf.MoveTowards(kickSide, 0f, back);
                climbed = Mathf.MoveTowards(climbed, 0f, back);
                bloom = Mathf.MoveTowards(bloom, 0f, back);
                if (climbed == 0f) spray = 0;
            }

            bool firing = mouse.leftButton.isPressed, shot = false;
            float shotYaw = 0f, shotPitch = 0f;
            string hit = "";
            if (firing && now >= nextFire)
            {
                shot = true;
                shots++;
                nextFire = now + settings.fireInterval;
                lastFire = now;
                shotYaw = yaw + viewSide + Gaussian() * bloom;
                shotPitch = pitch + viewUp + punch + Gaussian() * bloom;
                hit = Shoot(shotYaw, shotPitch);
                spray++;
                float rise = Mathf.Min((spray <= settings.recoilClimbShots ? settings.recoilPitch : settings.recoilLatePitch) * Noise(0.15f), settings.recoilMaxClimb - climbed);
                climbed += rise;
                kickUp += rise;
                kickSide = spray <= settings.recoilClimbShots
                    ? kickSide + (Noise(1f) - 1f) * 0.1f
                    : settings.recoilYaw * Mathf.Sin((spray - settings.recoilClimbShots) * SwingPerShot);
                if (punchOn) punch += Punch;
                gunKick = 1f;
                flashUntil = now + FlashSeconds;
                flash.localRotation = Quaternion.Euler(0, 0, (float)rng.NextDouble() * 360f);
                bloom = Mathf.Min(settings.spreadMax, bloom + settings.spreadPerShot);
            }
            // the kick is spread over a few frames; the punch keeps the screen alive after the climb stops
            float blend = 1f - Mathf.Exp(-Smoothing * dt);
            viewUp = Mathf.Lerp(viewUp, kickUp, blend);
            viewSide = Mathf.Lerp(viewSide, kickSide, blend);
            punch *= Mathf.Exp(-PunchFade * dt);
            gunKick *= Mathf.Exp(-14f * dt);
            view.rotation = Quaternion.Euler(-(pitch + viewUp + punch), yaw + viewSide, 0f);
            gun.localPosition = GunHome + new Vector3(0, 0.008f, -0.07f) * gunKick;
            gun.localRotation = Quaternion.Euler(-6f * gunKick, 0, 0);
            flash.gameObject.SetActive(now < flashUntil);

            float targetPitch = Mathf.Atan2(AimHeight - Character.EyeHeight, Distances[distance]) * Mathf.Rad2Deg;
            log?.WriteLine(string.Join(",", N(now), N(dt), firing ? "1" : "0", shot ? "1" : "0", N(Distances[distance]),
                N(delta.x), N(delta.y), N(yaw), N(pitch), N(targetPitch), N(viewUp), N(viewSide), N(shotYaw), N(shotPitch), hit));
        }

        string Shoot(float shotYaw, float shotPitch)
        {
            Vector3 direction = Quaternion.Euler(-shotPitch, shotYaw, 0f) * Vector3.forward;
            if (!Physics.Raycast(view.position, direction, out RaycastHit info, settings.range)) return "miss";
            bool onTarget = info.transform.parent == target;
            GameObject mark = Box(null, info.point, Vector3.one * 0.06f, onTarget ? Color.red : Color.black);
            Destroy(mark.GetComponent<Collider>());
            Destroy(mark, 4f);
            if (!onTarget) return "miss";
            hits++;
            if (info.point.y < 1.3f) return info.point.y < 0.65f ? "leg" : "torso";
            heads++;
            return "head";
        }

        static string On(bool value) => value ? "açık" : "kapalı";

        static string N(float value) => value.ToString("0.####", CultureInfo.InvariantCulture);

        float Noise(float spread) => 1f + (float)(rng.NextDouble() * 2 - 1) * spread;

        float Gaussian()
        {
            double u1 = 1.0 - rng.NextDouble(), u2 = rng.NextDouble();
            return (float)(Math.Sqrt(-2.0 * Math.Log(u1)) * Math.Cos(2.0 * Math.PI * u2));
        }

        void OnGUI()
        {
            float x = Screen.width * 0.5f, y = Screen.height * 0.5f;
            GUI.DrawTexture(new Rect(x - 9, y - 1, 18, 2), Texture2D.whiteTexture);
            GUI.DrawTexture(new Rect(x - 1, y - 9, 2, 18), Texture2D.whiteTexture);
            var style = new GUIStyle(GUI.skin.label) { fontSize = 18 };
            GUI.Label(new Rect(16, 12, 900, 200),
                $"{Distances[distance]:0} m    mermi {shots}    isabet {hits}    kafa {heads}\n" +
                "Sol tık: ateş    1 / 2 / 3: 10 / 20 / 30 m    - / =: fare hızı    Esc: fareyi bırak\n" +
                $"Efektler   Z vuruş: {On(punchOn)}   V silah: {On(gunOn)}\n" +
                (log != null ? "● KAYIT   (R: bitir)\n" : "Deneme, kayıt yok   (R: kaydı başlat)\n") +
                (Cursor.lockState == CursorLockMode.Locked ? "" : "Başlamak için ekrana tıkla"), style);
        }

        void OnDestroy()
        {
            Cursor.lockState = CursorLockMode.None;
            if (log != null) ToggleRecording();
        }
    }
}
#endif
