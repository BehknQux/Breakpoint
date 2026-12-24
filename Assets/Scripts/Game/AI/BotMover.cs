using System.Collections.Generic;
using UnityEngine;

namespace Breakpoint.Game
{
    /// <summary>
    /// Botun A* yolunu takip ederek yürümesini ve saldırı sırasında doğrudan bir yöne kaymasını yöneten hareket sınıfı.
    /// ArenaGrid'den yol ister, hareket komutlarını Character.Move'a iletir; UtilityBrain her kare Tick metodunu çağırır.
    /// </summary>
    public sealed class BotMover
    {
        /// <summary>Hareket ettirilecek bot gövdesi.</summary>
        readonly Character self;
        /// <summary>Yol bulma ve yürünür hücre kontrolü için başvurulan arena ızgarası.</summary>
        readonly ArenaGrid grid;
        /// <summary>Bot hileliyse hareket hızını artıran isteğe bağlı Cheat profili.</summary>
        readonly Cheat cheat;
        /// <summary>ArenaGrid.FindPath tarafından doldurulan ara hedef noktaları (waypoint) listesi.</summary>
        readonly List<Vector3> path = new List<Vector3>();
        /// <summary>Kapalı yol aramasında kullanılan düşman kartları ve kartların solma süresi.</summary>
        BotMemory memory;
        float memoryFadeTime;
        /// <summary>Kapalı yol aramaları arasında yeniden kullanılan bota özel hücre maliyetleri.</summary>
        float[] coveredCosts;
        /// <summary>Botun becerisi; beyin hazır olunca bir kez okunur.</summary>
        float? skill;
        /// <summary>Düşman olası alanının büyüme hızı; beceriyle birlikte okunur.</summary>
        float areaGrowth;

        /// <summary>Yol listesinde botun şu an yürümekte olduğu noktanın sırası.</summary>
        int pathIndex;
        /// <summary>En son yol hesaplanan hedef konum; hedef aynı hücrede kaldıkça gereksiz yeniden hesaplamayı önler.</summary>
        Vector3? destination;
        /// <summary>Yeni bir A* yol aramasının yapılabileceği en erken zaman; en fazla 0.5 saniyede bir yol yenilenir.</summary>
        float nextRepath;
        /// <summary>Mevcut yolun görüş maliyetiyle hesaplanıp hesaplanmadığını belirtir.</summary>
        bool coveredPath;
        /// <summary>Bir sonraki yol isteğinde bekleme süresini ve mevcut yolu atlar.</summary>
        bool replanRequested;
        int lastMoveFrame = -1;
        int directFrame = -1;
        /// <summary>Bakış noktası olarak seçilen yol sırası; köşede görüş hattı zıplasa da geri sıçramaz.</summary>
        int lookIndex;

        /// <summary>Son yol bulma isteğinin başarısız olup olmadığını bildirir; örneğin DoObjectiveAction bununla ulaşılamaz noktayı iptal eder.</summary>
        public bool Failed { get; private set; }
        /// <summary>Botun hâlâ takip etmesi gereken bir yol noktası olup olmadığını söyler.</summary>
        public bool HasPath => pathIndex < path.Count;
        /// <summary>Bu karede MoveDirection çağrıldı; yürüme katmanı bu durumda botu durdurmaz.</summary>
        public bool MovedDirectly => directFrame == Time.frameCount;
        /// <summary>Yol üzerindeki sıradaki hedef noktayı, yol yoksa botun mevcut konumunu döndürür.</summary>
        public Vector3 NextPoint => HasPath ? path[pathIndex] : self.transform.position;
        /// <summary>Yürürken bakılacak yer: rotada görülebilen en uzak nokta (en fazla 16 m); rota köşeden dönüyorsa orta ve pro botlar köşe kenarının biraz ötesine bakar.</summary>
        /// <akış>Rotada uzağa bak</akış>
        public Vector3 LookAheadPoint
        {
            get
            {
                Vector3 from = self.transform.position;
                if (!HasPath) return from;
                int seen = pathIndex;
                bool corner = false;
                // akış tekrar: Rotada 16 metreye kadar ilerideki noktalar için
                for (int i = pathIndex; i < path.Count && HorizontalSqrDistance(from, path[i]) <= 16f * 16f; i++)
                {
                    // akış soru: Bu nokta duvarın arkasında mı kalıyor?
                    if (!grid.LineOfSight(from, path[i]))
                    {
                        corner = i > pathIndex;
                        break;
                    }
                    seen = i;
                }
                // hücre sınırında 1-2 karelik görüş kırpışmasında eski noktayı koru; duvar arkasına düştüyse bırak
                if (lookIndex > seen && lookIndex <= seen + 2 && lookIndex >= pathIndex && lookIndex < path.Count
                    && HorizontalSqrDistance(from, path[lookIndex]) >= 2f * 2f && grid.LineOfSight(from, path[lookIndex]))
                    seen = lookIndex;
                else
                    lookIndex = seen;
                Vector3 point = path[seen];
                // akış soru: Köşe mi var ve bot acemi değil mi? | Köşenin açılacağı tarafa kaydır
                if (corner && skill >= 0.3f && seen + 1 < path.Count) point += (path[seen + 1] - point).normalized;
                // a point underfoot swings the view wildly, so keep looking where we walk
                if (MoveDir != Vector3.zero && HorizontalSqrDistance(from, point) < 1.5f * 1.5f) return from + MoveDir * 4f;
                return point;
            }
        }
        /// <summary>Botu insan oynuyor: yol ve hedef hesabı sürer ama gövde adım atmaz.</summary>
        internal bool Frozen;
        /// <summary>Son hareketin yatay birim yönü; bot durduysa sıfırdır.</summary>
        public Vector3 MoveDir { get; private set; }

