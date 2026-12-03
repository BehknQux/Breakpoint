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
        public override void Tick(BotContext c, float dt)
        {
            if (!c.ObjectivePoint.HasValue || HorizontalSqrDistance(c.Self.transform.position, c.ObjectivePoint.Value) <= 1f)
            {
                c.ObjectivePoint = c.Grid.RandomWalkablePoint(c.Rng);
                c.Mover.Stop();
            }

            c.Mover.MoveTo(c.ObjectivePoint.Value);
            if (c.Mover.Failed)
            {
                c.ObjectivePoint = null;
                return;
            }

            if (c.Mover.HasPath) c.Aim.LookTowards(c.Mover.NextPoint, dt);
        }

        /// <summary>Yüksekliği yoksayarak iki nokta arasındaki yatay mesafenin karesini hesaplar; karekök almadan hızlı menzil kontrolü yapar.</summary>
        static float HorizontalSqrDistance(Vector3 a, Vector3 b)
        {
            float dx = a.x - b.x, dz = a.z - b.z;
            return dx * dx + dz * dz;
        }
    }
}
