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

        /// <summary>30 m içinde ve 4 m'den uzakta canlı takım arkadaşı varsa çalışabilir.</summary>
        public override bool CanRun(BotContext c) => PackageUtil.NearestAlly(c, 30f, 4f) != null;

        /// <summary>Yalnızlık arttıkça puanı yükselir.</summary>
        public override float Score(BotContext c) => Mathf.Clamp01(0.4f + 0.4f * BotSignals.Alone(c));

        /// <summary>En yakın uygun takım arkadaşına yürür.</summary>
        /// <akış>Dostlara çekil</akış>
        public override void Tick(BotContext c, float dt)
        {
            c.Intent = new BotIntent { HasIntent = true, Approach = Approach.Cautious, MoveGoal = null, WatchPoint = null, Route = RouteStyle.Covered };
            Character ally = PackageUtil.NearestAlly(c, 30f, 4f);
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

        /// <summary>Bir takım arkadaşının 4 metre içine girildiyse biter.</summary>
        public override bool Finished(BotContext c) => PackageUtil.NearestAlly(c, 4f) != null;
    }
}
