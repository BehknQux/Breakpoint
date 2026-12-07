using UnityEngine;

namespace Breakpoint.Game
{
    /// <summary>Görünür hedefe karşı botun yöntemine (Method) göre çatışan saldırı paketi.</summary>
    public sealed class AttackPackage : BotPackage
    {
        const float ArrivalSqr = 0.6f * 0.6f;
        const float ShadowSameSpotSqr = 2f * 2f;
        const float ShadowMinShiftSqr = 4f * 4f;
        const float ShadowSearchWindow = 0.6f;

        /// <inheritdoc/>
        public override string Id => "attack";
        /// <inheritdoc/>
        public override string Label => "Saldır";
        /// <inheritdoc/>
        public override Priority Priority => Priority.Fight;
        /// <inheritdoc/>
        public override FireRule FireRule => FireRule.Free;
        /// <inheritdoc/>
        public override RouteStyle Route => RouteStyle.Shortest;

        /// <summary>Canlı ve görünür bir hedef varsa çalışabilir.</summary>
        public override bool CanRun(BotContext c) => c.HasTarget;

        /// <summary>Sabit yüksek saldırı puanı (0.9).</summary>
        public override float Score(BotContext c) => 0.9f;

        /// <summary>Yeni çatışma başında yönteme özel geçici durumları sıfırlar.</summary>
        public override void Enter(BotContext c)
        {
            MethodState state = MethodState.For(c);
            state.AmbushOpened = false;
            state.AmbushLastFireTime = c.Aim.LastFireTime;
            state.LastFiredTarget = null;

            state.ShadowRelocating = false;
            if (state.ShadowLastFireTime < c.Aim.LastFireTime)
                state.ShadowLastFireTime = c.Aim.LastFireTime;

            state.HitRunPhase = HitAndRunPhase.Burst;
            state.HitRunBurstCount = 0;
            state.HitRunLastFireTime = c.Aim.LastFireTime;
        }

        /// <summary>Botun yöntemine göre hareketi ve ateş iznini yönetir.</summary>
        /// <akış>Saldır</akış>
        public override void Tick(BotContext c, float dt)
        {
            // akış soru: Hedef yok mu?
            if (!c.HasTarget) return;

            switch (c.Personality.Method)
            {
                case Method.Ambusher:
                    TickAmbusher(c);
                    break;
                case Method.Shadow:
                    TickShadow(c);
                    break;
                case Method.HitAndRun:
                    TickHitAndRun(c);
                    break;
                default:
                    TickStraight(c, dt);
                    break;
            }
        }

        /// <summary>Dümdüz yöntem: hedefe dik yönde 0.6 hızla yana kayar ve bakışı hedefte tutar.</summary>
        /// <akış>Dümdüz saldırı</akış>
        static void TickStraight(BotContext c, float dt)
        {
            float now = Time.time;
            // akış soru: Yana kayma süresi doldu mu?
            if (now >= c.StrafeUntil)
            {
                c.StrafeSide = -c.StrafeSide;
                c.StrafeUntil = now + 0.5f + (float)c.Rng.NextDouble() * 0.8f;
            }

            Vector3 targetPos = c.Target.transform.position;
            Vector3 toTarget = targetPos - c.Self.transform.position;
            toTarget.y = 0f;

            // akış: Hedefe dik yönde kay; engele takılırsa yön değiştir
            if (toTarget.sqrMagnitude > 0.0001f)
            {
                Vector3 dir = new Vector3(-toTarget.z, 0f, toTarget.x) * c.StrafeSide;
                if (!c.Mover.MoveDirection(dir, 0.6f, dt))
                    c.StrafeSide = -c.StrafeSide;
            }

            c.LookPoint = targetPos;
        }

        /// <summary>Pusucu yöntem: kımıldamaz; hedef uzaktaysa ve bota bakmıyorsa ilk ateşi bekletir.</summary>
        /// <akış>Pusucu saldırısı</akış>
        static void TickAmbusher(BotContext c)
        {
            MethodState state = MethodState.For(c);
            Vector3 selfPos = c.Self.transform.position;
            Vector3 targetPos = c.Target.transform.position;

            // akış: Pusuda kımıldama, hedefi izle
            c.Mover.Stop();
            c.LookPoint = targetPos;

            // akış soru: Bu çatışmada ateş açıldı mı?
            if (c.Aim.LastFireTime > state.AmbushLastFireTime)
            {
                state.AmbushLastFireTime = c.Aim.LastFireTime;
                state.AmbushOpened = true;
            }
            // akış soru: Pusu ateşi zaten açıldı mı?
            if (state.AmbushOpened) return;

            // any visible enemy turning to the bot breaks the ambush, not only the nearest one
            bool someoneFacesBot = false;
            foreach (var enemy in c.VisibleEnemies)
            {
                Vector3 toSelf = selfPos - enemy.transform.position;
                toSelf.y = 0f;
                if (toSelf.sqrMagnitude > 0.0001f && Vector3.Angle(enemy.transform.forward, toSelf) < 30f)
                    someoneFacesBot = true;
            }
            float dist = PackageUtil.HorizontalDistance(selfPos, targetPos);

            // akış soru: Hedef yarım menzilden uzakta ve kimse bota bakmıyor mu?
            if (dist > 0.5f * c.Range && !someoneFacesBot)
                HoldFire(c);
        }

