using System.Collections.Generic;
using UnityEngine;

namespace Breakpoint.Game.Visual
{
    public sealed class ShotCodexB : ShotVariant
    {
        readonly MeshRenderer[] muzzle = new MeshRenderer[3];
        readonly MeshRenderer[] wake = new MeshRenderer[6];
        readonly MeshRenderer[] crown = new MeshRenderer[7];
        readonly MeshRenderer[] frost = new MeshRenderer[4];
        CodexShotGeometry geometry;
        MeshRenderer crescent;
        Vector3 origin, target, direction, side, up;
        Quaternion heading;
        Color teamIce, frostColor;
        float distance, flight;
        bool hit;

        public override float Duration => 0.55f;

        public override void Init(Vector3 from, Vector3 to, Color team, bool hit)
        {
            geometry?.Dispose();
            geometry = null;
            Shader shader = Shader.Find("Universal Render Pipeline/Unlit");
            if (shader == null) return;

            origin = from;
            target = to;
            distance = Vector3.Distance(from, to);
            flight = distance > 0.01f ? Mathf.Clamp(distance / 265f, 0.048f, 0.22f) : 0f;
            direction = distance > 0.0001f ? (to - from) / distance : Vector3.forward;
            heading = Quaternion.LookRotation(direction,
                Mathf.Abs(direction.y) > 0.98f ? Vector3.forward : Vector3.up);
            side = heading * Vector3.right;
            up = heading * Vector3.up;
            teamIce = Color.Lerp(team, new Color(0.24f, 0.43f, 0.61f), 0.15f);
            frostColor = Color.Lerp(teamIce, new Color(0.67f, 0.88f, 1f), 0.46f);
            this.hit = hit;

            geometry = new CodexShotGeometry(transform, shader);
            crescent = geometry.CustomFacet("Ice crescent", CreateCrescent());
            for (int i = 0; i < muzzle.Length; i++) muzzle[i] = geometry.Facet("Muzzle frost petal");
            for (int i = 0; i < wake.Length; i++) wake[i] = geometry.Facet("Curling frost");
            if (hit)
            {
                for (int i = 0; i < crown.Length; i++) crown[i] = geometry.Facet("Shatter crown");
                for (int i = 0; i < frost.Length; i++) frost[i] = geometry.Puff("Rolling frost");
            }
            Render(0f);
        }

        public override void Render(float age)
        {
            if (geometry == null) return;
            if (!geometry.Show(age >= 0f && age < Duration)) return;

            float flash = Mathf.Clamp01(age / 0.075f);
            for (int i = 0; i < muzzle.Length; i++)
            {
                Vector3 outward = Radial(i * 2.094395f + 0.35f);
                Quaternion tilt = Quaternion.LookRotation(outward + direction * 0.38f, direction);
                geometry.Draw(muzzle[i], origin + outward * (0.04f + 0.12f * flash), tilt,
                    new Vector3(0.065f, 0.058f, 0.15f), i == 1 ? teamIce : frostColor, 1f - flash);
            }

            float progress = flight > 0f ? Mathf.Clamp01(age / flight) : 0f;
            float traveled = distance * progress;
            Vector3 head = origin + direction * traveled;
            float phase = age * 32f;
            Quaternion roll = heading * Quaternion.Euler(24f * Mathf.Sin(phase), phase * Mathf.Rad2Deg, 24f);
            geometry.Draw(crescent, head, roll, Vector3.one, teamIce, age < flight ? 1f : 0f);

            float wakeReach = Mathf.Min(0.82f, distance * 0.46f);
            float wakeFade = 1f - Mathf.Max(0f, age - flight) / 0.075f;
            for (int i = 0; i < wake.Length; i++)
            {
                float along = (i + 1f) / (wake.Length + 1);
                float lag = wakeReach * along;
                Vector3 curl = Radial(phase - along * 5.4f);
                Vector3 position = head - direction * lag + curl * (0.062f + along * 0.10f);
                Quaternion tilt = Quaternion.LookRotation(Vector3.Cross(direction, curl), direction);
                float size = 0.079f - along * 0.032f;
                geometry.Draw(wake[i], position, tilt, new Vector3(size * 0.7f, size * 0.4f, size),
                    i % 2 == 0 ? frostColor : teamIce,
                    traveled > lag + 0.015f ? wakeFade * (0.94f - along * 0.78f) : 0f);
            }

            if (hit) DrawContact(age - flight);
        }

