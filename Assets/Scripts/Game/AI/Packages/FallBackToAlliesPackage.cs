using UnityEngine;

namespace Breakpoint.Game
{
    /// <summary>Yalnız kalınca yakındaki takım arkadaşlarının yanına çekilen hayatta kalma paketi.</summary>
    public sealed class FallBackToAlliesPackage : BotPackage
    {
        /// <inheritdoc/>
        public override string Id => "fallbacktoallies";
        /// <inheritdoc/>
        public override string Label => "Dostlara çekil";
        /// <inheritdoc/>
        public override Priority Priority => Priority.Survive;
        /// <inheritdoc/>
        public override FireRule FireRule => FireRule.ThreatOnly;
        /// <inheritdoc/>
        public override RouteStyle Route => RouteStyle.Covered;

        const float StartDist = 6f;
        const float ArriveDist = 3.5f;

        /// <summary>30 m içinde arkadaş varsa ve en yakını 6 m'den (paket çalışırken 3.5 m'den) uzaktaysa çalışabilir.</summary>
        public override bool CanRun(BotContext c)
        {
            Character ally = PackageUtil.NearestAlly(c, 30f);
            if (ally == null) return false;
            float min = c.Package == this ? ArriveDist : StartDist;
            return PackageUtil.HorizontalSqrDistance(c.Self.transform.position, ally.transform.position) > min * min;
        }

        /// <summary>Yalnızlık arttıkça puanı yükselir.</summary>
        public override float Score(BotContext c) => Mathf.Clamp01(0.4f + 0.4f * BotSignals.Alone(c));

        /// <summary>En yakın uygun takım arkadaşına yürür.</summary>
        /// <akış>Dostlara çekil</akış>
        public override void Tick(BotContext c, float dt)
        {
            c.Intent = new BotIntent { HasIntent = true, Approach = Approach.Cautious, MoveGoal = null, WatchPoint = null, Route = RouteStyle.Covered };
            Character ally = PackageUtil.NearestAlly(c, 30f);
            // akış soru: Gidilecek takım arkadaşı yok mu?
            if (ally == null)
            {
                c.Intent.MoveGoal = null;
                return;
            }

            // akış: Dosta doğru yürü
            c.Intent.MoveGoal = ally.transform.position; c.Intent.Route = Route;
            c.Intent.WatchPoint = null;
        }

        /// <summary>Bir takım arkadaşının 3.5 metre içine girildiyse biter.</summary>
        public override bool Finished(BotContext c) => PackageUtil.NearestAlly(c, ArriveDist) != null;
    }
}
