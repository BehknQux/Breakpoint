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

        /// <summary>Sabit düşük yedek puan (0.3); aynı yerde kalabalık varsa düşer.</summary>
        public override float Score(BotContext c)
        {
            Vector3 spot = c.ObjectivePoint ?? c.Self.transform.position;
            int others = TeamBoard.For(c.Self.Team).CountOthers(c.Self, Id, spot, 8f, Time.time);
            return Mathf.Clamp01(0.3f * Mathf.Pow(0.6f, others));
        }

        /// <summary>Arama başladığında önceki hedef noktasını sıfırlar.</summary>
        public override void Enter(BotContext c) => c.ObjectivePoint = null;

        /// <summary>Arama haritasında en uzun süredir görülmemiş ve yakın bir noktaya doğru ilerler.</summary>
        /// <akış>Ara</akış>
        public override void Tick(BotContext c, float dt)
        {
            c.Intent = new BotIntent { HasIntent = true, Approach = Approach.Travel, MoveGoal = null, WatchPoint = null, Route = RouteStyle.Shortest };
            // akış soru: Gidilecek nokta yok mu, önceki yol başarısız mı ya da 1 metre içine girildi mi?
            if (!c.ObjectivePoint.HasValue || c.Mover.Failed || PackageUtil.HorizontalSqrDistance(c.Self.transform.position, c.ObjectivePoint.Value) <= 1f)
            {
                Vector3 pos = c.Self.transform.position, forward = c.Self.transform.forward;
                Vector3 pick = default;
                // ani 180° dönüşü azaltmak için arkadaki noktaları birkaç kez yeniden seç
                for (int i = 0; i < 4; i++)
                {
                    pick = SearchMap.For(c.Self.Team, c.Grid).TryPickOldest(c.Self, c.Rng, out Vector3 spot, c.Memory.Cards, Time.time)
                        ? spot
                        : c.Grid.RandomWalkablePoint(c.Rng);
                    Vector3 to = pick - pos;
                    to.y = 0f;
                    if (to.sqrMagnitude < 1f || Vector3.Dot(forward, to.normalized) > -0.5f) break;
                }
                c.ObjectivePoint = pick;
            }

            // akış: Seçilen noktaya yürü
            c.Intent.MoveGoal = c.ObjectivePoint.Value;
            c.Intent.Route = Route;
            c.Intent.WatchPoint = null;
        }
    }
}