        /// <summary>Gölge yöntem: ateş ettikten sonra gizli yeni yere geçer, aynı yerden ikinci ateşi açmaz.</summary>
        /// <akış>Gölge saldırısı</akış>
        static void TickShadow(BotContext c)
        {
            MethodState state = MethodState.For(c);
            Vector3 selfPos = c.Self.transform.position;
            Vector3 targetPos = c.Target.transform.position;
            float now = Time.time;

            c.LookPoint = targetPos;

            // akış soru: Az önce ateş edildi mi?
            if (c.Aim.LastFireTime > state.ShadowLastFireTime)
            {
                state.ShadowLastFireTime = c.Aim.LastFireTime;
                state.ShadowLastFirePos = selfPos;
                state.ShadowHasFirePos = true;
                state.ShadowRelocating = false;
                state.ShadowSearchDeadline = now + ShadowSearchWindow;
            }

            // akış soru: Seçilen yeni yere gidiliyor mu?
            if (state.ShadowRelocating)
            {
                c.Mover.MoveTo(state.ShadowSpot, RouteStyle.Covered);
                // akış soru: Yeni yere vardı ya da durdu mu?
                if (ReachedOrStopped(c, selfPos, state.ShadowSpot))
                {
                    // akış: Yeni yere varıldı, dur
                    state.ShadowRelocating = false;
                    c.Mover.Stop();
                }
                else
                {
                    // akış: Yer değiştirirken ateş etme
                    HoldFire(c);
                    return;
                }
            }

            bool atSameSpot = state.ShadowHasFirePos
                && PackageUtil.HorizontalSqrDistance(selfPos, state.ShadowLastFirePos) < ShadowSameSpotSqr;
            // akış soru: Hâlâ son ateş edilen yere 2 metreden yakın mı?
            if (atSameSpot)
            {
                // akış: Aynı yerden ikinci ateşi engelle ve yeni konum ara
                HoldFire(c);
                // the spot search is costly, so a failed one waits before trying again
                if (now < c.NextHideSearch) return;
                c.NextHideSearch = now + 0.3f;
                // akış soru: Yeni gizli yer bulundu mu?
                if (TryPickShadowSpot(c, state, selfPos, targetPos, now, out Vector3 spot))
                {
                    state.ShadowSpot = spot;
                    state.ShadowRelocating = true;
                    c.Mover.Replan();
                    c.Mover.MoveTo(spot, RouteStyle.Covered);
                }
                return;
            }

            // akış: Yeni konumda sabit dur, ateş serbest
            c.Mover.Stop();
        }

        /// <summary>Gölge için son ateş yerinden en az 4 m uzak, hedefi gören ve gizli yeni bir yer seçer.</summary>
        static bool TryPickShadowSpot(BotContext c, MethodState state, Vector3 selfPos, Vector3 targetPos, float now, out Vector3 spot)
        {
            var hiddenQuery = new SpotQuery
            {
                Anchor = selfPos,
                MinDist = 4f,
                MaxDist = 10f,
                Watch = targetPos,
                Hidden = 0.8f,
                Sees = 1f,
                Near = 0.4f
            };
            if (SpotPicker.TryPick(c, hiddenQuery, out spot)
                && PackageUtil.HorizontalSqrDistance(spot, state.ShadowLastFirePos) >= ShadowMinShiftSqr)
                return true;

            // 0.6 sn penceresi dolduysa gizlilik şartını gevşeterek takılmayı önle
            if (now > state.ShadowSearchDeadline)
            {
                var openQuery = new SpotQuery
                {
                    Anchor = state.ShadowLastFirePos,
                    MinDist = 4f,
                    MaxDist = 10f,
                    Watch = targetPos,
                    Hidden = 0f,
                    Sees = 1f,
                    Near = 0.4f
                };
                if (SpotPicker.TryPick(c, openQuery, out spot))
                    return true;
            }

            spot = default;
            return false;
        }

