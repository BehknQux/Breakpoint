using System.Collections.Generic;
using System.Runtime.CompilerServices;
using UnityEngine;

namespace Breakpoint.Game
{
    /// <summary>
    /// Eller (GDD 8.3.8): hedef seçimi, paketin ateş kuralı, çatışma kararı ve nişan. Ateş edecek hedef yoksa c.LookPoint'e bakar.
    /// </summary>
    public sealed class BotHands
    {
        const float RecentFireWindow = 3f;
        const float TargetSwitchMargin = 0.25f;

        const float NearNoviceChance = 0.95f;
        const float NearIntermediateChance = 0.95f;
        const float NearProChance = 0.95f;
        const float MidNoviceChance = 0.90f;
        const float MidIntermediateChance = 0.75f;
        const float MidProChance = 0.50f;
        const float FarNoviceChance = 0.80f;
        const float FarIntermediateChance = 0.50f;
        const float FarProChance = 0.10f;
        const float NearDistance = 5f;
        const float MinRollWait = 1f;
        const float MaxRollWait = 2f;
        const float RerollChanceIncrease = 0.15f;
        const float BackTurnedAngle = 120f;

        static readonly ConditionalWeakTable<BotContext, BotHands> byContext =
            new ConditionalWeakTable<BotContext, BotHands>();

        readonly BotContext context;
        readonly Dictionary<Character, (Vector3 Position, int Frame)> enemyPositions =
            new Dictionary<Character, (Vector3 Position, int Frame)>();
        readonly Dictionary<Character, (bool Engaged, float NextRollAt, float LastChance)> engagements =
            new Dictionary<Character, (bool Engaged, float NextRollAt, float LastChance)>();
        readonly List<Character> expiredEngagements = new List<Character>();

        /// <summary>Verilen bağlam için elleri kurar ve bağlam tablosuna kaydeder.</summary>
        public BotHands(BotContext context)
        {
            this.context = context;
            byContext.Remove(context);
            byContext.Add(context, this);
        }

        /// <summary>Verilen bot bağlamının ellerini döndürür; kayıtlı değilse null.</summary>
        public static BotHands For(BotContext c) =>
            c != null && byContext.TryGetValue(c, out var hands) ? hands : null;

        /// <summary>Paket bu kare ateş edilmemesini istiyorsa true; her kare Tick sonunda sıfırlanır.</summary>
        public bool HoldFire;

        /// <summary>Şu an ateş edilen ya da izlenen düşman; yoksa null. Bot başı yazısı için.</summary>
        public Character FireTarget { get; private set; }

        /// <summary>Her kare, paketin Tick'inden sonra çağrılır.</summary>
        /// <akış>Ateş et ya da izle</akış>
        public void Tick(BotPackage package, float dt)
        {
            bool holdFire = HoldFire;
            HoldFire = false;

            float now = Time.time;
            int frame = Time.frameCount;
            Transform self = context.Self.transform;
            Vector3 moveDir = context.Mover.MoveDir;
            float ownMotion = MovementAccuracy(self.forward, moveDir);
            float skill = Mathf.Lerp(0.4f, 1f, context.Personality.Skill);
            float range = Mathf.Max(NearDistance, context.Range);
            FireRule rule = package?.FireRule ?? FireRule.None;

            Character bestTarget = null;
            float bestScore = float.NegativeInfinity;
            float bestVisibility = 1f;
            float bestDistance = 0f;
            Vector3 bestOffset = Vector3.zero;

            // akış: Görünen düşmanların hareketini ölç, paketin izin verdiği adayları puanla
            foreach (var enemy in context.VisibleEnemies)
            {
                if (enemy == null || !enemy.Alive) continue;
                Vector3 position = enemy.transform.position;
                bool moving = dt > 0f && enemyPositions.TryGetValue(enemy, out var previous) &&
                              previous.Frame == frame - 1 && (position - previous.Position).sqrMagnitude > dt * dt;
                enemyPositions[enemy] = (position, frame);

                Vector3 offset = position - self.position;
                float distance = offset.magnitude;
                offset.y = 0f;
                bool facesBot = Vector3.Angle(enemy.transform.forward, -offset) < 30f;
                // akış soru: Paketin ateş kuralı bu düşmana izin veriyor mu?
                if (!CanTarget(package, rule, enemy, facesBot, distance, offset, moveDir, now)) continue;

                float visibility = context.VisibleParts[enemy];
                float distanceFactor = Mathf.Lerp(1f, 0.3f, Mathf.InverseLerp(5f, range, distance));
                float chance = skill * distanceFactor * visibility * ownMotion * (moving ? 0.8f : 1f);
                float turnFactor = 1f - Vector3.Angle(self.forward, offset) / 180f;
                float score = (facesBot ? 1.5f : 1f) * 0.4f + chance * 0.4f + turnFactor * 0.2f;
                if (context.Aim.HitSince(enemy, now - RecentFireWindow)) score += 0.2f;
                if (enemy == FireTarget) score += TargetSwitchMargin;

                // akış soru: Aday en iyi puanı geçemedi mi?
                if (score < bestScore || (score == bestScore && bestTarget == FireTarget)) continue;
                bestTarget = enemy;
                bestScore = score;
                bestVisibility = visibility;
                bestDistance = distance;
                bestOffset = offset;
            }

            // akış: Ölen veya görüşten çıkan düşmanların çatışma kaydını sil
            foreach (var enemy in engagements.Keys)
                if (enemy == null || !enemy.Alive || !context.VisibleEnemies.Contains(enemy))
                    expiredEngagements.Add(enemy);
            foreach (var enemy in expiredEngagements)
                engagements.Remove(enemy);
            expiredEngagements.Clear();

            FireTarget = bestTarget;
            // akış soru: Ateş edilecek hedef yok mu?
            if (FireTarget == null)
            {
                if (context.LookPoint.HasValue)
                    context.Aim.LookTowards(context.LookPoint.Value, dt);
                else if (context.Mover.HasPath)
                    context.Aim.LookTowards(context.Mover.NextPoint, dt);
                else if (moveDir != Vector3.zero)
                    context.Aim.LookTowards(self.position + moveDir, dt);
                return;
            }

            MethodState methodState = MethodState.For(context);
            bool engaged = UpdateEngagement(FireTarget, bestOffset, bestDistance, range, now);
            // akış soru: Paket ateşi serbest bırakıyor ve bu düşmanla çatışma kararı verildi mi?
            if (!holdFire && engaged)
            {
                float errorScale = (1f / ownMotion) * (bestVisibility < 1f ? 1.5f : 1f);
                float fireBefore = context.Aim.LastFireTime;
                // shortcut: Hedef farklı olsa da en yakın görünen düşmanın fark edilme anını kullan.
                context.Aim.AimAndFire(FireTarget, context.SeenSince, dt, errorScale);
                // akış soru: Bu kare gerçekten ateş edildi mi?
                if (context.Aim.LastFireTime != fireBefore)
                    methodState.LastFiredTarget = FireTarget;
            }
            else
            {
                // akış: Ateş etmeden hedefi izle
                context.Aim.LookTowards(FireTarget.transform.position, dt);
            }
        }

