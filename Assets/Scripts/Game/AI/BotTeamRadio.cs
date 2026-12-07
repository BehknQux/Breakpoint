using System;
using System.Collections.Generic;
using UnityEngine;

namespace Breakpoint.Game
{
    /// <summary>
    /// Takım telsizi: botun kendi gözüyle fark ettiği düşmanları olasılık ve gecikmeyle canlı takım arkadaşlarının hafızasına iletir.
    /// </summary>
    public sealed class BotTeamRadio : IDisposable
    {
        /// <summary>Gecikme süresi dolunca alıcı arkadaşın hafızasına yazılacak bekleyen bilgi paketi.</summary>
        struct PendingMessage
        {
            public Character Recipient;
            public Character Enemy;
            public Vector3 Position;
            public float DeliverAt;
            /// <summary>Düşmanın görüldüğü an; kart bu anla damgalanır, böylece geç gelen haber yeni bilgiyi ezmez.</summary>
            public float SeenAt;
        }

        /// <summary>Bağlı botun ayar, rastgelelik ve maç karakterlerine eriştiği bağlam.</summary>
        readonly BotContext context;
        /// <summary>Teslim zamanını bekleyen mesajlar.</summary>
        readonly List<PendingMessage> pending = new List<PendingMessage>();
        /// <summary>Aynı düşman için en fazla saniyede bir paylaşım yapılmasını sağlayan zaman damgaları.</summary>
        readonly Dictionary<Character, float> lastSharedAt = new Dictionary<Character, float>();

        /// <summary>Takım telsizini başlatır ve botun kendi görme raporlarına abone olur.</summary>
        public BotTeamRadio(BotContext context)
        {
            this.context = context;
            context.Memory.SightReported += OnSightReported;
        }

        /// <summary>Görme olayı aboneliğini kaldırır ve bekleyen mesajları temizler.</summary>
        public void Dispose()
        {
            context.Memory.SightReported -= OnSightReported;
            pending.Clear();
        }

        /// <summary>Teslim zamanı gelen mesajları canlı takım arkadaşlarının hafızasına yazar.</summary>
        /// <akış>Bekleyen takım mesajlarını ilet</akış>
        public void Tick(float now)
        {
            for (int i = pending.Count - 1; i >= 0; i--)
            {
                PendingMessage msg = pending[i];
                if (now < msg.DeliverAt) continue;

                pending.RemoveAt(i);
                if (msg.Recipient == null || !msg.Recipient.Alive) continue;

                BotMemory memory = msg.Recipient.GetComponent<UtilityBrain>()?.Context?.Memory;
                memory?.Report(msg.Enemy, msg.Position, null, 0.8f, 1.5f, SenseKind.Team, msg.SeenAt);
            }
        }

        /// <summary>Görüşle düşman raporlandığında soğuma süresini kontrol eder ve her canlı arkadaş için ayrı ayrı gecikmeli mesaj kuyruğuna ekler.</summary>
        /// <akış>Düşmanı takıma bildir</akış>
        void OnSightReported(EnemyCard card)
        {
            if (!context.Self.Alive || card == null || card.Enemy == null) return;

            float now = Time.time;
            // akış soru: Bu düşman son 1 saniye içinde zaten paylaşıldı mı?
            if (lastSharedAt.TryGetValue(card.Enemy, out float lastAt) && now - lastAt < 1f) return;
            lastSharedAt[card.Enemy] = now;

            Vector2 delayRange = context.Settings.teamShareDelay;
            float shareChance = context.Settings.teamShareChance;

            // akış tekrar: Her canlı takım arkadaşı için | Olasılık ve gecikme arkadaş başına ayrı hesaplanır
            foreach (var mate in context.Match.Characters)
            {
                if (mate == null || mate == context.Self || !mate.Alive || mate.Team != context.Self.Team) continue;
                if (context.Rng.NextDouble() > shareChance) continue;

                float delay = Mathf.Lerp(delayRange.x, delayRange.y, (float)context.Rng.NextDouble());
                pending.Add(new PendingMessage
                {
                    Recipient = mate,
                    Enemy = card.Enemy,
                    Position = card.Position,
                    DeliverAt = now + delay,
                    SeenAt = now
                });
            }
        }
    }
}
