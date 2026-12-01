using System;
using UnityEngine;

namespace Breakpoint.Game
{
    // The body: moves, turns, fires a hitscan rifle, takes damage. Whoever drives it (UtilityBrain now,
    // a player later — GDD 8.1) only calls these methods.
    public sealed class Character : MonoBehaviour
    {
        public const float EyeHeight = 0.8f; // below 1 m block tops, so blocks are full cover

        public int Team { get; private set; }
        public string PlayerId { get; private set; }
        public float Health { get; private set; }
        public bool Alive => Health > 0f;
        public float Yaw => transform.eulerAngles.y;
        public Vector3 Eye => transform.position + Vector3.up * EyeHeight;
        public float MoveSpeed => settings.moveSpeed;

        public event Action<Character, Character> Died; // victim, killer

        GameSettings settings;
        Renderer[] renderers;
        Collider body;
        LineRenderer tracer;
        float tracerUntil;
        float lastHitAt;

        public void Init(int team, string playerId, GameSettings s)
        {
            Team = team; PlayerId = playerId; settings = s;
            Health = s.maxHealth;
            renderers = GetComponentsInChildren<Renderer>();
            body = GetComponent<Collider>();
            if (!Application.isBatchMode)
            {
                tracer = gameObject.AddComponent<LineRenderer>();
                tracer.widthMultiplier = 0.05f;
                tracer.positionCount = 2;
                tracer.sharedMaterial = renderers[0].sharedMaterial;
                tracer.enabled = false;
            }
        }

        void Update()
        {
            if (tracer != null && tracer.enabled && Time.time >= tracerUntil) tracer.enabled = false;
            if (Alive && settings.regenRate > 0f && Time.time - lastHitAt > settings.regenDelay)
                Health = Mathf.Min(settings.maxHealth, Health + settings.regenRate * Time.deltaTime);
        }

        public void Move(Vector3 dir, float dt, float speedScale = 1f)
        {
            dir.y = 0f;
            transform.position += Vector3.ClampMagnitude(dir, 1f) * settings.moveSpeed * speedScale * dt;
        }

        // Turns at most maxDegPerSec toward targetYaw. Returns the remaining angle.
        public float TurnTowards(float targetYaw, float maxDegPerSec, float dt)
        {
            float y = Mathf.MoveTowardsAngle(Yaw, targetYaw, maxDegPerSec * dt);
            transform.rotation = Quaternion.Euler(0f, y, 0f);
            return Mathf.Abs(Mathf.DeltaAngle(y, targetYaw));
        }

        // Fires along the given yaw. Returns the character hit, or null.
        public Character Fire(float yaw)
        {
            Vector3 dir = Quaternion.Euler(0f, yaw, 0f) * Vector3.forward;
            Vector3 end = Eye + dir * settings.range;
            Character hit = null;
            if (Physics.Raycast(Eye, dir, out var info, settings.range, ~0, QueryTriggerInteraction.Ignore))
            {
                end = info.point;
                hit = info.collider.GetComponentInParent<Character>();
                if (hit != null && (hit == this || !hit.Alive)) hit = null;
            }
            if (tracer != null)
            {
                tracer.SetPosition(0, Eye); tracer.SetPosition(1, end);
                tracer.enabled = true; tracerUntil = Time.time + 0.05f;
            }
            if (hit != null) hit.TakeDamage(settings.damage, this);
            return hit;
        }

        public void TakeDamage(float amount, Character attacker)
        {
            if (!Alive) return;
            lastHitAt = Time.time;
            Health = Mathf.Max(0f, Health - amount);
            if (!Alive)
            {
                SetVisible(false);
                Died?.Invoke(this, attacker);
            }
        }

        public void Respawn(Vector3 position, float yaw)
        {
            transform.SetPositionAndRotation(position, Quaternion.Euler(0f, yaw, 0f));
            Health = settings.maxHealth;
            SetVisible(true);
        }

        void SetVisible(bool on)
        {
            body.enabled = on;
            foreach (var r in renderers) r.enabled = on;
            if (tracer != null && !on) tracer.enabled = false;
        }
    }
}
