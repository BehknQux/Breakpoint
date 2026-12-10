using UnityEngine;

namespace Breakpoint.Game
{
    /// <summary>Görünür hedef yokken siperde durup can yenileyen hayatta kalma paketi.</summary>
    public sealed class HideAndHealPackage : BotPackage
    {
        /// <inheritdoc/>
        public override string Id => "hideandheal";
        /// <inheritdoc/>
        public override string Label => "Saklan";
        /// <inheritdoc/>
        public override Priority Priority => Priority.Survive;
        /// <inheritdoc/>
        public override FireRule FireRule => FireRule.ThreatOnly;
        /// <inheritdoc/>
        public override RouteStyle Route => RouteStyle.Stay;

        /// <summary>Görünür hedef yokken ve hafızada kart varken çalışabilir.</summary>
        public override bool CanRun(BotContext c) => !c.HasTarget && c.Memory.Cards.Count > 0;

        /// <summary>Can azaldıkça ve tehdit altındayken yükselir.</summary>
        public override float Score(BotContext c) =>
            Mathf.Clamp01(0.7f * (1f - BotSignals.Health(c)) + 0.2f * BotSignals.SeenBy(c));

        /// <summary>Başlangıçta siper önbelleğini temizler.</summary>
        public override void Enter(BotContext c)
        {
            c.HidePoint = null;
            c.NextHideSearch = 0f;
        }

        /// <summary>Tehdit görüş hattındaysa saklanma noktası bulup oraya gider, değilse yerinde durup tehdide bakar.</summary>
        /// <akış>Saklan</akış>
        public override void Tick(BotContext c, float dt)
        {
            c.Intent = new BotIntent { HasIntent = true, Approach = Approach.Evade, MoveGoal = null, WatchPoint = null, Route = RouteStyle.Stay };
            EnemyCard card = PackageUtil.BestCard(c);
            // akış soru: Kart yok mu?
            if (card == null) return;

            Vector3 threat = card.Position;
            Vector3 selfPos = c.Self.transform.position;
            c.Intent.WatchPoint = threat;

            // akış soru: Tehdit şu an görüş hattında mı?
            if (c.Grid.LineOfSight(selfPos, threat))
            {
                float now = Time.time;
                if (now >= c.NextHideSearch || !c.HidePoint.HasValue)
                {
                    c.NextHideSearch = now + 0.5f;
                    if (!c.HidePoint.HasValue || c.Grid.LineOfSight(c.HidePoint.Value, threat))
                    {
                        // akış: Yakın bir siper seç, aday yoksa eski aramayı kullan
                        var query = new SpotQuery { Anchor = selfPos, MinDist = 0f, MaxDist = 10f, Hidden = 1f, Near = 0.8f };
                        if (SpotPicker.TryPick(c, query, out Vector3 hide) || c.Grid.TryFindHidingPoint(selfPos, threat, out hide))
                            c.HidePoint = hide;
                        else
                            c.HidePoint = null;
                    }
                }

                // akış: Saklanma noktası varsa oraya git, yoksa dur
                if (c.HidePoint.HasValue)
                {
                    c.Intent.MoveGoal = c.HidePoint.Value;
                    c.Intent.Route = Route;
                    c.Intent.WatchPoint = null;
                }
                else if (c.HidePoint.HasValue)
                {
                    c.Intent.MoveGoal = null;
                    c.Intent.WatchPoint = threat;
                }
                else
                {
                    c.Intent.MoveGoal = null;
                    c.Intent.WatchPoint = threat;
                }
            }
            else
            {
                // akış: Zaten görüş dışı, yerinde dur
                c.HidePoint = null;
                c.Intent.MoveGoal = null;
            }
        }
    }
}
