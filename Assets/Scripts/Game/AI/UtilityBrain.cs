using System;
using System.Collections.Generic;
using UnityEngine;

namespace Breakpoint.Game
{
    /// <summary>
    /// Duyulardan gelen olayları zilde birleştirir, önceliği ve o önceliğin paketini seçer.
    /// Paket, eller ve mover her kare birlikte çalışır.
    /// </summary>
    public sealed class UtilityBrain : MonoBehaviour
    {
        enum BellLayer { None, Package, Priority }
        enum BellReaction { None, Full, Shortest, Short }

        public enum CauseKind { None, EnemySight, Hit, Sound, TeamIntel, TeamHelp, LowHealth, LostTarget, Search }

        public struct DecisionRecord
        {
            public float Time;
            public Priority Priority;
            public string PackageLabel;
            public string Reason;
            public CauseKind CauseKind;
            public Character CauseEnemy;
            public Vector3? CausePoint;
        }

        public DecisionRecord LastDecision { get; private set; }
        public IReadOnlyList<DecisionRecord> DecisionHistory => decisionHistory;
        const int DecisionHistoryLimit = 5;
        readonly List<DecisionRecord> decisionHistory = new List<DecisionRecord>(DecisionHistoryLimit);

        /// <summary>Algının, paketlerin ve ellerin paylaştığı hafıza ve çalışma tahtası.</summary>
        public BotContext Context { get; private set; }
        /// <summary>Şu an çalışan paket, paket yoksa null.</summary>
        public BotPackage CurrentPackage => Context?.Package;
        /// <summary>Botun izlediği öncelik.</summary>
        public Priority CurrentPriority => Context?.Priority ?? Priority.Objective;
        /// <summary>Son öncelik puanları, Priority sırasıyla. Seçilemeyen öncelikler NaN olur.</summary>
        public float[] PriorityScores { get; } = new[] { float.NaN, float.NaN, float.NaN };
        /// <summary>Son seçimde değerlendirilen paketler ve puanları.</summary>
        public (BotPackage package, float score)[] PackageScores { get; private set; } = Array.Empty<(BotPackage, float)>();
        /// <summary>Bekleyen zilin Türkçe adı, zil yoksa boş metin.</summary>
        public string PendingBell { get; private set; } = "";

        /// <summary>Botun beceri seviyesi, amacı ve yöntemi.</summary>
        public BotPersonality Personality => Context?.Personality;
        /// <summary>Geliştirici panelinin okuyabildiği gerçek beceri değeri (0-1).</summary>
        public float Skill => Context?.Aim.Skill ?? 0f;
        /// <summary>Bota verilen hile; hilesizse null.</summary>
        public Cheat Cheat { get; private set; }

        BotSenses senses;
        BotHearing hearing;
        BotTeamRadio radio;
        BotHands hands;

        readonly Dictionary<EnemyCard, (SenseKind source, float updatedAt)> cardUpdates =
            new Dictionary<EnemyCard, (SenseKind source, float updatedAt)>();
        readonly Dictionary<EnemyCard, (SenseKind source, float updatedAt, Vector3 position)> cardsBeforeSight =
            new Dictionary<EnemyCard, (SenseKind source, float updatedAt, Vector3 position)>();
        readonly HashSet<(EnemyCard card, Tower tower)> cardsInsideTowers = new HashSet<(EnemyCard, Tower)>();
        readonly List<BotPackage> runnablePackages = new List<BotPackage>();
        readonly bool[] runnablePriorities = new bool[3];
        readonly List<(BotPackage package, float score)> scoredPackages = new List<(BotPackage, float)>();

        BellLayer pendingLayer;
        DecisionRecord pendingCause;
        float bellAt = float.PositiveInfinity;
        float reactionTime;
        float nextPriorityDecision, nextPackageDecision;
        float nextSearchMarkAt, nextBoardPostAt;
        float priorityLockedUntil;
        float nextHearingBellAt;
        float packageEnteredAt, packageHold;
        bool initialDecision = true;
        bool hasPriority;
        float reflexAt = float.PositiveInfinity, reflexUntil;
        Vector3? reflexSpot;
        Vector3 reflexLook;

