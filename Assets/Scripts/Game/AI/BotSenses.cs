using UnityEngine;

namespace Breakpoint.Game
{
    public sealed class BotSenses
    {
        readonly BotContext context;
        float nextScan;

        public BotSenses(BotContext context)
        {
            this.context = context;
            // Stagger the initial scan so bots do not all raycast in the same frame.
            nextScan = Time.time + (float)context.Rng.NextDouble() * context.Settings.scanInterval;
        }

        public void Sense(float now)
        {
            if (now < nextScan) return;
            nextScan = now + context.Settings.scanInterval;

            if (context.Target != null && !context.Target.Alive)
            {
                context.Target = null;
                context.LastSeenPosition = null;
            }

            if (context.Target == null || !CanSee(context.Target))
            {
                context.Target = FindNearestVisibleEnemy();
                if (context.Target != null) context.SeenSince = now;
            }

            if (context.Target != null)
            {
                context.LastSeenPosition = context.Target.transform.position;
                context.LastSeenTime = now;
            }
        }

        Character FindNearestVisibleEnemy()
        {
            Character self = context.Self;
            Character best = null;
            float bestDist = float.MaxValue;
            foreach (var c in context.Match.Characters)
            {
                if (c.Team == self.Team || !c.Alive || !CanSee(c)) continue;
                float d = (c.transform.position - self.transform.position).sqrMagnitude;
                if (d < bestDist) { bestDist = d; best = c; }
            }
            return best;
        }

        bool CanSee(Character other)
        {
            Character self = context.Self;
            Vector3 to = other.Eye - self.Eye;
            float dist = to.magnitude;
            if (dist > context.Settings.range) return false;
            if (dist <= 0.0001f) return true;
            if (Vector3.Angle(self.transform.forward, to) > context.Settings.viewAngle * 0.5f) return false;
            return Physics.Raycast(self.Eye, to / dist, out var hit, dist + 0.5f, ~0, QueryTriggerInteraction.Ignore)
                   && hit.collider.GetComponentInParent<Character>() == other;
        }
    }
}
