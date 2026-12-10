using UnityEngine;

namespace Breakpoint.Game
{
    /// <summary>
    /// Botun görsel modelini sürer: hareket hızını ve ölümü Animator'a aktarır, geçici tüfek çubuğunu iki el arasında tutar.
    /// MatchManager yalnızca ekranlı modda ekler; oyun kurallarına etkisi yoktur.
    /// </summary>
    // UtilityBrain ve Character.Move bittikten sonra, Animator güncellemesinden önce çalışmalı.
    [DefaultExecutionOrder(100)]
    public sealed class BotAnimator : MonoBehaviour
    {
        static readonly int MoveXHash = Animator.StringToHash("MoveX");
        static readonly int MoveZHash = Animator.StringToHash("MoveZ");
        static readonly int SpeedHash = Animator.StringToHash("Speed");
        static readonly int DeadHash = Animator.StringToHash("Dead");
        static readonly int DeathIndexHash = Animator.StringToHash("DeathIndex");

        Character character;
        Animator animator;
        Transform rifleStick, rightGrip, leftGrip;
        /// <summary>Hız hesabı için bir önceki karedeki dünya konumu.</summary>
        Vector3 prevPos;
        Vector3 lastLocalVel;
        int zeroFrames;
        /// <summary>Tüfek tepmesi: ateş anında 1, kısa sürede 0'a iner.</summary>
        float recoil;

        /// <summary>Tüfek çubuğunun ucu; çubuk yoksa göz hizası.</summary>
        public Vector3 MuzzlePosition => rifleStick != null
            ? rifleStick.position + rifleStick.forward * (rifleStick.localScale.z * 0.5f)
            : (character != null ? character.Eye : transform.position + Vector3.up * Character.EyeHeight);

        /// <summary>Karakteri, Animator'ı ve tüfek çubuğunu bağlar; çubuk yoksa basit bir küp çubuk oluşturur.</summary>
        public void Init(Character character, Animator animator, Transform rifleStick)
        {
            this.character = character;
            this.animator = animator;
            character.KeepVisualsOnDeath = true;
            character.Died += OnDied;
            character.Respawned += OnRespawned;
            character.Fired += OnFired;
            animator.applyRootMotion = false;
            rightGrip = FirstBone(HumanBodyBones.RightIndexProximal, HumanBodyBones.RightMiddleProximal, HumanBodyBones.RightHand);
            leftGrip = FirstBone(HumanBodyBones.LeftMiddleProximal, HumanBodyBones.LeftIndexProximal, HumanBodyBones.LeftHand);

            if (rifleStick == null)
            {
                var stick = GameObject.CreatePrimitive(PrimitiveType.Cube);
                stick.name = "RifleStick";
                Destroy(stick.GetComponent<Collider>());
                stick.transform.SetParent(transform, false);
                stick.transform.localScale = new Vector3(0.035f, 0.045f, 0.85f);
                stick.GetComponent<Renderer>().material.color = new Color(0.2f, 0.2f, 0.2f);
                rifleStick = stick.transform;
            }
            this.rifleStick = rifleStick;
            prevPos = character.transform.position;
        }

        /// <summary>Verilen sırayla modelde bulunan ilk kemiği döndürür.</summary>
        Transform FirstBone(params HumanBodyBones[] bones)
        {
            foreach (var bone in bones)
            {
                var t = animator.GetBoneTransform(bone);
                if (t != null) return t;
            }
            return null;
        }

        void OnDestroy()
        {
            if (character == null) return;
            character.Died -= OnDied;
            character.Respawned -= OnRespawned;
            character.Fired -= OnFired;
        }

        /// <summary>Kareler arası yer değiştirmeden botun yerel hızını çıkarıp Animator'a yazar.</summary>
        void Update()
        {
            if (animator == null || character == null) return;
            if (!character.Alive)
            {
                ResetSpeeds();
                return;
            }

            Vector3 delta = transform.position - prevPos;
            prevPos = transform.position;
            Vector3 localVel = Vector3.zero;
            if (delta.sqrMagnitude <= 1e-6f)
            {
                // BotMover yol noktasında bir kare durur; tek karelik duraklama sayılmaz.
                if (++zeroFrames < 2) localVel = lastLocalVel;
            }
            else if (delta.sqrMagnitude <= 4f)
            {
                zeroFrames = 0;
                if (Time.deltaTime > 1e-5f)
                {
                    Vector3 worldVel = delta / Time.deltaTime;
                    worldVel.y = 0f;
                    localVel = transform.InverseTransformDirection(worldVel);
                }
                lastLocalVel = localVel;
            }
            else
            {
                // Işınlanma hız sayılmaz.
                zeroFrames = 2;
                lastLocalVel = Vector3.zero;
            }

            float maxSpeed = Mathf.Max(0.1f, character.MoveSpeed);
            float mx = Mathf.Clamp(localVel.x / maxSpeed, -1f, 1f);
            float mz = Mathf.Clamp(localVel.z / maxSpeed, -1f, 1f);
            float spd = Mathf.Clamp01(new Vector2(mx, mz).magnitude);
            animator.SetFloat(MoveXHash, mx, 0.12f, Time.deltaTime);
            animator.SetFloat(MoveZHash, mz, 0.12f, Time.deltaTime);
            animator.SetFloat(SpeedHash, spd, 0.12f, Time.deltaTime);
        }

        /// <summary>Animasyon uygulandıktan sonra tüfek çubuğunu iki el arasına hizalar.</summary>
        void LateUpdate()
        {
            recoil = Mathf.MoveTowards(recoil, 0f, Time.deltaTime * 10f);
            if (rifleStick == null || rightGrip == null || leftGrip == null) return;
            Vector3 dir = leftGrip.position - rightGrip.position;
            if (dir.sqrMagnitude <= 1e-4f) return;
            dir.Normalize();
            // Merkez sağ elden 16 cm ileride: gerisi dipçik, sol elden ilerisi namlu.
            rifleStick.position = rightGrip.position + dir * 0.16f - dir * (recoil * 0.06f);
            Vector3 up = Mathf.Abs(Vector3.Dot(dir, Vector3.up)) > 0.95f ? transform.forward : Vector3.up;
            rifleStick.rotation = Quaternion.LookRotation(dir, up);
        }

        void OnFired(Vector3 origin, Vector3 end, Character hit) => recoil = 1f;

        void OnDied(Character victim, Character killer)
        {
            recoil = 0f;
            animator.SetInteger(DeathIndexHash, Random.Range(0, 3));
            animator.SetBool(DeadHash, true);
        }

        void OnRespawned(Character c)
        {
            prevPos = transform.position;
            lastLocalVel = Vector3.zero;
            zeroFrames = 2;
            recoil = 0f;
            animator.SetBool(DeadHash, false);
            ResetSpeeds();
        }

        void ResetSpeeds()
        {
            animator.SetFloat(MoveXHash, 0f);
            animator.SetFloat(MoveZHash, 0f);
            animator.SetFloat(SpeedHash, 0f);
        }
    }
}
