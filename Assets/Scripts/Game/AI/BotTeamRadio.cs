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

        /// <summary>Çağrı türü başına bir sonraki yayın zamanı.</summary>
        readonly float[] nextCallAt = new float[5];
        /// <summary>Hafızaya en son işlenen yardım çağrısının zamanı.</summary>
        float lastHelpHeard;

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
            Broadcast(now);
            HearHelpCall(now);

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

        /// <summary>Botun durumuna bakıp yardım, kule saldırısı ya da "iyiyiz" çağrısı yayınlar.</summary>
        /// <akış>Takıma durum bildir</akış>
        void Broadcast(float now)
        {
            Character self = context.Self;
            if (!self.Alive) return;
            TeamBoard board = TeamBoard.For(self.Team);

            bool engaged = context.HasTarget || (self.LastHitAt > 0f && now - self.LastHitAt < 2f);
            // akış soru: Birden fazla düşman var ya da canı azken çatışmada mı?
            if (context.VisibleEnemies.Count >= 2 || (engaged && BotSignals.Health(context) <= 0.4f))
            {
                EnemyCard card = PackageUtil.BestCard(context);
                Call(board, now, 2f, 4f, new TeamEvent
                {
                    Kind = TeamEventKind.NeedHelp, Sender = self, Position = self.transform.position,
                    Enemy = card?.Enemy, EnemyPosition = card?.Position ?? default
                });
            }
            else if (!board.HasActive(TeamEventKind.NeedHelp, now))
            {
                Call(board, now, 5f, 5f, new TeamEvent { Kind = TeamEventKind.AllGood, Sender = self, Position = self.transform.position });
            }

            var towers = context.Match.Objective?.Towers;
            if (towers == null) return;
            // akış tekrar: Kendi kulelerinden saldırı altında olanı bildir
            foreach (Tower tower in towers)
            {
                if (tower == null || tower.OwnerTeam != self.Team) continue;
                bool attacked = tower.Channeler != null;
                foreach (Character enemy in context.VisibleEnemies)
                    attacked |= enemy != null && PackageUtil.HorizontalSqrDistance(enemy.transform.position, tower.Position) <= 12f * 12f;
                if (!attacked) continue;
                Call(board, now, 2f, 3f, new TeamEvent { Kind = TeamEventKind.TowerUnderAttack, Sender = self, Position = tower.Position });
                break;
            }
        }

        /// <summary>Soğuma süresi dolduysa çağrıyı ayarlardaki telsiz gecikmesiyle yayınlar.</summary>
        void Call(TeamBoard board, float now, float cooldown, float duration, TeamEvent e)
        {
            if (now < nextCallAt[(int)e.Kind]) return;
            nextCallAt[(int)e.Kind] = now + cooldown;
            Vector2 range = context.Settings.teamShareDelay;
            board.Raise(e, now, Mathf.Lerp(range.x, range.y, (float)context.Rng.NextDouble()), duration);
        }

        /// <summary>Duyulan yardım çağrısındaki düşmanı hafızaya yazar; kartsız bot savaş önceliğine geçemez.</summary>
        void HearHelpCall(float now)
        {
            if (!context.Self.Alive || !TowerWatch.TryHelpCall(context, out TeamEvent e)) return;
            if (e.Time <= lastHelpHeard || e.Enemy == null || !e.Enemy.Alive) return;
            lastHelpHeard = e.Time;
            context.Memory.Report(e.Enemy, e.EnemyPosition, null, 0.8f, 1.5f, SenseKind.Team, e.Time);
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