        float lastHitAt, lastHealth;
        bool observedHit;
        Character previousTarget;
        Vector3? previousTargetPoint;
        bool wasCarrying;
        bool packageWasInvalid, packageWasFinished;

        /// <summary>Botun bağlamını, duyularını ve ellerini kurar, zil olaylarına abone olur.</summary>
        public void Init(
            Character character,
            MatchManager match,
            ArenaGrid grid,
            GameSettings settings,
            Cheat cheat,
            BotPersonality personality,
            int seed)
        {
            Cheat = cheat;
            var rng = new System.Random(seed);
            var mover = new BotMover(character, grid, cheat);
            var aim = new BotAim(character, settings, cheat, personality.Skill, rng, personality.Motivation, personality.Focus);
            Context = new BotContext(character, match, settings, grid, mover, aim, rng) { Personality = personality };
            mover.SetMemory(Context.Memory, settings.memoryFadeTime);
            senses = new BotSenses(Context);
            hearing = new BotHearing(Context);
            radio = new BotTeamRadio(Context);
            hands = new BotHands(Context);
            reactionTime = Mathf.Lerp(settings.reactionTime.x, settings.reactionTime.y, aim.Skill);
            float d = 1f - personality.Motivation;
            if (d > 0f) reactionTime *= 1f + 0.65f * d * (1f - personality.Focus);
            lastHealth = BotSignals.Health(Context);
            lastHitAt = character.LastHitAt;
            Context.Memory.Forgotten += OnCardForgotten;
            PerceptionBus.NearMiss += OnNearMiss;
        }

        /// <summary>Algıyı günceller, zamanı gelen kararları alır ve paketi, elleri ve hareketi yürütür.</summary>
        /// <akış>Botun bir karesi</akış>
        void Update()
        {
            if (Context == null) return;
            // akış soru: Öldü mü, maç bitti mi?
            if (!Context.Self.Alive || !Context.Match.Running)
            {
                // akış: Dur, hafızayı ve zili temizle
                Stop();
                return;
            }

            float now = Time.time, dt = Time.deltaTime;
            // akış: Görüş taramasından önce gelen haber ve sesleri kaydet
            cardsBeforeSight.Clear();
            foreach (var card in Context.Memory.Cards)
                cardsBeforeSight[card] = (card.Source, card.UpdatedAt, card.Position);

            // akış: Etrafına bak | Görünür rakipleri fark et ve hafızayı güncelle
            senses.Sense(now);
            // akış: Görünen düşmanları aktif tehdit listesine yaz
            foreach (var enemy in Context.VisibleEnemies)
                if (enemy != null && enemy.Alive) Context.NoteThreat(enemy, enemy.transform.position, now);
            if (now >= nextSearchMarkAt)
            {
                nextSearchMarkAt = now + 0.25f;
                SearchMap.For(Context.Self.Team, Context.Grid).MarkSeen(Context.Self, now, Context.Settings.viewAngle);
            }
            // akış: Takım telsizini işlet | Gecikmesi dolan düşman bilgilerini ilet
            radio.Tick(now);
            // akış: Zil olaylarını topla
            CollectBells(now);
            // akış: Zamanı gelen kararı al
            DecisionRecord? decision = ThinkWhenDue(now);

            // akış soru: Vurulma refleksi bacakları devraldı mı? | Paket silinmez, yalnızca bu sırada yürütülmez
            BotIntent previousIntent = Context.Intent;
            Context.Intent = default;
            bool reflexWalking = TickHitReflex(now);
            if (reflexWalking)
                // refleks bacakları ve bakışı devralır; çatıştığı düşman bilgisi silinmez
                Context.Intent = new BotIntent
                {
                    HasIntent = true, Approach = Approach.Evade, Route = RouteStyle.Shortest,
                    MoveGoal = reflexSpot, WatchPoint = reflexLook, FocusEnemy = previousIntent.FocusEnemy,
                };
            else
                // akış: Seçili paketi çalıştır
                CurrentPackage?.Tick(Context, dt);
            if (decision.HasValue) RecordDecision(decision.Value, reflexWalking);
            else if (!reflexWalking && !LastDecision.CausePoint.HasValue &&
                (LastDecision.CauseKind == CauseKind.TeamHelp || LastDecision.CauseKind == CauseKind.Search) &&
                CurrentPackage != null)
                FillDecisionPoint();

            if (Context.Package != null && now >= nextBoardPostAt)
            {
                nextBoardPostAt = now + 0.5f;
                TeamBoard.For(Context.Self.Team).Post(Context.Self, Context.Package.Id, Context.ObjectivePoint ?? Context.HidePoint ?? Context.Self.transform.position, now, Context.Settings.teamShareDelay.x);
            }
            // akış: Niyete göre yürü | Paketin ateş kuralını ve bakışı uygula
            ApplyLocomotion(reflexWalking);
            hands.Tick(CurrentPackage, dt);
            Context.Mover.Tick(dt);
        }

