namespace Breakpoint.Game
{
    /// <summary>Elindeki çekirdeği durmadan en yakın boş kuleye taşıyan görev paketi.</summary>
    public sealed class CarryPackage : BotPackage
    {
        /// <inheritdoc/>
        public override string Id => "carry";
        /// <inheritdoc/>
        public override string Label => "Taşı";
        /// <inheritdoc/>
        public override Priority Priority => Priority.Objective;
        /// <inheritdoc/>
        public override FireRule FireRule => FireRule.PathBlocker;
        /// <inheritdoc/>
        public override RouteStyle Route => RouteStyle.Covered;

        /// <summary>Bot çekirdek taşırken, boş kule varken ve henüz boş kulenin içinde değilken çalışabilir.</summary>
        public override bool CanRun(BotContext c)
        {
            if (BotSignals.Carrying(c) < 0.5f) return false;
            Tower tower = PackageUtil.NearestTower(c, TowerFilter.Empty);
            if (tower == null) return false;
            float enterRadius = tower.Radius * 0.7f;
            return PackageUtil.HorizontalSqrDistance(c.Self.transform.position, tower.Position) > enterRadius * enterRadius;
        }

        /// <summary>Sabit yüksek taşıma puanı (0.9).</summary>
        public override float Score(BotContext c) => 0.9f;

        /// <summary>En yakın boş kuleye doğru durmadan yürür.</summary>
        /// <akış>Taşı</akış>
        public override void Tick(BotContext c, float dt)
        {
            c.Intent = new BotIntent { HasIntent = true, Approach = Approach.Travel, MoveGoal = null, WatchPoint = null, Route = RouteStyle.Covered };
            Tower tower = PackageUtil.NearestTower(c, TowerFilter.Empty);
            // akış soru: Boş kule yok mu?
            if (tower == null)
            {
                c.Intent.MoveGoal = null;
                return;
            }

            // akış: Boş kuleye yürü
            c.Intent.MoveGoal = tower.Position; c.Intent.Route = Route;
            c.Intent.WatchPoint = null;
        }

        /// <summary>Kulenin içine girildiğinde ya da çekirdek düştüğünde biter.</summary>
        public override bool Finished(BotContext c) => !CanRun(c);
    }
}
