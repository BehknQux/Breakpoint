using UnityEngine;

namespace Breakpoint.Game
{
    /// <summary>Hedef menzil dışındaysa ya da gözden kaybolduysa düşmana yaklaşan savaş paketi.</summary>
    public sealed class GoToEnemyPackage : BotPackage
    {
        /// <inheritdoc/>
        public override string Id => "gotoenemy";
        /// <inheritdoc/>
        public override string Label => "Düşmana git";
        /// <inheritdoc/>
        public override Priority Priority => Priority.Fight;
        /// <inheritdoc/>
        public override FireRule FireRule => FireRule.Free;
        /// <inheritdoc/>
        public override RouteStyle Route => RouteStyle.Shortest;

        /// <summary>Hafızada en az bir düşman kartı varsa çalışabilir.</summary>
        public override bool CanRun(BotContext c) => c.Memory.Cards.Count > 0;

        /// <summary>En emin kartın eminliğini menzil durumuna göre çarparak puanlar.</summary>
        public override float Score(BotContext c)
        {
            EnemyCard card = PackageUtil.BestCard(c);
            if (card == null) return 0f;
            float conf = card.Confidence(Time.time, c.Settings.memoryFadeTime);
            float factor = c.HasTarget ? 0.3f + 0.5f * (1f - BotSignals.CanHit(c)) : 0.8f;
            // sabırlı kule nöbetçisi peşe düşmez
            if (TowerWatch.IsPatient(c, out _)) factor *= 0.1f;
            return Mathf.Clamp01(conf * factor);
        }

        /// <summary>Hedef görünüyorsa 0.6×menzil içine girinceye kadar yürür; görünmüyorsa kartın yerine gider ve varınca unutur.</summary>
        /// <akış>Düşmana git</akış>
        public override void Tick(BotContext c, float dt)
        {
            c.Intent = new BotIntent { HasIntent = true, Approach = Approach.Cautious, MoveGoal = null, WatchPoint = null, Route = RouteStyle.Shortest };
            // akış soru: Görünür hedef var mı?
            if (c.HasTarget)
            {
                c.ChaseEnemy = c.Target;
                c.ChaseSpot = c.Target.transform.position;
                Vector3 targetPos = c.Target.transform.position;
                float approach = 0.6f * c.Range;
                // akış soru: Hedef yaklaşma mesafesinden uzakta mı?
                if (PackageUtil.HorizontalSqrDistance(c.Self.transform.position, targetPos) > approach * approach)
                {
                    c.Intent.MoveGoal = targetPos;
                    c.Intent.Route = Route;
                }
                else
                {
                    c.Intent.MoveGoal = null;
                }

                c.Intent.WatchPoint = targetPos;
                return;
            }

            EnemyCard card = ChaseCard(c);
            // akış soru: Kart yok mu?
            if (card == null)
            {
                c.Intent.MoveGoal = null;
                return;
            }

            Vector3 dest = c.ChaseSpot;
            c.Intent.WatchPoint = dest;

            // akış soru: Son bilinen yere vardı mı? | 1 metreden yakınsa orayı unut
            if (PackageUtil.HorizontalSqrDistance(c.Self.transform.position, dest) <= 1f)
            {
                // kartın kendi yerini de sil, yoksa bot boş noktada o kartla bekler
                c.Memory.ForgetNear(card.Position, 1.5f);
                c.Memory.ForgetNear(dest, 1.5f);
                c.ChaseEnemy = null;
                c.Intent.MoveGoal = null;
                return;
            }

            // akış: Kartın yerine yürü | Pro açığa çıkmayan yoldan gider
            c.Intent.MoveGoal = dest; c.Intent.Route = c.Aim.Skill >= 0.7f ? RouteStyle.Covered : Route;
        }

        /// <summary>
        /// Görünmeyen düşman için peşindekine bağlı kalır: başka kart ancak belirgin daha eminse alınır,
        /// aynı düşmanın yeni ses/takım tahmini eski noktayı içine alıyorsa hedef nokta kıpırdamaz.
        /// </summary>
        /// <akış>Peşindeki düşmanı seç</akış>
        static EnemyCard ChaseCard(BotContext c)
        {
            const float SwitchMargin = 0.2f;
            float now = Time.time, fade = c.Settings.memoryFadeTime;
            EnemyCard best = PackageUtil.BestCard(c), held = null;
            foreach (var card in c.Memory.Cards)
                if (card.Enemy == c.ChaseEnemy) held = card;

            // akış soru: Peşindeki düşman hâlâ aklında ve başka hiçbir kart belirgin üstün değil mi?
            if (held != null && best.Confidence(now, fade) <= held.Confidence(now, fade) + SwitchMargin)
                best = held;
            else if (best != null)
                c.ChaseSpot = best.Position;

            if (best == null) return null;
            c.ChaseEnemy = best.Enemy;
            // akış soru: Yeni bilgi görmeden mi geldi ve eski nokta hâlâ olası alanın içinde mi?
            float radius = best.Radius(now, c.Settings.memoryAreaGrowth);
            if (best.Source == SenseKind.Sight || PackageUtil.HorizontalSqrDistance(best.Position, c.ChaseSpot) > radius * radius)
                c.ChaseSpot = best.Position;
            return best;
        }

        /// <summary>Görünür hedef yokken kartlar tükendiyse iş biter.</summary>
        public override bool Finished(BotContext c) => !c.HasTarget && c.Memory.Cards.Count == 0;
    }
}
