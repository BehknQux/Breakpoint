using System.Collections.Generic;
using UnityEngine;

namespace Breakpoint.Game
{
    /// <summary>
    /// Arenayı 1x1 metrelik yürünür/engelli hücrelere bölen harita ızgarası; A* yol bulma, BFS ile siper arama ve 2B görüş hattı testi sunar.
    /// BotMover yol almak için, FleeAction saklanma noktası bulmak için, DoObjectiveAction rastgele hedef seçmek için ve MatchManager doğuş kontrolleri için bunu kullanır.
    /// </summary>
    // 1 m walkability grid read from the scene's colliders, plus A* pathfinding (GDD 5.1).
    // Cell (x, z) covers world [x, x+1) x [z, z+1).
    public sealed class ArenaGrid : MonoBehaviour
    {
        /// <summary>Kare arenanın bir kenarındaki 1 metrelik hücre sayısı (varsayılan 64x64 metre).</summary>
        [SerializeField] int size = 64;

        /// <summary>Her (x, z) hücresinin botların yürüyebileceği açık alan olup olmadığını tutan 2B harita.</summary>
        bool[,] walkable;
        /// <summary>A* aramasında her hücrenin başlangıçtan gerçek maliyetini (g) ve tahmini toplam maliyetini (fScore) tutan yeniden kullanılabilir diziler.</summary>
        float[] g, fScore;
        /// <summary>A* aramasında hedefe ulaşıldığında yolu geriye doğru çıkarmak için her hücrenin geldiği önceki hücre indisi.</summary>
        int[] parent;
        /// <summary>Her A* çağrısında dizileri sıfırlamak yerine damga numarasıyla hangi hücrelerin kapalı veya açık listede olduğunu işaretleyen diziler.</summary>
        int[] closedStamp, openStamp;
        /// <summary>Her yeni A* aramasında 1 artırılarak eski arama verilerini sıfırlamadan geçersiz kılan sayaç.</summary>
        int stamp;
        /// <summary>A* aramasında en düşük fScore değerine sahip hücreyi hızlıca çekmek için kullanılan ikili yığın (min-heap).</summary>
        readonly List<int> heap = new List<int>();
        /// <summary>Saklanma noktası ararken (BFS) ziyaret edilecek hücre indislerini sıraya alan dizi.</summary>
        int[] bfsQueue;
        /// <summary>Mevcut BFS turunda hangi hücrelerin ziyaret edildiğini bfsRun damgasıyla işaretleyen dizi.</summary>
        int[] bfsStamp;
        /// <summary>Her TryFindHidingPoint çağrısında 1 artırılan BFS tur sayacı; diziyi temizleme maliyetini ortadan kaldırır.</summary>
        int bfsRun;
        /// <summary>Rastgele görev noktası seçerken hızlı çekim yapabilmek için tüm yürünür hücrelerin düzleştirilmiş indisleri.</summary>
        int[] walkableCells;
        /// <summary>Arenada tespit edilen toplam yürünür hücre sayısı.</summary>
        int walkableCount;

        /// <summary>BFS aramasında 4 ana yöne (sağ, sol, ileri, geri) ilerlemek için X ekseni adımları.</summary>
        static readonly int[] BfsDx = { 1, -1, 0, 0 };
        /// <summary>BFS aramasında 4 ana yöne ilerlemek için Z ekseni adımları.</summary>
        static readonly int[] BfsDz = { 0, 0, 1, -1 };

        /// <summary>Izgaranın bir kenar uzunluğunu hücre ve metre cinsinden dışarıya verir.</summary>
        public int Size => size;

        /// <summary>Sahne yüklenirken ızgarayı otomatik olarak tarayıp yol bulma tablolarını hazırlar.</summary>
        void Awake() => Build();

        /// <summary>Her hücrede Physics.CheckBox ile engel olup olmadığını tarayarak yürünürlük haritasını ve A*/BFS çalışma dizilerini kurar.</summary>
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

        /// <summary>Verilen (x, z) koordinatının harita sınırları içinde ve engelsiz olup olmadığını döndürür.</summary>
        public bool IsWalkable(int x, int z) => x >= 0 && z >= 0 && x < size && z < size && walkable[x, z];
        /// <summary>Bir dünya konumunun hangi tam sayı ızgara hücresine düştüğünü hesaplar.</summary>
        public Vector2Int Cell(Vector3 p) => new Vector2Int(Mathf.FloorToInt(p.x), Mathf.FloorToInt(p.z));
        /// <summary>Verilen ızgara hücresinin zemindeki tam orta noktasını dünya koordinatı olarak döndürür.</summary>
        public static Vector3 Center(int x, int z) => new Vector3(x + 0.5f, 0f, z + 0.5f);

        /// <summary>İki nokta arasındaki çizgiyi 0.15 metrelik adımlarla tarayıp arada engelli hücre yoksa açık görüş hattı (true) olduğunu bildirir.</summary>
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