        /// <summary>Yürümenin tek merkezi: refleks yürüyorsa dokunmaz, yoksa niyetin hedefine yürür ya da durur.</summary>
        /// <akış>Niyete göre yürü</akış>
        void ApplyLocomotion(bool reflexWalking)
        {
            // refleks sipere kendi yürüyüşünü TickHitReflex içinde yaptı; eski paketler de kendi Mover çağrılarını yaptı
            if (reflexWalking || !Context.Intent.HasIntent) return;
            BotIntent intent = Context.Intent;
            if (intent.MoveGoal.HasValue)
                Context.Mover.MoveTo(intent.MoveGoal.Value, intent.Route);
            // paket bu kare doğrudan yana kaydıysa (strafe, geri yürüme) onu ezme
            else if (!Context.Mover.MovedDirectly)
                Context.Mover.Stop();
        }

        /// <summary>Vurulan botu çapraz ateşte açı izolasyonuna, yoksa güvenli sipere yürütür; yürütürken true döner.</summary>
        /// <akış>Vurulma refleksi</akış>
        bool TickHitReflex(float now)
        {
            // akış soru: Refleks vakti geldi mi ve bot zaten sipere koşmuyor mu?
            if (now >= reflexAt)
            {
                reflexAt = float.PositiveInfinity;
                if (!reflexSpot.HasValue && TryPickReflexSpot(now, out Vector3 spot, out Vector3 look))
                {
                    reflexSpot = spot;
                    reflexUntil = now + 2f;
                    reflexLook = look;
                    Context.LookPoint = look;
                    if (CurrentPackage is AttackPackage) AttackPackage.TakeCover(Context, spot, look);
                    Context.Mover.Stop();
                    Context.Mover.Replan();
                }
            }
            if (!reflexSpot.HasValue) return false;

            Context.Mover.MoveTo(reflexSpot.Value, RouteStyle.Shortest);
            // akış soru: Sipere vardı, yol bitti ya da süre doldu mu?
            if (now < reflexUntil && Context.Mover.HasPath &&
                PackageUtil.HorizontalSqrDistance(Context.Self.transform.position, reflexSpot.Value) > 0.36f)
                return true;
            reflexSpot = null;
            Context.Mover.Replan(); // paket kaldığı yerden akıcı devralsın
            return false;
        }

        /// <summary>Önce hedefi tek başına bırakan açıyı, olmazsa tam güvenli siperi arar; açıkta kalındıysa false.</summary>
        bool TryPickReflexSpot(float now, out Vector3 spot, out Vector3 look)
        {
            const float ReflexReach = 6f;
            spot = look = default;
            Context.PruneThreats(now);
            if (Context.Threats.Count == 0) return false;

            Character first = Context.HasTarget ? Context.Target : Context.LastAttacker;
            int primary = Mathf.Max(0, Context.Threats.FindIndex(t => t.Enemy == first));
            look = Context.Threats[primary].Position;
            if (SpotPicker.TryFindIsolation(Context, Context.Threats[primary].Enemy, ReflexReach, out spot)) return true;
            foreach (var threat in Context.Threats)
            {
                if (!SpotPicker.TryFindIsolation(Context, threat.Enemy, ReflexReach, out spot)) continue;
                look = threat.Position;
                return true;
            }
            return SpotPicker.TryFindSafeCover(Context, ReflexReach, out spot);
        }

