using System.Collections.Generic;
using UnityEngine;
using UnityEngine.Rendering;

namespace Breakpoint.Game.Visual
{
    /// <summary>Tek iri buz kıymığı: arkasında kırıntılar bırakır, hedefte parçalanıp yere dökülür.</summary>
    public sealed class ShotClaudeA : ShotVariant
    {
        const float MaxTravel = 0.2f, CrumbLife = 0.07f, CrumbGap = 0.55f, ImpactLife = 0.33f;

        public override float Duration => 0.55f;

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
            speed = Mathf.Max(90f, distance / MaxTravel);
            travel = distance / speed;
            seed = from.x * 7.13f + to.z * 3.71f + to.x;
            if (mesh != null) return; // havuzdan tekrar kullanım

            var node = new GameObject("Ice splinter");
            node.transform.SetParent(transform, false);
            node.transform.SetPositionAndRotation(Vector3.zero, Quaternion.identity); // köşeler dünya uzayında
            mesh = new Mesh { name = "Ice splinter" };
            mesh.MarkDynamic();
            node.AddComponent<MeshFilter>().sharedMesh = mesh;

            Shader shader = Shader.Find("Universal Render Pipeline/Particles/Unlit");
            if (shader == null) shader = Shader.Find("Sprites/Default");
            material = new Material(shader) { name = "Ice splinter" };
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
                Wake(age);
                if (age < travel)
                {
                    float head = speed * age;
                    float length = Mathf.Min(1.1f, head + 0.3f);
                    Shard(from + direction * head, direction, length, 0.13f, team, 1f);
                    Shard(from + direction * (head + 0.08f), direction, length * 0.55f, 0.065f, pale, 1f);
                }
                else if (hit) Impact(age - travel);
            }
            mesh.Clear();
            mesh.SetVertices(vertices);
            mesh.SetColors(colors);
            mesh.SetTriangles(triangles, 0);
        }

        void Muzzle(float age)
        {
            float k = age / 0.09f;
            if (k >= 1f) return;
            for (int i = 0; i < 6; i++)
            {
                float angle = i * Mathf.PI / 3f + seed;
                Vector3 ray = (side * Mathf.Cos(angle) + up * Mathf.Sin(angle) + direction * 0.7f).normalized;
                float length = (i % 2 == 0 ? 0.55f : 0.35f) * (0.6f + k * 0.4f);
                Shard(from + ray * length, ray, length, 0.07f * (1f - k), i % 2 == 0 ? team : pale, 1f - k * k);
            }
        }

        void Wake(float age)
        {
            for (int i = 1; i * CrumbGap < distance; i++)
            {
                float along = i * CrumbGap;
                float k = (age - along / speed) / CrumbLife;
                if (k < 0f || k >= 1f) continue;
                Vector3 offset = side * (Hash(i) - 0.5f) * 0.35f + up * (Hash(i + 40) - 0.5f) * 0.25f;
                Vector3 position = from + direction * along + offset * (0.5f + k) + Vector3.down * (k * 0.12f);
                Vector3 axis = (direction + offset * 2f).normalized;
                Shard(position, axis, 0.3f * (1f - k * 0.6f), 0.055f * (1f - k), Hash(i + 80) < 0.65f ? team : pale, 1f - k);
            }
        }

        void Impact(float time)
        {
            float k = time / ImpactLife;
            if (k >= 1f) return;
            Vector3 contact = to - direction * 0.1f;
            float ease = 1f - (1f - k) * (1f - k);

            // Buğu: büyüyüp solan soluk kristaller.
            for (int i = 0; i < 5; i++)
            {
                Vector3 offset = Random3(i + 200);
                float size = (0.18f + 0.3f * ease) * (0.7f + Hash(i + 210) * 0.5f);
                Shard(contact + offset * (0.15f + 0.35f * ease) + offset.normalized * size * 0.5f,
                    offset.normalized, size, size * 0.45f, pale, 0.45f * (1f - k));
            }
            for (int i = 0; i < 11; i++)
            {
                Vector3 velocity = Random3(i + 100) * 3.2f - direction * 2.2f + Vector3.up * 1.8f;
                Vector3 position = contact + velocity * time + Vector3.down * (9f * time * time);
                Vector3 axis = Quaternion.AngleAxis(time * (500f + i * 70f), Random3(i + 130)) * velocity.normalized;
                Shard(position, axis, (0.28f + Hash(i + 160) * 0.22f) * (1f - k * 0.5f), 0.085f * (1f - k),
                    i % 3 == 0 ? pale : team, 1f - k * k);
            }
        }

        float Hash(int i) => Mathf.Repeat(Mathf.Sin(i * 12.9898f + seed) * 43758.547f, 1f);

        Vector3 Random3(int i) => new Vector3(Hash(i) - 0.5f, Hash(i + 317) - 0.5f, Hash(i + 631) - 0.5f) * 2f;

        // Dört yüzlü uçtan uca kristal; her yüz ayrı tonda, düz yüzeyli görünsün.
        void Shard(Vector3 tip, Vector3 axis, float length, float radius, Color color, float alpha)
        {
            if (radius <= 0f || alpha <= 0f) return;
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
