using UnityEngine;
using UnityEngine.Rendering;

namespace Breakpoint.Game
{
    /// <summary>
    /// Placeholder ateş efektleri: namlu alevi, hedefe doğru akan mermi izi ve vuruş kıvılcımı.
    /// MatchManager yalnızca ekranlı modda ekler; oyun kurallarına etkisi yoktur, tek başına değiştirilebilir.
    /// </summary>
    public sealed class ShotEffects : MonoBehaviour
    {
        const float FlashTime = 0.07f, TracerTime = 0.12f, SparkTime = 0.09f;
        const float FlashSize = 0.18f, FlashIntensity = 3.5f;
        static readonly Color FlashColor = new Color(1f, 0.7f, 0.2f);
        static readonly Color TipColor = new Color(1f, 0.97f, 0.75f);
        static readonly Color HitColor = new Color(1f, 0.3f, 0.1f);

        Character character;
        BotAnimator botAnimator;
        Color teamColor;
        // Alev ve iz botun alt nesneleri: BotCamera birinci şahısta bunları da gizler.
        Transform flash, spark;
        Light flashLight;
        LineRenderer tracer;
        Material flashMaterial, tracerMaterial, sparkMaterial;
        Vector3 start, end;
        float firedAt, sparkSize;

        /// <summary>Efekt nesnelerini kurar ve karakterin ateş, ölüm ve doğuş olaylarını dinler.</summary>
        public void Init(Character character, BotAnimator botAnimator, Color teamColor)
        {
            this.character = character;
            this.botAnimator = botAnimator;
            this.teamColor = teamColor;

            var shader = Shader.Find("Sprites/Default");
            if (shader == null) shader = Shader.Find("Universal Render Pipeline/Unlit");
            flashMaterial = new Material(shader) { color = FlashColor };
            tracerMaterial = new Material(shader);
            sparkMaterial = new Material(shader);

            flash = CreateSphere("MuzzleFlash", flashMaterial);
            flash.SetParent(transform, false);
            flashLight = flash.gameObject.AddComponent<Light>();
            flashLight.type = LightType.Point;
            flashLight.range = 3.5f;
            flashLight.color = FlashColor;
            flashLight.shadows = LightShadows.None;

            var line = new GameObject("Tracer");
            line.transform.SetParent(transform, false);
            tracer = line.AddComponent<LineRenderer>();
            tracer.positionCount = 2;
            tracer.shadowCastingMode = ShadowCastingMode.Off;
            tracer.receiveShadows = false;
            tracer.sharedMaterial = tracerMaterial;

            spark = CreateSphere("HitSpark", sparkMaterial); // parent'sız: botla dönmesin

            Hide();
            character.Fired += OnFired;
            character.Died += OnDied;
            character.Respawned += OnRespawned;
        }

        /// <summary>Çarpıştırıcısız, gölgesiz küçük bir küre oluşturur.</summary>
        static Transform CreateSphere(string name, Material material)
        {
            var go = GameObject.CreatePrimitive(PrimitiveType.Sphere);
            go.name = name;
            var col = go.GetComponent<Collider>();
            col.enabled = false; // Destroy kare sonunda işler; bu karedeki ışınlara takılmasın
            Destroy(col);
            var r = go.GetComponent<Renderer>();
            r.sharedMaterial = material;
            r.shadowCastingMode = ShadowCastingMode.Off;
            r.receiveShadows = false;
            return go.transform;
        }

        void OnFired(Vector3 origin, Vector3 hitPoint, Character hit)
        {
            start = botAnimator != null ? botAnimator.MuzzlePosition : origin;
            end = hitPoint;
            firedAt = Time.time;

            flash.position = start;
            flash.gameObject.SetActive(true);

            tracer.enabled = true;

            sparkMaterial.color = hit != null ? HitColor : TipColor;
            sparkSize = hit != null ? 0.28f : 0.18f;
            spark.position = end;
            spark.gameObject.SetActive(true);

            Animate();
        }

        void Update() => Animate();

        /// <summary>Açık efektleri son atıştan beri geçen süreye göre küçültür, akıtır ve süresi dolanı kapatır.</summary>
        void Animate()
        {
            float age = Time.time - firedAt;

            if (flash.gameObject.activeSelf)
            {
                float k = 1f - age / FlashTime;
                if (k <= 0f) flash.gameObject.SetActive(false);
                else
                {
                    flash.localScale = Vector3.one * (FlashSize * k);
                    flashLight.intensity = FlashIntensity * k;
                }
            }

            if (tracer.enabled)
            {
                float t = age / TracerTime;
                if (t >= 1f) tracer.enabled = false;
                else
                {
                    tracer.SetPosition(0, Vector3.Lerp(start, end, t * 0.75f));
                    tracer.SetPosition(1, end);
                    tracer.startWidth = 0.025f * (1f - t);
                    tracer.endWidth = 0.085f * (1f - t);
                    var gradient = new Gradient();
                    gradient.SetKeys(
                        new[] { new GradientColorKey(teamColor, 0f), new GradientColorKey(TipColor, 1f) },
                        new[] { new GradientAlphaKey(0f, 0f), new GradientAlphaKey(1f - t, 1f) });
                    tracer.colorGradient = gradient;
                }
            }

            if (spark.gameObject.activeSelf)
            {
                float k = 1f - age / SparkTime;
                if (k <= 0f) spark.gameObject.SetActive(false);
                else spark.localScale = Vector3.one * (sparkSize * k);
            }
        }

        void OnDied(Character victim, Character killer) => Hide();

        void OnRespawned(Character c) => Hide();

        void Hide()
        {
            flash.gameObject.SetActive(false);
            tracer.enabled = false;
            spark.gameObject.SetActive(false);
        }

        void OnDestroy()
        {
            if (character != null)
            {
                character.Fired -= OnFired;
                character.Died -= OnDied;
                character.Respawned -= OnRespawned;
            }
            if (spark != null) Destroy(spark.gameObject);
            Destroy(flashMaterial);
            Destroy(tracerMaterial);
            Destroy(sparkMaterial);
        }
    }
}
