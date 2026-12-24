using System;
using Breakpoint.Telemetry;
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
        /// <summary>Karakterin göz ve namlu yüksekliği (1.45 m); 2 metrelik blokların altında kaldığı için duvarlar tam siper sağlar.</summary>
        public const float EyeHeight = 1.45f; // below 2 m block tops, so blocks are full cover
        /// <summary>Telemetride yazılan silah adı; şimdilik tek silah var.</summary>
        const string Weapon = "rifle";

        /// <summary>Karakterin ait olduğu takım numarası (0 ile 3 arası); dost ve düşman ayrımında kullanılır.</summary>
        public int Team { get; private set; }
        /// <summary>Karakteri maç ve telemetri kayıtlarında tekil olarak tanıtan oyuncu kimliği.</summary>
        public string PlayerId { get; private set; }
        /// <summary>Karakterin şu anki can puanı; 0'a düştüğünde ölür ve haritadan gizlenir.</summary>
        public float Health { get; private set; }
        /// <summary>Karakterin hayatta olup olmadığını (canı 0'dan büyük mü) bildirir.</summary>
        public bool Alive => Health > 0f;
        /// <summary>Karakterin en son hasar aldığı oyun zamanı.</summary>
        public float LastHitAt => lastHitAt;
        /// <summary>Karakterin yatay düzlemde baktığı derece cinsinden yön açısı (Y ekseni dönüşü).</summary>
        public float Yaw => transform.eulerAngles.y;
        /// <summary>Görüş ve atış ışınlarının çıktığı göz hizası dünya konumu.</summary>
        public Vector3 Eye => transform.position + Vector3.up * EyeHeight;
        /// <summary>Karakterin GameSettings'ten gelen temel yürüme hızı (metre/saniye).</summary>
        public float MoveSpeed => settings.moveSpeed;

        /// <summary>Karakter öldüğünde kurban ve katil bilgisiyle tetiklenen olay; MatchManager bunu dinleyip skor tutar ve yeniden doğuş başlatır.</summary>
        public event Action<Character, Character> Died; // victim, killer
        /// <summary>Can düşürüldüğü anda kurban, saldıran ve hasar miktarıyla tetiklenir.</summary>
        public event Action<Character, Character, float> Damaged; // victim, attacker, amount
        /// <summary>Karakter yeniden doğduğunda tetiklenen olay; BotAnimator ölüm duruşunu sıfırlamak için dinler.</summary>
        public event Action<Character> Respawned;
        /// <summary>Her atışta ışının çıkışı, bitiş noktası ve vurulan karakterle (yoksa null) tetiklenen olay; görsel efektler dinler.</summary>
        public event Action<Vector3, Vector3, Character> Fired; // origin, end, hit
        /// <summary>True ise ölümde gövde görselleri açık kalır, böylece ölüm animasyonu görünür.</summary>
        public bool KeepVisualsOnDeath { get; set; }

        /// <summary>Can, hız, hasar, menzil ve can yenilenmesi gibi değerleri sağlayan oyun ayarları.</summary>
        GameSettings settings;
        /// <summary>Karakter öldüğünde kapatılıp doğduğunda açılan gövde ve burun görsel bileşenleri.</summary>
        Renderer[] renderers;
        /// <summary>Karakterin fiziksel çarpışma kapsülü; ölüyken ışın ve çarpışma almaması için kapatılır.</summary>
        Collider body;
        /// <summary>Karakterin en son hasar aldığı an; can yenilenmesi için bekleme süresini ölçer.</summary>
        float lastHitAt;

        /// <summary>Telemetri zarfına yazılan maç ve oturum kimlikleri.</summary>
        string matchId, sessionId;
        /// <summary>sim_time'ın sayıldığı maç başlangıcı; 0 ise oyun zamanı yazılır.</summary>
        double matchStartTime;
        /// <summary>Bir sonraki konum olayının zamanı; hız hesabı için son örneğin konumu ve zamanı.</summary>
        float nextPositionAt, lastSampleTime;
        Vector3 lastSamplePos;
        /// <summary>Bir sonraki adım sesinin çıkarılacağı en erken oyun zamanı.</summary>
        float nextFootstepAt;
        /// <summary>Yakından geçen mermi kontrolü için önbelleğe alınan maç yöneticisi.</summary>
        MatchManager match;
        /// <summary>50 ms'de bir alınan son 4 yaw örneği; en eskisi ~200 ms öncesini verir (shot.turn_angle_200ms).</summary>
        readonly float[] yawHistory = new float[4];
        int yawIndex;
        float nextYawSample;

        /// <summary>MatchManager botu kurarken çağrılır; takım, kimlik ve canı atar, görsellerle çarpıştırıcıyı önbelleğe alır.</summary>
        public void Init(int team, string playerId, GameSettings s, string matchId, Material tracerMaterial = null,
            string sessionId = null, double matchStartTime = 0d)
        {
            Team = team; PlayerId = playerId; settings = s;
            this.matchId = matchId;
            this.sessionId = string.IsNullOrEmpty(sessionId) ? $"s_{playerId}_1" : sessionId;
            this.matchStartTime = matchStartTime;
            Health = s.maxHealth;
            Debug.Assert(ZoneAt(1.45f, 0f) == BodyZone.Head && ZoneAt(1f, 0f) == BodyZone.Torso
                && ZoneAt(1f, 0.3f) == BodyZone.Limb && ZoneAt(0.3f, 0f) == BodyZone.Limb);
            renderers = GetComponentsInChildren<Renderer>();
            body = GetComponent<Collider>();
        }

        /// <summary>Her kare, açıksa hasarsız geçen süre dolduktan sonra canı yavaşça yeniler.</summary>
        void Update()
        {
            if (Alive && settings.regenRate > 0f && Time.time - lastHitAt > settings.regenDelay)
                Health = Mathf.Min(settings.maxHealth, Health + settings.regenRate * Time.deltaTime);

            if (!Alive) return;
            float now = Time.time;
            if (now >= nextYawSample)
            {
                nextYawSample = now + 0.05f;
                yawHistory[yawIndex] = Yaw;
                yawIndex = (yawIndex + 1) % yawHistory.Length;
            }
            if (settings.positionEventsPerSecond > 0f && now >= nextPositionAt)
            {
                nextPositionAt = now + 1f / settings.positionEventsPerSecond;
                Vector3 p = transform.position;
                float speed = now > lastSampleTime ? Vector3.Distance(p, lastSamplePos) / (now - lastSampleTime) : 0f;
                lastSamplePos = p; lastSampleTime = now;
                Emit(new PositionEvent { x = p.x, y = p.z, yaw = Yaw, speed = speed, health = Health });
            }
        }

        /// <summary>Olayın ortak zarfını (maç, oturum, oyuncu, takım, zaman) doldurup Kafka'ya gönderir.</summary>
        public void Emit(TelemetryEvent e)
        {
            e.match_id = matchId; e.session_id = sessionId; e.player_id = PlayerId; e.team_id = Team;
            e.sim_time = matchStartTime > 0d ? Math.Max(0d, Time.timeAsDouble - matchStartTime) : Time.timeAsDouble;
            TelemetryService.Emit(e);
        }

        /// <summary>Karakteri yatay düzlemde verilen yöne doğru temel hız ve hız çarpanıyla hareket ettirir; yön vektörünü en fazla 1 uzunluğa kırpar. Bakılan yönden saptıkça yavaşlar: ileri tam hız, yana strafeSpeed, geri backpedalSpeed.</summary>
        public void Move(Vector3 dir, float dt, float speedScale = 1f)
        {
            dir.y = 0f;
            transform.position += Vector3.ClampMagnitude(dir, 1f) * settings.moveSpeed * speedScale * FacingSpeed(dir) * dt;
            // Karakter hareket ediyor ve adım sesi aralığı doldu mu?
            if (dir.sqrMagnitude > 0.01f && Time.time >= nextFootstepAt)
            {
                nextFootstepAt = Time.time + settings.footstepInterval;
                PerceptionBus.RaiseSound(this, transform.position, SoundKind.Footstep);
            }
        }

        /// <summary>Gidiş yönünün bakış yönüne açısına göre hız çarpanı (GDD 8.3.8): 0° → 1, 90° → strafeSpeed, 180° → backpedalSpeed.</summary>
        public float FacingSpeed(Vector3 dir)
        {
            if (dir.sqrMagnitude < 1e-6f) return 1f;
            float a = Vector3.Angle(transform.forward, dir);
            return a <= 90f
                ? Mathf.Lerp(1f, settings.strafeSpeed, a / 90f)
                : Mathf.Lerp(settings.strafeSpeed, settings.backpedalSpeed, (a - 90f) / 90f);
        }

        /// <summary>Karakteri saniyede en fazla maxDegPerSec hızla targetYaw açısına çevirir ve hedefe kalan açı farkını derece olarak döndürür.</summary>
        // Turns at most maxDegPerSec toward targetYaw. Returns the remaining angle.
        public float TurnTowards(float targetYaw, float maxDegPerSec, float dt)
        {
            float y = Mathf.MoveTowardsAngle(Yaw, targetYaw, maxDegPerSec * dt);
            transform.rotation = Quaternion.Euler(0f, y, 0f);
            return Mathf.Abs(Mathf.DeltaAngle(y, targetYaw));
        }

        /// <summary>Göz hizasından verilen yaw ve pitch (yukarı pozitif) yönünde menzil boyunca ışın atar, atışı Fired olayıyla duyurur ve canlı bir karakter vurulursa vurulan bölgeye göre hasar verip onu döndürür.</summary>
        /// <akış>Ateş et</akış>
        // Fires along the given yaw and pitch (degrees, positive = up). Returns the character hit, or null.
        public Character Fire(float yaw, Character aimedAt = null, float pitch = 0f)
        {
            float turned = Mathf.Abs(Mathf.DeltaAngle(yawHistory[yawIndex], Yaw)); // oldest sample
            Vector3 dir = Quaternion.Euler(-pitch, yaw, 0f) * Vector3.forward;
            Vector3 flatDir = Quaternion.Euler(0f, yaw, 0f) * Vector3.forward; // hit/near-miss listeners think on the ground plane
            Vector3 end = Eye + dir * settings.range;
            Character hit = null;
            // akış: Nişan alınan yöne ışın at, ne vurduğuna bak
            if (Physics.Raycast(Eye, dir, out var info, settings.range, Physics.DefaultRaycastLayers, QueryTriggerInteraction.Ignore))
            {
                end = info.point;
                hit = info.collider.GetComponentInParent<Character>();
                if (hit != null && (hit == this || !hit.Alive)) hit = null;
            }
            // akış: Atışı görsel efektlere bildir
            Fired?.Invoke(Eye, end, hit);
            Character target = hit != null ? hit : aimedAt;
            // akış: Atış bilgisini kaydet
            Emit(new ShotEvent
            {
                weapon = Weapon, x = transform.position.x, y = transform.position.z, yaw = Mathf.Repeat(yaw, 360f),
                turn_angle_200ms = turned,
                target_id = target != null ? target.PlayerId : "",
                distance = target != null ? Vector3.Distance(transform.position, target.transform.position) : 0f,
                hit = hit != null,
            });
            // akış: Ateş sesini duyur
            PerceptionBus.RaiseSound(this, Eye, SoundKind.Gunfire);
            // akış soru: Birini vurdu mu?
            if (hit != null)
            {
                // akış: Vurulan bölgeye göre (kafa, gövde, kol-bacak) hasar ver ve isabeti duyur
                Vector3 to = hit.transform.position - Eye;
                float side = Mathf.Abs(to.x * flatDir.z - to.z * flatDir.x); // how far from the body's centre line the ray passes
                BodyZone zone = ZoneAt(end.y - hit.transform.position.y, side);
                hit.TakeDamage(settings.damage * (zone == BodyZone.Head ? settings.headDamageMultiplier
                    : zone == BodyZone.Torso ? settings.torsoDamageMultiplier
                    : settings.limbDamageMultiplier), this);
                PerceptionBus.RaiseHit(this, hit, flatDir);
            }
            // akış: Vuramadığı canlı rakipler için yakından geçen mermi kontrolü
            RaiseNearMisses(flatDir, end, hit);
            return hit;
        }

        enum BodyZone { Head, Torso, Limb }

        /// <summary>Vuruşun ayaklardan yüksekliği ve gövde ekseninden yana uzaklığına göre vücut bölgesi (1.6 m'lik kapsül).</summary>
        // shortcut: zones are bands on the capsule, not bone colliders; use bone hitboxes when poses (crouch) exist.
        static BodyZone ZoneAt(float height, float side)
        {
            if (height >= 1.3f) return side <= 0.2f ? BodyZone.Head : BodyZone.Limb;
            return height >= 0.65f && side <= 0.23f ? BodyZone.Torso : BodyZone.Limb;
        }

        /// <summary>Atış ışını parçasına nearMissDistance'tan yakın olan canlı rakiplere NearMiss olayı gönderir.</summary>
        void RaiseNearMisses(Vector3 dir, Vector3 end, Character hit)
        {
            if (match == null) match = FindAnyObjectByType<MatchManager>();
            if (match == null) return;

            float threshold = settings.nearMissDistance;
            foreach (var c in match.Characters)
            {
                if (c == null || c == this || c == hit || !c.Alive || c.Team == Team) continue;
                if (DistanceToSegment(Eye, end, c.Eye) < threshold)
                    PerceptionBus.RaiseNearMiss(this, c, dir);
            }
        }

        /// <summary>Bir noktanın a–b doğru parçasına olan en kısa mesafesini hesaplar.</summary>
        static float DistanceToSegment(Vector3 a, Vector3 b, Vector3 p)
        {
            Vector3 ab = b - a;
            float lenSq = ab.sqrMagnitude;
            if (lenSq < 1e-6f) return Vector3.Distance(a, p);
            float t = Vector3.Dot(p - a, ab) / lenSq;
            if (t > 1f) return float.PositiveInfinity; // past where the bullet stopped: it never flew by
            t = Mathf.Max(0f, t);
            return Vector3.Distance(a + ab * t, p);
        }

        /// <summary>Karakterin canını verilen miktar kadar azaltır; can 0'a inerse karakteri gizler ve Died olayını ateşler.</summary>
        /// <akış>Hasar al</akış>
        public void TakeDamage(float amount, Character attacker)
        {
            // akış soru: Karakter zaten ölü mü?
            if (!Alive) return;
            // akış: Canı düşür, son vurulma zamanını kaydet
            lastHitAt = Time.time;
            Health = Mathf.Max(0f, Health - amount);
            Damaged?.Invoke(this, attacker, amount);
            string attackerId = attacker != null ? attacker.PlayerId : "";
            // akış: Hasar bilgisini kaydet
            Emit(new DamageEvent { attacker_id = attackerId, target_id = PlayerId, amount = amount, weapon = Weapon });
            // akış soru: Canı sıfırlandı mı?
            if (!Alive)
            {
                // akış: Ölümü bildir ve karakteri gizle
                Emit(new DeathEvent
                {
                    killer_id = attackerId, victim_id = PlayerId, weapon = Weapon,
                    x = transform.position.x, y = transform.position.z,
                });
                if (KeepVisualsOnDeath) body.enabled = false;
                else SetVisible(false);
                Died?.Invoke(this, attacker);
            }
        }

        /// <summary>Karakteri verilen doğuş konumuna ve açısına ışınlar, canını tam doldurur ve tekrar görünür hale getirir.</summary>
        public void Respawn(Vector3 position, float yaw)
        {
            transform.SetPositionAndRotation(position, Quaternion.Euler(0f, yaw, 0f));
            Health = settings.maxHealth;
            SetVisible(true);
            lastSamplePos = position; lastSampleTime = Time.time; // teleport must not read as speed
            for (int i = 0; i < yawHistory.Length; i++) yawHistory[i] = yaw;
            Emit(new RespawnEvent { x = position.x, y = position.z });
            Respawned?.Invoke(this);
        }

        /// <summary>Test senaryoları için canı [1, maxHealth] aralığında ayarlar; markRecentHit true ise az önce vurulmuş sayılır ve yenilenme beklemeye girer.</summary>
        public void SetHealth(float health, bool markRecentHit = false)
        {
            Health = Mathf.Clamp(health, 1f, settings.maxHealth);
            if (markRecentHit) lastHitAt = Time.time;
        }

        /// <summary>Karakterin çarpıştırıcısını ve tüm görsellerini topluca açıp kapatır.</summary>
        void SetVisible(bool on)
        {
            body.enabled = on;
            foreach (var r in renderers) r.enabled = on;        }
    }
}
