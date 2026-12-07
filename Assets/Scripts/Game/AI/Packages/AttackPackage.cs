using UnityEngine;

namespace Breakpoint.Game
{
    /// <summary>Görünür hedefe karşı sağa-sola kayarak çatışan saldırı paketi.</summary>
    public sealed class AttackPackage : BotPackage
    {
        /// <inheritdoc/>
        public override string Id => "attack";
        /// <inheritdoc/>
        public override string Label => "Saldır";
        /// <inheritdoc/>
        public override Priority Priority => Priority.Fight;
        /// <inheritdoc/>
        public override FireRule FireRule => FireRule.Free;
        /// <inheritdoc/>
        public override RouteStyle Route => RouteStyle.Shortest;

        /// <summary>Canlı ve görünür bir hedef varsa çalışabilir.</summary>
        public override bool CanRun(BotContext c) => c.HasTarget;

        /// <summary>Sabit yüksek saldırı puanı (0.9).</summary>
        public override float Score(BotContext c) => 0.9f;

        /// <summary>Hedefe dik yönde 0.6 hızla yana kayar ve bakışı hedefte tutar.</summary>
        public override void Tick(BotContext c, float dt)
        {
            // akış soru: Hedef yok mu?
            if (!c.HasTarget) return;

            float now = Time.time;
            // akış soru: Yana kayma süresi doldu mu?
            if (now >= c.StrafeUntil)
            {
                c.StrafeSide = -c.StrafeSide;
                c.StrafeUntil = now + 0.5f + (float)c.Rng.NextDouble() * 0.8f;
            }

            Vector3 targetPos = c.Target.transform.position;
            Vector3 toTarget = targetPos - c.Self.transform.position;
            toTarget.y = 0f;

            // akış: Hedefe dik yönde kay; engele takılırsa yön değiştir
            if (toTarget.sqrMagnitude > 0.0001f)
            {
                Vector3 dir = new Vector3(-toTarget.z, 0f, toTarget.x) * c.StrafeSide;
                if (!c.Mover.MoveDirection(dir, 0.6f, dt))
                    c.StrafeSide = -c.StrafeSide;
            }

            c.LookPoint = targetPos;
        }
    }
}
