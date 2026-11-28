using System.Collections.Generic;
using UnityEngine;

namespace Breakpoint.Game
{
    // Demo bot: walk to the nearest enemy; when one is in sight, wait the reaction time, turn at a
    // limited speed and fire with some spread (GDD 8.4). Skill is ground truth and never emitted.
    public sealed class BotBrain : MonoBehaviour
    {
        public float Skill { get; private set; }

        Character self;
        MatchManager match;
        ArenaGrid grid;
        GameSettings s;
        System.Random rng;

        float baseReaction, turnSpeed, aimError;
        Character target;
        float reactionReadyAt, nextScan, nextRepath, nextFire;
        readonly List<Vector3> path = new List<Vector3>();
        int pathIndex;

        public void Init(Character character, MatchManager m, ArenaGrid g, GameSettings settings, float skill, int seed)
        {
            self = character; match = m; grid = g; s = settings; Skill = skill;
            rng = new System.Random(seed);
            // Per-bot noise on top of skill, so equal skill does not mean identical bots.
            baseReaction = Mathf.Lerp(s.reactionTime.x, s.reactionTime.y, skill) * Noise(0.1f);
            turnSpeed = Mathf.Lerp(s.turnSpeed.x, s.turnSpeed.y, skill) * Noise(0.1f);
            aimError = Mathf.Lerp(s.aimErrorDeg.x, s.aimErrorDeg.y, skill) * Noise(0.1f);
        }

        void Update()
        {
            if (!self.Alive || !match.Running) { target = null; path.Clear(); return; }
            float now = Time.time, dt = Time.deltaTime;

            if (now >= nextScan) { nextScan = now + s.scanInterval; Scan(now); }

            if (target != null)
            {
                float remaining = self.TurnTowards(YawTo(target.transform.position), turnSpeed, dt);
                if (remaining < 3f && now >= reactionReadyAt && now >= nextFire)
                {
                    nextFire = now + s.fireInterval;
                    self.Fire(self.Yaw + Gaussian() * aimError);
                }
                return; // stand still while fighting
            }

            if (now >= nextRepath)
            {
                nextRepath = now + 0.5f;
                var enemy = match.NearestEnemy(self);
                if (enemy != null) grid.FindPath(transform.position, enemy.transform.position, path);
                pathIndex = 0;
            }
            if (pathIndex < path.Count)
            {
                Vector3 to = path[pathIndex] - transform.position; to.y = 0f;
                if (to.magnitude < 0.15f) { pathIndex++; return; }
                self.TurnTowards(YawTo(path[pathIndex]), turnSpeed, dt);
                self.Move(to.normalized, dt);
            }
        }

        void Scan(float now)
        {
            if (target != null && target.Alive && CanSee(target)) return;
            target = null;
            float best = float.MaxValue;
            foreach (var c in match.Characters)
            {
                if (c.Team == self.Team || !c.Alive || !CanSee(c)) continue;
                float d = (c.transform.position - transform.position).sqrMagnitude;
                if (d < best) { best = d; target = c; }
            }
            if (target != null) reactionReadyAt = now + baseReaction * Noise(0.15f);
        }

        bool CanSee(Character other)
        {
            Vector3 to = other.Eye - self.Eye;
            float dist = to.magnitude;
            if (dist > s.range) return false;
            if (Vector3.Angle(transform.forward, to) > s.viewAngle * 0.5f) return false;
            return Physics.Raycast(self.Eye, to / dist, out var hit, dist + 0.5f, ~0, QueryTriggerInteraction.Ignore)
                   && hit.collider.GetComponentInParent<Character>() == other;
        }

        float YawTo(Vector3 p)
        {
            Vector3 d = p - transform.position;
            return Mathf.Atan2(d.x, d.z) * Mathf.Rad2Deg;
        }

        float Noise(float spread) => 1f + (float)(rng.NextDouble() * 2 - 1) * spread;

        float Gaussian()
        {
            double u1 = 1.0 - rng.NextDouble(), u2 = rng.NextDouble();
            return (float)(System.Math.Sqrt(-2.0 * System.Math.Log(u1)) * System.Math.Cos(2.0 * System.Math.PI * u2));
        }
    }
}
