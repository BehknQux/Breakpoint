using System.Collections.Generic;
using System.Runtime.CompilerServices;
using UnityEngine;

namespace Breakpoint.Game
{
    /// <summary>
    /// Eller (GDD 8.3.8): hedef seçimi, paketin ateş kuralı ve nişan. Ateş edecek hedef yoksa ortak bakış sırasını izler.
    /// </summary>
    public sealed class BotHands
    {
        const float RecentFireWindow = 3f;
        const float TargetSwitchMargin = 0.25f;

        const float NearDistance = 5f;

        static readonly ConditionalWeakTable<BotContext, BotHands> byContext =
            new ConditionalWeakTable<BotContext, BotHands>();

        static readonly float[] GlanceAngles = { -105f, -75f, -45f, 45f, 75f, 105f };

        float nextGlanceAt, glanceUntil, idleSince = float.PositiveInfinity;
        Vector3 glancePoint;
        Character lastCombatTarget;
        Vector3 lastCombatPos, gazeDir;
        float lastCombatAt, gazeSwitchedAt;
        Character burstAttacker;
        float burstStartedAt, burstLastAt = float.NegativeInfinity;
        Vector3 idleForward;
        readonly List<Vector3> gazePath = new List<Vector3>();
        EnemyCard cornerCard;
        Vector3 cornerCardPosition;
        Vector3? knownCorner;
        float nextCornerAt;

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
            // tepki süresi saldırının ilk mermisinden sayılır; her yeni mermi sıfırlamaz
            if (context.LastAttacker != burstAttacker || context.LastAttackedAt - burstLastAt > 2f)
            {
                burstAttacker = context.LastAttacker;
                burstStartedAt = context.LastAttackedAt;
            }
            burstLastAt = context.LastAttackedAt;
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
                if (distance > range) continue;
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
                LookWithoutTarget(package, now, dt, moveDir);
                return;
            }

            lastCombatTarget = FireTarget;
            lastCombatPos = FireTarget.transform.position;
            lastCombatAt = now;
            gazeSwitchedAt = 0f;
            ResetGlance();

            // akış soru: Can azken uzaktaki hedefi bırakıp görünmeyen saldırgana dönmek gerekiyor mu?
            Character attacker = context.LastAttacker;
            if (context.Health < context.MaxHealth * 0.5f && (lastCombatPos - self.position).sqrMagnitude > 15f * 15f &&
                attacker != null && attacker != FireTarget && !context.VisibleEnemies.Contains(attacker) &&
                RecentAttackerPoint(now) is Vector3 attackerPoint)
            {
                context.Aim.LookTowards(WallSafe(attackerPoint), dt);
                return;
            }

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

        /// <summary>Ateş hedefi yokken bütün paketler için aynı bakış sırasını uygular.</summary>
        /// <akış>Bakış önceliğini seç</akış>
        void LookWithoutTarget(BotPackage package, float now, float dt, Vector3 moveDir)
        {
            Transform self = context.Self.transform;
            Vector3 position = self.position;

            // akış soru: Yakın zamanda saldıran ya da gözden yeni kaybolan bir düşman var mı?
            Vector3? attacker = RecentAttackerPoint(now);
            if (attacker.HasValue || HoldsLostCorner(now))
            {
                ResetGlance();
                Vector3 point = attacker.HasValue ? WallSafe(attacker.Value) : CornerLook();
                gazeDir = (point - position).normalized;
                context.Aim.LookTowards(point, dt);
                return;
            }

            // akış soru: Paketin önerdiği yöne ya da bilinen düşmana bakılabilir mi?
            Vector3? look = context.Intent.HasIntent ? context.Intent.WatchPoint : context.LookPoint;
            bool useHint = AcceptLook(look, moveDir, fullClearance: true);
            if (!useHint)
                look = KnownEnemyLook(now);
            if (useHint || AcceptLook(look, moveDir))
            {
                ResetGlance();
                Vector3 steady = Steady(look.Value, now);
                context.Aim.LookTowards(AcceptLook(steady, moveDir, useHint) ? steady : look.Value, dt);
                return;
            }

            // akış: Yolun ilerisine, o yön kapalıysa adım yönüne bak
            Vector3 ahead = context.Mover.HasPath ? context.Mover.LookAheadPoint : position;
            if (!OpenDirection(ahead, 2.5f))
                ahead = position + moveDir * 2.5f;
            if (context.Mover.HasPath || moveDir != Vector3.zero)
            {
                ahead = WallSafe(ahead);
                ResetGlance();
                Vector3 steady = Steady(ahead, now);
                context.Aim.LookTowards(OpenDirection(steady, 2.5f) ? steady : ahead, dt);
                return;
            }

            // akış soru: Başka işi olmayan bot yan koridora bakabilir mi?
            Vector3 forward = WallSafe(position + self.forward * 2.5f);
            if (context.VisibleEnemies.Count > 0)
                ResetGlance();
            else
            {
                // yan bakış bitince boştayken tuttuğu yöne döner
                if (float.IsPositiveInfinity(idleSince)) idleForward = self.forward;
                idleSince = Mathf.Min(idleSince, now);
                forward = WallSafe(position + idleForward * 2.5f);
                if (now - idleSince >= 2f && TryGlance(package, now, forward))
                    forward = WallSafe(glancePoint);
            }
            context.Aim.LookTowards(forward, dt);
        }

