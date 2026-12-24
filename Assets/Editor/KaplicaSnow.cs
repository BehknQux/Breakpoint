using System;
using System.Collections.Generic;
using System.Linq;
using UnityEditor;
using UnityEngine;
using Object = UnityEngine.Object;

// Snow that lies on the map: drifts in the floor mesh plus a depth map the surface shader dusts floors and wall bases with.
// Drawn only. Probes the finished visuals, so every floor or plank area is covered without listing it.
public static partial class KaplicaBuilder
{
    const float SnowStep = 0.25f;
    const int SnowNodes = Size * 4 + 1;
    const int ProbeLayer = 31;
    const string SnowMapPath = "Assets/Art/Textures/kaplica_snow.asset";
    static readonly string[] DustedMaterials = { "stone", "stone_dark", "timber", "timber_dark" };

    sealed class SnowField
    {
        // Depth: 1 = deep snow, 0.5 = ragged edge, 0 = bare. Height is the drawn snow surface in metres.
        public readonly float[,] depth = new float[SnowNodes, SnowNodes];
        public readonly float[,] height = new float[SnowNodes, SnowNodes];

        public float HeightAt(float x, float z)
        {
            float gx = Mathf.Clamp(x / SnowStep, 0f, SnowNodes - 1.001f), gz = Mathf.Clamp(z / SnowStep, 0f, SnowNodes - 1.001f);
            int ix = (int)gx, iz = (int)gz;
            return Mathf.Lerp(Mathf.Lerp(height[ix, iz], height[ix + 1, iz], gx - ix),
                Mathf.Lerp(height[ix, iz + 1], height[ix + 1, iz + 1], gx - ix), gz - iz);
        }

        public Vector3 NormalAt(float x, float z)
        {
            const float reach = 0.2f;
            // Half strength: the flat floor sits just inside the brightest light band.
            return new Vector3(HeightAt(x - reach, z) - HeightAt(x + reach, z), 4f * reach,
                HeightAt(x, z - reach) - HeightAt(x, z + reach)).normalized;
        }
    }

