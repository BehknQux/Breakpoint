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

        /// <summary>Yol listesinde botun şu an yürümekte olduğu noktanın sırası.</summary>
        int pathIndex;
        /// <summary>En son yol hesaplanan hedef konum; hedef aynı hücrede kaldıkça gereksiz yeniden hesaplamayı önler.</summary>
        Vector3? destination;
        /// <summary>Yeni bir A* yol aramasının yapılabileceği en erken zaman; en fazla 0.5 saniyede bir yol yenilenir.</summary>
        float nextRepath;
        int lastMoveFrame = -1;

        /// <summary>Son yol bulma isteğinin başarısız olup olmadığını bildirir; örneğin DoObjectiveAction bununla ulaşılamaz noktayı iptal eder.</summary>
        public bool Failed { get; private set; }
        /// <summary>Botun hâlâ takip etmesi gereken bir yol noktası olup olmadığını söyler.</summary>
        public bool HasPath => pathIndex < path.Count;
        /// <summary>Yol üzerindeki sıradaki hedef noktayı, yol yoksa botun mevcut konumunu döndürür.</summary>
        public Vector3 NextPoint => HasPath ? path[pathIndex] : self.transform.position;
        /// <summary>Son hareketin yatay birim yönü; bot durduysa sıfırdır.</summary>
        public Vector3 MoveDir { get; private set; }

        /// <summary>Botun gövdesi, harita ızgarası ve varsa hile profiliyle hareket denetleyicisini hazırlar.</summary>
        public BotMover(Character self, ArenaGrid grid, Cheat cheat)
        {
            this.self = self;
            this.grid = grid;
            this.cheat = cheat;
        }

        /// <summary>Hedef başka bir ızgara hücresine geçtiyse veya yol bittiyse (ve 0.5 saniyelik bekleme dolduysa) ArenaGrid üzerinden yeni A* yolu hesaplar.</summary>
        /// <akış>Yol iste</akış>
        public void MoveTo(Vector3 target)
        {
            float now = Time.time;
            // akış soru: Az önce yol arandı mı? | Yarım saniyede bir aranır
            if (now < nextRepath) return;

            bool needPath = !destination.HasValue
                || grid.Cell(target) != grid.Cell(destination.Value)
                || (!HasPath && HorizontalSqrDistance(self.transform.position, target) > 1f);
            // akış soru: Eski yol hâlâ işe yarıyor mu?
            if (!needPath) return;

            destination = target;
            nextRepath = now + 0.5f;
            // akış: Yeni yol bul
            Failed = !grid.FindPath(self.transform.position, target, path);
            pathIndex = 0;
        }

        /// <summary>Mevcut yolu, hedefi ve yeniden yol hesaplama zamanlayıcısını temizleyerek botu hemen durdurur.</summary>
        public void Stop()
        {
            path.Clear();
            pathIndex = 0;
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
