using System;
using UnityEngine;

namespace Breakpoint.Game
{
    /// <summary>
    /// Arenadaki her botun fiziksel gövdesi: yürür, döner, anlık ışın (hitscan) tüfeğiyle ateş eder, hasar alır ve yeniden doğar.
    /// MatchManager tarafından oluşturulup başlatılır; hareket için BotMover, nişan ve ateş için BotAim bu sınıfın metotlarını çağırır.
    /// </summary>
    // The body: moves, turns, fires a hitscan rifle, takes damage. Whoever drives it (UtilityBrain now,
    // a player later — GDD 8.1) only calls these methods.
    public sealed class Character : MonoBehaviour
    {
        /// <summary>Karakterin göz ve namlu yüksekliği (0.8 m); 1 metrelik blokların altında kaldığı için duvarlar tam siper sağlar.</summary>
        public const float EyeHeight = 0.8f; // below 1 m block tops, so blocks are full cover

        /// <summary>Karakterin ait olduğu takım numarası (0 ile 3 arası); dost ve düşman ayrımında kullanılır.</summary>
        public int Team { get; private set; }
        /// <summary>Karakteri maç ve telemetri kayıtlarında tekil olarak tanıtan oyuncu kimliği.</summary>
        public string PlayerId { get; private set; }
        /// <summary>Karakterin şu anki can puanı; 0'a düştüğünde ölür ve haritadan gizlenir.</summary>
        public float Health { get; private set; }
        /// <summary>Karakterin hayatta olup olmadığını (canı 0'dan büyük mü) bildirir.</summary>
        public bool Alive => Health > 0f;
        /// <summary>Karakterin yatay düzlemde baktığı derece cinsinden yön açısı (Y ekseni dönüşü).</summary>
        public float Yaw => transform.eulerAngles.y;
        /// <summary>Görüş ve atış ışınlarının çıktığı göz hizası dünya konumu.</summary>
        public Vector3 Eye => transform.position + Vector3.up * EyeHeight;
        /// <summary>Karakterin GameSettings'ten gelen temel yürüme hızı (metre/saniye).</summary>
        public float MoveSpeed => settings.moveSpeed;

        /// <summary>Karakter öldüğünde kurban ve katil bilgisiyle tetiklenen olay; MatchManager bunu dinleyip skor tutar ve yeniden doğuş başlatır.</summary>
        public event Action<Character, Character> Died; // victim, killer

        /// <summary>Can, hız, hasar, menzil ve can yenilenmesi gibi değerleri sağlayan oyun ayarları.</summary>
        GameSettings settings;
        /// <summary>Karakter öldüğünde kapatılıp doğduğunda açılan gövde ve burun görsel bileşenleri.</summary>
        Renderer[] renderers;
        /// <summary>Karakterin fiziksel çarpışma kapsülü; ölüyken ışın ve çarpışma almaması için kapatılır.</summary>
        Collider body;
        /// <summary>Atış anında namludan isabet noktasına 0.05 saniye boyunca çizilen görsel mermi izi; başsız (batch) modda oluşturulmaz.</summary>
        LineRenderer tracer;
        /// <summary>Mermi izi çizgisinin ekrandan silineceği oyun zamanı.</summary>
        float tracerUntil;
        /// <summary>Karakterin en son hasar aldığı an; can yenilenmesi için bekleme süresini ölçer.</summary>
        float lastHitAt;

        /// <summary>MatchManager botu kurarken çağrılır; takım, kimlik ve canı atar, görsellerle çarpıştırıcıyı önbelleğe alır ve ekranlı modda mermi izini ekler.</summary>
        public void Init(int team, string playerId, GameSettings s)
        {
            Team = team; PlayerId = playerId; settings = s;
            Health = s.maxHealth;
            renderers = GetComponentsInChildren<Renderer>();
            body = GetComponent<Collider>();
            if (!Application.isBatchMode)
            {
                tracer = gameObject.AddComponent<LineRenderer>();
                tracer.widthMultiplier = 0.05f;
                tracer.positionCount = 2;
                tracer.sharedMaterial = renderers[0].sharedMaterial;
                tracer.enabled = false;
            }
        }

