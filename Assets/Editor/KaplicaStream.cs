using System;
using System.Collections.Generic;
using System.Linq;
using Breakpoint.Game.Visual;
using UnityEditor;
using UnityEngine;
using UnityEngine.Rendering;
using Object = UnityEngine.Object;

// The visible stream: a smooth hole in the floor, bed, water, banks and bridges. Collision stays in Build().
public static partial class KaplicaBuilder
{
    const float NodeStep = 0.5f;
    const int Nodes = Size * 2 + 1;
    const float WaterLevel = -0.25f, BedLevel = -0.6f;
    static readonly string[] Banks = { "kiyi_1", "kiyi_2", "kiyi_3" };
    const string LooseStone = "kiyi_tas";

    static string BuildStream(char[,] grid, Transform floor, Transform parent, Kit kit, Dictionary<string, Material> materials)
    {
        grid = CoverLonePuddles(grid, parent, kit);
        float[,] field = StreamField(grid);
        var land = new List<List<Vector3>>();
        var water = new Surface();
        var channel = new Surface();
        var edges = new List<(Vector3 from, Vector3 to)>();

        for (int z = 0; z < Nodes - 1; z++)
        for (int x = 0; x < Nodes - 1; x++)
        {
            Vector2Int a = new(x, z), b = new(x, z + 1), c = new(x + 1, z + 1), d = new(x + 1, z);
            if ((x + z) % 2 == 0) { Split(a, b, c); Split(a, c, d); }
            else { Split(a, b, d); Split(d, b, c); }
        }

        foreach (var (from, to) in edges)
        {
            Vector3 down = Vector3.up * BedLevel;
            channel.Add(new[] { from, to, to + down, from + down }, StreamSide(from, to));
        }

        AddMesh("Stream bed", channel.ToMesh("Stream bed", Matrix4x4.identity), materials["stream_bed"]);
        Mesh waterMesh = water.ToMesh("Stream water", Matrix4x4.identity);
        waterMesh.colors = waterMesh.vertices.Select(point =>
        {
            float distance = edges.Min(edge => DistanceToEdge(new Vector3(point.x, 0f, point.z), edge.from, edge.to));
            return new Color(Mathf.Clamp01(distance / 2.4f), 0f, 0f);
        }).ToArray();
        var surface = AddMesh("Stream water", waterMesh, StreamMaterial());
        surface.shadowCastingMode = ShadowCastingMode.Off;
        surface.gameObject.AddComponent<StreamSteam>().Configure(waterMesh, grid.Cast<char>().Count(c => c == '~') * 0.22f);

        CloseMapEdge(grid, parent, kit);
        int banks = DressBanks(grid, edges, parent, kit, out int stones);
        int planks = DressBridges(grid, parent, kit);

        // Snow settles on everything already standing. The floor keeps its transform, collider, material and bounds.
        SnowField snow = LaySnow(grid, field, parent);
        Mesh floorMesh = SnowFloor(land, grid, snow, floor.worldToLocalMatrix);
        floorMesh.bounds = new Bounds(Vector3.zero, Vector3.one);
        floor.GetComponent<MeshFilter>().sharedMesh = floorMesh;
        SaveSnowMap(snow, materials);
        return $"{banks} bank pieces, {stones} loose stones, {planks} planks";

        void Split(params Vector2Int[] nodes)
        {
            var inside = new List<Vector3>();
            var outside = new List<Vector3>();
            Vector3 leave = default, enter = default;
            bool crossed = false;
            for (int i = 0; i < 3; i++)
            {
                Vector2Int node = nodes[i], next = nodes[(i + 1) % 3];
                bool wet = field[node.x, node.y] > 0.5f, nextWet = field[next.x, next.y] > 0.5f;
                (wet ? inside : outside).Add(NodePoint(node));
                if (wet == nextWet) continue;
                // Always interpolate from the wet node, so both triangles on this side get the same point.
                Vector2Int from = wet ? node : next, to = wet ? next : node;
                float high = field[from.x, from.y], low = field[to.x, to.y];
                Vector3 point = Vector3.Lerp(NodePoint(from), NodePoint(to), (high - 0.5f) / (high - low));
                inside.Add(point);
                outside.Add(point);
                if (wet) leave = point; else enter = point;
                crossed = true;
            }
            if (outside.Count > 2) land.Add(outside);
            if (inside.Count > 2)
            {
                water.Add(inside.Select(point => point + Vector3.up * WaterLevel).ToList(), Vector3.up);
                channel.Add(inside.Select(point => point + Vector3.up * BedLevel).ToList(), Vector3.up);
            }
            if (crossed) edges.Add((leave, enter));
        }

        MeshRenderer AddMesh(string name, Mesh mesh, Material material)
        {
            Transform item = CreateChild(parent, name);
            item.gameObject.AddComponent<MeshFilter>().sharedMesh = mesh;
            var renderer = item.gameObject.AddComponent<MeshRenderer>();
            renderer.sharedMaterial = material;
            return renderer;
        }
    }