        /// <summary>Botun gövdesi, harita ızgarası ve varsa hile profiliyle hareket denetleyicisini hazırlar.</summary>
        public BotMover(Character self, ArenaGrid grid, Cheat cheat)
        {
            this.self = self;
            this.grid = grid;
            this.cheat = cheat;
        }

        /// <summary>Kapalı yol için düşman hafızasını ve kartların solma süresini bağlar.</summary>
        public void SetMemory(BotMemory memory, float fadeTime)
        {
            this.memory = memory;
            memoryFadeTime = fadeTime;
        }

        /// <summary>Bir sonraki MoveTo isteğinde yolu hemen yeniden hesaplatır.</summary>
        public void Replan() => replanRequested = true;

        /// <summary>Ek görüş maliyeti olmadan hedefe yol ister.</summary>
        public void MoveTo(Vector3 target) => MoveTo(target, RouteStyle.Shortest);

        /// <summary>Hedef hücresi, yol tarzı veya yeniden planlama isteği değiştiğinde seçilen tarzda yeni A* yolu hesaplar.</summary>
        /// <akış>Yol iste</akış>
        public void MoveTo(Vector3 target, RouteStyle style)
        {
            float now = Time.time;
            // başarısız yoldan sonra farklı hücreye yeni hedef gelirse bekletme
            if (Failed && (!destination.HasValue || grid.Cell(grid.NearestWalkable(target)) != grid.Cell(destination.Value)))
                replanRequested = true;
            // akış soru: Az önce yol arandı mı? | Yarım saniyede bir aranır
            if (!replanRequested && now < nextRepath) return;

            Vector3 from = self.transform.position;
            target = grid.NearestWalkable(target);
            bool covered = style == RouteStyle.Covered;
            bool needPath = replanRequested || !destination.HasValue || covered != coveredPath
                || grid.Cell(target) != grid.Cell(destination.Value)
                || (!HasPath && HorizontalSqrDistance(from, target) > 1f);
            // akış soru: Eski yol hâlâ işe yarıyor mu?
            if (!needPath) return;

            destination = target;
            coveredPath = covered;
            replanRequested = false;
            nextRepath = now + 0.5f;
            // akış: Yeni yol bul
            Failed = !grid.FindPath(from, target, path, BuildCosts(from, target, covered, now));
            pathIndex = 0;
            lookIndex = 0;
            // geride kalan gereksiz ilk adımı atla
            if (!Failed && path.Count > 1 && Vector3.Dot(path[0] - from, path[1] - path[0]) < 0f && grid.LineOfSight(from, path[1]))
                pathIndex = 1;
        }

        /// <summary>Beceriye göre yol maliyeti: acemi duvar dibi ve dar geçitten kaçınır, orta en kısadan gider, kapalı yolda düşman bilgisi eklenir.</summary>
        /// <akış>Beceriye göre yol maliyeti</akış>
        float[] BuildCosts(Vector3 from, Vector3 target, bool covered, float now)
        {
            if (!skill.HasValue)
            {
                BotContext context = self.GetComponent<UtilityBrain>()?.Context;
                if (context != null)
                {
                    skill = context.Aim.Skill;
                    areaGrowth = context.Settings.memoryAreaGrowth;
                }
            }
            bool novice = skill < 0.3f;
            bool threats = covered && memory != null && memory.Cards.Count > 0;
            if (!novice && !threats) return null;

            int size = grid.Size;
            if (coveredCosts == null || coveredCosts.Length != size * size)
                coveredCosts = new float[size * size];
            else
                System.Array.Clear(coveredCosts, 0, coveredCosts.Length);

            // akış soru: Acemi mi? | Dar yerler pahalı, geniş ana hattan yürür
            if (novice)
                for (int x = 0; x < size; x++)
                for (int z = 0; z < size; z++)
                    if (grid.ClearRadiusAt(x, z) == 1) coveredCosts[x * size + z] = 1.5f;

            if (threats) BuildCoveredCosts(from, target, now);
            return coveredCosts;
        }