        Vector3 Radial(float angle) => side * Mathf.Cos(angle) + up * Mathf.Sin(angle);

        void DrawContact(float age)
        {
            Vector3 center = target - direction * Mathf.Min(0.085f, distance * 0.5f);
            for (int i = 0; i < crown.Length; i++)
            {
                float chipAge = age - i * 0.008f;
                float progress = Mathf.Clamp01(chipAge / 0.185f);
                float spread = 1f - (1f - progress) * (1f - progress);
                Vector3 radial = Radial(0.6f + i * 0.79f + spread * 0.42f);
                Vector3 position = center + radial * (0.035f + spread * (0.19f + i % 3 * 0.032f))
                    - direction * (0.05f * spread) + Vector3.up * (0.055f * spread);
                Vector3 tilt = radial - direction * (0.8f - 0.62f * spread);
                geometry.Draw(crown[i], position, Quaternion.LookRotation(tilt, direction),
                    new Vector3(0.071f, 0.048f, (0.17f - i % 3 * 0.025f) * (1f - progress * 0.5f)),
                    i % 3 == 0 ? teamIce : frostColor, chipAge >= 0f ? 1f - progress : 0f);
            }

            for (int i = 0; i < frost.Length; i++)
            {
                float puffAge = age - i * 0.016f;
                float progress = Mathf.Clamp01(puffAge / 0.25f);
                Vector3 drift = Radial(i * 1.48f + progress * 1.5f) * (0.04f + 0.14f * progress);
                Vector3 position = center + drift + Vector3.up * (0.03f + 0.13f * progress);
                float size = Mathf.Lerp(0.12f, 0.34f, progress);
                geometry.Draw(frost[i], position, Quaternion.Euler(0, i * 32f + progress * 50f, 0),
                    new Vector3(size, size * 0.66f, size), frostColor,
                    puffAge >= 0f ? 0.52f * (1f - progress) : 0f);
            }
        }

        static Mesh CreateCrescent()
        {
            const int segments = 7;
            var vertices = new List<Vector3>();
            var uv = new List<Vector2>();
            var rings = new Vector3[segments + 1, 4];
            for (int i = 0; i <= segments; i++)
            {
                float fraction = i / (float)segments;
                float angle = Mathf.Lerp(-133f, 109f, fraction) * Mathf.Deg2Rad;
                float taper = Mathf.Sin(fraction * Mathf.PI);
                Vector3 radial = new Vector3(Mathf.Cos(angle), 0f, Mathf.Sin(angle));
                Vector3 center = radial * 0.132f - Vector3.right * 0.035f;
                rings[i, 0] = center + radial * (0.007f + 0.049f * taper);
                rings[i, 1] = center + Vector3.up * (0.004f + 0.037f * taper);
                rings[i, 2] = center - radial * (0.004f + 0.024f * taper);
                rings[i, 3] = center - Vector3.up * (0.004f + 0.027f * taper);
            }

            int[] shades = { 3, 2, 0, 1 };
            for (int i = 0; i < segments; i++)
            for (int edge = 0; edge < 4; edge++)
            {
                int next = (edge + 1) % 4;
                Vector3 a = rings[i, edge];
                Vector3 b = rings[i, next];
                Vector3 c = rings[i + 1, next];
                Vector3 d = rings[i + 1, edge];
                CodexShotGeometry.Face(vertices, uv, a, b, c, shades[edge]);
                CodexShotGeometry.Face(vertices, uv, a, c, d, shades[edge]);
            }

            CodexShotGeometry.Face(vertices, uv, rings[0, 0], rings[0, 2], rings[0, 1], 1);
            CodexShotGeometry.Face(vertices, uv, rings[0, 0], rings[0, 3], rings[0, 2], 1);
            CodexShotGeometry.Face(vertices, uv, rings[segments, 0], rings[segments, 1], rings[segments, 2], 2);
            CodexShotGeometry.Face(vertices, uv, rings[segments, 0], rings[segments, 2], rings[segments, 3], 2);
            return CodexShotGeometry.FinishFacets("Faceted ice crescent", vertices, uv);
        }

        void OnDestroy() => geometry?.Dispose();
    }
}