    // A single blocked water cell is too small for a channel; a low flat stone explains it. Returns a copy.
    static char[,] CoverLonePuddles(char[,] grid, Transform parent, Kit kit)
    {
        var visible = (char[,])grid.Clone();
        for (int z = 0; z < Size; z++)
        for (int x = 0; x < Size; x++)
        {
            if (grid[x, z] != '~' || Neighbours.Any(side => InGrid(new Vector2Int(x, z) + side)
                && IsStream(grid[x + side.x, z + side.y]))) continue;
            visible[x, z] = '.';
            Transform rock = kit.Instantiate(LooseStone, parent, LooseStone);
            rock.position = new Vector3(x + 0.5f, 0f, z + 0.5f);
            rock.localScale = new Vector3(2f, 0.9f, 2f);
        }
        return visible;
    }

    static Vector3 NodePoint(Vector2Int node) => new(node.x * NodeStep, 0f, node.y * NodeStep);

    // Edges run with the stream on their right.
    static Vector3 StreamSide(Vector3 from, Vector3 to) =>
        new Vector3(to.z - from.z, 0f, from.x - to.x).normalized;

    static bool IsStream(char symbol) => symbol is '~' or '=';

    // The stream runs on past the map edge instead of curving shut there.
    static char Plan(char[,] grid, int x, int z) =>
        grid[Mathf.Clamp(x, 0, Size - 1), Mathf.Clamp(z, 0, Size - 1)];

    // Blurred stream mask, wet above 0.5. Cell centres keep their own side, so the edge stays within half a cell.
    static float[,] StreamField(char[,] grid)
    {
        var field = new float[Nodes, Nodes];
        for (int nz = 0; nz < Nodes; nz++)
        for (int nx = 0; nx < Nodes; nx++)
        {
            float px = nx * NodeStep, pz = nz * NodeStep, wet = 0f, total = 0f;
            for (int dz = -8; dz < 8; dz++)
            for (int dx = -8; dx < 8; dx++)
            {
                float ox = (dx + 0.5f) * 0.25f, oz = (dz + 0.5f) * 0.25f;
                float weight = Mathf.Exp(-(ox * ox + oz * oz) / (2f * 0.9f * 0.9f));
                total += weight;
                if (IsStream(Plan(grid, Mathf.FloorToInt(px + ox), Mathf.FloorToInt(pz + oz)))) wet += weight;
            }
            float value = wet / total;

            if (nx % 2 == 1 && nz % 2 == 1)
                value = IsStream(grid[nx / 2, nz / 2]) ? Mathf.Max(value, 0.62f) : Mathf.Min(value, 0.4f);
            else
            {
                // Bots walk from land onto planks, so there the hole must end under the planks.
                var around = new[] { Near(-0.1f, -0.1f), Near(0.1f, -0.1f), Near(-0.1f, 0.1f), Near(0.1f, 0.1f) };
                if (around.Contains('=') && !around.Contains('~') && !around.All(IsStream)) value = Mathf.Min(value, 0.4f);
            }
            field[nx, nz] = Mathf.Abs(value - 0.5f) < 0.02f ? 0.48f : value;

            char Near(float ox, float oz) => Plan(grid, Mathf.FloorToInt(px + ox), Mathf.FloorToInt(pz + oz));
        }
        return field;
    }

    static float DistanceToEdge(Vector3 point, Vector3 from, Vector3 to)
    {
        Vector3 along = to - from;
        float t = Mathf.Clamp01(Vector3.Dot(point - from, along) / Mathf.Max(along.sqrMagnitude, 1e-8f));
        return Vector3.Distance(point, from + along * t);
    }

    static Material StreamMaterial()
    {
        var shader = Shader.Find("Breakpoint/StreamWater")
            ?? throw new InvalidOperationException("Missing Breakpoint/StreamWater shader.");
        string path = $"{MaterialPath}/stream.mat";
        var material = AssetDatabase.LoadAssetAtPath<Material>(path);
        if (material == null) AssetDatabase.CreateAsset(material = new Material(shader), path);
        return material;
    }

    static void CloseMapEdge(char[,] grid, Transform parent, Kit kit)
    {
        for (int z = 0; z < Size; z++)
        for (int x = 0; x < Size; x++)
        foreach (var side in Neighbours)
            if (IsStream(grid[x, z]) && !InGrid(new Vector2Int(x, z) + side))
                kit.Box(parent, "Stream end", "stone_dark",
                    new Vector3(x + 0.5f + side.x * 0.75f, -0.35f, z + 0.5f + side.y * 0.75f),
                    new Vector3(side.x != 0 ? 0.5f : 1f, 0.6f, side.y != 0 ? 0.5f : 1f), Vector3.forward);
    }

