using System.Collections.Generic;
using UnityEngine;
using UnityEngine.Rendering;

namespace Breakpoint.Game.Visual
{
    /// <summary>Üç ince iğne burgu çizerek hedefte birleşir; çarpınca buz çiçeği açar, sonra dağılır.</summary>
    public sealed class ShotClaudeB : ShotVariant
    {
        const float MaxTravel = 0.2f, TailTime = 0.04f, ImpactLife = 0.34f;
        const int Needles = 3, TailSteps = 6;

        public override float Duration => 0.56f;

        readonly List<Vector3> vertices = new List<Vector3>();
        readonly List<Color> colors = new List<Color>();
        readonly List<int> triangles = new List<int>();
        Mesh mesh;
        Material material;
        Vector3 from, to, direction, side, up;
        Color team, pale;
        float distance, speed, travel, seed;
        bool hit;

        public override void Init(Vector3 from, Vector3 to, Color team, bool hit)
        {
            this.from = from;
            this.to = to;
            this.team = team;
            this.hit = hit;
            pale = Color.Lerp(team, Color.white, 0.6f);
            distance = Vector3.Distance(from, to);
            direction = distance > 0.001f ? (to - from) / distance : Vector3.forward;
            side = Vector3.Cross(direction, Vector3.up).normalized;
            if (side.sqrMagnitude < 0.01f) side = Vector3.right;
            up = Vector3.Cross(side, direction);
            speed = Mathf.Max(80f, distance / MaxTravel);
            travel = distance / speed;
            seed = from.z * 5.31f + to.x * 2.17f + to.z;

            var node = new GameObject("Ice needles");
            node.transform.SetParent(transform, false);
            node.transform.SetPositionAndRotation(Vector3.zero, Quaternion.identity); // köşeler dünya uzayında
            mesh = new Mesh { name = "Ice needles" };
            mesh.MarkDynamic();
            node.AddComponent<MeshFilter>().sharedMesh = mesh;

            Shader shader = Shader.Find("Universal Render Pipeline/Particles/Unlit");
            if (shader == null) shader = Shader.Find("Sprites/Default");
            material = new Material(shader) { name = "Ice needles" };
            if (material.HasProperty("_Surface"))
            {
                WinterParticles.SetTransparent(material, BlendMode.OneMinusSrcAlpha);
                material.SetFloat("_Cull", (float)CullMode.Off);
            }
            var meshRenderer = node.AddComponent<MeshRenderer>();
            meshRenderer.sharedMaterial = material;
            meshRenderer.shadowCastingMode = ShadowCastingMode.Off;
            meshRenderer.receiveShadows = false;
        }

        public override void Render(float age)
        {
            vertices.Clear();
            colors.Clear();
            triangles.Clear();
            if (age >= 0f && age < Duration)
            {
                Muzzle(age);
                Volley(age);
                if (hit && age >= travel) Bloom(age - travel);
            }
            mesh.Clear();
            mesh.SetVertices(vertices);
            mesh.SetColors(colors);
            mesh.SetTriangles(triangles, 0);
        }

        // Asa ucunda açılan altıgen don halkası.
        void Muzzle(float age)
        {
            float k = age / 0.1f;
            if (k >= 1f) return;
            Ring(from + direction * 0.1f, side, up, 0.15f + 0.3f * k, 0.12f * (1f - k), team, 1f - k * k);
            Shard(from + direction * 0.4f, direction, 0.45f, 0.12f * (1f - k), pale, 1f - k);
        }

        void Volley(float age)
        {
            for (int n = 0; n < Needles; n++)
            {
                if (age < travel)
                {
                    Vector3 tip = Path(n, age);
                    Vector3 axis = (tip - Path(n, age - 0.004f)).normalized;
                    if (axis.sqrMagnitude < 0.5f) axis = direction;
                    Shard(tip, axis, 0.6f, 0.065f, n == 0 ? pale : team, 1f);
                }
                // Kısa, pürüzlü kuyruk: iğnenin biraz önce geçtiği yer.
                for (int i = 0; i < TailSteps; i++)
                {
                    float newer = age - TailTime * i / TailSteps;
                    float older = age - TailTime * (i + 1) / TailSteps;
                    if (older < 0f || newer > travel) continue;
                    float fade = 1f - (float)i / TailSteps;
                    Vector3 a = Path(n, newer) + Jitter(n, i);
                    Vector3 b = Path(n, older) + Jitter(n, i + 1);
                    Vector3 width = Vector3.Cross(b - a, Vector3.up).normalized * (0.05f * fade);
                    Triangle(a - width, a + width, b, team, 0.85f * fade);
                }
            }
        }

