using System;
using UnityEngine;

namespace Breakpoint.Game
{
    /// <summary>
    /// Botun kulakları ve tehlike algısı: PerceptionBus üzerinden gelen ses, vurulma ve yakından geçen mermi
    /// olaylarını dikkat süzgecinden geçirip BotMemory.Report ile hafızaya yazar.
    /// </summary>
    public sealed class BotHearing : IDisposable
    {
        /// <summary>Hafıza, öncelik, ayarlar ve rastgelelik sağlayan bota özel bağlam.</summary>
        readonly BotContext context;

        /// <summary>İşitme sistemini başlatır ve PerceptionBus olaylarına abone olur.</summary>
        public BotHearing(BotContext context)
        {
            this.context = context;
            PerceptionBus.Sound += OnSound;
            PerceptionBus.Hit += OnHit;
            PerceptionBus.NearMiss += OnNearMiss;
        }

        /// <summary>PerceptionBus olay aboneliklerini kaldırır.</summary>
        public void Dispose()
        {
            PerceptionBus.Sound -= OnSound;
            PerceptionBus.Hit -= OnHit;
            PerceptionBus.NearMiss -= OnNearMiss;
        }

        /// <summary>Ses olayını menzil ve dikkat süzgecinden geçirir; duyulursa rastgele konumsal sapmayla hafızaya yazar.</summary>
        /// <akış>Ses duy</akış>
        void OnSound(Character source, Vector3 position, SoundKind kind)
        {
            // akış soru: Bot ölü mü veya kaynak düşman değil mi?
            if (!context.Self.Alive || source == null || source.Team == context.Self.Team) return;

            float range = RangeOf(kind);
            if (range <= 0f) return;

            float distance = Vector3.Distance(context.Self.transform.position, position);
            float intensity = 1f - distance / range;
            // akış soru: Ses menzil dışında mı?
            if (intensity <= 0f) return;

            // akış soru: Ses dikkat eşiğinin altında mı? | Önceliğe göre duyma eşiğinin altı yok sayılır
            if (intensity < ThresholdFor(context.Priority)) return;

            float radius = 2f + 0.25f * distance;
            Vector3 reportedPos = context.Grid.NearestWalkable(position + RandomOffsetInCircle(radius));
            float confidence = Mathf.Lerp(0.4f, 0.6f, intensity);

            // akış: Duyulan sesi hafızaya yaz
            context.Memory.Report(source, reportedPos, null, confidence, radius, SenseKind.Hearing, Time.time);
        }

        /// <summary>Vurulma olayını dikkat süzgecinden bağımsız olarak ateşi açan yönde hafızaya yazar.</summary>
        /// <akış>Vurulma tepkisi</akış>
        void OnHit(Character attacker, Character victim, Vector3 bulletDir)
        {
            if (!context.Self.Alive || victim != context.Self || attacker == null || attacker.Team == context.Self.Team) return;

            ReportShotDirection(attacker, victim, bulletDir, 0.6f, SenseKind.Hit);
            context.LastAttacker = attacker;
            context.LastAttackedAt = Time.time;
        }

        /// <summary>Yakından geçen mermi olayını dikkat süzgecinden bağımsız olarak atış yönünde hafızaya yazar.</summary>
        /// <akış>Yakından geçen mermi tepkisi</akış>
        void OnNearMiss(Character shooter, Character victim, Vector3 bulletDir)
        {
            if (!context.Self.Alive || victim != context.Self || shooter == null || shooter.Team == context.Self.Team) return;

            ReportShotDirection(shooter, victim, bulletDir, 0.5f, SenseKind.NearMiss);
            context.LastAttacker = shooter;
            context.LastAttackedAt = Time.time;
        }

        /// <summary>Merminin geldiği yönde 12 m'lik kaba tahmini yazar; taze ve daha dar bir görme/ses kartı varsa ona dokunmaz.</summary>
        void ReportShotDirection(Character shooter, Character victim, Vector3 bulletDir, float confidence, SenseKind source)
        {
            const float GuessDistance = 12f, FreshSeconds = 0.6f;
            float now = Time.time;
            foreach (var card in context.Memory.Cards)
            {
                if (card.Enemy == shooter && now - card.UpdatedAt < FreshSeconds &&
                    (card.Source == SenseKind.Sight || card.Source == SenseKind.Hearing) &&
                    card.Radius(now, context.Settings.memoryAreaGrowth) < GuessDistance)
                {
                    context.NoteThreat(shooter, card.Position, now);
                    return;
                }
            }

            // The bullet flew straight, so the shooter cannot be behind a wall: pull the guess closer until it sees us
            Vector3 at = victim.transform.position;
            float reach = GuessDistance;
            while (reach > 2f && !context.Grid.LineOfSight(at - bulletDir * reach, at)) reach -= 2f;
            context.NoteThreat(shooter, context.Grid.NearestWalkable(at - bulletDir * reach), now);

            Vector3 reportedPos = context.Grid.NearestWalkable(victim.transform.position - bulletDir * GuessDistance);
            context.Memory.Report(shooter, reportedPos, null, confidence, GuessDistance, source, now);
        }

        /// <summary>Ses türüne göre GameSettings'ten duyulabilir azami menzili döndürür.</summary>
        float RangeOf(SoundKind kind) => kind switch
        {
            SoundKind.Gunfire => context.Settings.gunfireRange,
            SoundKind.Footstep => context.Settings.footstepRange,
            SoundKind.Channel => context.Settings.channelRange,
            _ => 0f
        };

        /// <summary>Botun anlık önceliğine göre ses şiddeti eşiğini döndürür.</summary>
        float ThresholdFor(Priority priority) => priority switch
        {
            Priority.Survive => context.Settings.hearThresholdSurvive,
            Priority.Objective => context.Settings.hearThresholdObjective,
            Priority.Fight => context.Settings.hearThresholdFight,
            _ => context.Settings.hearThresholdObjective
        };

        /// <summary>Yatay düzlemde verilen yarıçap içinde eşit dağılımlı rastgele bir kayma vektörü üretir.</summary>
        Vector3 RandomOffsetInCircle(float radius)
        {
            double angle = context.Rng.NextDouble() * Math.PI * 2.0;
            float dist = Mathf.Sqrt((float)context.Rng.NextDouble()) * radius;
            return new Vector3(Mathf.Cos((float)angle) * dist, 0f, Mathf.Sin((float)angle) * dist);
        }
    }
}
