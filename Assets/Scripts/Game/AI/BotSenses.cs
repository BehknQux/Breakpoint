using UnityEngine;

namespace Breakpoint.Game
{
    /// <summary>
    /// Botun gözleri: belirli aralıklarla görüş açısı ve menzili içindeki rakipleri ışın atarak tarar ve en yakın hedefi seçer.
    /// UtilityBrain her kare Sense metodunu çağırır; tespit edilen hedef ve son görülme konumu BotContext hafızasına yazılır.
    /// </summary>
    public sealed class BotSenses
    {
        /// <summary>Hedefin ve son görülme bilgilerinin yazılıp okunduğu bota özel hafıza.</summary>
        readonly BotContext context;
        /// <summary>Bir sonraki görüş taramasının yapılacağı oyun zamanı.</summary>
        float nextScan;

        /// <summary>Algı sistemini başlatır ve tüm botların aynı karede ışın atıp işlemciyi yormaması için ilk taramayı rastgele geciktirir.</summary>
        public BotSenses(BotContext context)
        {
            this.context = context;
            // Stagger the initial scan so bots do not all raycast in the same frame.
            nextScan = Time.time + (float)context.Rng.NextDouble() * context.Settings.scanInterval;
        }

        /// <summary>Tarama aralığı dolduğunda mevcut hedefin canlı ve görünür kalıp kalmadığını kontrol eder, gerekirse en yakın rakibi seçer ve son görülme konumunu günceller.</summary>
        /// <akış>Etrafına bak</akış>
        public void Sense(float now)
        {
            // akış soru: Bakma vakti gelmedi mi? | Gözler her kare değil, belirli aralıkla bakar
            if (now < nextScan) return;
            nextScan = now + context.Settings.scanInterval;

            // akış soru: Hedef öldü mü?
            if (context.Target != null && !context.Target.Alive)
            {
                // akış: Hedefi unut
                context.Target = null;
                context.LastSeenPosition = null;
            }

            // akış soru: Hedef yok ya da artık görünmüyor mu?
            if (context.Target == null || !CanSee(context.Target))
            {
                // akış: En yakın görünen düşmanı seç | Menzil, görüş açısı ve arada duvar olup olmadığına bakılır
                context.Target = FindNearestVisibleEnemy();
                if (context.Target != null)
                {
                    context.SeenSince = now;
                    context.Self.Emit(new Breakpoint.Telemetry.TargetSpottedEvent
                    {
                        target_id = context.Target.PlayerId,
                        distance = Vector3.Distance(context.Self.transform.position, context.Target.transform.position),
                    });
                }
            }

            // akış soru: Bir hedef var mı?
            if (context.Target != null)
            {
                // akış: Yerini aklında tut | Gözden kaybolursa kovalamak ya da kaçmak için
                context.LastSeenPosition = context.Target.transform.position;
                context.LastSeenTime = now;
            }
        }

        /// <summary>Maçtaki tüm karakterleri gezip farklı takımda, canlı ve görüş hattında olan en yakın rakibi bulur.</summary>
        Character FindNearestVisibleEnemy()
        {
            Character self = context.Self;
            Character best = null;
            float bestDist = float.MaxValue;
            foreach (var c in context.Match.Characters)
            {
                if (c.Team == self.Team || !c.Alive || !CanSee(c)) continue;
                float d = (c.transform.position - self.transform.position).sqrMagnitude;
                if (d < bestDist) { bestDist = d; best = c; }
            }
            return best;
        }

        /// <summary>Hedef karakterin menzil ve görüş açısı içinde olup olmadığını denetler, ardından göz hizasından fiziksel ışın atarak arada engel olmadığını doğrular.</summary>
        bool CanSee(Character other)
        {
            Character self = context.Self;
            Vector3 to = other.Eye - self.Eye;
            float dist = to.magnitude;
            if (dist > context.Settings.range) return false;
            if (dist <= 0.0001f) return true;
            if (Vector3.Angle(self.transform.forward, to) > context.Settings.viewAngle * 0.5f) return false;
            return Physics.Raycast(self.Eye, to / dist, out var hit, dist + 0.5f, ~0, QueryTriggerInteraction.Ignore)
                   && hit.collider.GetComponentInParent<Character>() == other;
        }
    }
}
