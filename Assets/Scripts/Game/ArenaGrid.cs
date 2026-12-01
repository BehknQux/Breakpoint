using System.Collections.Generic;
using UnityEngine;

namespace Breakpoint.Game
{
    // 1 m walkability grid read from the scene's colliders, plus A* pathfinding (GDD 5.1).
    // Cell (x, z) covers world [x, x+1) x [z, z+1).
    public sealed class ArenaGrid : MonoBehaviour
    {
        [SerializeField] int size = 48;

        bool[,] walkable;
        float[] g, fScore;
        int[] parent;
        int[] closedStamp, openStamp;
        int stamp;
        readonly List<int> heap = new List<int>();
        int[] bfsQueue;
        int[] bfsStamp;
        int bfsRun;
        int[] walkableCells;
        int walkableCount;

        static readonly int[] BfsDx = { 1, -1, 0, 0 };
        static readonly int[] BfsDz = { 0, 0, 1, -1 };

        public int Size => size;

        void Awake() => Build();

        public void Build()
        {
            walkable = new bool[size, size];
            int n = size * size;
            walkableCells = new int[n];
            walkableCount = 0;
            var half = new Vector3(0.45f, 0.4f, 0.45f);
            for (int x = 0; x < size; x++)
            for (int z = 0; z < size; z++)
            {
                bool w = !Physics.CheckBox(new Vector3(x + 0.5f, 0.5f, z + 0.5f), half, Quaternion.identity, ~0, QueryTriggerInteraction.Ignore);
                walkable[x, z] = w;
                if (w) walkableCells[walkableCount++] = x * size + z;
            }
            g = new float[n]; parent = new int[n]; closedStamp = new int[n]; openStamp = new int[n]; fScore = new float[n];
            bfsQueue = new int[n]; bfsStamp = new int[n];
        }

        public bool IsWalkable(int x, int z) => x >= 0 && z >= 0 && x < size && z < size && walkable[x, z];
        public Vector2Int Cell(Vector3 p) => new Vector2Int(Mathf.FloorToInt(p.x), Mathf.FloorToInt(p.z));
        public static Vector3 Center(int x, int z) => new Vector3(x + 0.5f, 0f, z + 0.5f);

        // Blocks are full cover, so stepping along the 2D grid is a valid sight test.
        public bool LineOfSight(Vector3 a, Vector3 b)
        {
            float dx = b.x - a.x, dz = b.z - a.z;
            float dist = Mathf.Sqrt(dx * dx + dz * dz);
            int steps = Mathf.Max(1, Mathf.CeilToInt(dist / 0.15f));
            for (int i = 0; i <= steps; i++)
            {
                float t = (float)i / steps;
                int x = Mathf.FloorToInt(a.x + dx * t);
                int z = Mathf.FloorToInt(a.z + dz * t);
                if (!IsWalkable(x, z)) return false;
            }
            return true;
        }

        // 4-neighbour BFS over walkable cells for the nearest cell hidden from threat.
        public bool TryFindHidingPoint(Vector3 from, Vector3 threat, out Vector3 point)
        {
            point = default;
            Vector2Int s = Cell(from);
            if (!InBounds(s)) return false;

            bfsRun++;
            int head = 0, tail = 0, visited = 0;
            int start = s.x * size + s.y;
            bfsStamp[start] = bfsRun;
            bfsQueue[tail++] = start;

            while (head < tail && visited < 700)
            {
                int cur = bfsQueue[head++];
                visited++;
                int cx = cur / size, cz = cur % size;
                if (walkable[cx, cz])
                {
                    Vector3 c = Center(cx, cz);
                    if (!LineOfSight(c, threat))
                    {
                        point = c;
                        return true;
                    }
                }
                for (int i = 0; i < 4; i++)
                {
                    int nx = cx + BfsDx[i], nz = cz + BfsDz[i];
                    if (!IsWalkable(nx, nz)) continue;
                    int ni = nx * size + nz;
                    if (bfsStamp[ni] == bfsRun) continue;
                    bfsStamp[ni] = bfsRun;
                    bfsQueue[tail++] = ni;
                }
            }
            return false;
        }

