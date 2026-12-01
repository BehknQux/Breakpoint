using System.Collections.Generic;
using UnityEngine;

namespace Breakpoint.Game
{
    public sealed class BotMover
    {
        readonly Character self;
        readonly ArenaGrid grid;
        readonly Cheat cheat;
        readonly List<Vector3> path = new List<Vector3>();

        int pathIndex;
        Vector3? destination;
        float nextRepath;

        public bool Failed { get; private set; }
        public bool HasPath => pathIndex < path.Count;
        public Vector3 NextPoint => HasPath ? path[pathIndex] : self.transform.position;

        public BotMover(Character self, ArenaGrid grid, Cheat cheat)
        {
            this.self = self;
            this.grid = grid;
            this.cheat = cheat;
        }

        public void MoveTo(Vector3 target)
        {
            float now = Time.time;
            if (now < nextRepath) return;

            bool needPath = !destination.HasValue
                || grid.Cell(target) != grid.Cell(destination.Value)
                || (!HasPath && HorizontalSqrDistance(self.transform.position, target) > 1f);
            if (!needPath) return;

            destination = target;
            nextRepath = now + 0.5f;
            Failed = !grid.FindPath(self.transform.position, target, path);
            pathIndex = 0;
        }

        public void Stop()
        {
            path.Clear();
            pathIndex = 0;
            destination = null;
            Failed = false;
            nextRepath = 0f;
        }

        public void Tick(float dt)
        {
            if (!HasPath) return;
            float scale = SpeedScale();
            Vector3 to = path[pathIndex] - self.transform.position;
            to.y = 0f;
            float dist = to.magnitude;
            if (dist < 0.15f)
            {
                pathIndex++;
                return;
            }
            float step = self.MoveSpeed * scale * dt;
            if (step <= 0f) return;
            if (dist <= step)
            {
                // Land directly on the waypoint so high speed or low frame rate cannot overshoot it.
                self.Move(to / step, dt, scale);
                pathIndex++;
                return;
            }
            self.Move(to / dist, dt, scale);
        }

        public bool MoveDirection(Vector3 dir, float scale, float dt)
        {
            Stop();
            dir.y = 0f;
            if (dir.sqrMagnitude < 0.0001f) return false;
            Vector3 norm = dir.normalized;
            Vector2Int nextCell = grid.Cell(self.transform.position + norm * 0.6f);
            if (!grid.IsWalkable(nextCell.x, nextCell.y)) return false;
            self.Move(norm, dt, scale * SpeedScale());
            return true;
        }

        float SpeedScale() => cheat != null && cheat.IsOn(Time.time) ? cheat.speedScale : 1f;

        static float HorizontalSqrDistance(Vector3 a, Vector3 b)
        {
            float dx = a.x - b.x, dz = a.z - b.z;
            return dx * dx + dz * dz;
        }
    }
}
