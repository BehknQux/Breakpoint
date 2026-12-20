using System.Collections.Generic;
using UnityEngine;

namespace Breakpoint.Game
{
    /// <summary>
    /// Takım ortak arama haritası (GDD 8.3.3): her hücrenin takım tarafından en son ne zaman görüldüğünü tutar.
    /// Arama paketi en uzun süredir görülmemiş ve yakın bölgeleri seçmek için burayı kullanır.
    /// </summary>
    public sealed class SearchMap
    {
        const float MaxViewRange = 15f;
        const int RayCount = 7;
        const float StepMeters = 0.75f;
        const int SampleCount = 30;

        static readonly Dictionary<int, SearchMap> Maps = new Dictionary<int, SearchMap>();

        readonly ArenaGrid grid;
        readonly int size;
        readonly float[] lastSeen;
        readonly Vector3[] candidates = new Vector3[SampleCount];
        readonly float[] ages = new float[SampleCount];

        SearchMap(ArenaGrid grid)
        {
            this.grid = grid;
            size = grid != null ? grid.Size : 0;
            lastSeen = new float[size * size];
        }

        /// <summary>Verilen takım ve ızgara için ortak arama haritasını döndürür; yoksa oluşturur.</summary>
        public static SearchMap For(int team, ArenaGrid grid)
        {
            if (!Maps.TryGetValue(team, out SearchMap map) || map.grid != grid)
            {
                map = new SearchMap(grid);
                Maps[team] = map;
            }
            return map;
        }

        /// <summary>Maç başında tüm takımların arama haritalarını sıfırlar.</summary>
        public static void ClearAll() => Maps.Clear();

        /// <summary>Botun görüş konisindeki (en fazla 15 m) açık görüş hattına sahip hücreleri şu an görüldü olarak işaretler.</summary>
        /// <akış>Gördüğün yeri işaretle</akış>
        public void MarkSeen(Character bot, float now, float viewAngle = 80f)
        {
            if (bot == null || !bot.Alive || grid == null || size <= 0) return;

            Vector3 origin = bot.transform.position;
            Vector2Int originCell = grid.Cell(origin);
            if (grid.IsWalkable(originCell.x, originCell.y))
                lastSeen[originCell.x * size + originCell.y] = now;

            float halfAngle = viewAngle * 0.5f;
            float baseYaw = bot.Yaw;
            int steps = Mathf.FloorToInt(MaxViewRange / StepMeters);

            // akış tekrar: Görüş konisinde ışınları yürüt; engel çıkınca o ışını kes (en fazla ~140 örnek)
            for (int r = 0; r < RayCount; r++)
            {
                float t = RayCount > 1 ? (float)r / (RayCount - 1) : 0.5f;
                float yaw = baseYaw + Mathf.Lerp(-halfAngle, halfAngle, t);
                float rad = yaw * Mathf.Deg2Rad;
                float dx = Mathf.Sin(rad);
                float dz = Mathf.Cos(rad);

                for (int s = 1; s <= steps; s++)
                {
                    float dist = s * StepMeters;
                    int cx = Mathf.FloorToInt(origin.x + dx * dist);
                    int cz = Mathf.FloorToInt(origin.z + dz * dist);
                    if (!grid.IsWalkable(cx, cz)) break;
                    lastSeen[cx * size + cz] = now;
                }
            }
        }

        /// <summary>30 rastgele yürünebilir hücre arasından görülme yaşı, yakınlık ve bilinen kart yakınlığına göre en iyi arama noktasını seçer.</summary>
        public bool TryPickOldest(
            Character bot,
            System.Random rng,
            out Vector3 spot,
            IReadOnlyList<EnemyCard> cards = null,
            float now = -1f)
        {
            spot = default;
            if (bot == null || rng == null || grid == null || size <= 0) return false;
            if (now < 0f) now = Time.time;

            Vector3 botPos = bot.transform.position;
            Vector3 bestSpot = default;
            float bestScore = float.NegativeInfinity;

            float maxAge = 0f;

            for (int i = 0; i < SampleCount; i++)
            {
                Vector3 p = grid.RandomWalkablePoint(rng);
                candidates[i] = p;
                Vector2Int cell = grid.Cell(p);
                float age = grid.IsWalkable(cell.x, cell.y)
                    ? Mathf.Max(0f, now - lastSeen[cell.x * size + cell.y])
                    : 0f;
                ages[i] = age;
                if (age > maxAge) maxAge = age;
            }

            for (int i = 0; i < SampleCount; i++)
            {
                Vector3 p = candidates[i];
                float normAge = maxAge > 0.001f ? ages[i] / maxAge : 1f;
                float dist = PackageUtil.HorizontalDistance(botPos, p);
                float proximity = Mathf.Clamp01(1f - dist / 60f);
                float cardBonus = HasNearbyCard(p, cards, 12f) ? 0.3f : 0f;
                // Öndeki adaylara küçük pay: arama başında durduk yere sırt dönülmesin
                float frontBonus = Vector3.Dot(bot.transform.forward, (p - botPos).normalized) > 0.2f ? 0.15f : 0f;
                float score = normAge * 0.7f + proximity * 0.3f + cardBonus + frontBonus;

                if (score > bestScore)
                {
                    bestScore = score;
                    bestSpot = p;
                }
            }

            if (bestScore <= float.NegativeInfinity) return false;
            spot = bestSpot;
            return true;
        }

        /// <summary>Aday noktanın yakınında bilinen düşman kartı olup olmadığını döndürür.</summary>
        static bool HasNearbyCard(Vector3 point, IReadOnlyList<EnemyCard> cards, float radius)
        {
            if (cards == null || cards.Count == 0) return false;
            float radSqr = radius * radius;
            for (int i = 0; i < cards.Count; i++)
            {
                if (PackageUtil.HorizontalSqrDistance(point, cards[i].Position) <= radSqr)
                    return true;
            }
            return false;
        }
    }
}
