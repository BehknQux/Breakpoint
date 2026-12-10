using System.Collections.Generic;
using UnityEngine;

namespace Breakpoint.Game
{
    /// <summary>Takımının tuttuğu kulenin içinde durarak kuleyi savunan görev paketi.</summary>
    public sealed class DefendTowerPackage : BotPackage
    {
        /// <inheritdoc/>
        public override string Id => "defendtower";
        /// <inheritdoc/>
        public override string Label => "Kuleyi koru";
        /// <inheritdoc/>
        public override Priority Priority => Priority.Objective;
        /// <inheritdoc/>
        public override FireRule FireRule => FireRule.Free;
        /// <inheritdoc/>
        public override RouteStyle Route => RouteStyle.Stay;

        /// <summary>Bot çekirdek taşımıyorsa ve takımın tuttuğu en az bir kule varsa çalışabilir.</summary>
        public override bool CanRun(BotContext c) =>
            BotSignals.Carrying(c) < 0.5f && PackageUtil.NearestTower(c, TowerFilter.Own) != null;

        /// <summary>Kuleye 12 m'den yakın düşman kartı varsa 0.75, yoksa 0.25; koruyan yoksa +0.3, kalabalıksa düşer.</summary>
        public override float Score(BotContext c)
        {
            Tower tower = PickTower(c);
            if (tower == null) return 0f;
            float now = Time.time;
            float score = NearestCardToTower(c, tower.Position, 12f) != null || TowerWatch.UnderAttack(c, tower) ? 0.75f : 0.25f;
            TeamBoard board = TeamBoard.For(c.Self.Team);
            if (!board.HasVisibleAny(tower.Position, 15f, now, "defendtower", "guardfromafar")) score += 0.3f;
            int others = board.CountOthers(c.Self, Id, tower.Position, 8f, now);
            if (others > 0) score *= Mathf.Pow(0.6f, others);
            return Mathf.Clamp01(score);
        }

        /// <summary>Kulenin %50 yarıçapı içine girip durur; kuleye en yakın karta, yoksa kuleden dışarı bakar.</summary>
        /// <akış>Kuleyi koru</akış>
        public override void Tick(BotContext c, float dt)
        {
            c.Intent = new BotIntent { HasIntent = true, Approach = Approach.HoldAngle, MoveGoal = null, WatchPoint = null, Route = RouteStyle.Stay };
            Tower tower = PickTower(c);
            // akış soru: Takımın kulesi yok mu?
            if (tower == null)
            {
                c.Intent.MoveGoal = null;
                return;
            }

            // akış soru: Kule sakinken takım yardım mı istiyor? | Kuleyi bırakıp yardıma git
            if (TowerWatch.CalledAway(c, tower, out TeamEvent call))
            {
                c.ObjectivePoint = call.Position;
                c.Intent.MoveGoal = call.Position; c.Intent.Route = RouteStyle.Shortest;
                c.Intent.WatchPoint = null;
                return;
            }

            c.ObjectivePoint = tower.Position;
            Vector3 selfPos = c.Self.transform.position;
            float stopRadius = tower.Radius * 0.5f;
            // akış soru: Kulenin %50'si içinde mi?
            if (PackageUtil.HorizontalSqrDistance(selfPos, tower.Position) <= stopRadius * stopRadius)
                c.Intent.MoveGoal = null;
            else
            {
                c.Intent.MoveGoal = tower.Position;
                c.Intent.Route = Route;
            }

            // akış: Kuleye en yakın karta bak, yoksa kuleden dışarı (kuleden bota doğru yön)
            EnemyCard nearestCard = NearestCardToTower(c, tower.Position, float.MaxValue);
            if (nearestCard != null)
            {
                if (!c.Intent.MoveGoal.HasValue) c.Intent.WatchPoint = TowerWatch.Look(c.Grid, selfPos, nearestCard.Position);
            }
            else
            {
                Vector3 outward = selfPos - tower.Position;
                outward.y = 0f;
                Vector3 dir = outward.sqrMagnitude > 0.0001f ? outward.normalized : c.Self.transform.forward;
                if (!c.Intent.MoveGoal.HasValue) c.Intent.WatchPoint = TowerWatch.Look(c.Grid, selfPos, selfPos + dir * 10f);
            }
        }

        /// <summary>Bot çekirdek aldığında veya takımın kulesi kalmadığında biter.</summary>
        public override bool Finished(BotContext c) => !CanRun(c);

        /// <summary>14 m içinde düşman kartı olan en yakın kendi kulesi; tehdit yoksa en yakın kendi kulesi.</summary>
        static Tower PickTower(BotContext c)
        {
            var towers = c.Match.Objective?.Towers;
            if (towers == null) return null;

            Vector3 selfPos = c.Self.transform.position;
            Tower best = null;
            float bestSqr = float.MaxValue;
            for (int i = 0; i < towers.Count; i++)
            {
                Tower tower = towers[i];
                if (tower == null || tower.OwnerTeam != c.Self.Team) continue;
                if (NearestCardToTower(c, tower.Position, 14f) == null) continue;
                float sqr = PackageUtil.HorizontalSqrDistance(selfPos, tower.Position);
                if (sqr < bestSqr)
                {
                    bestSqr = sqr;
                    best = tower;
                }
            }
            return best != null ? best : PackageUtil.NearestTower(c, TowerFilter.Own);
        }

        /// <summary>Kuleye verilen azami mesafe içindeki en yakın düşman kartını döndürür.</summary>
        static EnemyCard NearestCardToTower(BotContext c, Vector3 towerPos, float maxDist)
        {
            float bestSqr = maxDist == float.MaxValue ? float.MaxValue : maxDist * maxDist;
            EnemyCard best = null;
            IReadOnlyList<EnemyCard> cards = c.Memory.Cards;
            for (int i = 0; i < cards.Count; i++)
            {
                EnemyCard card = cards[i];
                float sqr = PackageUtil.HorizontalSqrDistance(card.Position, towerPos);
                if (sqr < bestSqr)
                {
                    bestSqr = sqr;
                    best = card;
                }
            }
            return best;
        }
    }
}