    static int DressBanks(char[,] grid, List<(Vector3 from, Vector3 to)> edges, Transform parent, Kit kit, out int stones)
    {
        var random = new System.Random(7);
        int placed = 0;
        stones = 0;
        foreach (var line in Chain(edges).SelectMany(chain => OutsideBridges(grid, chain)))
        {
            float length = LengthOf(line);
            int pieces = Mathf.Max(1, Mathf.RoundToInt(length));
            for (int i = 0; i < pieces; i++)
            {
                Vector3 from = PointAlong(line, length * i / pieces), to = PointAlong(line, length * (i + 1) / pieces);
                Vector3 middle = (from + to) * 0.5f, toWater = StreamSide(from, to);
                string model = Banks[random.Next(Banks.Length)];
                bool stone = random.Next(6) == 0;
                float reach = 0.55f + (float)random.NextDouble() * 0.5f, size = 0.8f + (float)random.NextDouble() * 0.7f;
                int yaw = random.Next(360);

                // The imported banks have water on local +z.
                Transform bank = kit.Instantiate(model, parent, model);
                bank.SetPositionAndRotation(middle + Vector3.up * -0.03f, Quaternion.LookRotation(toWater));
                bank.localScale = new Vector3(Vector3.Distance(from, to), 1f, 1f);
                placed++;

                Vector3 spot = middle + toWater * reach;
                if (!stone || Plan(grid, Mathf.FloorToInt(spot.x), Mathf.FloorToInt(spot.z)) != '~'
                    || NearBridge(grid, spot, 0.4f)) continue;
                Transform rock = kit.Instantiate(LooseStone, parent, LooseStone);
                rock.SetPositionAndRotation(spot + Vector3.up * (WaterLevel - 0.1f), Quaternion.Euler(0f, yaw, 0f));
                rock.localScale = Vector3.one * size;
                stones++;
            }
        }
        return placed;
    }

    static float LengthOf(List<Vector3> line) => line.Zip(line.Skip(1), Vector3.Distance).Sum();

    // Cuts a bank line where it passes under planks; crumbs too short for a stone are dropped.
    static IEnumerable<List<Vector3>> OutsideBridges(char[,] grid, List<Vector3> line)
    {
        float length = LengthOf(line);
        int steps = Mathf.CeilToInt(length / 0.1f);
        var part = new List<Vector3>();
        for (int i = 0; i <= steps; i++)
        {
            Vector3 point = PointAlong(line, length * i / steps);
            bool covered = NearBridge(grid, point, 0.05f);
            if (!covered) part.Add(point);
            if (part.Count == 0 || (!covered && i < steps)) continue;
            if (LengthOf(part) > 0.3f) yield return part;
            part = new List<Vector3>();
        }
    }

    static bool NearBridge(char[,] grid, Vector3 point, float reach)
    {
        for (int z = Mathf.FloorToInt(point.z - reach); z <= Mathf.FloorToInt(point.z + reach); z++)
        for (int x = Mathf.FloorToInt(point.x - reach); x <= Mathf.FloorToInt(point.x + reach); x++)
            if (Plan(grid, x, z) == '=') return true;
        return false;
    }

    static IEnumerable<List<Vector3>> Chain(List<(Vector3 from, Vector3 to)> edges)
    {
        var next = edges.ToDictionary(edge => edge.from, edge => edge.to);
        var ends = new HashSet<Vector3>(edges.Select(edge => edge.to));
        // Lines entering at the map edge first; whatever is left is closed loops.
        foreach (var start in edges.Select(edge => edge.from).OrderBy(point => ends.Contains(point)).ToList())
        {
            if (!next.ContainsKey(start)) continue;
            var line = new List<Vector3> { start };
            while (next.Remove(line[^1], out var point)) line.Add(point);
            yield return line;
        }
    }

    static Vector3 PointAlong(List<Vector3> line, float distance)
    {
        for (int i = 1; i < line.Count; i++)
        {
            float step = Vector3.Distance(line[i - 1], line[i]);
            if (distance <= step) return Vector3.Lerp(line[i - 1], line[i], distance / step);
            distance -= step;
        }
        return line[^1];
    }

