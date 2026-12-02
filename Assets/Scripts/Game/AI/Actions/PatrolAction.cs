using UnityEngine;

namespace Breakpoint.Game
{
    /// <summary>
    /// Görünürde acil bir tehdit yokken botun haritada rastgele yürünür noktalara devriye atmasını sağlayan eylem.
    /// UtilityBrain bunu yedek davranış olarak seçer; hedef noktaları ArenaGrid'den alır ve BotMover ile yürür.
    /// </summary>
    [CreateAssetMenu(menuName = "Breakpoint/Actions/Patrol")]
    public sealed class PatrolAction : BotAction
    {
        /// <summary>Her koşulda true döndürerek botun yapacak başka bir şeyi kalmadığında devriye gezebilmesini garanti eder.</summary>
        public override bool CanRun(BotContext c) => true;

        /// <summary>Devriye noktası yoksa veya ona 1 metre yaklaşıldıysa rastgele yeni bir yürünür nokta seçip botu oraya yönlendirir. Yol bulunamazsa noktayı sıfırlar, yol varken botu gideceği yöne baktırır.</summary>
        public override void Tick(BotContext c, float dt)
        {
            if (!c.PatrolPoint.HasValue || HorizontalSqrDistance(c.Self.transform.position, c.PatrolPoint.Value) <= 1f)
            {
                c.PatrolPoint = c.Grid.RandomWalkablePoint(c.Rng);
                c.Mover.Stop();
            }

            c.Mover.MoveTo(c.PatrolPoint.Value);
            if (c.Mover.Failed)
            {
                c.PatrolPoint = null;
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
