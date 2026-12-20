using UnityEngine;

namespace Breakpoint.Game
{
    /// <summary>Görünür hedefe yüzü dönük kalarak geri çekilirken ateş eden hayatta kalma paketi.</summary>
    public sealed class RetreatFightingPackage : BotPackage
    {
        /// <inheritdoc/>
        public override string Id => "retreatfighting";
        /// <inheritdoc/>
        public override string Label => "Çekilerek savaş";
        /// <inheritdoc/>
        public override Priority Priority => Priority.Survive;
        /// <inheritdoc/>
        public override FireRule FireRule => FireRule.Free;
        /// <inheritdoc/>
        public override RouteStyle Route => RouteStyle.Backpedal;

        const float LostGrace = 0.8f;

        /// <summary>Görünür hedef varsa çalışabilir; çalışırken hedef kaybolursa 0.8 sn daha sürer.</summary>
        public override bool CanRun(BotContext c) => c.HasTarget || c.Package == this && JustLost(c, out _);

        /// <summary>Son 0.8 sn içinde düşman görüldü ya da ateş edildiyse true; pos en emin kartın yeridir.</summary>
        static bool JustLost(BotContext c, out Vector3 pos)
        {
            EnemyCard card = PackageUtil.BestCard(c);
            pos = card?.Position ?? default;
            if (card == null) return false;
            float seenAt = card.Source == SenseKind.Sight ? card.UpdatedAt : float.MinValue;
            return Time.time - Mathf.Max(seenAt, c.Aim.LastFireTime) <= LostGrace;
        }

        /// <summary>Can ve vurma şansı yüksekken tercih edilir; can %20 üstündeyken Kaç puanının hemen altından aşağı düşmez.</summary>
        public override float Score(BotContext c)
        {
            float health = BotSignals.Health(c);
            float score = 0.3f + 0.4f * health + 0.3f * BotSignals.CanHit(c);
            // CanRun already guarantees a visible target; the floor sits just under Flee's 0.6 + 0.4 * missing health
            if (health > 0.2f) score = Mathf.Max(score, 0.55f + 0.4f * (1f - health));
            return Mathf.Clamp01(score);
        }

        /// <summary>Vur-kaç geri çekilme seri sayacını sıfırlar.</summary>
        public override void Enter(BotContext c)
        {
            c.HidePoint = null;
            c.NextHideSearch = 0f;
            MethodState state = MethodState.For(c);
            state.RetreatBurstCount = 0;
            state.RetreatHoldUntil = 0f;
            state.RetreatLastFireTime = c.Aim.LastFireTime;
        }

        /// <summary>Hedeften uzaklaşan yöne geri yürür; duvara takılırsa yana kayar, bakış hedefte kalır.</summary>
        /// <akış>Çekilerek savaş</akış>
        public override void Tick(BotContext c, float dt)
        {
            c.Intent = new BotIntent
            {
                HasIntent = true, Approach = Approach.Engage, Route = RouteStyle.Backpedal, FocusEnemy = c.Target,
            };
            // akış soru: Hedef yok mu?
            Vector3 targetPos;
            if (c.HasTarget) targetPos = c.Target.transform.position;
            else if (!JustLost(c, out targetPos)) return;

            Vector3 away = c.Self.transform.position - targetPos;
            away.y = 0f;

            // akış soru: Siper arama zamanı geldi mi? | Yarım saniyede bir, 12 m içinde tüm tehditlere kapalı nokta
            float now = Time.time;
            if (now >= c.NextHideSearch)
            {
                c.NextHideSearch = now + 0.5f;
                if (!c.HidePoint.HasValue || SpotPicker.SeenByAnyThreat(c, c.HidePoint.Value))
                    c.HidePoint = SpotPicker.TryFindCoverFromAll(c, 12f, out Vector3 cover) ? cover : (Vector3?)null;
            }

            // akış soru: Siper var mı?
            if (c.HidePoint.HasValue)
            {
                // akış: Yüzü hedefe dönük, ateş ederek siper noktasına çekil; vardıysa dur
                if (PackageUtil.HorizontalSqrDistance(c.Self.transform.position, c.HidePoint.Value) > 1f)
                    c.Intent.MoveGoal = c.HidePoint.Value;
            }
            // akış: Yakında siper yok; hedeften uzaklaş, arkada duvar varsa yana kay
            else if (away.sqrMagnitude > 0.0001f && !c.Mover.MoveDirection(away, 1f, dt))
            {
                Vector3 strafe = new Vector3(-away.z, 0f, away.x) * c.StrafeSide;
                if (!c.Mover.MoveDirection(strafe, 1f, dt))
                {
                    c.StrafeSide = -c.StrafeSide;
                    c.Mover.MoveDirection(-strafe, 1f, dt);
                }
            }

            // akış: Yüzü hedefe dönük tut
            c.Intent.WatchPoint = targetPos;

            // akış soru: Yöntem vur-kaç mı? | 2 atışlık seri, sonra 0.8 sn ateşsiz geri çekil
            if (c.Settings != null && c.Settings.enableMethods && c.Personality.Method == Method.HitAndRun)
                TickHitAndRunBurst(c);
        }

        /// <summary>Vur-kaç yönteminde 2 atıştan sonra 0.8 saniye ateşi tutar, sonra döngüyü yineler.</summary>
        /// <akış>Vur-kaç geri çekilme</akış>
        static void TickHitAndRunBurst(BotContext c)
        {
            MethodState state = MethodState.For(c);
            float now = Time.time;

            // akış soru: Ateşsiz geri çekilme penceresinde mi?
            if (now < state.RetreatHoldUntil)
            {
                state.RetreatLastFireTime = c.Aim.LastFireTime;
                BotHands hands = BotHands.For(c);
                if (hands != null) hands.HoldFire = true;
                return;
            }

            // akış soru: Yeni bir atış yapıldı mı?
            if (c.Aim.LastFireTime > state.RetreatLastFireTime)
            {
                state.RetreatLastFireTime = c.Aim.LastFireTime;
                state.RetreatBurstCount++;
                // akış soru: 2 atışlık seri bitti mi?
                if (state.RetreatBurstCount >= 2)
                {
                    state.RetreatBurstCount = 0;
                    state.RetreatHoldUntil = now + 0.8f;
                    BotHands hands = BotHands.For(c);
                    if (hands != null) hands.HoldFire = true;
                }
            }
        }
    }
}
