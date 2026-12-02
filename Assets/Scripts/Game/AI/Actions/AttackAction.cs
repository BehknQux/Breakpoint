using UnityEngine;

namespace Breakpoint.Game
{
    /// <summary>
    /// Görüşteki rakibe ateş ederken botu sağa sola kaydırarak (strafe) hareketli tutan saldırı eylemi.
    /// UtilityBrain bu eylemi seçtiğinde hareket için BotMover'ı, nişan ve ateş için BotAim'i çağırır.
    /// </summary>
    [CreateAssetMenu(menuName = "Breakpoint/Actions/Attack")]
    public sealed class AttackAction : BotAction
    {
        /// <summary>Sadece canlı ve görünür bir hedef varken bu eylemin seçilebilmesini sağlar.</summary>
        public override bool CanRun(BotContext c) => c.HasTarget;

        /// <summary>Botu hedefe dik yönde 0.6 hız çarpanıyla sağa sola kaydırır ve her 0.5-1.3 saniyede ya da engele takılınca yön değiştirir. Aynı anda BotAim üzerinden hedefe nişan alıp ateş eder.</summary>
        public override void Tick(BotContext c, float dt)
        {
            if (!c.HasTarget) return;

            float now = Time.time;
            if (now >= c.StrafeUntil)
            {
                c.StrafeSide = -c.StrafeSide;
                c.StrafeUntil = now + 0.5f + (float)c.Rng.NextDouble() * 0.8f;
            }

            Vector3 toTarget = c.Target.transform.position - c.Self.transform.position;
            toTarget.y = 0f;
            if (toTarget.sqrMagnitude > 0.0001f)
            {
                Vector3 dir = new Vector3(-toTarget.z, 0f, toTarget.x) * c.StrafeSide;
                if (!c.Mover.MoveDirection(dir, 0.6f, dt))
                    c.StrafeSide = -c.StrafeSide;
            }

            c.Aim.AimAndFire(c.Target, c.SeenSince, dt);
        }
    }
}
