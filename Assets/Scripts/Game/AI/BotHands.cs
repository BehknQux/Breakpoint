using System.Collections.Generic;
using System.Runtime.CompilerServices;
using UnityEngine;

namespace Breakpoint.Game
{
    /// <summary>
    /// Eller (GDD 8.3.8): hedef seçimi, paketin ateş kuralı, "ateşe değer mi" ve nişan. Ateş edecek hedef yoksa c.LookPoint'e bakar.
    /// </summary>
    public sealed class BotHands
    {
        const float RecentFireWindow = 3f;
        const float TargetSwitchMargin = 0.25f;

        static readonly ConditionalWeakTable<BotContext, BotHands> byContext =
            new ConditionalWeakTable<BotContext, BotHands>();

        readonly BotContext context;
        readonly Dictionary<Character, (Vector3 Position, int Frame)> enemyPositions =
            new Dictionary<Character, (Vector3 Position, int Frame)>();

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
            float range = Mathf.Max(5f, context.Range);
            FireRule rule = package?.FireRule ?? FireRule.None;

            Character bestTarget = null;
            float bestScore = float.NegativeInfinity;
            float bestChance = 0f;
            float bestVisibility = 1f;
            bool bestFacesBot = false;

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
                bestChance = chance;
                bestVisibility = visibility;
                bestFacesBot = facesBot;
            }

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

            bool firedRecently = now - context.Aim.LastFireTime <= RecentFireWindow;
            MethodState methodState = MethodState.For(context);
            bool ambushFirstShot = context.Personality.Method == Method.Ambusher
                && methodState.LastFiredTarget != FireTarget;
            float highCost = ambushFirstShot ? 0.6f : 0.5f;
            float cost = rule == FireRule.ExpectedSpot || (!bestFacesBot && !firedRecently) ? highCost : 0.15f;
            // akış soru: Paket ateşi tutmuyor ve vurma şansı ateşin bedelini karşılıyor mu?
            if (!holdFire && bestChance >= cost)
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
