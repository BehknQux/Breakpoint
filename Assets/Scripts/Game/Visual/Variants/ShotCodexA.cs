using System.Collections.Generic;
using UnityEngine;
using UnityEngine.Rendering;

namespace Breakpoint.Game.Visual
{
    public sealed class ShotCodexA : ShotVariant
    {
        readonly MeshRenderer[] wake = new MeshRenderer[5];
        readonly MeshRenderer[] chips = new MeshRenderer[6];
        readonly MeshRenderer[] frost = new MeshRenderer[3];
        CodexShotGeometry geometry;
        MeshRenderer lance, flash;
        Vector3 origin, target, direction, side, up;
        Quaternion heading;
        Color teamIce, paleIce;
        float distance, flight;
        bool hit;

        public override float Duration => 0.51f;

        public override void Init(Vector3 from, Vector3 to, Color team, bool hit)
        {
            geometry?.Dispose();
            geometry = null;
            Shader shader = Shader.Find("Universal Render Pipeline/Unlit");
            if (shader == null) return;

            origin = from;
            target = to;
            distance = Vector3.Distance(from, to);
            flight = distance > 0.01f ? Mathf.Clamp(distance / 360f, 0.028f, 0.20f) : 0f;
            direction = distance > 0.0001f ? (to - from) / distance : Vector3.forward;
            heading = Quaternion.LookRotation(direction,
                Mathf.Abs(direction.y) > 0.98f ? Vector3.forward : Vector3.up);
            side = heading * Vector3.right;
            up = heading * Vector3.up;
            teamIce = Color.Lerp(team, new Color(0.27f, 0.49f, 0.68f), 0.16f);
            paleIce = Color.Lerp(teamIce, new Color(0.76f, 0.91f, 1f), 0.48f);
            this.hit = hit;

            geometry = new CodexShotGeometry(transform, shader);
            lance = geometry.Facet("Ice lance");
            flash = geometry.Facet("Muzzle crystal");
            for (int i = 0; i < wake.Length; i++) wake[i] = geometry.Facet("Frost sliver");
            if (hit)
            {
                for (int i = 0; i < chips.Length; i++) chips[i] = geometry.Facet("Shatter chip");
                for (int i = 0; i < frost.Length; i++) frost[i] = geometry.Puff("Contact frost");
            }
            Render(0f);
        }

        public override void Render(float age)
        {
            if (geometry == null) return;
            if (!geometry.Show(age >= 0f && age < Duration)) return;

            float muzzle = age / 0.065f;
            float muzzleSize = Mathf.Lerp(0.55f, 1.2f, muzzle);
            geometry.Draw(flash, origin, heading * Quaternion.Euler(0, 0, 35f),
                new Vector3(0.23f, 0.17f, 0.18f) * muzzleSize, paleIce, 1f - muzzle);

            bool flying = age < flight;
            float traveled = flight > 0f ? distance * Mathf.Clamp01(age / flight) : 0f;
            Vector3 head = origin + direction * traveled;
            geometry.Draw(lance, head, heading, new Vector3(0.125f, 0.115f, 0.36f),
                teamIce, flying ? 1f : 0f);

            float wakeLength = Mathf.Min(0.94f, distance * 0.47f);
            float wakeFade = 1f - Mathf.Max(0f, age - flight) / 0.045f;
            for (int i = 0; i < wake.Length; i++)
            {
                float lag = wakeLength * (i + 1f) / (wake.Length + 1);
                float width = 0.044f - i * 0.005f;
                float offset = (i % 2 == 0 ? 1f : -1f) * (0.022f + i * 0.012f);
                Vector3 position = head - direction * lag + side * offset;
                geometry.Draw(wake[i], position, heading * Quaternion.Euler(i * 13f, offset * 280f, 0),
                    new Vector3(width, width, Mathf.Min(0.12f, wakeLength * 0.18f)),
                    paleIce, traveled > lag + 0.03f ? wakeFade * (0.84f - i * 0.12f) : 0f);
            }

            if (!hit) return;
            float contactAge = age - flight;
            float t = Mathf.Max(0f, contactAge);
            float contact = contactAge >= 0f ? 1f : 0f;
            Vector3 center = target - direction * Mathf.Min(0.075f, distance * 0.5f);
            for (int i = 0; i < chips.Length; i++)
            {
                float angle = i * 2.399963f;
                Vector3 radial = side * Mathf.Cos(angle) + up * Mathf.Sin(angle);
                Vector3 velocity = radial * (0.9f + (i % 3) * 0.3f) - direction * 0.95f + Vector3.up * 0.45f;
                Vector3 position = center + velocity * t + Vector3.down * (2.5f * t * t);
                Quaternion spin = heading * Quaternion.Euler(i * 47f + t * 620f, i * 71f, t * 460f);
                geometry.Draw(chips[i], position, spin, new Vector3(0.058f, 0.047f, 0.15f),
                    i % 2 == 0 ? teamIce : paleIce, contact * (1f - t / (0.13f + i * 0.012f)));
            }

            for (int i = 0; i < frost.Length; i++)
            {
                float life = Mathf.Clamp01(t / 0.26f);
                Vector3 drift = side * ((i - 1) * 0.21f) + Vector3.up * 0.32f - direction * 0.18f;
                float size = Mathf.Lerp(0.13f, 0.39f, life);
                geometry.Draw(frost[i], center + Vector3.up * 0.035f + drift * life,
                    Quaternion.Euler(0, i * 36f, 0), new Vector3(size, size * 0.68f, size),
                    paleIce, contact * 0.58f * (1f - life));
            }
        }

