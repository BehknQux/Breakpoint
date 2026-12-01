using UnityEngine;

namespace Breakpoint.Game
{
    [CreateAssetMenu(menuName = "Breakpoint/Actions/Attack")]
    public sealed class AttackAction : BotAction
    {
        public override bool CanRun(BotContext c) => c.HasTarget;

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
