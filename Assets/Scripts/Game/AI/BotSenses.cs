using System.Collections.Generic;
using UnityEngine;

namespace Breakpoint.Game
{
    /// <summary>Rakipleri aralıklı tarar, fark etme çubuklarını ve düşman kartlarını günceller, eski eylemlere hedef seçer.</summary>
    public sealed class BotSenses
    {
        const float EdgeAngleFactor = 0.3f;
        const float NearDistance = 5f;
        const float FarDistance = 55f;
        const float FarDistanceFactor = 0.4f;
        const float MovingSpeed = 1f;
        const float MovingFactor = 1.5f;
        const float StillFactor = 0.7f;
        const float PartialVisibility = 0.6f;
        const float FocusedAttentionFactor = 0.7f;
        const float MinSkillFactor = 0.6f;
        const float MaxSkillFactor = 1.4f;
        const float BodySampleFraction = 0.5f;
        const float SightRadius = 0.5f;

        struct Notice
        {
            public float Meter;
            public Vector3 PreviousPosition;
        }

        readonly BotContext context;
        readonly Dictionary<Character, Notice> noticeByEnemy = new Dictionary<Character, Notice>();
        readonly float initialScanDelay;
        float? nextScan;
        float? lastScan;

        /// <summary>Algıyı kurar ve botların aynı karede taramasını önlemek için ilk taramayı rastgele geciktirir.</summary>
        public BotSenses(BotContext context)
        {
            this.context = context;
            // İlk taramayı bir tarama aralığına yay
            initialScanDelay = (float)context.Rng.NextDouble() * context.Settings.scanInterval;
        }

        /// <summary>Görüş taraması geldiğinde fark etme çubuklarını, hedefi, hafızayı ve özetleri günceller.</summary>
        /// <akış>Etrafına bak</akış>
        public void Sense(float now)
        {
            nextScan ??= now + initialScanDelay;
            // akış soru: Tarama vakti henüz gelmedi mi?
            if (now < nextScan.Value) return;
            GameSettings settings = context.Settings;
            float elapsed = lastScan.HasValue ? now - lastScan.Value : settings.scanInterval;
            lastScan = now;
            nextScan = now + settings.scanInterval;

            Character self = context.Self;
            Character previousTarget = context.HasTarget ? context.Target : null;
            Character nearest = null;
            float nearestDistanceSquared = float.PositiveInfinity;
            float skillFactor = Mathf.Lerp(MinSkillFactor, MaxSkillFactor, context.Aim.Skill);
            context.VisibleEnemies.Clear();
            context.VisibleParts.Clear();

            // akış: Canlı rakiplerin çubuklarını güncelle ve görünür adaylar arasından en yakını bul
            foreach (var enemy in context.Match.Characters)
            {
                if (enemy.Team == self.Team) continue;
                if (!enemy.Alive)
                {
                    noticeByEnemy.Remove(enemy);
                    continue;
                }

                Vector3 position = enemy.transform.position;
                bool sampledBefore = noticeByEnemy.TryGetValue(enemy, out Notice notice);
                float movingDistanceSquared = (position - notice.PreviousPosition).sqrMagnitude;
                float speedThresholdDistance = MovingSpeed * elapsed;
                bool moving = sampledBefore && elapsed > 0f &&
                              movingDistanceSquared > speedThresholdDistance * speedThresholdDistance;
                notice.PreviousPosition = position;

                float visibility = GetVisibility(enemy, out float angleFactor, out float distance);
                // akış soru: Rakibin gözü ya da gövdesi görünür mü?
                if (visibility > 0f)
                {
                    float distanceFactor = Mathf.Lerp(1f, FarDistanceFactor, Mathf.InverseLerp(NearDistance, FarDistance, distance));
                    float motionFactor = moving ? MovingFactor : StillFactor;
                    float attentionFactor = previousTarget != null && previousTarget != enemy ? FocusedAttentionFactor : 1f;
                    float fillRate = settings.noticeBaseRate * angleFactor * distanceFactor *
                                     motionFactor * visibility * attentionFactor * skillFactor;
                    // Tam karşıdaki yakın rakip daha çabuk fark edilir
                    if (angleFactor > 0.85f)
                        fillRate *= Mathf.Lerp(1.8f, 1f, Mathf.InverseLerp(4f, 12f, distance));
                    notice.Meter = Mathf.Clamp01(notice.Meter + fillRate * elapsed);
                }
                else
                {
                    notice.Meter = Mathf.Clamp01(notice.Meter - settings.noticeDecayRate * elapsed);
                }

                noticeByEnemy[enemy] = notice;
                if (visibility > 0f) context.VisibleParts[enemy] = visibility;
                // akış soru: Rakip görünmüyor ya da fark etme çubuğu henüz dolmadı mı?
                if (visibility <= 0f || notice.Meter < 1f) continue;

                context.Memory.Report(enemy, position, enemy.transform.forward, 1f, SightRadius, SenseKind.Sight, now);
                context.VisibleEnemies.Add(enemy);
                float distanceSquared = (position - self.transform.position).sqrMagnitude;
                if (distanceSquared < nearestDistanceSquared)
                {
                    nearestDistanceSquared = distanceSquared;
                    nearest = enemy;
                }
            }

            // akış: Hedef değiştiğinde tepki süresini başlat ve telemetri gönder
            context.Target = nearest;
            if (nearest != null && nearest != previousTarget)
            {
                context.SeenSince = now;
                self.Emit(new Breakpoint.Telemetry.TargetSpottedEvent
                {
                    target_id = nearest.PlayerId,
                    distance = Mathf.Sqrt(nearestDistanceSquared),
                });
            }

            // akış: Unutulan kartları çıkar, eski eylemlere en güvenilir konumu aktar ve özetleri hesapla
            context.Memory.Update(now);
            UpdateLastSeen(now);
            context.Summary.Compute(context, now);
        }