        void OnDestroy() => geometry?.Dispose();
    }

    internal sealed class CodexShotGeometry
    {
        static readonly int BaseColor = Shader.PropertyToID("_BaseColor");
        static readonly int ColorId = Shader.PropertyToID("_Color");
        readonly GameObject root;
        readonly Material facets, mist;
        readonly Texture2D palette, softDisc;
        readonly Mesh crystal, puff;
        readonly List<Mesh> extraMeshes = new List<Mesh>();
        readonly MaterialPropertyBlock tint = new MaterialPropertyBlock();

        internal CodexShotGeometry(Transform parent, Shader shader)
        {
            root = new GameObject("Ice shot");
            root.transform.SetParent(parent, false);
            palette = new Texture2D(4, 1, TextureFormat.RGBA32, false, true)
            {
                name = "Ice facet colors",
                filterMode = FilterMode.Point,
                wrapMode = TextureWrapMode.Clamp
            };
            palette.SetPixels(new[]
            {
                new Color(0.49f, 0.49f, 0.49f), new Color(0.67f, 0.67f, 0.67f),
                new Color(0.84f, 0.84f, 0.84f), Color.white
            });
            palette.Apply(false, true);
            softDisc = CreateSoftDisc();
            facets = CreateMaterial(shader, palette, CullMode.Back);
            mist = CreateMaterial(shader, softDisc, CullMode.Off);
            crystal = CreateCrystal();
            puff = CreatePuff();
        }

        internal bool Show(bool visible)
        {
            root.SetActive(visible);
            return visible;
        }

        internal MeshRenderer Facet(string name) => CreateRenderer(name, crystal, facets);
        internal MeshRenderer Puff(string name) => CreateRenderer(name, puff, mist);

        internal MeshRenderer CustomFacet(string name, Mesh mesh)
        {
            extraMeshes.Add(mesh);
            return CreateRenderer(name, mesh, facets);
        }

        internal void Draw(MeshRenderer renderer, Vector3 position, Quaternion rotation,
            Vector3 scale, Color color, float alpha)
        {
            renderer.enabled = alpha > 0f;
            if (!renderer.enabled) return;
            renderer.transform.SetPositionAndRotation(position, rotation);
            renderer.transform.localScale = scale;
            color.a = Mathf.Clamp01(alpha);
            tint.SetColor(BaseColor, color);
            tint.SetColor(ColorId, color);
            renderer.SetPropertyBlock(tint);
        }

        internal void Dispose()
        {
            root.SetActive(false);
            Object.Destroy(root);
            Object.Destroy(facets);
            Object.Destroy(mist);
            Object.Destroy(palette);
            Object.Destroy(softDisc);
            Object.Destroy(crystal);
            Object.Destroy(puff);
            foreach (Mesh mesh in extraMeshes) Object.Destroy(mesh);
        }

        MeshRenderer CreateRenderer(string name, Mesh mesh, Material material)
        {
            var node = new GameObject(name);
            node.transform.SetParent(root.transform, false);
            node.AddComponent<MeshFilter>().sharedMesh = mesh;
            var renderer = node.AddComponent<MeshRenderer>();
            renderer.sharedMaterial = material;
            renderer.shadowCastingMode = ShadowCastingMode.Off;
            renderer.receiveShadows = false;
            renderer.enabled = false;
            return renderer;
        }

