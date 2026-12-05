using UnityEngine;

namespace Breakpoint.Game
{
    /// <summary>
    /// Botun ana görevini yapan genel eylem; yapacak acil bir iş (saldırı, kovalama, kaçma) yokken seçilir.
    /// İleride görev botun profiline göre seçilecek (çekirdek toplamak, kuleyi korumak, rakip aramak). Şimdilik ArenaGrid'den rastgele nokta alıp BotMover ile yürür.
    /// </summary>
    [CreateAssetMenu(menuName = "Breakpoint/Actions/DoObjective")]
    public sealed class DoObjectiveAction : BotAction
    {
        /// <summary>Her koşulda true döndürerek botun yapacak başka bir şeyi kalmadığında ana görevine dönebilmesini garanti eder.</summary>
        public override bool CanRun(BotContext c) => true;

        /// <summary>Görev noktası yoksa veya ona 1 metre yaklaşıldıysa rastgele yeni bir yürünür nokta seçip botu oraya yönlendirir. Yol bulunamazsa noktayı sıfırlar, yol varken botu gideceği yöne baktırır.</summary>
        /// <akış>Görev</akış>
        public override void Tick(BotContext c, float dt)
        {
            // akış soru: Gidecek nokta yok mu, ya da oraya vardı mı? | 1 metreden yakınsa vardı sayılır
            if (!c.ObjectivePoint.HasValue || HorizontalSqrDistance(c.Self.transform.position, c.ObjectivePoint.Value) <= 1f)
            {
                // akış: Haritada rastgele yeni bir nokta seç | Şimdilik görev bu; ileride kişiliğe göre değişecek
                c.ObjectivePoint = c.Grid.RandomWalkablePoint(c.Rng);
                c.Mover.Stop();
            }

            // akış: Oraya yürü
            c.Mover.MoveTo(c.ObjectivePoint.Value);
            // akış soru: Yol bulunamadı mı?
            if (c.Mover.Failed)
            {
                // akış: Noktayı unut | Bir sonraki karede yenisi seçilir
                c.ObjectivePoint = null;
                return;
            }

            // akış soru: Yolda mı?
            if (c.Mover.HasPath)
                // akış: Gittiği yöne bak
                c.Aim.LookTowards(c.Mover.NextPoint, dt);
        }

        /// <summary>Yüksekliği yoksayarak iki nokta arasındaki yatay mesafenin karesini hesaplar; karekök almadan hızlı menzil kontrolü yapar.</summary>
        static float HorizontalSqrDistance(Vector3 a, Vector3 b)
        {
            float dx = a.x - b.x, dz = a.z - b.z;
            return dx * dx + dz * dz;
        }
    }
}
