using System;
using UnityEngine;

namespace Breakpoint.Game
{
    /// <summary>Arama halkasını, gözetlenecek noktayı ve aday puanının ağırlıklarını tanımlar.</summary>
    public struct SpotQuery
    {
        public Vector3 Anchor;
        public float MinDist, MaxDist;
        public Vector3? Watch;
        public float Hidden, Sees, Near;
    }

    /// <summary>Paketler için botun bildiği yürünebilir hücrelerden ortak yer seçer.</summary>
    public static class SpotPicker
    {
        /// <summary>Bütün aktif tehditlerin görüş hattı dışındaki en yakın yürünebilir nokta; yoksa false.</summary>
        public static bool TryFindSafeCover(BotContext c, float maxDist, out Vector3 spot) =>
            TryFindNearest(c, maxDist, null, out spot);

        /// <summary>Noktayı aktif tehditlerden, görünen hedeften, en emin karttan ya da emin (>=0.5) hafıza kartlarından biri görüyorsa true.</summary>
        public static bool SeenByAnyThreat(BotContext c, Vector3 p)
        {
            foreach (var t in c.Threats)
                if (c.Grid.LineOfSight(t.Position, p)) return true;
            if (c.HasTarget && c.Grid.LineOfSight(c.Target.transform.position, p)) return true;
            EnemyCard best = PackageUtil.BestCard(c);
            if (best != null && c.Grid.LineOfSight(best.Position, p)) return true;
            float now = Time.time, fade = c.Settings.memoryFadeTime;
            var cards = c.Memory.Cards;
            for (int i = 0; i < cards.Count; i++)
                if (cards[i].Confidence(now, fade) >= 0.5f && c.Grid.LineOfSight(cards[i].Position, p)) return true;
            return false;
        }

        /// <summary>Hiçbir tehdidin görmediği en yakın yürünebilir nokta (SeenByAnyThreat ölçütüyle); yoksa false.</summary>
        public static bool TryFindCoverFromAll(BotContext c, float maxDist, out Vector3 spot)
        {
            spot = default;
            Vector3 self = c.Self.transform.position;
            Vector2Int center = c.Grid.Cell(self);
            int r = Mathf.CeilToInt(maxDist);
            float bestSqr = maxDist * maxDist;
            bool found = false;
            for (int x = center.x - r; x <= center.x + r; x++)
            for (int z = center.y - r; z <= center.y + r; z++)
            {
                if (!c.Grid.IsWalkable(x, z)) continue;
                Vector3 candidate = ArenaGrid.Center(x, z);
                float sqr = PackageUtil.HorizontalSqrDistance(self, candidate);
                if (sqr > bestSqr || SeenByAnyThreat(c, candidate)) continue;
                bestSqr = sqr;
                spot = candidate;
                found = true;
            }
            return found;
        }

        /// <summary>Botun en yakınındaki aktif tehdit düşmanı; tehdit yoksa null.</summary>
        public static Character NearestThreatEnemy(BotContext c, out Vector3 position)
        {
            Vector3 self = c.Self.transform.position;
            Character best = null;
            position = default;
            float bestSqr = float.MaxValue;
            foreach (var t in c.Threats)
            {
                float sqr = PackageUtil.HorizontalSqrDistance(self, t.Position);
                if (sqr >= bestSqr) continue;
                bestSqr = sqr;
                best = t.Enemy;
                position = t.Position;
            }
            return best;
        }

        /// <summary>
        /// Hayatta kalma paketleri için yer seçer: önce tüm tehditlere kapalı siper (full=true),
        /// yoksa tek düşmanı gören açı izolasyonu noktası (full=false); ikisi de yoksa false.
        /// </summary>
        /// <akış>Hayatta kalma yeri seç</akış>
        public static bool TryPickSurvivalSpot(BotContext c, SpotQuery q, Vector3 threat, out Vector3 spot, out bool full)
        {
            full = true;
            // akış: Puanlı seçici, sonra en yakın tüm-tehdit siperi, sonra yedek en yakın siper araması
            if (TryPick(c, q, out spot) && !SeenByAnyThreat(c, spot)) return true;
            if (TryFindCoverFromAll(c, q.MaxDist, out spot)) return true;
            if (c.Grid.TryFindHidingPoint(q.Anchor, threat, out spot) && !SeenByAnyThreat(c, spot)) return true;
            // akış: Tam siper yok; bir düşmanı gören izolasyon noktası ara
            full = false;
            Character primary = NearestThreatEnemy(c, out _);
            return primary != null && TryFindIsolation(c, primary, Mathf.Max(q.MaxDist, 12f), out spot);
        }

        /// <summary>Siper de izolasyon da yokken açıkta donmaz: düşmana dönük kalıp yana (hafif geri) kayarak çatışır.</summary>
        public static void MoveExposed(BotContext c, Vector3 enemyPos, float dt)
        {
            Vector3 away = c.Self.transform.position - enemyPos;
            away.y = 0f;
            if (away.sqrMagnitude < 0.0001f) away = -c.Self.transform.forward;
            Vector3 side = new Vector3(-away.z, 0f, away.x).normalized * c.StrafeSide;
            Vector3 dir = side + away.normalized * 0.4f;
            if (c.Mover.MoveDirection(dir, 1f, dt)) return;
            c.StrafeSide = -c.StrafeSide;
            if (!c.Mover.MoveDirection(-side + away.normalized * 0.4f, 1f, dt)) c.Mover.MoveDirection(away, 1f, dt);
        }