    static SnowField LaySnow(char[,] grid, float[,] stream, Transform visuals)
    {
        var solid = new bool[SnowNodes, SnowNodes];
        var slab = new bool[SnowNodes, SnowNodes];
        var covered = new bool[SnowNodes, SnowNodes];
        var level = new float[SnowNodes, SnowNodes];
        ProbeVisuals(visuals, solid, slab, covered, level);

        // Joints between slabs are still slab, otherwise snow would well up indoors.
        for (int pass = 0; pass < 2; pass++)
        {
            var before = (bool[,])slab.Clone();
            Each((x, z) =>
            {
                if (before[x, z] || solid[x, z]) return;
                var beside = Around(x, z).Where(node => before[node.x, node.y]).ToList();
                if (beside.Count < 5) return;
                slab[x, z] = true;
                level[x, z] = beside.Average(node => level[node.x, node.y]);
            });
        }

        var water = new bool[SnowNodes, SnowNodes];
        var open = new bool[SnowNodes, SnowNodes];
        Each((x, z) =>
        {
            float wet = (stream[x / 2, z / 2] + stream[(x + 1) / 2, z / 2] + stream[x / 2, (z + 1) / 2]
                + stream[(x + 1) / 2, (z + 1) / 2]) * 0.25f;
            water[x, z] = wet > 0.5f && !slab[x, z];
            open[x, z] = !solid[x, z] && !slab[x, z] && !water[x, z];
        });

        float[,] fromSnow = Distance(open, solid), fromWall = Distance(solid, null), fromWater = Distance(water, null);
        var snow = new SnowField();
        Each((x, z) =>
        {
            float px = x * SnowStep, pz = z * SnowStep;
            float wall = Mathf.Min(fromWall[x, z], Mathf.Min(Mathf.Min(px, Size - px), Mathf.Min(pz, Size - pz)));
            float shore = Mathf.SmoothStep(0f, 1f, (fromWater[x, z] - 0.25f) / 0.75f);
            float patch = Patch(px, pz, 0.55f, 11f), wide = Patch(px, pz, 0.23f, 47f);
            // Snow gathers against walls, unevenly; the middle of a doorway stays thinner than its jambs.
            float heap = Mathf.Exp(-wall * wall / 0.3f) * Mathf.Lerp(0.25f, 1f, patch);

            if (!slab[x, z])
            {
                snow.depth[x, z] = shore;
                float lip = Around(x, z).Where(node => slab[node.x, node.y]).Select(node => level[node.x, node.y] + 0.035f)
                    .DefaultIfEmpty(0f).Max();
                snow.height[x, z] = Mathf.Max(lip, heap * 0.36f * shore);
                return;
            }

            float reach = covered[x, z] ? Mathf.Lerp(0.2f, 1.1f, patch * patch) : Mathf.Lerp(0.3f, 1.6f, patch);
            // Feet keep the middle of a way in thin: away from the jambs less snow gets through.
            reach *= Mathf.Lerp(1f, covered[x, z] ? 0.45f : 0.75f, Mathf.Clamp01((wall - 0.4f) / 0.6f));
            float creep = Mathf.Clamp01(1f - fromSnow[x, z] / (2f * reach));
            float gathered = heap * (covered[x, z] ? Mathf.Clamp01(1.4f - fromSnow[x, z]) : 1f);
            float dusting = covered[x, z] ? 0f : Mathf.Lerp(0.08f, 0.5f, wide);
            float amount = Mathf.Clamp01(Mathf.Max(creep, gathered, dusting) + creep * gathered * 0.5f);
            snow.depth[x, z] = amount;
            // Just below the surface it fills joints; it breaks through only where the shader already paints white.
            float rise = Mathf.Clamp((amount - 0.62f) * 0.22f, amount > 0.42f ? -0.006f : -0.05f, 0.07f) + gathered * 0.08f * amount;
            bool overWater = fromWater[x, z] < SnowStep * 1.5f;
            snow.height[x, z] = level[x, z] + (overWater ? -0.04f : rise);
        });

        // Wall cores take the value of the side they are nearest to.
        var known = new bool[SnowNodes, SnowNodes];
        Each((x, z) => known[x, z] = !solid[x, z]);
        for (int pass = 0; pass < 8; pass++)
        {
            var before = (bool[,])known.Clone();
            Each((x, z) =>
            {
                if (before[x, z]) return;
                var beside = Around(x, z).Where(node => before[node.x, node.y]).ToList();
                if (beside.Count == 0) return;
                snow.depth[x, z] = beside.Average(node => snow.depth[node.x, node.y]);
                snow.height[x, z] = beside.Average(node => snow.height[node.x, node.y]);
                known[x, z] = true;
            });
        }
        return snow;
    }

    static void ProbeVisuals(Transform visuals, bool[,] solid, bool[,] slab, bool[,] covered, float[,] level)
    {
        var probes = new GameObject("Snow probes");
        try
        {
            var materials = new Dictionary<Collider, Material[]>();
            foreach (var filter in visuals.GetComponentsInChildren<MeshFilter>(true))
            {
                if (filter.sharedMesh == null || filter.name.StartsWith("Stream")) continue;
                var probe = new GameObject("Probe") { layer = ProbeLayer };
                probe.transform.SetParent(probes.transform, false);
                // Kit scales are axis aligned, so lossy scale is exact.
                probe.transform.SetPositionAndRotation(filter.transform.position, filter.transform.rotation);
                probe.transform.localScale = filter.transform.lossyScale;
                var collider = probe.AddComponent<MeshCollider>();
                collider.sharedMesh = filter.sharedMesh;
                materials.Add(collider, filter.GetComponent<MeshRenderer>().sharedMaterials);
            }
            Physics.SyncTransforms();

            const int mask = 1 << ProbeLayer;
            Each((x, z) =>
            {
                var point = new Vector3(x * SnowStep, 0f, z * SnowStep);
                solid[x, z] = Physics.CheckSphere(point + Vector3.up * 0.45f, 0.16f, mask);
                covered[x, z] = Physics.Raycast(point + Vector3.up * 12f, Vector3.down, out var top, 10.2f, mask);
                if (!Physics.Raycast(point + Vector3.up * 0.28f, Vector3.down, out var ground, 0.33f, mask)
                    || ground.normal.y < 0.7f) return;
                // The kit's own snow skirts are snow, not floor.
                if (HitMaterial(ground).name == "snow") return;
                slab[x, z] = true;
                level[x, z] = ground.point.y;
            });

            Material HitMaterial(RaycastHit hit)
            {
                var mesh = ((MeshCollider)hit.collider).sharedMesh;
                int part = 0;
                while (part < mesh.subMeshCount - 1 && hit.triangleIndex * 3 >= mesh.GetSubMesh(part + 1).indexStart) part++;
                return materials[hit.collider][part];
            }
        }
        finally
        {
            Object.DestroyImmediate(probes);
        }
    }

