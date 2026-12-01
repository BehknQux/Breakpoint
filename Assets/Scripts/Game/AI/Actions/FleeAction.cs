using UnityEngine;

namespace Breakpoint.Game
{
    [CreateAssetMenu(menuName = "Breakpoint/Actions/Flee")]
    public sealed class FleeAction : BotAction
    {
        public override bool CanRun(BotContext c) => c.HasLastSeen;

        public override void Enter(BotContext c)
        {
            c.HidePoint = null;
            c.NextHideSearch = 0f;
        }

        public override void Tick(BotContext c, float dt)
        {
            if (!c.HasLastSeen) return;
            Vector3 threat = c.LastSeenPosition.Value;
            float now = Time.time;

            if (now >= c.NextHideSearch)
            {
                c.NextHideSearch = now + 0.5f;
                if (!c.HidePoint.HasValue || c.Grid.LineOfSight(c.HidePoint.Value, threat))
                {
                    if (c.Grid.TryFindHidingPoint(c.Self.transform.position, threat, out Vector3 hide))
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

            if (c.HidePoint.HasValue) c.Mover.MoveTo(c.HidePoint.Value);

            if (c.Mover.HasPath) c.Aim.LookTowards(c.Mover.NextPoint, dt);
            else c.Aim.LookTowards(threat, dt);
        }
    }
}
