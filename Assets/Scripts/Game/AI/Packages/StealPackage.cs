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

        /// <summary>Süresi çalmaya yeten en az bir rakip kule varsa çalışabilir.</summary>
        public override bool CanRun(BotContext c) => PickTower(c) != null;

        /// <summary>Kanal doluluğu ve kule yakınlığına göre çalma puanı; aynı kulede kalabalık varsa düşer.</summary>
        public override float Score(BotContext c)
        {
            Tower tower = PickTower(c);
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
            c.Intent = new BotIntent { HasIntent = true, Approach = Approach.Cautious, MoveGoal = null, WatchPoint = null, Route = RouteStyle.Stay };
            Tower tower = PickTower(c);
            // akış soru: Rakip kule yok mu?
            if (tower == null)
            {
                c.Intent.MoveGoal = null;
                return;
            }

            c.ObjectivePoint = tower.Position;
            float stopRadius = tower.Radius * 0.4f;
            // akış soru: Kulenin yeterince içinde mi? | %40 içindeyse dur
            if (PackageUtil.HorizontalSqrDistance(c.Self.transform.position, tower.Position) <= stopRadius * stopRadius)
                c.Intent.MoveGoal = null;
            else
            {
                c.Intent.MoveGoal = tower.Position;
                c.Intent.Route = Route;
            }

            c.Intent.WatchPoint = null;
        }

        /// <summary>Çalınabilir rakip kule kalmadığında biter.</summary>
        public override bool Finished(BotContext c) => !CanRun(c);

        /// <summary>Geri sayımı kalan çalma süresine yeten en yakın rakip kule; yoksa null.</summary>
        static Tower PickTower(BotContext c)
        {
            var objective = c.Match.Objective;
            if (objective == null || objective.Towers == null) return null;

            Vector3 selfPos = c.Self.transform.position;
            Tower best = null;
            float bestSqr = float.MaxValue;
            for (int i = 0; i < objective.Towers.Count; i++)
            {
                Tower tower = objective.Towers[i];
                if (tower == null || tower.IsEmpty || tower.OwnerTeam == c.Self.Team) continue;
                // the countdown keeps running during a steal, so a started channel only needs its remaining part
                float needed = c.Settings.stealTime;
                if (tower.Channeler == c.Self) needed *= 1f - objective.ChannelProgress(c.Self);
                if (tower.TimeLeft < needed) continue;
                float sqr = PackageUtil.HorizontalSqrDistance(selfPos, tower.Position);
                if (sqr < bestSqr)
                {
                    bestSqr = sqr;
                    best = tower;
                }
            }
            return best;
        }
    }
}
