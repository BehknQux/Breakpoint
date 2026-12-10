using System.Collections.Generic;
using System.Runtime.CompilerServices;
using UnityEngine;

namespace Breakpoint.Game
{
    /// <summary>
    /// Eller (GDD 8.3.8): hedef seçimi, paketin ateş kuralı ve nişan. Ateş edecek hedef yoksa c.LookPoint'e bakar.
    /// </summary>
    public sealed class BotHands
    {
        const float RecentFireWindow = 3f;
        const float TargetSwitchMargin = 0.25f;

        const float NearDistance = 5f;

        static readonly ConditionalWeakTable<BotContext, BotHands> byContext =
            new ConditionalWeakTable<BotContext, BotHands>();

        static readonly float[] GlanceAngles = { -105f, -75f, -45f, 45f, 75f, 105f };

        float nextGlanceAt, glanceUntil;
        Vector3 glancePoint;
        Character lastCombatTarget;
        Vector3 lastCombatPos, gazeDir;
        float lastCombatAt, gazeSwitchedAt;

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
            float range = Mathf.Max(NearDistance, context.Range);
            FireRule rule = package?.FireRule ?? FireRule.None;

            Character bestTarget = null;
            float bestScore = float.NegativeInfinity;
            float bestVisibility = 1f;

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
            }

            FireTarget = bestTarget;
            // akış soru: Ateş edilecek hedef yok mu?
            if (FireTarget == null)
            {
                // akış soru: Az önce kaybolan düşmanın köşesi hâlâ tutuluyor mu?
                if (HoldsLostCorner(now, moveDir))
                {
                    nextGlanceAt = glanceUntil = 0f;
                    Vector3 toLost = lastCombatPos - self.position;
                    toLost.y = 0f;
                    if (toLost.sqrMagnitude > 0.001f) gazeDir = toLost.normalized;
                    context.Aim.LookTowards(lastCombatPos, dt);
                }
                // akış soru: Beklerken yan koridora kısa bakış zamanı mı?
                else if (TryGlance(package, now, moveDir))
                    context.Aim.LookTowards(glancePoint, dt);
                else if (context.LookPoint.HasValue)
                    context.Aim.LookTowards(Steady(context.LookPoint.Value, now), dt);
                else if (context.Mover.HasPath)
                    context.Aim.LookTowards(Steady(context.Mover.LookAheadPoint, now), dt);
                else if (moveDir != Vector3.zero)
                    context.Aim.LookTowards(Steady(self.position + moveDir, now), dt);
                return;
            }

            lastCombatTarget = FireTarget;
            lastCombatPos = FireTarget.transform.position;
            lastCombatAt = now;
            gazeSwitchedAt = 0f;
            nextGlanceAt = glanceUntil = 0f;

            MethodState methodState = MethodState.For(context);
            // akış soru: Paket ateşi serbest bırakıyor mu?
            if (!holdFire)
            {
                float errorScale = bestVisibility < 1f ? 1.5f : 1f; // BotAim adds the movement penalty from real speed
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

        /// <summary>Hedef siper arkasına girdiyse beceriye göre 1.2-2.4 sn kaybolduğu köşeye bakmayı sürdürür (ters yöne kaçmıyorsa).</summary>
        bool HoldsLostCorner(float now, Vector3 moveDir)
        {
            if (lastCombatTarget == null || !lastCombatTarget.Alive) return false;
            if (now - lastCombatAt > Mathf.Lerp(1.2f, 2.4f, context.Personality.Skill)) return false;
            if (context.VisibleEnemies.Contains(lastCombatTarget)) return false; // not lost, only not targetable
            Vector3 self = context.Self.transform.position;
            Vector3 toLost = lastCombatPos - self;
            toLost.y = 0f;
            if (moveDir != Vector3.zero && toLost.sqrMagnitude > 0.01f && Vector3.Dot(moveDir.normalized, toLost.normalized) < -0.35f)
                return false;
            return toLost.sqrMagnitude < 8f * 8f || context.Grid.LineOfSight(self, lastCombatPos);
        }

        /// <summary>Savaş dışında bakış 0.3 saniyede birden fazla büyük sıçrama yapmaz; yön saklayarak geçilen noktaya geri dönmeyi önler.</summary>
        Vector3 Steady(Vector3 point, float now)
        {
            Vector3 self = context.Self.transform.position;
            Vector3 next = point - self;
            next.y = 0f;
            if (next.sqrMagnitude < 0.0001f) return point;
            Vector3 nextDir = next.normalized;
            if (gazeDir.sqrMagnitude > 0.5f && Vector3.Angle(nextDir, gazeDir) > 20f)
            {
                if (now - gazeSwitchedAt < 0.3f) return self + gazeDir * 10f;
                gazeSwitchedAt = now;
            }
            gazeDir = nextDir;
            return point;
        }

        /// <summary>Görünen düşman yokken yerinde bekleyen bot seyrek olarak yandaki en uzun açık koridora kısaca bakar; nöbet paketlerinde daha da seyrek.</summary>
        /// <akış>Yan koridoru kontrol et</akış>
        bool TryGlance(BotPackage package, float now, Vector3 moveDir)
        {
            // akış soru: Düşman görünüyor, yürüyor ya da ana açısı yok mu?
            if (context.VisibleEnemies.Count > 0 || !context.LookPoint.HasValue || moveDir != Vector3.zero)
            {
                nextGlanceAt = glanceUntil = 0f;
                return false;
            }
            if (now < glanceUntil) return true;

            string id = package?.Id;
            bool guarding = id == "holdcorner" || id == "defendtower" || id == "guardfromafar";
            float skill = context.Personality.Skill;
            float roll = (float)context.Rng.NextDouble();
            // akış: Bekleme süresini seç | Nöbette 7-10 sn, pro 4.5-6, orta 5.5-7.5, acemi çok seyrek
            float wait = guarding ? Mathf.Lerp(7f, 10f, roll)
                : skill >= 0.7f ? Mathf.Lerp(4.5f, 6f, roll)
                : Mathf.Lerp(5.5f, 7.5f, roll) * (skill < 0.3f ? 3f : 1f);
            if (nextGlanceAt == 0f) nextGlanceAt = now + wait;
            if (now < nextGlanceAt) return false;
            nextGlanceAt = now + wait;

            Vector3 self = context.Self.transform.position;
            Vector3 main = context.LookPoint.Value - self;
            main.y = 0f;
            if (main.sqrMagnitude < 0.01f) main = context.Self.transform.forward;
            main.Normalize();
            float best = 0f;
            int ties = 0;
            // akış tekrar: Yan açıların her biri için | En uzun açık koridor, eşitlikte rastgele
            foreach (float angle in GlanceAngles)
            {
                Vector3 dir = Quaternion.Euler(0f, angle, 0f) * main;
                float length = 10f;
                while (length >= 6f && !context.Grid.LineOfSight(self, self + dir * length)) length -= 2f;
                if (length < 6f || length < best) continue;
                ties = length > best ? 1 : ties + 1;
                best = length;
                if (context.Rng.Next(ties) == 0) glancePoint = self + dir * length;
            }
            // akış soru: Açık koridor yok mu? | Ana açıda kalır
            if (best == 0f) return false;
            glanceUntil = now + 0.5f + (float)context.Rng.NextDouble() * 0.3f;
            return true;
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