        bool UpdateEngagement(Character enemy, Vector3 offset, float distance, float range, float now)
        {
            bool hasState = engagements.TryGetValue(enemy, out var state);
            if (state.Engaged) return true;

            // akış soru: Beklerken düşman saldırdı mı veya sırtını döndü mü?
            if (hasState && (AttackedRecently(enemy, now) ||
                             Vector3.Angle(enemy.transform.forward, -offset) > BackTurnedAngle))
            {
                engagements[enemy] = (true, 0f, 0f);
                return true;
            }

            float chance = EngagementChance(context.Personality.Skill, distance, range);
            // akış soru: İlk zar mı, bekleme bitti mi veya ihtimal yeterince arttı mı?
            if (hasState && now < state.NextRollAt && chance < state.LastChance + RerollChanceIncrease)
                return false;

            // akış: Çatışmak için zar at, tutmazsa tekrar zar atma zamanını kaydet
            bool engaged = Random.value < chance;
            engagements[enemy] = (engaged, engaged ? 0f : now + Random.Range(MinRollWait, MaxRollWait), chance);
            return engaged;
        }

        static float EngagementChance(float skill, float distance, float range)
        {
            float s = Mathf.Clamp01(skill);
            float near = InterpolateSkill(s, NearNoviceChance, NearIntermediateChance, NearProChance);
            if (distance <= NearDistance) return near;

            float far = InterpolateSkill(s, FarNoviceChance, FarIntermediateChance, FarProChance);
            if (distance >= range) return far;

            float mid = Mathf.Max(NearDistance, range * 0.5f);
            if (mid <= NearDistance)
                return Mathf.Lerp(near, far, Mathf.InverseLerp(NearDistance, range, distance));

            float middle = InterpolateSkill(s, MidNoviceChance, MidIntermediateChance, MidProChance);
            if (distance <= mid)
                return Mathf.Lerp(near, middle, Mathf.InverseLerp(NearDistance, mid, distance));

            return Mathf.Lerp(middle, far, Mathf.InverseLerp(mid, range, distance));
        }

        static float InterpolateSkill(float skill, float novice, float intermediate, float pro)
        {
            if (skill <= 0.5f) return Mathf.Lerp(novice, intermediate, skill / 0.5f);
            return Mathf.Lerp(intermediate, pro, (skill - 0.5f) / 0.5f);
        }

        /// <summary>Görünür bir düşmanın paketin ateş kuralına uyup uymadığını sınar.</summary>
        bool CanTarget(BotPackage package, FireRule rule, Character enemy, bool facesBot, float distance,
                       Vector3 offset, Vector3 moveDir, float now)
        {
            switch (rule)
            {
                case FireRule.Free:
                    return true;
                case FireRule.PathBlocker when moveDir != Vector3.zero:
                    return distance <= 12f && Vector3.Angle(moveDir, offset) < 60f;
                case FireRule.PathBlocker:
                case FireRule.ThreatOnly:
                    return facesBot || AttackedRecently(enemy, now);
                case FireRule.ExpectedSpot:
                    return package.IsExpectedSpot(context, enemy);
                default:
                    return false;
            }
        }

        /// <summary>Düşmanın kartında son iki saniyeden bir isabet veya yakın atış olup olmadığını sınar.</summary>
        bool AttackedRecently(Character enemy, float now)
        {
            // sight overwrites the card source every scan, so the shooter is remembered separately
            return enemy == context.LastAttacker && now - context.LastAttackedAt <= 2f;
        }

        /// <summary>Bakışa göre yürüyüş yönünün isabet üzerindeki çarpanını hesaplar.</summary>
        static float MovementAccuracy(Vector3 forward, Vector3 moveDir)
        {
            if (moveDir == Vector3.zero) return 1f;
            float angle = Vector3.Angle(forward, moveDir);
            if (angle <= 45f) return 0.75f;
            if (angle <= 135f) return 0.7f;
            return 0.55f;
        }
    }
}
