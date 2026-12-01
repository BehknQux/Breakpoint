using UnityEngine;

namespace Breakpoint.Game
{
    [CreateAssetMenu(menuName = "Breakpoint/Actions/Patrol")]
    public sealed class PatrolAction : BotAction
    {
        public override bool CanRun(BotContext c) => true;

        public override void Tick(BotContext c, float dt)
        {
            if (!c.PatrolPoint.HasValue || HorizontalSqrDistance(c.Self.transform.position, c.PatrolPoint.Value) <= 1f)
            {
                c.PatrolPoint = c.Grid.RandomWalkablePoint(c.Rng);
                c.Mover.Stop();
            }

            c.Mover.MoveTo(c.PatrolPoint.Value);
            if (c.Mover.Failed)
            {
                c.PatrolPoint = null;
                return;
            }

            if (c.Mover.HasPath) c.Aim.LookTowards(c.Mover.NextPoint, dt);
        }

        static float HorizontalSqrDistance(Vector3 a, Vector3 b)
        {
            float dx = a.x - b.x, dz = a.z - b.z;
            return dx * dx + dz * dz;
        }
    }
}
