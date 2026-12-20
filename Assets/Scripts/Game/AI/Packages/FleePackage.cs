using UnityEngine;

namespace Breakpoint.Game
{
    /// <summary>Tehdidin görüş hattı dışındaki bir siper noktasına kaçan hayatta kalma paketi.</summary>
    public sealed class FleePackage : BotPackage
    {
        /// <inheritdoc/>
        public override string Id => "flee";
        /// <inheritdoc/>
        public override string Label => "Kaç";
        /// <inheritdoc/>
        public override Priority Priority => Priority.Survive;
        /// <inheritdoc/>
        public override FireRule FireRule => FireRule.ThreatOnly; // açıkta siper yokken karşılık verebilsin
        /// <inheritdoc/>
        public override RouteStyle Route => RouteStyle.Covered;

        /// <summary>Hafızada en az bir düşman kartı varsa çalışabilir.</summary>
        public override bool CanRun(BotContext c) => c.Memory.Cards.Count > 0;

        /// <summary>Can azaldıkça yükselen kaçış puanı (0.6-1.0).</summary>
        public override float Score(BotContext c) =>
            // once out of the threat's sight, running further is worth less than hiding
            c.LastSeenPosition.HasValue && !c.Grid.LineOfSight(c.Self.Eye, c.LastSeenPosition.Value) ? 0.3f
            : Mathf.Clamp01(0.6f + 0.4f * (1f - BotSignals.Health(c)));

        /// <summary>Kaçış başlangıcında önceki siper noktasını temizler.</summary>
        public override void Enter(BotContext c)
        {
            c.HidePoint = null;
            c.NextHideSearch = 0f;
        }

        /// <summary>En emin kartı tehdit sayıp siper noktasına yürür; yoldayken gidiş yönüne, varınca tehdide bakar.</summary>
        /// <akış>Kaç</akış>
        public override void Tick(BotContext c, float dt)
        {
            c.Intent = new BotIntent { HasIntent = true, Approach = Approach.Evade, MoveGoal = null, WatchPoint = null, Route = RouteStyle.Covered };
            EnemyCard card = PackageUtil.BestCard(c);
            // akış soru: Tehdit kartı yok mu?
            if (card == null) return;

            Vector3 threat = card.Position;
            Vector3 selfPos = c.Self.transform.position;
            float now = Time.time;

            // akış soru: Siper kontrol zamanı geldi mi? | Yarım saniyede bir
            if (now >= c.NextHideSearch)
            {
                c.NextHideSearch = now + 0.5f;
                // akış soru: Siper yok ya da herhangi bir tehdit orayı görüyor mu?
                if (!c.HidePoint.HasValue || SpotPicker.SeenByAnyThreat(c, c.HidePoint.Value))
                {
                    // akış: Tüm tehditlere kapalı siper iste; yoksa yedek en yakın siper araması, o da yoksa açı izolasyonu
                    var query = new SpotQuery { Anchor = selfPos, MinDist = 0f, MaxDist = 15f, Hidden = 1f, Near = 0.5f };
                    c.HidePoint = SpotPicker.TryPickSurvivalSpot(c, query, threat, out Vector3 hide, out _) ? hide : (Vector3?)null;
                }
            }

            bool atHidePoint = c.HidePoint.HasValue && PackageUtil.HorizontalSqrDistance(selfPos, c.HidePoint.Value) <= 1f;
            if (c.HidePoint.HasValue && !atHidePoint)
            {
                c.Intent.MoveGoal = c.HidePoint.Value;
                c.Intent.Route = Route;
            }
            // akış soru: Nokta yok ya da hâlâ görünüyor mu? | Açıkta: düşmana dönüp ateş ederek çatış, asla donma
            if (!c.HidePoint.HasValue || SpotPicker.SeenByAnyThreat(c, c.HidePoint.Value))
            {
                Character foe = SpotPicker.NearestThreatEnemy(c, out Vector3 foePos);
                if (foe == null) foePos = threat;
                c.Intent.Approach = Approach.Engage;
                c.Intent.FocusEnemy = foe;
                c.Intent.WatchPoint = foePos;
                if (!c.HidePoint.HasValue) SpotPicker.MoveExposed(c, foePos, dt);
                return;
            }
            c.Intent.WatchPoint = atHidePoint ? threat : (Vector3?)null;
        }

        /// <summary>Seçilen siper noktasına 1 metre içine girildiyse biter.</summary>
        public override bool Finished(BotContext c) =>
            c.HidePoint.HasValue && PackageUtil.HorizontalSqrDistance(c.Self.transform.position, c.HidePoint.Value) <= 1f;
    }
}