    static int DressBridges(char[,] grid, Transform parent, Kit kit)
    {
        // Planks cover the exact bridge cells. Each bridge lays them all one way, across the walking direction.
        int count = 0;
        var done = new HashSet<Vector2Int>();
        for (int z = 0; z < Size; z++)
        for (int x = 0; x < Size; x++)
        {
            if (grid[x, z] != '=' || done.Contains(new Vector2Int(x, z))) continue;
            var bridge = BridgeFrom(grid, new Vector2Int(x, z));
            done.UnionWith(bridge);
            int waterBeside = bridge.Sum(cell => Wet(cell + Vector2Int.right) + Wet(cell + Vector2Int.left));
            int waterAhead = bridge.Sum(cell => Wet(cell + Vector2Int.up) + Wet(cell + Vector2Int.down));
            Vector2Int across = waterBeside > waterAhead ? Vector2Int.right : Vector2Int.up;
            foreach (var cell in bridge)
            {
                if (bridge.Contains(cell - across)) continue;
                int length = 1;
                while (bridge.Contains(cell + across * length)) length++;
                Vector3 span = new(across.x, 0f, across.y), step = new(across.y, 0f, across.x);
                Vector3 center = new Vector3(cell.x + 0.5f, -0.02f, cell.y + 0.5f) + span * ((length - 1) * 0.5f);
                for (int half = 0; half < 2; half++)
                {
                    int row = 2 * (cell.x * across.y + cell.y * across.x) + half;
                    kit.Box(parent, "Bridge plank", row % 5 == 0 ? "timber_dark" : "timber",
                        center + step * (half * 0.5f - 0.25f), new Vector3(0.47f, 0.09f, length), span);
                    count++;
                }
            }
        }

        // A beam under every plank edge that faces open water, on posts down to the bed.
        foreach (var side in Neighbours)
        {
            var along = new Vector2Int(Mathf.Abs(side.y), Mathf.Abs(side.x));
            for (int z = 0; z < Size; z++)
            for (int x = 0; x < Size; x++)
            {
                var cell = new Vector2Int(x, z);
                if (!OpenEdge(cell) || OpenEdge(cell - along)) continue;
                int length = 1;
                while (OpenEdge(cell + along * length)) length++;
                Vector3 axis = new(along.x, 0f, along.y), outward = new(side.x, 0f, side.y);
                Vector3 start = new Vector3(x + 0.5f, 0f, z + 0.5f) + outward * 0.43f - axis * 0.5f;
                kit.Box(parent, "Bridge beam", "timber_dark", start + axis * (length * 0.5f) + Vector3.up * -0.07f,
                    new Vector3(0.16f, 0.26f, length), axis);
                int posts = Mathf.Max(2, length / 2 + 1);
                for (int i = 0; i < posts && length > 1; i++)
                    kit.Box(parent, "Bridge post", "timber_dark",
                        start + axis * Mathf.Lerp(0.3f, length - 0.3f, i / (posts - 1f)) + Vector3.up * -0.38f,
                        new Vector3(0.22f, 0.5f, 0.22f), axis);
            }

            bool OpenEdge(Vector2Int cell) => InGrid(cell) && InGrid(cell + side)
                && grid[cell.x, cell.y] == '=' && grid[cell.x + side.x, cell.y + side.y] == '~';
        }
        return count;

        int Wet(Vector2Int cell) => InGrid(cell) && grid[cell.x, cell.y] == '~' ? 1 : 0;
    }

    static HashSet<Vector2Int> BridgeFrom(char[,] grid, Vector2Int start)
    {
        var bridge = new HashSet<Vector2Int> { start };
        var queue = new Queue<Vector2Int>(bridge);
        while (queue.Count > 0)
        {
            var cell = queue.Dequeue();
            foreach (var side in Neighbours)
                if (InGrid(cell + side) && grid[cell.x + side.x, cell.y + side.y] == '=' && bridge.Add(cell + side))
                    queue.Enqueue(cell + side);
        }
        return bridge;
    }

    sealed class Surface
    {
        readonly Dictionary<(Vector3 point, Vector3 normal), int> indices = new();
        readonly List<Vector3> points = new(), normals = new();
        readonly List<int> triangles = new();

        // Convex polygon, clockwise seen from the side its normal points to.
        public void Add(IReadOnlyList<Vector3> polygon, Vector3 normal)
        {
            for (int i = 2; i < polygon.Count; i++)
            {
                triangles.Add(Index(polygon[0]));
                triangles.Add(Index(polygon[i - 1]));
                triangles.Add(Index(polygon[i]));
            }

            int Index(Vector3 point)
            {
                if (indices.TryGetValue((point, normal), out int index)) return index;
                indices.Add((point, normal), points.Count);
                points.Add(point);
                normals.Add(normal);
                return points.Count - 1;
            }
        }

        public Mesh ToMesh(string name, Matrix4x4 transform)
        {
            var mesh = new Mesh { name = name, indexFormat = points.Count > 65000 ? IndexFormat.UInt32 : IndexFormat.UInt16 };
            mesh.SetVertices(points.Select(point => transform.MultiplyPoint3x4(point)).ToList());
            mesh.SetNormals(normals);
            mesh.SetTriangles(triangles, 0);
            mesh.RecalculateBounds();
            return mesh;
        }
    }
}