        /// <summary>Her kare süresi dolan mermi izini kapatır ve açıksa hasarsız geçen süre dolduktan sonra canı yavaşça yeniler.</summary>
        void Update()
        {
            if (tracer != null && tracer.enabled && Time.time >= tracerUntil) tracer.enabled = false;
            if (Alive && settings.regenRate > 0f && Time.time - lastHitAt > settings.regenDelay)
                Health = Mathf.Min(settings.maxHealth, Health + settings.regenRate * Time.deltaTime);
        }

        /// <summary>Karakteri yatay düzlemde verilen yöne doğru temel hız ve hız çarpanıyla hareket ettirir; yön vektörünü en fazla 1 uzunluğa kırpar.</summary>
        public void Move(Vector3 dir, float dt, float speedScale = 1f)
        {
            dir.y = 0f;
            transform.position += Vector3.ClampMagnitude(dir, 1f) * settings.moveSpeed * speedScale * dt;
        }

        /// <summary>Karakteri saniyede en fazla maxDegPerSec hızla targetYaw açısına çevirir ve hedefe kalan açı farkını derece olarak döndürür.</summary>
        // Turns at most maxDegPerSec toward targetYaw. Returns the remaining angle.
        public float TurnTowards(float targetYaw, float maxDegPerSec, float dt)
        {
            float y = Mathf.MoveTowardsAngle(Yaw, targetYaw, maxDegPerSec * dt);
            transform.rotation = Quaternion.Euler(0f, y, 0f);
            return Mathf.Abs(Mathf.DeltaAngle(y, targetYaw));
        }

        /// <summary>Göz hizasından verilen yaw açısı yönünde menzil boyunca ışın atar, 0.05 saniyelik mermi izi çizer ve canlı bir karakter vurulursa hasar verip onu döndürür.</summary>
        // Fires along the given yaw. Returns the character hit, or null.
        public Character Fire(float yaw)
        {
            Vector3 dir = Quaternion.Euler(0f, yaw, 0f) * Vector3.forward;
            Vector3 end = Eye + dir * settings.range;
            Character hit = null;
            if (Physics.Raycast(Eye, dir, out var info, settings.range, ~0, QueryTriggerInteraction.Ignore))
            {
                end = info.point;
                hit = info.collider.GetComponentInParent<Character>();
                if (hit != null && (hit == this || !hit.Alive)) hit = null;
            }
            if (tracer != null)
            {
                tracer.SetPosition(0, Eye); tracer.SetPosition(1, end);
                tracer.enabled = true; tracerUntil = Time.time + 0.05f;
            }
            if (hit != null) hit.TakeDamage(settings.damage, this);
            return hit;
        }

        /// <summary>Karakterin canını verilen miktar kadar azaltır; can 0'a inerse karakteri gizler ve Died olayını ateşler.</summary>
        public void TakeDamage(float amount, Character attacker)
        {
            if (!Alive) return;
            lastHitAt = Time.time;
            Health = Mathf.Max(0f, Health - amount);
            if (!Alive)
            {
                SetVisible(false);
                Died?.Invoke(this, attacker);
            }
        }

        /// <summary>Karakteri verilen doğuş konumuna ve açısına ışınlar, canını tam doldurur ve tekrar görünür hale getirir.</summary>
        public void Respawn(Vector3 position, float yaw)
        {
            transform.SetPositionAndRotation(position, Quaternion.Euler(0f, yaw, 0f));
            Health = settings.maxHealth;
            SetVisible(true);
        }

        /// <summary>Karakterin çarpıştırıcısını, tüm görsellerini ve kapanırken mermi izini topluca açıp kapatır.</summary>
        void SetVisible(bool on)
        {
            body.enabled = on;
            foreach (var r in renderers) r.enabled = on;
            if (tracer != null && !on) tracer.enabled = false;
        }
    }
}
