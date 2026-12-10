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

        /// <summary>Canlı ve görünür bir hedef varsa çalışabilir.</summary>
        public override bool CanRun(BotContext c) => c.HasTarget;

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
            if (!c.HasTarget) return;

            Vector3 targetPos = c.Target.transform.position;
            Vector3 away = c.Self.transform.position - targetPos;
            away.y = 0f;

            // akış: Hedeften uzaklaş; arkada duvar varsa yana kay
            if (away.sqrMagnitude > 0.0001f && !c.Mover.MoveDirection(away, 1f, dt))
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
