using UnityEngine;

namespace Breakpoint.Game
{
    /// <summary>Takımın hedef çekirdeğini almaya giden görev paketi.</summary>
    public sealed class PickCorePackage : BotPackage
    {
        /// <inheritdoc/>
        public override string Id => "pickcore";
        /// <inheritdoc/>
        public override string Label => "Çekirdek al";
        /// <inheritdoc/>
        public override Priority Priority => Priority.Objective;
        /// <inheritdoc/>
        public override FireRule FireRule => FireRule.ThreatOnly;
        /// <inheritdoc/>
        public override RouteStyle Route => RouteStyle.Shortest;

        /// <summary>Ne kendisi ne de bir takım arkadaşı çekirdek taşırken ve yerde çekirdek varken çalışabilir.</summary>
        public override bool CanRun(BotContext c) =>
            BotSignals.Carrying(c) < 0.5f && PackageUtil.TeamCarrier(c) == null && PackageUtil.NearestGroundCore(c) != null;

        /// <summary>Takımın hedef çekirdeğine yakınlığa göre puan verir (0.5-1.0).</summary>
        public override float Score(BotContext c)
        {
            Core core = TeamBoard.For(c.Self.Team).TargetCore(c);
            if (core == null) return 0f;
            float dist = PackageUtil.HorizontalDistance(c.Self.transform.position, core.Position);
            return 0.5f + 0.5f * Mathf.Clamp01(1f - dist / 40f);
        }

        /// <summary>Takımın hedef çekirdeğine doğru yürür.</summary>
        /// <akış>Çekirdek al</akış>
        public override void Tick(BotContext c, float dt)
        {
            c.Intent = new BotIntent { HasIntent = true, Approach = Approach.Travel, MoveGoal = null, WatchPoint = null, Route = RouteStyle.Shortest };
            Core core = TeamBoard.For(c.Self.Team).TargetCore(c);
            // akış soru: Yerde çekirdek kalmadı mı?
            if (core == null)
            {
                c.Intent.MoveGoal = null;
                return;
            }

            // akış: Çekirdeğe yürü ve hedef yeri panoya yansıması için kaydet
            c.ObjectivePoint = core.Position;
            c.Intent.MoveGoal = core.Position; c.Intent.Route = Route;
            c.Intent.WatchPoint = null;
        }

        /// <summary>Çekirdeği kendisi ya da bir arkadaşı aldıysa ya da yerde çekirdek kalmadıysa biter.</summary>
        public override bool Finished(BotContext c) => !CanRun(c);
    }
}