        public Vector3 RandomWalkablePoint(System.Random rng)
        {
            if (walkableCount == 0) return Center(size / 2, size / 2);
            int cell = walkableCells[rng.Next(walkableCount)];
            return Center(cell / size, cell % size);
        }

        // Fills `path` with cell centres from start (exclusive) to goal. Returns false if unreachable.
        public bool FindPath(Vector3 from, Vector3 to, List<Vector3> path)
        {
            path.Clear();
            Vector2Int s = Cell(from), t = Cell(to);
            if (!InBounds(s) || !InBounds(t) || !walkable[t.x, t.y]) return false;
            stamp++;
            heap.Clear();
            int start = s.x * size + s.y, goal = t.x * size + t.y;
            g[start] = 0f; parent[start] = -1; fScore[start] = H(s, t);
            Push(start);
            while (heap.Count > 0)
            {
                int cur = Pop();
                if (cur == goal) break;
                if (closedStamp[cur] == stamp) continue;
                closedStamp[cur] = stamp;
                int cx = cur / size, cz = cur % size;
                for (int dx = -1; dx <= 1; dx++)
                for (int dz = -1; dz <= 1; dz++)
                {
                    if (dx == 0 && dz == 0) continue;
                    int nx = cx + dx, nz = cz + dz;
                    if (!IsWalkable(nx, nz)) continue;
                    if (dx != 0 && dz != 0 && (!IsWalkable(cx + dx, cz) || !IsWalkable(cx, cz + dz))) continue; // no corner cutting
                    int ni = nx * size + nz;
                    if (closedStamp[ni] == stamp) continue;
                    float ng = g[cur] + (dx != 0 && dz != 0 ? 1.4142f : 1f);
                    if (openStamp[ni] == stamp && ng >= g[ni]) continue;
                    openStamp[ni] = stamp; g[ni] = ng; parent[ni] = cur;
                    fScore[ni] = ng + H(new Vector2Int(nx, nz), t);
                    Push(ni);
                }
            }
            if (start != goal && (openStamp[goal] != stamp)) return false;
            for (int i = goal; i != start && i != -1; i = parent[i]) path.Add(Center(i / size, i % size));
            path.Reverse();
            return true;
        }

        bool InBounds(Vector2Int c) => c.x >= 0 && c.y >= 0 && c.x < size && c.y < size;

        static float H(Vector2Int a, Vector2Int b)
        {
            int dx = Mathf.Abs(a.x - b.x), dz = Mathf.Abs(a.y - b.y);
            return Mathf.Max(dx, dz) + 0.4142f * Mathf.Min(dx, dz);
        }

        // Binary min-heap on fScore (duplicates allowed; stale entries skipped via closedStamp).
        void Push(int i)
        {
            heap.Add(i);
            int k = heap.Count - 1;
            while (k > 0)
            {
                int p = (k - 1) / 2;
                if (fScore[heap[p]] <= fScore[heap[k]]) break;
                (heap[p], heap[k]) = (heap[k], heap[p]); k = p;
            }
        }

        int Pop()
        {
            int top = heap[0], last = heap.Count - 1;
            heap[0] = heap[last]; heap.RemoveAt(last);
            int k = 0;
            while (true)
            {
                int l = 2 * k + 1, r = l + 1, m = k;
                if (l < heap.Count && fScore[heap[l]] < fScore[heap[m]]) m = l;
                if (r < heap.Count && fScore[heap[r]] < fScore[heap[m]]) m = r;
                if (m == k) break;
                (heap[m], heap[k]) = (heap[k], heap[m]); k = m;
            }
            return top;
        }
    }
}