        /// <summary>Can, hasar, çekirdek, hedef ve paket durumundaki geçişleri zile yazar.</summary>
        /// <akış>Zil olaylarını topla</akış>
        void CollectBells(float now)
        {
            // akış soru: Bot vuruldu mu? | Hasar önceliğin asgari kalma süresini keser
            float hitAt = Context.Self.LastHitAt;
            float health = BotSignals.Health(Context);
            DecisionRecord hitCause = default;
            if (hitAt != lastHitAt)
            {
                observedHit = true;
                hitCause = HitCause(health);
                priorityLockedUntil = now;
                // Novices react later, but everyone reacts
                reflexAt = Mathf.Min(reflexAt, now + Mathf.Lerp(0.5f, 0.1f, Personality.Skill));
                Ring(BellLayer.Priority, BellReaction.Shortest, "Vuruldum", hitAt, hitCause);
            }
            lastHitAt = hitAt;

            if (lastHealth > 0.25f && health <= 0.25f)
                Ring(BellLayer.Priority, BellReaction.None, "Can %25 eşiğini geçti", now, hitCause);
            else if (lastHealth > 0.5f && health <= 0.5f)
                Ring(BellLayer.Priority, BellReaction.None, "Can %50 eşiğini geçti", now, hitCause);
            lastHealth = health;

            bool carrying = BotSignals.Carrying(Context) > 0f;
            if (carrying != wasCarrying)
                Ring(BellLayer.Priority, BellReaction.None, carrying ? "Çekirdek alındı" : "Çekirdek bırakıldı", now);
            wasCarrying = carrying;

            if (previousTargetPoint.HasValue && !Context.HasTarget)
                Ring(BellLayer.Package, BellReaction.Short, "Düşman gözden kayboldu", now,
                    Cause(CauseKind.LostTarget, "Düşman gözden kayboldu", previousTarget, previousTargetPoint));
            previousTarget = Context.HasTarget ? Context.Target : null;
            previousTargetPoint = previousTarget != null ? previousTarget.transform.position : (Vector3?)null;

            CollectCardBells(now);

            BotPackage package = CurrentPackage;
            if (package == null) return;
            // akış soru: Paket yeni mi tamamlandı, yoksa artık yapılamıyor mu?
            bool invalid = !package.CanRun(Context);
            bool finished = !invalid && package.Finished(Context);
            if (invalid && !packageWasInvalid)
                Ring(BellLayer.Package, BellReaction.None, "Paket artık yapılamıyor", now);
            else if (finished && !packageWasFinished)
                Ring(BellLayer.Package, BellReaction.None, "Paket bitti", now);
            packageWasInvalid = invalid;
            packageWasFinished = finished;
        }

        /// <summary>Yeni veya işitmeyle güncellenen kartları ve dost kulelere giren kartları saptar.</summary>
        /// <akış>Kart olaylarını topla</akış>
        void CollectCardBells(float now)
        {
            var towers = Context.Match.Objective?.Towers;
            // akış tekrar: Her düşman kartı için | Kaynağı, güncelleme anını ve kulelere girişini izle
            foreach (var card in Context.Memory.Cards)
            {
                if (cardsBeforeSight.TryGetValue(card, out var before))
                    CollectCardUpdate(card, before.source, before.updatedAt, before.position, now);
                CollectCardUpdate(card, card.Source, card.UpdatedAt, card.Position, now);

                if (towers == null) continue;
                foreach (var tower in towers)
                {
                    if (tower == null) continue;
                    var entry = (card, tower);
                    Vector3 offset = card.Position - tower.Position;
                    offset.y = 0f;
                    bool inside = tower.OwnerTeam == Context.Self.Team && offset.sqrMagnitude <= tower.Radius * tower.Radius;
                    if (!inside) cardsInsideTowers.Remove(entry);
                    else if (cardsInsideTowers.Add(entry))
                        Ring(BellLayer.Priority, BellReaction.Full, "Kulemize düşman girdi", now,
                            Cause(CauseKind.None, null, card.Enemy, card.Position));
                }
            }
        }

