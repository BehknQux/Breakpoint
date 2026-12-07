using UnityEngine;

namespace Breakpoint.Game
{
    /// <summary>Görünür hedef yokken düşmanın son bilinen yerini 8-15 m mesafeden gözetleyen pusu paketi.</summary>
    public sealed class HoldCornerPackage : BotPackage
    {
        /// <inheritdoc/>
        public override string Id => "holdcorner";
        /// <inheritdoc/>
        public override string Label => "Köşe tut";
        /// <inheritdoc/>
        public override Priority Priority => Priority.Fight;
        /// <inheritdoc/>
        public override FireRule FireRule => FireRule.ExpectedSpot;
        /// <inheritdoc/>
        public override RouteStyle Route => RouteStyle.Covered;

        /// <summary>Hafızada kart varken ve görünür hedef yokken çalışabilir.</summary>
        // the enemy stepping out of the held corner keeps the package, so the ambush shot is fired from here
        public override bool CanRun(BotContext c) => c.Memory.Cards.Count > 0 && (!c.HasTarget || IsExpectedSpot(c, c.Target));

        /// <summary>Kart eminliği düştükçe pusu kurma eğilimi artar.</summary>
        public override float Score(BotContext c) => Mathf.Clamp01(0.4f + 0.3f * (1f - BotSignals.Confidence(c)));

        /// <summary>Başlangıçta siper noktasını sıfırlar.</summary>
        public override void Enter(BotContext c)
        {
            c.HidePoint = null;
            c.NextHideSearch = 0f;
        }

        /// <summary>8-15 m aralığında görüş dışı bir köşe bulup durur ve kartın yerine bakar.</summary>
        public override void Tick(BotContext c, float dt)
        {
            EnemyCard card = PackageUtil.BestCard(c);
            // akış soru: Kart yok mu?
            if (card == null) return;

            Vector3 enemyPos = card.Position;
            Vector3 selfPos = c.Self.transform.position;
            c.LookPoint = enemyPos;

            float sqr = PackageUtil.HorizontalSqrDistance(selfPos, enemyPos);
            bool inBand = sqr >= 8f * 8f && sqr <= 15f * 15f;

            // akış soru: Bulunduğu yer 8-15 m bandında ve düşman kartının görüşü dışında mı?
            if (inBand && !c.Grid.LineOfSight(selfPos, enemyPos))
            {
                c.HidePoint = null;
                c.Mover.Stop();
                return;
            }

            float now = Time.time;
            if (now >= c.NextHideSearch || !c.HidePoint.HasValue)
            {
                c.NextHideSearch = now + 0.5f;
                if (!c.HidePoint.HasValue || c.Grid.LineOfSight(c.HidePoint.Value, enemyPos))
                {
                    if (c.Grid.TryFindHidingPoint(selfPos, enemyPos, out Vector3 hide))
                    {
                        c.HidePoint = hide;
                    }
                    else
                    {
                        c.HidePoint = null;
                        c.Mover.Stop();
                    }
                }
            }

            // akış: Seçilen köşeye git, varınca dur
            if (c.HidePoint.HasValue)
            {
                if (PackageUtil.HorizontalSqrDistance(selfPos, c.HidePoint.Value) <= 1f)
                    c.Mover.Stop();
                else
                    c.Mover.MoveTo(c.HidePoint.Value);
            }
        }

        /// <summary>Düşman, en emin kartın konumuna 6 metreden yakınsa beklenen yerdedir.</summary>
        public override bool IsExpectedSpot(BotContext c, Character enemy)
        {
            if (enemy == null) return false;
            EnemyCard card = PackageUtil.BestCard(c);
            return card != null && PackageUtil.HorizontalSqrDistance(enemy.transform.position, card.Position) < 6f * 6f;
        }
    }
}