        /// <summary>Tepki süresi dolmuşsa yaşayan saldırganın hafızadaki konumunu döndürür.</summary>
        Vector3? RecentAttackerPoint(float now)
        {
            Character attacker = context.LastAttacker;
            if (attacker == null || !attacker.Alive || attacker.Team == context.Self.Team) return null;
            Vector2 reaction = context.Settings.reactionTime;
            if (now - context.LastAttackedAt > 2f ||
                now - burstStartedAt < Mathf.Lerp(reaction.x, reaction.y, context.Personality.Skill)) return null;

            var cards = context.Memory.Cards;
            for (int i = 0; i < cards.Count; i++)
                if (cards[i].Enemy == attacker) return cards[i].Position;
            return null;
        }

        /// <summary>Görüş kapalıysa ızgara yolunun görünen en ileri noktasını tutar.</summary>
        Vector3? KnownEnemyLook(float now)
        {
            EnemyCard card = PackageUtil.BestCard(context);
            if (card == null) return null;
            Vector3 from = context.Self.transform.position;
            Vector3 to = card.Position;
            if (context.Grid.LineOfSight(from, to)) return to;

            // akış soru: Kart değişti mi, yer değiştirdi mi ya da yarım saniye doldu mu?
            if (cornerCard != card || !cornerCardPosition.Equals(to) || now >= nextCornerAt)
            {
                cornerCard = card;
                cornerCardPosition = to;
                nextCornerAt = now + 0.5f;
                knownCorner = null;
                if (context.Grid.FindPath(from, to, gazePath))
                {
                    // akış tekrar: Yolun sonundan başlayarak görünen ilk noktayı ara
                    for (int i = gazePath.Count - 1; i >= 0; i--)
                    {
                        if (!context.Grid.LineOfSight(from, gazePath[i])) continue;
                        knownCorner = gazePath[i];
                        break;
                    }
                }
            }
            return knownCorner.HasValue && context.Grid.LineOfSight(from, knownCorner.Value) ? knownCorner : null;
        }

        /// <summary>Bakış yönü açık ve yürüyüşün ön yarısında mı?</summary>
        bool AcceptLook(Vector3? point, Vector3 moveDir, bool fullClearance = false) =>
            point.HasValue && Vector3.Dot(moveDir, point.Value - context.Self.transform.position) >= 0f &&
            OpenDirection(point.Value, 2.5f, fullClearance);

        /// <summary>İstenen yön kapalıysa ona en yakın açık yönü arar.</summary>
        Vector3 WallSafe(Vector3 point)
        {
            if (OpenDirection(point, 2.5f)) return point;
            Transform self = context.Self.transform;
            Vector3 dir = point - self.position;
            dir.y = 0f;
            dir = dir.sqrMagnitude >= 0.01f ? dir.normalized : self.forward;

            // akış tekrar: Önce 2.5 m açık açıları, dar yerde giderek daha kısa açıklıkları tara
            for (float distance = 2.5f; distance > 0.5f; distance -= 0.75f)
            {
                for (int i = 0; i < 16; i++)
                {
                    float angle = (i + 1) / 2 * 22.5f * (i % 2 == 0 ? -1f : 1f);
                    Vector3 candidate = self.position + Quaternion.Euler(0f, angle, 0f) * dir * distance;
                    if (context.Grid.LineOfSight(self.position, candidate)) return candidate;
                }
            }
            return self.position + self.forward;
        }

        /// <summary>Rakibin son görüldüğü açık köşeye bakar.</summary>
        Vector3 CornerLook() => WallSafe(lastCombatPos);

        /// <summary>Nokta yönündeki ilk metreler açık mı?</summary>
        bool OpenDirection(Vector3 point, float minClear, bool fullClearance = false)
        {
            Vector3 self = context.Self.transform.position;
            Vector3 dir = point - self;
            dir.y = 0f;
            if (dir.sqrMagnitude < 0.01f) return false;
            float dist = fullClearance ? minClear : Mathf.Min(dir.magnitude, minClear);
            return context.Grid.LineOfSight(self, self + dir.normalized * dist);
        }

        /// <summary>Canlı hedef gözden kaybolduğunda 2–2.4 saniye köşesini tutar.</summary>
        bool HoldsLostCorner(float now) =>
            lastCombatTarget != null && lastCombatTarget.Alive &&
            now - lastCombatAt <= Mathf.Max(2f, Mathf.Lerp(1.2f, 2.4f, context.Personality.Skill)) &&
            !context.VisibleEnemies.Contains(lastCombatTarget);

        void ResetGlance()
        {
            idleSince = float.PositiveInfinity;
            nextGlanceAt = glanceUntil = 0f;
        }

        /// <summary>Savaş dışında bakış 0.35 saniyede birden fazla büyük sıçrama yapmaz; yön saklayarak geçilen noktaya geri dönmeyi önler.</summary>
        Vector3 Steady(Vector3 point, float now)
        {
            Vector3 self = context.Self.transform.position;
            Vector3 next = point - self;
            next.y = 0f;
            if (next.sqrMagnitude < 0.0001f) return point;
            Vector3 nextDir = next.normalized;
            if (gazeDir.sqrMagnitude > 0.5f && Vector3.Angle(nextDir, gazeDir) > 20f)
            {
                bool wallAhead = !context.Grid.LineOfSight(self, self + gazeDir * 2.5f);
                if (!wallAhead && now - gazeSwitchedAt < 0.35f) return self + gazeDir * 10f;
                gazeSwitchedAt = now;
            }
            gazeDir = nextDir;
            return point;
        }

        /// <summary>Görünen düşman yokken yerinde bekleyen bot seyrek olarak yandaki en uzun açık koridora kısaca bakar; nöbet paketlerinde daha da seyrek.</summary>
        /// <akış>Yan koridoru kontrol et</akış>
        bool TryGlance(BotPackage package, float now, Vector3 mainPoint)
        {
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
            Vector3 main = mainPoint - self;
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