        /// <summary>Birincil tehdidi gören ama diğer aktif tehditlerden gizli en yakın nokta; başka tehdit yoksa false.</summary>
        public static bool TryFindIsolation(BotContext c, Character primary, float maxDist, out Vector3 spot)
        {
            spot = default;
            return c.Threats.Count >= 2 && c.Threats.Exists(t => t.Enemy == primary)
                && TryFindNearest(c, maxDist, primary, out spot);
        }

        /// <summary>Yakındaki hücreleri tarar; primary dışındaki hiçbir tehdidin görmediği (primary'yi ise gören) en yakınını seçer.</summary>
        static bool TryFindNearest(BotContext c, float maxDist, Character primary, out Vector3 spot)
        {
            spot = default;
            if (c.Threats.Count == 0) return false;
            Vector3 self = c.Self.transform.position;
            Vector2Int center = c.Grid.Cell(self);
            int r = Mathf.CeilToInt(maxDist);
            float bestSqr = maxDist * maxDist;
            bool found = false;
            for (int x = center.x - r; x <= center.x + r; x++)
            for (int z = center.y - r; z <= center.y + r; z++)
            {
                if (!c.Grid.IsWalkable(x, z)) continue;
                Vector3 candidate = ArenaGrid.Center(x, z);
                float sqr = PackageUtil.HorizontalSqrDistance(self, candidate);
                if (sqr > bestSqr) continue;
                bool fits = true;
                foreach (var threat in c.Threats)
                {
                    if (c.Grid.LineOfSight(threat.Position, candidate) == (threat.Enemy == primary)) continue;
                    fits = false;
                    break;
                }
                if (!fits) continue;
                bestSqr = sqr;
                spot = candidate;
                found = true;
            }
            return found;
        }

        /// <summary>Arama halkasından en fazla 40 farklı aday seçip gizlilik, görüş ve yakınlık puanıyla sıralar.</summary>
        /// <akış>Yer seç</akış>
        public static bool TryPick(BotContext c, SpotQuery q, out Vector3 spot)
        {
            spot = default;
            Vector3 self = c.Self.transform.position;
            float skill = c.Personality.Skill;
            float knownRadius = 10f + 30f * skill;
            float knownSqr = knownRadius * knownRadius;
            float minSqr = q.MinDist * q.MinDist, maxSqr = q.MaxDist * q.MaxDist;
            ArenaGrid grid = c.Grid;
            Vector3 radius = new Vector3(q.MaxDist, 0f, q.MaxDist);
            Vector2Int min = grid.Cell(q.Anchor - radius), max = grid.Cell(q.Anchor + radius);
            int minX = Mathf.Max(0, min.x), minZ = Mathf.Max(0, min.y);
            int maxX = Mathf.Min(grid.Size - 1, max.x), maxZ = Mathf.Min(grid.Size - 1, max.y);

            Span<Vector3> candidates = stackalloc Vector3[40];
            int eligible = 0;
            // akış tekrar: Halkadaki yürünebilir ve botun harita bilgisi mesafesindeki hücreler için
            for (int x = minX; x <= maxX; x++)
            for (int z = minZ; z <= maxZ; z++)
            {
                if (!grid.IsWalkable(x, z)) continue;
                Vector3 candidate = ArenaGrid.Center(x, z);
                float anchorSqr = PackageUtil.HorizontalSqrDistance(candidate, q.Anchor);
                if (anchorSqr < minSqr || anchorSqr > maxSqr) continue;
                if (PackageUtil.HorizontalSqrDistance(self, candidate) > knownSqr) continue;

                // akış: İlk 40 hücreyi al; sonraki her hücreye örneğe girme şansı ver
                int index = eligible < candidates.Length ? eligible : c.Rng.Next(eligible + 1);
                eligible++;
                if (index < candidates.Length) candidates[index] = candidate;
            }

            float bestScore = float.NegativeInfinity;
            float now = Time.time;
            var cards = c.Memory.Cards;
            Span<float> confidence = stackalloc float[cards.Count];
            for (int i = 0; i < cards.Count; i++)
                confidence[i] = cards[i].Confidence(now, c.Settings.memoryFadeTime);

            // akış tekrar: Örneklenen hücreleri puanla
            int count = Mathf.Min(eligible, candidates.Length);
            for (int i = 0; i < count; i++)
            {
                Vector3 candidate = candidates[i];
                // akış soru: Acemi bot bu hücreyi göremiyor mu?
                if (skill < 0.3f && !grid.LineOfSight(self, candidate)) continue;

                bool seesWatch = q.Watch.HasValue && grid.LineOfSight(candidate, q.Watch.Value);
                if (q.Sees > 0f && !seesWatch) continue;

                float exposure = 0f;
                // akış tekrar: Gizlilik puanı dolana kadar hücreyi gören kartların eminliğini topla
                for (int j = 0; q.Hidden != 0f && j < cards.Count && exposure < 1f; j++)
                {
                    if (confidence[j] > 0f && grid.LineOfSight(cards[j].Position, candidate))
                        exposure += confidence[j];
                }

                // akış soru: Saklanma istenirken hücre düşmana açık mı? | Açık hücre seçilmez, paket eski aramaya düşer
                if (q.Hidden > 0f && exposure >= 0.5f) continue;

                float distance = PackageUtil.HorizontalDistance(self, candidate);
                float score = q.Hidden * (1f - Mathf.Clamp01(exposure))
                    + q.Sees * (seesWatch ? 1f : 0f)
                    + q.Near * (1f - distance / knownRadius);
                if (score <= bestScore) continue;
                bestScore = score;
                spot = candidate;
            }

            return bestScore > float.NegativeInfinity;
        }
    }
}
