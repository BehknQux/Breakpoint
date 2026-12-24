using System.Collections.Generic;
using UnityEngine;

namespace Breakpoint.Game
{
    /// <summary>Kule aramalarında kullanılacak sahiplik süzgeci.</summary>
    public enum TowerFilter { Empty, Enemy, Own }

    /// <summary>Paketlerin paylaştığı durumsuz yardımcı işlevler.</summary>
    public static class PackageUtil
    {
        /// <summary>Hafızadaki en yüksek eminliğe sahip düşman kartını döndürür; kart yoksa null.</summary>
        public static EnemyCard BestCard(BotContext c)
        {
            EnemyCard best = null;
            float bestConf = -1f;
            float now = Time.time;
            float fade = c.Settings.memoryFadeTime;
            IReadOnlyList<EnemyCard> cards = c.Memory.Cards;
            for (int i = 0; i < cards.Count; i++)
            {
                EnemyCard card = cards[i];
                float conf = card.Confidence(now, fade);
                if (conf > bestConf)
                {
                    bestConf = conf;
                    best = card;
                }
            }
            return best;
        }

        /// <summary>Yüksekliği yoksayarak iki nokta arasındaki yatay mesafenin karesini döndürür.</summary>
        public static float HorizontalSqrDistance(Vector3 a, Vector3 b)
        {
            float dx = a.x - b.x, dz = a.z - b.z;
            return dx * dx + dz * dz;
        }

        /// <summary>Yüksekliği yoksayarak iki nokta arasındaki yatay mesafeyi döndürür.</summary>
        public static float HorizontalDistance(Vector3 a, Vector3 b) => Mathf.Sqrt(HorizontalSqrDistance(a, b));

        /// <summary>Verilen süzgece uyan en yakın kuleyi döndürür; görev yöneticisi veya kule yoksa null.</summary>
        public static Tower NearestTower(BotContext c, TowerFilter filter) => NearestTower(c, filter, c.Self.transform.position);

        /// <summary>Verilen süzgece uyan, verilen yere en yakın kuleyi döndürür.</summary>
        public static Tower NearestTower(BotContext c, TowerFilter filter, Vector3 pos)
        {
            var obj = c.Match.Objective;
            if (obj == null || obj.Towers == null) return null;

            int myTeam = c.Self.Team;
            Tower best = null;
            float bestSqr = float.MaxValue;
            IReadOnlyList<Tower> towers = obj.Towers;

            for (int i = 0; i < towers.Count; i++)
            {
                Tower t = towers[i];
                if (t == null) continue;
                bool match = filter switch
                {
                    TowerFilter.Empty => t.IsEmpty,
                    TowerFilter.Enemy => t.OwnerTeam >= 0 && t.OwnerTeam != myTeam,
                    TowerFilter.Own => t.OwnerTeam == myTeam,
                    _ => false
                };
                if (!match) continue;
                float sqr = HorizontalSqrDistance(pos, t.Position);
                if (sqr < bestSqr)
                {
                    bestSqr = sqr;
                    best = t;
                }
            }
            return best;
        }

        /// <summary>Çekirdek taşıyan canlı takım arkadaşını (kendisi hariç) döndürür; yoksa null.</summary>
        public static Character TeamCarrier(BotContext c)
        {
            var cores = c.Match.Objective?.Cores;
            if (cores == null) return null;
            foreach (Core core in cores)
            {
                Character carrier = core != null ? core.Carrier : null;
                if (carrier != null && carrier != c.Self && carrier.Alive && carrier.Team == c.Self.Team) return carrier;
            }
            return null;
        }

        /// <summary>Yerde duran en yakın çekirdeği döndürür; yoksa null.</summary>
        public static Core NearestGroundCore(BotContext c)
        {
            var obj = c.Match.Objective;
            if (obj == null || obj.Cores == null) return null;

            Vector3 pos = c.Self.transform.position;
            Core best = null;
            float bestSqr = float.MaxValue;
            IReadOnlyList<Core> cores = obj.Cores;

            for (int i = 0; i < cores.Count; i++)
            {
                Core core = cores[i];
                if (core == null || !core.OnGround) continue;
                float sqr = HorizontalSqrDistance(pos, core.Position);
                if (sqr < bestSqr)
                {
                    bestSqr = sqr;
                    best = core;
                }
            }
            return best;
        }

        /// <summary>Verilen mesafe aralığında (ve istenirse son vurulma süresinde) en yakın canlı takım arkadaşını döndürür.</summary>
        public static Character NearestAlly(BotContext c, float maxDist, float minDist = 0f, float recentlyHitWithin = -1f)
        {
            Vector3 pos = c.Self.transform.position;
            float maxSqr = maxDist * maxDist;
            float minSqr = minDist * minDist;
            float now = Time.time;
            Character best = null;
            float bestSqr = float.MaxValue;

            foreach (var ch in c.Match.Characters)
            {
                if (ch == null || ch == c.Self || !ch.Alive || ch.Team != c.Self.Team) continue;
                if (recentlyHitWithin >= 0f && (ch.LastHitAt <= 0f || now - ch.LastHitAt > recentlyHitWithin)) continue;

                float sqr = HorizontalSqrDistance(pos, ch.transform.position);
                if (sqr > maxSqr || sqr < minSqr) continue;
                if (sqr < bestSqr)
                {
                    bestSqr = sqr;
                    best = ch;
                }
            }
            return best;
        }
    }
}