        /// <summary>Vur-kaç yöntem: 3 atışlık seri, ardından siperde 1–1.5 sn bekleme ve farklı açıdan çıkış.</summary>
        /// <akış>Vur-kaç saldırısı</akış>
        static void TickHitAndRun(BotContext c)
        {
            MethodState state = MethodState.For(c);
            Vector3 selfPos = c.Self.transform.position;
            Vector3 targetPos = c.Target.transform.position;
            float now = Time.time;

            c.LookPoint = targetPos;

            switch (state.HitRunPhase)
            {
                case HitAndRunPhase.Burst:
                    c.Mover.Stop();
                    // akış soru: Yeni bir atış yapıldı mı?
                    if (c.Aim.LastFireTime > state.HitRunLastFireTime)
                    {
                        state.HitRunLastFireTime = c.Aim.LastFireTime;
                        state.HitRunBurstCount++;
                        state.HitRunLastFirePos = selfPos;
                    }
                    // akış soru: 3 atışlık seri tamamlandı mı?
                    if (state.HitRunBurstCount >= 3)
                    {
                        // akış soru: Yakın siper bulundu mu?
                        if (TryPickCoverSpot(c, selfPos, targetPos, out Vector3 cover))
                        {
                            state.HitRunSpot = cover;
                            state.HitRunPhase = HitAndRunPhase.ToCover;
                            c.Mover.Replan();
                            c.Mover.MoveTo(cover, RouteStyle.Covered);
                            HoldFire(c);
                        }
                        else
                        {
                            state.HitRunBurstCount = 0;
                        }
                    }
                    break;

                case HitAndRunPhase.ToCover:
                    // akış: Sipere giderken ateş etme
                    HoldFire(c);
                    c.Mover.MoveTo(state.HitRunSpot, RouteStyle.Covered);
                    // akış soru: Sipere vardı ya da durdu mu?
                    if (ReachedOrStopped(c, selfPos, state.HitRunSpot))
                    {
                        c.Mover.Stop();
                        state.HitRunPhase = HitAndRunPhase.InCover;
                        state.HitRunWaitUntil = now + 1f + (float)c.Rng.NextDouble() * 0.5f;
                    }
                    break;

                case HitAndRunPhase.InCover:
                    // akış: Siperde bekle, ateş etme
                    HoldFire(c);
                    c.Mover.Stop();
                    // akış soru: Siperde bekleme süresi doldu mu?
                    if (now >= state.HitRunWaitUntil)
                    {
                        // akış: Son ateş yerinden en az 3 m uzak, hedefi gören yeni açı seç
                        var peekQuery = new SpotQuery
                        {
                            Anchor = state.HitRunLastFirePos,
                            MinDist = 3f,
                            MaxDist = 12f,
                            Watch = targetPos,
                            Hidden = 0f,
                            Sees = 1f,
                            Near = 0.6f
                        };
                        // akış soru: Son ateş yerinden en az 3 m uzak, hedefi gören yeni açı bulundu mu?
                        if (SpotPicker.TryPick(c, peekQuery, out Vector3 peek))
                        {
                            state.HitRunSpot = peek;
                            state.HitRunPhase = HitAndRunPhase.Peek;
                            c.Mover.Replan();
                            c.Mover.MoveTo(peek, RouteStyle.Shortest);
                        }
                        else
                        {
                            state.HitRunBurstCount = 0;
                            state.HitRunLastFireTime = c.Aim.LastFireTime;
                            state.HitRunPhase = HitAndRunPhase.Burst;
                        }
                    }
                    break;

                case HitAndRunPhase.Peek:
                    // akış: Yeni çıkış açısına yürü; varınca yeni seriye başla
                    HoldFire(c);
                    c.Mover.MoveTo(state.HitRunSpot, RouteStyle.Shortest);
                    // akış soru: Çıkış açısına vardı ya da durdu mu?
                    if (ReachedOrStopped(c, selfPos, state.HitRunSpot))
                    {
                        c.Mover.Stop();
                        state.HitRunBurstCount = 0;
                        state.HitRunLastFireTime = c.Aim.LastFireTime;
                        state.HitRunPhase = HitAndRunPhase.Burst;
                    }
                    break;
            }
        }

        /// <summary>Vur-kaç için yakında gizli bir siper seçer; bulunamazsa ızgara saklanma aramasına düşer.</summary>
        static bool TryPickCoverSpot(BotContext c, Vector3 selfPos, Vector3 targetPos, out Vector3 cover)
        {
            var coverQuery = new SpotQuery
            {
                Anchor = selfPos,
                MinDist = 0f,
                MaxDist = 8f,
                Watch = null,
                Hidden = 1f,
                Sees = 0f,
                Near = 0.8f
            };
            if (SpotPicker.TryPick(c, coverQuery, out cover)) return true;
            return c.Grid.TryFindHidingPoint(selfPos, targetPos, out cover);
        }

        /// <summary>Botun seçili noktaya vardığını veya yolun sonlandığını denetler.</summary>
        static bool ReachedOrStopped(BotContext c, Vector3 selfPos, Vector3 dest) =>
            PackageUtil.HorizontalSqrDistance(selfPos, dest) <= ArrivalSqr || !c.Mover.HasPath || c.Mover.Failed;

        /// <summary>Bu kare ellerin ateş açmasını durdurur.</summary>
        static void HoldFire(BotContext c)
        {
            BotHands hands = BotHands.For(c);
            if (hands != null) hands.HoldFire = true;
        }
    }
}
