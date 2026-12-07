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

        /// <summary>Takımın tuttuğu en az bir kule varsa çalışabilir.</summary>
        public override bool CanRun(BotContext c) => PackageUtil.NearestTower(c, TowerFilter.Own) != null;

        /// <summary>Kuleye 12 m'den yakın düşman kartı varsa 0.75, yoksa 0.25; koruyan yoksa +0.3, kalabalıksa düşer.</summary>
        public override float Score(BotContext c)
        {
            Tower tower = PackageUtil.NearestTower(c, TowerFilter.Own);
            if (tower == null) return 0f;
            float now = Time.time;
            float score = NearestCardToTower(c, tower.Position, 12f) != null ? 0.75f : 0.25f;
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
            Tower tower = PackageUtil.NearestTower(c, TowerFilter.Own);
            // akış soru: Takımın kulesi yok mu?
            if (tower == null)
            {
                c.Mover.Stop();
                return;
            }

            c.ObjectivePoint = tower.Position;
            Vector3 selfPos = c.Self.transform.position;
            float stopRadius = tower.Radius * 0.5f;
            // akış soru: Kulenin %50'si içinde mi?
            if (PackageUtil.HorizontalSqrDistance(selfPos, tower.Position) <= stopRadius * stopRadius)
                c.Mover.Stop();
            else
                c.Mover.MoveTo(tower.Position, Route);

            // akış: Kuleye en yakın karta bak, yoksa kuleden dışarı (kuleden bota doğru yön)
            EnemyCard nearestCard = NearestCardToTower(c, tower.Position, float.MaxValue);
            if (nearestCard != null)
            {
                c.LookPoint = nearestCard.Position;
            }
            else
            {
                Vector3 outward = selfPos - tower.Position;
                outward.y = 0f;
                Vector3 dir = outward.sqrMagnitude > 0.0001f ? outward.normalized : c.Self.transform.forward;
                c.LookPoint = selfPos + dir * 10f;
            }
        }

        /// <summary>Takımın kulesi kalmadığında biter.</summary>
        public override bool Finished(BotContext c) => !CanRun(c);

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
