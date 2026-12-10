using UnityEngine;

namespace Breakpoint.Game
{
    /// <summary>Boş kule içinde çekirdek yatırma kanalını tamamlayan görev paketi.</summary>
    public sealed class DepositPackage : BotPackage
    {
        /// <inheritdoc/>
        public override string Id => "deposit";
        /// <inheritdoc/>
        public override string Label => "Yatır";
        /// <inheritdoc/>
        public override Priority Priority => Priority.Objective;
        /// <inheritdoc/>
        public override FireRule FireRule => FireRule.None;
        /// <inheritdoc/>
        public override RouteStyle Route => RouteStyle.Stay;

        /// <summary>Çekirdek eldeyken ve boş kulenin yarıçapının %70'i içindeyken çalışabilir.</summary>
        public override bool CanRun(BotContext c)
        {
            if (BotSignals.Carrying(c) < 0.5f) return false;
            Tower tower = PackageUtil.NearestTower(c, TowerFilter.Empty);
            if (tower == null) return false;
            float enterRadius = tower.Radius * 0.7f;
            return PackageUtil.HorizontalSqrDistance(c.Self.transform.position, tower.Position) <= enterRadius * enterRadius;
        }

        /// <summary>Kanal ilerledikçe yükselen yatırma puanı (0.8-1.0).</summary>
        public override float Score(BotContext c) => Mathf.Clamp01(0.8f + 0.2f * BotSignals.Channel(c));

        /// <summary>Kulenin merkezine yaklaşır; yarıçapın %40'ı içindeyse durur.</summary>
        /// <akış>Yatır</akış>
        public override void Tick(BotContext c, float dt)
        {
            c.Intent = new BotIntent { HasIntent = true, Approach = Approach.Travel, MoveGoal = null, WatchPoint = null, Route = RouteStyle.Stay };
            Tower tower = PackageUtil.NearestTower(c, TowerFilter.Empty);
            // akış soru: Boş kule yok mu?
            if (tower == null)
            {
                c.Intent.MoveGoal = null;
                return;
            }

            float stopRadius = tower.Radius * 0.4f;
            // akış soru: Merkeze yeterince yakın mı? | %40 içindeyse dur
            if (PackageUtil.HorizontalSqrDistance(c.Self.transform.position, tower.Position) <= stopRadius * stopRadius)
                c.Intent.MoveGoal = null;
            else
            {
                c.Intent.MoveGoal = tower.Position;
                c.Intent.Route = Route;
            }

            c.Intent.WatchPoint = null;
        }

        /// <summary>Yatırma koşulları bozulduğunda ya da tamamlandığında biter.</summary>
        public override bool Finished(BotContext c) => !CanRun(c);
    }
}
