using UnityEngine;

namespace Breakpoint.Game
{
    [CreateAssetMenu(menuName = "Breakpoint/Actions/Chase")]
    public sealed class ChaseAction : BotAction
    {
        public override bool CanRun(BotContext c) => !c.HasTarget && c.HasLastSeen;

        public override void Tick(BotContext c, float dt)
        {
            if (!c.HasLastSeen) return;
            Vector3 dest = c.LastSeenPosition.Value;
            Vector3 d = dest - c.Self.transform.position;
            d.y = 0f;
            if (d.sqrMagnitude <= 1f)
            {
                c.LastSeenPosition = null;
                c.Mover.Stop();
                return;
            }

            c.Mover.MoveTo(dest);
            c.Aim.LookTowards(dest, dt);
        }
    }
}
