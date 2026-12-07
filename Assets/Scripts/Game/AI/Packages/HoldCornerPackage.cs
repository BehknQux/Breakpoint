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

        /// <summary>Kart eminliği düştükçe pusu kurma eğilimi artar; aynı yerde kalabalık varsa puanı düşer.</summary>
        public override float Score(BotContext c)
        {
            float score = 0.4f + 0.3f * (1f - BotSignals.Confidence(c));
            EnemyCard card = PackageUtil.BestCard(c);
            Vector3 spot = c.HidePoint ?? card?.Position ?? c.Self.transform.position;
            int others = TeamBoard.For(c.Self.Team).CountOthers(c.Self, Id, spot, 8f, Time.time);
            if (others > 0) score *= Mathf.Pow(0.6f, others);
            return Mathf.Clamp01(score);
        }

        /// <summary>Başlangıçta siper noktasını sıfırlar.</summary>
        public override void Enter(BotContext c)
        {
            c.HidePoint = null;
            c.NextHideSearch = 0f;
        }

        /// <summary>Kartın yerini 8-15 m uzaktan gözetleyen bir köşe seçer; gerekirse eski siper aramasına döner.</summary>
        /// <akış>Köşe tut</akış>
        public override void Tick(BotContext c, float dt)
        {
            EnemyCard card = PackageUtil.BestCard(c);
            // akış soru: Kart yok mu?
            if (card == null) return;

            Vector3 enemyPos = card.Position;
            Vector3 selfPos = c.Self.transform.position;
            c.LookPoint = enemyPos;

            float now = Time.time;
            if (now >= c.NextHideSearch || !c.HidePoint.HasValue)
            {
                c.NextHideSearch = now + 0.5f;
                // akış soru: Seçilen nokta yok ya da gözetleme bandı ve siper dışına mı çıktı?
                if (!c.HidePoint.HasValue || !IsValidCorner(c, c.HidePoint.Value, enemyPos))
                {
                    var query = new SpotQuery
                    {
                        Anchor = enemyPos, MinDist = 8f, MaxDist = 15f, Watch = enemyPos,
                        Hidden = 0.6f, Sees = 1f, Near = 0.3f
                    };
                    // akış: Gözetleme köşesi yoksa eski siper aramasına dön
                    if (SpotPicker.TryPick(c, query, out Vector3 hide) || c.Grid.TryFindHidingPoint(selfPos, enemyPos, out hide))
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
                    c.Mover.MoveTo(c.HidePoint.Value, Route);
            }
        }

        /// <summary>Gözetleme bandındaki noktaları ve tehdidin görüşü dışındaki siperleri geçerli sayar.</summary>
        static bool IsValidCorner(BotContext c, Vector3 point, Vector3 enemyPos)
        {
            float sqr = PackageUtil.HorizontalSqrDistance(point, enemyPos);
            return (sqr >= 8f * 8f && sqr <= 15f * 15f) || !c.Grid.LineOfSight(point, enemyPos);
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