        /// <summary>Kartın yeni kaynağını veya işitmeyle güncellenmesini zile aktarır.</summary>
        void CollectCardUpdate(EnemyCard card, SenseKind source, float updatedAt, Vector3 position, float now)
        {
            bool known = cardUpdates.TryGetValue(card, out var previous);
            if (known && previous == (source, updatedAt)) return;
            cardUpdates[card] = (source, updatedAt);

            if (!known && source == SenseKind.Sight)
                Ring(BellLayer.Priority, BellReaction.Full, "Yeni düşman fark edildi", now,
                    Cause(CauseKind.EnemySight, "Düşman gördü", card.Enemy, position));
            else if (!known && source == SenseKind.Team)
                Ring(BellLayer.Priority, BellReaction.None, "Takım haberi", now,
                    Cause(CauseKind.TeamIntel, "Takım bildirdi", card.Enemy, position));
            else if (source == SenseKind.Hearing && now >= nextHearingBellAt)
            {
                // Sürekli adım sesi botu durmadan yeniden karar aldırmasın
                nextHearingBellAt = now + 0.4f;
                Ring(BellLayer.Package, BellReaction.Full, "Süzgeçten geçen ses", now,
                    Cause(CauseKind.Sound, "Ses duydu", card.Enemy, position));
            }
        }

        /// <summary>Unutulan kartın zilini çalar ve kartın giriş kayıtlarını siler.</summary>
        void OnCardForgotten(EnemyCard card)
        {
            cardUpdates.Remove(card);
            cardsInsideTowers.RemoveWhere(entry => entry.card == card);
            Ring(BellLayer.Priority, BellReaction.Short, "Kart unutuldu", Time.time);
        }

        /// <summary>Bu botun yakınından geçen mermiyi öncelik ziline yazar.</summary>
        void OnNearMiss(Character shooter, Character victim, Vector3 direction)
        {
            if (victim == Context.Self && victim.Alive && Context.Match.Running)
                Ring(BellLayer.Priority, BellReaction.Shortest, "Yakından mermi geçti", Time.time,
                    Cause(CauseKind.None, "Yakından mermi geçti", shooter, shooter != null ? shooter.transform.position : (Vector3?)null));
        }

        /// <summary>Bekleyen olayları en erken tepki anında ve en yüksek karar katında birleştirir.</summary>
        /// <akış>Zili çal</akış>
        void Ring(BellLayer layer, BellReaction reaction, string label, float now, DecisionRecord cause = default)
        {
            float delay = reaction switch
            {
                BellReaction.Full => reactionTime,
                BellReaction.Shortest => 0.6f * reactionTime,
                BellReaction.Short => 0.5f * reactionTime,
                _ => 0f,
            };
            float readyAt = now + delay;
            // akış: Kararı öne çek ve gerekiyorsa üst kata taşı
            if (readyAt < bellAt || (readyAt == bellAt && layer > pendingLayer))
            {
                PendingBell = label;
                pendingCause = cause;
                pendingCause.Reason ??= label;
            }
            bellAt = Mathf.Min(bellAt, readyAt);
            if (layer > pendingLayer) pendingLayer = layer;
        }

        /// <summary>Zil veya yedek saat hazır olduğunda bir kez düşünür ve kullanılan saatleri yeniden kurar.</summary>
        /// <akış>Zamanı gelen kararı al</akış>
        DecisionRecord? ThinkWhenDue(float now)
        {
            bool bellReady = pendingLayer != BellLayer.None && now >= bellAt;
            // akış soru: Bot tepki süresini mi bekliyor? | Beklerken mevcut paket sürer
            if (!initialDecision && pendingLayer != BellLayer.None && !bellReady) return null;

            bool choosePriority = initialDecision || now >= nextPriorityDecision || (bellReady && pendingLayer == BellLayer.Priority);
            bool choosePackage = choosePriority || now >= nextPackageDecision || bellReady;
            if (!choosePackage) return null;
            initialDecision = false;
            DecisionRecord cause = bellReady ? pendingCause : default;
            if (bellReady) ClearBell();

            Priority priority = CurrentPriority;
            CollectRunnablePackages(choosePriority ? null : priority);
            // akış soru: Şu anki öncelikte yapılabilir paket kalmadı mı? | Öyleyse beklemeden önceliği yeniden seç
            if (!choosePriority && runnablePackages.Count == 0)
            {
                choosePriority = true;
                CollectRunnablePackages(null);
            }
            if (choosePriority)
            {
                // akış: Öncelikleri puanla | Asgari kalma süresi dolana kadar geçerli önceliği koru (o öncelikte yapılacak paket kaldıysa)
                Priority best = ChoosePriority();
                bool locked = hasPriority && now < priorityLockedUntil && runnablePriorities[(int)priority];
                if (!locked) priority = best;
                nextPriorityDecision = now + Context.Settings.priorityBackupInterval;
            }
            // akış: Seçili önceliğin paketlerini puanla
            bool changed = ChoosePackage(priority, now);
            nextPackageDecision = now + Context.Settings.packageBackupInterval;
            if (!changed) return null;

            var decision = DescribeDecision(now, cause);
            decision.Time = now;
            decision.Priority = CurrentPriority;
            decision.PackageLabel = CurrentPackage?.Label ?? "Paket yok";
            return decision;
        }

