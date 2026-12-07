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

        /// <summary>Can ve vurma şansı yüksekken tercih edilir.</summary>
        public override float Score(BotContext c) =>
            Mathf.Clamp01(0.3f + 0.4f * BotSignals.Health(c) + 0.3f * BotSignals.CanHit(c));

        /// <summary>Hedeften uzaklaşan yöne geri yürür; duvara takılırsa yana kayar, bakış hedefte kalır.</summary>
        public override void Tick(BotContext c, float dt)
        {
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
            c.LookPoint = targetPos;
        }
    }
}
