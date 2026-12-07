using UnityEngine;

namespace Breakpoint.Game
{
    /// <summary>Rakip kuleye gidip içinde durarak kuleyi çalmaya çalışan görev paketi.</summary>
    public sealed class StealPackage : BotPackage
    {
        /// <inheritdoc/>
        public override string Id => "steal";
        /// <inheritdoc/>
        public override string Label => "Çal";
        /// <inheritdoc/>
        public override Priority Priority => Priority.Objective;
        /// <inheritdoc/>
        public override FireRule FireRule => FireRule.None;
        /// <inheritdoc/>
        public override RouteStyle Route => RouteStyle.Stay;

        /// <summary>Haritada rakip takımın tuttuğu en az bir kule varsa çalışabilir.</summary>
        public override bool CanRun(BotContext c) => PackageUtil.NearestTower(c, TowerFilter.Enemy) != null;

        /// <summary>Kanal doluluğu ve kule yakınlığına göre çalma puanı; aynı kulede kalabalık varsa düşer.</summary>
        public override float Score(BotContext c)
        {
            Tower tower = PackageUtil.NearestTower(c, TowerFilter.Enemy);
            if (tower == null) return 0f;
            float dist = PackageUtil.HorizontalDistance(c.Self.transform.position, tower.Position);
            float score = 0.4f + 0.5f * BotSignals.Channel(c) + 0.1f * Mathf.Clamp01(1f - dist / 40f);
            int others = TeamBoard.For(c.Self.Team).CountOthers(c.Self, Id, tower.Position, 8f, Time.time);
            if (others > 0) score *= Mathf.Pow(0.6f, others);
            return Mathf.Clamp01(score);
        }

        /// <summary>En yakın rakip kuleye yürür; yarıçapın %40'ı içindeyse durur.</summary>
        /// <akış>Çal</akış>
        public override void Tick(BotContext c, float dt)
        {
            Tower tower = PackageUtil.NearestTower(c, TowerFilter.Enemy);
            // akış soru: Rakip kule yok mu?
            if (tower == null)
            {
                c.Mover.Stop();
                return;
            }

            c.ObjectivePoint = tower.Position;
            float stopRadius = tower.Radius * 0.4f;
            // akış soru: Kulenin yeterince içinde mi? | %40 içindeyse dur
            if (PackageUtil.HorizontalSqrDistance(c.Self.transform.position, tower.Position) <= stopRadius * stopRadius)
                c.Mover.Stop();
            else
                c.Mover.MoveTo(tower.Position, Route);

            c.LookPoint = null;
        }

        /// <summary>Rakip kule kalmadığında biter.</summary>
        public override bool Finished(BotContext c) => !CanRun(c);
    }
}