        /// <summary>Karara katılabilecek paketleri ve bu paketlerin önceliklerini kaydeder.</summary>
        void CollectRunnablePackages(Priority? onlyPriority)
        {
            runnablePackages.Clear();
            Array.Clear(runnablePriorities, 0, runnablePriorities.Length);
            foreach (var package in BotPackages.All)
            {
                if (package == null || (onlyPriority.HasValue && package.Priority != onlyPriority.Value))
                    continue;
                if (!Context.Settings.enableObjective && package.Priority == Priority.Objective && package.Id != "search")
                    continue;
                if (!package.CanRun(Context))
                    continue;
                runnablePackages.Add(package);
                runnablePriorities[(int)package.Priority] = true;
            }
        }

        /// <summary>Çalışabilir paketi olan öncelikleri puanlar ve en yüksek puanlıyı döndürür.</summary>
        /// <akış>Öncelik seç</akış>
        Priority ChoosePriority()
        {
            Priority best = CurrentPriority;
            float bestScore = float.NegativeInfinity;
            float health = BotSignals.Health(Context);
            Goal goal = Personality.Goal;
            float d = 1f - Personality.Motivation;
            float impatience = 0f, tilt = 0f, losingFactor = 0f;
            if (d > 0f)
            {
                impatience = d * (1f - Personality.Patience);
                tilt = d * Personality.Competitiveness;
                bool losing = Context.Match != null && Context.Match.IsTeamLosing(Context.Self.Team);
                losingFactor = losing ? 1f : 0.25f;
            }

            // akış tekrar: Her öncelik için | Çalışabilir paketi bulunmalı, savaş için düşman kartı da gerekli
            for (int i = 0; i < PriorityScores.Length; i++)
            {
                var priority = (Priority)i;
                PriorityScores[i] = float.NaN;
                if (!runnablePriorities[i] || (priority == Priority.Fight && Context.Memory.Cards.Count == 0)) continue;

                float score;
                if (d > 0f)
                {
                    float weight = BotPackages.PriorityWeight(goal, priority);
                    switch (priority)
                    {
                        case Priority.Objective:
                            weight *= Mathf.Max(0.25f, 1f - 0.55f * impatience + 0.20f * tilt * losingFactor);
                            break;
                        case Priority.Survive:
                            weight *= Mathf.Max(0.25f, 1f - 0.55f * tilt * losingFactor);
                            break;
                        case Priority.Fight:
                            weight *= 1f + 0.35f * tilt * losingFactor;
                            break;
                    }
                    score = Mathf.Clamp01(BasePriorityScore(priority, health)) * weight;
                    if (hasPriority && priority == CurrentPriority)
                        score += BotPackages.PriorityStay(goal, priority) * Mathf.Max(0.15f, 1f - 0.70f * impatience);
                }
                else
                {
                    score = Mathf.Clamp01(BasePriorityScore(priority, health)) * BotPackages.PriorityWeight(goal, priority);
                    if (hasPriority && priority == CurrentPriority) score += BotPackages.PriorityStay(goal, priority);
                }
                score += DecisionNoise();
                PriorityScores[i] = score;
                if (score > bestScore)
                {
                    bestScore = score;
                    best = priority;
                }
            }
            return best;
        }