    static void Each(Action<int, int> visit)
    {
        for (int z = 0; z < SnowNodes; z++)
        for (int x = 0; x < SnowNodes; x++)
            visit(x, z);
    }

    static IEnumerable<Vector2Int> Around(int x, int z)
    {
        for (int dz = -1; dz <= 1; dz++)
        for (int dx = -1; dx <= 1; dx++)
            if ((dx != 0 || dz != 0) && x + dx >= 0 && x + dx < SnowNodes && z + dz >= 0 && z + dz < SnowNodes)
                yield return new Vector2Int(x + dx, z + dz);
    }

    static float Patch(float x, float z, float frequency, float offset) => Mathf.SmoothStep(0f, 1f,
        (Mathf.PerlinNoise(x * frequency + offset, z * frequency + offset) * 0.7f
            + Mathf.PerlinNoise(x * frequency * 3.1f + offset, z * frequency * 3.1f) * 0.3f - 0.25f) / 0.5f);

    // Walking distance in metres, so snow comes in through a door and not through the wall.
    static float[,] Distance(bool[,] source, bool[,] blocked)
    {
        var distance = new float[SnowNodes, SnowNodes];
        Each((x, z) => distance[x, z] = source[x, z] ? 0f : 1000f);
        bool changed = true;
        while (changed)
        {
            changed = false;
            for (int i = 0; i < SnowNodes * SnowNodes; i++) Relax(i % SnowNodes, i / SnowNodes);
            for (int i = SnowNodes * SnowNodes - 1; i >= 0; i--) Relax(i % SnowNodes, i / SnowNodes);
        }
        return distance;

        void Relax(int x, int z)
        {
            if (blocked != null && blocked[x, z]) return;
            for (int dz = -1; dz <= 1; dz++)
            for (int dx = -1; dx <= 1; dx++)
            {
                int nx = x + dx, nz = z + dz;
                if (nx < 0 || nx >= SnowNodes || nz < 0 || nz >= SnowNodes) continue;
                float through = distance[nx, nz] + SnowStep * (dx != 0 && dz != 0 ? 1.4142f : 1f);
                if (through >= distance[x, z] - 1e-4f) continue;
                distance[x, z] = through;
                changed = true;
            }
        }
    }

