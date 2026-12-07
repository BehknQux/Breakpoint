using UnityEngine;

namespace Breakpoint.Game
{
    /// <summary>
    /// Öncelik ve paket puanlarının ortak 0-1 girdileri (tasarım sitesi "input" listesi). Hepsi BotContext'ten, hile olmadan okunur.
    /// </summary>
    public static class BotSignals
    {
        /// <summary>Can oranı: 0 boş, 1 tam.</summary>
        public static float Health(BotContext c) => c.MaxHealth > 0f ? Mathf.Clamp01(c.Health / c.MaxHealth) : 0f;

        /// <summary>Panik: toplam tehlikeden; acemide dik, proda yumuşak eğri (GDD 8.3.10).</summary>
        public static float Panic(BotContext c) =>
            1f - Mathf.Exp(-c.Summary.TotalDanger * Mathf.Lerp(2f, 0.8f, c.Aim.Skill));

        /// <summary>Beni görenler: bana bakan görünür düşman / 2, vuruluyorsam +0.5.</summary>
        public static float SeenBy(BotContext c) =>
            Mathf.Clamp01(c.Summary.WatchingMe * 0.5f + (c.Summary.UnderFire ? 0.5f : 0f));

        /// <summary>Yalnızlık: 0 iki arkadaş yanımda, 1 yalnız (15 m).</summary>
        public static float Alone(BotContext c) => 1f - Mathf.Clamp01((NearbyAllies(c, 15f)) / 2f);

        /// <summary>En emin kartın eminliği (bilinen düşman yoksa 0).</summary>
        public static float Confidence(BotContext c)
        {
            float best = 0f, now = Time.time;
            foreach (var card in c.Memory.Cards)
                best = Mathf.Max(best, card.Confidence(now, c.Settings.memoryFadeTime));
            return best;
        }

        /// <summary>Vurabilir miyim: en yakın tehdit menzile ne kadar yakın (0 menzil dışı, 1 dibimde).</summary>
        public static float CanHit(BotContext c) =>
            c.Range > 0f ? Mathf.Clamp01(1f - c.Summary.NearestThreat / c.Range) : 0f;

        /// <summary>Sayı dengesi 0-1: 0.5 eşit, 1 biz çok üstünüz.</summary>
        public static float Balance(BotContext c) => c.Summary.NumbersBalance / (1f + c.Summary.NumbersBalance);

        /// <summary>Etraf sakin mi: 1 sakin, 0 çok tehlikeli.</summary>
        public static float Calm(BotContext c) => 1f - Mathf.Clamp01(c.Summary.TotalDanger * 0.5f);

        /// <summary>Çekirdek elde mi (0/1).</summary>
        public static float Carrying(BotContext c) =>
            c.Match.Objective != null && c.Match.Objective.CarriedBy(c.Self) != null ? 1f : 0f;

        /// <summary>Botun açtığı yatırma ya da çalma kanalının doluluğu (0-1), kanal yoksa 0.</summary>
        public static float Channel(BotContext c) =>
            c.Match.Objective != null ? c.Match.Objective.ChannelProgress(c.Self) : 0f;

        /// <summary>Verilen yarıçaptaki canlı takım arkadaşı sayısı (kendisi hariç).</summary>
        public static int NearbyAllies(BotContext c, float radius)
        {
            int n = 0;
            Vector3 p = c.Self.transform.position;
            foreach (var ch in c.Match.Characters)
                if (ch != c.Self && ch.Alive && ch.Team == c.Self.Team && (ch.transform.position - p).sqrMagnitude <= radius * radius)
                    n++;
            return n;
        }
    }
}