        /// <summary>Bir önceliğin duruma uygunluğunu botun sinyallerinden hesaplar.</summary>
        float BasePriorityScore(Priority priority, float health)
        {
            switch (priority)
            {
                case Priority.Survive:
                    float panic = BotSignals.Panic(Context);
                    // low health alone does not send a bot running: it weighs only as much as the known danger
                    return 0.6f * Mathf.Pow(1f - health, 1.5f) * (0.4f + 0.6f * panic) + 0.5f * panic + 0.2f * BotSignals.SeenBy(Context)
                           + 0.15f * BotSignals.Alone(Context) * panic + 0.15f * Context.Summary.Surrounded;
                case Priority.Fight:
                    return BotSignals.Confidence(Context) * (0.4f + 0.6f * BotSignals.CanHit(Context))
                           * (0.5f + 0.5f * health) * (0.5f + BotSignals.Balance(Context));
                default:
                    if (!Context.Settings.enableObjective) return 0.15f;
                    return (0.35f + 0.35f * BotSignals.Carrying(Context) + 0.5f * BotSignals.Channel(Context))
                           * (0.5f + 0.5f * BotSignals.Calm(Context));
            }
        }

        /// <summary>Seçili önceliğin paketlerini puanlar ve paket değiştiyse çıkış ile girişi yürütür.</summary>
        /// <akış>Paket seç</akış>
        bool ChoosePackage(Priority priority, float now)
        {
            BotPackage current = CurrentPackage;
            BotPackage best = null;
            float bestScore = float.NegativeInfinity;
            scoredPackages.Clear();
            float d = 1f - Personality.Motivation;

            // akış tekrar: Seçili önceliğin her çalışabilir paketi için | Uygunluk, kişilik, kalma direnci ve gürültüyü birleştir
            foreach (var package in runnablePackages)
            {
                if (package.Priority != priority) continue;
                float score = package.Score(Context) * BotPackages.PackageWeight(Personality.Goal, Personality.Method, package);
                // Yeni biten paket kalma bonusu almaz
                if (package == current && !packageWasFinished)
                {
                    float stay = Context.Settings.packageStay;
                    if (d > 0f) stay *= Mathf.Max(0.15f, 1f - 0.75f * d * (1f - Personality.Patience));
                    score += stay;
                }
                score += DecisionNoise();
                scoredPackages.Add((package, score));
                if (score > bestScore)
                {
                    bestScore = score;
                    best = package;
                }
            }
            PackageScores = scoredPackages.ToArray();

            // akış soru: Paket aynı mı kaldı?
            if (best == current) return false;
            // titremeyi önle: aynı öncelikte yeni paket 0.8 sn (biten/çöken paketin yerine geldiyse 1 sn) dolmadan, vurulma/bitiş/geçersizlik yoksa değişmez
            if (current != null && priority == CurrentPriority && now - packageEnteredAt < packageHold &&
                !packageWasFinished && !packageWasInvalid && now - Context.Self.LastHitAt > 0.8f)
                return false;
            current?.Exit(Context);
            if (best != null && (!hasPriority || priority != CurrentPriority))
            {
                hasPriority = true;
                priorityLockedUntil = now + Context.Settings.minPriorityStay;
            }
            // akış: Yeni önceliği ve paketi bağla, paketi başlat
            Context.Priority = priority;
            Context.Package = best;
            packageHold = packageWasInvalid || packageWasFinished ? 1f : 0.8f;
            packageWasInvalid = packageWasFinished = false;
            best?.Enter(Context);
            packageEnteredAt = now;
            Context.Mover.Replan();
            if (best != null)
            {
                nextBoardPostAt = now + 0.5f;
                TeamBoard.For(Context.Self.Team).Post(Context.Self, best.Id, Context.ObjectivePoint ?? Context.HidePoint ?? Context.Self.transform.position, now, Context.Settings.teamShareDelay.x);
            }
            return true;
        }