    // The stream cut stays exact: every land triangle is only split at its midpoints, then lifted.
    static Mesh SnowFloor(List<List<Vector3>> land, char[,] grid, SnowField snow, Matrix4x4 toFloor)
    {
        var surface = new Surface();
        foreach (var polygon in land)
            for (int i = 2; i < polygon.Count; i++)
            {
                Vector3 a = polygon[0], b = polygon[i - 1], c = polygon[i];
                Vector3 ab = (a + b) * 0.5f, bc = (b + c) * 0.5f, ca = (c + a) * 0.5f;
                surface.Add(new[] { a, ab, ca }, Vector3.up);
                surface.Add(new[] { ab, b, bc }, Vector3.up);
                surface.Add(new[] { ca, bc, c }, Vector3.up);
                surface.Add(new[] { ab, bc, ca }, Vector3.up);
            }

        // The floor has a hole under the planks, so snow lying on them needs its own patches.
        for (int z = 0; z < SnowNodes - 1; z++)
        for (int x = 0; x < SnowNodes - 1; x++)
        {
            if (grid[x / 4, z / 4] != '=') continue;
            if (Mathf.Max(snow.height[x, z], snow.height[x + 1, z], snow.height[x, z + 1], snow.height[x + 1, z + 1]) < -0.005f) continue;
            Vector3 corner = new(x * SnowStep, 0f, z * SnowStep), right = Vector3.right * SnowStep, ahead = Vector3.forward * SnowStep;
            surface.Add(new[] { corner, corner + ahead, corner + ahead + right, corner + right }, Vector3.up);
        }

        Mesh mesh = surface.ToMesh("Kaplica floor", Matrix4x4.identity);
        Vector3[] points = mesh.vertices, normals = mesh.normals;
        Matrix4x4 normalToFloor = toFloor.inverse.transpose;
        for (int i = 0; i < points.Length; i++)
        {
            float x = points[i].x, z = points[i].z;
            normals[i] = normalToFloor.MultiplyVector(snow.NormalAt(x, z)).normalized;
            points[i] = toFloor.MultiplyPoint3x4(new Vector3(x, snow.HeightAt(x, z), z));
        }
        mesh.vertices = points;
        mesh.normals = normals;
        return mesh;
    }

    static void SaveSnowMap(SnowField snow, Dictionary<string, Material> materials)
    {
        var map = AssetDatabase.LoadAssetAtPath<Texture2D>(SnowMapPath);
        if (map == null)
        {
            map = new Texture2D(SnowNodes, SnowNodes, TextureFormat.R8, false, true) { wrapMode = TextureWrapMode.Clamp };
            AssetDatabase.CreateAsset(map, SnowMapPath);
        }
        if (map.width != SnowNodes) map.Reinitialize(SnowNodes, SnowNodes);
        var pixels = new Color[SnowNodes * SnowNodes];
        Each((x, z) => pixels[z * SnowNodes + x] = new Color(snow.depth[x, z], 0f, 0f));
        map.SetPixels(pixels);
        map.Apply();
        EditorUtility.SetDirty(map);
        AssetDatabase.SaveAssetIfDirty(map);

        foreach (string name in DustedMaterials)
        {
            materials[name].SetTexture("_GroundSnowMap", map);
            // Metres covered, half a texel wider than the map on each side.
            materials[name].SetFloat("_GroundSnowSize", SnowNodes * SnowStep);
            EditorUtility.SetDirty(materials[name]);
        }
    }

    // One 66 m box loses the shadow at its foot: its far corners lie before the cascade's near plane, get flattened
    // onto it and bend the whole triangle. Two-metre pieces of the same box keep that error too small to see.
    static void SegmentWalls(Transform walls)
    {
        foreach (var filter in walls.GetComponentsInChildren<MeshFilter>(true))
        {
            Vector3 size = filter.transform.lossyScale;
            var surface = new Surface();
            foreach (var normal in new[] { Vector3.right, Vector3.left, Vector3.up, Vector3.down, Vector3.forward, Vector3.back })
            {
                Vector3 u = normal.y != 0f ? Vector3.right : Vector3.up, v = Vector3.Cross(normal, u);
                int us = Pieces(u), vs = Pieces(v);
                for (int i = 0; i < us; i++)
                for (int j = 0; j < vs; j++)
                    surface.Add(new[] { At(i, j), At(i + 1, j), At(i + 1, j + 1), At(i, j + 1) }, normal);

                Vector3 At(int i, int j) => normal * 0.5f + u * ((float)i / us - 0.5f) + v * ((float)j / vs - 0.5f);
            }
            filter.sharedMesh = surface.ToMesh("Outer wall", Matrix4x4.identity);
            PrefabUtility.RecordPrefabInstancePropertyModifications(filter);

            int Pieces(Vector3 axis) => Mathf.Max(1, Mathf.CeilToInt(Mathf.Abs(Vector3.Dot(axis, size)) / 2f));
        }
    }
}