        /// <summary>Botun konumundan başlayarak 4 komşulu BFS ile en fazla 700 hücre tarar ve tehdidin görüş hattı dışında kalan en yakın yürünür hücreyi bulur.</summary>
        /// <akış>Saklanacak yer bul</akış>
        // 4-neighbour BFS over walkable cells for the nearest cell hidden from threat.
        public bool TryFindHidingPoint(Vector3 from, Vector3 threat, out Vector3 point)
        {
            point = default;
            Vector2Int s = Cell(from);
            // akış soru: Başlangıç noktası harita dışında mı?
            if (!InBounds(s)) return false;

            // akış: Bulunduğun kareden aramayı başlat
            bfsRun++;
            int head = 0, tail = 0, visited = 0;
            int start = s.x * size + s.y;
            bfsStamp[start] = bfsRun;
            bfsQueue[tail++] = start;

            // akış tekrar: Bakılacak kare ve limit bitene kadar | En fazla 700 kare taranır
            while (head < tail && visited < 700)
            {
                // akış: Sıradaki kareyi al
                int cur = bfsQueue[head++];
                visited++;
                int cx = cur / size, cz = cur % size;
                // akış soru: Kare yürünebilir mi?
                if (walkable[cx, cz])
                {
                    Vector3 c = Center(cx, cz);
                    // akış soru: Tehdit burayı görmüyor mu?
                    if (!LineOfSight(c, threat))
                    {
                        // akış: Saklanacak yeri buldun, dön
                        point = c;
                        return true;
                    }
                }
                // akış tekrar: Dört yöndeki komşu kareler için
                for (int i = 0; i < 4; i++)
                {
                    int nx = cx + BfsDx[i], nz = cz + BfsDz[i];
                    // akış: Yürünebilir ve yeni komşuyu sıraya ekle
                    if (!IsWalkable(nx, nz)) continue;
                    int ni = nx * size + nz;
                    if (bfsStamp[ni] == bfsRun) continue;
                    bfsStamp[ni] = bfsRun;
                    bfsQueue[tail++] = ni;
                }
            }
            return false;
        }

        /// <summary>Yürünür hücreler listesinden rastgele bir hücre seçip merkezini döndürür; hiç yürünür hücre yoksa arena merkezini verir.</summary>
        public Vector3 RandomWalkablePoint(System.Random rng)
        {
            if (walkableCount == 0) return Center(size / 2, size / 2);
            int cell = walkableCells[rng.Next(walkableCount)];
            return Center(cell / size, cell % size);
        }

        /// <summary>Köşe kesmeden 8 yönlü A* algoritmasıyla başlangıçtan hedefe en kısa yolu bulur ve hücre merkezlerini path listesine doldurur; hedefe ulaşılamıyorsa false döndürür.</summary>
        /// <akış>Yol bul</akış>
        // Fills `path` with cell centres from start (exclusive) to goal. Returns false if unreachable.
        public bool FindPath(Vector3 from, Vector3 to, List<Vector3> path)
        {
            path.Clear();
            Vector2Int s = Cell(from), t = Cell(to);
            // akış soru: Başlangıç ya da hedef yürünemez yerde mi?
            if (!InBounds(s) || !InBounds(t) || !walkable[t.x, t.y]) return false;
            // akış: Başlangıç karesiyle aramayı başlat
            stamp++;
            heap.Clear();
            int start = s.x * size + s.y, goal = t.x * size + t.y;
            g[start] = 0f; parent[start] = -1; fScore[start] = H(s, t);
            Push(start);
            // akış tekrar: Bakılacak kare kaldığı sürece
            while (heap.Count > 0)
            {
                // akış: En umut verici kareyi al
                int cur = Pop();
                // akış soru: Hedefe vardı mı?
                if (cur == goal) break;
                if (closedStamp[cur] == stamp) continue;
                closedStamp[cur] = stamp;
                int cx = cur / size, cz = cur % size;
                // akış tekrar: Komşu kareler için
                for (int dx = -1; dx <= 1; dx++)
                for (int dz = -1; dz <= 1; dz++)
                {
                    if (dx == 0 && dz == 0) continue;
                    int nx = cx + dx, nz = cz + dz;
                    // akış soru: Bu komşu duvar mı? | Duvarsa atlanır
                    if (!IsWalkable(nx, nz)) continue;
                    if (dx != 0 && dz != 0 && (!IsWalkable(cx + dx, cz) || !IsWalkable(cx, cz + dz))) continue; // no corner cutting
                    int ni = nx * size + nz;
                    if (closedStamp[ni] == stamp) continue;
                    float ng = g[cur] + (dx != 0 && dz != 0 ? 1.4142f : 1f);
                    // akış soru: Buradan gitmek daha kısa değil mi? | Daha önce daha kısa yoldan bulunduysa atlanır
                    if (openStamp[ni] == stamp && ng >= g[ni]) continue;
                    openStamp[ni] = stamp; g[ni] = ng; parent[ni] = cur;
                    fScore[ni] = ng + H(new Vector2Int(nx, nz), t);
                    Push(ni);
                }
            }
            // akış soru: Hedefe giden yol bulunamadı mı?
            if (start != goal && (openStamp[goal] != stamp)) return false;
            // akış: Bulunan yolu baştan sona sırala
            for (int i = goal; i != start && i != -1; i = parent[i]) path.Add(Center(i / size, i % size));
            path.Reverse();
            return true;
        }

        /// <summary>Verilen hücre koordinatının 0 ile size aralığında kalıp kalmadığını kontrol eder.</summary>
        bool InBounds(Vector2Int c) => c.x >= 0 && c.y >= 0 && c.x < size && c.y < size;

        /// <summary>A* için 8 yönlü (oktil) tahmini mesafeyi hesaplar; çapraz adımları 1.4142 maliyetle hesaba katar.</summary>
        static float H(Vector2Int a, Vector2Int b)
        {
            int dx = Mathf.Abs(a.x - b.x), dz = Mathf.Abs(a.y - b.y);
            return Mathf.Max(dx, dz) + 0.4142f * Mathf.Min(dx, dz);
        }

        /// <summary>Bir hücre indisini fScore değerine göre min-heap sırasını koruyarak yığına ekler.</summary>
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

        /// <summary>Yığındaki en küçük fScore değerine sahip hücre indisini çıkarıp döndürür ve kalan yığını yeniden dengeler.</summary>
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