        Vector3 Path(int needle, float time)
        {
            float along = Mathf.Clamp(speed * time, 0f, distance);
            float p = distance > 0.001f ? along / distance : 1f;
            float angle = needle * Mathf.PI * 2f / Needles + along * 0.7f + seed;
            float radius = 0.38f * Mathf.Sin(Mathf.PI * p);
            return from + direction * along + (side * Mathf.Cos(angle) + up * Mathf.Sin(angle)) * radius;
        }

        Vector3 Jitter(int needle, int i) => Random3(needle * 20 + i) * (0.015f * i);

        void Bloom(float time)
        {
            float k = time / ImpactLife;
            if (k >= 1f) return;
            Vector3 contact = to - direction * 0.12f;
            float grow = Mathf.Clamp01(time / 0.05f);
            float shatter = Mathf.Clamp01((k - 0.45f) / 0.55f);

            // Dikenler önce fırlar, sonra kökünden kopup dışarı savrulur.
            for (int i = 0; i < 8; i++)
            {
                Vector3 ray = (Random3(i + 100) - direction * 0.8f + Vector3.up * 0.35f).normalized;
                float length = (0.45f + Hash(i + 140) * 0.45f) * grow * (1f - shatter * 0.55f);
                Vector3 tip = contact + ray * (length + shatter * 0.7f) + Vector3.down * (shatter * shatter * 0.6f);
                Shard(tip, ray, length, 0.11f * (1f - shatter), i % 3 == 0 ? pale : team, 1f - shatter * shatter);
            }
            float ease = 1f - (1f - k) * (1f - k);
            Ring(contact, Vector3.right, Vector3.forward, 0.25f + 0.65f * ease, 0.22f * (1f - k), pale, 0.6f * (1f - k));
        }

        void Ring(Vector3 center, Vector3 a, Vector3 b, float radius, float thickness, Color color, float alpha)
        {
            for (int i = 0; i < 6; i++)
            {
                float p = i * Mathf.PI / 3f, q = p + Mathf.PI / 3f;
                Vector3 r0 = a * Mathf.Cos(p) + b * Mathf.Sin(p);
                Vector3 r1 = a * Mathf.Cos(q) + b * Mathf.Sin(q);
                float jag = radius * (0.85f + Hash(i + 300) * 0.35f);
                Triangle(center + r0 * radius, center + r1 * radius, center + (r0 + r1).normalized * (jag + thickness), color, alpha);
                Triangle(center + r0 * radius, center + r1 * radius, center + (r0 + r1) * 0.5f * (radius - thickness), color, alpha * 0.6f);
            }
        }

        float Hash(int i) => Mathf.Repeat(Mathf.Sin(i * 12.9898f + seed) * 43758.547f, 1f);

        Vector3 Random3(int i) => new Vector3(Hash(i) - 0.5f, Hash(i + 317) - 0.5f, Hash(i + 631) - 0.5f) * 2f;

        // Dört yüzlü uçtan uca kristal; her yüz ayrı tonda, düz yüzeyli görünsün.
        void Shard(Vector3 tip, Vector3 axis, float length, float radius, Color color, float alpha)
        {
            if (length <= 0f || radius <= 0f || alpha <= 0f) return;
            Vector3 a = Vector3.Cross(axis, Vector3.up).normalized;
            if (a.sqrMagnitude < 0.01f) a = Vector3.right;
            Vector3 b = Vector3.Cross(a, axis);
            Vector3 tail = tip - axis * length, middle = tip - axis * (length * 0.3f);
            for (int i = 0; i < 4; i++)
            {
                float p = i * Mathf.PI * 0.5f, q = p + Mathf.PI * 0.5f;
                Vector3 v0 = middle + (a * Mathf.Cos(p) + b * Mathf.Sin(p)) * radius;
                Vector3 v1 = middle + (a * Mathf.Cos(q) + b * Mathf.Sin(q)) * radius;
                Triangle(tip, v0, v1, color, alpha);
                Triangle(tail, v1, v0, color, alpha);
            }
        }

        void Triangle(Vector3 p0, Vector3 p1, Vector3 p2, Color color, float alpha)
        {
            Vector3 normal = Vector3.Cross(p1 - p0, p2 - p0).normalized;
            float light = Mathf.Abs(Vector3.Dot(normal, new Vector3(0.36f, 0.86f, 0.36f)));
            Color shaded = color * (0.62f + 0.5f * light);
            if (QualitySettings.activeColorSpace == ColorSpace.Linear) shaded = shaded.linear;
            shaded.a = alpha;
            for (int i = 0; i < 3; i++)
            {
                triangles.Add(vertices.Count + i);
                colors.Add(shaded);
            }
            vertices.Add(p0);
            vertices.Add(p1);
            vertices.Add(p2);
        }

        void OnDestroy()
        {
            if (mesh != null) Destroy(mesh);
            if (material != null) Destroy(material);
        }
    }
}
