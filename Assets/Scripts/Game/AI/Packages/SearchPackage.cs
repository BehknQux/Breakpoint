using UnityEngine;

namespace Breakpoint.Game
{
    /// <summary>Yapacak acil görev yokken haritada dolaşarak arama yapan görev paketi.</summary>
    public sealed class SearchPackage : BotPackage
    {
        /// <inheritdoc/>
        public override string Id => "search";
        /// <inheritdoc/>
        public override string Label => "Ara";
        /// <inheritdoc/>
        public override Priority Priority => Priority.Objective;
        /// <inheritdoc/>
        public override FireRule FireRule => FireRule.ThreatOnly;
        /// <inheritdoc/>
        public override RouteStyle Route => RouteStyle.Shortest;

        /// <summary>Sabit düşük yedek puan (0.3).</summary>
        public override float Score(BotContext c) => 0.3f;

        /// <summary>Arama başladığında önceki hedef noktasını sıfırlar.</summary>
        public override void Enter(BotContext c) => c.ObjectivePoint = null;

        /// <summary>Haritada rastgele yürünebilir bir noktaya doğru ilerler.</summary>
        public override void Tick(BotContext c, float dt)
        {
            // shortcut: rastgele nokta, Faz 5'te arama haritası
            // akış soru: Gidilecek nokta yok mu ya da 1 metre içine girildi mi?
            if (!c.ObjectivePoint.HasValue || PackageUtil.HorizontalSqrDistance(c.Self.transform.position, c.ObjectivePoint.Value) <= 1f)
            {
                c.ObjectivePoint = c.Grid.RandomWalkablePoint(c.Rng);
                c.Mover.Stop();
            }

            // akış: Seçilen noktaya yürü; yol bulunamazsa noktayı unut
            c.Mover.MoveTo(c.ObjectivePoint.Value, Route);
            if (c.Mover.Failed)
                c.ObjectivePoint = null;

            c.LookPoint = null;
        }
    }
}