        /// <summary>En güvenilir düşman kartının konumunu ve güncellenme zamanını eski eylemlere aktarır.</summary>
        /// <akış>En güvenilir yeri aktar</akış>
        void UpdateLastSeen(float now)
        {
            EnemyCard best = null;
            float bestConfidence = float.NegativeInfinity;
            // akış: Eşit eminlikte en son güncellenen kartı seç
            foreach (var card in context.Memory.Cards)
            {
                float confidence = card.Confidence(now, context.Settings.memoryFadeTime);
                if (best == null || confidence > bestConfidence ||
                    (confidence == bestConfidence && CloserThan(card, best)))
                {
                    best = card;
                    bestConfidence = confidence;
                }
            }

            context.LastSeenPosition = best?.Position;
            context.LastSeenTime = best?.UpdatedAt ?? 0f;
        }

        /// <summary>Eşit eminlikte en yakın tehdidi seçmek için iki kartın bota uzaklığını karşılaştırır.</summary>
        bool CloserThan(EnemyCard a, EnemyCard b)
        {
            Vector3 p = context.Self.transform.position;
            return (a.Position - p).sqrMagnitude < (b.Position - p).sqrMagnitude;
        }

        /// <summary>Görüş menzilini ve yatay açıyı sınar, göz ve gövde ışınlarından görünürlük oranını çıkarır.</summary>
        float GetVisibility(Character enemy, out float angleFactor, out float distance)
        {
            Character self = context.Self;
            Vector3 eye = self.Eye;
            Vector3 enemyEye = enemy.Eye;
            Vector3 toEnemy = enemyEye - eye;
            distance = toEnemy.magnitude;
            angleFactor = 0f;
            // Rakip menzil ve yatay görüş açısı içinde mi?
            if (distance > context.SightRange) return 0f;

            Vector3 forward = self.transform.forward;
            forward.y = 0f;
            toEnemy.y = 0f;
            float angle = Vector3.Angle(forward, toEnemy);
            float halfAngle = context.Settings.viewAngle * 0.5f;
            if (angle > halfAngle) return 0f;
            angleFactor = Mathf.Lerp(1f, EdgeAngleFactor, Mathf.InverseLerp(0f, halfAngle, angle));

            // Göz ve gövde için ayrı görüş ışınları at
            Vector3 body = Vector3.Lerp(enemy.transform.position, enemyEye, BodySampleFraction);
            bool eyeVisible = HasClearRay(eye, enemyEye, enemy);
            bool bodyVisible = HasClearRay(eye, body, enemy);
            if (eyeVisible && bodyVisible) return 1f;
            return eyeVisible || bodyVisible ? PartialVisibility : 0f;
        }

        /// <summary>Örnek noktasına giden ışının ilk olarak hedef karaktere değip değmediğini sınar.</summary>
        internal static bool HasClearRay(Vector3 origin, Vector3 point, Character enemy)
        {
            Vector3 direction = point - origin;
            float distance = direction.magnitude;
            // Örnek noktası botun gözüyle aynı yerde mi?
            if (distance <= 0.6f) return true; // ray starting inside the enemy's collider misses it; nothing fits between at this range
            return Physics.Raycast(origin, direction / distance, out var hit, distance, Physics.DefaultRaycastLayers, QueryTriggerInteraction.Ignore)
                   && hit.collider.GetComponentInParent<Character>() == enemy;
        }

        /// <summary>Bot öldüğünde veya maç durduğunda fark etme çubuklarını ve hız örneklerini siler.</summary>
        internal void Clear()
        {
            // Bir sonraki taramayı önceki yaşamın süre ve konum örneklerinden ayır
            noticeByEnemy.Clear();
            nextScan = null;
            lastScan = null;
        }
    }
}