        DecisionRecord DescribeDecision(float now, DecisionRecord bell)
        {
            string package = CurrentPackage?.Id;
            if (package == "helpally" || package == "fallbacktoallies")
                return Cause(CauseKind.TeamHelp, "Yardım / dosta çekil");

            float health = BotSignals.Health(Context);
            if (bell.CauseKind == CauseKind.Hit) return bell;
            if (health < 0.45f && observedHit && now - lastHitAt <= 2f) return HitCause(health);

            EnemyCard bestCard = null;
            float bestConfidence = float.NegativeInfinity;
            foreach (var card in Context.Memory.Cards)
            {
                float confidence = card.Confidence(now, Context.Settings.memoryFadeTime);
                if (confidence <= bestConfidence) continue;
                bestCard = card;
                bestConfidence = confidence;
            }

            if (health < 0.45f && CurrentPriority == Priority.Survive)
                return Cause(CauseKind.LowHealth, $"Can az (%{Mathf.RoundToInt(health * 100f)})", bestCard?.Enemy, bestCard?.Position);
            if (bell.Reason != null) return bell;
            if (Context.HasTarget)
                return Cause(CauseKind.EnemySight, "Düşman gördü", Context.Target, Context.Target.transform.position);
            if (bestCard?.Source == SenseKind.Hearing)
                return Cause(CauseKind.Sound, "Ses duydu", bestCard.Enemy, bestCard.Position);
            if (bestCard?.Source == SenseKind.Team)
                return Cause(CauseKind.TeamIntel, "Takım bildirdi", bestCard.Enemy, bestCard.Position);
            if (package == "search") return Cause(CauseKind.Search, "Düşman arıyor");
            return Cause(CauseKind.None, package == null ? "Uygun paket yok" : "En uygun paket seçildi");
        }

        DecisionRecord HitCause(float health)
        {
            Character attacker = Context.LastAttacker;
            return Cause(CauseKind.Hit, $"Vuruldu · Can %{Mathf.RoundToInt(health * 100f)}", attacker,
                attacker != null ? attacker.transform.position : (Vector3?)null);
        }

        static DecisionRecord Cause(CauseKind kind, string reason, Character enemy = null, Vector3? point = null) =>
            new DecisionRecord { CauseKind = kind, Reason = reason, CauseEnemy = enemy, CausePoint = point };

        void RecordDecision(DecisionRecord decision, bool reflexWalking)
        {
            if (decisionHistory.Count == DecisionHistoryLimit) decisionHistory.RemoveAt(0);
            decisionHistory.Add(decision);
            LastDecision = decision;
            if (!reflexWalking) FillDecisionPoint();
        }

        void FillDecisionPoint()
        {
            var decision = LastDecision;
            Vector3? point = decision.CauseKind switch
            {
                CauseKind.TeamHelp => Context.Intent.MoveGoal,
                CauseKind.Search => Context.ObjectivePoint,
                _ => null,
            };
            if (!point.HasValue) return;
            decision.CausePoint = point;
            decisionHistory[decisionHistory.Count - 1] = decision;
            LastDecision = decision;
        }

        /// <summary>Karar puanına eklenecek simetrik rastgele gürültüyü üretir.</summary>
        float DecisionNoise() => (float)(Context.Rng.NextDouble() * 2.0 - 1.0) * Context.Settings.decisionNoise;

        /// <summary>Bekleyen zilin zamanını, katını ve görünür adını temizler.</summary>
        void ClearBell()
        {
            pendingLayer = BellLayer.None;
            bellAt = float.PositiveInfinity;
            PendingBell = "";
            pendingCause = default;
        }

        /// <summary>Çalışan paketi bırakır ve sonraki yaşam için algıyı, olayları ve puanları sıfırlar.</summary>
        void Stop()
        {
            CurrentPackage?.Exit(Context);
            TeamBoard.For(Context.Self.Team).Remove(Context.Self);
            Context.ClearMemory();
            Context.Priority = Priority.Objective;
            senses.Clear();
            Context.Mover.Stop();
            cardUpdates.Clear();
            cardsBeforeSight.Clear();
            cardsInsideTowers.Clear();
            ClearBell();
            initialDecision = true;
            hasPriority = false;
            reflexAt = float.PositiveInfinity;
            reflexSpot = null;
            lastHitAt = Context.Self.LastHitAt;
            lastHealth = BotSignals.Health(Context);
            observedHit = wasCarrying = packageWasInvalid = packageWasFinished = false;
            previousTarget = null;
            previousTargetPoint = null;
            Array.Fill(PriorityScores, float.NaN);
            PackageScores = Array.Empty<(BotPackage, float)>();
        }

        /// <summary>Bot yok edildiğinde zil, işitme ve telsiz aboneliklerini temizler.</summary>
        void OnDestroy()
        {
            if (Context != null) Context.Memory.Forgotten -= OnCardForgotten;
            PerceptionBus.NearMiss -= OnNearMiss;
            hearing?.Dispose();
            radio?.Dispose();
        }
    }
}
