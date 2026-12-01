using UnityEngine;

namespace Breakpoint.Game
{
    // Sole caller of Character.TurnTowards and Character.Fire.
    public sealed class BotAim
    {
        public float Skill { get; } // ground truth, never emitted

        readonly Character self;
        readonly GameSettings settings;
        readonly Cheat cheat;
        readonly System.Random rng;
        readonly float baseReaction, baseTurnSpeed, baseAimError;

        float lastSeenSince = float.NaN;
        float acquisitionNoise = 1f;
        float nextFire;

        public BotAim(Character self, GameSettings settings, Cheat cheat, float skill, System.Random rng)
        {
            this.self = self;
            this.settings = settings;
            this.cheat = cheat;
            Skill = skill;
            this.rng = rng;

            // Per-bot noise on top of skill, so equal skill does not mean identical bots.
            baseReaction = Mathf.Lerp(settings.reactionTime.x, settings.reactionTime.y, skill) * Noise(0.1f);
            baseTurnSpeed = Mathf.Lerp(settings.turnSpeed.x, settings.turnSpeed.y, skill) * Noise(0.1f);
            baseAimError = Mathf.Lerp(settings.aimErrorDeg.x, settings.aimErrorDeg.y, skill) * Noise(0.1f);
        }

        public void AimAndFire(Character target, float seenSince, float dt)
        {
            float now = Time.time;
            bool cheating = cheat != null && cheat.IsOn(now);
            float turnSpeed = baseTurnSpeed * (cheating ? cheat.turnScale : 1f);
            float reaction = baseReaction * (cheating ? cheat.reactionScale : 1f);
            float aimError = baseAimError * (cheating ? cheat.errorScale : 1f);

            if (seenSince != lastSeenSince)
            {
                lastSeenSince = seenSince;
                acquisitionNoise = Noise(0.15f);
            }

            float remaining = self.TurnTowards(YawTo(target.transform.position), turnSpeed, dt);
            if (remaining < 3f && now >= seenSince + reaction * acquisitionNoise && now >= nextFire)
            {
                nextFire = now + settings.fireInterval;
                self.Fire(self.Yaw + Gaussian() * aimError);
            }
        }

        public void LookTowards(Vector3 point, float dt)
        {
            Vector3 d = point - self.transform.position;
            d.y = 0f;
            if (d.sqrMagnitude < 0.05f * 0.05f) return;
            float turnSpeed = baseTurnSpeed * (cheat != null && cheat.IsOn(Time.time) ? cheat.turnScale : 1f);
            self.TurnTowards(Mathf.Atan2(d.x, d.z) * Mathf.Rad2Deg, turnSpeed, dt);
        }

        float YawTo(Vector3 p)
        {
            Vector3 d = p - self.transform.position;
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