        static Material CreateMaterial(Shader shader, Texture2D texture, CullMode cull)
        {
            var material = new Material(shader) { mainTexture = texture };
            WinterParticles.SetTransparent(material, BlendMode.OneMinusSrcAlpha);
            material.SetFloat("_Cull", (float)cull);
            return material;
        }

        static Texture2D CreateSoftDisc()
        {
            const int size = 16;
            var texture = new Texture2D(size, size, TextureFormat.RGBA32, false, true)
            {
                name = "Soft frost",
                wrapMode = TextureWrapMode.Clamp
            };
            var pixels = new Color32[size * size];
            for (int y = 0; y < size; y++)
            for (int x = 0; x < size; x++)
            {
                Vector2 p = new Vector2(x + 0.5f, y + 0.5f) * (2f / size) - Vector2.one;
                float opacity = Mathf.SmoothStep(0f, 1f, Mathf.Clamp01(1f - p.magnitude * 1.08f));
                pixels[y * size + x] = new Color32(255, 255, 255, (byte)(opacity * 255f));
            }
            texture.SetPixels32(pixels);
            texture.Apply(false, true);
            return texture;
        }

        static Mesh CreateCrystal()
        {
            var vertices = new List<Vector3>();
            var uv = new List<Vector2>();
            Vector3 tip = new Vector3(0.07f, 0f, 0.58f);
            Vector3 heel = new Vector3(-0.13f, 0.08f, -0.42f);
            Vector3[] belt =
            {
                new Vector3(0.50f, 0f, -0.15f), new Vector3(0.06f, 0.49f, -0.03f),
                new Vector3(-0.49f, 0.02f, -0.12f), new Vector3(-0.06f, -0.44f, -0.18f)
            };
            for (int i = 0; i < belt.Length; i++)
            {
                Vector3 next = belt[(i + 1) % belt.Length];
                Face(vertices, uv, belt[i], next, tip, (i + 1) % 4);
                Face(vertices, uv, next, belt[i], heel, i);
            }
            return FinishFacets("Ice crystal", vertices, uv);
        }

        static Mesh CreatePuff()
        {
            var vertices = new Vector3[12];
            var uv = new Vector2[12];
            var indices = new int[18];
            Vector3[] across = { Vector3.right, Vector3.right, Vector3.forward };
            Vector3[] along = { Vector3.forward, Vector3.up, Vector3.up };
            for (int i = 0; i < across.Length; i++)
            {
                int v = i * 4;
                Vector3 x = across[i] * 0.5f;
                Vector3 y = along[i] * 0.5f;
                vertices[v] = -x - y;
                vertices[v + 1] = x - y;
                vertices[v + 2] = x + y;
                vertices[v + 3] = -x + y;
                uv[v] = Vector2.zero;
                uv[v + 1] = Vector2.right;
                uv[v + 2] = Vector2.one;
                uv[v + 3] = Vector2.up;
                int t = i * 6;
                indices[t] = v;
                indices[t + 1] = v + 1;
                indices[t + 2] = v + 2;
                indices[t + 3] = v;
                indices[t + 4] = v + 2;
                indices[t + 5] = v + 3;
            }
            return new Mesh { name = "Frost billow", vertices = vertices, uv = uv, triangles = indices };
        }

        internal static void Face(List<Vector3> vertices, List<Vector2> uv,
            Vector3 a, Vector3 b, Vector3 c, int shade)
        {
            vertices.Add(a);
            vertices.Add(b);
            vertices.Add(c);
            Vector2 sample = new Vector2((shade + 0.5f) / 4f, 0.5f);
            uv.Add(sample);
            uv.Add(sample);
            uv.Add(sample);
        }

        internal static Mesh FinishFacets(string name, List<Vector3> vertices, List<Vector2> uv)
        {
            var indices = new int[vertices.Count];
            for (int i = 0; i < indices.Length; i++) indices[i] = i;
            var mesh = new Mesh { name = name };
            mesh.SetVertices(vertices);
            mesh.SetUVs(0, uv);
            mesh.SetTriangles(indices, 0);
            return mesh;
        }
    }
}