        /// <summary>Bot ile hedefin arasındaki dikdörtgeni 8 m genişletir ve kartların gördüğü hücrelerin maliyetini toplar.</summary>
        /// <akış>Düşmanın gördüğü kareleri pahalı say</akış>
        void BuildCoveredCosts(Vector3 from, Vector3 target, float now)
        {
            int size = grid.Size;
            Vector2Int start = grid.Cell(from), end = grid.Cell(target);
            int minX = Mathf.Max(0, Mathf.Min(start.x, end.x) - 8);
            int maxX = Mathf.Min(size - 1, Mathf.Max(start.x, end.x) + 8);
            int minZ = Mathf.Max(0, Mathf.Min(start.y, end.y) - 8);
            int maxZ = Mathf.Min(size - 1, Mathf.Max(start.y, end.y) + 8);

            // akış tekrar: Yeterince emin olunan her düşman kartı için
            foreach (EnemyCard card in memory.Cards)
            {
                float confidence = card.Confidence(now, memoryFadeTime);
                if (confidence < 0.2f) continue;
                grid.AddVisibleCosts(card.Position, minX, maxX, minZ, maxZ, 4f * confidence, coveredCosts);

                // akış soru: Pro mu? | Düşmanın olabileceği bölge de pahalı
                if (!(skill >= 0.7f)) continue;
                float radius = Mathf.Min(10f, card.Radius(now, areaGrowth));
                for (int x = minX; x <= maxX; x++)
                for (int z = minZ; z <= maxZ; z++)
                    if (HorizontalSqrDistance(ArenaGrid.Center(x, z), card.Position) <= radius * radius)
                        coveredCosts[x * size + z] += 2f * confidence;
            }
        }

        /// <summary>Mevcut yolu, hedefi ve yeniden yol hesaplama zamanlayıcısını temizleyerek botu hemen durdurur.</summary>
        public void Stop()
        {
            path.Clear();
            pathIndex = 0;
            lookIndex = 0;
            destination = null;
            Failed = false;
            nextRepath = 0f;
            MoveDir = Vector3.zero;
        }

        /// <summary>Her kare botu sıradaki yol noktasına doğru yürütür; 0.15 metreden yakınsa veya adım mesafesi noktayı geçiyorsa sonraki noktaya atlar.</summary>
        /// <akış>Yolda yürü</akış>
        public void Tick(float dt)
        {
            // akış: Bu karedeki doğrudan adımı koru, önceki karenin yönünü temizle
            if (lastMoveFrame != Time.frameCount) MoveDir = Vector3.zero;
            // akış soru: İzlenecek yol yok mu?
            if (!HasPath) return;
            float scale = SpeedScale();
            // akış: Sıradaki yol noktasına mesafeyi ölç
            Vector3 to = path[pathIndex] - self.transform.position;
            to.y = 0f;
            float dist = to.magnitude;
            // akış soru: Noktaya yeterince yaklaştı mı?
            if (dist < 0.15f)
            {
                // akış: Sonraki noktaya geç
                pathIndex++;
                return;
            }
            float step = self.MoveSpeed * scale * self.FacingSpeed(to) * dt; // same slowdown Move applies, so landing stays exact
            // akış soru: Bu karede hareket edemiyor mu?
            if (step <= 0f) return;
            // akış soru: Tek adımda noktayı geçer mi?
            if (dist <= step)
            {
                // Land directly on the waypoint so high speed or low frame rate cannot overshoot it.
                // akış: Tam noktanın üstüne bas, sıradakine geç
                Move(to / step, dt, scale);
                pathIndex++;
                return;
            }
            // akış: Noktaya doğru bir adım yürü
            Move(to / dist, dt, scale);
        }

        /// <summary>Yol takibini iptal edip botu verilen yönde doğrudan kaydırır; 0.6 metre ileride engel varsa hareket etmez ve false döndürür.</summary>
        public bool MoveDirection(Vector3 dir, float scale, float dt)
        {
            Stop();
            directFrame = Time.frameCount;
            dir.y = 0f;
            if (dir.sqrMagnitude < 0.0001f) return false;
            Vector3 norm = dir.normalized;
            Vector2Int nextCell = grid.Cell(self.transform.position + norm * 0.6f);
            if (!grid.IsWalkable(nextCell.x, nextCell.y)) return false;
            Move(norm, dt, scale * SpeedScale());
            return true;
        }

        /// <summary>Adımı uygular ve yalnızca gerçekleşen hareketin yönünü kaydeder.</summary>
        void Move(Vector3 dir, float dt, float scale)
        {
            if (Frozen) return;
            Vector3 before = self.transform.position;
            self.Move(dir, dt, scale);
            Vector3 displacement = self.transform.position - before;
            float distance = displacement.magnitude;
            if (distance <= 0f) return;
            MoveDir = displacement / distance;
            lastMoveFrame = Time.frameCount;
        }

        /// <summary>Cheat şu an aktifse hız çarpanını, değilse normal hız olan 1 değerini döndürür.</summary>
        float SpeedScale() => cheat != null && cheat.IsOn(Time.time) ? cheat.speedScale : 1f;

        /// <summary>Yüksekliği dikkate almadan iki nokta arasındaki yatay mesafenin karesini hesaplar.</summary>
        static float HorizontalSqrDistance(Vector3 a, Vector3 b)
        {
            float dx = a.x - b.x, dz = a.z - b.z;
            return dx * dx + dz * dz;
        }
    }
}
